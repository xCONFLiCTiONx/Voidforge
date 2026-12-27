"""Faithful music-only recreation of the 2:02 Titan cue (1:46:03 - 1:48:05).

Synthesizes four lush orchestral stems (Contrabass/Cello C2-Db2 drone,
Dark Low Strings & French Horns, Expressive Mid-Voice Melody/Swells,
Ethereal High Violin Harmonics) plus an authentic Gran Cassa / Bass Drum stem
containing ONLY the real musical hits (no movie SFX, no dialogue, no invented hits).

Usage:
  1. Generate stems with regular Python (numpy + scipy):
       python E:\Voidforge\audio\soundtrack\build_voidforge_titan.py --synth-only
  2. Assemble, save, render, normalize, and reset playhead via REAPER MCP Python:
       C:\Users\Michael\AppData\Roaming\uv\tools\reaper-mcp\Scripts\python.exe ^
           E:\Voidforge\audio\soundtrack\build_voidforge_titan.py
"""
import asyncio
import os
import re
import subprocess
import sys
import wave

OUT_ROOT = r"E:\Voidforge\audio\soundtrack"
WAV_DIR = os.path.join(OUT_ROOT, "wav")
os.makedirs(WAV_DIR, exist_ok=True)

RPP_PATH = os.path.join(OUT_ROOT, "Voidforge_Titan_Monolith.rpp")
RAW_WAV_PATH = os.path.join(OUT_ROOT, "Voidforge_Titan_Monolith_raw.wav")
WAV_PATH = os.path.join(OUT_ROOT, "Voidforge_Titan_Monolith.wav")
MP3_PATH = os.path.join(OUT_ROOT, "Voidforge_Titan_Monolith.mp3")

STEM_PATHS = {
    "sub": os.path.join(WAV_DIR, "Titan_01_Sub_Contrabass.wav"),
    "brass": os.path.join(WAV_DIR, "Titan_02_LowStrings_Horns.wav"),
    "melody": os.path.join(WAV_DIR, "Titan_03_Expressive_Voices.wav"),
    "shimmer": os.path.join(WAV_DIR, "Titan_04_High_Harmonics.wav"),
    "drums": os.path.join(WAV_DIR, "Titan_05_GranCassa_Hits.wav"),
}

SR = 48000
CUE_LEN = 122.0
TAIL_LEN = 6.0
TOTAL_LEN = CUE_LEN + TAIL_LEN  # 128.0s (exact 2:02 cue + 6s natural hall decay)

# Reference-verified musical bass drum hits:
#   5x exact Titan heartbeat/double-pulse motif (NCC = 0.70..0.97 on 3s bar grid):
#     22.90, 40.90 (+18s), 49.90 (+9s), 61.90 (+12s), 73.90 (+12s)
#   Plus 2x single deep orchestral booms (59.40 transition, 87.30 climax).
#   Zero hits in 0:00-0:22.8, 0:25-0:40.8, 0:43-0:49.8, 0:52-0:59.3,
#   1:05.5-1:13.8, 1:16-1:27.2, or 1:28-2:02.
# Tuple: (time_sec, velocity 0..1, f_base_hz, decay_sec, dark_body_amt)
BASS_DRUM_HITS = [
    # 1st Titan double-pulse (after "You're much more of a Thanos")
    (22.90, 0.78, 49.0, 1.9, 0.75),
    (24.10, 0.56, 46.5, 1.7, 0.65),
    # 2nd Titan double-pulse (after "...Master of the Mystic Arts")
    (40.90, 0.78, 49.0, 1.9, 0.75),
    (42.10, 0.56, 46.5, 1.7, 0.65),
    # 3rd Titan double-pulse ("Let me guess... your home?")
    (49.90, 0.78, 48.0, 1.9, 0.75),
    (51.10, 0.56, 46.5, 1.7, 0.65),
    # Deep orchestral boom launching "And it was beautiful" (no SFX whoosh!)
    (59.40, 0.90, 45.0, 2.5, 0.45),
    # 4th Titan double-pulse + soft trailing echo (under lush C swell)
    (61.90, 0.80, 49.0, 1.8, 0.70),
    (63.45, 0.68, 46.5, 1.8, 0.65),
    (64.65, 0.46, 47.0, 1.6, 0.55),
    # 5th Titan double-pulse ("I offered a solution... Genocide")
    (73.90, 0.72, 49.0, 1.9, 0.70),
    (75.10, 0.52, 46.5, 1.7, 0.60),
    # Solo deep climax boom ("...what I predicted came to pass")
    (87.30, 0.86, 44.5, 2.4, 0.40),
]


def _write_wav(path, stereo):
    import numpy as np
    peak = float(np.max(np.abs(stereo))) + 1e-12
    # Normalize each stem cleanly to -6 dBFS peak for balanced REAPER mixing
    out = stereo / peak * (10 ** (-6.0 / 20.0))
    pcm = np.clip(out * 32767.0, -32768, 32767).astype(np.int16)
    with wave.open(path, "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(SR)
        wf.writeframes(pcm.tobytes())


def _midi_hz(m):
    return 440.0 * (2.0 ** ((m - 69.0) / 12.0))


def _apply_hall_reverb(stereo, rng, decay_s=3.4, predelay_ms=26.0, wet=0.38, lp_hz=2800.0):
    """Smooth stereo velvet/noise convolution hall tail (FFT-convolved)."""
    import numpy as np
    from scipy.signal import butter, fftconvolve, sosfiltfilt

    ir_len = int((decay_s + 0.3) * SR)
    t = np.arange(ir_len, dtype=np.float64) / SR
    pd = int(predelay_ms * 0.001 * SR)

    sos_lp = butter(3, lp_hz / (SR / 2), btype="low", output="sos")
    sos_hp = butter(2, 55.0 / (SR / 2), btype="high", output="sos")

    out = np.zeros_like(stereo)
    for ch in range(2):
        noise = rng.standard_normal(ir_len)
        env = np.exp(-t / (decay_s * 0.28)) * (1.0 - np.exp(-t / 0.025))
        ir = sosfiltfilt(sos_lp, noise * env)
        ir = sosfiltfilt(sos_hp, ir)
        ir_d = np.zeros(ir_len + pd, dtype=np.float64)
        # Subtle early reflections for orchestral stage depth
        for er_ms, er_amp in [(14, 0.28), (23, 0.20), (37, 0.16), (53, 0.11)]:
            idx = int(er_ms * 0.001 * SR) + (0 if ch == 0 else 47)
            if idx < len(ir_d):
                ir_d[idx] += er_amp * (1.0 if ch == 0 else -0.9)
        ir_d[pd:] += ir
        ir_d /= (np.sqrt(np.sum(ir_d ** 2)) + 1e-9)

        # Cross-feed slight amount from opposite channel for natural room width
        src = 0.80 * stereo[:, ch] + 0.20 * stereo[:, 1 - ch]
        rev = fftconvolve(src, ir_d, mode="full")[: len(stereo)]
        out[:, ch] = (1.0 - wet) * stereo[:, ch] + wet * rev
    return out


def _render_bowed_voice(
    n_samples,
    freq_curve,
    amp_curve,
    harmonics,
    rng,
    detune_cents=0.0,
    vib_hz=5.0,
    vib_cents=6.0,
    bow_noise=0.015,
    cutoff_hz=2200.0,
):
    """Synthesize a single lush legato bowed string / dark brass voice."""
    import numpy as np
    from scipy.signal import butter, sosfiltfilt

    t = np.arange(n_samples, dtype=np.float64) / SR
    # Slow organic drift + gentle natural vibrato
    vib_phase = rng.uniform(0, 2 * np.pi)
    drift_phase = rng.uniform(0, 2 * np.pi)
    cents_mod = (
        detune_cents
        + vib_cents * np.sin(2 * np.pi * vib_hz * t + vib_phase)
        + 1.8 * np.sin(2 * np.pi * 0.23 * t + drift_phase)
    )
    f_inst = freq_curve * (2.0 ** (cents_mod / 1200.0))
    phase = 2.0 * np.pi * np.cumsum(f_inst) / SR

    sig = np.zeros(n_samples, dtype=np.float64)
    nyq = SR * 0.46
    for h_idx, h_amp in enumerate(harmonics, start=1):
        if h_amp <= 1e-5:
            continue
        # Soft harmonic bloom: higher harmonics slightly stronger when amp swells!
        if h_idx >= 3:
            bloom = 0.55 + 0.65 * np.clip(amp_curve, 0.0, 1.2)
            sig += (h_amp * bloom) * np.sin(phase * h_idx)
        else:
            sig += h_amp * np.sin(phase * h_idx)

    # Subtle rosiny bow / breath texture
    if bow_noise > 0.0:
        n = rng.standard_normal(n_samples)
        sos_b = butter(2, [350 / (SR / 2), min(cutoff_hz, 3200) / (SR / 2)], btype="band", output="sos")
        breath = sosfiltfilt(sos_b, n)
        sig += breath * bow_noise * (0.4 + 0.6 * amp_curve)

    # Warm acoustic body low-pass filter
    if cutoff_hz < nyq:
        sos_lp = butter(3, cutoff_hz / (SR / 2), btype="low", output="sos")
        sig = sosfiltfilt(sos_lp, sig)

    return sig * amp_curve


def _smooth_step(t, t0, t1):
    """Raised cosine fade 0 -> 1 between t0 and t1."""
    import numpy as np
    u = np.clip((t - t0) / max(1e-6, t1 - t0), 0.0, 1.0)
    return 0.5 - 0.5 * np.cos(np.pi * u)


def _envelope_from_knots(t, knots):
    """Piecewise raised-cosine envelope from sorted (time, value) knots."""
    import numpy as np
    y = np.full_like(t, knots[0][1], dtype=np.float64)
    for (t0, v0), (t1, v1) in zip(knots[:-1], knots[1:]):
        mask = (t >= t0) & (t < t1)
        if np.any(mask):
            u = (t[mask] - t0) / max(1e-6, t1 - t0)
            s = 0.5 - 0.5 * np.cos(np.pi * u)
            y[mask] = v0 + (v1 - v0) * s
    y[t >= knots[-1][0]] = knots[-1][1]
    return y


def _pitch_from_segments(t, segs, glide_s=0.45):
    """Continuous MIDI pitch curve with smooth portamento glides across transitions."""
    import numpy as np
    midi = np.full_like(t, float(segs[0][1]), dtype=np.float64)
    for (t0, m0), (t1, m1) in zip(segs[:-1], segs[1:]):
        # Hold m0 until t1 - glide_s/2, glide smoothly into m1
        gs = min(glide_s, (t1 - t0) * 0.5)
        midi[t >= t0] = float(m0)
        g0, g1 = t1 - gs * 0.5, t1 + gs * 0.5
        mask = (t >= g0) & (t < g1)
        if np.any(mask):
            u = (t[mask] - g0) / max(1e-6, g1 - g0)
            midi[mask] = m0 + (m1 - m0) * (0.5 - 0.5 * np.cos(np.pi * u))
    midi[t >= segs[-1][0] + glide_s * 0.5] = float(segs[-1][1])
    return 440.0 * (2.0 ** ((midi - 69.0) / 12.0))


def _render_note_lane(t, notes, harmonics, rng, players, cutoff_hz, vib_hz=5.0, vib_cents=5.5, bow_noise=0.012):
    """Render an expressive polyphonic/overlapping orchestral voice lane.

    Each note tuple: (midi, t_start, t_end, vel, atk_s, rel_s, pan, pitch_bend_end_cents)
    """
    import numpy as np
    from scipy.signal import butter, sosfiltfilt

    stereo = np.zeros((len(t), 2), dtype=np.float64)
    for note in notes:
        if len(note) == 7:
            midi, t0, t1, vel, atk, rel, pan = note
            bend_c = 0.0
        else:
            midi, t0, t1, vel, atk, rel, pan, bend_c = note

        i0 = max(0, int((t0 - 0.05) * SR))
        i1 = min(len(t), int((t1 + rel + 0.1) * SR))
        if i1 <= i0:
            continue
        tl = t[i0:i1]
        env = _smooth_step(tl, t0, t0 + atk) * (1.0 - _smooth_step(tl, t1, t1 + rel))
        # Subtle breath swell across sustained notes
        mid_frac = np.clip((tl - t0) / max(0.5, t1 - t0), 0.0, 1.0)
        swell = 0.90 + 0.16 * np.sin(np.pi * mid_frac)
        amp = env * swell * vel

        # Optional subtle expressive pitch droop/bend
        base_f = _midi_hz(midi)
        if abs(bend_c) > 0.1:
            fc = base_f * (2.0 ** ((bend_c * (mid_frac ** 1.4)) / 1200.0))
        else:
            fc = np.full_like(tl, base_f)

        # Panning weights (constant power)
        ang = (pan + 1.0) * 0.25 * np.pi
        g_l, g_r = np.cos(ang), np.sin(ang)

        seg_l = np.zeros(len(tl), dtype=np.float64)
        seg_r = np.zeros(len(tl), dtype=np.float64)
        for p_idx, (det, p_off, v_mult) in enumerate(players):
            v = _render_bowed_voice(
                len(tl), fc, amp, harmonics, rng,
                detune_cents=det, vib_hz=vib_hz + 0.22 * p_idx, vib_cents=vib_cents,
                bow_noise=bow_noise, cutoff_hz=cutoff_hz,
            ) * v_mult
            ap = np.clip(pan + p_off, -0.95, 0.95)
            a2 = (ap + 1.0) * 0.25 * np.pi
            seg_l += v * np.cos(a2)
            seg_r += v * np.sin(a2)

        stereo[i0:i1, 0] += seg_l / len(players)
        stereo[i0:i1, 1] += seg_r / len(players)

    return stereo


def synth_all_stems():
    import numpy as np
    from scipy.signal import butter, sosfiltfilt

    rng = np.random.default_rng(20180427)
    n_samples = int(TOTAL_LEN * SR)
    t = np.arange(n_samples, dtype=np.float64) / SR

    # =====================================================================
    # 01. DEEP CONTRABASS / CELLO C2 <-> Db2 PEDAL (exact reference timings)
    # =====================================================================
    # Harmonic amplitudes derived directly from 110-118s reference spectrum:
    # H1=0dB, H2=-17dB, H3=-23dB, H4=-15dB, H5=-19dB, H6=-15dB, H7 suppressed
    bass_harm = [1.00, 0.16, 0.08, 0.17, 0.10, 0.14, 0.012, 0.055, 0.032, 0.018]
    bass_segs = [
        (0.0, 36),   # C2
        (5.4, 37),   # Db2
        (10.8, 36),  # C2
        (20.0, 37),  # Db2
        (23.0, 36),  # C2
        (29.3, 37),  # Db2
        (34.8, 36),  # C2
        (43.8, 37),  # Db2
        (47.4, 36),  # C2
        (53.8, 37),  # Db2
        (59.3, 36),  # C2 ("It was... and it was beautiful")
        (68.5, 37),  # Db2
        (72.1, 36),  # C2
        (79.2, 37),  # Db2
        (84.8, 36),  # C2
        (93.8, 37),  # Db2
        (96.4, 36),  # C2 (final pedal through sunrise!)
    ]
    # Exact bass dynamics contour measured in 55-80 Hz band (with soft breath at 82-84.8s)
    bass_env = _envelope_from_knots(t, [
        (0.0, 0.00), (0.6, 0.90), (5.0, 0.94), (10.5, 0.86), (16.5, 0.98),
        (20.0, 0.88), (24.0, 0.62), (29.0, 0.54), (35.0, 0.56), (39.5, 0.62),
        (44.0, 0.52), (48.0, 0.60), (54.0, 0.56), (59.0, 0.50), (61.0, 0.72),
        (66.0, 0.52), (71.0, 0.44), (75.0, 0.46), (80.0, 0.24), (83.6, 0.14),
        (85.5, 0.38), (90.0, 0.48), (94.0, 0.40), (98.0, 0.44), (103.0, 0.48),
        (108.0, 0.60), (114.0, 0.72), (119.0, 0.74), (121.8, 0.08), (124.5, 0.00),
    ])
    # Smooth subtle natural phrasing breath
    bass_fc = _pitch_from_segments(t, bass_segs, glide_s=0.65)
    sub_stereo = np.zeros((n_samples, 2), dtype=np.float64)
    for det, pan, w in [(-3.8, -0.22, 0.32), (0.0, 0.0, 1.0), (4.1, 0.24, 0.32)]:
        v = _render_bowed_voice(
            n_samples, bass_fc, bass_env, bass_harm, rng,
            detune_cents=det, vib_hz=4.4, vib_cents=3.2,
            bow_noise=0.008, cutoff_hz=620.0,
        ) * w
        ang = (pan + 1.0) * 0.25 * np.pi
        sub_stereo[:, 0] += v * np.cos(ang)
        sub_stereo[:, 1] += v * np.sin(ang)

    # Keep true sub fundamental (<95 Hz) mono-centered for rock-solid low end
    sos_low = butter(4, 95.0 / (SR / 2), btype="low", output="sos")
    low_mono = sosfiltfilt(sos_low, 0.5 * (sub_stereo[:, 0] + sub_stereo[:, 1]))
    sub_stereo[:, 0] = (sub_stereo[:, 0] - sosfiltfilt(sos_low, sub_stereo[:, 0])) + low_mono
    sub_stereo[:, 1] = (sub_stereo[:, 1] - sosfiltfilt(sos_low, sub_stereo[:, 1])) + low_mono
    sub_stereo = _apply_hall_reverb(sub_stereo, rng, decay_s=2.6, predelay_ms=22.0, wet=0.22, lp_hz=1100.0)
    _write_wav(STEM_PATHS["sub"], sub_stereo)
    print(f"Synthesized: {STEM_PATHS['sub']}")

    # =====================================================================
    # 02. DARK LOW STRINGS & FRENCH HORNS (warm hollow Csus2 / Dbsus2 bed)
    # =====================================================================
    horn_harm = [1.00, 0.52, 0.28, 0.16, 0.09, 0.05, 0.025, 0.012]
    horn_players = [(-6.5, -0.35, 0.90), (-1.5, -0.05, 1.00), (2.2, 0.12, 0.95), (6.8, 0.36, 0.90)]
    brass_notes = [
        # 0:00 - 23.0: Hollow ominous Csus2 <-> Dbsus2 drone bed
        (48, 0.0, 5.4, 0.42, 0.9, 1.2, -0.20),   # C3
        (62, 0.2, 5.4, 0.40, 1.1, 1.2, 0.25),    # D4
        (67, 0.2, 5.4, 0.50, 1.1, 1.2, -0.15),   # G4

        (49, 5.3, 10.7, 0.42, 1.0, 1.2, -0.20),  # Db3
        (63, 5.4, 10.7, 0.40, 1.1, 1.2, 0.25),   # Eb4
        (68, 5.4, 10.7, 0.48, 1.1, 1.2, -0.15),  # Ab4

        (48, 10.7, 19.9, 0.46, 1.0, 1.2, -0.20), # C3
        (62, 10.8, 19.9, 0.44, 1.1, 1.2, 0.25),  # D4
        (67, 10.8, 19.9, 0.56, 1.1, 1.2, -0.15), # G4

        (49, 19.9, 23.1, 0.44, 0.9, 1.2, -0.20), # Db3
        (63, 20.0, 23.1, 0.40, 0.9, 1.2, 0.25),  # Eb4
        (68, 20.0, 23.1, 0.48, 0.9, 1.2, -0.15), # Ab4

        # 24.4 - 47.4: Warm solemn C/E <-> Db/F horn bed
        (48, 23.6, 29.3, 0.54, 1.3, 1.2, -0.22), # C3
        (60, 24.4, 29.3, 0.46, 1.2, 1.1, 0.15),  # C4
        (67, 24.6, 29.2, 0.36, 1.2, 1.0, -0.25), # G4

        (49, 29.2, 34.8, 0.62, 1.0, 1.2, -0.22), # Db3
        (61, 29.4, 34.8, 0.50, 1.0, 1.2, 0.15),  # Db4
        (68, 29.5, 34.8, 0.44, 1.1, 1.2, -0.25), # Ab4

        (48, 34.7, 43.8, 0.54, 1.1, 1.2, -0.20), # C3
        (60, 34.9, 43.8, 0.44, 1.1, 1.2, 0.15),  # C4
        (67, 34.9, 43.8, 0.46, 1.2, 1.2, -0.25), # G4

        (49, 43.7, 47.5, 0.54, 1.0, 1.2, -0.20), # Db3
        (61, 43.9, 47.5, 0.44, 1.0, 1.2, 0.15),  # Db4
        (68, 43.9, 47.5, 0.42, 1.0, 1.2, -0.25), # Ab4

        # 47.5 - 59.3: Soft C <-> Db suspension before "It was."
        (48, 47.4, 53.8, 0.48, 1.1, 1.2, -0.20), # C3
        (60, 47.5, 53.8, 0.40, 1.2, 1.2, 0.15),  # C4
        (67, 47.5, 53.8, 0.36, 1.2, 1.2, -0.22), # G4

        (49, 53.7, 59.2, 0.42, 1.0, 1.1, -0.20), # Db3
        (61, 53.9, 59.2, 0.34, 1.1, 1.1, 0.15),  # Db4
        (68, 53.9, 59.2, 0.36, 1.1, 1.1, -0.22), # Ab4

        # 59.6 - 68.5: Lush soaring "And it was beautiful" C major/add9 bed
        (48, 59.5, 68.5, 0.72, 1.1, 1.4, -0.22), # C3
        (55, 59.6, 68.5, 0.48, 1.2, 1.4, 0.18),  # G3
        (60, 59.6, 68.5, 0.60, 1.2, 1.4, -0.10), # C4
        (62, 60.0, 68.0, 0.34, 1.4, 1.4, 0.28),  # D4
        (67, 59.8, 68.5, 0.50, 1.2, 1.4, 0.22),  # G4

        # 68.5 - 84.8: Gentle fading C <-> Db dialogue bed (very quiet at 82-84.8!)
        (49, 68.4, 72.1, 0.50, 0.9, 1.1, -0.20), # Db3
        (61, 68.6, 72.1, 0.40, 1.0, 1.1, 0.15),  # Db4
        (68, 68.6, 72.1, 0.38, 1.0, 1.1, -0.22), # Ab4

        (48, 72.0, 79.2, 0.52, 1.0, 1.2, -0.20), # C3
        (55, 72.2, 79.2, 0.36, 1.2, 1.2, 0.22),  # G3
        (60, 72.2, 79.2, 0.48, 1.2, 1.2, -0.10), # C4
        (67, 72.4, 79.2, 0.42, 1.2, 1.2, 0.20),  # G4

        (49, 79.1, 84.2, 0.32, 0.9, 1.8, -0.20), # Db3 (fades low at 82-84.5s)
        (61, 79.2, 83.8, 0.24, 1.0, 1.8, 0.15),  # Db4

        # 84.8 - 96.4: Return on C -> dissolving Db
        (48, 84.8, 93.8, 0.52, 1.2, 1.2, -0.20), # C3
        (60, 85.0, 93.8, 0.48, 1.2, 1.2, 0.10),  # C4
        (67, 86.0, 93.8, 0.46, 1.6, 1.2, -0.20), # G4

        (49, 93.7, 96.5, 0.44, 0.9, 1.2, -0.20), # Db3
        (60, 93.9, 96.4, 0.32, 0.9, 1.2, 0.15),  # C4
        (68, 93.9, 96.5, 0.36, 0.9, 1.2, -0.22), # Ab4

        # 96.4 - 121.5: Tragic Ab/C shimmer -> radiant Cadd9 Sunrise resolution
        (48, 96.4, 120.8, 0.48, 1.3, 2.2, -0.20), # C3 pedal
        (55, 100.0, 120.8, 0.36, 2.2, 2.2, 0.20), # G3
        (60, 100.0, 120.8, 0.62, 2.2, 2.2, -0.10),# C4 warm core
        (62, 101.0, 120.2, 0.34, 2.6, 2.2, 0.28), # D4 Cadd9 glow
        (67, 100.5, 120.8, 0.52, 2.4, 2.2, 0.18), # G4 open fifth
    ]
    brass_stereo = _render_note_lane(
        t, brass_notes, horn_harm, rng, horn_players,
        cutoff_hz=1250.0, vib_hz=4.7, vib_cents=4.5, bow_noise=0.011,
    )
    # Apply gentle overall dynamic breath matching original 4s contour
    brass_env = _envelope_from_knots(t, [
        (0.0, 0.72), (18.0, 0.80), (24.0, 0.86), (31.0, 1.05), (36.0, 0.88),
        (44.0, 0.88), (52.0, 0.68), (58.8, 0.62), (61.2, 1.12), (67.0, 0.78),
        (72.0, 0.84), (80.0, 0.58), (83.8, 0.28), (86.5, 0.72), (93.0, 0.82),
        (98.0, 0.64), (102.0, 0.56), (109.0, 0.78), (116.0, 0.84), (119.5, 0.68),
        (122.2, 0.00),
    ])
    brass_stereo *= brass_env[:, None]
    brass_stereo = _apply_hall_reverb(brass_stereo, rng, decay_s=3.8, predelay_ms=28.0, wet=0.40, lp_hz=2300.0)
    _write_wav(STEM_PATHS["brass"], brass_stereo)
    print(f"Synthesized: {STEM_PATHS['brass']}")

    # =====================================================================
    # 03. EXPRESSIVE MID VOICES (mournful E4-F4 & C5-Db5-Eb5-D5 lines)
    # =====================================================================
    str_harm = [1.00, 0.44, 0.30, 0.16, 0.11, 0.07, 0.04, 0.025, 0.015]
    str_players = [(-7.2, -0.40, 0.85), (-2.4, -0.14, 1.00), (1.9, 0.14, 1.00), (6.5, 0.40, 0.85)]
    mel_notes = [
        # 24.4 - 29.2 (over C2): E4 sustained + D5 -> C5 sigh
        (64, 24.4, 29.2, 0.72, 1.2, 1.0, -0.18),  # E4
        (74, 25.0, 27.6, 0.58, 1.0, 1.1, 0.26),   # D5
        (72, 27.2, 29.3, 0.56, 0.8, 1.0, 0.22),   # C5

        # 29.5 - 34.7 (over Db2): soaring F4 + Db5 -> Eb5 -> Db5 peak
        (65, 29.4, 34.7, 0.86, 0.9, 1.1, -0.18),  # F4
        (73, 29.6, 32.8, 0.82, 0.9, 1.1, 0.24),   # Db5
        (75, 32.2, 34.6, 0.54, 0.9, 1.1, 0.28),   # Eb5

        # 34.8 - 43.7 (over C2): E4 + C5 + D5 gentle release
        (64, 34.8, 43.6, 0.66, 1.0, 1.2, -0.18),  # E4
        (72, 34.9, 40.8, 0.62, 1.0, 1.3, 0.22),   # C5
        (74, 35.4, 37.8, 0.34, 1.1, 1.2, 0.28),   # D5

        # 43.8 - 47.4 (over Db2): F4 + Db5 -> Eb5
        (65, 43.8, 47.4, 0.76, 0.9, 1.1, -0.18),  # F4
        (73, 44.0, 46.8, 0.60, 0.9, 1.1, 0.24),   # Db5
        (75, 45.0, 47.4, 0.48, 0.9, 1.1, 0.28),   # Eb5

        # 47.5 - 53.7 (over C2): E4 + C5 (+ gentle D4 warmth)
        (64, 47.5, 53.6, 0.56, 1.1, 1.2, -0.18),  # E4
        (72, 47.8, 52.8, 0.50, 1.1, 1.3, 0.22),   # C5

        # 53.8 - 58.9 (over Db2): hushed F4 + Db5 + Eb5 before "It was."
        (65, 53.8, 58.8, 0.50, 1.0, 1.2, -0.18),  # F4
        (73, 54.0, 58.4, 0.44, 1.0, 1.2, 0.24),   # Db5
        (75, 55.0, 56.8, 0.28, 0.8, 1.0, 0.28),   # Eb5

        # 59.8 - 68.4 (over C2): SOARING "And it was beautiful" E4 + C5 + D5 + E5 + G5
        (64, 59.7, 68.4, 0.86, 1.1, 1.5, -0.20),  # E4
        (72, 59.9, 68.4, 0.88, 1.1, 1.5, 0.16),   # C5
        (74, 60.5, 64.5, 0.50, 1.2, 1.5, 0.30),   # D5
        (76, 60.3, 63.8, 0.42, 1.2, 1.4, -0.28),  # E5
        (79, 60.2, 65.5, 0.34, 1.4, 1.6, 0.35),   # G5 halo

        # 68.5 - 72.0 (over Db2): F4 + Db5 + Eb5
        (65, 68.5, 72.0, 0.68, 0.9, 1.1, -0.18),  # F4
        (73, 68.8, 71.9, 0.52, 0.9, 1.1, 0.24),   # Db5
        (75, 69.0, 71.6, 0.42, 0.9, 1.1, 0.28),   # Eb5

        # 72.1 - 79.1 (over C2): E4 + C5
        (64, 72.1, 79.1, 0.56, 1.0, 1.2, -0.18),  # E4
        (72, 72.2, 78.6, 0.54, 1.0, 1.2, 0.22),   # C5

        # 79.2 - 84.0 (over Db2): F4 + Db5 fading down into silence ("madman")
        (65, 79.2, 83.8, 0.46, 0.9, 1.8, -0.18),  # F4
        (73, 79.5, 83.6, 0.44, 0.9, 1.8, 0.24),   # Db5

        # 84.8 - 93.8 (over C2): E4 + C5 return -> warm Cadd9 lift at 92s
        (64, 84.9, 93.8, 0.58, 1.2, 1.2, -0.18),  # E4
        (72, 85.0, 86.8, 0.44, 1.0, 1.2, 0.22),   # C5
        (72, 91.8, 93.9, 0.50, 1.0, 1.1, 0.22),   # C5 return
        (74, 92.8, 94.5, 0.36, 0.9, 1.2, 0.28),   # D5

        # 93.8 - 96.4 (over Db2): F4 + Db5 transition into Ab/C
        (65, 93.8, 96.5, 0.56, 0.9, 1.2, -0.18),  # F4
        (73, 94.4, 96.3, 0.38, 0.8, 1.2, 0.24),   # Db5

        # 96.4 - 100.0 (over C2): mournful Ab4 + Eb5 ("I call that... mercy")
        (68, 96.4, 99.9, 0.42, 0.9, 1.5, -0.22, -10.0),  # Ab4 slight sigh
        (75, 96.8, 99.8, 0.36, 0.9, 1.5, 0.26, -8.0),    # Eb5

        # 100.0 - 121.0: Peaceful radiant Cadd9 sunrise voices
        (64, 100.2, 120.8, 0.52, 2.2, 2.4, -0.22), # E4
        (72, 101.0, 120.8, 0.48, 2.4, 2.4, 0.22),  # C5
        (74, 104.0, 119.5, 0.26, 2.8, 2.5, 0.32),  # D5 faint glow
    ]
    mel_stereo = _render_note_lane(
        t, mel_notes, str_harm, rng, str_players,
        cutoff_hz=2350.0, vib_hz=5.1, vib_cents=6.5, bow_noise=0.015,
    )
    mel_stereo = _apply_hall_reverb(mel_stereo, rng, decay_s=4.2, predelay_ms=30.0, wet=0.46, lp_hz=3200.0)
    _write_wav(STEM_PATHS["melody"], mel_stereo)
    print(f"Synthesized: {STEM_PATHS['melody']}")

    # =====================================================================
    # 04. ETHEREAL HIGH VIOLIN HARMONICS (ONLY where actually present!)
    # =====================================================================
    shim_harm = [1.00, 0.26, 0.08, 0.02]
    shim_players = [(-5.0, -0.52, 0.90), (0.0, 0.0, 1.00), (5.2, 0.52, 0.90)]
    shim_notes = [
        # 17.4 - 23.4: Iconic haunting Bb5 + C6 shimmer over C -> Db
        (82, 17.4, 22.8, 0.52, 1.6, 1.4, -0.42),  # Bb5
        (84, 17.6, 23.0, 0.60, 1.6, 1.4, 0.42),   # C6

        # 40.8 - 44.2: Bb5 + C6 shimmer returns over the 40.9s drum motif
        (82, 40.8, 43.8, 0.44, 1.0, 1.3, -0.42),  # Bb5
        (84, 40.9, 44.0, 0.56, 1.0, 1.3, 0.42),   # C6

        # 86.2 - 91.9: Unearthly Gb5 + Bb5 + Db5 + Db6 floating cluster over C2!
        (73, 86.2, 91.6, 0.36, 1.6, 1.5, -0.35),  # Db5
        (78, 86.2, 91.8, 0.46, 1.6, 1.5, 0.30),   # Gb5
        (82, 86.2, 91.5, 0.42, 1.6, 1.5, -0.45),  # Bb5
        (85, 86.4, 91.2, 0.34, 1.8, 1.5, 0.45),   # Db6

        # 92.0 - 96.2: Ethereal G5 + D6 dissolve
        (79, 92.2, 96.0, 0.32, 1.2, 1.4, -0.32),  # G5
        (86, 92.0, 95.8, 0.32, 1.2, 1.4, 0.38),   # D6

        # 96.4 - 100.2: Tragic mournful Ab5 (+ Eb6/C6 halo, gentle expressive sag)
        (80, 96.4, 99.9, 0.72, 0.8, 1.6, -0.18, -14.0), # Ab5 (measured -17c!)
        (84, 97.6, 100.2, 0.24, 1.2, 1.6, 0.35, -10.0), # C6
        (87, 97.5, 99.8, 0.34, 1.1, 1.5, 0.42, -12.0),  # Eb6

        # 100.4 - 121.0: Pure crystalline C6 sunrise halo
        (84, 100.4, 120.8, 0.36, 2.5, 2.5, 0.00), # C6
    ]
    shim_stereo = _render_note_lane(
        t, shim_notes, shim_harm, rng, shim_players,
        cutoff_hz=3600.0, vib_hz=5.4, vib_cents=4.2, bow_noise=0.007,
    )
    shim_stereo = _apply_hall_reverb(shim_stereo, rng, decay_s=4.8, predelay_ms=34.0, wet=0.58, lp_hz=4200.0)
    _write_wav(STEM_PATHS["shimmer"], shim_stereo)
    print(f"Synthesized: {STEM_PATHS['shimmer']}")

    # =====================================================================
    # 05. AUTHENTIC GRAN CASSA / BASS DRUM (ONLY verified 13 real hits!)
    # =====================================================================
    drum_stereo = np.zeros((n_samples, 2), dtype=np.float64)
    sos_thump = butter(3, [50 / (SR / 2), 240 / (SR / 2)], btype="band", output="sos")
    sos_body = butter(3, [105 / (SR / 2), 260 / (SR / 2)], btype="band", output="sos")
    sos_hall = butter(3, [38 / (SR / 2), 210 / (SR / 2)], btype="band", output="sos")

    for t0, vel, f_base, decay, dark_body in BASS_DRUM_HITS:
        dur = decay + 1.8
        ns = int(dur * SR)
        tl = np.arange(ns, dtype=np.float64) / SR

        # Deep felt-mallet pitch drop (1.9x f_base -> f_base)
        f_inst = f_base * (1.0 + 0.92 * np.exp(-tl / 0.065))
        phase = 2.0 * np.pi * np.cumsum(f_inst) / SR

        # Circular membrane modes (fundamental + Bessel J11 + J21)
        mem = (
            1.00 * np.sin(phase) * np.exp(-tl / (decay * 0.56))
            + 0.30 * np.sin(phase * 1.58) * np.exp(-tl / (decay * 0.28))
            + 0.14 * np.sin(phase * 2.14) * np.exp(-tl / (decay * 0.16))
        )

        # Warm muffled felt beater thump
        thump = sosfiltfilt(sos_thump, rng.standard_normal(ns)) * np.exp(-tl / 0.055) * 0.65

        # Subtle dark resonant low-tom/drumhead body (mirrors 138/175/220Hz resonance of the 5x motif)
        body = np.zeros(ns, dtype=np.float64)
        if dark_body > 0.0:
            r_raw = (
                0.45 * np.sin(2 * np.pi * 138.6 * tl) * np.exp(-tl / 0.42)
                + 0.32 * np.sin(2 * np.pi * 174.6 * tl) * np.exp(-tl / 0.32)
                + 0.22 * np.sin(2 * np.pi * 220.0 * tl) * np.exp(-tl / 0.26)
            )
            body = sosfiltfilt(sos_body, r_raw) * (0.28 * dark_body)

        # Smooth 7ms soft-mallet attack (no clicky pop)
        atk = np.minimum(1.0, tl / 0.007)
        hit = np.tanh((mem + thump + body) * (1.05 + 0.35 * vel)) * atk * vel

        # Wide dark orchestral hall bloom
        hl = sosfiltfilt(sos_hall, rng.standard_normal(ns)) * np.exp(-tl / (decay * 0.72)) * (1.0 - np.exp(-tl / 0.035)) * 0.24 * vel
        hr = sosfiltfilt(sos_hall, rng.standard_normal(ns)) * np.exp(-tl / (decay * 0.72)) * (1.0 - np.exp(-tl / 0.035)) * 0.24 * vel

        i0 = int(t0 * SR)
        i1 = min(n_samples, i0 + ns)
        seg_n = i1 - i0
        if seg_n > 0:
            drum_stereo[i0:i1, 0] += hit[:seg_n] + hl[:seg_n]
            drum_stereo[i0:i1, 1] += hit[:seg_n] + hr[:seg_n]

    _write_wav(STEM_PATHS["drums"], drum_stereo)
    print(f"Synthesized: {STEM_PATHS['drums']} ({len(BASS_DRUM_HITS)} verified hits)")


def measure_max_volume(path: str) -> float:
    out = subprocess.check_output(
        ["ffmpeg", "-i", path, "-af", "volumedetect", "-f", "null", "-"],
        stderr=subprocess.STDOUT,
        text=True,
    )
    m = re.search(r"max_volume:\s*([-\d.]+)\s*dB", out)
    return float(m.group(1)) if m else 0.0


async def main():
    # Ensure stems exist (always invoke regular python to regenerate cleanly if missing)
    missing = [p for p in STEM_PATHS.values() if not os.path.exists(p)]
    if missing:
        subprocess.run(["python", os.path.abspath(__file__), "--synth-only"], check=True)

    from reaper_mcp.bridge import Bridge
    b = Bridge()
    print("Connected to REAPER:", await b.request("ping"))

    # Clear existing tracks and markers in the running REAPER project
    state = await b.request("project_state", {})
    existing = [tr["index"] for tr in state.get("tracks", [])]
    if existing:
        await b.request("delete_tracks", {"tracks": existing})
    for m in state.get("markers", []):
        await b.request("delete_marker", {"id": m["id"], "region": m.get("region", False)})

    await b.request("set_tempo", {"bpm": 60.0})

    # Balanced orchestral mix levels matching the reference clip's spectral contour
    track_defs = [
        ("01 Sub Contrabass C2-Db2 Drone", STEM_PATHS["sub"], -3.8),
        ("02 Dark Low Strings & French Horns", STEM_PATHS["brass"], -8.6),
        ("03 Expressive Mid Voices (E4-F4 / C5-Db5)", STEM_PATHS["melody"], -7.8),
        ("04 Ethereal High Harmonics", STEM_PATHS["shimmer"], -13.2),
        ("05 Orchestral Gran Cassa (13 Real Hits)", STEM_PATHS["drums"], -2.4),
    ]

    for name, wav_path, vol_db in track_defs:
        tr = await b.request("create_track", {"name": name})
        idx = tr["index"]
        await b.request("update_track", {"track": idx, "volume_db": vol_db})
        await b.request("insert_media", {"track": idx, "file": wav_path, "position": 0.0})
        await b.request("add_fx", {"track": idx, "name": "ReaEQ"})
        print(f"Loaded track {idx}: {name} ({vol_db:+.1f} dB)")

    # Clear, accurate section markers matching the real 2:02 cue
    markers = [
        (0.0, "0:00 Hollow C2-G4-D4 Drone"),
        (5.4, "0:05.4 Db2 Shift"),
        (10.8, "0:10.8 C2 Return"),
        (17.4, "0:17.4 Bb5-C6 High Shimmer"),
        (22.9, "0:22.9 Drum Motif #1"),
        (24.4, "0:24.4 E4 / D5-C5 Theme"),
        (29.3, "0:29.3 Db2 / F4-Db5-Eb5 Swell"),
        (34.8, "0:34.8 C2 Release"),
        (40.9, "0:40.9 Drum Motif #2 + High Shimmer"),
        (43.8, "0:43.8 Db2 Swell"),
        (47.4, "0:47.4 C2 Suspension"),
        (49.9, "0:49.9 Drum Motif #3"),
        (53.8, "0:53.8 Quiet Db2 Hush"),
        (59.4, "0:59.4 Boom -> Lush C Major Swell"),
        (61.9, "1:01.9 Drum Motif #4"),
        (68.5, "1:08.5 Db2 Fade"),
        (73.9, "1:13.9 Drum Motif #5"),
        (79.2, "1:19.2 Quiet Db2 Drop"),
        (84.8, "1:24.8 C2 Return"),
        (86.2, "1:26.2 Eerie Gb5-Bb5-Db6 Cluster"),
        (87.3, "1:27.3 Solo Boom"),
        (93.8, "1:33.8 Db2 Dissolve"),
        (96.4, "1:36.4 Mournful Ab/C Shimmer"),
        (100.0, "1:40.0 Radiant Cadd9 Sunrise"),
        (122.0, "2:02.0 Cue End (Hall Decay)"),
        (TOTAL_LEN, "END"),
    ]
    for pos, label in markers:
        await b.request("add_marker", {"position": pos, "name": label})

    # Reset edit cursor/playhead to 0.0s before saving
    await b.request("call", {"fn": "SetEditCurPos", "args": [0.0, True, False]})
    await b.request("call", {"fn": "Main_SaveProjectEx", "args": [0, RPP_PATH, 0]})
    print(f"Saved REAPER project: {RPP_PATH}")

    for p in (RAW_WAV_PATH, WAV_PATH, MP3_PATH):
        if os.path.exists(p):
            os.remove(p)

    print(f"Rendering {RAW_WAV_PATH} (24-bit / 48 kHz, {TOTAL_LEN:.1f}s)...", flush=True)
    await b.request("render", {
        "directory": OUT_ROOT,
        "name": "Voidforge_Titan_Monolith_raw",
        "start": 0.0,
        "end": TOTAL_LEN,
        "sample_rate": 48000,
        "channels": 2,
        "bit_depth": 24,
    }, timeout=120.0)

    # Ensure playhead is back at 0.0s after render too!
    await b.request("call", {"fn": "SetEditCurPos", "args": [0.0, True, False]})
    await b.request("call", {"fn": "Main_SaveProjectEx", "args": [0, RPP_PATH, 0]})

    # Normalize to Voidforge Audio Asset Standards:
    # WAV: pcm_s16le, 48 kHz, stereo, peak <= -10.2 dB (target -10.3 dB)
    # MP3: libmp3lame, 48 kHz, stereo, 192 kbps, peak <= -10.0 dB (target -10.6 dB)
    raw_peak = measure_max_volume(RAW_WAV_PATH)
    gain_wav = -10.3 - raw_peak
    gain_mp3 = -10.6 - raw_peak
    print(f"Raw render peak: {raw_peak:.2f} dB -> applying {gain_wav:+.2f} dB (WAV) / {gain_mp3:+.2f} dB (MP3)")

    subprocess.run(
        ["ffmpeg", "-y", "-v", "error", "-i", RAW_WAV_PATH, "-af", f"volume={gain_wav:.2f}dB",
         "-acodec", "pcm_s16le", "-ar", "48000", "-ac", "2", WAV_PATH],
        check=True,
    )
    subprocess.run(
        ["ffmpeg", "-y", "-v", "error", "-i", RAW_WAV_PATH, "-af", f"volume={gain_mp3:.2f}dB",
         "-acodec", "libmp3lame", "-ar", "48000", "-ac", "2", "-b:a", "192k", MP3_PATH],
        check=True,
    )
    os.remove(RAW_WAV_PATH)

    wav_peak = measure_max_volume(WAV_PATH)
    mp3_peak = measure_max_volume(MP3_PATH)
    cur_pos = await b.request("call", {"fn": "GetCursorPosition", "args": []})
    print("\n=== VERIFICATION ===")
    print(f"REAPER Cursor Position: {cur_pos}")
    print(f"WAV: {WAV_PATH} | max_volume = {wav_peak:.2f} dB (spec <= -10.2 dB)")
    print(f"MP3: {MP3_PATH} | max_volume = {mp3_peak:.2f} dB (spec <= -10.0 dB)")


if __name__ == "__main__":
    if "--synth-only" in sys.argv:
        synth_all_stems()
    else:
        asyncio.run(main())
