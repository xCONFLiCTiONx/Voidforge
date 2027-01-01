# Voidforge

A cross-platform 3D deep-space mining, combat, industry, and sector-conquest sandbox featuring a native **Windows OpenGL 4.6 (.NET 10 + ImGui.NET)** client, an **Android OpenGL ES 3.0 (Kotlin + Jetpack Compose)** client, and an optional self-hosted Python sync server.

Mine asteroid belts and subzero ice fields, hunt pirate anomalies, scan hidden relic vaults, breach Alien Space (Xenorift), deploy passive moon extractors across all 23 systems, manufacture ships from refined minerals, break Void-Sec gatecamps and Warp Disruption Bubbles, command Capital Dreadnoughts, and conquer sector sovereignty — **100% locally playable or synced across your PC and Android devices**.

> **Documentation & Guides**:
> - Read the complete **[Player's Guide (`Guide.md`)](Guide.md)** for controls, mining tables, combat strategies, and system security ratings.
> - Read the **[System & Architectural Outline (`OUTLINE.md`)](OUTLINE.md)** for software design, rendering pipeline, 3D hull mesh models, skill systems, and cross-platform sync architecture.

---

## Key Features

- **Unified PC & Android Experience**:
  - **Shared Deep Void Glass UI**: Matching tactical overview (with right-click menus and persistent Module Info), semicircular Shield / Armor / Hull / Capacitor wheel, danger banners, module racks, Login/Profile manager, and station/map/conquest panels.
  - **Self-Hosted Cross-Device Sync ([`server/voidforge-sync`](server/voidforge-sync/README.md))**: Zero external telemetry — point clients at your self-hosted sync server instance (configured in Settings or Login screen) to sync credits, ships, inventory, Module Vault, insurance, skills, moon extractors, and conquered sectors with 50 rolling backups.
  - **Guaranteed Exit Save & Sync**: Clicking **"EXIT TO DESKTOP"** or closing the app synchronously saves local progress to disk and pushes your save to the server before termination.
- **PC-Grade 3D OpenGL 4.6 Core Renderer (Windows)**:
  - **True Fullscreen** (`F11` / `Alt+Enter`), **4x MSAA HDR (`RGBA16F`)** with **Gaussian HDR Bloom** and **ACES Filmic Tone Mapping**.
  - **15 Procedural 3D Ships & Hull-Conformal Shields**: 13 procedural hull archetypes (Corvettes through Capital Dreadnoughts, Alien Xenorift vessels, and the **Frostbite Cryo-Barge**). Energy shields wrap directly over the exact 3D contours of your ship hull as translucent hexagonal fresnel energy skins.
  - **Subzero Glacial Ice Fields**: Dedicated Cryo Fields with glassy ice monoliths (`Glacial Ice Chunk`, `Clearicing Monolith`, `Blue Glaze Monolith`, `Dark Glaze Monolith`), arctic fog, freezing mist particles, and dedicated **Cryo Harvesting Beams** / **Glacial Strip Harvesters**.
  - **Tactical 3D VFX**: Spinning Interdiction Disruptor orbs inside Warp Disruption Bubbles that stop incoming ships at the outer rim, volumetric additive beams, orbiting drones, GPU particles, and warp streaks.
- **23-System Connected Galaxy (4 Regions)**:
  - *Aurelia Core* (Core-Sec `1.0`–`0.5`), *Cinder Reach* (Border-Sec `0.4`–`0.1`), *Obsidian Expanse* (Void-Sec `0.0`–`-0.6`), and *Abyssal Crown* (Deep Void `-0.7`–`-1.0` with Capital Dreadnoughts & twin guards in Apex Throne).
- **Full Sandbox Progression**:
  - **15 Ships** (starting docked with the gifted *Frostbite Cryo-Barge* & *Drifter Mk I*), **26 Fitable Modules** (with Ice Harvesters & Area Tractor Looting), **Ship Module Vault**, **Hull Insurance & One-Click "INSURE ALL"**, **Role-Filtered Module Designer with `[UPGRADE]` Badges**, **Alien Space (Xenorift)**, **Daily Login Supply Drops (+1M Cr per consecutive day)**, **16 Mining Ores** (12 Asteroid + 4 Glacial Ice), **8 Refined Minerals**, **6 Moon Ores (batch "COLLECT ALL ORE" in all 23 systems)**, **19 Trainable Skills** (including Ship Command Piloting skills with auto-migration for existing saves), **8 Industrial Manufacturing Recipes**, and **Sovereignty Passive Tax Income**.
- **Gatecamp Interdiction Counterplay**:
  - Target, lock, and destroy **Warp Disruption Bubbles** directly with turrets, missiles, or drones — or hit **Burn Out** (`B`) / **Burn Forward** (`F`) / **Crash Jump Gate** to escape without needing a target selected.
- **Regional Standing, AEGIS Police & Miner Piracy**:
  - Attacking friendly NPCs lowers your regional standing (`+5` down to `-5`). At **`-5` Kill-On-Sight**, every NPC on grid (AEGIS Police, Sentry Turrets, NPC Miners, and Allies) opens fire on sight — **except while tethered** at a Starport Citadel. Attacking AEGIS Police (including Police Dreadnoughts) actively pursue and maneuver.
  - Destroying an NPC Miner spawns a **Mining Wreck** containing a full haul of that belt's mined ores, lootable manually or via **Area Tractor Beam** (high risk in Core-Sec; unpoliced in Void-Sec).
- **Official Website (`website/`)**:
  - Cloudflare Pages-ready multi-page site (`Overview`, `Screenshots & Trailer`, `Player's Guide`, `Docs & Architecture`).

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

---

## Play the game

- **Official website:** https://voidforge.xconflictionx.cc/
- **Game Jolt:** https://gamejolt.com/games/Voidforge/1136707
- **Source code & releases:** https://github.com/xCONFLiCTiONx/Voidforge
