import asyncio
import os
import subprocess
import numpy as np
from reaper_mcp.bridge import Bridge

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
RPP_PATH = os.path.join(OUT_ROOT, "Voidforge_145_Recreation.rpp")
WAV_PATH = os.path.join(OUT_ROOT, "Voidforge_145_Recreation.wav")
MP3_PATH = os.path.join(OUT_ROOT, "Voidforge_145_Recreation.mp3")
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

# 4 minimal, ultra-pure, submerged hollow Vital layers matching the 1:45 Inside OST timbre:
# Heavy low-pass filtering -> pure hollow organ/bone-conduction warmth, ultra-wide dark reverb, long smooth releases
TRACKS = [
    {
        # Track 0: Hollow F2-C3-F3-C4 Open-Fifth Drone (the haunting submerged bed)
        "name": "01 Hollow F-C Fifth Drone",
        "volume_db": -9.0,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.72, "osc1_uni_v": 0.25, "osc1_uni_d": 0.14, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.48, "osc2_tr": 0.50, "osc2_uni_v": 0.20, "osc2_uni_d": 0.12, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.36, "flt1_res": 0.08, "flt1_drv": 0.06, "flt1_mix": 1.0,
            "env1_atk": 0.68, "env1_dec": 0.60, "env1_sus": 0.92, "env1_rel": 0.84,
            "cho_on": 1.0, "cho_mix": 0.58, "cho_freq": 0.16,
            "rev_on": 1.0, "rev_mix": 0.66, "rev_size": 0.94, "rev_dec": 0.86, "rev_pre_hi": 0.40,
            "del_on": 0.0,
            "vol": 0.74,
        },
    },
    {
        # Track 1: The Signature Db4/C4 Half-Step Swell (blooms +7 dB with Ab4 overtone)
        "name": "02 Db4-C4 Tension Swell",
        "volume_db": -7.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.78, "osc1_uni_v": 0.35, "osc1_uni_d": 0.18, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.36, "osc2_tr": 0.5833, "osc2_uni_v": 0.25, "osc2_uni_d": 0.15, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.43, "flt1_res": 0.16, "flt1_drv": 0.14, "flt1_mix": 1.0,
            "env1_atk": 0.72, "env1_dec": 0.60, "env1_sus": 0.90, "env1_rel": 0.85,
            "cho_on": 1.0, "cho_mix": 0.62, "cho_freq": 0.18,
            "rev_on": 1.0, "rev_mix": 0.68, "rev_size": 0.94, "rev_dec": 0.88, "rev_pre_hi": 0.42,
            "del_on": 0.0,
            "vol": 0.76,
        },
    },
    {
        # Track 2: Deep F2 / G1 (49 Hz) Cavernous Sub Bass
        "name": "03 Deep F2-G1 Sub Rumble",
        "volume_db": -6.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.88, "osc1_uni_v": 0.0, "osc1_spread": 0.0, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.24, "flt1_res": 0.04, "flt1_drv": 0.12, "flt1_mix": 1.0,
            "env1_atk": 0.62, "env1_dec": 0.55, "env1_sus": 0.96, "env1_rel": 0.82,
            "cho_on": 0.0, "rev_on": 0.0, "del_on": 0.0,
            "vol": 0.78,
        },
    },
    {
        # Track 3: High Eerie Shimmer (the 1:40-1:44 ghostly breath before the drop)
        "name": "04 Ghostly Breath Shimmer",
        "volume_db": -16.0,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.55, "osc1_uni_v": 0.40, "osc1_uni_d": 0.30, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.48, "flt1_res": 0.12, "flt1_drv": 0.04, "flt1_mix": 1.0,
            "env1_atk": 0.74, "env1_dec": 0.60, "env1_sus": 0.75, "env1_rel": 0.86,
            "cho_on": 1.0, "cho_mix": 0.65, "cho_freq": 0.15,
            "rev_on": 1.0, "rev_mix": 0.78, "rev_size": 0.95, "rev_dec": 0.90, "rev_pre_hi": 0.46,
            "del_on": 0.0,
            "vol": 0.68,
        },
    },
]

# Timeline mapped directly from 1:40 - 2:45 (65s) + 19s natural fade-out = 84s total
TOTAL_LEN = 84.0

def build_exact_145_notes():
    """Exact transcription of 1:40 - 2:45 from Inside OST.mkv (t=0 corresponds to 1:40)."""
    # 0=HollowFifth, 1=Db4C4Swell, 2=DeepSub, 3=GhostlyShimmer
    n = {0: [], 1: [], 2: [], 3: []}

    def add(t_idx, pitches, start, dur, vel=82):
        for p in pitches:
            n[t_idx].append({"pitch": p, "start": start, "end": start + dur, "velocity": vel})

    # 0:00 - 0:06 (1:40 - 1:46): Ghostly distant high shimmer before the F-C drop
    add(3, [72, 73], 0.5, 6.0, vel=58)

    # 0:06 - 0:16 (1:46 - 1:56): Hollow F2 - C3 - F3 - C4 open-fifth entrance
    add(2, [41], 6.0, 10.0, vel=82)                # F2 sub
    add(0, [48, 53, 60], 6.0, 10.0, vel=80)        # C3, F3, C4 hollow fifth

    # 0:16 - 0:23 (1:56 - 2:03): SIGNATURE SWELL #1 — Db4 (61) rubbing against C4 (60) + Ab4 (68)
    add(2, [41], 16.0, 7.0, vel=76)
    add(0, [48, 53], 16.0, 7.0, vel=74)
    add(1, [60, 61], 15.5, 7.5, vel=96)            # C4 + Db4 half-step swell (+7 dB!)
    add(1, [68], 17.0, 5.5, vel=68)                # Ab4 haunting overtone

    # 0:23 - 0:32 (2:03 - 2:12): Resolve back to hollow F2 - C3 - F3 - C4
    add(2, [41], 23.0, 9.0, vel=80)
    add(0, [48, 53, 60], 23.0, 9.0, vel=78)

    # 0:32 - 0:36 (2:12 - 2:16): Mid-cycle softer Db4 echo
    add(2, [41], 32.0, 4.5, vel=78)
    add(0, [48, 53, 60], 32.0, 4.5, vel=76)
    add(1, [61], 32.0, 4.0, vel=78)

    # 0:36 - 0:48 (2:16 - 2:28): Hollow F2 - C3 - F3 - C4 breathing
    add(2, [41], 36.5, 11.5, vel=80)
    add(0, [48, 53, 60], 36.5, 11.5, vel=78)

    # 0:48 - 0:55 (2:28 - 2:35): SIGNATURE SWELL #2 — Db4 (61) + C4 (60) + Ab4 (68)
    add(2, [41], 48.0, 7.0, vel=78)
    add(0, [48, 53], 48.0, 7.0, vel=76)
    add(1, [60, 61], 47.5, 7.5, vel=98)
    add(1, [68], 49.0, 5.5, vel=72)

    # 0:55 - 1:07 (2:35 - 2:47): COLOSSAL G1 (49 Hz, MIDI 31) + G2 (43) sub rumble & eerie low cluster
    add(2, [31], 55.5, 12.5, vel=96)               # G1 (49 Hz) deep floor drop!
    add(0, [43, 46], 56.5, 11.0, vel=72)           # G2 + Bb2 dark hollow resolve
    # All notes end by 1:08 -> 16 full seconds of natural cathedral decay to 1:24 (84s)!

    return n

async def main():
    b = Bridge()
    print("Connected to REAPER:", await b.request("ping"))

    # Clear project
    state = await b.request("project_state", {})
    existing = [t["index"] for t in state.get("tracks", [])]
    if existing:
        await b.request("delete_tracks", {"tracks": existing})
    for m in state.get("markers", []):
        await b.request("delete_marker", {"id": m["id"], "region": m.get("region", False)})

    await b.request("set_tempo", {"bpm": 60.0})

    # Create 4 Vital tracks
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

    comp = build_exact_145_notes()
    for i in range(4):
        item = await b.request("create_midi_item", {
            "track": t_indices[i],
            "start": 0.0,
            "end": TOTAL_LEN,
            "name": TRACKS[i]["name"],
        })
        await b.request("add_midi_notes", {"item": item["guid"], "relative": False, "notes": comp[i]})

    for pos, name in [
        (0.0, "1:40 Ghostly Breath"),
        (6.0, "1:46 Hollow F-C Fifth"),
        (16.0, "1:56 Db4-C4 Swell #1"),
        (32.0, "2:12 Db4 Echo"),
        (48.0, "2:28 Db4-C4 Swell #2"),
        (55.5, "2:35 Deep G1 Sub Drop"),
        (68.0, "Natural Fade-Out"),
        (84.0, "END"),
    ]:
        await b.request("add_marker", {"position": pos, "name": name})

    await b.request("call", {"fn": "Main_SaveProjectEx", "args": [0, RPP_PATH, 0]})
    print(f"Saved: {RPP_PATH}")

    if os.path.exists(WAV_PATH):
        os.remove(WAV_PATH)

    print("Rendering Voidforge_145_Recreation.wav (24-bit / 48 kHz)...", flush=True)
    await b.request("render", {
        "directory": OUT_ROOT,
        "name": "Voidforge_145_Recreation",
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

    # Verify audio quality, spectrum, and fade-out
    raw = subprocess.check_output(["ffmpeg", "-v", "error", "-i", WAV_PATH, "-f", "f32le", "-ac", "2", "-ar", "48000", "-"])
    x = np.frombuffer(raw, dtype=np.float32).reshape(-1, 2)
    peak = 20 * np.log10(np.max(np.abs(x)) + 1e-12)
    rms = 20 * np.log10(np.sqrt(np.mean(x**2)) + 1e-12)
    M = 0.5 * (x[:, 0] + x[:, 1]); S = 0.5 * (x[:, 0] - x[:, 1])
    width = np.sqrt(np.mean(S**2)) / (np.sqrt(np.mean(M**2)) + 1e-12)
    print(f"\n=== VERIFICATION: Voidforge_145_Recreation.wav ===")
    print(f"Peak={peak:.1f} dBFS | RMS={rms:.1f} dBFS | Width={width:.2f}")
    for t in range(0, int(TOTAL_LEN), 12):
        seg = x[t*48000:(t+12)*48000]
        p_seg = 20 * np.log10(np.max(np.abs(seg)) + 1e-12)
        r_seg = 20 * np.log10(np.sqrt(np.mean(seg**2)) + 1e-12)
        print(f"  {t//60}:{t%60:02d}-{(t+12)//60}:{(t+12)%60:02d} | Peak={p_seg:6.1f} dB | RMS={r_seg:6.1f} dB")

asyncio.run(main())
