import asyncio
import os
import subprocess
import numpy as np
from reaper_mcp.bridge import Bridge

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
os.makedirs(OUT_ROOT, exist_ok=True)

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

async def build_and_render(b, name, tracks_spec, notes_by_track, markers, total_len):
    rpp_path = os.path.join(OUT_ROOT, f"{name}.rpp")
    wav_path = os.path.join(OUT_ROOT, f"{name}.wav")
    mp3_path = os.path.join(OUT_ROOT, f"{name}.mp3")

    # Clear project
    state = await b.request("project_state", {})
    existing = [t["index"] for t in state.get("tracks", [])]
    if existing:
        await b.request("delete_tracks", {"tracks": existing})
    for m in state.get("markers", []):
        await b.request("delete_marker", {"id": m["id"], "region": m.get("region", False)})

    await b.request("set_tempo", {"bpm": 60.0})

    t_indices = []
    for spec in tracks_spec:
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
        if spec.get("outer_reverb"):
            await b.request("add_fx", {"track": idx, "name": "ReaVerbate"})
            # ReaVerbate params: 0=Wet, 1=Dry, 2=Room size, 3=Dampening, 4=Stereo width
            await b.request("set_fx_params", {
                "track": idx, "fx": 2,
                "params": [
                    {"param": 0, "value": 0.42},
                    {"param": 1, "value": 0.78},
                    {"param": 2, "value": 0.95},
                    {"param": 3, "value": 0.58},
                    {"param": 4, "value": 1.00},
                ],
            })

    for i, t_notes in notes_by_track.items():
        if not t_notes:
            continue
        item = await b.request("create_midi_item", {
            "track": t_indices[i],
            "start": 0.0,
            "end": total_len,
            "name": tracks_spec[i]["name"],
        })
        await b.request("add_midi_notes", {"item": item["guid"], "relative": False, "notes": t_notes})

    for pos, label in markers:
        await b.request("add_marker", {"position": pos, "name": label})

    await b.request("call", {"fn": "Main_SaveProjectEx", "args": [0, rpp_path, 0]})
    if os.path.exists(wav_path):
        os.remove(wav_path)

    print(f"Rendering {name}.wav ({total_len}s)...", flush=True)
    await b.request("render", {
        "directory": OUT_ROOT,
        "name": name,
        "start": 0.0,
        "end": total_len,
        "sample_rate": 48000,
        "channels": 2,
        "bit_depth": 24,
    }, timeout=120.0)

    subprocess.run(
        ["ffmpeg", "-y", "-v", "error", "-i", wav_path, "-codec:a", "libmp3lame", "-b:a", "320k", mp3_path],
        check=True,
    )

    raw = subprocess.check_output(["ffmpeg", "-v", "error", "-i", wav_path, "-f", "f32le", "-ac", "2", "-ar", "48000", "-"])
    x = np.frombuffer(raw, dtype=np.float32).reshape(-1, 2)
    peak = 20 * np.log10(np.max(np.abs(x)) + 1e-12)
    rms = 20 * np.log10(np.sqrt(np.mean(x**2)) + 1e-12)
    M = 0.5 * (x[:, 0] + x[:, 1]); S = 0.5 * (x[:, 0] - x[:, 1])
    width = np.sqrt(np.mean(S**2)) / (np.sqrt(np.mean(M**2)) + 1e-12)
    tail_rms = 20 * np.log10(np.sqrt(np.mean(x[-48000*10:]**2)) + 1e-12)
    print(f"  VERIFIED {name}: Peak={peak:.1f} dBFS | RMS={rms:.1f} dBFS | Width={width:.2f} | Final10s RMS={tail_rms:.1f} dB", flush=True)


async def main():
    b = Bridge()
    print("Connected to REAPER:", await b.request("ping"))

    # =========================================================================
    # 1. Voidforge_145_OpenWorld (88s: 68s music + 20s vast natural fade-out)
    # =========================================================================
    tracks_145 = [
        {
            "name": "01 Hollow F-C Open Fifth",
            "volume_db": -9.0,
            "outer_reverb": True,
            "params": {
                "osc1_on": 1.0, "osc1_lvl": 0.72, "osc1_uni_v": 0.35, "osc1_uni_d": 0.16, "osc1_spread": 1.0, "osc1_dest": 0.0,
                "osc2_on": 1.0, "osc2_lvl": 0.46, "osc2_tr": 0.50, "osc2_uni_v": 0.28, "osc2_uni_d": 0.14, "osc2_spread": 1.0, "osc2_dest": 0.0,
                "flt1_on": 1.0, "flt1_cut": 0.39, "flt1_res": 0.08, "flt1_drv": 0.06, "flt1_mix": 1.0,
                "env1_atk": 0.72, "env1_dec": 0.60, "env1_sus": 0.92, "env1_rel": 0.88,
                "cho_on": 1.0, "cho_mix": 0.64, "cho_freq": 0.14,
                "del_on": 1.0, "del_mix": 0.22, "del_fb": 0.55,
                "rev_on": 1.0, "rev_mix": 0.76, "rev_size": 0.98, "rev_dec": 0.93, "rev_pre_hi": 0.50,
                "vol": 0.74,
            },
        },
        {
            "name": "02 Db4-C4 Vast Swell",
            "volume_db": -7.5,
            "outer_reverb": True,
            "params": {
                "osc1_on": 1.0, "osc1_lvl": 0.78, "osc1_uni_v": 0.42, "osc1_uni_d": 0.18, "osc1_spread": 1.0, "osc1_dest": 0.0,
                "osc2_on": 1.0, "osc2_lvl": 0.38, "osc2_tr": 0.5833, "osc2_uni_v": 0.30, "osc2_uni_d": 0.16, "osc2_spread": 1.0, "osc2_dest": 0.0,
                "flt1_on": 1.0, "flt1_cut": 0.45, "flt1_res": 0.15, "flt1_drv": 0.12, "flt1_mix": 1.0,
                "env1_atk": 0.75, "env1_dec": 0.60, "env1_sus": 0.90, "env1_rel": 0.90,
                "cho_on": 1.0, "cho_mix": 0.66, "cho_freq": 0.16,
                "del_on": 1.0, "del_mix": 0.25, "del_fb": 0.58,
                "rev_on": 1.0, "rev_mix": 0.78, "rev_size": 0.98, "rev_dec": 0.94, "rev_pre_hi": 0.52,
                "vol": 0.76,
            },
        },
        {
            "name": "03 Deep F2-G1 Sub Floor",
            "volume_db": -6.5,
            "outer_reverb": False,
            "params": {
                "osc1_on": 1.0, "osc1_lvl": 0.88, "osc1_uni_v": 0.0, "osc1_spread": 0.0, "osc1_dest": 0.0,
                "osc2_on": 0.0,
                "flt1_on": 1.0, "flt1_cut": 0.25, "flt1_res": 0.04, "flt1_drv": 0.10, "flt1_mix": 1.0,
                "env1_atk": 0.66, "env1_dec": 0.55, "env1_sus": 0.96, "env1_rel": 0.86,
                "cho_on": 0.0, "rev_on": 0.0, "del_on": 0.0,
                "vol": 0.78,
            },
        },
        {
            "name": "04 Lonely Horizon Air",
            "volume_db": -16.5,
            "outer_reverb": True,
            "params": {
                "osc1_on": 1.0, "osc1_lvl": 0.58, "osc1_uni_v": 0.48, "osc1_uni_d": 0.34, "osc1_spread": 1.0, "osc1_dest": 0.0,
                "osc2_on": 0.0,
                "flt1_on": 1.0, "flt1_cut": 0.52, "flt1_res": 0.10, "flt1_drv": 0.02, "flt1_mix": 1.0,
                "env1_atk": 0.78, "env1_dec": 0.60, "env1_sus": 0.82, "env1_rel": 0.92,
                "cho_on": 1.0, "cho_mix": 0.70, "cho_freq": 0.12,
                "del_on": 1.0, "del_mix": 0.28, "del_fb": 0.60,
                "rev_on": 1.0, "rev_mix": 0.84, "rev_size": 0.98, "rev_dec": 0.95, "rev_pre_hi": 0.54,
                "vol": 0.70,
            },
        },
    ]

    n145 = {0: [], 1: [], 2: [], 3: []}
    def add145(t_idx, pitches, st, dur, vel=82):
        for p in pitches:
            n145[t_idx].append({"pitch": p, "start": st, "end": st + dur, "velocity": vel})

    # Vast lonely horizon shimmer throughout (F4 + C5 ultra-quiet distant air)
    add145(3, [72, 73], 0.5, 6.0, vel=60)
    add145(3, [65, 72], 8.0, 56.0, vel=48)
    # Exact 1:45 harmonic progression
    add145(2, [41], 6.0, 10.0, vel=82); add145(0, [48, 53, 60], 6.0, 10.0, vel=80)
    add145(2, [41], 16.0, 7.0, vel=76); add145(0, [48, 53], 16.0, 7.0, vel=74)
    add145(1, [60, 61], 15.5, 7.5, vel=96); add145(1, [68], 17.0, 5.5, vel=70)
    add145(2, [41], 23.0, 9.0, vel=80); add145(0, [48, 53, 60], 23.0, 9.0, vel=78)
    add145(2, [41], 32.0, 4.5, vel=78); add145(0, [48, 53, 60], 32.0, 4.5, vel=76); add145(1, [61], 32.0, 4.0, vel=78)
    add145(2, [41], 36.5, 11.5, vel=80); add145(0, [48, 53, 60], 36.5, 11.5, vel=78)
    add145(2, [41], 48.0, 7.0, vel=78); add145(0, [48, 53], 48.0, 7.0, vel=76)
    add145(1, [60, 61], 47.5, 7.5, vel=98); add145(1, [68], 49.0, 5.5, vel=74)
    add145(2, [31], 55.5, 12.5, vel=96); add145(0, [43, 46], 56.5, 11.0, vel=72)

    await build_and_render(
        b, "Voidforge_145_OpenWorld", tracks_145, n145,
        [(0.0, "Horizon Breath"), (6.0, "Hollow F-C Fifth"), (16.0, "Db4-C4 Vast Swell #1"),
         (48.0, "Db4-C4 Vast Swell #2"), (55.5, "Deep G1 Sub Drop"), (68.0, "20s Natural Fade-Out"), (88.0, "END")],
        88.0,
    )

    # =========================================================================
    # 2. Voidforge_2238_OpenWorld (100s: 80s music + 20s vast natural fade-out)
    # =========================================================================
    tracks_2238 = [
        {
            "name": "01 Open Submerged Organ",
            "volume_db": -8.5,
            "outer_reverb": True,
            "params": {
                "osc1_on": 1.0, "osc1_lvl": 0.74, "osc1_uni_v": 0.42, "osc1_uni_d": 0.16, "osc1_spread": 1.0, "osc1_dest": 0.0,
                "osc2_on": 1.0, "osc2_lvl": 0.44, "osc2_tr": 0.50, "osc2_uni_v": 0.30, "osc2_uni_d": 0.14, "osc2_spread": 1.0, "osc2_dest": 0.0,
                "flt1_on": 1.0, "flt1_cut": 0.40, "flt1_res": 0.10, "flt1_drv": 0.08, "flt1_mix": 1.0,
                "env1_atk": 0.72, "env1_dec": 0.60, "env1_sus": 0.92, "env1_rel": 0.88,
                "cho_on": 1.0, "cho_mix": 0.66, "cho_freq": 0.14,
                "del_on": 1.0, "del_mix": 0.22, "del_fb": 0.56,
                "rev_on": 1.0, "rev_mix": 0.76, "rev_size": 0.98, "rev_dec": 0.93, "rev_pre_hi": 0.48,
                "vol": 0.74,
            },
        },
        {
            "name": "02 Distant Veiled Harmony",
            "volume_db": -9.5,
            "outer_reverb": True,
            "params": {
                "osc1_on": 1.0, "osc1_lvl": 0.70, "osc1_uni_v": 0.36, "osc1_uni_d": 0.15, "osc1_spread": 1.0, "osc1_dest": 0.0,
                "osc2_on": 0.0,
                "flt1_on": 1.0, "flt1_cut": 0.44, "flt1_res": 0.12, "flt1_drv": 0.06, "flt1_mix": 1.0,
                "env1_atk": 0.70, "env1_dec": 0.60, "env1_sus": 0.88, "env1_rel": 0.90,
                "cho_on": 1.0, "cho_mix": 0.66, "cho_freq": 0.16,
                "del_on": 1.0, "del_mix": 0.26, "del_fb": 0.58,
                "rev_on": 1.0, "rev_mix": 0.80, "rev_size": 0.98, "rev_dec": 0.94, "rev_pre_hi": 0.50,
                "vol": 0.72,
            },
        },
        {
            "name": "03 Warm G2 Bass Anchor",
            "volume_db": -8.0,
            "outer_reverb": False,
            "params": {
                "osc1_on": 1.0, "osc1_lvl": 0.82, "osc1_uni_v": 0.15, "osc1_uni_d": 0.08, "osc1_spread": 0.45, "osc1_dest": 0.0,
                "osc2_on": 0.0,
                "flt1_on": 1.0, "flt1_cut": 0.29, "flt1_res": 0.04, "flt1_drv": 0.08, "flt1_mix": 1.0,
                "env1_atk": 0.68, "env1_dec": 0.55, "env1_sus": 0.94, "env1_rel": 0.86,
                "cho_on": 0.0,
                "rev_on": 1.0, "rev_mix": 0.42, "rev_size": 0.88, "rev_dec": 0.78, "rev_pre_hi": 0.38,
                "del_on": 0.0,
                "vol": 0.76,
            },
        },
        {
            "name": "04 Lonely Horizon Air",
            "volume_db": -17.0,
            "outer_reverb": True,
            "params": {
                "osc1_on": 1.0, "osc1_lvl": 0.56, "osc1_uni_v": 0.48, "osc1_uni_d": 0.34, "osc1_spread": 1.0, "osc1_dest": 0.0,
                "osc2_on": 0.0,
                "flt1_on": 1.0, "flt1_cut": 0.50, "flt1_res": 0.10, "flt1_drv": 0.02, "flt1_mix": 1.0,
                "env1_atk": 0.78, "env1_dec": 0.60, "env1_sus": 0.82, "env1_rel": 0.92,
                "cho_on": 1.0, "cho_mix": 0.70, "cho_freq": 0.12,
                "del_on": 1.0, "del_mix": 0.28, "del_fb": 0.60,
                "rev_on": 1.0, "rev_mix": 0.84, "rev_size": 0.98, "rev_dec": 0.95, "rev_pre_hi": 0.52,
                "vol": 0.70,
            },
        },
    ]

    n2238 = {0: [], 1: [], 2: [], 3: []}
    def add2238(t_idx, pitches, st, dur, vel=80):
        for p in pitches:
            n2238[t_idx].append({"pitch": p, "start": st, "end": st + dur, "velocity": vel})

    # Lonely distant C-minor horizon air (G4 + D5 ultra-soft)
    add2238(3, [67, 74], 1.0, 74.0, vel=46)
    # Exact 22:38 harmonic progression
    add2238(2, [43], 0.5, 9.5, vel=64); add2238(0, [55], 2.0, 8.0, vel=58); add2238(1, [62], 1.0, 9.0, vel=68); add2238(1, [60], 2.0, 4.0, vel=52)
    add2238(2, [43], 10.0, 6.0, vel=62); add2238(0, [51], 10.5, 5.5, vel=68); add2238(1, [60, 63], 10.0, 6.0, vel=74)
    add2238(2, [43, 48], 16.0, 8.0, vel=80); add2238(0, [55, 51], 16.0, 8.0, vel=90); add2238(1, [62, 60], 16.5, 7.5, vel=76)
    add2238(2, [43], 24.0, 8.0, vel=64); add2238(0, [51, 55], 24.0, 8.0, vel=70); add2238(1, [60, 63], 26.0, 6.0, vel=68); add2238(1, [62], 28.0, 4.0, vel=64)
    add2238(2, [43, 48], 32.0, 12.0, vel=82); add2238(0, [55], 32.0, 7.0, vel=88); add2238(0, [51], 38.0, 6.0, vel=86); add2238(1, [60], 32.5, 6.5, vel=80)
    add2238(2, [43], 44.0, 12.0, vel=82); add2238(0, [55, 48], 46.0, 10.0, vel=74); add2238(1, [62], 44.0, 12.0, vel=86); add2238(1, [60], 46.0, 4.0, vel=68)
    add2238(0, [51], 56.0, 8.0, vel=74); add2238(0, [50], 61.5, 3.0, vel=76); add2238(1, [60, 63], 57.5, 5.0, vel=72); add2238(1, [62], 60.0, 4.0, vel=70)
    add2238(2, [43, 48], 64.0, 10.0, vel=88); add2238(0, [55, 51], 64.0, 10.0, vel=98); add2238(1, [63, 60], 65.5, 8.5, vel=74)
    add2238(2, [43], 74.0, 6.0, vel=66); add2238(0, [51, 55], 74.0, 6.0, vel=62); add2238(1, [60, 63, 62], 74.5, 5.5, vel=64)

    await build_and_render(
        b, "Voidforge_2238_OpenWorld", tracks_2238, n2238,
        [(0.0, "G2-D4 Horizon Emergence"), (10.0, "C Minor Sigh"), (16.0, "Emotional Bloom #1"),
         (32.0, "Emotional Bloom #2"), (44.0, "D4-G2 Return"), (64.0, "Warm G3-Eb3 Climax"), (80.0, "20s Natural Fade-Out"), (100.0, "END")],
        100.0,
    )

asyncio.run(main())
