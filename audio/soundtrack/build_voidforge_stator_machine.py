import asyncio
import os
import subprocess
import numpy as np
from reaper_mcp.bridge import Bridge

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
RPP_PATH = os.path.join(OUT_ROOT, "Voidforge_Stator_Machine.rpp")
RAW_WAV_PATH = os.path.join(OUT_ROOT, "Voidforge_Stator_Machine_Raw.wav")
WAV_PATH = os.path.join(OUT_ROOT, "Voidforge_Stator_Machine.wav")
MP3_PATH = os.path.join(OUT_ROOT, "Voidforge_Stator_Machine.mp3")
os.makedirs(OUT_ROOT, exist_ok=True)

# Verified Vital VST3 parameter indices
V = {
    "osc1_on": 384, "osc1_lvl": 382, "osc1_tr": 391, "osc1_uni_v": 396, "osc1_uni_d": 395, "osc1_spread": 390, "osc1_dest": 501,
    "osc2_on": 407, "osc2_lvl": 405, "osc2_tr": 414, "osc2_uni_v": 419, "osc2_uni_d": 418, "osc2_spread": 413, "osc2_dest": 503,
    "osc3_on": 515,
    "flt1_on": 114, "flt1_cut": 104, "flt1_res": 115, "flt1_drv": 105, "flt1_mix": 112,
    "env1_atk": 48, "env1_dec": 50, "env1_sus": 54, "env1_rel": 52,
    "cho_on": 8, "cho_mix": 4, "cho_voices": 554, "cho_freq": 6,
    "rev_on": 445, "rev_mix": 440, "rev_size": 550, "rev_dec": 439, "rev_pre_lo": 447, "rev_pre_hi": 446,
    "del_on": 35, "del_mix": 30, "del_fb": 31,
    "dist_on": 45,
    "vol": 462,
}

# 6 sculpted Vital VST3 layers:
# Biosphere / Deathprod "Stator" cavernous dark ambient + a subtle, hypnotic peek of
# oiled-steel metallic machinery ("Reptile" intro texture) woven into the pulse.
TRACKS = [
    {
        "name": "01 Stator Sub Abyss",
        "volume_db": -7.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.88, "osc1_uni_v": 0.0, "osc1_spread": 0.0, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.25, "flt1_res": 0.08, "flt1_drv": 0.14, "flt1_mix": 1.0,
            "env1_atk": 0.62, "env1_dec": 0.50, "env1_sus": 0.96, "env1_rel": 0.80,
            "cho_on": 0.0, "rev_on": 0.0, "del_on": 0.0, "dist_on": 0.0,
            "vol": 0.78,
        },
    },
    {
        "name": "02 Deathprod Analog Drone",
        "volume_db": -8.0,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.76, "osc1_uni_v": 0.56, "osc1_uni_d": 0.28, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.60, "osc2_tr": 0.375, "osc2_uni_v": 0.44, "osc2_uni_d": 0.26, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.41, "flt1_res": 0.18, "flt1_drv": 0.18, "flt1_mix": 1.0,
            "env1_atk": 0.72, "env1_dec": 0.60, "env1_sus": 0.92, "env1_rel": 0.86,
            "cho_on": 1.0, "cho_mix": 0.58, "cho_freq": 0.14,
            "rev_on": 1.0, "rev_mix": 0.72, "rev_size": 0.94, "rev_dec": 0.88, "rev_pre_hi": 0.38,
            "del_on": 0.0, "dist_on": 0.0,
            "vol": 0.74,
        },
    },
    {
        "name": "03 Frozen Radio Shimmer",
        "volume_db": -12.0,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.62, "osc1_uni_v": 0.50, "osc1_uni_d": 0.34, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.48, "osc2_tr": 0.5833, "osc2_uni_v": 0.40, "osc2_uni_d": 0.30, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.54, "flt1_res": 0.22, "flt1_drv": 0.08, "flt1_mix": 1.0,
            "env1_atk": 0.78, "env1_dec": 0.65, "env1_sus": 0.88, "env1_rel": 0.88,
            "cho_on": 1.0, "cho_mix": 0.62, "cho_freq": 0.12,
            "del_on": 1.0, "del_mix": 0.28, "del_fb": 0.54,
            "rev_on": 1.0, "rev_mix": 0.78, "rev_size": 0.96, "rev_dec": 0.90, "rev_pre_hi": 0.44,
            "dist_on": 0.0,
            "vol": 0.68,
        },
    },
    {
        "name": "04 Distant Hull Pressure Swell",
        "volume_db": -9.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.72, "osc1_uni_v": 0.42, "osc1_uni_d": 0.22, "osc1_spread": 0.92, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.56, "osc2_tr": 0.50, "osc2_uni_v": 0.34, "osc2_uni_d": 0.18, "osc2_spread": 0.88, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.40, "flt1_res": 0.24, "flt1_drv": 0.22, "flt1_mix": 1.0,
            "env1_atk": 0.70, "env1_dec": 0.58, "env1_sus": 0.88, "env1_rel": 0.84,
            "cho_on": 1.0, "cho_mix": 0.42, "cho_freq": 0.16,
            "rev_on": 1.0, "rev_mix": 0.62, "rev_size": 0.92, "rev_dec": 0.84, "rev_pre_hi": 0.40,
            "del_on": 0.0, "dist_on": 0.0,
            "vol": 0.72,
        },
    },
    {
        "name": "05 Oiled-Steel Machinery Pulse",
        "volume_db": -12.5,
        "params": {
            # Resonant, saturated metallic piston/servo pulse (Reptile-style oiled steel peek)
            "osc1_on": 1.0, "osc1_lvl": 0.82, "osc1_uni_v": 0.25, "osc1_uni_d": 0.42, "osc1_spread": 0.65, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.64, "osc2_tr": 0.5625, "osc2_uni_v": 0.18, "osc2_uni_d": 0.38, "osc2_spread": 0.55, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.36, "flt1_res": 0.56, "flt1_drv": 0.38, "flt1_mix": 1.0,
            "env1_atk": 0.02, "env1_dec": 0.28, "env1_sus": 0.0, "env1_rel": 0.24,
            "cho_on": 0.0,
            "dist_on": 1.0,
            "del_on": 1.0, "del_mix": 0.34, "del_fb": 0.48,
            "rev_on": 1.0, "rev_mix": 0.54, "rev_size": 0.88, "rev_dec": 0.74, "rev_pre_hi": 0.42,
            "vol": 0.62,
        },
    },
    {
        "name": "06 Distant Servo Latch",
        "volume_db": -14.5,
        "params": {
            # Sparse, cavernous high-metallic relay / latch ping
            "osc1_on": 1.0, "osc1_lvl": 0.72, "osc1_uni_v": 0.18, "osc1_uni_d": 0.48, "osc1_spread": 0.85, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.52, "osc2_tr": 0.6458, "osc2_uni_v": 0.12, "osc2_uni_d": 0.44, "osc2_spread": 0.80, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.48, "flt1_res": 0.62, "flt1_drv": 0.30, "flt1_mix": 1.0,
            "env1_atk": 0.008, "env1_dec": 0.20, "env1_sus": 0.0, "env1_rel": 0.20,
            "cho_on": 0.0,
            "dist_on": 1.0,
            "del_on": 1.0, "del_mix": 0.38, "del_fb": 0.52,
            "rev_on": 1.0, "rev_mix": 0.68, "rev_size": 0.92, "rev_dec": 0.82, "rev_pre_hi": 0.46,
            "vol": 0.56,
        },
    },
]

TOTAL_LEN = 144.0  # 2:24 total, last ~20s pure cavernous natural decay


def build_composition():
    """
    Original 2:24 dark-ambient piece in C minor / C Phrygian (60 BPM).
    Core: Biosphere / Deathprod 'Stator' cavernous tape-saturated space drones.
    Accent: A restrained, hypnotic peek of oiled-steel robotic machinery (Reptile texture).
    """
    notes = {i: [] for i in range(6)}

    def chord(t_idx, pitches, start, dur, vel=80):
        for p in pitches:
            notes[t_idx].append({"pitch": p, "start": start, "end": start + dur, "velocity": vel})

    # Track 2 (Frozen Radio Shimmer): continuous icy C3 + G3 Arctic/space halo (0:01 - 2:00)
    chord(2, [48, 55], 1.0, 118.0, vel=62)
    # Subtle Phrygian Db4 shimmer bloom in the middle third (0:48 - 1:32)
    chord(2, [61], 48.0, 44.0, vel=48)

    # Slow, cavernous 12-to-16s harmonic architecture (Stator glacial pacing)
    # Key: C minor / C Phrygian (C=36/48, Db=37/49, Eb=39/51, G=43/55, Ab=44/56)
    progression = [
        # (start, dur, sub, drone_pad, hull_swell, vel)
        (0.5,   16.0, 36, [48, 55, 60],     [48, 55],         74),  # C5 hollow abyss
        (16.5,  16.0, 36, [48, 55, 58, 63], [48, 55, 63],     80),  # Cm7 dark open space
        (32.5,  16.0, 32, [44, 51, 55, 60], [44, 55, 60],     84),  # Abmaj7 (icy lift)
        (48.5,  16.0, 37, [49, 55, 60, 63], [49, 55, 63],     86),  # Db(maj7#11) - Stator/Phrygian dread
        (64.5,  16.0, 36, [48, 55, 60, 63], [48, 55, 67],     88),  # Cm (deep cavernous core)
        (80.5,  16.0, 31, [43, 50, 55, 58], [43, 50, 58],     84),  # Gm7 (colossal G1 49Hz floor)
        (96.5,  14.0, 32, [44, 51, 56, 60], [44, 51, 60],     78),  # Ab5 (slow exhale)
        (110.5, 14.0, 36, [48, 55, 60],     [48, 55],         66),  # C5 resolution -> natural 20s tail
    ]
    for st, dur, sub_p, pad_p, swell_p, vel in progression:
        chord(0, [sub_p], st, dur - 0.15, vel=vel)
        chord(1, pad_p, st, dur - 0.20, vel=vel - 4)
        chord(3, swell_p, st + 1.2, dur - 1.5, vel=vel - 6)

    # Track 4 (Oiled-Steel Machinery Pulse):
    # Subtle, hypnotic, slow mechanical pattern (NOT constant, NOT loud drums).
    # Enters softly at 0:28, locks into a slow 4s/8s breathing machinery cycle 0:44-1:44, fades out by 1:52.
    # Foreshadowing (0:28 - 0:40): just two quiet mechanical breaths
    for t_hit, pitch, vel in [(28.0, 36, 48), (36.0, 36, 54), (38.5, 43, 44)]:
        notes[4].append({"pitch": pitch, "start": t_hit, "end": t_hit + 0.35, "velocity": vel})

    # Core hypnotic machinery pattern (0:44 - 1:44, 15 four-second bars)
    for bar_idx in range(15):
        t0 = 44.0 + bar_idx * 4.0
        # Leave bar 7 (1:12) open for cavernous breathing room
        if bar_idx == 7:
            continue
        # Soft fade in / fade out of the mechanical layer
        if bar_idx < 2:
            scale = 0.72 + 0.14 * bar_idx
        elif bar_idx >= 13:
            scale = 0.70 - 0.18 * (bar_idx - 13)
        else:
            scale = 1.0

        # Beat 1 (t0 + 0.0): Low oiled-steel piston thump (C2=36, or Db2=37 during Phrygian bar)
        root = 37 if (48.0 <= t0 < 64.0) else 36
        notes[4].append({"pitch": root, "start": t0, "end": t0 + 0.30, "velocity": int(68 * scale)})

        # Beat 2.5 (t0 + 2.5): Metallic servo grind / clank (G2=43 or Ab2=44)
        clank_p = 44 if (bar_idx % 4 == 2) else 43
        notes[4].append({"pitch": clank_p, "start": t0 + 2.5, "end": t0 + 2.78, "velocity": int(56 * scale)})

        # Every 2nd bar at Beat 3.5 (t0 + 3.5): Low robotic double-latch (C2=36)
        if bar_idx % 2 == 1:
            notes[4].append({"pitch": root, "start": t0 + 3.5, "end": t0 + 3.72, "velocity": int(46 * scale)})

    # Track 5 (Distant Servo Latch):
    # Ultra-sparse metallic echoes tucked deep in the reverb (only 8 hits in the whole 2:24 track)
    servo_hits = [
        (34.5, 67, 46),  # G4
        (51.5, 61, 52),  # Db4
        (62.5, 60, 48),  # C4
        (71.5, 67, 50),  # G4
        (83.5, 62, 46),  # D4
        (91.5, 60, 48),  # C4
        (103.5, 67, 42), # G4
        (115.5, 60, 36), # C4 fading ghost
    ]
    for t_hit, pitch, vel in servo_hits:
        notes[5].append({"pitch": pitch, "start": t_hit, "end": t_hit + 0.25, "velocity": vel})

    return notes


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

    # Create 6 sculpted Vital tracks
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

    # Insert MIDI items
    comp = build_composition()
    for i in range(len(TRACKS)):
        item = await b.request("create_midi_item", {
            "track": t_indices[i],
            "start": 0.0,
            "end": TOTAL_LEN,
            "name": TRACKS[i]["name"],
        })
        await b.request("add_midi_notes", {"item": item["guid"], "relative": False, "notes": comp[i]})

    # Add structure markers
    for pos, name in [
        (0.0, "01 Stator Abyss"),
        (28.0, "02 First Metallic Breath"),
        (44.0, "03 Oiled-Steel Pulse"),
        (80.5, "04 Deep G1 Cavern"),
        (110.5, "05 Dissolution"),
        (144.0, "END"),
    ]:
        await b.request("add_marker", {"position": pos, "name": name})

    # Save editable REAPER project
    await b.request("call", {"fn": "Main_SaveProjectEx", "args": [0, RPP_PATH, 0]})
    print(f"Saved: {RPP_PATH}")

    if os.path.exists(RAW_WAV_PATH):
        os.remove(RAW_WAV_PATH)

    print("Rendering Voidforge_Stator_Machine_Raw.wav from REAPER (24-bit / 48 kHz)...", flush=True)
    await b.request("render", {
        "directory": OUT_ROOT,
        "name": "Voidforge_Stator_Machine_Raw",
        "start": 0.0,
        "end": TOTAL_LEN,
        "sample_rate": 48000,
        "channels": 2,
        "bit_depth": 24,
    }, timeout=120.0)

    # Master to Voidforge Audio Standards (35 Hz HPF, peak <= -10.2 dB WAV / -10.5 dB MP3, smooth tail fade)
    raw = subprocess.check_output(["ffmpeg", "-v", "error", "-i", RAW_WAV_PATH, "-f", "f32le", "-ac", "2", "-ar", "48000", "-"])
    x = np.frombuffer(raw, dtype=np.float32).reshape(-1, 2)
    peak_db = 20.0 * np.log10(np.max(np.abs(x)) + 1e-12)
    gain_wav_db = -10.3 - peak_db
    gain_mp3_db = -10.6 - peak_db
    print(f"Raw peak: {peak_db:.2f} dB -> applying {gain_wav_db:+.2f} dB (WAV) / {gain_mp3_db:+.2f} dB (MP3)")

    af_wav = f"highpass=f=35:poles=2,highpass=f=35:poles=2,afade=t=in:st=0:d=1.0,afade=t=out:st=136:d=8.0,volume={gain_wav_db:.2f}dB"
    af_mp3 = f"highpass=f=35:poles=2,highpass=f=35:poles=2,afade=t=in:st=0:d=1.0,afade=t=out:st=136:d=8.0,volume={gain_mp3_db:.2f}dB"

    subprocess.run(
        ["ffmpeg", "-y", "-v", "error", "-i", RAW_WAV_PATH, "-af", af_wav, "-c:a", "pcm_s16le", "-ar", "48000", "-ac", "2", WAV_PATH],
        check=True,
    )
    subprocess.run(
        ["ffmpeg", "-y", "-v", "error", "-i", RAW_WAV_PATH, "-af", af_mp3, "-c:a", "libmp3lame", "-ar", "48000", "-ac", "2", "-b:a", "192k", MP3_PATH],
        check=True,
    )
    if os.path.exists(RAW_WAV_PATH):
        os.remove(RAW_WAV_PATH)

    print("Render & mastering complete!", flush=True)


asyncio.run(main())
