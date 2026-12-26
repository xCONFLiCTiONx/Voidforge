# Global Gemini Instructions

Load and follow my complete private global instructions:

@%USERPROFILE%/.gemini/GEMINI.md

# Platform Parity Requirement

- ALWAYS ensure full feature parity and data/UI alignment between the Windows version (`windows/`) and the Android version (`android/`).
- Whenever a feature, fix, balance tweak, resource value, or UI capability is added or modified in the Windows client, the exact same change MUST also be implemented in the Android client (and vice versa).

# Audio Asset Standards

Whenever adding or updating audio assets (ambient tracks, SFX, website audio, or soundtrack masters):

- **Hard Peak Ceiling**: Never allow any audio file's peak (`max_volume`) to exceed **`-10.0 dB`**.
  - Target **`-10.5 dB`** for lossy formats (`.mp3`, `.m4a`) and **`-10.2 dB`** for lossless `.wav` so encoder overshoot never crosses `-10.0 dB`.
- **In-Game Headroom (`windows/Assets/Audio/` & `android/app/src/main/assets/audio/`)**:
  - Keep in-game ambient and SFX peaks normalized to **`-26.0 dB` to `-26.3 dB`** so simultaneous ambient + SFX mixing stays clean without clipping or distortion.
- **Target Formats (48 kHz, Stereo)**:
  - **Windows (`windows/Assets/Audio/`)**: `.mp3` (`libmp3lame`, `48000 Hz`, 2 ch, `192 kbps`).
  - **Android (`android/app/src/main/assets/audio/`)**:
    - Ambient: `.m4a` (`aac`, `48000 Hz`, 2 ch, `192 kbps`).
    - SFX: `.wav` (`pcm_s16le`, `48000 Hz`, 2 ch, 16-bit PCM).
  - **Website & Soundtrack (`website/assets/audio/`, `audio/soundtrack/`)**: `.mp3` (`192 kbps`) / `.wav` (`pcm_s16le`), peak **`<= -10.2 dB`**.
- **Verification**: Always run `ffmpeg -i <file> -af volumedetect -f null -` on every new or edited audio file to confirm `max_volume` is within spec.
