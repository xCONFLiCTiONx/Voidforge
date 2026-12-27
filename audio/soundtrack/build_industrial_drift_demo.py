import os
import subprocess
import numpy as np
from scipy.signal import butter, sosfilt, lfilter

SR = 48000
BPM = 72.0
BEAT_SEC = 60.0 / BPM          # 0.833333 s
BAR_SEC = BEAT_SEC * 4.0       # 3.333333 s
NUM_BARS = 36
TAIL_SEC = 4.0
TOTAL_SEC = NUM_BARS * BAR_SEC + TAIL_SEC
N_SAMPLES = int(TOTAL_SEC * SR)

OUT_DIR = r"E:\Voidforge\audio\soundtrack"
WAV_OUT = os.path.join(OUT_DIR, "Voidforge_Industrial_Drift_Demo.wav")
MP3_OUT = os.path.join(OUT_DIR, "Voidforge_Industrial_Drift_Demo.mp3")

rng = np.random.default_rng(1994)  # NIN 1994 seed


def midi_to_hz(midi: float) -> float:
    return 440.0 * (2.0 ** ((midi - 69.0) / 12.0))


def bar_to_sample(bar_0: float, beat_0: float = 0.0) -> int:
    """0-indexed bar and 0-indexed beat within bar -> sample index."""
    t = bar_0 * BAR_SEC + beat_0 * BEAT_SEC
    return int(round(t * SR))


def lp_filter(x: np.ndarray, cutoff_hz: float, order: int = 4) -> np.ndarray:
    cutoff = np.clip(cutoff_hz, 20.0, SR * 0.45)
    sos = butter(order, cutoff, btype="low", fs=SR, output="sos")
    return sosfilt(sos, x)


def hp_filter(x: np.ndarray, cutoff_hz: float, order: int = 4) -> np.ndarray:
    cutoff = np.clip(cutoff_hz, 15.0, SR * 0.45)
    sos = butter(order, cutoff, btype="high", fs=SR, output="sos")
    return sosfilt(sos, x)


def bp_filter(x: np.ndarray, lo_hz: float, hi_hz: float, order: int = 3) -> np.ndarray:
    lo = np.clip(lo_hz, 20.0, SR * 0.42)
    hi = np.clip(hi_hz, lo + 20.0, SR * 0.45)
    sos = butter(order, [lo, hi], btype="band", fs=SR, output="sos")
    return sosfilt(sos, x)


def add_stereo(buf: np.ndarray, start: int, sig_l: np.ndarray, sig_r: np.ndarray, gain: float = 1.0):
    if start >= N_SAMPLES:
        return
    end = min(N_SAMPLES, start + len(sig_l))
    length = end - start
    if length <= 0:
        return
    buf[start:end, 0] += sig_l[:length] * gain
    buf[start:end, 1] += sig_r[:length] * gain


def pan_mono(sig: np.ndarray, pan: float) -> tuple[np.ndarray, np.ndarray]:
    """Constant-power pan: -1.0 (L) to +1.0 (R)."""
    angle = (np.clip(pan, -1.0, 1.0) + 1.0) * 0.25 * np.pi
    return sig * np.cos(angle), sig * np.sin(angle)


def dark_cathedral_reverb(stereo: np.ndarray, wet: float = 0.42, decay: float = 0.58, lp_hz: float = 2800.0) -> np.ndarray:
    """Lush, dark stereo diffusion reverb using prime-ms feedback comb + stereo cross-taps."""
    n = stereo.shape[0]
    out = np.zeros_like(stereo)

    # Prime delay times in ms (asymmetric L/R for wide stereo space)
    delays_l = [43, 67, 101, 149, 211, 283]
    delays_r = [47, 73, 107, 157, 223, 293]

    # Pre-filter input to reverb so tails stay dark and submerged
    rev_in = np.column_stack([
        lp_filter(hp_filter(stereo[:, 0], 110.0, 2), lp_hz, 2),
        lp_filter(hp_filter(stereo[:, 1], 110.0, 2), lp_hz, 2),
    ])

    for i in range(len(delays_l)):
        dl = int(delays_l[i] * SR / 1000.0)
        dr = int(delays_r[i] * SR / 1000.0)
        g = decay * (0.94 ** i)

        # Simple IIR comb filter via scipy.signal.lfilter: y[n] = x[n-d] + g*y[n-d]
        b_l = np.zeros(dl + 1, dtype=np.float64)
        b_l[dl] = 1.0
        a_l = np.zeros(dl + 1, dtype=np.float64)
        a_l[0] = 1.0
        a_l[dl] = -g

        b_r = np.zeros(dr + 1, dtype=np.float64)
        b_r[dr] = 1.0
        a_r = np.zeros(dr + 1, dtype=np.float64)
        a_r[0] = 1.0
        a_r[dr] = -g

        src_l = rev_in[:, 0] if i % 2 == 0 else rev_in[:, 1]
        src_r = rev_in[:, 1] if i % 2 == 0 else rev_in[:, 0]

        out[:, 0] += lfilter(b_l, a_l, src_l)
        out[:, 1] += lfilter(b_r, a_r, src_r)

    out /= len(delays_l) * 0.85
    out[:, 0] = lp_filter(out[:, 0], lp_hz * 0.85, 2)
    out[:, 1] = lp_filter(out[:, 1], lp_hz * 0.85, 2)
    return stereo * (1.0 - wet * 0.35) + out * wet


def stereo_tape_delay(stereo: np.ndarray, delay_beats_l: float = 0.75, delay_beats_r: float = 1.5, fb: float = 0.36, lp_hz: float = 1800.0) -> np.ndarray:
    """Tempo-locked ping-pong / stereo dark tape delay."""
    dl = int(delay_beats_l * BEAT_SEC * SR)
    dr = int(delay_beats_r * BEAT_SEC * SR)
    out = np.zeros_like(stereo)
    # 5 taps of exponentially decaying filtered echoes
    cur_l = stereo[:, 0].copy()
    cur_r = stereo[:, 1].copy()
    gain = fb
    for tap in range(1, 6):
        shift_l = dl * tap
        shift_r = dr * tap
        if shift_l < len(cur_l):
            echo_l = lp_filter(cur_l[:-shift_l], lp_hz * (0.82 ** (tap - 1)), 2)
            out[shift_l:, 0] += echo_l * gain
        if shift_r < len(cur_r):
            echo_r = lp_filter(cur_r[:-shift_r], lp_hz * (0.82 ** (tap - 1)), 2)
            out[shift_r:, 1] += echo_r * gain
        gain *= fb
    return out


# =====================================================================
# 1. SUBMERGED ANALOG DRONE & DARK PAD (Voidforge + Reznor foundation)
# =====================================================================
def synth_reese_drone() -> np.ndarray:
    """Continuous dark analog D1/D2/A2 drone with slow breathing filter & tape warmth."""
    t = np.arange(N_SAMPLES) / SR
    buf = np.zeros((N_SAMPLES, 2), dtype=np.float64)

    # Slight analog detune pairs for wide stereo Reese warmth
    freqs = [
        (midi_to_hz(26), -0.08, 0.45),  # D1 sub
        (midi_to_hz(38) * 0.997, -0.35, 0.30),  # D2 left
        (midi_to_hz(38) * 1.003, +0.35, 0.30),  # D2 right
        (midi_to_hz(45) * 0.998, -0.50, 0.18),  # A2 fifth left
        (midi_to_hz(45) * 1.002, +0.50, 0.18),  # A2 fifth right
    ]

    for f, pan, amp in freqs:
        # Slow pitch drift (tape wow)
        drift = 1.0 + 0.0008 * np.sin(2.0 * np.pi * 0.11 * t + rng.uniform(0, 6.28))
        phase = 2.0 * np.pi * np.cumsum(f * drift) / SR
        # Warm saw-triangle hybrid (band-limited harmonics 1..7)
        sig = np.zeros(N_SAMPLES, dtype=np.float64)
        for h in range(1, 8):
            sig += (1.0 / (h ** 1.25)) * np.sin(h * phase)
        sig *= amp
        l, r = pan_mono(sig, pan)
        buf[:, 0] += l
        buf[:, 1] += r

    # Tape saturation
    buf = np.tanh(buf * 1.35) * 0.75

    # Breathing low-pass filter (two-band crossfade for smooth LFO movement)
    dark_l = lp_filter(buf[:, 0], 190.0, 4)
    dark_r = lp_filter(buf[:, 1], 190.0, 4)
    mid_l = lp_filter(buf[:, 0], 540.0, 4)
    mid_r = lp_filter(buf[:, 1], 540.0, 4)

    lfo = 0.5 + 0.5 * np.sin(2.0 * np.pi * (1.0 / (BAR_SEC * 4.0)) * t - np.pi / 2)
    # Overall song dynamics envelope
    env = np.ones(N_SAMPLES, dtype=np.float64)
    fade_in = int(BAR_SEC * 2.0 * SR)
    env[:fade_in] = 0.5 - 0.5 * np.cos(np.pi * np.arange(fade_in) / fade_in)
    fade_out_start = bar_to_sample(33, 0)
    fade_out_len = N_SAMPLES - fade_out_start
    env[fade_out_start:] = 0.5 + 0.5 * np.cos(np.pi * np.arange(fade_out_len) / fade_out_len)

    out = np.zeros_like(buf)
    out[:, 0] = (dark_l * (1.0 - 0.55 * lfo) + mid_l * (0.55 * lfo)) * env
    out[:, 1] = (dark_r * (1.0 - 0.55 * lfo) + mid_r * (0.55 * lfo)) * env
    return out * 0.34


def synth_pad_chord(midi_notes: list[int], dur_sec: float, cutoff_hz: float = 780.0, gain: float = 0.16) -> tuple[np.ndarray, np.ndarray]:
    n = int(dur_sec * SR)
    t = np.arange(n) / SR
    l_acc = np.zeros(n, dtype=np.float64)
    r_acc = np.zeros(n, dtype=np.float64)

    for idx, m in enumerate(midi_notes):
        f = midi_to_hz(m)
        pan = -0.55 + 1.1 * (idx / max(1, len(midi_notes) - 1))
        for det in (-0.0025, +0.0025):
            ph = 2.0 * np.pi * f * (1.0 + det) * t + rng.uniform(0, 6.28)
            # Hollow organ-like odd+even warm partials
            voice = (
                1.00 * np.sin(ph)
                + 0.42 * np.sin(2 * ph)
                + 0.28 * np.sin(3 * ph)
                + 0.12 * np.sin(5 * ph)
            )
            vl, vr = pan_mono(voice, pan + det * 40.0)
            l_acc += vl
            r_acc += vr

    # Smooth cosine swell envelope (long attack, long release)
    atk = int(min(dur_sec * 0.32, 3.2) * SR)
    rel = int(min(dur_sec * 0.38, 4.0) * SR)
    env = np.ones(n, dtype=np.float64)
    env[:atk] = 0.5 - 0.5 * np.cos(np.pi * np.arange(atk) / atk)
    env[-rel:] = 0.5 + 0.5 * np.cos(np.pi * np.arange(rel) / rel)

    l_acc = lp_filter(np.tanh(l_acc * 0.35), cutoff_hz, 3) * env * gain
    r_acc = lp_filter(np.tanh(r_acc * 0.35), cutoff_hz, 3) * env * gain
    return l_acc, r_acc


def build_pads() -> np.ndarray:
    buf = np.zeros((N_SAMPLES, 2), dtype=np.float64)
    # Chord schedule: (start_bar, dur_bars, midi_notes, cutoff, gain)
    # Key: D minor / D Phrygian (Eb adds that unmistakable Trent Reznor tension)
    chords = [
        # Movement 1: Deep Dock Awakening
        (0,  4.5, [38, 45, 50, 57], 620, 0.15),         # Dm5 hollow fifth
        (4,  4.5, [34, 45, 50, 53], 680, 0.16),         # Bbmaj7
        # Movement 2: Mechanical Pattern Locks In
        (8,  4.5, [38, 45, 50, 53, 57], 760, 0.17),     # Dm
        (12, 2.5, [34, 41, 46, 53], 740, 0.16),         # Bb5
        (14, 2.5, [39, 46, 50, 55], 820, 0.17),         # Eb(maj7) - Reznor Phrygian pull!
        (16, 2.5, [38, 45, 50, 57], 720, 0.16),         # Dm5 resolve
        # Movement 3: Haunted Piano + Second Ship Pass
        (18, 4.5, [38, 45, 50, 53, 60], 860, 0.18),     # Dm7
        (22, 2.5, [34, 45, 50, 57], 840, 0.17),         # Bbmaj7
        (24, 2.5, [39, 46, 53, 58], 880, 0.18),         # Ebsus2
        (26, 2.5, [36, 43, 50, 55], 780, 0.16),         # Csus2
        # Movement 4: Dissolution
        (28, 4.5, [38, 45, 50, 53, 57], 640, 0.16),     # Dm
        (32, 4.5, [38, 45, 50], 480, 0.13),             # Dm5 fading out
    ]
    for bar, dur_bars, notes, cut, g in chords:
        l, r = synth_pad_chord(notes, dur_bars * BAR_SEC, cutoff_hz=cut, gain=g)
        add_stereo(buf, bar_to_sample(bar, 0), l, r)
    return buf


# =====================================================================
# 2. NIN-STYLE RHYTHMIC DIEGETIC AMBIENCE (Tasteful, In-Key, Grid-Locked)
# =====================================================================
def synth_hydraulic_thud(velocity: float = 1.0) -> np.ndarray:
    """Deep, muffled industrial bulkhead / hydraulic piston thud (beat 1 anchor)."""
    dur = 0.65
    n = int(dur * SR)
    t = np.arange(n) / SR
    # Pitch-swept sub body: 118 Hz -> 36.7 Hz (D1)
    freq = 36.71 + 82.0 * np.exp(-t * 24.0)
    phase = 2.0 * np.pi * np.cumsum(freq) / SR
    body = np.sin(phase) * np.exp(-t * 6.5)

    # Short mechanical transient (filtered noise burst + dull metallic knock)
    click = lp_filter(rng.standard_normal(n), 420.0, 3) * np.exp(-t * 48.0) * 0.55
    knock = np.sin(2.0 * np.pi * 146.83 * t) * np.exp(-t * 28.0) * 0.25  # D3

    sig = np.tanh((body * 1.4 + click + knock) * 1.3) * 0.52 * velocity
    return hp_filter(sig, 32.0, 2)


def synth_metallic_clank(base_hz: float = 293.66, velocity: float = 1.0, brightness: float = 1.0) -> np.ndarray:
    """
    Modal-synthesized industrial iron pipe / anvil clank.
    Uses inharmonic metallic ratios anchored to D minor (D4=293.66, A3=220, F4=349.23)
    so it sounds like real station metal YET sits musically in key!
    """
    dur = 0.85
    n = int(dur * SR)
    t = np.arange(n) / SR

    # Classic metallic bar / pipe modal ratios
    modes = [
        (1.000, 1.00, 6.2),
        (1.500, 0.55, 8.5),   # Musical fifth reinforces D minor!
        (2.756, 0.48, 12.0),  # Metallic ring
        (4.120, 0.30, 18.0),
        (5.404, 0.22, 24.0),
        (6.890, 0.14, 32.0),
    ]
    sig = np.zeros(n, dtype=np.float64)
    for ratio, amp, decay in modes:
        f = base_hz * ratio
        if f < SR * 0.42:
            sig += amp * np.sin(2.0 * np.pi * f * t + rng.uniform(0, 0.4)) * np.exp(-t * decay)

    # Impact transient (short metallic scrape/hit)
    impact = bp_filter(rng.standard_normal(n), 800.0, 3400.0, 2) * np.exp(-t * 65.0) * 0.45
    raw = sig * 0.45 + impact

    # Warm industrial saturation + distance low-pass
    raw = np.tanh(raw * 1.8)
    raw = lp_filter(raw, 1600.0 + 1800.0 * brightness, 2)
    raw = hp_filter(raw, 180.0, 2)
    return raw * 0.24 * velocity


def synth_pneumatic_latch(velocity: float = 1.0) -> np.ndarray:
    """Subtle distant airlock / hydraulic steam release (very restrained)."""
    dur = 0.42
    n = int(dur * SR)
    t = np.arange(n) / SR
    noise = rng.standard_normal(n)
    hiss = bp_filter(noise, 1100.0, 3800.0, 3)
    env = (1.0 - np.exp(-t * 55.0)) * np.exp(-t * 11.0)
    return hiss * env * 0.085 * velocity


def synth_hull_groan(root_hz: float, dur_sec: float, pan_start: float, pan_end: float, gain: float = 0.14) -> tuple[np.ndarray, np.ndarray]:
    """Slow, stressed space-station bulkhead groan tuned to the track's key."""
    n = int(dur_sec * SR)
    t = np.arange(n) / SR
    # Subtle downward pitch sag (like metal flexing under pressure)
    freq = root_hz * (1.0 + 0.015 * np.sin(np.pi * t / dur_sec) - 0.025 * (t / dur_sec))
    ph = 2.0 * np.pi * np.cumsum(freq) / SR

    # Bowed metal harmonics (slightly inharmonic upper partials)
    sig = (
        0.70 * np.sin(ph)
        + 0.45 * np.sin(2.003 * ph)
        + 0.30 * np.sin(2.991 * ph)
        + 0.18 * np.sin(4.18 * ph)
    )
    sig = np.tanh(sig * 1.6)
    sig = bp_filter(sig, 85.0, 920.0, 3)

    # Smooth bell-shaped swell
    env = np.sin(np.pi * t / dur_sec) ** 1.6
    sig *= env * gain

    pan = np.linspace(pan_start, pan_end, n)
    angle = (pan + 1.0) * 0.25 * np.pi
    return sig * np.cos(angle), sig * np.sin(angle)


def synth_distant_ship_flyby(dur_sec: float, pan_start: float, pan_end: float, peak_hz: float = 146.83, gain: float = 0.20) -> tuple[np.ndarray, np.ndarray]:
    """
    Distant ship thruster departure / flyby.
    Doppler pitch drop + stereo sweep + muffled ion-thruster rumble,
    timed so its crest lands right on a bar downbeat as a musical riser!
    """
    n = int(dur_sec * SR)
    t = np.arange(n) / SR
    # Crest at 72% through the duration (so it swells into the downbeat then trails off)
    u = t / dur_sec
    crest = 0.72
    env = np.exp(-((u - crest) ** 2) / (2.0 * 0.18 ** 2))
    # Smooth zero ends
    fade = np.minimum(1.0, np.minimum(u / 0.12, (1.0 - u) / 0.15))
    env *= fade

    # Doppler frequency glide: approaches slightly sharp, departs slightly flat
    doppler = 1.06 - 0.14 * (1.0 / (1.0 + np.exp(-10.0 * (u - crest))))
    ph = 2.0 * np.pi * np.cumsum(peak_hz * doppler) / SR

    # Turbine / ion engine hum + filtered jet rumble
    hum = (
        0.55 * np.sin(ph)
        + 0.35 * np.sin(1.5 * ph)
        + 0.20 * np.sin(2.0 * ph)
    )
    rumble = bp_filter(rng.standard_normal(n), 55.0, 320.0, 3) * 1.4
    whoosh = bp_filter(rng.standard_normal(n), 240.0, 950.0, 2) * 0.45 * (env ** 1.4)

    sig = lp_filter(np.tanh((hum * 0.6 + rumble + whoosh) * 1.2), 680.0, 3) * env * gain

    pan = np.linspace(pan_start, pan_end, n)
    angle = (pan + 1.0) * 0.25 * np.pi
    return sig * np.cos(angle), sig * np.sin(angle)


def build_industrial_ambience() -> np.ndarray:
    buf = np.zeros((N_SAMPLES, 2), dtype=np.float64)

    # --- A. Rhythmic NIN-Style Mechanical Pattern ---
    # Movement 1 (bars 4-7): Sparse foreshadowing
    for bar in range(4, 8):
        thud = synth_hydraulic_thud(velocity=0.55 + 0.08 * (bar - 4))
        add_stereo(buf, bar_to_sample(bar, 0.0), *pan_mono(thud, -0.05))
        if bar in (5, 7):
            clank = synth_metallic_clank(base_hz=midi_to_hz(62), velocity=0.45, brightness=0.4)  # D4
            add_stereo(buf, bar_to_sample(bar, 2.5), *pan_mono(clank, -0.35 if bar == 5 else 0.35))

    # Movement 2 & 3 (bars 8-27): The hypnotic mechanical pattern locks in
    for bar in range(8, 28):
        # Leave bar 17 and bar 27 slightly stripped back for breathing room
        is_break = bar in (17, 27)
        intensity = 0.85 if bar < 18 else 0.95
        if is_break:
            intensity *= 0.55

        # Beat 1: Heavy hydraulic bulkhead thud
        thud = synth_hydraulic_thud(velocity=intensity)
        add_stereo(buf, bar_to_sample(bar, 0.0), *pan_mono(thud, 0.0))

        # Beat 2.5 ("&" of 2): Signature metallic pipe clank (alternating D4 / A3 / F4)
        if not is_break:
            pitch_cycle = [62, 57, 62, 65]  # D4, A3, D4, F4
            m = pitch_cycle[bar % 4]
            pan_c = -0.38 if (bar % 2 == 0) else 0.38
            clank = synth_metallic_clank(
                base_hz=midi_to_hz(m),
                velocity=intensity * (0.82 if bar % 2 == 0 else 0.68),
                brightness=0.55 if bar < 18 else 0.78,
            )
            add_stereo(buf, bar_to_sample(bar, 2.5), *pan_mono(clank, pan_c))

        # Beat 3.75 (every other bar): Distant pneumatic airlock hiss
        if bar % 2 == 1 and not is_break:
            latch = synth_pneumatic_latch(velocity=intensity * 0.75)
            add_stereo(buf, bar_to_sample(bar, 3.75), *pan_mono(latch, 0.52 if bar % 4 == 1 else -0.52))

        # Beat 4 (every 2nd bar in Mvt 2-3): Deeper girder knock (D3)
        if bar % 2 == 0 and not is_break:
            low_clank = synth_metallic_clank(base_hz=midi_to_hz(50), velocity=intensity * 0.62, brightness=0.30)
            add_stereo(buf, bar_to_sample(bar, 3.5), *pan_mono(low_clank, 0.22 if bar % 4 == 0 else -0.22))

        # Subtle syncopated ghost clank in Movement 3 (bars 21, 25)
        if bar in (21, 25):
            ghost = synth_metallic_clank(base_hz=midi_to_hz(69), velocity=0.42, brightness=0.65)  # A4
            add_stereo(buf, bar_to_sample(bar, 1.75), *pan_mono(ghost, -0.48))

    # Movement 4 (bars 28-31): Dissolving heartbeat
    for bar in range(28, 32):
        vel = 0.55 * (1.0 - (bar - 28) / 4.2)
        thud = synth_hydraulic_thud(velocity=vel)
        add_stereo(buf, bar_to_sample(bar, 0.0), *pan_mono(thud, 0.0))

    # --- B. Subtle Deep Mechanical Relay Pulse (only bars 10-25, buried low) ---
    for bar in range(10, 26):
        for step in range(8):  # 8th notes
            vel = 0.14 if step % 2 == 0 else 0.07
            dur = 0.045
            n = int(dur * SR)
            t = np.arange(n) / SR
            tick = bp_filter(rng.standard_normal(n), 320.0, 950.0, 2) * np.exp(-t * 95.0) * vel * 0.22
            pan = -0.25 if step % 2 == 0 else 0.25
            add_stereo(buf, bar_to_sample(bar, step * 0.5), *pan_mono(tick, pan))

    # --- C. Stressed Station Hull Groans (just 2 tasteful swells in the whole track) ---
    gl, gr = synth_hull_groan(midi_to_hz(45), BAR_SEC * 2.5, -0.65, 0.25, gain=0.11)  # A2
    add_stereo(buf, bar_to_sample(12, 2.0), gl, gr)

    gl2, gr2 = synth_hull_groan(midi_to_hz(38), BAR_SEC * 3.0, 0.55, -0.35, gain=0.12)  # D2
    add_stereo(buf, bar_to_sample(22, 1.0), gl2, gr2)

    # --- D. Distant Ship Departures / Flybys (ONLY 2 in the whole song, timed to transitions!) ---
    # Flyby 1: Swells across Bar 6.5 -> 9.5, cresting right into Bar 8/9 downbeat!
    fl1, fr1 = synth_distant_ship_flyby(BAR_SEC * 3.2, pan_start=-0.85, pan_end=0.85, peak_hz=146.83, gain=0.19)
    add_stereo(buf, bar_to_sample(6, 0.8), fl1, fr1)

    # Flyby 2: Deeper frigate pass across Bar 25 -> 28.5, cresting right into Bar 28 resolution!
    fl2, fr2 = synth_distant_ship_flyby(BAR_SEC * 3.6, pan_start=0.85, pan_end=-0.85, peak_hz=110.0, gain=0.21)
    add_stereo(buf, bar_to_sample(25, 1.5), fl2, fr2)

    return buf


# =====================================================================
# 3. HAUNTED TRENT REZNOR BROKEN PIANO / PREPARED BELL MOTIF
# =====================================================================
def synth_reznor_piano_note(midi: int, dur_sec: float = 3.2, velocity: float = 0.8) -> np.ndarray:
    """Slightly detuned, warm, haunted dark piano / prepared metallic tine."""
    n = int(dur_sec * SR)
    t = np.arange(n) / SR
    f = midi_to_hz(midi)

    # Slight detuning between 2 strings for haunted character
    f1 = f * 0.9985
    f2 = f * 1.0018

    sig = np.zeros(n, dtype=np.float64)
    for h, amp, dec in [(1, 1.0, 1.4), (2, 0.42, 2.2), (3, 0.22, 3.4), (4, 0.10, 5.0), (5, 0.05, 7.0)]:
        sig += amp * 0.5 * (np.sin(2.0 * np.pi * f1 * h * t) + np.sin(2.0 * np.pi * f2 * h * t)) * np.exp(-t * dec)

    # Soft felt hammer thump
    hammer = lp_filter(rng.standard_normal(n), 750.0, 2) * np.exp(-t * 60.0) * 0.14
    sig = (sig + hammer) * (1.0 - np.exp(-t * 140.0))

    # Warm tape saturation + dark low-pass
    sig = np.tanh(sig * 1.15)
    sig = lp_filter(sig, 2200.0, 2)
    return sig * 0.18 * velocity


def build_haunted_motif() -> np.ndarray:
    buf = np.zeros((N_SAMPLES, 2), dtype=np.float64)
    # Minimalist, haunting NIN motif (enters in Movement 3, bars 18-27, plus one ghost echo at bar 32)
    notes = [
        # Phrase 1 (Bars 18-21)
        (18, 0.0, 62, 0.85, -0.18),  # D4
        (18, 2.5, 65, 0.72, +0.12),  # F4
        (19, 1.0, 63, 0.78, -0.08),  # Eb4 (Phrygian tension!)
        (20, 0.0, 62, 0.80, +0.05),  # D4
        (21, 0.5, 57, 0.68, -0.22),  # A3
        # Phrase 2 (Bars 22-25)
        (22, 0.0, 58, 0.82, +0.18),  # Bb3
        (23, 0.0, 62, 0.75, -0.10),  # D4
        (24, 0.0, 63, 0.88, +0.15),  # Eb4
        (24, 3.0, 62, 0.70, -0.15),  # D4
        (25, 2.0, 60, 0.72, +0.08),  # C4
        # Final ghostly echo (Bars 32-33)
        (32, 0.0, 62, 0.58, -0.10),  # D4
        (33, 1.0, 57, 0.45, +0.10),  # A3
    ]
    for bar, beat, midi, vel, pan in notes:
        sig = synth_reznor_piano_note(midi, dur_sec=3.6, velocity=vel)
        add_stereo(buf, bar_to_sample(bar, beat), *pan_mono(sig, pan))

    # Add dark tempo-locked tape delay to the piano motif
    delayed = stereo_tape_delay(buf, delay_beats_l=0.75, delay_beats_r=1.5, fb=0.40, lp_hz=1500.0)
    return buf + delayed * 0.65


# =====================================================================
# 4. MIX, MASTER & EXPORT (Voidforge Audio Standards: <= -10.2 dB peak)
# =====================================================================
def main():
    print("Synthesizing Voidforge Industrial Drift (NIN-inspired ambience-in-music demo)...")
    drone = synth_reese_drone()
    pads = build_pads()
    industrial = build_industrial_ambience()
    motif = build_haunted_motif()

    # Reverb bus: pads + motif get lush cathedral reverb; industrial gets tighter dark hangar space
    musical_bus = dark_cathedral_reverb(pads + motif, wet=0.48, decay=0.60, lp_hz=2600.0)
    industrial_bus = dark_cathedral_reverb(industrial, wet=0.34, decay=0.46, lp_hz=2200.0)

    mix = drone + musical_bus + industrial_bus

    # Mastering chain:
    # 1. DC removal + 35 Hz 4th-order Butterworth HPF
    mix[:, 0] = hp_filter(mix[:, 0] - np.mean(mix[:, 0]), 35.0, 4)
    mix[:, 1] = hp_filter(mix[:, 1] - np.mean(mix[:, 1]), 35.0, 4)

    # 2. Gentle glue saturation
    mix = np.tanh(mix * 1.15) / 1.15

    # 3. Clean fade-in (1.0s) and fade-out (3.0s) to exact zero
    fi = int(1.0 * SR)
    fo = int(3.0 * SR)
    mix[:fi] *= (0.5 - 0.5 * np.cos(np.pi * np.arange(fi) / fi))[:, None]
    mix[-fo:] *= (0.5 + 0.5 * np.cos(np.pi * np.arange(fo) / fo))[:, None]

    # 4. Normalize peak strictly to -10.3 dB (Voidforge lossless ceiling <= -10.2 dB)
    peak = np.max(np.abs(mix))
    target_linear = 10.0 ** (-10.3 / 20.0)
    mix = mix * (target_linear / max(peak, 1e-12))

    # Write 16-bit PCM WAV (48 kHz stereo)
    pcm16 = np.clip(np.round(mix * 32767.0), -32768, 32767).astype("<i2")
    import wave
    with wave.open(WAV_OUT, "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(SR)
        wf.writeframes(pcm16.tobytes())
    print(f"Wrote WAV: {WAV_OUT}")

    # Encode 192 kbps MP3 at -10.5 dB ceiling (0.2 dB extra headroom for MP3 encoder overshoot)
    cmd = [
        "ffmpeg", "-y", "-i", WAV_OUT,
        "-af", "volume=-0.2dB",
        "-c:a", "libmp3lame", "-ar", "48000", "-ac", "2", "-b:a", "192k",
        MP3_OUT,
    ]
    subprocess.run(cmd, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    print(f"Wrote MP3: {MP3_OUT}")


if __name__ == "__main__":
    main()
