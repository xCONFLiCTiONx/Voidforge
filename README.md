# Voidforge

A cross-platform 3D deep-space mining, combat, industry, and sector-conquest sandbox featuring a native **Windows OpenGL 4.6 (.NET 10 + ImGui.NET)** client, an **Android OpenGL ES 3.0 (Kotlin + Jetpack Compose)** client, and an optional self-hosted Python sync server.

Mine asteroid belts, hunt pirate anomalies, scan hidden relic vaults, breach Alien Space (Xenorift), deploy passive moon extractors across all 23 systems, manufacture ships from refined minerals, break Void-Sec gatecamps and Warp Disruption Bubbles, command Capital Dreadnoughts, and conquer sector sovereignty — **100% locally playable or synced across your PC and Android devices**.

> **New to Voidforge?** Read the complete **[Player's Guide (`Guide.md`)](Guide.md)** for controls, ship progression, Alien Space tips, Dreadnought rules, and full ore-to-mineral tables (including where to mine Corundum and Xenonite).

---

## Key Features

- **Unified PC & Android Experience**:
  - **Shared Deep Void Glass UI**: Matching tactical overview (with right-click menus and persistent Module Info), semicircular Shield / Armor / Hull / Capacitor wheel, danger banners, module racks, Login/Profile manager, and station/map/conquest panels.
  - **Self-Hosted Cross-Device Sync ([`server/voidforge-sync`](server/voidforge-sync/README.md))**: Zero external telemetry or mandatory accounts — point clients at your own sync server instance (configured in Settings or the Login screen) to sync credits, ships, inventory, Module Vault, insurance, skills, moon extractors, and conquered sectors.
- **PC-Grade 3D OpenGL 4.6 Core Renderer (Windows)**:
  - **True Fullscreen** (`F11` / `Alt+Enter`), **4x MSAA HDR (`RGBA16F`)** with **Gaussian HDR Bloom** and **ACES Filmic Tone Mapping**.
  - **Smooth Sculpted 3D Fleets & Skyboxes**: 10 non-blocky hull archetypes (Corvettes through Capital Dreadnoughts & Alien Xenorift vessels), per-system volumetric 3D FBM nebula clouds, twinkling starfields, PBR hulls, Starforges/Bulwarks/Sanctuaries, Jump Gates, asteroids, and ringed planets.
  - **Tactical 3D VFX**: Spinning Interdiction Disruptor orbs inside Warp Disruption Bubbles that stop incoming ships at the outer rim, hexagonal Fresnel shields, volumetric additive beams, orbiting drones, GPU particles, and warp streaks.
- **23-System Connected Galaxy (4 Regions)**:
  - *Aurelia Core* (Core-Sec `1.0`–`0.5`), *Cinder Reach* (Border-Sec `0.4`–`0.1`), *Obsidian Expanse* (Void-Sec `0.0`–`-0.5`), and *Abyssal Crown* (Deep Void `-0.6`–`-0.9` with Capital Dreadnoughts & twin guards in Apex Throne).
- **Full Sandbox Progression**:
  - **14 Ships** (up to Capital Dreadnought), **24 Fitable Modules**, **Ship Module Vault**, **Hull Insurance**, **Alien Space (Xenorift)**, **Daily 7-Day Login Supply Drops**, **12 Asteroid Ores**, **8 Refined Minerals**, **6 Moon Ores (mineable in all 23 systems)**, **14 Concurrent Skills**, **8 Industrial Manufacturing Recipes**, and **Sovereignty Passive Tax Income**.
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
