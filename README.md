# Voidforge

A PC-native 3D deep-space mining, combat, industry, and sovereignty sandbox built with **.NET 10**, **OpenGL 4.6 Core (OpenTK)**, and **ImGui.NET** — designed for high-resolution 4K PC displays and dedicated GPUs (NVIDIA RTX series).

Mine asteroid belts, hunt pirate anomalies, scan hidden relic vaults, deploy passive moon extractors, manufacture ships and industrial components from refined minerals, survive Low-Sec and Null-Sec gatecamps, and conquer sector sovereignty — **100% offline with local PC saves and zero cloud servers**.

---

## Key Features

- **PC-Grade 3D OpenGL 4.6 Core Renderer**:
  - **True Fullscreen** (native 4K / monitor resolution) with instant `F11` / `Alt+Enter` toggle to Windowed mode.
  - **4x MSAA HDR (`RGBA16F`) Pipeline** with multi-pass **Gaussian HDR Bloom** and **ACES Filmic Tone Mapping**.
  - **4K Volumetric Deep-Space Skybox** with per-system 3D FBM nebula clouds, Milky Way dust band, 3-tier twinkling stars, volumetric Sun corona, and anamorphic lens flare.
  - **PBR Cook-Torrance Shaders** for all 8 ship hull archetypes, monumental rotating Citadels, Stargates with swirling event-horizon portals, jagged asteroids with glowing ore veins, and ringed gas giants with atmospheric rim scattering.
  - **Tactical VFX**: 3D hexagonal Fresnel energy shields, volumetric additive mining/weapon/tether beams, orbiting autonomous drones, thruster plumes, shockwave explosions, and 1,600-particle 3D parallax space dust / warp tunnel streaks.
- **23-System Connected Galaxy (4 Regions)**:
  - *Aurelia Core* (High-Sec `1.0`–`0.5`), *Cinder Reach* (Low-Sec `0.4`–`0.1`), *Obsidian Expanse* (Null-Sec `0.0`–`-0.5`), and *Abyssal Crown* (Deep Null `-0.7`–`-1.0`).
- **Full Sandbox Progression**:
  - **13 Ships**, **21 Fitable Modules**, **12 Asteroid Ores**, **8 Refined Minerals**, **6 Moon Ores**, **14 Concurrent Skills**, **8 Industrial Manufacturing Recipes**, **Moon Extractors**, and **Sovereignty Conquest**.
- **100% Local PC Saves**:
  - Automatically saves progress to `%LOCALAPPDATA%\Voidforge\save.json` (with automatic `save.bak.json` backup) and display/graphics preferences to `%LOCALAPPDATA%\Voidforge\settings.json`. Zero external servers or cloud telemetry.

---

## Controls

| Action | Control |
| :--- | :--- |
| **Orbit Camera** | Right-Drag or Middle-Drag |
| **Zoom Camera** | Mouse Wheel |
| **Reset Camera** | `R` |
| **Select 3D Target** | Left-Click entity in space or Tactical Overview |
| **Lock / Unlock Target** | `L` |
| **Approach / Orbit / Stop** | `Q` / `W` / `Space` |
| **Interact (Dock / Jump / Loot / Crack / Claim)** | `E` or Double-Click |
| **Toggle Modules** | `F1`–`F8` |
| **Deploy / Recall Drones** | `D` |
| **System Scan** | `S` |
| **Galaxy Map / Skills / Moons / Sov / Cargo / Station** | `M` / `K` / `N` / `C` / `I` / `G` |
| **True Fullscreen Toggle** | `F11` or `Alt+Enter` |
| **Settings / Close Overlay** | `Esc` |

---

## Building & Installing

```powershell
# Run tests, build Release, and deploy to %LOCALAPPDATA%\xPrograms\Voidforge
.\.build.ps1

# Build Release and launch Voidforge in True Fullscreen
.\.build.ps1 -Run

# Build Windows Installer (Voidforge-Setup.exe)
.\.build-installer.ps1
```
