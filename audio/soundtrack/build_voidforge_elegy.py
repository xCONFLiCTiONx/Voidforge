import asyncio
import os
import subprocess
import numpy as np
from reaper_mcp.bridge import Bridge

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
NAME = "Voidforge_Elegy_of_the_Void"
RPP_PATH = os.path.join(OUT_ROOT, f"{NAME}.rpp")
WAV_PATH = os.path.join(OUT_ROOT, f"{NAME}.wav")
MP3_PATH = os.path.join(OUT_ROOT, f"{NAME}.mp3")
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

TRACKS = [
    {
        "name": "01 Hollow E-B Open Organ",
        "volume_db": -13.5,
        "outer_reverb": True,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.72, "osc1_uni_v": 0.38, "osc1_uni_d": 0.16, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.46, "osc2_tr": 0.50, "osc2_uni_v": 0.28, "osc2_uni_d": 0.14, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.39, "flt1_res": 0.09, "flt1_drv": 0.07, "flt1_mix": 1.0,
            "env1_atk": 0.74, "env1_dec": 0.60, "env1_sus": 0.92, "env1_rel": 0.90,
            "cho_on": 1.0, "cho_mix": 0.65, "cho_freq": 0.14,
            "del_on": 1.0, "del_mix": 0.22, "del_fb": 0.56,
            "rev_on": 1.0, "rev_mix": 0.78, "rev_size": 0.98, "rev_dec": 0.94, "rev_pre_hi": 0.48,
            "vol": 0.74,
        },
    },
    {
        "name": "02 Half-Step Tension Swell",
        "volume_db": -12.0,
        "outer_reverb": True,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.76, "osc1_uni_v": 0.42, "osc1_uni_d": 0.18, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.38, "osc2_tr": 0.5833, "osc2_uni_v": 0.30, "osc2_uni_d": 0.16, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.45, "flt1_res": 0.15, "flt1_drv": 0.12, "flt1_mix": 1.0,
            "env1_atk": 0.76, "env1_dec": 0.60, "env1_sus": 0.90, "env1_rel": 0.91,
            "cho_on": 1.0, "cho_mix": 0.66, "cho_freq": 0.16,
            "del_on": 1.0, "del_mix": 0.26, "del_fb": 0.58,
            "rev_on": 1.0, "rev_mix": 0.80, "rev_size": 0.98, "rev_dec": 0.95, "rev_pre_hi": 0.52,
            "vol": 0.75,
        },
    },
    {
        "name": "03 Colossal E1-C1 Sub Floor",
        "volume_db": -11.0,
        "outer_reverb": False,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.88, "osc1_uni_v": 0.0, "osc1_spread": 0.0, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.25, "flt1_res": 0.04, "flt1_drv": 0.10, "flt1_mix": 1.0,
            "env1_atk": 0.68, "env1_dec": 0.55, "env1_sus": 0.96, "env1_rel": 0.88,
            "cho_on": 0.0, "rev_on": 0.0, "del_on": 0.0,
            "vol": 0.78,
        },
    },
    {
        "name": "04 Distant Veiled Solitude",
        "volume_db": -14.0,
        "outer_reverb": True,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.68, "osc1_uni_v": 0.26, "osc1_uni_d": 0.14, "osc1_spread": 0.95, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.48, "flt1_res": 0.12, "flt1_drv": 0.05, "flt1_mix": 1.0,
            "env1_atk": 0.62, "env1_dec": 0.60, "env1_sus": 0.72, "env1_rel": 0.92,
            "cho_on": 1.0, "cho_mix": 0.55, "cho_freq": 0.15,
            "del_on": 1.0, "del_mix": 0.30, "del_fb": 0.62,
            "rev_on": 1.0, "rev_mix": 0.82, "rev_size": 0.98, "rev_dec": 0.95, "rev_pre_hi": 0.50,
            "vol": 0.72,
        },
    },
    {
        "name": "05 Vast Lonely Horizon Air",
        "volume_db": -20.5,
        "outer_reverb": True,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.56, "osc1_uni_v": 0.50, "osc1_uni_d": 0.36, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.52, "flt1_res": 0.10, "flt1_drv": 0.02, "flt1_mix": 1.0,
            "env1_atk": 0.80, "env1_dec": 0.60, "env1_sus": 0.84, "env1_rel": 0.94,
            "cho_on": 1.0, "cho_mix": 0.72, "cho_freq": 0.12,
            "del_on": 1.0, "del_mix": 0.28, "del_fb": 0.60,
            "rev_on": 1.0, "rev_mix": 0.86, "rev_size": 0.98, "rev_dec": 0.96, "rev_pre_hi": 0.54,
            "vol": 0.70,
        },
    },
]

TOTAL_LEN = 144.0  # 2:24 total (last 24s = pure natural cathedral fade-out)

def build_elegy():
    """Original 4-act Voidforge signature piece in E minor / E Phrygian."""
    # 0=HollowOrgan, 1=TensionSwell, 2=SubFloor, 3=VeiledSolitude, 4=HorizonAir
    n = {i: [] for i in range(5)}

    def add(t_idx, pitches, st, dur, vel=80):
        for p in pitches:
            n[t_idx].append({"pitch": p, "start": st, "end": st + dur, "velocity": vel})

    # Vast lonely horizon air (B4 + E5) breathing softly through Acts I-III
    add(4, [71, 76], 0.5, 114.0, vel=48)

    # --- ACT I: Alone in the Dark (0:00 - 0:24) ---
    # Solitary hollow E2 - B2 - E3 open-fifth emergence
    add(2, [40], 4.0, 20.0, vel=72)                 # E2 sub
    add(0, [47, 52, 59], 5.0, 19.0, vel=72)         # B2, E3, B3 hollow fifth

    # --- ACT II: The Ache (0:24 - 1:04) ---
    # 0:24 - 0:34: Signature B3 (59) + C4 (60) half-step bloom with G4 (67) overtone!
    add(2, [40], 24.0, 10.0, vel=78)
    add(0, [47, 52], 24.0, 10.0, vel=74)
    add(1, [59, 60], 23.5, 10.5, vel=92)            # B3 + C4 half-step swell!
    add(1, [67], 25.5, 8.0, vel=68)                 # G4 distant shimmer

    # 0:34 - 0:44: Tender Cmaj7/G sigh (inspired by 22:38 warmth)
    add(2, [36], 34.0, 10.0, vel=80)                # C2 deep warmth
    add(0, [48, 55, 59], 34.0, 10.0, vel=82)        # C3, G3, B3
    add(1, [64, 60], 35.0, 9.0, vel=74)             # E4 + C4

    # 0:44 - 0:54: Am9 suspension (quiet, heartbreaking breath)
    add(2, [33], 44.0, 10.0, vel=74)                # A1
    add(0, [45, 52, 55], 44.0, 10.0, vel=76)        # A2, E3, G3
    add(1, [59, 60], 45.0, 9.0, vel=72)             # B3 + C4 tender rub

    # 0:54 - 1:04: Hollow E-B return (breathing before Act III)
    add(2, [40], 54.0, 10.0, vel=78)
    add(0, [47, 52, 59], 54.0, 10.0, vel=76)

    # --- ACT III: The Abyss Opens (1:04 - 1:44) ---
    # 1:04 - 1:16: Phrygian Fmaj7/E awe (F3 rubbing against E3!)
    add(2, [40], 64.0, 12.0, vel=84)
    add(0, [48, 53, 57], 64.0, 12.0, vel=84)        # C3, F3, A3 over E2!
    add(1, [60, 64], 64.5, 11.5, vel=88)            # C4 + E4 bloom

    # 1:16 - 1:28: Emotional Climax — B3 + C4 + G4 vast bloom over C2 -> B1
    add(2, [36], 76.0, 12.0, vel=88)                # C2
    add(0, [48, 55, 59], 76.0, 12.0, vel=88)        # C3, G3, B3
    add(1, [59, 60, 67], 76.0, 12.0, vel=96)        # Vast peak bloom!

    # 1:28 - 1:44: COLOSSAL E1 (41.2 Hz, MIDI 28) SUB FLOOR DROP!
    add(2, [28], 88.0, 16.0, vel=96)                # E1 (41.2 Hz)!!
    add(0, [40, 47, 52], 88.0, 16.0, vel=82)        # E2, B2, E3 cavernous resonance
    add(1, [59, 60], 90.0, 12.0, vel=80)            # Final echoing B3+C4 swell

    # Sparse, aching, human-paced original melody on Distant Veiled Solitude (Acts II-IV)
    melody = [
        (71, 36.0, 6.0, 66),  # B4
        (72, 43.0, 5.5, 68),  # C5
        (67, 50.0, 6.5, 64),  # G4
        (64, 66.0, 6.0, 72),  # E4
        (65, 73.0, 5.5, 76),  # F4 (Phrygian ache!)
        (64, 80.0, 7.0, 74),  # E4
        (71, 90.0, 8.0, 72),  # B4 soaring over the E1 sub drop
        (67, 100.0, 7.0, 64), # G4
        (64, 109.0, 9.0, 56), # E4 final solitary note
    ]
    for p, st, dur, vel in melody:
        n[3].append({"pitch": p, "start": st, "end": st + dur, "velocity": vel})

    # --- ACT IV: Dissolution (1:44 - 2:24) ---
    # 1:44 - 2:00: Receding to solitary hollow E2 - B2 - E3, then 24s pure natural cathedral decay!
    add(2, [40], 104.0, 14.0, vel=64)
    add(0, [47, 52], 104.0, 16.0, vel=62)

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
        if spec.get("outer_reverb"):
            await b.request("add_fx", {"track": idx, "name": "ReaVerbate"})
            await b.request("set_fx_params", {
                "track": idx, "fx": 2,
                "params": [
                    {"param": 0, "value": 0.44},
                    {"param": 1, "value": 0.76},
                    {"param": 2, "value": 0.96},
                    {"param": 3, "value": 0.56},
                    {"param": 4, "value": 1.00},
                ],
            })
        print(f"Created track {idx}: {spec['name']}")

    comp = build_elegy()
    for i in range(5):
        item = await b.request("create_midi_item", {
            "track": t_indices[i],
            "start": 0.0,
            "end": TOTAL_LEN,
            "name": TRACKS[i]["name"],
        })
        await b.request("add_midi_notes", {"item": item["guid"], "relative": False, "notes": comp[i]})

    for pos, label in [
        (0.0, "Act I - Alone in the Dark"),
        (24.0, "Act II - The Ache (B3-C4 Bloom)"),
        (64.0, "Act III - The Abyss Opens (Phrygian Awe)"),
        (88.0, "Colossal E1 (41 Hz) Sub Drop"),
        (104.0, "Act IV - Dissolution"),
        (120.0, "24s Natural Cathedral Fade-Out"),
        (144.0, "END"),
    ]:
        await b.request("add_marker", {"position": pos, "name": label})

    await b.request("call", {"fn": "Main_SaveProjectEx", "args": [0, RPP_PATH, 0]})
    if os.path.exists(WAV_PATH):
        os.remove(WAV_PATH)

    print(f"Rendering {NAME}.wav (24-bit / 48 kHz)...", flush=True)
    await b.request("render", {
        "directory": OUT_ROOT,
        "name": NAME,
        "start": 0.0,
        "end": TOTAL_LEN,
        "sample_rate": 48000,
        "channels": 2,
        "bit_depth": 24,
    }, timeout=150.0)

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
    tail_rms = 20 * np.log10(np.sqrt(np.mean(x[-48000*12:]**2)) + 1e-12)
    print(f"\n=== VERIFIED {NAME} ===")
    print(f"Peak={peak:.1f} dBFS | RMS={rms:.1f} dBFS | Width={width:.2f} | Final12s RMS={tail_rms:.1f} dB")

asyncio.run(main())
