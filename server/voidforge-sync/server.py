#!/usr/bin/env python3
"""Zero-dependency HTTP save backup & cross-device sync service for Voidforge."""

from __future__ import annotations

import hmac
import json
import os
import re
import signal
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any
from urllib.parse import parse_qs, urlparse

HOST = os.environ.get("VOIDFORGE_SYNC_HOST", "127.0.0.1").strip() or "127.0.0.1"
PORT = int(os.environ.get("VOIDFORGE_SYNC_PORT", "8799"))
DATA_DIR = Path(os.environ.get("VOIDFORGE_SYNC_DATA_DIR", "/var/lib/voidforge-sync"))
SYNC_KEY = os.environ.get("VOIDFORGE_SYNC_KEY", "")
MAX_BACKUPS = max(5, int(os.environ.get("VOIDFORGE_SYNC_MAX_BACKUPS", "50")))
MAX_BODY_BYTES = 2 * 1024 * 1024  # 2 MB cap per save upload

PROFILE_RE = re.compile(r"^[a-zA-Z0-9_-]{1,48}$")
_LOCK = threading.Lock()


def _get_any(obj: dict[str, Any], camel: str, pascal: str, default: Any = None) -> Any:
    if camel in obj and obj[camel] is not None:
        return obj[camel]
    if pascal in obj and obj[pascal] is not None:
        return obj[pascal]
    return default


def compute_progress_score(state: dict[str, Any]) -> int:
    """Compute a deterministic progression score for starter-overwrite protection."""
    credits = int(_get_any(state, "credits", "Credits", 0) or 0)
    owned_ships = _get_any(state, "ownedShipIds", "OwnedShipIds", []) or []
    ship_bonus = max(0, len(owned_ships) - 1) * 25_000

    skills = _get_any(state, "skillLevels", "SkillLevels", {}) or {}
    skill_bonus = sum(max(0, int(v or 1) - 1) * 5_000 for v in skills.values())

    extractors = _get_any(state, "moonExtractors", "MoonExtractors", []) or []
    extractor_bonus = len(extractors) * 50_000

    conquered = _get_any(state, "conqueredSystems", "ConqueredSystems", []) or []
    conquest_bonus = len(conquered) * 200_000

    mfg_jobs = _get_any(state, "manufacturingJobs", "ManufacturingJobs", []) or []
    mfg_bonus = len(mfg_jobs) * 20_000

    wealth = _get_any(state, "wealth", "Wealth", {}) or {}
    lifetime_total = (
        int(_get_any(wealth, "lifetimeMiningCr", "LifetimeMiningCr", 0) or 0)
        + int(_get_any(wealth, "lifetimeRattingCr", "LifetimeRattingCr", 0) or 0)
        + int(_get_any(wealth, "lifetimeMoonCr", "LifetimeMoonCr", 0) or 0)
        + int(_get_any(wealth, "lifetimeStashCr", "LifetimeStashCr", 0) or 0)
        + int(_get_any(wealth, "lifetimeConquestCr", "LifetimeConquestCr", 0) or 0)
        + int(_get_any(wealth, "lifetimeIndustryCr", "LifetimeIndustryCr", 0) or 0)
    )

    cargo_count = 0
    for camel, pascal in (
        ("oreHold", "OreHold"),
        ("moonHold", "MoonHold"),
        ("lootHold", "LootHold"),
        ("hangarOres", "HangarOres"),
        ("hangarMinerals", "HangarMinerals"),
        ("hangarMoonOres", "HangarMoonOres"),
        ("hangarLoot", "HangarLoot"),
    ):
        bucket = _get_any(state, camel, pascal, {}) or {}
        if isinstance(bucket, dict):
            cargo_count += sum(int(v or 0) for v in bucket.values())

    return max(
        0,
        credits
        + ship_bonus
        + skill_bonus
        + extractor_bonus
        + conquest_bonus
        + mfg_bonus
        + lifetime_total
        + cargo_count * 10,
    )


def is_untouched_starter(state: dict[str, Any], score: int) -> bool:
    owned_ships = _get_any(state, "ownedShipIds", "OwnedShipIds", []) or []
    wealth = _get_any(state, "wealth", "Wealth", {}) or {}
    lifetime_total = (
        int(_get_any(wealth, "lifetimeMiningCr", "LifetimeMiningCr", 0) or 0)
        + int(_get_any(wealth, "lifetimeRattingCr", "LifetimeRattingCr", 0) or 0)
        + int(_get_any(wealth, "lifetimeMoonCr", "LifetimeMoonCr", 0) or 0)
        + int(_get_any(wealth, "lifetimeStashCr", "LifetimeStashCr", 0) or 0)
        + int(_get_any(wealth, "lifetimeConquestCr", "LifetimeConquestCr", 0) or 0)
        + int(_get_any(wealth, "lifetimeIndustryCr", "LifetimeIndustryCr", 0) or 0)
    )
    return score <= 5_000 and len(owned_ships) <= 1 and lifetime_total == 0


def build_summary(state: dict[str, Any], score: int) -> dict[str, Any]:
    return {
        "credits": int(_get_any(state, "credits", "Credits", 0) or 0),
        "currentSystemId": str(_get_any(state, "currentSystemId", "CurrentSystemId", "helios_prime")),
        "activeShipId": str(_get_any(state, "activeShipId", "ActiveShipId", "corvette_drifter")),
        "ownedShips": len(_get_any(state, "ownedShipIds", "OwnedShipIds", []) or []),
        "progressScore": score,
    }


def profile_dir(profile_id: str) -> Path:
    return DATA_DIR / "profiles" / profile_id


def atomic_write_json(target: Path, payload: dict[str, Any]) -> None:
    target.parent.mkdir(parents=True, exist_ok=True)
    tmp = target.with_suffix(".tmp")
    tmp.write_text(json.dumps(payload, separators=(",", ":"), ensure_ascii=False), encoding="utf-8")
    os.replace(tmp, target)


def read_latest_envelope(profile_id: str) -> dict[str, Any] | None:
    latest = profile_dir(profile_id) / "latest.json"
    if not latest.exists():
        return None
    try:
        return json.loads(latest.read_text(encoding="utf-8"))
    except Exception:
        return None


def prune_backups(backups_dir: Path) -> int:
    files = sorted(backups_dir.glob("rev_*.json"), key=lambda p: p.stat().st_mtime)
    while len(files) > MAX_BACKUPS:
        oldest = files.pop(0)
        try:
            oldest.unlink()
        except OSError:
            pass
    return len(files)


class SyncRequestHandler(BaseHTTPRequestHandler):
    server_version = "VoidforgeSync/2.0"

    def log_message(self, fmt: str, *args: Any) -> None:
        sys.stdout.write(f"[voidforge-sync] {self.address_string()} - {fmt % args}\n")
        sys.stdout.flush()

    def send_json(self, status: int, body: dict[str, Any]) -> None:
        raw = json.dumps(body, ensure_ascii=False).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(raw)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(raw)

    def check_auth(self) -> bool:
        if not SYNC_KEY:
            return True
        provided = self.headers.get("X-Sync-Key", "")
        if not provided or not hmac.compare_digest(provided, SYNC_KEY):
            self.send_json(401, {"ok": False, "error": "unauthorized"})
            return False
        return True

    def parse_profile(self, query: dict[str, list[str]]) -> str | None:
        raw = (query.get("profile") or ["default"])[0].strip()
        if not raw:
            raw = "default"
        if not PROFILE_RE.match(raw):
            self.send_json(400, {"ok": False, "error": "invalid_profile"})
            return None
        return raw

    def do_GET(self) -> None:
        parsed = urlparse(self.path)
        query = parse_qs(parsed.query)

        if parsed.path == "/api/health":
            self.send_json(200, {"ok": True, "service": "voidforge-sync", "version": 2})
            return

        if not self.check_auth():
            return

        if parsed.path == "/api/save":
            profile_id = self.parse_profile(query)
            if profile_id is None:
                return
            with _LOCK:
                env = read_latest_envelope(profile_id)
            if env is None:
                self.send_json(200, {"exists": False, "profileId": profile_id})
                return
            self.send_json(200, {"exists": True, **env})
            return

        if parsed.path == "/api/backups":
            profile_id = self.parse_profile(query)
            if profile_id is None:
                return
            bdir = profile_dir(profile_id) / "backups"
            items: list[dict[str, Any]] = []
            with _LOCK:
                if bdir.exists():
                    for path in sorted(bdir.glob("rev_*.json"), reverse=True)[:MAX_BACKUPS]:
                        try:
                            data = json.loads(path.read_text(encoding="utf-8"))
                            items.append(
                                {
                                    "file": path.name,
                                    "revision": data.get("revision", 0),
                                    "savedAtMs": data.get("savedAtMs", 0),
                                    "deviceId": data.get("deviceId", ""),
                                    "progressScore": data.get("progressScore", 0),
                                    "summary": data.get("summary", {}),
                                }
                            )
                        except Exception:
                            continue
            self.send_json(200, {"ok": True, "profileId": profile_id, "backups": items})
            return

        self.send_json(404, {"ok": False, "error": "not_found"})

    def do_PUT(self) -> None:
        parsed = urlparse(self.path)
        query = parse_qs(parsed.query)

        if not self.check_auth():
            return

        if parsed.path != "/api/save":
            self.send_json(404, {"ok": False, "error": "not_found"})
            return

        profile_id = self.parse_profile(query)
        if profile_id is None:
            return

        try:
            length = int(self.headers.get("Content-Length", "0"))
        except ValueError:
            self.send_json(400, {"ok": False, "error": "invalid_content_length"})
            return
        if length <= 0 or length > MAX_BODY_BYTES:
            self.send_json(413, {"ok": False, "error": "payload_too_large"})
            return

        raw_body = self.rfile.read(length)
        try:
            payload = json.loads(raw_body.decode("utf-8"))
        except Exception:
            self.send_json(400, {"ok": False, "error": "invalid_json"})
            return

        if not isinstance(payload, dict) or not isinstance(payload.get("state"), dict):
            self.send_json(400, {"ok": False, "error": "missing_state_object"})
            return

        state = payload["state"]
        saved_at_ms = int(payload.get("savedAtMs") or int(time.time() * 1000))
        device_id = str(payload.get("deviceId") or "")[:64]
        base_revision = int(payload.get("baseRevision") or 0)
        force = bool(payload.get("force", False))
        incoming_score = compute_progress_score(state)

        with _LOCK:
            existing = read_latest_envelope(profile_id)
            if existing is not None and not force:
                existing_score = int(existing.get("progressScore", 0) or 0)
                existing_rev = int(existing.get("revision", 0) or 0)
                existing_dev = str(existing.get("deviceId") or "")

                if existing_score > 5_000 and is_untouched_starter(state, incoming_score):
                    self.send_json(
                        409,
                        {
                            "ok": False,
                            "reason": "starter_overwrite_blocked",
                            "server": existing,
                        },
                    )
                    return

                if base_revision < existing_rev:
                    self.send_json(
                        409,
                        {
                            "ok": False,
                            "reason": "stale_revision",
                            "server": existing,
                        },
                    )
                    return

                if (
                    device_id
                    and existing_dev
                    and device_id != existing_dev
                    and existing_score > 10_000
                    and incoming_score < int(existing_score * 0.70)
                ):
                    self.send_json(
                        409,
                        {
                            "ok": False,
                            "reason": "progress_regression_blocked",
                            "server": existing,
                        },
                    )
                    return

            next_rev = int(existing.get("revision", 0) or 0) + 1 if existing else 1
            now_ms = int(time.time() * 1000)
            envelope = {
                "profileId": profile_id,
                "revision": next_rev,
                "savedAtMs": saved_at_ms,
                "serverReceivedAtMs": now_ms,
                "deviceId": device_id,
                "progressScore": incoming_score,
                "summary": build_summary(state, incoming_score),
                "state": state,
            }

            pdir = profile_dir(profile_id)
            bdir = pdir / "backups"
            bdir.mkdir(parents=True, exist_ok=True)
            backup_path = bdir / f"rev_{next_rev:06d}_{saved_at_ms}.json"
            atomic_write_json(backup_path, envelope)
            atomic_write_json(pdir / "latest.json", envelope)
            backup_count = prune_backups(bdir)

        self.send_json(
            200,
            {
                "ok": True,
                "profileId": profile_id,
                "revision": next_rev,
                "progressScore": incoming_score,
                "backupsCount": backup_count,
            },
        )


def main() -> None:
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    httpd = ThreadingHTTPServer((HOST, PORT), SyncRequestHandler)

    def _shutdown(_signum: int, _frame: Any) -> None:
        threading.Thread(target=httpd.shutdown, daemon=True).start()

    signal.signal(signal.SIGTERM, _shutdown)
    signal.signal(signal.SIGINT, _shutdown)
    sys.stdout.write(f"[voidforge-sync] Listening on {HOST}:{PORT} (data: {DATA_DIR})\n")
    sys.stdout.flush()
    httpd.serve_forever()


if __name__ == "__main__":
    main()
