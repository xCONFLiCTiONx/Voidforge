"""Voidforge - "Lullaby for a Dead Star" (original, 3:12, B Locrian, 54 BPM).

The darkest piece in the Voidforge catalog. Same DNA as the rest of the soundtrack
(100% from-scratch Vital VST3 synthesis, cavernous ReaVerbate space, deep sub floor,
slow glacial pacing), but built around ideas none of the other cues use:

  * B Locrian - the only mode with a diminished tonic; the B-F tritone is the "home" interval.
  * A dying-heart sub pulse (lub-dub) that races during the Rite, then slows and flatlines.
  * A detuned, tape-warped music-box lullaby that SINKS a semitone with every repetition,
    returns a tritone below itself, and finally stops on an unresolved F5.
  * A descending chromatic lamento bass (B -> A# -> A -> G# -> G -> F# -> F) under
    formant-filtered "iron choir" clusters.
  * Comb-filtered "bowed iron" resonances and ladder-filtered tritone foghorn blasts.

Usage (REAPER open with the reaper-mcp bridge running):
    C:\\Users\\Michael\\AppData\\Roaming\\uv\\tools\\reaper-mcp\\Scripts\\python.exe ^
        E:\\Voidforge\\audio\\soundtrack\\build_voidforge_dead_star.py [--no-new-tab] [--no-render]
"""
import asyncio
import os
import subprocess
import sys

import numpy as np
from reaper_mcp.bridge import Bridge

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
BASENAME = "Voidforge_Lullaby_for_a_Dead_Star"
RPP_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.rpp")
RAW_NAME = f"{BASENAME}_Raw"
RAW_WAV_PATH = os.path.join(OUT_ROOT, f"{RAW_NAME}.wav")
WAV_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.wav")
MP3_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.mp3")

TEMPO = 54.0
TOTAL_LEN = 192.0  # 3:12, last ~16 s natural cavernous decay
VITAL = "VST3i: Vital (Vital Audio)"

# Verified Vital VST3 parameter indices
V = {
    # Oscillator 1
    "osc1_on": 384, "osc1_lvl": 382, "osc1_tr": 391, "osc1_tune": 393, "osc1_uni_v": 396, "osc1_uni_d": 395,
    "osc1_spread": 390, "osc1_frame": 397, "osc1_dest": 501,
    # Oscillator 2
    "osc2_on": 407, "osc2_lvl": 405, "osc2_tr": 414, "osc2_tune": 416, "osc2_uni_v": 419, "osc2_uni_d": 418,
    "osc2_spread": 413, "osc2_dest": 503,
    "osc3_on": 515,
    # Filter 1
    "flt1_on": 114, "flt1_cut": 104, "flt1_res": 115, "flt1_drv": 105, "flt1_mix": 112, "flt1_model": 113,
    "flt1_style": 116, "flt1_key": 111, "flt1_fx": 109, "flt1_fy": 110, "flt1_fres": 107, "flt1_blend": 102,
    # Envelope 1 (amp)
    "env1_atk": 48, "env1_dec": 50, "env1_sus": 54, "env1_rel": 52,
    # Effects
    "cho_on": 8, "cho_mix": 4, "cho_freq": 6,
    "rev_on": 445, "rev_mix": 440, "rev_size": 550, "rev_dec": 439, "rev_pre_hi": 446,
    "del_on": 35, "del_mix": 30, "del_fb": 31,
    "dist_on": 45,
    "vol": 462,
}

# Vital filter models (normalized enum, 8 models)
ANALOG, DIRTY, LADDER, DIGITAL, DIODE, FORMANT, COMB, PHASER = (i / 7.0 for i in range(8))


def tr(semitones):
    """Vital oscillator transpose (-48..+48 st) -> normalized value."""
    return 0.5 + semitones / 96.0


def cut(midi_note):
    """Vital filter cutoff (8..136 semitones) -> normalized value."""
    return (midi_note - 8.0) / 128.0


TRACKS = [
    {
        "name": "01 Lamento Sub Floor (B1 -> F1)",
        "volume_db": -11.5, "pan": 0.0, "color": "#1B2A4A", "reverb": None,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.86, "osc1_uni_v": 0.0, "osc1_spread": 0.0, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_model": ANALOG, "flt1_cut": cut(46.0), "flt1_res": 0.06, "flt1_drv": 0.16, "flt1_mix": 1.0,
            "env1_atk": 0.64, "env1_dec": 0.50, "env1_sus": 0.97, "env1_rel": 0.82,
            "cho_on": 0.0, "rev_on": 0.0, "del_on": 0.0, "dist_on": 0.0, "vol": 0.78,
        },
    },
    {
        "name": "02 Iron Choir (Formant Clusters)",
        "volume_db": -12.5, "pan": 0.0, "color": "#3A2346", "reverb": {"wet_db": -9.0, "room": 0.92, "damp": 0.65},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.78, "osc1_uni_v": 0.50, "osc1_uni_d": 0.26, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.38, "osc2_tr": tr(12), "osc2_uni_v": 0.40, "osc2_uni_d": 0.30, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": FORMANT, "flt1_fx": 0.30, "flt1_fy": 0.22, "flt1_fres": 0.72, "flt1_mix": 1.0,
            "flt1_cut": cut(70.0), "flt1_res": 0.30, "flt1_drv": 0.10,
            "env1_atk": 0.76, "env1_dec": 0.60, "env1_sus": 0.92, "env1_rel": 0.86,
            "cho_on": 1.0, "cho_mix": 0.52, "cho_freq": 0.12,
            "rev_on": 1.0, "rev_mix": 0.70, "rev_size": 0.95, "rev_dec": 0.88, "rev_pre_hi": 0.36,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.74,
        },
    },
    {
        "name": "03 Dying Heart Pulse",
        "volume_db": -4.5, "pan": 0.0, "color": "#4A1418", "reverb": {"wet_db": -16.0, "room": 0.55, "damp": 0.85},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.90, "osc1_uni_v": 0.0, "osc1_spread": 0.0, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_model": LADDER, "flt1_cut": cut(45.0), "flt1_res": 0.24, "flt1_drv": 0.46, "flt1_mix": 1.0,
            "env1_atk": 0.0, "env1_dec": 0.32, "env1_sus": 0.0, "env1_rel": 0.26,
            "cho_on": 0.0, "del_on": 0.0, "dist_on": 0.0,
            "rev_on": 1.0, "rev_mix": 0.22, "rev_size": 0.60, "rev_dec": 0.45, "rev_pre_hi": 0.30,
            "vol": 0.80,
        },
    },
    {
        "name": "04 Sinking Music-Box Lullaby",
        "volume_db": -4.0, "pan": -0.10, "color": "#2C4A52", "reverb": {"wet_db": -8.0, "room": 0.90, "damp": 0.55},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.62, "osc1_uni_v": 0.12, "osc1_uni_d": 0.08, "osc1_spread": 0.6, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.34, "osc2_tr": tr(24), "osc2_tune": 0.53, "osc2_uni_v": 0.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": DIGITAL, "flt1_cut": cut(88.0), "flt1_res": 0.18, "flt1_key": 0.80, "flt1_drv": 0.05, "flt1_mix": 1.0,
            "env1_atk": 0.0, "env1_dec": 0.44, "env1_sus": 0.0, "env1_rel": 0.50,
            "cho_on": 1.0, "cho_mix": 0.38, "cho_freq": 0.08,
            "del_on": 1.0, "del_mix": 0.30, "del_fb": 0.52,
            "rev_on": 1.0, "rev_mix": 0.62, "rev_size": 0.92, "rev_dec": 0.86, "rev_pre_hi": 0.48,
            "dist_on": 0.0, "vol": 0.76,
        },
    },
    {
        "name": "05 Tritone Foghorn (B-F)",
        "volume_db": -8.0, "pan": 0.08, "color": "#5A3A12", "reverb": {"wet_db": -10.0, "room": 0.96, "damp": 0.70},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.80, "osc1_uni_v": 0.44, "osc1_uni_d": 0.22, "osc1_spread": 0.85, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.66, "osc2_tr": tr(-12), "osc2_uni_v": 0.30, "osc2_uni_d": 0.18, "osc2_spread": 0.80, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": LADDER, "flt1_cut": cut(54.0), "flt1_res": 0.30, "flt1_drv": 0.40, "flt1_mix": 1.0,
            "env1_atk": 0.66, "env1_dec": 0.60, "env1_sus": 0.90, "env1_rel": 0.80,
            "cho_on": 0.0, "del_on": 0.0, "dist_on": 1.0,
            "rev_on": 1.0, "rev_mix": 0.56, "rev_size": 0.95, "rev_dec": 0.86, "rev_pre_hi": 0.34,
            "vol": 0.70,
        },
    },
    {
        "name": "06 Bowed Iron Resonance (Comb)",
        "volume_db": -11.0, "pan": 0.18, "color": "#3C3F46", "reverb": {"wet_db": -7.0, "room": 0.97, "damp": 0.45},
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.70, "osc1_uni_v": 0.30, "osc1_uni_d": 0.12, "osc1_spread": 0.9, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_model": COMB, "flt1_cut": cut(74.0), "flt1_res": 0.68, "flt1_drv": 0.10, "flt1_mix": 1.0,
            "env1_atk": 0.80, "env1_dec": 0.65, "env1_sus": 0.88, "env1_rel": 0.88,
            "cho_on": 1.0, "cho_mix": 0.30, "cho_freq": 0.10,
            "del_on": 1.0, "del_mix": 0.22, "del_fb": 0.58,
            "rev_on": 1.0, "rev_mix": 0.78, "rev_size": 0.97, "rev_dec": 0.92, "rev_pre_hi": 0.44,
            "dist_on": 0.0, "vol": 0.62,
        },
    },
    {
        "name": "07 Dead-Star Solar Wind",
        "volume_db": -10.0, "pan": 0.0, "color": "#1E2E33", "reverb": None,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.66, "osc1_uni_v": 1.0, "osc1_uni_d": 0.86, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.50, "osc2_tr": tr(7), "osc2_uni_v": 1.0, "osc2_uni_d": 0.92, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": ANALOG, "flt1_cut": cut(62.0), "flt1_res": 0.46, "flt1_drv": 0.08, "flt1_mix": 1.0,
            "env1_atk": 0.82, "env1_dec": 0.65, "env1_sus": 0.95, "env1_rel": 0.90,
            "cho_on": 1.0, "cho_mix": 0.60, "cho_freq": 0.06,
            "del_on": 0.0, "dist_on": 0.0,
            "rev_on": 1.0, "rev_mix": 0.82, "rev_size": 0.98, "rev_dec": 0.94, "rev_pre_hi": 0.50,
            "vol": 0.60,
        },
    },
]

SUB, CHOIR, HEART, LULLABY, FOGHORN, IRON, WIND = range(7)

MARKERS = [
    (0.0, "I. Cold Cradle (B Locrian)"),
    (32.0, "II. The Heart Still Beats - Lamento B > A# > A > G# > G > F#"),
    (80.0, "III. Tritone Rite (F1 / B-F Foghorns)"),
    (112.0, "Rite Climax - Bdim(add b9) Cluster"),
    (128.0, "IV. Flatline (Heart Slows)"),
    (156.0, "Last Heartbeat"),
    (164.0, "Lullaby Stops on F5 (Unresolved)"),
    (176.0, "V. Dead Star Tail"),
    (TOTAL_LEN, "END (3:12)"),
]


def build_composition():
    notes = {i: [] for i in range(len(TRACKS))}

    def n(track, pitch, start, end, vel):
        notes[track].append({"pitch": int(pitch), "start": round(start, 4), "end": round(end, 4),
                             "velocity": int(max(1, min(127, vel)))})

    def chord(track, pitches, start, dur, vel):
        for p in pitches:
            n(track, p, start, start + dur, vel)

    # ---------------------------------------------------------------- 01 SUB
    n(SUB, 35, 0.5, 31.9, 78)                                     # B1 cradle floor
    for i, p in enumerate([35, 34, 33, 32, 31, 30]):              # chromatic lamento
        n(SUB, p, 32.0 + 8.0 * i, 32.0 + 8.0 * i + 7.85, 82 + i * 2)
    n(SUB, 29, 80.0, 111.85, 96)                                  # F1 - tritone floor of the Rite
    n(SUB, 35, 112.0, 127.6, 100)                                 # B1 climax
    n(SUB, 35, 128.4, 172.0, 70)                                  # B1 flatline floor

    # ---------------------------------------------------------------- 02 IRON CHOIR
    chord(CHOIR, [47, 48], 8.0, 23.8, 60)                         # B2 + C3 minor-2nd breath
    chord(CHOIR, [53], 20.0, 11.8, 52)                            # F3 tritone seeps in
    lamento_chords = [
        [47, 50, 53, 60],   # B dim (b9)       over B1
        [46, 50, 53, 59],   # Bb aug(maj7)     over A#1
        [45, 48, 53, 59],   # F/A (#11)        over A1
        [44, 47, 50, 53],   # G# dim7          over G#1
        [43, 46, 50, 53],   # G m7             over G1
        [42, 45, 48, 52],   # F# half-dim7     over F#1
    ]
    for i, ch in enumerate(lamento_chords):
        chord(CHOIR, ch, 32.0 + 8.0 * i + 0.3, 7.6, 70 + i * 3)
    chord(CHOIR, [41, 47, 53, 60], 80.4, 15.5, 86)                # F2 B2 F3 C4 - tritone + b9
    chord(CHOIR, [47, 48, 53, 54, 59], 96.2, 15.7, 92)            # B C F F# B - cluster dread
    chord(CHOIR, [47, 50, 53, 56, 59, 60], 112.1, 15.4, 102)      # Bdim7 + C - climax
    chord(CHOIR, [47, 53], 129.0, 31.0, 56)                       # hollow B-F tritone
    chord(CHOIR, [47], 160.0, 16.0, 46)

    # ---------------------------------------------------------------- 03 DYING HEART
    def beat(t, vel, dub=True):
        n(HEART, 31, t, t + 0.18, vel)                            # lub (G1 body thump)
        if dub:
            n(HEART, 31, t + 0.30, t + 0.44, vel * 0.72)          # dub

    t = 32.4
    k = 0
    while t < 79.0:                                               # calm, slow pulse (~48 bpm)
        vel = 60 + min(1.0, (t - 32.4) / 8.0) * 30
        beat(t, vel)
        t += 1.25
        k += 1
    t = 80.0
    k = 0
    while t < 127.0:                                              # Rite: racing, arrhythmic
        vel = 92 + 14 * min(1.0, (t - 80.0) / 40.0)
        if k % 7 == 6:
            t += 0.38                                             # palpitation skip
        beat(t, vel)
        t += 1.0 - 0.18 * min(1.0, (t - 80.0) / 44.0)             # accelerando 60 -> 73 bpm
        k += 1
    t = 128.6
    for i, period in enumerate([1.2, 1.35, 1.5, 1.7, 1.95, 2.25, 2.6, 3.0, 3.5, 4.1]):
        beat(t, 88 - i * 5)
        t += period
    beat(t + 0.4, 34, dub=False)                                  # final lone beat (~156 s) - flatline

    # ---------------------------------------------------------------- 04 SINKING LULLABY
    motif = [(83, 0.0, 0.5), (86, 0.6, 0.5), (84, 1.2, 0.5), (83, 1.8, 0.8),
             (77, 2.7, 0.5), (79, 3.3, 0.5), (77, 3.9, 0.5), (76, 4.5, 0.8), (74, 5.4, 1.6)]

    def phrase(t0, transpose=0, scale=1.0, vel=64, count=None, hold_last=None):
        seq = motif[:count] if count else motif
        for j, (p, off, dur) in enumerate(seq):
            d = dur * scale
            if hold_last and j == len(seq) - 1:
                d = hold_last
            n(LULLABY, p + transpose, t0 + off * scale, t0 + off * scale + d, vel - j * 1.5)

    phrase(14.0, 0, 1.0, 70, count=4)                             # first fragment
    phrase(22.0, 0, 1.0, 66)
    phrase(36.0, 0, 1.1, 62)                                      # lullaby sinks with every repetition
    phrase(50.0, -1, 1.2, 60)
    phrase(64.0, -2, 1.25, 58)
    phrase(75.0, -3, 1.3, 56, count=4)
    phrase(86.0, -12, 1.4, 76)                                    # Rite: an octave down, slower
    phrase(100.0, -12, 1.4, 74)
    phrase(116.0, -18, 1.6, 72, count=5)                          # a tritone below itself
    stop = [(83, 0.0), (86, 1.1), (84, 2.2), (83, 3.3)]           # final, dying music box
    for j, (p, off) in enumerate(stop):
        n(LULLABY, p, 140.0 + off * 1.6, 140.0 + off * 1.6 + 0.9, 56 - j * 3)
    n(LULLABY, 77, 140.0 + 4.6 * 1.6 + 1.5, 140.0 + 4.6 * 1.6 + 1.5 + 9.0, 50)  # F5 - never resolves

    # ---------------------------------------------------------------- 05 TRITONE FOGHORN
    for st, vel in [(80.0, 92), (88.0, 96), (96.0, 100), (104.0, 104), (112.0, 110), (117.0, 112)]:
        chord(FOGHORN, [35, 41], st, 4.6, vel)                    # B1 + F2
    chord(FOGHORN, [35, 41, 48], 121.0, 6.4, 116)                 # + C3 (b9) final blast
    chord(FOGHORN, [35, 41], 162.0, 7.0, 48)                      # distant echo through the dark

    # ---------------------------------------------------------------- 06 BOWED IRON
    chord(IRON, [77, 84], 48.0, 31.5, 52)                         # F5 + C6 resonance
    chord(IRON, [71, 72, 77], 96.0, 31.6, 62)                     # B4 C5 F5
    n(IRON, 83, 157.0, 186.0, 46)                                 # B5 - flatline tone

    # ---------------------------------------------------------------- 07 SOLAR WIND
    chord(WIND, [59, 66], 0.0, 186.0, 70)                         # B3 + F#4 bed (cutoff automated)

    return notes


AUTOMATION = [
    # (track, target, points)
    # trim envelope stacks with the fader level
    (WIND, "trim", [(0.0, -30.0), (12.0, 0.0), (128.0, 0.0), (128.6, -8.0), (160.0, -8.0), (188.0, -40.0)]),
    (WIND, {"fx": 0, "param": V["flt1_cut"]},
     [(0.0, cut(54.0)), (80.0, cut(60.0)), (124.0, cut(84.0)), (127.9, cut(84.0)), (128.3, cut(50.0)), (188.0, cut(44.0))]),
    (FOGHORN, {"fx": 0, "param": V["flt1_cut"]},
     [(80.0, cut(50.0)), (121.0, cut(66.0)), (127.5, cut(70.0)), (160.0, cut(46.0))]),
    (CHOIR, {"fx": 0, "param": V["flt1_fx"]},                     # vowel slowly opens ("oo" -> "ah") then closes
     [(0.0, 0.25), (80.0, 0.45), (124.0, 0.70), (128.5, 0.30), (176.0, 0.20)]),
    (LULLABY, {"fx": 0, "param": V["flt1_cut"]},                  # music box loses its brightness as it dies
     [(0.0, cut(88.0)), (128.0, cut(80.0)), (170.0, cut(70.0))]),
]


async def set_reaverbate(b, idx, cfg):
    fx = await b.request("add_fx", {"track": idx, "name": "ReaVerbate"})
    fx_idx = fx.get("index", 1) if isinstance(fx, dict) else 1
    params = [
        {"param": "Wet", "display_value": cfg["wet_db"]},
        {"param": "Dry", "display_value": 0.0},
        {"param": "Room size", "value": cfg["room"]},
        {"param": "Dampening", "value": cfg["damp"]},
    ]
    for p in params:
        try:
            await b.request("set_fx_params", {"track": idx, "fx": fx_idx, "params": [p]})
        except Exception as e:  # noqa: BLE001 - keep building even if a name differs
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
        await b.request("update_track", {"track": idx, "volume_db": spec["volume_db"], "pan": spec["pan"],
                                         "color": spec["color"]})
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
        item = await b.request("create_midi_item", {"track": t_indices[i], "start": 0.0, "end": TOTAL_LEN,
                                                    "name": spec["name"]})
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
    await b.request("render", {"directory": OUT_ROOT, "name": RAW_NAME, "start": 0.0, "end": TOTAL_LEN,
                               "sample_rate": 48000, "channels": 2, "bit_depth": 24}, timeout=300.0)
    await b.request("call", {"fn": "SetEditCurPos", "args": [0.0, True, False]})

    # Voidforge Audio Standards: 35 Hz HPF, peak <= -10.0 dB (WAV target -10.2, MP3 target -10.5)
    # Two-pass: filter + fades first, then exact peak gain on the processed signal.
    pre = os.path.join(OUT_ROOT, f"{BASENAME}_pre.wav")
    fade_st = TOTAL_LEN - 10.0
    subprocess.run(["ffmpeg", "-y", "-v", "error", "-i", RAW_WAV_PATH, "-af",
                    f"highpass=f=35:poles=2,highpass=f=35:poles=2,afade=t=in:st=0:d=0.8,afade=t=out:st={fade_st}:d=10",
                    "-c:a", "pcm_f32le", "-ar", "48000", "-ac", "2", pre], check=True)
    p = peak_db(pre)
    g_wav, g_mp3 = -10.2 - p, -10.5 - p
    print(f"Processed peak {p:.2f} dB -> {g_wav:+.2f} dB (WAV) / {g_mp3:+.2f} dB (MP3)")
    subprocess.run(["ffmpeg", "-y", "-v", "error", "-i", pre, "-af", f"volume={g_wav:.3f}dB",
                    "-c:a", "pcm_s16le", "-ar", "48000", "-ac", "2", WAV_PATH], check=True)
    subprocess.run(["ffmpeg", "-y", "-v", "error", "-i", pre, "-af", f"volume={g_mp3:.3f}dB",
                    "-c:a", "libmp3lame", "-ar", "48000", "-ac", "2", "-b:a", "192k", MP3_PATH], check=True)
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
