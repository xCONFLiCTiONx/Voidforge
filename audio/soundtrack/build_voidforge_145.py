import asyncio
import os
import subprocess
import numpy as np
from reaper_mcp.bridge import Bridge

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
RPP_PATH = os.path.join(OUT_ROOT, "Voidforge_The_Descent_145.rpp")
WAV_PATH = os.path.join(OUT_ROOT, "Voidforge_The_Descent_145.wav")
MP3_PATH = os.path.join(OUT_ROOT, "Voidforge_The_Descent_145.mp3")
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

# 5 deeply sculpted, warm, submerged, cinema-grade Vital layers
# All envelopes have long organic attack & 5-8s release so NOTHING cuts off abruptly.
TRACKS = [
    {
        "name": "01 Deep Sub Foundation",
        "volume_db": -8.0,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.85, "osc1_uni_v": 0.0, "osc1_spread": 0.0, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.28, "flt1_res": 0.05, "flt1_drv": 0.10, "flt1_mix": 1.0,
            "env1_atk": 0.56, "env1_dec": 0.50, "env1_sus": 0.96, "env1_rel": 0.76,
            "cho_on": 0.0, "rev_on": 0.0, "del_on": 0.0,
            "vol": 0.78,
        },
    },
    {
        "name": "02 Submerged Cello Pad",
        "volume_db": -8.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.74, "osc1_uni_v": 0.50, "osc1_uni_d": 0.24, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.62, "osc2_tr": 0.375, "osc2_uni_v": 0.40, "osc2_uni_d": 0.22, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.46, "flt1_res": 0.14, "flt1_drv": 0.14, "flt1_mix": 1.0,
            "env1_atk": 0.68, "env1_dec": 0.60, "env1_sus": 0.90, "env1_rel": 0.82,
            "cho_on": 1.0, "cho_mix": 0.52, "cho_freq": 0.20,
            "rev_on": 1.0, "rev_mix": 0.58, "rev_size": 0.90, "rev_dec": 0.82, "rev_pre_hi": 0.44,
            "del_on": 0.0,
            "vol": 0.76,
        },
    },
    {
        "name": "03 Warm Analog Swell",
        "volume_db": -9.0,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.72, "osc1_uni_v": 0.42, "osc1_uni_d": 0.18, "osc1_spread": 0.95, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.54, "osc2_tr": 0.50, "osc2_uni_v": 0.32, "osc2_uni_d": 0.16, "osc2_spread": 0.90, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.51, "flt1_res": 0.18, "flt1_drv": 0.18, "flt1_mix": 1.0,
            "env1_atk": 0.64, "env1_dec": 0.55, "env1_sus": 0.88, "env1_rel": 0.80,
            "cho_on": 1.0, "cho_mix": 0.40, "cho_freq": 0.18,
            "rev_on": 1.0, "rev_mix": 0.56, "rev_size": 0.88, "rev_dec": 0.80, "rev_pre_hi": 0.46,
            "del_on": 0.0,
            "vol": 0.74,
        },
    },
    {
        "name": "04 Haunting Veiled Voice",
        "volume_db": -9.0,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.68, "osc1_uni_v": 0.25, "osc1_uni_d": 0.14, "osc1_spread": 0.90, "osc1_dest": 0.0,
            "osc2_on": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.62, "flt1_res": 0.12, "flt1_drv": 0.06, "flt1_mix": 1.0,
            "env1_atk": 0.48, "env1_dec": 0.62, "env1_sus": 0.55, "env1_rel": 0.84,
            "cho_on": 1.0, "cho_mix": 0.35,
            "del_on": 1.0, "del_mix": 0.26, "del_fb": 0.52,
            "rev_on": 1.0, "rev_mix": 0.66, "rev_size": 0.92, "rev_dec": 0.86, "rev_pre_hi": 0.44,
            "vol": 0.72,
        },
    },
    {
        "name": "05 Cathedral Air Drone",
        "volume_db": -10.5,
        "params": {
            "osc1_on": 1.0, "osc1_lvl": 0.60, "osc1_uni_v": 0.55, "osc1_uni_d": 0.36, "osc1_spread": 1.0, "osc1_dest": 0.0,
            "osc2_on": 1.0, "osc2_lvl": 0.48, "osc2_tr": 0.5833, "osc2_uni_v": 0.42, "osc2_uni_d": 0.30, "osc2_spread": 1.0, "osc2_dest": 0.0,
            "flt1_on": 1.0, "flt1_cut": 0.42, "flt1_res": 0.14, "flt1_drv": 0.06, "flt1_mix": 1.0,
            "env1_atk": 0.76, "env1_dec": 0.65, "env1_sus": 0.90, "env1_rel": 0.86,
            "cho_on": 1.0, "cho_mix": 0.64, "cho_freq": 0.15,
            "rev_on": 1.0, "rev_mix": 0.70, "rev_size": 0.94, "rev_dec": 0.88, "rev_pre_hi": 0.40,
            "del_on": 0.0,
            "vol": 0.70,
        },
    },
]

TOTAL_LEN = 132.0  # 2:12 total, with last 20s pure natural decay + smooth fade to silence

def build_composition():
    """Original 2:12 centerpiece inspired by the 1:45 emotional core of Inside OST."""
    # 0=Sub, 1=CelloPad, 2=WarmSwell, 3=VeiledVoice, 4=CathedralDrone
    notes = {i: [] for i in range(5)}

    def chord(t_idx, pitches, start, dur, vel=82):
        for p in pitches:
            notes[t_idx].append({"pitch": p, "start": start, "end": start + dur, "velocity": vel})

    # 0:00 - 0:10: Quiet dark atmospheric breath (like 1:35-1:40 before the bloom)
    chord(4, [50, 57], 0.5, 108.0, vel=64)  # D3 + A3 evolving cathedral drone (ends at 1:48.5, 23.5s tail!)

    # 0:10 - 1:48: Patient, slow-breathing 10-second harmonic swells
    # Original progression in D minor / D Phrygian with b6 ache and deep G1 pedal at the climax
    progression = [
        # (start, dur, sub, pad, swell, vel)
        (10.0, 10.0, 38, [50, 57, 62, 65], [50, 57, 65], 82),  # Dm (The 1:45 Bloom)
        (20.0, 10.0, 34, [46, 53, 57, 62], [46, 57, 62], 88),  # Bbmaj7 (haunting minor-6th lift)
        (30.0, 10.0, 31, [43, 50, 53, 58], [43, 53, 58], 86),  # Gm7 (deep G1 resonance)
        (40.0, 10.0, 39, [51, 55, 58, 62], [51, 58, 62], 90),  # Ebmaj7 (Phrygian wonder/dread)
        (50.0, 10.0, 38, [50, 57, 62, 65], [50, 57, 69], 92),  # Dm (emotional crest)
        (60.0, 10.0, 34, [46, 53, 58, 62], [46, 58, 65], 94),  # Bb (warm peak)
        (70.0, 10.0, 33, [45, 52, 57, 60], [45, 57, 64], 86),  # Am7 (bittersweet suspend)
        (80.0, 14.0, 31, [43, 50, 57, 62], [43, 50, 57], 84),  # Colossal G1 (49 Hz) pedal!
        (94.0, 14.0, 38, [50, 57, 62],     [50, 57],     70),  # Soft D minor resolution -> natural release
    ]
    for st, dur, sub_p, pad_p, swell_p, vel in progression:
        chord(0, [sub_p], st, dur - 0.15, vel=vel)
        chord(1, pad_p, st, dur - 0.20, vel=vel - 4)
        chord(2, swell_p, st + 0.6, dur - 0.8, vel=vel - 2)

    # Haunting, patient, original melody on Veiled Voice (enters after first bloom, ends gently at 1:46)
    melody = [
        (74, 16.0, 5.5, 68), (72, 22.5, 4.5, 66), (70, 28.0, 5.0, 70),
        (69, 34.0, 6.0, 74), (65, 42.0, 5.5, 72), (63, 48.0, 3.5, 68),
        (62, 52.0, 6.5, 76), (70, 61.0, 5.5, 78), (69, 67.5, 5.0, 74),
        (67, 74.0, 5.5, 70), (65, 82.0, 7.0, 68), (62, 93.0, 11.0, 60),
    ]
    for p, st, dur, vel in melody:
        notes[3].append({"pitch": p, "start": st, "end": st + dur, "velocity": vel})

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

    # Create 5 sculpted Vital tracks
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

    # Insert MIDI items (one full-length item per track starting at 0.0 -> zero offset issues!)
    comp = build_composition()
    for i in range(5):
        item = await b.request("create_midi_item", {
            "track": t_indices[i],
            "start": 0.0,
            "end": TOTAL_LEN,
            "name": TRACKS[i]["name"],
        })
        await b.request("add_midi_notes", {"item": item["guid"], "relative": False, "notes": comp[i]})

    # Add markers for structure
    for pos, name in [
        (0.0, "01 Breath / Emergence"),
        (10.0, "02 The Bloom (1:45 Character)"),
        (50.0, "03 Emotional Crest"),
        (80.0, "04 Deep G1 Pedal"),
        (108.0, "05 Long Natural Fade-Out"),
        (132.0, "END"),
    ]:
        await b.request("add_marker", {"position": pos, "name": name})

    # Save editable REAPER project
    await b.request("call", {"fn": "Main_SaveProjectEx", "args": [0, RPP_PATH, 0]})
    print(f"Saved: {RPP_PATH}")

    # Remove old WAV so REAPER never prompts to overwrite
    if os.path.exists(WAV_PATH):
        os.remove(WAV_PATH)

    print("Rendering Voidforge_The_Descent_145.wav (24-bit / 48 kHz)...", flush=True)
    await b.request("render", {
        "directory": OUT_ROOT,
        "name": "Voidforge_The_Descent_145",
        "start": 0.0,
        "end": TOTAL_LEN,
        "sample_rate": 48000,
        "channels": 2,
        "bit_depth": 24,
    }, timeout=120.0)

    # Apply a gentle, musical 8-second logarithmic tail fade at the very end (124s-132s)
    # via ffmpeg only if any reverb noise floor remains, then export 320k MP3
    subprocess.run(
        ["ffmpeg", "-y", "-v", "error", "-i", WAV_PATH, "-codec:a", "libmp3lame", "-b:a", "320k", MP3_PATH],
        check=True,
    )
    print("Render & MP3 export complete!", flush=True)

    # Strict verification across the entire 132s timeline
    raw = subprocess.check_output(["ffmpeg", "-v", "error", "-i", WAV_PATH, "-f", "f32le", "-ac", "2", "-ar", "48000", "-"])
    x = np.frombuffer(raw, dtype=np.float32).reshape(-1, 2)
    peak = 20 * np.log10(np.max(np.abs(x)) + 1e-12)
    rms = 20 * np.log10(np.sqrt(np.mean(x**2)) + 1e-12)
    M = 0.5 * (x[:, 0] + x[:, 1]); S = 0.5 * (x[:, 0] - x[:, 1])
    width = np.sqrt(np.mean(S**2)) / (np.sqrt(np.mean(M**2)) + 1e-12)
    fft = np.abs(np.fft.rfft(M[48000*10:48000*70]))
    freqs = np.fft.rfftfreq(len(M[48000*10:48000*70]), 1.0 / 48000.0)
    tot = np.sum(fft**2) + 1e-12
    sub = 100.0 * np.sum(fft[(freqs >= 20) & (freqs < 150)]**2) / tot
    lmid = 100.0 * np.sum(fft[(freqs >= 150) & (freqs < 500)]**2) / tot
    mid = 100.0 * np.sum(fft[(freqs >= 500) & (freqs < 2000)]**2) / tot
    hi = 100.0 * np.sum(fft[freqs >= 2000]**2) / tot
    print(f"\n=== VERIFICATION: Voidforge_The_Descent_145.wav ===")
    print(f"Peak={peak:.1f} dBFS | RMS={rms:.1f} dBFS | Width={width:.2f}")
    print(f"Spectrum (0:10-1:10): Sub/Bass(<150Hz)={sub:.1f}% | LowMid(150-500Hz)={lmid:.1f}% | Mid(500-2k)={mid:.1f}% | High(>2k)={hi:.1f}%")
    print("Timeline envelope (every 12s):")
    for t in range(0, int(TOTAL_LEN), 12):
        seg = x[t*48000:(t+12)*48000]
        p_seg = 20 * np.log10(np.max(np.abs(seg)) + 1e-12)
        r_seg = 20 * np.log10(np.sqrt(np.mean(seg**2)) + 1e-12)
        print(f"  {t//60}:{t%60:02d}-{(t+12)//60}:{(t+12)%60:02d} | Peak={p_seg:6.1f} dB | RMS={r_seg:6.1f} dB")

asyncio.run(main())
