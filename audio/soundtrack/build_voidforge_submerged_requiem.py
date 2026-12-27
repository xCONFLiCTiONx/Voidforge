"""Voidforge - "Submerged Requiem" (original, 3:10, D Dark Aeolian/Phrygian, 52 BPM).

Crafted directly from the sonic DNA of Michael's favorite dark-ambient moments:
  * Bone-conduction / submerged warmth: core energy sculpted in 80-550 Hz (warm bass
    + low-mid), zero muddy <55 Hz sub rumble, zero harsh >2 kHz glare.
  * 360-degree ultra-wide stereo field (unison spread + dark cavernous ReaVerbate).
  * Zero bells, zero music boxes, zero percussion, zero foghorns.
  * Heartbreaking Dm(add9)/A, Dm(b6), Bbmaj7(#11), and Gm(add9)/D voicings with
    slow, woozy tape-style pitch drift and intimate semitone inner-voice rubs.

Usage (REAPER open with reaper-mcp bridge running):
    C:\\Users\\Michael\\AppData\\Roaming\\uv\\tools\\reaper-mcp\\Scripts\\python.exe ^
        E:\\Voidforge\\audio\\soundtrack\\build_voidforge_submerged_requiem.py [--no-new-tab] [--no-render]
"""
import asyncio
import os
import subprocess
import sys

import numpy as np
from reaper_mcp.bridge import Bridge

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
BASENAME = "Voidforge_Submerged_Requiem"
RPP_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.rpp")
RAW_NAME = f"{BASENAME}_Raw"
RAW_WAV_PATH = os.path.join(OUT_ROOT, f"{RAW_NAME}.wav")
WAV_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.wav")
MP3_PATH = os.path.join(OUT_ROOT, f"{BASENAME}.mp3")

TEMPO = 52.0
TOTAL_LEN = 190.0  # 3:10, last 16s pure submerged cathedral decay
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
        "name": "01 Warm Pedal Foundation (A2 / D2)",
        "volume_db": -10.5, "pan": 0.0, "color": "#162038",
        "reverb": {"wet_db": -14.0, "room": 0.92, "damp": 0.84},
        "params": {
            # Warm 73-147 Hz foundation (D2-D3), no muddy sub-50Hz boom
            "osc1_on": 1.0, "osc1_lvl": 0.84, "osc1_uni_v": 0.20, "osc1_uni_d": 0.14, "osc1_spread": 0.65, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_model": ANALOG, "flt1_cut": cut(52.0), "flt1_res": 0.10, "flt1_drv": 0.10, "flt1_mix": 1.0,
            "env1_atk": 0.76, "env1_dec": 0.60, "env1_sus": 0.96, "env1_rel": 0.88,
            "cho_on": 1.0, "cho_mix": 0.30, "cho_freq": 0.06,
            "rev_on": 1.0, "rev_mix": 0.45, "rev_size": 0.92, "rev_dec": 0.84, "rev_pre_hi": 0.28,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.76,
        },
    },
    {
        "name": "02 Submerged Skull-Filtered Organ",
        "volume_db": -9.5, "pan": 0.0, "color": "#261E42",
        "reverb": {"wet_db": -6.5, "room": 0.96, "damp": 0.78},
        "params": {
            # Core Inside-style warm 110-500 Hz bone-conducted organ pad
            "osc1_on": 1.0, "osc1_lvl": 0.80, "osc1_uni_v": 0.56, "osc1_uni_d": 0.24, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.52, "osc2_tr": tr(0), "osc2_tune": 0.514, "osc2_uni_v": 0.44, "osc2_uni_d": 0.28, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": ANALOG, "flt1_cut": cut(64.0), "flt1_res": 0.16, "flt1_drv": 0.08, "flt1_mix": 1.0,
            "env1_atk": 0.80, "env1_dec": 0.62, "env1_sus": 0.94, "env1_rel": 0.90,
            "cho_on": 1.0, "cho_mix": 0.58, "cho_freq": 0.07,
            "rev_on": 1.0, "rev_mix": 0.78, "rev_size": 0.97, "rev_dec": 0.92, "rev_pre_hi": 0.30,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.76,
        },
    },
    {
        "name": "03 Tape-Drifting Inner-Voice Rub",
        "volume_db": -11.5, "pan": -0.08, "color": "#3D1E36",
        "reverb": {"wet_db": -6.0, "room": 0.97, "damp": 0.76},
        "params": {
            # Woozy, slightly detuned inner voices for E4-F4 / A3-Bb3 semitone rubs
            "osc1_on": 1.0, "osc1_lvl": 0.74, "osc1_tune": 0.486, "osc1_uni_v": 0.42, "osc1_uni_d": 0.30, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.54, "osc2_tune": 0.516, "osc2_uni_v": 0.36, "osc2_uni_d": 0.32, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": LADDER, "flt1_cut": cut(66.0), "flt1_res": 0.20, "flt1_drv": 0.06, "flt1_mix": 1.0,
            "env1_atk": 0.84, "env1_dec": 0.65, "env1_sus": 0.92, "env1_rel": 0.92,
            "cho_on": 1.0, "cho_mix": 0.64, "cho_freq": 0.05,
            "rev_on": 1.0, "rev_mix": 0.82, "rev_size": 0.98, "rev_dec": 0.94, "rev_pre_hi": 0.32,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.72,
        },
    },
    {
        "name": "04 Hollow Fifth Breath (Opening & Exit)",
        "volume_db": -12.5, "pan": 0.08, "color": "#1C3B47",
        "reverb": {"wet_db": -5.5, "room": 0.98, "damp": 0.70},
        "params": {
            # Pure, floating organ-sine fifths inspired by 0:00-1:33
            "osc1_on": 1.0, "osc1_lvl": 0.72, "osc1_uni_v": 0.38, "osc1_uni_d": 0.18, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.36, "osc2_tr": tr(12), "osc2_tune": 0.494, "osc2_uni_v": 0.28, "osc2_uni_d": 0.22, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": ANALOG, "flt1_cut": cut(70.0), "flt1_res": 0.12, "flt1_drv": 0.04, "flt1_mix": 1.0,
            "env1_atk": 0.84, "env1_dec": 0.65, "env1_sus": 0.90, "env1_rel": 0.92,
            "cho_on": 1.0, "cho_mix": 0.56, "cho_freq": 0.06,
            "rev_on": 1.0, "rev_mix": 0.84, "rev_size": 0.98, "rev_dec": 0.94, "rev_pre_hi": 0.36,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.68,
        },
    },
    {
        "name": "05 Dark Formant Shadow",
        "volume_db": -13.5, "pan": 0.0, "color": "#2C1838",
        "reverb": {"wet_db": -7.0, "room": 0.96, "damp": 0.78},
        "params": {
            # Soft, dark "oo" vocal warmth tucked underneath the organ
            "osc1_on": 1.0, "osc1_lvl": 0.74, "osc1_uni_v": 0.52, "osc1_uni_d": 0.26, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.34, "osc2_tr": tr(12), "osc2_uni_v": 0.38, "osc2_uni_d": 0.28, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": FORMANT, "flt1_fx": 0.20, "flt1_fy": 0.18, "flt1_fres": 0.66, "flt1_mix": 1.0,
            "flt1_cut": cut(62.0), "flt1_res": 0.22, "flt1_drv": 0.06,
            "env1_atk": 0.82, "env1_dec": 0.65, "env1_sus": 0.92, "env1_rel": 0.90,
            "cho_on": 1.0, "cho_mix": 0.52, "cho_freq": 0.08,
            "rev_on": 1.0, "rev_mix": 0.80, "rev_size": 0.97, "rev_dec": 0.92, "rev_pre_hi": 0.30,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.70,
        },
    },
    {
        "name": "06 Distant Spectral Halo",
        "volume_db": -23.0, "pan": 0.0, "color": "#1E2D36",
        "reverb": {"wet_db": -4.0, "room": 0.98, "damp": 0.55},
        "params": {
            # Whisper-quiet upper-harmonic veil so playback stays clean on all speakers
            "osc1_on": 1.0, "osc1_lvl": 0.60, "osc1_uni_v": 0.60, "osc1_uni_d": 0.30, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.44, "osc2_tr": tr(12), "osc2_uni_v": 0.48, "osc2_uni_d": 0.34, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_model": ANALOG, "flt1_cut": cut(86.0), "flt1_res": 0.10, "flt1_drv": 0.0, "flt1_mix": 1.0,
            "env1_atk": 0.86, "env1_dec": 0.65, "env1_sus": 0.90, "env1_rel": 0.92,
            "cho_on": 1.0, "cho_mix": 0.60, "cho_freq": 0.06,
            "rev_on": 1.0, "rev_mix": 0.88, "rev_size": 0.98, "rev_dec": 0.94, "rev_pre_hi": 0.44,
            "del_on": 0.0, "dist_on": 0.0, "vol": 0.58,
        },
    },
]

PEDAL, ORGAN, RUB, FIFTH, FORM, HALO = range(6)

MARKERS = [
    (0.0, "I. Still Water (Hollow Fifths)"),
    (28.0, "II. Submerged Organ (Dm add9 / A)"),
    (68.0, "III. The Semitone Rub (Dm b6 & Bbmaj7#11)"),
    (112.0, "IV. Deepest Immersion (Gm add9 / D -> Eb#11)"),
    (148.0, "V. Return to Stillness (Dm add9)"),
    (174.0, "Cathedral Decay"),
    (TOTAL_LEN, "END (3:10)"),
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

    # ---------------------------------------------------------------- 04 HOLLOW FIFTH BREATH
    # Opens the piece like 0:00-1:33: weightless, pure fifths in D minor
    chord(FIFTH, [62, 69], 0.5, 29.0, 58)          # D4 + A4
    chord(FIFTH, [64, 69], 16.0, 18.0, 48)         # E4 + A4 gentle bloom
    chord(FIFTH, [62, 69], 146.0, 28.0, 52)        # Return in the final dissolution

    # ---------------------------------------------------------------- 01 WARM PEDAL FOUNDATION
    # Warm 73-147 Hz bass pedals (A2=45, D2=38, Bb1=34->Bb2=46, G2=43, Eb2=39)
    pedal_prog = [
        (24.0, 24.0, 45, 76),   # A2 (110 Hz) — intimate, non-boomy anchor
        (48.0, 20.0, 38, 82),   # D2 (73.4 Hz)
        (68.0, 22.0, 46, 84),   # Bb2 (116.5 Hz)
        (90.0, 22.0, 45, 86),   # A2 (110 Hz)
        (112.0, 18.0, 43, 88),  # G2 (98 Hz)
        (130.0, 18.0, 39, 86),  # Eb2 (77.8 Hz) — dark Phrygian descent
        (148.0, 26.0, 45, 70),  # A2 -> dissolve
    ]
    for st, dur, p, vel in pedal_prog:
        n(PEDAL, p, st, st + dur, vel)

    # ---------------------------------------------------------------- 02 SUBMERGED SKULL-FILTERED ORGAN
    # Overlapping 18-24s chords in the warm 146-440 Hz sweet spot
    organ_prog = [
        (26.0, 23.0, [50, 57, 62, 64], 74),        # Dm(add9)/A (D3, A3, D4, E4)
        (48.0, 21.0, [50, 53, 57, 64], 80),        # Dm(add9) (D3, F3, A3, E4)
        (68.0, 23.0, [46, 53, 57, 62, 64], 84),    # Bbmaj7(#11) (Bb2, F3, A3, D4, E4)
        (90.0, 23.0, [45, 50, 53, 58, 62], 88),    # Dm(b6)/A (A2, D3, F3, Bb3, D4)
        (112.0, 19.0, [43, 50, 55, 58, 62], 90),   # Gm(add9) (G2, D3, G3, Bb3, D4)
        (130.0, 19.0, [51, 55, 58, 62], 86),       # Ebmaj7 (Eb3, G3, Bb3, D4)
        (148.0, 26.0, [50, 57, 62, 64], 66),       # Dm(add9)/A final exhale
    ]
    for st, dur, ch, vel in organ_prog:
        chord(ORGAN, ch, st, dur, vel)

    # ---------------------------------------------------------------- 03 TAPE-DRIFTING INNER-VOICE RUB
    # Intimate, woozy semitone rubs that swell gently inside the organ chords
    rub_prog = [
        (32.0, 18.0, [64, 65], 58),                # E4 + F4 heartbreaking rub
        (54.0, 16.0, [57, 58], 64),                # A3 + Bb3 dark rub
        (74.0, 18.0, [64, 65], 68),                # E4 + F4
        (95.0, 18.0, [57, 58, 64], 72),            # A3 + Bb3 + E4
        (116.0, 16.0, [62, 63], 74),               # D4 + Eb4 (like 22:39!)
        (134.0, 15.0, [62, 63, 65], 68),           # D4 + Eb4 + F4
        (152.0, 20.0, [64, 65], 50),               # Final quiet E4 + F4 rub
    ]
    for st, dur, ch, vel in rub_prog:
        chord(RUB, ch, st, dur, vel)

    # ---------------------------------------------------------------- 05 DARK FORMANT SHADOW
    form_prog = [
        (48.0, 21.0, [50, 57, 62], 62),
        (68.0, 23.0, [53, 57, 64], 68),
        (90.0, 23.0, [50, 58, 62], 74),
        (112.0, 19.0, [50, 55, 58], 78),
        (130.0, 19.0, [51, 58, 62], 72),
    ]
    for st, dur, ch, vel in form_prog:
        chord(FORM, ch, st, dur, vel)

    # ---------------------------------------------------------------- 06 DISTANT SPECTRAL HALO
    chord(HALO, [62, 69], 10.0, 160.0, 56)

    return notes


AUTOMATION = [
    # Organ filter breathes very gently between 320 Hz and 520 Hz
    (ORGAN, {"fx": 0, "param": V["flt1_cut"]},
     [(26.0, cut(58.0)), (70.0, cut(64.0)), (118.0, cut(68.0)), (148.0, cut(60.0)), (176.0, cut(54.0))]),
    # Inner-voice rub filter opens softly during the middle acts
    (RUB, {"fx": 0, "param": V["flt1_cut"]},
     [(32.0, cut(62.0)), (95.0, cut(68.0)), (120.0, cut(70.0)), (160.0, cut(60.0))]),
    # Formant shadow vowel breathes gently
    (FORM, {"fx": 0, "param": V["flt1_fx"]},
     [(48.0, 0.18), (95.0, 0.34), (120.0, 0.42), (148.0, 0.20)]),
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

    # Inside OST bone-conduction warmth: 55 Hz HPF (keeps warm bass, removes muddy sub rumble)
    # + gentle 1200 Hz low-pass warmth, peak <= -10.2 dB (WAV) / -10.5 dB (MP3)
    pre = os.path.join(OUT_ROOT, f"{BASENAME}_pre.wav")
    fade_st = TOTAL_LEN - 12.0
    subprocess.run([
        "ffmpeg", "-y", "-v", "error", "-i", RAW_WAV_PATH, "-af",
        f"highpass=f=55:poles=2,highpass=f=55:poles=2,lowpass=f=1400:poles=2,afade=t=in:st=0:d=1.5,afade=t=out:st={fade_st}:d=12",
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
