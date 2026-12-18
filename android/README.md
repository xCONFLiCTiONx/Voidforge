# Voidforge (Android)

A solo 3D deep-space mining, combat, industry, and sovereignty sandbox for Android built with **Kotlin**, **Jetpack Compose**, and a custom **OpenGL ES 3.0** engine — with optional cross-device sync to a self-hosted [`voidforge-sync`](../server/voidforge-sync/README.md) server and full PC mouse-wheel + keyboard support on desktop Android emulators.

Mine asteroid belts, hunt pirate anomalies, scan hidden relic vaults, deploy passive moon extractors, manufacture ships from refined minerals, destroy gatecamp Warp Disruption Bubbles, and conquer Deep Void sovereignty.

---

## Key Features

### 23-System Connected Galaxy
Explore **23 star systems** across **4 regions** spanning Core-Sec (`1.0` down to `0.5`), Border-Sec (`0.4` to `0.1`), Void-Sec (`0.0` to `-0.6`), and Deep Void (`-0.7` to `-1.0`):

- **Aurelia Core** (*Core-Sec `1.0` – `0.5`*) — Safe industrial core from *Helios Prime* (`1.0`) to border systems with `1.00x`–`1.05x` regional market prices and **Aegis Gate Sentries**.
- **Cinder Reach** (*Border-Sec `0.4` – `0.1`*) — Moon-harvesting frontier (`Lunar Shale`, `Selenite Crystal`), higher-value ores, pirate anomalies, and gatecamps (`1.08x`–`1.14x` market rate).
- **Obsidian Expanse** (*Void-Sec `0.0` – `-0.6`*) — Conquerable systems (`isConquerable` at `<= 0.4`), **Warp Disruption Bubbles**, advanced ores (including `Abyssalite` in *Eclipse Basin*), and lucrative moons (`1.18x`–`1.24x` market rate).
- **Abyssal Crown** (*Deep Void `-0.7` – `-1.0`*) — `Abyssalite` ore, `Eclipse Crystal` moons, `Abyssal Dreadnought` spawns, and peak regional payouts (`1.28x`–`1.35x`, capped at *Apex Throne* `-1.0`).

### Starport Safe Tether & Sanctuary in Every System
Every system contains a dockable Starport (**Sanctuary**, **Bulwark**, or **Starforge**) guarded by friendly **Defense Sentry Turrets**:
- **Safe Tether Zone**: Staying within range of a system Starport surrounds your ship with a live tether beam, stops pirate aggression, and rapidly regenerates **Shield, Armor, and Capacitor (+18%/s)**.
- **Full Station Services**: Automatically stores your ship's ore, moon ore, and loot holds on dock; provides **Ore Reprocessing**, **Regional Market** sales, **Shipyard** (buy or mineral-manufacture), **Module Fitting**, and **Home Clone** binding for pod-escape recovery.

### Multi-Stage Travel, Bubbles & Counterplay
- **Align -> AU-Scaled Warp (`0 / 10 / 30 / 50 km`) -> Jump Gate Hyperspace Transit -> 6s Gate Cloak**: Drop onto sites at chosen range or warp straight to dock.
- **Border-Sec & Void-Sec Threats**: Gatecamps can spawn Warp Scrambler tacklers and **Warp Disruption Bubbles**.
- **Counterplay**: Target, lock, and destroy the **Warp Disruption Bubble** directly with turrets, missiles, or drones; crash back through the **Jump Gate**; fit **Drive Stabilizers**; or tap **BURN OUT** / **FWD** (`F` / `B`) with your **Afterburner** or **5MN Surge Drive** to break out of the bubble perimeter without needing any target selected.

### 13 Ships, Drones & 22 Modules
- **Fleet Progression (13 Ships / 11 Classes)**: From *Drifter Mk I* Corvette, *Prospector* / *Harvester Mk II* Mining Frigates, *Viper* Frigate, *Specter* Explorer, *Talon* Destroyer, and *Titan Freighter* up to *Excavator* / *Vanguard Harvester* Harvest Barges, *Corsair* Cruiser, *Bastion* Battlecruiser, *Sovereign Bore* Excavator, and *Colossus* Battleship.
- **Fitting & Manufacturing (22 Modules)**: Fit High, Mid, and Low slots (`Ore Cutters`, `Plasma Bores`, `Pulse/Rail/Tachyon Turrets`, `Heavy Missiles`, `Shield Boosters`, `Armor Repairers`, `Area Tractor Collector`, `Afterburner`, `Surge Drive`, `Cap Battery`, `Relic & Data Analyzer`, `Sector Claim Link`, `Ore Yield/Weapon Upgrades`, `Drive Stabilizers`).

### Custom 60 FPS OpenGL ES 3.0 Engine & Deep Void Glass HUD
- **Procedural 3D Renderer**: Multi-material geometry (`MeshFactory`) with hit-flash PBR hull, mineral-vein asteroid, and cloud-banded planet shaders, 3D FBM nebula skyboxes, spinning Interdiction Disruptor bubble cores, additive volumetric billboard beams, engine plumes, Fresnel energy shields, GPU spark bursts, HDR Bloom, and ACES tone mapping.
- **Landscape-First Tactile HUD**: Sensor-landscape interface with display-cutout insets, configurable HUD scale, target FPS, 3D tactical target brackets, Overview filters (`ALL | ORE | RATS | NAV`), Shield/Armor/Hull wheel with `FWD` & `STOP`, `0/10/30/50 km` warp range selector, and optional xServer Cloud Sync in Settings.

---

## Controls (Touch, Mouse & Keyboard)

| Action | Gesture / Control |
| :--- | :--- |
| **Orbit Camera** | Drag anywhere on open space |
| **Zoom Camera** | **Mouse Wheel** (on PC emulators), Pinch gesture, HUD `Z-` / `Z+`, or keyboard `+` / `-` |
| **Reset Camera** | Double-tap space, tap `CAM`, or press `R` |
| **Select 3D Target** | Tap/click any ship, rock, gate, bubble, stash, or starport in space (or pick in Overview) |
| **Lock / Unlock Target** | Tap `LOCK` / `UNLOCK` in the Overview |
| **Ship Navigation** | Tap `ORBIT`, `APPR`, `FWD` (`F`), `BURN OUT` (`B`), or `STOP` (`Space`) |
| **Modules & Drones** | Tap High/Mid/Low module pills (`ALL OFF` resets rack) or `DRN` to deploy/recall drones |
| **System Scan** | Tap `SCAN` (top-right) to reveal hidden stashes and survey moons |
| **Dock / Warp / Jump** | Tap `DOCK` / `WARP & DOCK`, choose distance (`0/10/30/50 km`) in `WARP`, or plot routes in `MAP` |

---

## Building & Running

```powershell
# Run unit tests + build Release APK (app/build/outputs/apk/release/app-release.apk)
.\.build.ps1

# Build Release APK, install (-r), and launch on the first connected device/emulator
.\.build.ps1 -Run
```

**Gradle CLI:**
```powershell
.\gradlew.bat testDebugUnitTest assembleRelease
```

---

## Privacy & Sync

By default `Voidforge` runs **100% locally** (`voidforge_save_v1.json`). No default server URL or third-party analytics endpoint is bundled. If you host [`server/voidforge-sync`](../server/voidforge-sync/README.md) on your own LAN/server, enter its address in **Settings -> Cloud Sync** to enable bidirectional save syncing with your Windows PC client.
