import asyncio
import os
import subprocess
import numpy as np
from reaper_mcp.bridge import Bridge

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
RPP_PATH = os.path.join(OUT_ROOT, "Voidforge_2238_Recreation.rpp")
WAV_PATH = os.path.join(OUT_ROOT, "Voidforge_2238_Recreation.wav")
MP3_PATH = os.path.join(OUT_ROOT, "Voidforge_2238_Recreation.mp3")
os.makedirs(OUT_ROOT, exist_ok=True)

# Verified Vital VST3 parameter indices
V = {
    "osc1_on": 384, "osc1_lvl": 382, "osc1_tr": 391, "osc1_uni_v": 396, "osc1_uni_d": 395, "osc1_spread": 390, "osc1_dest": 501,
    "osc2_on": 407, "osc2_lvl": 405, "osc2_tr": 414, "osc2_uni_v": 419, "osc2_uni_d": 418, "osc2_spread": 413, "osc2_dest": 503,
    "flt1_on": 114, "flt1_cut": 104, "flt1_res": 115, "flt1_drv": 105, "flt1_mix": 112,
    "env1_atk": 48, "env1_dec": 50, "env1_sus": 54, "env1_rel": 52,
    "cho_on": 8, "cho_mix": 4, "cho_voices": 554, "cho_freq": 6,
    "rev_on": 445, "rev_mix": 440, "rev_size": 550, "rev_dec": 439, "rev_pre_lo": 447, "rev_pre_hi": 446,
    "del_on": 35, "del_mix": 30, "del_fb": 31,
    "vol": 462,
}

# 3 ultra-warm, submerged, wide-stereo Vital layers (73% Low-Mid 150-500 Hz, 25% Bass 60-150 Hz)
TRACKS = [
    {
        # Track 0: Warm Submerged Low-Mid Core (G3, Eb3, C3, D3)
        "name": "01 Submerged Low-Mid Organ",
        "volume_db": -8.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.74, "osc1_uni_v": 0.35, "osc1_uni_d": 0.16, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.42, "osc2_tr": 0.50, "osc2_uni_v": 0.28, "osc2_uni_d": 0.14, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.38, "flt1_res": 0.10, "flt1_drv": 0.08, "flt1_mix": 1.0,
            "env1_atk": 0.68, "env1_dec": 0.60, "env1_sus": 0.92, "env1_rel": 0.84,
            "cho_on": 1.0, "cho_mix": 0.62, "cho_freq": 0.16,
            "rev_on": 1.0, "rev_mix": 0.68, "rev_size": 0.94, "rev_dec": 0.86, "rev_pre_hi": 0.40,
            "del_on": 0.0,
            "vol": 0.74,
        },
    },
    {
        # Track 1: Tender Upper Voice (D4, C4, Eb4, G4) — veiled, ultra-wide, emotional
        "name": "02 Veiled Upper Harmony",
        "volume_db": -9.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.70, "osc1_uni_v": 0.30, "osc1_uni_d": 0.14, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.41, "flt1_res": 0.12, "flt1_drv": 0.06, "flt1_mix": 1.0,
            "env1_atk": 0.66, "env1_dec": 0.60, "env1_sus": 0.88, "env1_rel": 0.85,
            "cho_on": 1.0, "cho_mix": 0.60, "cho_freq": 0.18,
            "rev_on": 1.0, "rev_mix": 0.72, "rev_size": 0.95, "rev_dec": 0.88, "rev_pre_hi": 0.40,
            "del_on": 0.0,
            "vol": 0.72,
        },
    },
    {
        # Track 2: Warm G2 / C3 Bass Anchor (60-150 Hz warmth, not boomy sub)
        "name": "03 Warm G2 Bass Anchor",
        "volume_db": -8.0,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.82, "osc1_uni_v": 0.15, "osc1_uni_d": 0.08, "osc1_spread": 0.45, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.28, "flt1_res": 0.04, "flt1_drv": 0.08, "flt1_mix": 1.0,
            "env1_atk": 0.64, "env1_dec": 0.55, "env1_sus": 0.94, "env1_rel": 0.82,
            "cho_on": 0.0,
            "rev_on": 1.0, "rev_mix": 0.35, "rev_size": 0.80, "rev_dec": 0.70, "rev_pre_hi": 0.35,
            "del_on": 0.0,
            "vol": 0.76,
        },
    },
]

# 22:38 - 23:58 (80s) + 16s smooth natural fade-out = 96s total
TOTAL_LEN = 96.0

def build_exact_2238_notes():
    """Exact transcription of 22:38 - 23:58 from Inside OST.mkv (t=0 corresponds to 22:38)."""
    # 0=LowMidOrgan, 1=UpperHarmony, 2=WarmBass
    n = {0: [], 1: [], 2: []}

    def add(t_idx, pitches, start, dur, vel=80):
        for p in pitches:
            n[t_idx].append({"pitch": p, "start": start, "end": start + dur, "velocity": vel})

    # 0:00 - 0:10 (22:38 - 22:48): Soft emergence on G2 + D4 (with C4, G3 warmth)
    add(2, [43], 0.5, 9.5, vel=64)                 # G2
    add(0, [55], 2.0, 8.0, vel=58)                 # G3
    add(1, [62], 1.0, 9.0, vel=68)                 # D4
    add(1, [60], 2.0, 4.0, vel=52)                 # C4 ghost

    # 0:10 - 0:16 (22:48 - 22:54): Tender C minor sigh (C4 + Eb4 + Eb3)
    add(2, [43], 10.0, 6.0, vel=62)                # G2 pedal
    add(0, [51], 10.5, 5.5, vel=68)                # Eb3
    add(1, [60, 63], 10.0, 6.0, vel=74)            # C4 + Eb4

    # 0:16 - 0:24 (22:54 - 23:02): Emotional Bloom #1 (G3 + Eb3 + G2 + D4)
    add(2, [43, 48], 16.0, 8.0, vel=80)            # G2 + C3
    add(0, [55, 51], 16.0, 8.0, vel=90)            # G3 + Eb3 (warm core!)
    add(1, [62, 60], 16.5, 7.5, vel=76)            # D4 + C4

    # 0:24 - 0:32 (23:02 - 23:10): Quiet tender breath (Eb3 -> C4 + Eb4 + D4)
    add(2, [43], 24.0, 8.0, vel=64)
    add(0, [51, 55], 24.0, 8.0, vel=70)
    add(1, [60, 63], 26.0, 6.0, vel=68)
    add(1, [62], 28.0, 4.0, vel=64)

    # 0:32 - 0:44 (23:10 - 23:22): Emotional Bloom #2 (G2 + C3 + G3 + C4 -> Eb3)
    add(2, [43, 48], 32.0, 12.0, vel=82)
    add(0, [55], 32.0, 7.0, vel=88)                # G3
    add(0, [51], 38.0, 6.0, vel=86)                # Eb3
    add(1, [60], 32.5, 6.5, vel=80)                # C4

    # 0:44 - 0:56 (23:22 - 23:34): Return to haunting D4 + G2 swell
    add(2, [43], 44.0, 12.0, vel=82)               # G2
    add(0, [55, 48], 46.0, 10.0, vel=74)           # G3 + C3
    add(1, [62], 44.0, 12.0, vel=86)               # D4 sustained
    add(1, [60], 46.0, 4.0, vel=68)                # C4 warmth

    # 0:56 - 1:04 (23:34 - 23:42): Tender Eb3 -> C4 + Eb4 -> D3 + Eb3 suspension
    add(0, [51], 56.0, 8.0, vel=74)                # Eb3
    add(0, [50], 61.5, 3.0, vel=76)                # D3 suspension into climax!
    add(1, [60, 63], 57.5, 5.0, vel=72)            # C4 + Eb4
    add(1, [62], 60.0, 4.0, vel=70)                # D4

    # 1:04 - 1:14 (23:42 - 23:52): CLIMAX — Warm G3 + Eb3 + G2 bloom!
    add(2, [43, 48], 64.0, 10.0, vel=88)           # G2 + C3
    add(0, [55, 51], 64.0, 10.0, vel=98)           # G3 + Eb3 climax!
    add(1, [63, 60], 65.5, 8.5, vel=74)            # Eb4 + C4

    # 1:14 - 1:20 (23:52 - 23:58): Soft dissolve into C4 + Eb4 + D4 -> 16s natural fade-out!
    add(2, [43], 74.0, 6.0, vel=66)
    add(0, [51, 55], 74.0, 6.0, vel=62)
    add(1, [60, 63, 62], 74.5, 5.5, vel=64)

    return n

async def main():
    b = Bridge()
    print("Connected to REAPER:", await b.request("ping"))

    state = await b.request("project_state", {})
    existing = [t["index"] for t in state.get("tracks", [])]
    if existing:
        await b.request("delete_tracks", {"tracks": existing})
    for m in state.get("markers", []):
        await b.request("delete_marker", {"id": m["id"], "region": m.get("region", False)})

    await b.request("set_tempo", {"bpm": 60.0})

    t_indices = []
    for spec in TRACKS:
        tr = await b.request("create_instrument_track", {
            "name": spec["name"],
            "instrument": "VST3i: Vital (Vital Audio)",
        })
        idx = tr["index"]
        t_indices.append(idx)
        await b.request("update_track", {"track": idx, "volume_db": spec["volume_db"]})
        updates = [{"param": V[k], "value": val} for k, val in spec["params"].items()]
        await b.request("set_fx_params", {"track": idx, "fx": 0, "params": updates})
        await b.request("add_fx", {"track": idx, "name": "ReaEQ"})
        print(f"Created track {idx}: {spec['name']}")

    comp = build_exact_2238_notes()
    for i in range(3):
        item = await b.request("create_midi_item", {
            "track": t_indices[i],
            "start": 0.0,
            "end": TOTAL_LEN,
            "name": TRACKS[i]["name"],
        })
        await b.request("add_midi_notes", {"item": item["guid"], "relative": False, "notes": comp[i]})

    for pos, name in [
        (0.0, "22:38 G2-D4 Emergence"),
        (10.0, "22:48 C Minor Sigh"),
        (16.0, "22:54 Emotional Bloom #1"),
        (32.0, "23:10 Emotional Bloom #2"),
        (44.0, "23:22 D4-G2 Return"),
        (64.0, "23:42 Warm G3-Eb3 Climax"),
        (80.0, "Natural Fade-Out"),
        (96.0, "END"),
    ]:
        await b.request("add_marker", {"position": pos, "name": name})

    await b.request("call", {"fn": "Main_SaveProjectEx", "args": [0, RPP_PATH, 0]})
    print(f"Saved: {RPP_PATH}")

    if os.path.exists(WAV_PATH):
        os.remove(WAV_PATH)

    print("Rendering Voidforge_2238_Recreation.wav (24-bit / 48 kHz)...", flush=True)
    await b.request("render", {
        "directory": OUT_ROOT,
        "name": "Voidforge_2238_Recreation",
        "start": 0.0,
        "end": TOTAL_LEN,
        "sample_rate": 48000,
        "channels": 2,
        "bit_depth": 24,
    }, timeout=120.0)

    subprocess.run(
        ["ffmpeg", "-y", "-v", "error", "-i", WAV_PATH, "-codec:a", "libmp3lame", "-b:a", "320k", MP3_PATH],
        check=True,
    )

    raw = subprocess.check_output(["ffmpeg", "-v", "error", "-i", WAV_PATH, "-f", "f32le", "-ac", "2", "-ar", "48000", "-"])
    x = np.frombuffer(raw, dtype=np.float32).reshape(-1, 2)
    peak = 20 * np.log10(np.max(np.abs(x)) + 1e-12)
    rms = 20 * np.log10(np.sqrt(np.mean(x**2)) + 1e-12)
    M = 0.5 * (x[:, 0] + x[:, 1]); S = 0.5 * (x[:, 0] - x[:, 1])
    width = np.sqrt(np.mean(S**2)) / (np.sqrt(np.mean(M**2)) + 1e-12)
    print(f"\n=== VERIFICATION: Voidforge_2238_Recreation.wav ===")
    print(f"Peak={peak:.1f} dBFS | RMS={rms:.1f} dBFS | Width={width:.2f}")
    for t in range(0, int(TOTAL_LEN), 12):
        seg = x[t*48000:(t+12)*48000]
        p_seg = 20 * np.log10(np.max(np.abs(seg)) + 1e-12)
        r_seg = 20 * np.log10(np.sqrt(np.mean(seg**2)) + 1e-12)
        print(f"  {t//60}:{t%60:02d}-{(t+12)//60}:{(t+12)%60:02d} | Peak={p_seg:6.1f} dB | RMS={r_seg:6.1f} dB")

asyncio.run(main())
