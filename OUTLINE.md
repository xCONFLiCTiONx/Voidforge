# Voidforge — System & Architectural Outline

Welcome to the comprehensive technical and architectural outline of **Voidforge**. This document details the software design, rendering engine pipeline, game state models, economy mechanics, ship archetypes, skill progression, and cross-platform synchronization systems.

> **Related Documents**:
> - **[README.md](file:///E:/Voidforge/README.md)** — Project overview, key feature highlights, and build instructions.
> - **[Guide.md](file:///E:/Voidforge/Guide.md)** — Official player's guide covering controls, mining tables, combat strategies, and system security ratings.

---

## 1. Core Architecture & Multiplatform Runtime

Voidforge is built around a unified game engine model implemented in both **C# (.NET 10)** for Windows desktop and **Kotlin (Jetpack Compose)** for Android mobile devices.

```mermaid
graph TD
    A[Player UI Layer / ImGui & Compose] --> B[GameEngine Controller]
    B --> C[GameState Model & SaveManager]
    B --> D[Space Renderer / OpenGL PBR & FX Shaders]
    C --> E[xServer Cloud Sync Client]
```

### Engine Features
- **Dual Engine Implementation**:
  - **Windows Client**: C# .NET 10 + OpenTK OpenGL 4.6 + ImGui.NET for 4K desktop UI.
  - **Android Client**: Kotlin + OpenGLES 3.0 + Jetpack Compose for native mobile UI.
- **Deterministic 3D Physics & Flight**: Frame-rate independent ship motion, orbit physics, sub-warp thrust, warp speed alignment, and gate jumping.
- **Save State & Concurrency Control**: Thread-safe atomic state snapshots (`_liveState`) backed by JSON persistence and optimistic concurrency validation.

---

## 2. Procedural 3D Ships & Hull-Conformal Energy Shields

Voidforge features 15 distinct flyable and enemy ship models generated via parametric 3D Mesh Builders (`MeshFactory.cs` / `MeshFactory.kt`).

```
[Procedural Mesh Construction]
  ├── Catmull-Rom Smooth Lofts (AeroStation fuselage profiles)
  ├── 3D Beveled Armor Plates & Structural Trusses
  ├── Streamlined Engine Cowls & Recessed Thruster Nozzles
  ├── Multi-Barrel Railgun & Pulse Turret Hardpoints
  └── Pressurized Ore Tanks & Magnetic Outrigger Rings
```

### 3D Hull Archetypes
| ID | Code Name | Display Name | Role / Class | Key Features |
| :---: | :--- | :--- | :--- | :--- |
| `0` | `corvette_drifter` | **Drifter Mk I** | Starter Scout | Free lifetime starter hull, active shield & twin drones |
| `1` | `miner_prospector` | **Sifter** | Mining Frigate | Catamaran extraction rig, 1,500 m³ ore hold |
| `1` | `miner_harvester` | **Harvester Mk II** | Mining Frigate | Tri-cutter mining frigate, 4,200 m³ ore hold |
| `2` | `barge_excavator` | **Excavator** | Mining Barge | Dual plasma bores, 24,000 m³ ore hold, 4 defense drones |
| `2` | `barge_vanguard` | **Vanguard Harvester** | Mining Barge | Triple plasma bores, 52,000 m³ ore hold, 5 defense drones |
| `2` | `exhumer_sovereign` | **Sovereign Bore** | Exhumer | Quad plasma bores, 160,000 m³ ore hold, 6 heavy drones |
| `13`| `barge_frostbite` | **Frostbite Cryo-Barge** | Starter Ice Mining Barge | Gifted starter hull (docked in Helios Prime), dual Cryo Harvesting Beams, insulated 8,500 m³ ice hold |
| `3` | `combat_viper` | **Viper** | Combat Frigate | High agility, 4 weapon slots, Core/Border-Sec ratting |
| `3` | `combat_talon` | **Talon** | Destroyer | Heavy gunship destroyer, shreds frigate/destroyer rats |
| `4` | `cruiser_corsair` | **Corsair** | Cruiser | Sleek trident warship, missile & railgun hardpoints |
| `4` | `battlecruiser_bastion` | **Bastion** | Battlecruiser | Frontline Void-Sec warship, 6 weapons, 5 drones |
| `5` | `combat_leviathan` | **Colossus** | Battleship | Flagship warship, 6 weapon slots, 6 heavy drones |
| `6` | `explorer_specter` | **Specter** | Covert Explorer | Astrometric sensor halo, +60% relic stash value |
| `7` | `hauler_mammoth` | **Titan Freighter** | Hauler | Industrial transport, 36,000 m³ ore/moon hold |
| `8` | `dread_sovereign` | **Aegis Sovereign** | Capital Dreadnought | 100m siege lance juggernaut, breaches Dreadnought plating |
| `9` | — | **Xenorift Bio-Vessel** | Alien Leviathan | Mantis bio-hull & bio-core halo, spawns in Xenorift |
| `10-12`| — | **Pirate Fleets** | Pirate Hostiles | Obsidian Raiders, Ravagers, and Abyssal Dreadnoughts |

### Conformal Energy Shield Coating
- **Hull-Conformal Energy Barrier**: Standard spherical bubble meshes (`_sphereMesh`) have been removed for ship shields. Active shields now render the **exact 3D ship hull mesh** scaled up conformally (`1.035f` scale) with additive blending, fresnel glow shader, and hexagonal energy ripple texture.
- **Contour Coating**: Energy shields cling directly to the exact curves, wings, turrets, cockpit visors, and engine cowlings of your ship.

---

## 3. Asteroid & Ice Mining Systems

Voidforge supports two distinct resource extraction workflows: **Asteroid Ore Mining** and **Glacial Ice Mining**.

```
                        Mining Operations
                                │
        ┌───────────────────────┴───────────────────────┐
        ▼                                               ▼
Asteroid Ore Belts                              Glacial Ice Fields
(Ferrostone, Aurite, Abyssalite)                (Glacial Ice, Clearicing, Glaze)
Requires: Mining Lasers / Strip Miners          Requires: Cryo Harvesting Beams
Yields: Refined Minerals (Ferrite, Xenonite)   Yields: Cryo Isotopes & Minerals
```

### Glacial Ice Mining & Cryo Fields
- **Ice Field Warp Sites (`WarpSiteType.IceField`)**: Systems with security $\le 0.8$ feature Glacial Ice Fields populated by 16 to 24 floating Ice Monolith Chunks.
- **Glassy Crystalline Shaders**: Ice Monoliths use a dedicated translucent subzero ice shader (`0.70f, 0.95f, 1.00f` base tint, `0.85f` metallic shine, `0.05f` roughness, `0.45f` emission glow).
- **Subzero Atmosphere**: Entering an Ice Field shifts ambient space fog to arctic blue (`0.06f, 0.38f, 0.65f`) and spawns floating blizzard frost particles.
- **Dedicated Ice Gear Requirement**: Standard mining lasers/strip miners cannot mine Ice Monoliths. Mining ice requires **Cryo Harvesting Beams** (`ice_harvester_mk1`) or **Glacial Strip Harvesters** (`ice_strip_miner_mk1`).

---

## 4. Role-Filtered Module Designer & Upgrade Badges

The **Fitting & Module Vault** window automatically filters candidate modules based on your active ship's role to streamline module selection:

- **Mining Ships** (`Sifter`, `Frostbite`, `Excavator`, `Vanguard`, `Sovereign Bore`): Displays mining lasers, strip miners, cryo harvesters, ore scanners, cargo expanders, shield boosters, and drone bays. Hides combat railguns, missile launchers, and siege lances.
- **Combat Ships** (`Drifter`, `Viper`, `Talon`, `Corsair`, `Bastion`, `Colossus`, `Aegis Sovereign`): Displays turrets, railguns, missile launchers, siege lances, shields, armor, combat drones, and warp disruptors. Hides mining lasers and strip miners.
- **Explorers & Transports**: Displays role-appropriate scanners, cloaks, surge drives, and cargo expanders.
- **`[UPGRADE]` Badges**: Candidate modules that exceed fitted stats (higher DPS, higher mining m3/s, or higher shield boost) feature a bright green `[UPGRADE]` indicator.

---

## 5. Pilot Command Skills & Migration Safeguards

Voidforge features 19 trainable skills across Industry, Combat, Defense, Engineering, Exploration, Conquest, and Piloting:

### Ship Command Skills
| Skill Type | Display Name | Category | Requirement / Effect |
| :--- | :--- | :--- | :--- |
| `FrigatePiloting` | **Frigate Command** | Piloting | Required to pilot combat, mining, and exploration frigates. (Level 0 for starter *Drifter* & *Frostbite Cryo-Barge*) |
| `CruiserPiloting` | **Cruiser Command** | Piloting | Required to pilot cruisers and battlecruisers. |
| `BattleshipPiloting` | **Battleship Command** | Piloting | Required to pilot flagship battleships. |
| `IndustrialPiloting` | **Industrial Command** | Piloting | Required to pilot mining barges, cryo-barges, and freighters. |
| `CapitalPiloting` | **Capital Command** | Piloting | Required to command 100m Siege Dreadnoughts. |

### Progressed Save Safeguard
When loading existing save data with advanced ships, Voidforge automatically grants **Level 5 Piloting Command** skills across all ship classes, preventing any boarding errors or game crashes for existing high-level pilots.

---

## 6. Economy, Security Ratings, & AFK Threat Scaling

### Galaxy Security Zones (23 Systems)
- **Aurelia Core (`1.0`–`0.5`)**: High-sec space protected by Starport Aegis Sentries. Threat Level: `15`. Safe AFK mining for all ship classes.
- **Cinder Reach (`0.4`–`0.1`)**: Border-sec space. Threat Level: `65`. Requires a Mining Barge / Cruiser hull + drones to AFK mine safely. Cheap frigates are outclassed and forced to retreat to Starport.
- **Obsidian Expanse (`0.0`–`-0.6`)**: Void-sec space with Warp Disruption Bubbles. Threat Level: `165`. Requires Heavy Exhumers or Battleships with active shield tanking.
- **Abyssal Crown (`-0.7`–`-1.0`)**: Deep Void space with Capital Dreadnoughts. Threat Level: `280`.

### Moon Harvesting & Batch Collection
- Deploy **Moon Extractors** (`500,000 Cr`) on surveyed moons across all 23 systems.
- Deploying extractors requires **Moon Harvesting Skill** (Level 1+).
- Use the green **`COLLECT ALL ORE`** button in the Moons menu to harvest all active extractors into your station hangar at once.

---

## 7. Combat, Interdiction & Capital Warfare

- **Warp Bubble Interdiction**: Void-sec gates spawn interdiction bubbles that pull ships out of warp at the outer rim. Escape by target-locking the central orb, destroying tacklers, using **`Burn Out [B]`**, or crashing the gate (`E`).
- **Dreadnought Combat Rules**: Sub-capital ships deal only 6% glancing damage to enemy Dreadnoughts. Defeating Abyssal Dreadnoughts requires a **Capital Dreadnought** (`Aegis Sovereign`) armed with **Capital Siege Lances**.

---

## 8. Cross-Platform xServer Cloud Sync & Save Safeguards

- **Self-Hosted Cloud Sync**: Connect PC and Android clients to a self-hosted `voidforge-sync` Python server.
- **Rolling Backups**: The server maintains up to 50 rolling save revisions per pilot profile.
- **Guaranteed Exit Sync**: Clicking **"EXIT TO DESKTOP"** or closing the app synchronously saves local progress to disk and pushes the latest save envelope to your server before application shutdown.
- **Prominent Settings UI**: Clean Settings overlay featuring a top green **`SAVE & SYNC PROGRESS NOW`** button with full height fit (`0.92f`) and unique ImGui string IDs.


## 10. Secret Chat Easter Eggs (Undocumented In-Game)

- **Station Undock Fleet War (EVE Online Cyno Escalation Easter Egg)**:
  - **Trigger**: Undock at any Starport/Station and cuss or talk trash in Local chat twice.
  - **Escalation**: On the first taunt, **Vex "Reaper" Kane** warns you to shut up. On the second taunt, Vex drops a Cartel gank squad and bubble on you — and because it happens at a Station undock, **AEGIS Fleet Command** lights a cyno and warps in an AEGIS defense fleet while Vex counter-drops Cartel reinforcements.
  - **Ongoing Capital War**: Mixed subcaps (Interceptors, Gunners/Brawlers, Battlecruisers) and **Dreadnoughts** (**AEGIS Sovereign Dreadnought** vs. **Cartel Reaper Dreadnought**) warp in and trade fire right outside the station, while the **Station's defensive cannons** also blast nearby gankers. Both sides continuously reinforce in a balanced fight for as long as you stay on grid watching (safe on Citadel tether!), ending only when you warp out, dock, or quit.
- **Emergency Defense Fleet Callout**: Typing distress keywords (`"help"`, `"mayday"`, `"killing me"`, `"police"`, `"concord"`, `"send help"`, `"im dying"`) in Local chat while hostiles are on grid summons an Allied Defense Fleet wing (and reinforcing waves) to help clear the grid.
- **NPC Miner Rescue Callout**: Replying `"omw"`, `"coming"`, `"on my way"`, `"got you"`, or `"hold on"` when an NPC miner is under attack by ambient gankers triggers live radio chatter from the miner; eliminating the gankers awards a 250,000 Cr gratitude payout.
- **Docked Trader Haggling**: While docked, using the haggle phrases or negotiating in chat with dock traders dynamically adjusts their offers.
- **Contracted Wingman Radio Commands (Secret Local Chat Controls)**:
  - `"other rock"` / `"different rock"` / `"move further"` / `"mine another"`: Commands your Wingman to break off and independently mine a different asteroid further out.
  - `"focus"` / `"focus fire"`: Wingman locks and focuses fire on your primary combat target.
  - `"scatter"` / `"split up"`: Wingman splits off to engage other hostiles on grid.
  - `"loot"`: Wingman scoops all wrecks on grid into your cargo/wallet.
  - `"decrypt"` / `"hack"` / `"crack"`: Wingman decrypts all encrypted stashes on grid.
  - `"warp to the moon"` / `"scout moon"`: Wingman warps out to recon the moon and warps back in ~6s later with a report.
  - `"warp off"` / `"bug out"` / `"evac"`: Warps both you and your Wingman off grid to the nearest Starport.
  - `"follow me"` / `"form up"` / `"on my wing"`: Wingman breaks off mining and forms up closely on your wing.
