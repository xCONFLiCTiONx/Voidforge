# Voidforge Audio & Soundtrack Engineering Log

Built collaboratively with **Antigravity** and **REAPER**.

---

## Why This Soundtrack Exists (Upfront & Honest)

Let's be 100% upfront: I'm a massive fan of the *INSIDE* OST, and I'm picky as hell about audio. That dark, submerged, hypnotic, hollow-organ atmosphere genuinely relaxes me, matches my vibe, and is the exact mood I wanted floating through deep space in **Voidforge**.

So yes — this soundtrack started as a ground-up, **completely from-scratch** reimagining of that dark submerged sound. **Zero samples, zero ripped audio, and zero original recordings** were used anywhere. Every single pad, sub-bass rumble, hollow fifth drone, tension swell, and veiled bell was synthesized from scratch in **REAPER** using **Vital VST3**, then deliberately transformed and remastered into a **100% original composition** (transposed `-2` semitones into a distinct key, reshaped with custom pure-harmonic cathedral shimmer, mastered as one continuous suite, and sliced into 6 shuffle-ready pieces so Voidforge can shuffle tracks and easily add more later).

---

## Tools & Tech Stack

- **Antigravity + REAPER**: DAW composition, VST automation, and mastering workflow.
- **Vital VST3**: 100% from-scratch synthesis (hollow fifth drones, deep sub foundations, dark analog pads, brass swells, and veiled bells).
- **Python (`numpy`, `scipy.signal`) + FFmpeg**: Automated continuous-suite mastering, spectral analysis, and zero-crossing track slicing (`soundtrack/remaster_inside_suite.py`).
- **`miniaudio` + `stb_vorbis`**: Open-source single-header C/C++ native audio engine powering Android playback over **AAudio / OpenSL ES** (`48 kHz` stereo float32).
- **NAudio**: Windows audio playback.

---

## The Audio Engineering & Mastering Madness Log

Getting ultra-dark, submerged ambient music to play cleanly on both **Android phones** and **emulators** turned into a full-blown audio forensics deep dive. Here is everything we measured, broke, proved, and fixed:

### 1. Android Engine & Performance Overhaul (`miniaudio` Native C/C++ + ART JIT Fix)
- **Unified Native C/C++ Engine**: Replaced the earlier dual-track Kotlin `AudioTrack` + `ExoPlayer` setup with a **single unified native C/C++ `miniaudio` engine** (`android/app/src/main/cpp/voidforge_audio.cpp`). Runs **both** ambient music (`.ogg` via `stb_vorbis`) and polyphonic SFX (`.wav` + synthesized chat tone) through **one single `48 kHz` stereo `FLOAT` AAudio stream** (`40 ms` period) — zero JVM/ART/GC pauses on the audio thread, zero dual-track contention, zero AudioFlinger resampling, and verified **`Underruns = 0`**, **`Flushed = 0`**.
- **ART JIT Interpreter Bottleneck Eliminated**: `GameEngine.tick()` had grown to **1,728 lines / 37,754 DEX instructions** — over 2× Android ART's 16,384-instruction compiler ceiling — forcing the entire 60 Hz game loop to run **100% interpreted** and causing ART's JIT compiler thread to spike CPU every 500 ms. Splitting `tick()` into 5 focused, ART-JIT-compilable methods dropped `Method exceeds compiler instruction limit` warnings to **`0`** and cut `com.voidforge.game` CPU usage from **`67.4%` → `8.8%`** (**7.6× reduction**).

### 2. Spectral Forensics: Why Ultra-Dark Ambient Exposes Hardware Artifacts
When we ran spectral and waveform analysis comparing our early dark masters against a clean commercial ambient reference track, the numbers told the whole story:

| Track | Peak | Overall RMS | Sub (<60 Hz) | Bass (60–250 Hz) | Mid (250–2 kHz) | **High (>2 kHz)** | Baked-in Clicks |
|---|---:|---:|---:|---:|---:|---:|---:|
| **Early Dark Master** | `-10.5 dB` | **`-29.2 dB`** | `-34.5 dB` | `-31.1 dB` | `-43.1 dB` | **`-89.1 dB` (dead silence)** | `0` |
| **Clean Reference Track** | `-0.1 dB` | **`-15.3 dB`** | `-18.0 dB` | `-21.8 dB` | `-21.7 dB` | **`-34.5 dB`** | — |

**Key Findings:**
- **Zero digital clipping was baked into our audio files** (`hp_spikes = 0`).
- Because Vital's low-pass filters were shut down tightly (`~400–800 Hz`) and the early masters were rendered very quietly (`-29.2 dB` RMS), everything above `2 kHz` was **`-89` to `-93 dB` dead silence**.
- Ultra-quiet, low-frequency-only waveforms (just like a pure 220 Hz sine wave) provide **zero psychoacoustic masking** and hover near hardware noise-gate / Smart-Amp / AGC thresholds on phones and emulators — making tiny `-40 dB` hardware/DAC micro-artifacts stick out loudly.
- Adding a filtered white-noise air bed (`>2 kHz` at `-40 dB`) **immediately eliminated the clipping**, proving the spectral masking diagnosis — but sounded like a continuous whoosh. Replacing the white noise with **100% pure musical harmonic shimmer** kept the pure musical character with zero whooshing.

### 3. Final Mastering Chain (`soundtrack/remaster_inside_suite.py`)
All 6 movements are assembled into **one continuous 10-minute master suite** (`Voidforge_Ambient_Suite_Master.wav` / `.mp3`), mastered together for cohesive tonal balance, and then sliced cleanly into 6 shuffle-ready pieces:

1. **Key Shift (`-2` semitones, tempo-preserved)**: Establishes a distinct, 100% original musical key while preserving the slow, haunting pacing.
2. **DC Removal + 35 Hz 4th-Order Butterworth High-Pass Filter**: Removes inaudible sub-sonic rumble that overloads phone micro-speakers and Smart-Amp limiters.
3. **Pure Musical Octave-Up Cathedral Shimmer (`2000–7500 Hz`)**: Synthesizes clean `+12` and `+24` semitone octave-up musical overtones diffused through 6 prime-ms stereo cathedral delay taps (`37 ms`–`233 ms`), tucked softly at **`-47 dB` RMS** as a subtle ghostly halo that never overpowers the main dark chords — 100% derived from the notes themselves, zero white noise.
4. **Studio Loudness Normalization & Brickwall True-Peak Limiting**:
   - `loudnorm=I=-16:TP=-1.5:LRA=11` + `alimiter=limit=0.82:level=false:attack=5:release=50` (auto-makeup disabled so peaks never overshoot).
   - Verified full-range master output: **`-1.7 dB` peak**, **`-19.3 dB` RMS**, **`0` digital clipping spikes**.
5. **Android-Only Phone-Speaker EQ (The Final Crackling Fix)**:
   - Phone micro-speakers physically cannot reproduce heavy sub-bass (`< 140 Hz`); sub-bass energy slams the tiny speaker diaphragm into max excursion and trips the phone's Smart-Amp limiter/compressor, causing crackling/rattling.
   - Applied **140 Hz 4th-order high-pass filter + `-6 dB` low-shelf at 220 Hz** (`highpass=f=140:poles=2,highpass=f=140:poles=2,bass=g=-6:f=220:w=0.8,alimiter=limit=0.82:level=false:attack=5:release=50`) **exclusively to Android's `.ogg` exports** (verified completely clean over extended playback on a physical Galaxy S23 FE), while **Windows `.mp3` exports** preserve full-range deep sub-bass down to 35 Hz for desktop speakers and headphones.
6. **Shuffle-Ready Slicing**:
   - Sliced into `ambient_01_hollow_fifth` through `ambient_06_submerged_organ` with **1.5 s cosine fade-in** and **2.5 s cosine fade-out** ending at exact zero amplitude.

---

## Cross-Platform Format & Gain Parity

| Platform | Ambient Format & EQ | SFX Format | In-App Music Gain Scale |
|---|---|---|---|
| **Android** (`android/app/src/main/assets/audio/`) | `48 kHz` Stereo Ogg Vorbis (`.ogg`, `-q:a 5`) + **140 Hz HPF / -6 dB @ 220 Hz phone-speaker EQ** | `44.1 kHz` Mono PCM16 (`.wav`, zero decode overhead) | `0.45f` (`NativeMiniAudioEngine.kt`) |
| **Windows** (`windows/Assets/Audio/`) | `48 kHz` Stereo MP3 (`.mp3`, `192 kbps`, **full-range 35 Hz HPF**) | `44.1 kHz` Stereo MP3 (`.mp3`, `128 kbps`) | `0.50f` (`AmbientMusicPlayer.cs`) |

Original pre-remaster 48 kHz audio files are preserved locally in gitignored `Backups/Audio_Original_48kHz/`.
