"""Voidforge - "Velvet Abyss" (original, 3:16, E Dark Aeolian, 48 BPM).

Engineered specifically to maximize the 4 psychoacoustic "ear sex" triggers
identified from Inside OST (0:00-1:33, 1:47, 10:05, 10:40, 22:39):
  1. Close-voiced semitone & whole-tone rubs (F#4-G4, B3-C4, E4-F4) beating
     physically inside warm open-fifth / minor-add9 chords.
  2. Slow, liquid tape-style pitch drift (+-16-22 cents) across counter-panned voices.
  3. 360-degree skull/chest-resonant cocoon (90-480 Hz core, zero <55 Hz mud,
     zero >1.5 kHz harshness, stereo correlation ~ 0.00-0.08).
  4. Perpetual suspended ache: B2 pedal under Em(add9), Cmaj7(#11), Em(b6),
     Am(add9)/E, and Fmaj7(#11) — zero bells, zero percussion, zero foghorns.

Usage (REAPER open with reaper-mcp bridge running):
    C:\\Users\\Michael\\AppData\\Roaming\\uv\\tools\\reaper-mcp\\Scripts\\python.exe ^
        E:\\Voidforge\\audio\\soundtrack\\build_voidforge_velvet_abyss.py [--no-new-tab] [--no-render]
"""
import asyncio
import os
import subprocess
import sys

import numpy as np
from reaper_mcp.bridge import Bridge

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
BASENAME = "Voidforge_Velvet_Abyss"
RPP_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.rpp")
RAW_NAME = f"{BASENAME}_Raw"
RAW_WAV_PATH = os.path.join(OUT_ROOT, f"{RAW_NAME}.wav")
WAV_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.wav")
MP3_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.mp3")

TEMPO = 48.0
TOTAL_LEN = 196.0  # 3:16, last 16s pure velvet cathedral decay
VITAL = "VST3i: Vital (Vital Audio)"

V = {
    "osc1_on": 384, "osc1_lvl": 382, "osc1_tr": 391, "osc1_tune": 393,
    "osc1_uni_v": 396, "osc1_uni_d": 395, "osc1_spread": 390, "osc1_dest": 501,
    "osc2_on": 407, "osc2_lvl": 405, "osc2_tr": 414, "osc2_tune": 416,
    "osc2_uni_v": 419, "osc2_uni_d": 418, "osc2_spread": 413, "osc2_dest": 503,
    "osc3_on": 515,
    "flt1_on": 114, "flt1_cut": 104, "flt1_res": 115, "flt1_drv": 105,
    "flt1_mix": 112, "flt1_model": 113, "flt1_style": 116, "flt1_key": 111,
    "flt1_fx": 109, "flt1_fy": 110, "flt1_fres": 107, "flt1_blend": 102,
    "env1_atk": 48, "env1_dec": 50, "env1_sus": 54, "env1_rel": 52,
    "cho_on": 8, "cho_mix": 4, "cho_freq": 6,
    "rev_on": 445, "rev_mix": 440, "rev_size": 550, "rev_dec": 439, "rev_pre_hi": 446,
    "del_on": 35, "del_mix": 30, "del_fb": 31,
    "dist_on": 45,
    "vol": 462,
}

ANALOG, DIRTY, LADDER, DIGITAL, DIODE, FORMANT, COMB, PHASER = (i / 7.0 for i in range(8))


def tr(semitones):
    return 0.5 + semitones / 96.0


def cut(midi_note):
    return (midi_note - 8.0) / 128.0


TRACKS = [
    {
        "name": "01 Chest-Resonant Pedal (B2 / E2)",
        "volume_db": -10.0, "pan": 0.0, "color": "#141B30",
        "reverb": {"wet_db": -13.0, "room": 0.94, "damp": 0.85},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.84, "osc1_uni_v": 0.24, "osc1_uni_d": 0.16, "osc1_spread": 0.75, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_model": ANALOG, "flt1_cut": cut(51.0), "flt1_res": 0.12, "flt1_drv": 0.10, "flt1_mix": 1.0,
            "env1_atk": 0.78, "env1_dec": 0.62, "env1_sus": 0.96, "env1_rel": 0.90,
            "cho_on": 1.0, "cho_mix": 0.36, "cho_freq": 0.05,
            "rev_on": 1.0, "rev_mix": 0.50, "rev_size": 0.94, "rev_dec": 0.86, "rev_pre_hi": 0.26,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.76,
        },
    },
    {
        "name": "02 Velvet Organ Core (Em add9 / B)",
        "volume_db": -9.0, "pan": 0.0, "color": "#2A183D",
        "reverb": {"wet_db": -5.5, "room": 0.97, "damp": 0.80},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.82, "osc1_uni_v": 0.60, "osc1_uni_d": 0.26, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.56, "osc2_tune": 0.515, "osc2_uni_v": 0.48, "osc2_uni_d": 0.30, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": ANALOG, "flt1_cut": cut(62.0), "flt1_res": 0.18, "flt1_drv": 0.08, "flt1_mix": 1.0,
            "env1_atk": 0.82, "env1_dec": 0.64, "env1_sus": 0.94, "env1_rel": 0.92,
            "cho_on": 1.0, "cho_mix": 0.62, "cho_freq": 0.06,
            "rev_on": 1.0, "rev_mix": 0.82, "rev_size": 0.98, "rev_dec": 0.94, "rev_pre_hi": 0.28,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.76,
        },
    },
    {
        "name": "03 Liquid Semitone Rub (F#4-G4 / B3-C4)",
        "volume_db": -9.5, "pan": -0.14, "color": "#451A34",
        "reverb": {"wet_db": -5.0, "room": 0.98, "damp": 0.78},
        "params": {
            # Dedicated slow-drifting beating rub voice
            "osc1_on": 1.0, "osc1_lvl": 0.78, "osc1_tune": 0.482, "osc1_uni_v": 0.44, "osc1_uni_d": 0.32, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.60, "osc2_tune": 0.518, "osc2_uni_v": 0.38, "osc2_uni_d": 0.34, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": LADDER, "flt1_cut": cut(64.0), "flt1_res": 0.22, "flt1_drv": 0.06, "flt1_mix": 1.0,
            "env1_atk": 0.84, "env1_dec": 0.65, "env1_sus": 0.92, "env1_rel": 0.92,
            "cho_on": 1.0, "cho_mix": 0.68, "cho_freq": 0.045,
            "rev_on": 1.0, "rev_mix": 0.84, "rev_size": 0.98, "rev_dec": 0.95, "rev_pre_hi": 0.30,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.74,
        },
    },
    {
        "name": "04 Counter-Drifting Formant Ghost",
        "volume_db": -11.5, "pan": 0.14, "color": "#261638",
        "reverb": {"wet_db": -5.5, "room": 0.97, "damp": 0.78},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.76, "osc1_tune": 0.514, "osc1_uni_v": 0.50, "osc1_uni_d": 0.28, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.40, "osc2_tr": tr(12), "osc2_tune": 0.486, "osc2_uni_v": 0.36, "osc2_uni_d": 0.30, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": FORMANT, "flt1_fx": 0.18, "flt1_fy": 0.18, "flt1_fres": 0.68, "flt1_mix": 1.0,
            "flt1_cut": cut(60.0), "flt1_res": 0.22, "flt1_drv": 0.06,
            "env1_atk": 0.84, "env1_dec": 0.65, "env1_sus": 0.92, "env1_rel": 0.92,
            "cho_on": 1.0, "cho_mix": 0.60, "cho_freq": 0.055,
            "rev_on": 1.0, "rev_mix": 0.82, "rev_size": 0.98, "rev_dec": 0.94, "rev_pre_hi": 0.28,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.72,
        },
    },
    {
        "name": "05 Pure Opening Fifths (E4 + B4)",
        "volume_db": -12.0, "pan": 0.0, "color": "#1A3844",
        "reverb": {"wet_db": -5.0, "room": 0.98, "damp": 0.72},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.72, "osc1_uni_v": 0.40, "osc1_uni_d": 0.20, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.34, "osc2_tr": tr(12), "osc2_tune": 0.492, "osc2_uni_v": 0.28, "osc2_uni_d": 0.24, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": ANALOG, "flt1_cut": cut(68.0), "flt1_res": 0.12, "flt1_drv": 0.04, "flt1_mix": 1.0,
            "env1_atk": 0.86, "env1_dec": 0.65, "env1_sus": 0.90, "env1_rel": 0.92,
            "cho_on": 1.0, "cho_mix": 0.58, "cho_freq": 0.05,
            "rev_on": 1.0, "rev_mix": 0.86, "rev_size": 0.98, "rev_dec": 0.95, "rev_pre_hi": 0.34,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.68,
        },
    },
    {
        "name": "06 Whispered Cathedral Air",
        "volume_db": -24.0, "pan": 0.0, "color": "#1B2A32",
        "reverb": {"wet_db": -4.0, "room": 0.98, "damp": 0.58},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.60, "osc1_uni_v": 0.60, "osc1_uni_d": 0.30, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.42, "osc2_tr": tr(12), "osc2_uni_v": 0.46, "osc2_uni_d": 0.34, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": ANALOG, "flt1_cut": cut(84.0), "flt1_res": 0.10, "flt1_drv": 0.0, "flt1_mix": 1.0,
            "env1_atk": 0.86, "env1_dec": 0.65, "env1_sus": 0.90, "env1_rel": 0.92,
            "cho_on": 1.0, "cho_mix": 0.60, "cho_freq": 0.06,
            "rev_on": 1.0, "rev_mix": 0.88, "rev_size": 0.98, "rev_dec": 0.95, "rev_pre_hi": 0.42,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.56,
        },
    },
]

PEDAL, ORGAN, RUB, GHOST, FIFTH, AIR = range(6)

MARKERS = [
    (0.0, "I. Weightless Fifths (E4 + B4)"),
    (24.0, "II. Velvet Cocoon (Em add9 / B)"),
    (68.0, "III. The Semitone Ache (Cmaj7#11 & Em b6)"),
    (114.0, "IV. Deep Velvet Immersion (Am add9 -> Fmaj7#11)"),
    (152.0, "V. Suspended Resolution (Em add9 / B)"),
    (180.0, "Cathedral Decay"),
    (TOTAL_LEN, "END (3:16)"),
]


def build_composition():
    notes = {i: [] for i in range(len(TRACKS))}

    def n(track, pitch, start, end, vel):
        notes[track].append({
            "pitch": int(pitch),
            "start": round(start, 4),
            "end": round(end, 4),
            "velocity": int(max(1, min(127, vel))),
        })

    def chord(track, pitches, start, dur, vel):
        for p in pitches:
            n(track, p, start, start + dur, vel)

    # ---------------------------------------------------------------- 05 PURE OPENING FIFTHS
    chord(FIFTH, [64, 71], 0.5, 26.0, 58)          # E4 + B4
    chord(FIFTH, [66, 71], 14.0, 16.0, 48)         # F#4 + B4 gentle bloom
    chord(FIFTH, [64, 71], 150.0, 30.0, 52)        # Return in final dissolution

    # ---------------------------------------------------------------- 01 CHEST-RESONANT PEDAL
    # B2=47 (123.5Hz), E2=40 (82.4Hz), C3=48 (130.8Hz), A2=45 (110Hz), F2=41 (87.3Hz)
    pedal_prog = [
        (22.0, 24.0, 47, 78),   # B2 (123.5 Hz) — warm, intimate 5th pedal
        (46.0, 22.0, 40, 82),   # E2 (82.4 Hz)
        (68.0, 24.0, 47, 86),   # B2 (under Cmaj7#11 — lush friction!)
        (92.0, 22.0, 47, 88),   # B2 (under Em b6)
        (114.0, 19.0, 45, 90),  # A2 (110 Hz)
        (133.0, 19.0, 41, 86),  # F2 (87.3 Hz — Phrygian b2 warmth)
        (152.0, 28.0, 47, 70),  # B2 -> dissolve
    ]
    for st, dur, p, vel in pedal_prog:
        n(PEDAL, p, st, st + dur, vel)

    # ---------------------------------------------------------------- 02 VELVET ORGAN CORE
    organ_prog = [
        (24.0, 23.0, [52, 59, 64, 66], 76),        # Em(add9)/B (E3, B3, E4, F#4)
        (46.0, 23.0, [52, 55, 59, 66], 82),        # Em(add9) (E3, G3, B3, F#4)
        (68.0, 25.0, [48, 55, 59, 64, 66], 86),    # Cmaj7(#11) (C3, G3, B3, E4, F#4)
        (92.0, 23.0, [47, 52, 55, 60, 64], 90),    # Em(b6)/B (B2, E3, G3, C4, E4)
        (114.0, 20.0, [45, 52, 57, 60, 64], 92),   # Am(add9) (A2, E3, A3, C4, E4)
        (133.0, 20.0, [53, 57, 60, 64], 88),       # Fmaj7 (F3, A3, C4, E4)
        (152.0, 28.0, [52, 59, 64, 66], 68),       # Em(add9)/B final exhale
    ]
    for st, dur, ch, vel in organ_prog:
        chord(ORGAN, ch, st, dur, vel)

    # ---------------------------------------------------------------- 03 LIQUID SEMITONE RUB
    # The "ear sex" beating intervals right in the 240-400 Hz velvet zone
    rub_prog = [
        (28.0, 20.0, [66, 67], 68),                # F#4 + G4 (warm beating rub!)
        (50.0, 18.0, [59, 60], 72),                # B3 + C4 (intimate chest rub!)
        (72.0, 20.0, [66, 67], 76),                # F#4 + G4
        (96.0, 19.0, [59, 60, 66], 80),            # B3 + C4 + F#4
        (117.0, 17.0, [59, 60, 64], 82),           # B3 + C4 + E4
        (136.0, 17.0, [64, 65], 76),               # E4 + F4 (Phrygian ache!)
        (156.0, 22.0, [66, 67], 56),               # Final melting F#4 + G4
    ]
    for st, dur, ch, vel in rub_prog:
        chord(RUB, ch, st, dur, vel)

    # ---------------------------------------------------------------- 04 COUNTER-DRIFTING FORMANT GHOST
    ghost_prog = [
        (36.0, 30.0, [55, 59, 66], 64),            # G3 + B3 + F#4
        (68.0, 24.0, [55, 60, 66], 72),            # G3 + C4 + F#4
        (92.0, 23.0, [52, 60, 64], 78),            # E3 + C4 + E4
        (114.0, 20.0, [52, 59, 60], 82),           # E3 + B3 + C4
        (133.0, 20.0, [53, 60, 64], 76),           # F3 + C4 + E4
        (154.0, 24.0, [52, 59, 66], 54),           # E3 + B3 + F#4
    ]
    for st, dur, ch, vel in ghost_prog:
        chord(GHOST, ch, st, dur, vel)

    # ---------------------------------------------------------------- 06 WHISPERED CATHEDRAL AIR
    chord(AIR, [64, 71], 10.0, 168.0, 56)

    return notes


AUTOMATION = [
    # Organ breathes slowly between 300 Hz and 480 Hz
    (ORGAN, {"fx": 0, "param": V["flt1_cut"]},
     [(24.0, cut(56.0)), (72.0, cut(62.0)), (120.0, cut(66.0)), (152.0, cut(58.0)), (182.0, cut(52.0))]),
    # Semitone Rub blooms in and out organically
    (RUB, {"fx": 0, "param": V["flt1_cut"]},
     [(28.0, cut(60.0)), (96.0, cut(66.0)), (122.0, cut(68.0)), (160.0, cut(58.0))]),
    # Formant Ghost vowel glides softly ("oo" -> "oh" -> "oo")
    (GHOST, {"fx": 0, "param": V["flt1_fx"]},
     [(36.0, 0.16), (96.0, 0.34), (122.0, 0.44), (154.0, 0.20)]),
]


async def set_reaverbate(b, idx, cfg):
    fx = await b.request("add_fx", {"track": idx, "name": "ReaVerbate"})
    fx_idx = fx.get("index", 1) if isinstance(fx, dict) else 1
    for p in [
        {"param": "Wet", "display_value": cfg["wet_db"]},
        {"param": "Dry", "display_value": 0.0},
        {"param": "Room size", "value": cfg["room"]},
        {"param": "Dampening", "value": cfg["damp"]},
    ]:
        try:
            await b.request("set_fx_params", {"track": idx, "fx": fx_idx, "params": [p]})
        except Exception as e:
            print(f"  (ReaVerbate param {p['param']} skipped: {e})")


async def build_project(b, new_tab=True):
    if new_tab:
        await b.request("call", {"fn": "Main_OnCommand", "args": [40859, 0]})  # File: New project tab
        await asyncio.sleep(1.0)

    state = await b.request("project_state", {})
    existing = [t["index"] for t in state.get("tracks", [])]
    if existing:
        await b.request("delete_tracks", {"tracks": existing})
    for m in state.get("markers", []):
        await b.request("delete_marker", {"id": m["id"], "region": m.get("region", False)})

    await b.request("set_tempo", {"bpm": TEMPO})

    t_indices = []
    for spec in TRACKS:
        trk = await b.request("create_instrument_track", {"name": spec["name"], "instrument": VITAL})
        idx = trk["index"]
        t_indices.append(idx)
        await b.request("update_track", {
            "track": idx, "volume_db": spec["volume_db"], "pan": spec["pan"], "color": spec["color"],
        })
        updates = [{"param": V[k], "value": float(v)} for k, v in spec["params"].items()]
        res = await b.request("set_fx_params", {"track": idx, "fx": 0, "params": updates})
        if spec["reverb"]:
            await set_reaverbate(b, idx, spec["reverb"])
        rows = res.get("params", []) if isinstance(res, dict) else (res or [])
        model = next((r for r in rows if isinstance(r, dict)
                      and (r.get("index") == V["flt1_model"] or r.get("param") == V["flt1_model"])), None)
        print(f"Track {idx}: {spec['name']}" + (f"  [filter: {model.get('display')}]" if model else ""))

    comp = build_composition()
    for i, spec in enumerate(TRACKS):
        item = await b.request("create_midi_item", {
            "track": t_indices[i], "start": 0.0, "end": TOTAL_LEN, "name": spec["name"],
        })
        await b.request("add_midi_notes", {"item": item["guid"], "relative": False, "notes": comp[i]})
        print(f"  {len(comp[i]):3d} notes -> {spec['name']}")

    for trk, target, pts in AUTOMATION:
        await b.request("write_automation", {
            "track": t_indices[trk], "target": target,
            "points": [{"time": t, "value": v, "shape": "slow"} for t, v in pts],
        })

    await b.request("add_fx", {"track": "master", "name": "ReaLimit"})

    for pos, name in MARKERS:
        await b.request("add_marker", {"position": pos, "name": name})

    await b.request("call", {"fn": "SetEditCurPos", "args": [0.0, True, False]})
    await b.request("call", {"fn": "Main_SaveProjectEx", "args": [0, RPP_PATH, 0]})
    print(f"Saved REAPER project: {RPP_PATH}")


def peak_db(path):
    raw = subprocess.check_output(["ffmpeg", "-v", "error", "-i", path, "-f", "f32le", "-ac", "2", "-ar", "48000", "-"])
    x = np.frombuffer(raw, dtype=np.float32)
    return 20.0 * np.log10(float(np.max(np.abs(x))) + 1e-12)


async def render_and_master(b):
    if os.path.exists(RAW_WAV_PATH):
        os.remove(RAW_WAV_PATH)
    print("Rendering raw mix from REAPER (24-bit / 48 kHz)...", flush=True)
    await b.request("render", {
        "directory": OUT_ROOT, "name": RAW_NAME, "start": 0.0, "end": TOTAL_LEN,
        "sample_rate": 48000, "channels": 2, "bit_depth": 24,
    }, timeout=300.0)
    await b.request("call", {"fn": "SetEditCurPos", "args": [0.0, True, False]})

    # Bone-conduction velvet cocoon: 55 Hz HPF + 1200 Hz LPF, peak <= -10.2 dB (WAV) / -10.5 dB (MP3)
    pre = os.path.join(OUT_ROOT, f"{BASENAME}_pre.wav")
    fade_st = TOTAL_LEN - 12.0
    subprocess.run([
        "ffmpeg", "-y", "-v", "error", "-i", RAW_WAV_PATH, "-af",
        f"highpass=f=55:poles=2,highpass=f=55:poles=2,lowpass=f=1200:poles=2,afade=t=in:st=0:d=1.5,afade=t=out:st={fade_st}:d=12",
        "-c:a", "pcm_f32le", "-ar", "48000", "-ac", "2", pre,
    ], check=True)
    p = peak_db(pre)
    g_wav, g_mp3 = -10.2 - p, -10.5 - p
    print(f"Processed peak {p:.2f} dB -> {g_wav:+.2f} dB (WAV) / {g_mp3:+.2f} dB (MP3)")
    subprocess.run([
        "ffmpeg", "-y", "-v", "error", "-i", pre, "-af", f"volume={g_wav:.3f}dB",
        "-c:a", "pcm_s16le", "-ar", "48000", "-ac", "2", WAV_PATH,
    ], check=True)
    subprocess.run([
        "ffmpeg", "-y", "-v", "error", "-i", pre, "-af", f"volume={g_mp3:.3f}dB",
        "-c:a", "libmp3lame", "-ar", "48000", "-ac", "2", "-b:a", "192k", MP3_PATH,
    ], check=True)
    for f in (pre, RAW_WAV_PATH):
        if os.path.exists(f):
            os.remove(f)
    print(f"WAV: {WAV_PATH}\nMP3: {MP3_PATH}")


async def main():
    b = Bridge()
    print("Connected to REAPER:", await b.request("ping"))
    await build_project(b, new_tab="--no-new-tab" not in sys.argv)
    if "--no-render" not in sys.argv:
        await render_and_master(b)


if __name__ == "__main__":
    asyncio.run(main())
