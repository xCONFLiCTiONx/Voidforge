# Voidforge

A cross-platform 3D deep-space mining, combat, industry, and sector-conquest sandbox featuring a native **Windows OpenGL 4.6 (.NET 10 + ImGui.NET)** client, an **Android OpenGL ES 3.0 (Kotlin + Jetpack Compose)** client, and an optional self-hosted Python sync server.

Mine asteroid belts, hunt pirate anomalies, scan hidden relic vaults, deploy passive moon extractors, manufacture ships and industrial components from refined minerals, break Border-Sec and Void-Sec gatecamps and Warp Disruption Bubbles, and conquer sector sovereignty — **100% locally playable or synced across your PC and Android devices**.

---

## Key Features

- **Unified PC & Android Experience**:
  - **Shared Deep Void Glass UI**: Matching tactical overview, semicircular Shield / Armor / Hull / Capacitor wheel, danger banners, module racks, and full station/map/conquest panels.
  - **Self-Hosted Cross-Device Sync ([`server/voidforge-sync`](server/voidforge-sync/README.md))**: Zero external telemetry or mandatory accounts — point both Windows and Android clients at your own sync server instance (configured in Settings) to sync credits, ships, inventory, skills, moon extractors, and conquered sectors.
- **PC-Grade 3D OpenGL 4.6 Core Renderer (Windows)**:
  - **True Fullscreen** (`F11` / `Alt+Enter`), **4x MSAA HDR (`RGBA16F`)** with **Gaussian HDR Bloom** and **ACES Filmic Tone Mapping**.
  - **Volumetric Deep-Space Skybox** with per-system 3D FBM nebula clouds, twinkling starfields, Sun corona, anamorphic lens flare, PBR metallic hulls, Starforges/Bulwarks/Sanctuaries, Jump Gates, asteroids with mineral veins, and ringed planets.
  - **Tactical 3D VFX**: Spinning Interdiction Disruptor cores inside gatecamp Warp Disruption Bubbles, hexagonal Fresnel shields, volumetric additive beams, orbiting drones, GPU particles, and warp tunnel streaks.
- **23-System Connected Galaxy (4 Regions)**:
  - *Aurelia Core* (Core-Sec `1.0`–`0.5`), *Cinder Reach* (Border-Sec `0.4`–`0.1`), *Obsidian Expanse* (Void-Sec `0.0`–`-0.5`), and *Abyssal Crown* (Deep Void `-0.7`–`-1.0`).
- **Full Sandbox Progression**:
  - **13 Ships**, **22 Fitable Modules**, **12 Asteroid Ores**, **8 Refined Minerals**, **6 Moon Ores**, **14 Concurrent Skills**, **8 Industrial Manufacturing Recipes**, **Moon Extractors**, and **Sovereignty Conquest**.
- **Gatecamp Interdiction Counterplay**:
  - Target, lock, and destroy **Warp Disruption Bubbles** directly with turrets, missiles, or drones — or hit **Burn Out** (`B`) / **Burn Forward** (`F`) / **Crash Jump Gate** to escape without needing a target selected.

---

## Windows Controls

| Action | Control |
| :--- | :--- |
| **Orbit Camera** | Left/Right/Middle-Drag |
| **Zoom Camera** | Mouse Wheel |
| **Reset Camera** | `R` |
| **Select 3D Target** | Left-Click entity in space or Tactical Overview |
| **Lock / Unlock Target** | `L` |
| **Approach / Orbit / Stop** | `Q` / `W` / `Space` |
| **Burn Forward / Burn Out of Bubble** | `F` / `B` |
| **Interact (Dock / Jump / Loot / Crack / Claim)** | `E` or Double-Click |
| **Toggle Modules** | `F1`–`F8` |
| **Deploy / Recall Drones** | `D` |
| **System Scan** | `S` |
| **Galaxy Map / Skills / Moons / Sov / Cargo / Starport** | `M` / `K` / `N` / `C` / `I` / `G` |
| **True Fullscreen Toggle** | `F11` or `Alt+Enter` |
| **Settings / Close Overlay** | `Esc` |

---

## Building & Running

```powershell
# Windows: run unit tests, build Release, and deploy to %LOCALAPPDATA%\xPrograms\Voidforge
.\windows\.build.ps1

# Windows: build installer (Voidforge-Setup.exe)
.\windows\.build-installer.ps1

# Android: run unit tests and build Release APK
.\android\.build.ps1
```
