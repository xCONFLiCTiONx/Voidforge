# xConflict

An offline-first, solo 3D space sandbox for Android inspired by *EVE Echoes* — built with Kotlin, Jetpack Compose, and a custom OpenGL ES 3.0 engine.

Mine asteroid belts, hunt pirate anomalies, scan hidden relic vaults, deploy passive moon extractors, manufacture ships from refined minerals, survive Low-Sec and Null-Sec gatecamps, and conquer Deep Null sovereignty — all locally on your device with zero microtransactions, zero servers, and zero telemetry.

---

## Key Features

### 23-System Connected Galaxy
Explore **23 star systems** across **4 regions** spanning High-Sec (`1.0` down to `0.5`), Low-Sec (`0.4` to `0.1`), Null-Sec (`0.0` to `-0.5`), and Deep Null (`-0.7` to `-1.0`):

- **Aurelia Core** (*High-Sec `1.0` – `0.5`*) — Safe industrial core from *Helios Prime* (`1.0`) to border systems with `1.00x`–`1.05x` regional market prices.
- **Cinder Reach** (*Low-Sec `0.4` – `0.1`*) — Moon-harvesting frontier (`Bitumenite`, `Quartzite`), higher-value ores, pirate anomalies, and gatecamps (`1.08x`–`1.14x` market rate).
- **Obsidian Expanse** (*Null-Sec `0.0` – `-0.5`*) — Conquerable systems (`isConquerable` at `<= 0.0`), Interdiction Warp Bubbles, advanced ores, and lucrative moons (`1.18x`–`1.24x` market rate).
- **Abyssal Crown** (*Deep Null `-0.7` – `-1.0`*) — `Mercoxium`, `Monazite` moons, `Abyssal Dreadnought` spawns, and peak regional payouts (`1.28x`–`1.35x`, capped at *Apex Throne* `-1.0`).

### Citadel Safe Tether & Sanctuary in Every System
Every system contains a dockable Citadel (**Astrahus**, **Fortizar**, or **Keepstar**) guarded by friendly **Defense Sentry Turrets**:
- **Safe Tether Zone**: Staying within range of a system Citadel surrounds your ship with a live tether beam, stops pirate aggression, and rapidly regenerates **Shield, Armor, and Capacitor (+18%/s)**.
- **Full Station Services**: Automatically stores your ship's ore, moon ore, and loot holds on dock; provides **Ore Reprocessing**, **Regional Market** sales, **Shipyard** (buy or mineral-manufacture), **Module Fitting**, and **Home Clone** binding for pod-escape recovery.

### Dangerous Multi-Stage Travel & Gatecamp Counterplay
Traveling across systems is a deliberate tactical loop rather than instant teleportation:
- **Align → AU-Scaled Warp → Stargate Hyperspace Jump → 6s Gate Cloak**: Ships physically accelerate and align (`alignTimeSec`), warp across in-system AU distances (`warpSpeedAu`), jump through Stargate portals, and drop out on the far gate under a **6-second Gate Cloak**.
- **Low-Sec & Null-Sec Threats**: Unfriendly systems can spawn gatecamp fleets, **Warp Scrambler tacklers**, and **Interdiction Warp Bubbles** that block warping and automatically disengage autopilot with a live danger alert.
- **Counterplay**: Crash back through the Stargate (works even while scrambled or bubbled), burn out of bubbles with an **Afterburner** (`+75%`) or **5MN Microwarpdrive** (`+220%`), fit **Warp Core Stabilizers** (`+2` / `+3` stability), or clear the tacklers with turrets, missiles, and drones.

### 13 Ships, Drones & 21 Modules
- **Starter Readiness**: Begin undocked in *Helios Prime* flying the **Drifter Mk I** Corvette with an active **Small Shield Booster (`SHB1`)**, **3D Fresnel shield shell**, and **twin combat/mining drones** (`droneBandwidth = 2`) deployed by default.
- **Fleet Progression (13 Ships / 11 Classes)**: Progress from the *Drifter Mk I* Corvette, *Prospector* / *Harvester Mk II* Mining Frigates, *Viper* Frigate, *Specter* Covert Explorer, *Talon* Destroyer, and *Titan Hauler* up through *Excavator* / *Covetor-X* Mining Barges, *Valkyrie* Cruiser, *Bastion* Battlecruiser, *Sovereign Exhumer*, and the *Leviathan* Battleship.
- **Fitting & Manufacturing (21 Modules)**: Fit High, Mid, and Low slots (`Mining Lasers`, `Strip Miners`, `Pulse/Rail/Tachyon Turrets`, `Heavy Missiles`, `Shield Boosters`, `Armor Repairers`, `Afterburner`, `Microwarpdrive`, `Cap Battery`, `Relic & Data Analyzer`, `Sovereignty Entosis Link`, `Mining/Weapon Upgrades`, `Warp Core Stabilizers`). Ships can be purchased with Credits (`CR`) or built from the **8 refined minerals** (`Ferrite` through `Xenonite`).

### Economy, Exploration, Skills & Sovereignty
- **Mining & Reprocessing**: 12 asteroid ore tiers (*Veldite* through *Mercoxit*) plus active system scanning for hidden Relic/Data Stashes and 5 salvage/loot item types.
- **Moon Harvesting & Offline Progress**: Survey moons with the **Scan** pulse, deploy and upgrade passive **Moon Extractors**, and train **12 skills** across Industry, Combat, Defense, Engineering, Exploration, and Conquest — skill timers, moon extraction, and sovereignty taxes all advance offline.
- **Null-Sec Sovereignty**: Clear hostile defenders at a system's Sovereignty Beacon and capture it (accelerated by an `Entosis Link`), then construct system upgrades (Sovereign Outpost, Ore Richness Array, Anomaly Hub, Defense Grid) for passive tax revenue.

### Custom 60 FPS OpenGL ES 3.0 Engine & Cutout-Safe HUD
- **Procedural 3D Renderer**: Custom multi-material geometry (`MeshFactory`) with PBR panel-plated hull, ore, and planet shaders, 3D FBM nebula skyboxes, ringed planets, additive volumetric billboard beams, engine thruster plumes, 3D Fresnel energy shields, explosions, and MSAA (`4x -> 2x -> 16-bit` fallback) `EGLConfigChooser`.
- **Decoupled 60 Hz Simulation**: Physics and ship kinematics run at **~60 Hz** (`liveState`) fed directly to OpenGL with render-thread pose micro-smoothing and native VSync pacing, while Compose HUD telemetry updates are throttled cleanly to keep UI overhead low.
- **Landscape-First Tactile HUD**: Sensor-landscape interface with display-cutout insets, configurable HUD scale (`hudScale`), target FPS (`targetFps`), battery-saver mode, 3D-projected tactical target brackets, 2×3 NeoCom pod, collapsible Local/Warp Overview, Shield/Armor/Hull wheel with 10-cell Capacitor bar, and a scrollable module rack.

---

## Controls

| Action | Gesture / Control |
| :--- | :--- |
| **Orbit Camera** | Drag anywhere on open space |
| **Zoom Camera** | Pinch to zoom, or use `Z-` / `Z+` HUD buttons |
| **Reset Camera** | Double-tap space, or tap `CAM` |
| **Select 3D Target** | Tap any ship, rock, gate, stash, or citadel in space (or pick it in the Overview) |
| **Lock / Unlock Target** | Tap `LOCK` / `UNLOCK` in the selected target bar inside the Overview |
| **Ship Navigation** | Tap `ORBIT`, `APPR` (or contextual `DOCK` / `JUMP` / `LOOT` / `CRACK` / `CLAIM`), or tap the central Ship Wheel (`STOP`) |
| **Modules & Drones** | Tap High/Mid/Low module pills in the bottom-right rack or `DRN` to deploy/recall drones |
| **System Scan** | Tap `SCAN` (top-right) to reveal hidden stashes and survey moons |
| **Dock / Warp / Jump** | Tap `DOCK CITADEL` / `WARP & DOCK`, pick sites in the `WARP` tab, or plot multi-hop routes in `MAP` |

---

## Tech Stack & Requirements

- **Language**: Kotlin
- **UI**: Jetpack Compose (Material 3, `compose-bom:2025.09.01`, `material-icons-extended`)
- **Graphics**: OpenGL ES 3.0 (`GLSurfaceView`, GLSL ES 3.00 shaders)
- **Concurrency**: `kotlinx-coroutines-android` (`1.10.2`)
- **Android SDK**: `minSdk 26` (Android 8.0+), `compileSdk 36`, `targetSdk 36`
- **Java Toolchain**: JDK 17
- **Permissions**: None required (zero network, location, or external storage permissions)

---

## Building & Running

### Option 1: PowerShell Build Script (Windows)

[`.build.ps1`](.build.ps1) defaults to **Release** and executes `testDebugUnitTest` + `assembleRelease` before optionally installing and launching over `adb`:

```powershell
# Run unit tests + build Release APK (app/build/outputs/apk/release/app-release.apk)
.\.build.ps1

# Build Release APK, install (-r), and launch on the first connected device/emulator
.\.build.ps1 -Run

# Target a specific ADB device serial
.\.build.ps1 -Run -Device <serial>

# Build Debug configuration after a clean
.\.build.ps1 -Configuration Debug -Clean
```

### Option 2: Gradle CLI

**Windows (PowerShell / CMD):**
```powershell
.\gradlew.bat testDebugUnitTest assembleRelease
```

**macOS / Linux:**
```bash
./gradlew testDebugUnitTest assembleRelease
```

Release APK output path:
`app/build/outputs/apk/release/app-release.apk`

Install and launch manually with `adb`:
```bash
adb install -r app/build/outputs/apk/release/app-release.apk
adb shell am start -n com.xconflict.game/.MainActivity
```

---

## Project Structure

```text
xConflict/
├── .build.ps1                                 # Release-default build, test & ADB deploy script
├── app/
│   ├── build.gradle.kts                       # Android & Compose build configuration
│   └── src/
│       ├── main/
│       │   ├── AndroidManifest.xml            # Sensor-landscape & OpenGL ES 3.0 declaration
│       │   └── java/com/xconflict/game/
│       │       ├── MainActivity.kt            # Fullscreen Compose + GLSurfaceView host
│       │       ├── engine/
│       │       │   ├── GameEngine.kt          # 60 Hz sim loop, AI, travel, economy & combat
│       │       │   └── SaveManager.kt         # Local JSON persistence (SaveStorage)
│       │       ├── model/
│       │       │   ├── Galaxy.kt              # 23 star systems, Citadels, moons & BFS routing
│       │       │   ├── GameState.kt           # Immutable simulation, UI & settings models
│       │       │   ├── Resources.kt           # 12 ores, 8 minerals, 6 moon ores, loot & 12 skills
│       │       │   └── ShipsAndModules.kt     # 13 ships & 21 fitable modules catalog
│       │       ├── render/
│       │       │   ├── MeshFactory.kt         # Procedural 3D ships, citadels, gates & asteroids
│       │       │   ├── SpaceGLRenderer.kt     # OpenGL ES 3.0 shaders, FX, smoothing & projection
│       │       │   └── SpaceSurfaceView.kt    # Touch orbit/pinch/tap & MSAA EGLConfigChooser
│       │       └── ui/
│       │           ├── Overlays.kt            # Station, Map, Shipyard, Fitting, Moons, Sov, Skills
│       │           ├── SpaceHud.kt            # Landscape HUD, Overview, Wheel, Brackets & Rack
│       │           └── Theme.kt               # Dark-space & orange palette & typography
│       └── test/
│           └── java/com/xconflict/game/
│               └── GalaxyAndEconomyTest.kt    # Unit tests (galaxy graph, ships, starter loadout)
```

---

## Privacy & Offline Storage

`xConflict` runs **100% offline**:
- Zero network permissions, zero telemetry/analytics, zero ads, and zero cloud accounts.
- All progression is saved locally on-device in internal app storage (`xconflict_save_v1.json`) via [`SaveManager`](app/src/main/java/com/xconflict/game/engine/SaveManager.kt).
