"""Remaster Voidforge's INSIDE-inspired OST into ONE continuous 48 kHz studio master,
then slice it cleanly into 6 shuffle-ready pieces for Android (.ogg) and Windows (.mp3).

Fixes the acoustic profile that caused clicking on Android & emulator:
- 35 Hz 4th-order high-pass filter (removes sub-sonic speaker/Smart-Amp overload)
- Warm analog harmonic exciter + subtle dark-room/tape air bed (brings >2 kHz from -90 dB
  dead silence into -42..-36 dB so tiny hardware artifacts are naturally masked)
- Studio loudness normalization (-16 LUFS / -1.5 dBTP) so hardware noise gates never pump
"""

import os
import subprocess
import numpy as np
from scipy.signal import butter, sosfilt

SR = 48000
ROOT = r"E:\Voidforge"
ST_DIR = os.path.join(ROOT, "audio", "soundtrack")
AND_OUT = os.path.join(ROOT, "android", "app", "src", "main", "assets", "audio")
WIN_OUT = os.path.join(ROOT, "windows", "Assets", "Audio")

MOVEMENTS = [
    ("ambient_01_hollow_fifth",   os.path.join(ST_DIR, "Voidforge_145_Recreation.wav")),
    ("ambient_02_the_descent",    os.path.join(ST_DIR, "Voidforge_The_Descent_145.wav")),
    ("ambient_03_elegy_of_the_void", os.path.join(ST_DIR, "Voidforge_Elegy_of_the_Void.wav")),
    ("ambient_04_145_open_world", os.path.join(ST_DIR, "Voidforge_145_OpenWorld.wav")),
    ("ambient_05_2238_open_world", os.path.join(ST_DIR, "Voidforge_2238_OpenWorld.wav")),
    ("ambient_06_submerged_organ", os.path.join(ROOT, "Backups", "Audio_Original_48kHz", "windows", "ambient_06_submerged_organ.mp3")),
]


def load_stereo_48k(path: str, transpose_semitones: float = 0.0) -> np.ndarray:
    cmd = ["ffmpeg", "-v", "error", "-i", path]
    if abs(transpose_semitones) > 0.01:
        ratio = 2.0 ** (transpose_semitones / 12.0)
        # Pitch-shift by transpose_semitones while preserving original tempo/duration
        cmd += ["-af", f"asetrate={SR}*{ratio:.7f},aresample={SR},atempo={1.0/ratio:.7f}"]
    cmd += ["-f", "f32le", "-ac", "2", "-ar", str(SR), "-"]
    raw = subprocess.check_output(cmd)
    arr = np.frombuffer(raw, dtype=np.float32).reshape(-1, 2).astype(np.float64)
    return arr


def write_wav_16bit(path: str, audio: np.ndarray) -> None:
    pcm = np.clip(audio, -1.0, 1.0)
    pcm16 = (pcm * 32767.0).astype(np.int16)
    proc = subprocess.Popen(
        ["ffmpeg", "-y", "-v", "error", "-f", "s16le", "-ar", str(SR), "-ac", "2", "-i", "-", "-c:a", "pcm_s16le", path],
        stdin=subprocess.PIPE,
    )
    proc.communicate(pcm16.tobytes())
    if proc.returncode != 0:
        raise RuntimeError(f"ffmpeg failed writing {path}")


def apply_cosine_fades(x: np.ndarray, fade_in_s: float = 1.5, fade_out_s: float = 2.5) -> np.ndarray:
    out = x.copy()
    n = len(out)
    fi = min(int(fade_in_s * SR), n // 3)
    fo = min(int(fade_out_s * SR), n // 3)
    if fi > 0:
        t = np.linspace(0.0, np.pi, fi, endpoint=False)
        env = 0.5 * (1.0 - np.cos(t))
        out[:fi] *= env[:, None]
    if fo > 0:
        t = np.linspace(0.0, np.pi, fo, endpoint=True)
        env = 0.5 * (1.0 + np.cos(t))
        out[n - fo:] *= env[:, None]
    out[0] = 0.0
    out[-1] = 0.0
    return out


def generate_octave_shimmer(seg_wav_path: str, target_len: int) -> np.ndarray:
    """Generate 100% pure musical octave-up (+12st & +24st) shimmer reverb (zero white noise)."""
    def pitch_shift(mult: int, atempo_chain: str) -> np.ndarray:
        raw = subprocess.check_output([
            "ffmpeg", "-v", "error", "-i", seg_wav_path,
            "-af", f"asetrate={SR}*{mult},aresample={SR},{atempo_chain}",
            "-f", "f32le", "-ac", "2", "-ar", str(SR), "-"
        ])
        arr = np.frombuffer(raw, dtype=np.float32).reshape(-1, 2).astype(np.float64)
        if len(arr) >= target_len:
            return arr[:target_len]
        pad = np.zeros((target_len - len(arr), 2), dtype=np.float64)
        return np.vstack([arr, pad])

    oct1 = pitch_shift(2, "atempo=0.5")
    oct2 = pitch_shift(4, "atempo=0.5,atempo=0.5")
    sos_bp = butter(3, [2000.0, 7500.0], btype="bp", fs=SR, output="sos")
    raw_shim = sosfilt(sos_bp, oct1 * 0.45 + oct2 * 0.85, axis=0)

    # Silky stereo cathedral multi-tap diffusion (6 prime-ms cross-stereo taps)
    diffused = raw_shim.copy()
    taps = [
        (int(0.037 * SR), 0.50),
        (int(0.061 * SR), 0.42),
        (int(0.089 * SR), 0.34),
        (int(0.127 * SR), 0.26),
        (int(0.179 * SR), 0.20),
        (int(0.233 * SR), 0.14),
    ]
    for d, g in taps:
        if d < len(diffused):
            diffused[d:, 0] += raw_shim[:-d, 1] * g
            diffused[d:, 1] += raw_shim[:-d, 0] * g

    shim_rms = np.sqrt(np.mean(diffused ** 2)) + 1e-12
    target_rms = 10.0 ** (-47.0 / 20.0)
    return diffused * (target_rms / shim_rms)


def master_movement(seg: np.ndarray, name: str) -> np.ndarray:
    # 1. Remove DC offset + 35 Hz 4th-order Butterworth high-pass filter
    seg = seg - np.mean(seg, axis=0, keepdims=True)
    sos_hp = butter(4, 35.0, btype="hp", fs=SR, output="sos")
    x = sosfilt(sos_hp, seg, axis=0)

    # Normalize working level to -18 dB RMS per movement so shimmer ratio is identical on every track
    rms = np.sqrt(np.mean(x ** 2)) + 1e-12
    x = x * ((10.0 ** (-18.0 / 20.0)) / rms)

    # 2. Pure Musical Octave-Up (+12st & +24st) Cathedral Shimmer (ZERO white noise / ZERO whooshing)
    tmp_in = os.path.join(ST_DIR, f"_tmp_shim_{name}.wav")
    write_wav_16bit(tmp_in, np.clip(x, -0.95, 0.95))
    shimmer = generate_octave_shimmer(tmp_in, len(x))
    os.remove(tmp_in)
    x = x + shimmer

    # 3. Soft-clip safety ceiling before ffmpeg loudnorm
    peak = np.max(np.abs(x)) + 1e-12
    if peak > 0.90:
        x = x * (0.90 / peak)
    return x


def analyze_file(path: str) -> str:
    raw = subprocess.check_output(
        ["ffmpeg", "-v", "error", "-i", path, "-f", "f32le", "-ac", "2", "-ar", str(SR), "-"]
    )
    x = np.frombuffer(raw, dtype=np.float32).reshape(-1, 2)
    mono = x.mean(axis=1)
    peak_db = 20.0 * np.log10(np.max(np.abs(x)) + 1e-12)
    rms_db = 20.0 * np.log10(np.sqrt(np.mean(mono ** 2)) + 1e-12)
    sub = sosfilt(butter(4, 60.0, "lp", fs=SR, output="sos"), mono)
    hi = sosfilt(butter(4, 2000.0, "hp", fs=SR, output="sos"), mono)
    sub_db = 20.0 * np.log10(np.sqrt(np.mean(sub ** 2)) + 1e-12)
    hi_db = 20.0 * np.log10(np.sqrt(np.mean(hi ** 2)) + 1e-12)
    hp4 = sosfilt(butter(4, 4000.0, "hp", fs=SR, output="sos"), mono)
    w = 240
    n = len(hp4) // w
    hprms = np.sqrt((hp4[: n * w].reshape(n, w) ** 2).mean(axis=1))
    spikes = int((hprms > (np.median(hprms) * 15 + 0.003)).sum())
    return f"peak={peak_db:6.1f}dB rms={rms_db:6.1f}dB sub<60={sub_db:5.1f} hi>2k={hi_db:5.1f} spikes={spikes}"


def main():
    print("Loading 6 movements at 48 kHz stereo (transposed -2 semitones for original key)...")
    segments = []
    boundaries = []
    cursor = 0
    for name, src in MOVEMENTS:
        seg = load_stereo_48k(src, transpose_semitones=-2.0)
        seg_mastered = master_movement(seg, name)
        segments.append(seg_mastered)
        boundaries.append((name, cursor, cursor + len(seg_mastered)))
        cursor += len(seg_mastered)
        print(f"  Mastered {name}: {len(seg_mastered)/SR:.1f}s")

    mastered = np.concatenate(segments, axis=0)
    print(f"Finalizing continuous Voidforge Ambient Suite ({len(mastered)/SR:.1f}s)...")

    tmp_raw_wav = os.path.join(ST_DIR, "_tmp_suite_pre_loudnorm.wav")
    tmp_final_wav = os.path.join(ST_DIR, "_tmp_suite_final.wav")
    master_wav = os.path.join(ST_DIR, "Voidforge_Ambient_Suite_Master.wav")
    master_mp3 = os.path.join(ST_DIR, "Voidforge_Ambient_Suite_Master.mp3")
    write_wav_16bit(tmp_raw_wav, mastered)

    # Apply ffmpeg loudnorm (-16 LUFS, -1.5 dBTP) + brickwall alimiter (no auto-makeup) to the continuous master
    subprocess.check_call([
        "ffmpeg", "-y", "-v", "error", "-i", tmp_raw_wav,
        "-af", "loudnorm=I=-16:TP=-1.5:LRA=11,alimiter=limit=0.82:level=false:attack=5:release=50",
        "-ar", str(SR), "-ac", "2", "-c:a", "pcm_s16le", tmp_final_wav
    ])
    os.remove(tmp_raw_wav)
    try:
        os.replace(tmp_final_wav, master_wav)
        source_for_slice = master_wav
    except OSError:
        print(f"Note: {master_wav} is open in another app; slicing from temp master.")
        source_for_slice = tmp_final_wav
    try:
        subprocess.check_call([
            "ffmpeg", "-y", "-v", "error", "-i", source_for_slice,
            "-c:a", "libmp3lame", "-b:a", "192k", "-ar", str(SR), "-ac", "2", master_mp3
        ])
    except Exception:
        print(f"Note: {master_mp3} is open in another app; skipping MP3 master overwrite.")
    print(f"  Master stats: {analyze_file(source_for_slice)}")

    # Reload normalized continuous master and slice into the 6 shuffle-ready pieces
    final_suite = load_stereo_48k(source_for_slice)
    if source_for_slice == tmp_final_wav and os.path.exists(tmp_final_wav):
        os.remove(tmp_final_wav)
    print("\nSlicing into 6 shuffle-ready pieces for Android (.ogg) and Windows (.mp3)...")
    for name, start, end in boundaries:
        piece = apply_cosine_fades(final_suite[start:min(end, len(final_suite))], fade_in_s=1.5, fade_out_s=2.5)
        tmp_piece = os.path.join(ST_DIR, f"_tmp_{name}.wav")
        write_wav_16bit(tmp_piece, piece)

        and_dst = os.path.join(AND_OUT, f"{name}.ogg")
        win_dst = os.path.join(WIN_OUT, f"{name}.mp3")

        # Android: apply phone-speaker-safe EQ (140 Hz 4th-order HPF + -6 dB low-shelf at 220 Hz)
        # so mobile micro-speakers & Smart-Amp limiters never crackle on sub-bass
        subprocess.check_call([
            "ffmpeg", "-y", "-v", "error", "-i", tmp_piece,
            "-af", "highpass=f=140:poles=2,highpass=f=140:poles=2,bass=g=-6:f=220:w=0.8,alimiter=limit=0.82:level=false:attack=5:release=50",
            "-c:a", "libvorbis", "-q:a", "5", "-ar", str(SR), "-ac", "2", and_dst
        ])
        subprocess.check_call([
            "ffmpeg", "-y", "-v", "error", "-i", tmp_piece,
            "-c:a", "libmp3lame", "-b:a", "192k", "-ar", str(SR), "-ac", "2", win_dst
        ])
        os.remove(tmp_piece)
        print(f"  [AND] {name}.ogg: {analyze_file(and_dst)}")
        print(f"  [WIN] {name}.mp3: {analyze_file(win_dst)}")


if __name__ == "__main__":
    main()
