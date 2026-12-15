# Voidforge Sync Server

Lightweight, zero-dependency Python 3 save backup and cross-session sync service for **Voidforge** (Windows & Android).

## Features
- Atomic save persistence (`latest.json`) + rolling revisioned backups (`backups/rev_XXXXXX_*.json`).
- Optimistic concurrency (`baseRevision`) and anti-regression / anti-starter-overwrite guards so a fresh install never overwrites an established save.
- Optional `X-Sync-Key` authentication via `VOIDFORGE_SYNC_KEY`.

## Running Manually
```bash
export VOIDFORGE_SYNC_HOST=0.0.0.0
export VOIDFORGE_SYNC_PORT=8799
export VOIDFORGE_SYNC_DATA_DIR=/var/lib/voidforge-sync
python3 server.py
```

## Reverse Proxy (Caddy Example)
```caddyfile
voidforge.local {
    reverse_proxy 127.0.0.1:8799
}
```

Or enter `192.168.1.50:8799` (or your LAN hostname) directly in Voidforge's **Settings -> Cloud Sync** panel on both Windows and Android.
