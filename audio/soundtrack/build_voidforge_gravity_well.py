"""Voidforge - "Gravity Well" (original, 3:00, F# Dark Phrygian, 56 BPM).

A massive, brooding, zero-bell dark-ambient / industrial-cinematic piece built
100% from scratch in Vital VST3 + ReaVerbate + ReaLimit.

Distinct identity (zero plucky bells / music-box dings):
  * F# Dark Phrygian (F# - G - A - B - C - C# - D - E) anchored on F#1 (46.25 Hz),
    dropping into E1 (41.2 Hz) and D1 (36.7 Hz) during the Gravitational Collapse.
  * Orbital Gravity Pulse: slow, heavy, breathing 5-against-4 low-end swells that
    feel like spacetime warping around a ship hull.
  * Bent-Light String Swarm: Phaser-filtered detuned string clouds with automated
    cutoff and formant sweeps that bend across the stereo field.
  * Crushing Hull Groan: Comb-filtered, slow-attack metallic pressure creaks.
  * Event Horizon Choir: Dark formant-filtered vocal drones ("oo" -> "aw").
  * Gravity Collapse Booms: 7 monumental, cavernous low-end impacts marking each act.

Usage (REAPER open with reaper-mcp bridge running):
    C:\\Users\\Michael\\AppData\\Roaming\\uv\\tools\\reaper-mcp\\Scripts\\python.exe ^
        E:\\Voidforge\\audio\\soundtrack\\build_voidforge_gravity_well.py [--no-new-tab] [--no-render]
"""
import asyncio
import os
import subprocess
import sys

import numpy as np
from reaper_mcp.bridge import Bridge

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
BASENAME = "Voidforge_Gravity_Well"
RPP_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.rpp")
RAW_NAME = f"{BASENAME}_Raw"
RAW_WAV_PATH = os.path.join(OUT_ROOT, f"{RAW_NAME}.wav")
WAV_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.wav")
MP3_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.mp3")

TEMPO = 56.0
TOTAL_LEN = 180.0  # 3:00 exact, last 14s natural cavernous decay
VITAL = "VST3i: Vital (Vital Audio)"

# Verified Vital VST3 parameter indices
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
        "name": "01 Abyssal Sub Well (F#1 -> D1)",
        "volume_db": -10.5, "pan": 0.0, "color": "#141D36", "reverb": None,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.88, "osc1_uni_v": 0.0, "osc1_spread": 0.0, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_model": ANALOG, "flt1_cut": cut(44.0), "flt1_res": 0.08, "flt1_drv": 0.18, "flt1_mix": 1.0,
            "env1_atk": 0.66, "env1_dec": 0.50, "env1_sus": 0.97, "env1_rel": 0.84,
            "cho_on": 0.0, "rev_on": 0.0, "del_on": 0.0, "dist_on": 0.0, "vol": 0.78,
        },
    },
    {
        "name": "02 Dark Brass & Abyssal Strings",
        "volume_db": -11.5, "pan": -0.06, "color": "#3B1E2E", "reverb": {"wet_db": -9.0, "room": 0.94, "damp": 0.68},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.80, "osc1_uni_v": 0.52, "osc1_uni_d": 0.24, "osc1_spread": 0.95, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.58, "osc2_tr": tr(-12), "osc2_uni_v": 0.36, "osc2_uni_d": 0.20, "osc2_spread": 0.88, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": DIRTY, "flt1_cut": cut(56.0), "flt1_res": 0.24, "flt1_drv": 0.28, "flt1_mix": 1.0,
            "env1_atk": 0.74, "env1_dec": 0.60, "env1_sus": 0.92, "env1_rel": 0.86,
            "cho_on": 1.0, "cho_mix": 0.45, "cho_freq": 0.10,
            "rev_on": 1.0, "rev_mix": 0.66, "rev_size": 0.95, "rev_dec": 0.88, "rev_pre_hi": 0.36,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.74,
        },
    },
    {
        "name": "03 Orbital Gravity Pulse (5-vs-4)",
        "volume_db": -9.0, "pan": 0.0, "color": "#4E2216", "reverb": {"wet_db": -13.0, "room": 0.82, "damp": 0.78},
        "params": {
            # Slow, heavy, breathing sub-mid swell — NOT a clicky drum or bell
            "osc1_on": 1.0, "osc1_lvl": 0.86, "osc1_uni_v": 0.24, "osc1_uni_d": 0.18, "osc1_spread": 0.55, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.50, "osc2_tr": tr(7), "osc2_uni_v": 0.16, "osc2_uni_d": 0.14, "osc2_spread": 0.45, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": LADDER, "flt1_cut": cut(48.0), "flt1_res": 0.28, "flt1_drv": 0.36, "flt1_mix": 1.0,
            "env1_atk": 0.34, "env1_dec": 0.48, "env1_sus": 0.15, "env1_rel": 0.54,
            "cho_on": 0.0, "del_on": 1.0, "del_mix": 0.20, "del_fb": 0.38, "dist_on": 0.0,
            "rev_on": 1.0, "rev_mix": 0.42, "rev_size": 0.86, "rev_dec": 0.72, "rev_pre_hi": 0.32,
            "vol": 0.76,
        },
    },
    {
        "name": "04 Bent-Light String Swarm (Phaser)",
        "volume_db": -13.0, "pan": 0.12, "color": "#1E3F47", "reverb": {"wet_db": -7.5, "room": 0.96, "damp": 0.50},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.72, "osc1_uni_v": 0.68, "osc1_uni_d": 0.38, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.54, "osc2_tr": tr(12), "osc2_tune": 0.52, "osc2_uni_v": 0.52, "osc2_uni_d": 0.34, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": PHASER, "flt1_cut": cut(68.0), "flt1_res": 0.56, "flt1_drv": 0.12, "flt1_mix": 1.0,
            "env1_atk": 0.80, "env1_dec": 0.65, "env1_sus": 0.90, "env1_rel": 0.88,
            "cho_on": 1.0, "cho_mix": 0.58, "cho_freq": 0.09,
            "del_on": 1.0, "del_mix": 0.24, "del_fb": 0.50,
            "rev_on": 1.0, "rev_mix": 0.76, "rev_size": 0.97, "rev_dec": 0.92, "rev_pre_hi": 0.44,
            "dist_on": 0.0, "vol": 0.68,
        },
    },
    {
        "name": "05 Crushing Hull Groan (Comb)",
        "volume_db": -12.5, "pan": -0.16, "color": "#383B42", "reverb": {"wet_db": -8.0, "room": 0.97, "damp": 0.52},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.76, "osc1_uni_v": 0.36, "osc1_uni_d": 0.22, "osc1_spread": 0.90, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.48, "osc2_tr": tr(6), "osc2_uni_v": 0.24, "osc2_uni_d": 0.26, "osc2_spread": 0.85, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": COMB, "flt1_cut": cut(60.0), "flt1_res": 0.66, "flt1_drv": 0.22, "flt1_mix": 1.0,
            "env1_atk": 0.78, "env1_dec": 0.65, "env1_sus": 0.86, "env1_rel": 0.88,
            "cho_on": 1.0, "cho_mix": 0.34, "cho_freq": 0.07,
            "del_on": 1.0, "del_mix": 0.22, "del_fb": 0.54,
            "rev_on": 1.0, "rev_mix": 0.76, "rev_size": 0.97, "rev_dec": 0.92, "rev_pre_hi": 0.40,
            "dist_on": 1.0, "vol": 0.64,
        },
    },
    {
        "name": "06 Event Horizon Choir (Formant)",
        "volume_db": -12.5, "pan": 0.06, "color": "#2E1C42", "reverb": {"wet_db": -8.5, "room": 0.95, "damp": 0.62},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.78, "osc1_uni_v": 0.54, "osc1_uni_d": 0.28, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.42, "osc2_tr": tr(12), "osc2_uni_v": 0.40, "osc2_uni_d": 0.30, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": FORMANT, "flt1_fx": 0.24, "flt1_fy": 0.20, "flt1_fres": 0.70, "flt1_mix": 1.0,
            "flt1_cut": cut(66.0), "flt1_res": 0.26, "flt1_drv": 0.12,
            "env1_atk": 0.78, "env1_dec": 0.62, "env1_sus": 0.92, "env1_rel": 0.88,
            "cho_on": 1.0, "cho_mix": 0.52, "cho_freq": 0.11,
            "rev_on": 1.0, "rev_mix": 0.72, "rev_size": 0.96, "rev_dec": 0.90, "rev_pre_hi": 0.36,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.72,
        },
    },
    {
        "name": "07 Gravity Collapse Booms",
        "volume_db": -6.5, "pan": 0.0, "color": "#5C2A0E", "reverb": {"wet_db": -10.0, "room": 0.98, "damp": 0.74},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.92, "osc1_uni_v": 0.20, "osc1_uni_d": 0.16, "osc1_spread": 0.60, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.70, "osc2_tr": tr(-12), "osc2_uni_v": 0.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": LADDER, "flt1_cut": cut(46.0), "flt1_res": 0.26, "flt1_drv": 0.48, "flt1_mix": 1.0,
            "env1_atk": 0.08, "env1_dec": 0.62, "env1_sus": 0.0, "env1_rel": 0.72,
            "cho_on": 0.0, "del_on": 0.0, "dist_on": 1.0,
            "rev_on": 1.0, "rev_mix": 0.58, "rev_size": 0.97, "rev_dec": 0.90, "rev_pre_hi": 0.30,
            "vol": 0.80,
        },
    },
]

SUB, BRASS, PULSE, SWARM, GROAN, CHOIR, BOOMS = range(7)

MARKERS = [
    (0.0, "I. Drift into the Well (F# Phrygian)"),
    (30.0, "II. Tidal Lock - 5-vs-4 Gravity Pulse"),
    (72.0, "III. Accretion Disk - Swarm & Hull Groan"),
    (108.0, "IV. Singularity Collapse (D1 36.7 Hz)"),
    (138.0, "V. Beyond the Horizon (Aftermath)"),
    (166.0, "Deep-Space Tail"),
    (TOTAL_LEN, "END (3:00)"),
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

    # ---------------------------------------------------------------- 01 SUB WELL
    # F#1=30, G1=31, E1=28, D1=26, C#1=25
    sub_prog = [
        (0.5, 29.4, 30, 80),     # F#1 (46.25 Hz)
        (30.0, 14.0, 30, 86),    # F#1
        (44.0, 14.0, 31, 88),    # G1 (Phrygian b2 tension)
        (58.0, 13.8, 30, 86),    # F#1
        (72.0, 18.0, 28, 92),    # E1 (41.2 Hz - gravity pulls down)
        (90.0, 17.8, 31, 94),    # G1
        (108.0, 15.0, 26, 102),  # D1 (36.7 Hz - Singularity floor)
        (123.0, 14.8, 30, 100),  # F#1
        (138.2, 27.5, 30, 74),   # F#1 aftermath
    ]
    for st, dur, p, vel in sub_prog:
        n(SUB, p, st, st + dur, vel)

    # ---------------------------------------------------------------- 02 DARK BRASS & STRINGS
    brass_prog = [
        (2.0, 27.5, [42, 49, 54], 66),          # F#5 hollow
        (30.2, 13.6, [42, 43, 49, 54], 76),     # F# + G minor-2nd rub
        (44.2, 13.6, [43, 49, 55, 57], 80),     # G + C# tritone
        (58.2, 13.6, [42, 48, 54, 57], 78),     # F# + C tritone
        (72.2, 17.6, [40, 47, 52, 55], 84),     # Em(add b9/11)
        (90.2, 17.6, [43, 48, 54, 55], 90),     # G + C + F# + G cluster
        (108.2, 14.6, [38, 42, 48, 55], 98),    # D + F# + C + G collapse
        (123.2, 14.6, [42, 43, 48, 54], 96),    # F# + G + C + F# peak dread
        (138.5, 26.0, [42, 49], 60),            # Hollow F#5 exhale
    ]
    for st, dur, ch, vel in brass_prog:
        chord(BRASS, ch, st, dur, vel)

    # ---------------------------------------------------------------- 03 ORBITAL GRAVITY PULSE
    # Slow 5-second breathing pulse (against 4-second bar feel) from 0:30 to 2:16
    t = 30.0
    idx = 0
    while t < 136.0:
        # Leave a brief vacuum breath right before the Singularity Collapse (104-108s)
        if not (103.5 <= t < 108.0):
            if t < 44.0:
                root, vel = 30, 68 + idx * 4
            elif t < 58.0:
                root, vel = 31, 82
            elif t < 72.0:
                root, vel = 30, 84
            elif t < 90.0:
                root, vel = 28, 88
            elif t < 108.0:
                root, vel = 31, 94
            elif t < 123.0:
                root, vel = 26, 102
            else:
                root, vel = 30, 96
            # Heavy primary swell + softer trailing gravitational echo
            n(PULSE, root + 12, t, t + 1.4, vel)
            n(PULSE, root + 12, t + 2.5, t + 3.4, int(vel * 0.65))
        t += 5.0
        idx += 1

    # ---------------------------------------------------------------- 04 BENT-LIGHT STRING SWARM
    # Long, shifting, liquid-dark upper harmonic clouds
    swarm_prog = [
        (12.0, 26.0, [66, 67], 54),             # F#4 + G4 ghostly rub
        (44.0, 28.0, [67, 72, 73], 62),         # G4 + C5 + C#5
        (72.0, 35.5, [64, 67, 72, 78], 72),     # E4 + G4 + C5 + F#5
        (108.0, 29.5, [62, 66, 67, 72], 82),    # D4 + F#4 + G4 + C5
        (138.0, 28.0, [66, 73], 50),            # F#4 + C#5 dissolving halo
    ]
    for st, dur, ch, vel in swarm_prog:
        chord(SWARM, ch, st, dur, vel)

    # ---------------------------------------------------------------- 05 CRUSHING HULL GROAN
    # Ultra-sparse, slow-attack metallic groans (no sharp attacks!)
    groan_events = [
        (20.0, 9.0, [54, 55], 54),              # F#3 + G3
        (50.0, 10.0, [48, 54], 62),             # C3 + F#3 tritone groan
        (78.0, 11.0, [52, 55], 68),             # E3 + G3
        (96.0, 11.0, [48, 54, 55], 76),         # C3 + F#3 + G3
        (114.0, 12.0, [50, 54, 60], 84),        # D3 + F#3 + C4
        (146.0, 14.0, [54], 48),                # Final distant hull creak
    ]
    for st, dur, ch, vel in groan_events:
        chord(GROAN, ch, st, dur, vel)

    # ---------------------------------------------------------------- 06 EVENT HORIZON CHOIR
    choir_prog = [
        (36.0, 34.0, [54, 55, 61], 60),         # F#3 + G3 + C#4
        (72.0, 35.0, [52, 55, 60, 66], 74),     # E3 + G3 + C4 + F#4
        (108.0, 29.5, [50, 54, 55, 60], 88),    # D3 + F#3 + G3 + C4
        (138.5, 25.0, [54, 61], 52),            # F#3 + C#4
    ]
    for st, dur, ch, vel in choir_prog:
        chord(CHOIR, ch, st, dur, vel)

    # ---------------------------------------------------------------- 07 GRAVITY COLLAPSE BOOMS
    booms = [
        (30.0, 30, 86),    # Act II entry
        (58.0, 30, 82),    # Return to F#
        (72.0, 28, 94),    # Act III Accretion Disk
        (90.0, 31, 96),    # G1 surge
        (108.0, 26, 110),  # Act IV Singularity Collapse (D1)
        (123.0, 30, 106),  # Second collapse wave
        (138.0, 30, 74),   # Soft final thud into aftermath
    ]
    for st, p, vel in booms:
        n(BOOMS, p, st, st + 2.8, vel)

    return notes


AUTOMATION = [
    # Dark Brass filter slowly opens into the Singularity, then closes into the dark
    (BRASS, {"fx": 0, "param": V["flt1_cut"]},
     [(0.0, cut(48.0)), (72.0, cut(58.0)), (108.0, cut(66.0)), (128.0, cut(70.0)), (139.0, cut(48.0)), (174.0, cut(42.0))]),
    # Bent-Light String Swarm phaser sweeps across the piece
    (SWARM, {"fx": 0, "param": V["flt1_cut"]},
     [(12.0, cut(58.0)), (72.0, cut(74.0)), (120.0, cut(84.0)), (139.0, cut(62.0)), (174.0, cut(52.0))]),
    # Event Horizon Choir vowel slowly opens ("oo" -> "aw") at the climax
    (CHOIR, {"fx": 0, "param": V["flt1_fx"]},
     [(36.0, 0.22), (72.0, 0.38), (118.0, 0.66), (139.0, 0.28), (170.0, 0.18)]),
    # Crushing Hull Groan comb filter drifts slightly for organic metallic tension
    (GROAN, {"fx": 0, "param": V["flt1_cut"]},
     [(20.0, cut(58.0)), (80.0, cut(64.0)), (118.0, cut(68.0)), (150.0, cut(54.0))]),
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

    # Voidforge Audio Standards: 35 Hz HPF, peak <= -10.0 dB (WAV target -10.2, MP3 target -10.5)
    pre = os.path.join(OUT_ROOT, f"{BASENAME}_pre.wav")
    fade_st = TOTAL_LEN - 10.0
    subprocess.run([
        "ffmpeg", "-y", "-v", "error", "-i", RAW_WAV_PATH, "-af",
        f"highpass=f=35:poles=2,highpass=f=35:poles=2,afade=t=in:st=0:d=1.0,afade=t=out:st={fade_st}:d=10",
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
