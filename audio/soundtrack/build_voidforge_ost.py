import asyncio
import json
import os
import subprocess
from reaper_mcp.bridge import Bridge

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
WAV_DIR = os.path.join(OUT_ROOT, "wav")
MP3_DIR = os.path.join(OUT_ROOT, "mp3")
RPP_PATH = os.path.join(OUT_ROOT, "Voidforge_OST.rpp")

os.makedirs(WAV_DIR, exist_ok=True)
os.makedirs(MP3_DIR, exist_ok=True)

# Vital VST3 parameter indices (verified on Vital Basic VST3)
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

# 6 dedicated Vital instruments sculpted for dark, submerged, wide-stereo cinema
TRACK_SPECS = [
    {
        "name": "01 Sub Foundation",
        "volume_db": -1.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.85, "osc1_uni_v": 0.0, "osc1_spread": 0.0, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.30, "flt1_res": 0.05, "flt1_drv": 0.08, "flt1_mix": 1.0,
            "env1_atk": 0.40, "env1_dec": 0.45, "env1_sus": 0.95, "env1_rel": 0.48,
            "cho_on": 0.0, "rev_on": 0.0, "del_on": 0.0,
            "vol": 0.78,
        },
    },
    {
        "name": "02 Dark Analog Pad",
        "volume_db": -3.0,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.72, "osc1_uni_v": 0.45, "osc1_uni_d": 0.34, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.58, "osc2_tr": 0.375, "osc2_uni_v": 0.35, "osc2_uni_d": 0.30, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.48, "flt1_res": 0.14, "flt1_drv": 0.10, "flt1_mix": 1.0,
            "env1_atk": 0.60, "env1_dec": 0.55, "env1_sus": 0.88, "env1_rel": 0.64,
            "cho_on": 1.0, "cho_mix": 0.55, "cho_freq": 0.25,
            "rev_on": 1.0, "rev_mix": 0.50, "rev_size": 0.84, "rev_dec": 0.72, "rev_pre_hi": 0.50,
            "del_on": 0.0,
            "vol": 0.76,
        },
    },
    {
        "name": "03 Haunting Swell Brass",
        "volume_db": -3.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.76, "osc1_uni_v": 0.35, "osc1_uni_d": 0.26, "osc1_spread": 0.95, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.56, "osc2_tr": 0.50, "osc2_uni_v": 0.28, "osc2_uni_d": 0.22, "osc2_spread": 0.90, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.52, "flt1_res": 0.20, "flt1_drv": 0.18, "flt1_mix": 1.0,
            "env1_atk": 0.56, "env1_dec": 0.50, "env1_sus": 0.86, "env1_rel": 0.56,
            "cho_on": 1.0, "cho_mix": 0.38, "cho_freq": 0.22,
            "rev_on": 1.0, "rev_mix": 0.52, "rev_size": 0.86, "rev_dec": 0.75, "rev_pre_hi": 0.52,
            "del_on": 0.0,
            "vol": 0.76,
        },
    },
    {
        "name": "04 Veiled Motif Bell",
        "volume_db": -4.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.70, "osc1_uni_v": 0.18, "osc1_uni_d": 0.16, "osc1_spread": 0.90, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.58, "flt1_res": 0.16, "flt1_drv": 0.06, "flt1_mix": 1.0,
            "env1_atk": 0.25, "env1_dec": 0.58, "env1_sus": 0.24, "env1_rel": 0.66,
            "cho_on": 1.0, "cho_mix": 0.30,
            "del_on": 1.0, "del_mix": 0.30, "del_fb": 0.55,
            "rev_on": 1.0, "rev_mix": 0.56, "rev_size": 0.88, "rev_dec": 0.78, "rev_pre_hi": 0.50,
            "vol": 0.74,
        },
    },
    {
        "name": "05 Tension Pulse",
        "volume_db": -4.0,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.78, "osc1_uni_v": 0.22, "osc1_uni_d": 0.18, "osc1_spread": 0.70, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.50, "osc2_tr": 0.375, "osc2_uni_v": 0.0, "osc2_spread": 0.35, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.42, "flt1_res": 0.24, "flt1_drv": 0.20, "flt1_mix": 1.0,
            "env1_atk": 0.14, "env1_dec": 0.36, "env1_sus": 0.14, "env1_rel": 0.32,
            "cho_on": 0.0,
            "rev_on": 1.0, "rev_mix": 0.28, "rev_size": 0.65, "rev_dec": 0.50, "rev_pre_hi": 0.44,
            "del_on": 0.0,
            "vol": 0.76,
        },
    },
    {
        "name": "06 Atmospheric Drone",
        "volume_db": -5.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.66, "osc1_uni_v": 0.50, "osc1_uni_d": 0.40, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.56, "osc2_tr": 0.5833, "osc2_uni_v": 0.38, "osc2_uni_d": 0.34, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.44, "flt1_res": 0.16, "flt1_drv": 0.08, "flt1_mix": 1.0,
            "env1_atk": 0.70, "env1_dec": 0.60, "env1_sus": 0.90, "env1_rel": 0.70,
            "cho_on": 1.0, "cho_mix": 0.62, "cho_freq": 0.18,
            "rev_on": 1.0, "rev_mix": 0.64, "rev_size": 0.92, "rev_dec": 0.82, "rev_pre_hi": 0.46,
            "del_on": 0.0,
            "vol": 0.72,
        },
    },
]

# 5 Independent Sections (60 BPM -> 1 beat = 1.0s)
# Each section has a clean start and natural tail fade before the next section begins.
SECTIONS = [
    {"id": "01_Threshold",   "label": "01 Threshold (Intro / Atmosphere)", "start": 0.0,   "end": 48.0},
    {"id": "02_The_Descent", "label": "02 The Descent (Main Haunting Theme)", "start": 52.0, "end": 116.0},
    {"id": "03_Fracture",    "label": "03 Fracture (Tension / Exploration)", "start": 120.0, "end": 176.0},
    {"id": "04_Breach",      "label": "04 Breach (Encounter Intensity)", "start": 180.0, "end": 236.0},
    {"id": "05_Aftermath",   "label": "05 Aftermath (Outro / Resolution)", "start": 240.0, "end": 288.0},
]

def build_notes():
    """Original D Minor / D Phrygian composition across 6 tracks and 5 sections."""
    # Track indices: 0=Sub, 1=Pad, 2=Swell, 3=Motif, 4=Pulse, 5=Drone
    tracks = {i: [] for i in range(6)}

    def add_chord(t_idx, pitches, start, dur, vel=82):
        for p in pitches:
            tracks[t_idx].append({"pitch": p, "start": start, "end": start + dur, "velocity": vel})

    # --- SECTION 1: 01_Threshold (0.0 - 48.0s) ---
    # Sparse emergence: deep D1 sub, evolving drone, slow dark pad bloom
    s = 0.0
    add_chord(5, [50, 57], s + 0.5, 42.0, vel=68)          # D3 + A3 atmospheric drone
    add_chord(0, [38], s + 4.0, 18.0, vel=78)              # D2 sub
    add_chord(0, [34], s + 22.0, 12.0, vel=76)             # Bb1 sub (b6 gravity)
    add_chord(0, [38], s + 34.0, 9.0, vel=72)              # D2 settle
    add_chord(1, [50, 57, 62, 65], s + 8.0, 14.0, vel=70)  # Dm pad
    add_chord(1, [46, 53, 57, 62], s + 22.0, 12.0, vel=74) # Bbmaj7 pad
    add_chord(1, [50, 57, 60, 65], s + 34.0, 9.0, vel=64)  # Dm7 fade
    # Sparse distant motif notes
    for pitch, off, dur, vel in [(69, 14.0, 4.0, 62), (65, 20.0, 4.5, 58), (64, 28.0, 5.0, 56), (62, 36.0, 6.0, 52)]:
        tracks[3].append({"pitch": pitch, "start": s + off, "end": s + off + dur, "velocity": vel})

    # --- SECTION 2: 02_The_Descent (52.0 - 116.0s) ---
    # Main haunting theme inspired by the 1:45 character: patient 8s swells, b6/Phrygian ache, deep sub shift
    s = 52.0
    add_chord(5, [50, 57], s + 0.5, 58.0, vel=72)
    # Patient 8-second harmonic arc: Dm -> Bbmaj7 -> Gm9 -> Eb/D (Phrygian b2) -> Bb -> A7sus4 -> Dm -> Low G1 pedal
    prog = [
        (0.0,  8.0, 38, [50, 57, 62, 65], [50, 57, 65], 84),  # Dm
        (8.0,  8.0, 34, [46, 53, 57, 62], [46, 57, 62], 88),  # Bbmaj7 (haunting b6)
        (16.0, 8.0, 31, [43, 50, 53, 58], [43, 53, 58], 86),  # Gm7 (deep G1!)
        (24.0, 8.0, 39, [51, 55, 58, 62], [51, 58, 62], 90),  # Ebmaj7 (Phrygian mystery)
        (32.0, 8.0, 38, [50, 57, 62, 65], [50, 57, 65], 88),  # Dm return
        (40.0, 8.0, 34, [46, 53, 58, 62], [46, 58, 65], 92),  # Bb emotional peak
        (48.0, 10.0, 31, [43, 50, 57, 62], [43, 50, 57], 80), # Deep G1 pedal resolve
    ]
    for off, dur, sub_p, pad_p, swell_p, vel in prog:
        add_chord(0, [sub_p], s + off, dur - 0.3, vel=vel)
        add_chord(1, pad_p, s + off, dur - 0.4, vel=vel - 6)
        add_chord(2, swell_p, s + off + 0.5, dur - 0.8, vel=vel - 2)

    # Haunting slow original motif over The Descent
    motif2 = [
        (74, 4.0, 4.0, 74), (72, 9.0, 3.5, 70), (70, 13.0, 4.0, 72),
        (69, 18.0, 5.0, 76), (65, 25.0, 4.5, 72), (63, 30.0, 3.0, 68),
        (62, 34.0, 5.5, 74), (70, 41.0, 4.5, 78), (69, 46.0, 4.0, 74), (62, 51.0, 6.0, 66),
    ]
    for p, off, dur, vel in motif2:
        tracks[3].append({"pitch": p, "start": s + off, "end": s + off + dur, "velocity": vel})

    # --- SECTION 3: 03_Fracture (120.0 - 176.0s) ---
    # Exploration & eerie tension: muted low pulse, Phrygian dissonance, veiled glass tones
    s = 120.0
    add_chord(5, [50, 51, 57], s + 0.5, 50.0, vel=64)  # D + Eb + A eerie cluster drone
    # Subtle muted pulse (every 2 beats = 2.0s)
    pulse_roots = [38]*8 + [39]*4 + [38]*4 + [34]*4 + [33]*4
    for i, p in enumerate(pulse_roots):
        t = s + 2.0 + i * 2.0
        tracks[4].append({"pitch": p, "start": t, "end": t + 1.1, "velocity": 76 if i % 2 == 0 else 64})
    add_chord(0, [38], s + 2.0, 16.0, vel=80)
    add_chord(0, [39], s + 18.0, 8.0, vel=82)
    add_chord(0, [38], s + 26.0, 8.0, vel=78)
    add_chord(0, [34], s + 34.0, 8.0, vel=80)
    add_chord(0, [33], s + 42.0, 8.0, vel=74)
    add_chord(1, [50, 57, 63], s + 6.0, 14.0, vel=72)
    add_chord(1, [51, 57, 62], s + 22.0, 14.0, vel=76)
    add_chord(1, [46, 52, 57], s + 36.0, 14.0, vel=70)
    # Eerie sparse motif
    for p, off, dur, vel in [(75, 8.0, 3.0, 66), (74, 15.0, 3.5, 64), (69, 24.0, 4.0, 70), (70, 32.0, 4.0, 68), (64, 42.0, 5.0, 62)]:
        tracks[3].append({"pitch": p, "start": s + off, "end": s + off + dur, "velocity": vel})

    # --- SECTION 4: 04_Breach (180.0 - 236.0s) ---
    # Encounter intensity: driving 1-second muted low pulse, powerful dark brass swells, deep sub progression
    s = 180.0
    add_chord(5, [50, 57, 62], s + 0.5, 50.0, vel=76)
    # Driving 1.0s pulse (48 beats)
    breach_roots = [38]*12 + [34]*12 + [31]*12 + [33]*12
    for i, p in enumerate(breach_roots):
        t = s + 1.0 + i * 1.0
        vel = 94 if i % 4 == 0 else (80 if i % 2 == 0 else 68)
        tracks[4].append({"pitch": p, "start": t, "end": t + 0.65, "velocity": vel})
    breach_chords = [
        (0.0,  12.0, 38, [50, 57, 62, 65], [50, 57, 62, 69], 96),
        (12.0, 12.0, 34, [46, 53, 58, 62], [46, 53, 62, 65], 98),
        (24.0, 12.0, 31, [43, 50, 55, 58], [43, 50, 58, 62], 100),
        (36.0, 14.0, 33, [45, 52, 57, 61], [45, 52, 57, 64], 94),
    ]
    for off, dur, sub_p, pad_p, swell_p, vel in breach_chords:
        add_chord(0, [sub_p], s + off, dur - 0.2, vel=vel)
        add_chord(1, pad_p, s + off, dur - 0.3, vel=vel - 8)
        add_chord(2, swell_p, s + off + 0.25, dur - 0.5, vel=vel)
    # Dramatic dark melodic line
    for p, off, dur, vel in [(74, 4.0, 4.0, 84), (77, 8.0, 4.0, 88), (74, 14.0, 5.0, 86), (70, 20.0, 4.0, 84), (69, 26.0, 6.0, 90), (67, 34.0, 4.0, 82), (69, 40.0, 8.0, 80)]:
        tracks[3].append({"pitch": p, "start": s + off, "end": s + off + dur, "velocity": vel})

    # --- SECTION 5: 05_Aftermath (240.0 - 288.0s) ---
    # Receding swells, solitary motif, clean fade to silence
    s = 240.0
    add_chord(5, [50, 57], s + 0.5, 40.0, vel=64)
    add_chord(0, [38], s + 0.5, 16.0, vel=76)
    add_chord(0, [34], s + 16.5, 12.0, vel=70)
    add_chord(0, [38], s + 28.5, 12.0, vel=62)
    add_chord(1, [50, 57, 62, 65], s + 1.0, 15.0, vel=72)
    add_chord(1, [46, 53, 57, 62], s + 16.5, 12.0, vel=66)
    add_chord(1, [50, 57, 62], s + 28.5, 12.0, vel=56)
    add_chord(2, [50, 57, 65], s + 2.0, 14.0, vel=68)
    for p, off, dur, vel in [(69, 6.0, 5.0, 66), (65, 14.0, 5.0, 62), (64, 22.0, 5.0, 58), (62, 30.0, 9.0, 52)]:
        tracks[3].append({"pitch": p, "start": s + off, "end": s + off + dur, "velocity": vel})

    return tracks

async def main():
    b = Bridge()
    print("Connected to REAPER:", await b.request("ping"))

    # 1. Clear existing tracks & markers for a clean studio project
    state = await b.request("project_state", {})
    existing_tracks = [t["index"] for t in state.get("tracks", [])]
    if existing_tracks:
        await b.request("delete_tracks", {"tracks": existing_tracks})
    for m in state.get("markers", []):
        await b.request("delete_marker", {"id": m["id"], "region": m.get("region", False)})

    # 2. Set tempo to 60 BPM
    await b.request("set_tempo", {"bpm": 60.0})

    # 3. Create 6 Vital instrument tracks + configure Vital sound design + add ReaEQ
    track_indices = []
    for spec in TRACK_SPECS:
        tr = await b.request("create_instrument_track", {
            "name": spec["name"],
            "instrument": "VST3i: Vital (Vital Audio)",
        })
        idx = tr["index"]
        track_indices.append(idx)
        await b.request("update_track", {"track": idx, "volume_db": spec["volume_db"]})

        # Apply Vital patch parameters
        param_updates = [{"param": V[k], "value": val} for k, val in spec["params"].items()]
        await b.request("set_fx_params", {"track": idx, "fx": 0, "params": param_updates})

        # Add ReaEQ on every track for clean mix shaping
        await b.request("add_fx", {"track": idx, "name": "ReaEQ"})
        print(f"Created track {idx}: {spec['name']} ({len(param_updates)} Vital params set)")

    # 4. Create MIDI items & insert notes per section so the project is cleanly editable
    all_notes = build_notes()
    for t_idx in range(6):
        notes = all_notes[t_idx]
        if not notes:
            continue
        for sec in SECTIONS:
            sec_notes = [n for n in notes if sec["start"] <= n["start"] < sec["end"]]
            if not sec_notes:
                continue
            item = await b.request("create_midi_item", {
                "track": track_indices[t_idx],
                "start": sec["start"],
                "end": sec["end"],
                "name": f"{sec['id']} - {TRACK_SPECS[t_idx]['name']}",
            })
            # Pass absolute project times with relative=False to avoid negative PPQ wrap
            abs_notes = [
                {
                    "pitch": n["pitch"],
                    "start": round(n["start"], 4),
                    "end": round(n["end"], 4),
                    "velocity": n["velocity"],
                }
                for n in sec_notes
            ]
            await b.request("add_midi_notes", {"item": item["guid"], "relative": False, "notes": abs_notes})

    # 5. Add timeline markers for all 5 sections
    for sec in SECTIONS:
        await b.request("add_marker", {"position": sec["start"], "name": sec["label"]})
    await b.request("add_marker", {"position": SECTIONS[-1]["end"], "name": "END"})

    # 6. Save editable REAPER project (.rpp)
    await b.request("call", {"fn": "Main_SaveProjectEx", "args": [0, RPP_PATH, 0]})
    print(f"Saved REAPER project: {RPP_PATH}")

    # 7. Render each section independently (24-bit / 48 kHz WAV) + export 320 kbps MP3
    for sec in SECTIONS:
        wav_file = os.path.join(WAV_DIR, f"{sec['id']}.wav")
        mp3_file = os.path.join(MP3_DIR, f"{sec['id']}.mp3")
        if os.path.exists(wav_file):
            os.remove(wav_file)
        print(f"Rendering section: {sec['id']} ({sec['start']}s - {sec['end']}s)...", flush=True)
        res = await b.request("render", {
            "directory": WAV_DIR,
            "name": sec["id"],
            "start": sec["start"],
            "end": sec["end"],
            "sample_rate": 48000,
            "channels": 2,
            "bit_depth": 24,
        }, timeout=90.0)
        subprocess.run(
            ["ffmpeg", "-y", "-v", "error", "-i", wav_file, "-codec:a", "libmp3lame", "-b:a", "320k", mp3_file],
            check=True,
        )
        print(f"  -> WAV & MP3 done: {sec['id']}", flush=True)

    # 8. Render complete combined soundtrack (0.0s - 288.0s)
    full_wav = os.path.join(OUT_ROOT, "Voidforge_OST_Full.wav")
    full_mp3 = os.path.join(OUT_ROOT, "Voidforge_OST_Full.mp3")
    if os.path.exists(full_wav):
        os.remove(full_wav)
    print("Rendering complete combined soundtrack...", flush=True)
    await b.request("render", {
        "directory": OUT_ROOT,
        "name": "Voidforge_OST_Full",
        "start": 0.0,
        "end": SECTIONS[-1]["end"],
        "sample_rate": 48000,
        "channels": 2,
        "bit_depth": 24,
    }, timeout=180.0)
    subprocess.run(
        ["ffmpeg", "-y", "-v", "error", "-i", full_wav, "-codec:a", "libmp3lame", "-b:a", "320k", full_mp3],
        check=True,
    )
    print("All renders complete!", flush=True)

asyncio.run(main())
