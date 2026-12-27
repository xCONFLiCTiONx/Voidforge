# Voidforge — Official Player's Guide

Welcome to **Voidforge**, a 3D space mining, combat, industry, exploration, and sector-conquest sandbox. This guide covers every system you need to progress smoothly from your gifted starter **Frostbite Cryo-Barge** (and **Drifter Mk I** in Hangar) docked in Helios Prime all the way to commanding an **Aegis Sovereign Capital Dreadnought** in Apex Throne (`-0.9`).

> **Documentation Index**:
> - **[README.md](README.md)** — Project overview, key features, and build instructions.
> - **[OUTLINE.md](OUTLINE.md)** — Complete architectural, rendering, and game state design document.

---

## 1. Getting Started: Pilot Profiles, Controls & Daily Supply Drops

### Pilot Login Screen & Save Profiles
- On launch, Voidforge opens the **Pilot Login & Save Manager** over your live orbiting ship.
- Manage multiple local pilot saves (`default` plus custom named saves), create or delete profiles, and configure optional cross-device **xServer Sync** (e.g., `https://voidforge.local:8799`).
- Clicking **LAUNCH ACTIVE PILOT** enters space and checks for your **Daily Pilot Supply Drop**.

### Daily Login Bonus (+1M Credits Per Consecutive Day)
Log in each consecutive day to grow your escalating credit streak — **each consecutive day awards +1,000,000 Cr more** (Day 1 = 1M Cr, Day 2 = 2M Cr, Day 3 = 3M Cr, ..., Day N = N × 1M Cr), alongside a repeating 7-day cycle of hangar minerals, loot, and free hull insurance on every 7th day:

| Day | Credits | Hangar Minerals | Hangar Loot | Bonus |
| :---: | :--- | :--- | :--- | :--- |
| **1** | +1,000,000 Cr | 8,000 Ferrite, 2,000 Pyroclite | 2x Salvaged Alloy | — |
| **2** | +2,000,000 Cr | 15,000 Ferrite, 4,000 Pyroclite | 2x Optical Circuit | — |
| **3** | +3,000,000 Cr | 25,000 Ferrite, **3,000 Corundum** | 1x Ancient Relic Core | — |
| **4** | +4,000,000 Cr | 40,000 Ferrite, 1,200 Cryolite | 2x Ancient Relic Core | — |
| **5** | +5,000,000 Cr | 500 Nebulite | 1x Faction Datacore | — |
| **6** | +6,000,000 Cr | 250 Aetherium | 1x Covert Nexus Chip | — |
| **7** | +7,000,000 Cr | 150 Astralite | 1x Xenorift Bio-Core | **Free Hull Insurance on Active Ship** |
| **8+** | +N × 1,000,000 Cr | Repeats 7-day supply cycle | Repeats 7-day loot cycle | Free Hull Insurance every 7th day |

### Core Flight & Tactical Controls (Windows)
- **Camera**: Drag Space with Left/Right/Middle Mouse to orbit 360°; **Mouse Wheel** to zoom; **`R`** to reset camera.
- **Select / Interact**: Left-Click any 3D object or row in **Tactical Overview -> SPACE**; Double-Click or press **`E`** to Dock / Jump Gate / Loot Wreck / Crack Vault / Claim Sovereignty / Extract from Xenorift.
- **Right-Click Menus**:
  - **Right-Click a 3D entity or Overview `SPACE` row**: Target lock, Orbit presets (`5–50 km`), Approach, Keep at Range, or contextual interaction.
  - **Right-Click any `WARP SITES` row**: Warp at `0 / 15 / 35 / 50 km`, Dock/Undock, or Jump Gate.
  - **Right-Click any Module icon** (bottom-right rack or Starport Fitting/Vault/Market): Opens a persistent **Module Info** window showing stats, range, cycle, value, requirements, and quick toggle actions.
- **Flight Shortcuts**: `Q` Approach | `W` Orbit | `Space` Stop | `F` Burn Forward | `B` Burn Out of Warp Bubble | `L` Lock/Unlock Target | `D` Toggle Drones | `S` System Scan | `F1`–`F8` Toggle Modules.
- **Windows / Overlays**: `M` Star Map | `K` Skills | `N` Moons | `C` Conquest (Sov) | `I` Cargo | `G` Starport Services (when docked) | `Esc` Close Overlay / Settings | `F11` / `Alt+Enter` True Fullscreen.

---

## 2. Galaxy Regions & Security Zones (23 Systems)

| Region | Security Rating | Highlights & Hazards |
| :--- | :---: | :--- |
| **Aurelia Core (Core-Sec)** | `1.0` – `0.5` | Gate & Starport **Aegis Defense Sentries**. Safe mining and early relic vaults. Glacial Ice Fields & Moons available in all systems (`Lunar Shale`, `Selenite Crystal`). |
| **Cinder Reach (Border-Sec)** | `0.4` – `0.1` | First gatecamps and Warp Scramblers. Conquerable Sovereignty beacons. Rich `Azurlite`, `Crimsonite`, `Clearicing`, and `Helium-3 Ice` moons. |
| **Obsidian Expanse (Void-Sec)** | `0.0` – `-0.6` | Interdiction **Warp Disruption Bubbles** on gates, tougher pirate fleets, conquerable Sovereign hubs, and high-value `Voidstone`/`Thalassite`/`Solarite`/`Abyssalite`/`Dark Glaze Ice`. **No Dreadnoughts spawn at `-0.5` or higher.** |
| **Abyssal Crown (Deep Void)** | `-0.7` – `-1.0` | **Capital Dreadnought territory.** Abyssal Dreadnoughts guard high-tier combat anomalies, Sov beacons, and Deep Void gatecamps. Final system **Apex Throne (`-1.0`)** is guarded by **Twin Dreadnoughts** and hosts massive `Abyssalite` & `Eclipse Crystal` rewards. |

---

## 3. Mining & Glacial Ice Harvesting Guide

Refining converts raw asteroid ore and ice in your **Station Hangar -> REFINE ALL ORES** into refined minerals (`62%` base efficiency + `+4%` per level of **Refining Efficiency**, up to `78%` at Lv.5).

### Subzero Glacial Ice Mining
- **Ice Field Warp Sites (`WarpSiteType.IceField`)**: Systems with security $\le 0.8$ feature Glacial Ice Fields populated by 16 to 24 large floating Ice Monolith Chunks.
- **Freezing Atmosphere**: Ice Fields render with translucent crystalline ice shaders, cyan/azure frost glows, arctic space fog, and floating blizzard particles.
- **Dedicated Ice Gear Required**: Standard mining lasers/strip miners cannot mine Ice Monoliths. Mining ice requires an **Ice Harvester** (`ice_harvester_mk1` "Cryo Harvesting Beam") or **Glacial Strip Harvester** (`ice_strip_miner_mk1`).
- **Frostbite Cryo-Barge**: The **`barge_frostbite` ("Frostbite Cryo-Barge")** is pre-fitted with dual Cryo Harvesting Beams and an insulated 8,500 m³ ice hold.

### Complete Asteroid & Ice Ore Reference

| Ore Name | Type | Tier | Vol (`m³`) | Raw Price | System Security | Minerals Yielded per 100 Ore |
| :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| **Ferrostone** | Asteroid | 1 | `0.10` | `14 Cr` | `0.5` – `1.0` | Ferrite `415` |
| **Cinderore** | Asteroid | 1 | `0.15` | `24 Cr` | `0.4` – `1.0` | Ferrite `346`, Pyroclite `173` |
| **Glacial Ice Chunk** | **Glacial Ice** | 1 | `10.0` | `2,400 Cr` | `0.0` – `1.0` | **Cryolite `85`**, Ferrite `400` |
| **Pyroclast** | Asteroid | 2 | `0.30` | `52 Cr` | `0.3` – `0.9` | Ferrite `351`, Pyroclite `25`, **Corundum `50`**, Nebulite `5` |
| **Aurite** | Asteroid | 2 | `0.35` | `64 Cr` | `0.3` – `0.8` | Ferrite `107`, Pyroclite `213`, **Corundum `107`** |
| **Clearicing Monolith** | **Glacial Ice** | 2 | `10.0` | `4,800 Cr` | `-0.3` – `0.8` | **Cryolite `180`**, Corundum `120` |
| **Veridite** | Asteroid | 3 | `1.20` | `230 Cr` | `0.0` – `0.5` | Ferrite `134`, **Corundum `267`**, Cryolite `134` |
| **Azurlite** | Asteroid | 3 | `2.00` | `460 Cr` | `-0.2` – `0.4` | **Corundum `350`**, Nebulite `75`, Aetherium `8` |
| **Blue Glaze Monolith** | **Glacial Ice** | 3 | `10.0` | `8,500 Cr` | `-0.6` – `0.4` | **Cryolite `320`**, Nebulite `45` |
| **Crimsonite** | Asteroid | 4 | `3.00` | `790 Cr` | `-0.4` – `0.3` | Cryolite `240`, Nebulite `120`, Aetherium `15` |
| **Indigolite** | Asteroid | 4 | `3.00` | `920 Cr` | `-0.5` – `0.2` | Pyroclite `350`, Cryolite `200`, Nebulite `140`, Aetherium `22` |
| **Dark Glaze Monolith** | **Glacial Ice** | 4 | `10.0` | `16,500 Cr` | `-1.0` – `0.0` | **Cryolite `650`**, Aetherium `25` |
| **Voidstone** | Asteroid | 5 | `16.0` | `3,600 Cr` | `-1.0` – `0.0` | Ferrite `48,000`, Pyroclite `10,000`, **Corundum `1,800`**, Cryolite `420` |
| **Thalassite** | Asteroid | 5 | `16.0` | `5,400 Cr` | `-1.0` – `-0.1` | Pyroclite `12,000`, Aetherium `450`, Astralite `110` |
| **Solarite** | Asteroid | 6 | `16.0` | `7,800 Cr` | `-1.0` – `-0.3` | Ferrite `22,000`, **Corundum `2,500`**, Astralite `320` |
| **Abyssalite** | Asteroid | 7 | `40.0` | `26,000 Cr` | `-1.0` – `-0.6` | **Xenonite `280`** |

---

## 4. Moon Harvesting (All 23 Systems) & Batch Collection

- **Every star system in the galaxy** (all 23 systems) has harvestable moons.
- Press **`S` (System Scan)** in space, then open **`Moons [N]`** to deploy **Moon Extractors** (`500,000 Cr` each).
- Deploying extractors requires **Moon Harvesting Skill** (Level 1+).
- Use the green **`COLLECT ALL ORE`** button in the Moons menu to harvest all active extractors into your station hangar at once.

| Moon Ore | Display Name | Base Price | Typical Security |
| :--- | :--- | :---: | :---: |
| Bitumenite | **Lunar Shale** | `2,200 Cr` | `0.1` – `1.0` |
| Quartzite | **Selenite Crystal** | `4,000 Cr` | `0.0` – `0.8` |
| Sylvinite | **Helium-3 Ice** | `8,000 Cr` | `-0.3` – `0.5` |
| Zeolite | **Regolith Core** | `16,000 Cr` | `-0.6` – `0.2` |
| Vanadite | **Tidal Alloy** | `34,000 Cr` | `-0.8` – `-0.4` |
| Monazite | **Eclipse Crystal** | `82,000 Cr` | `-0.9` – `-0.5` |

---

## 5. Ship Progression, Module Designer & Upgrade Badges

### Ship Roster (15 Ships) & Command Skills
Advanced hulls require their respective **Ship Command Skill** (Level 1+) to board:

1. **Starters (Gifted on New Game)**: *Frostbite Cryo-Barge* (Active starter, ice-mining ready, Level 0 skill required) & *Drifter Mk I* (Free lifetime starter hull in Hangar, Level 0 skill required)
2. **Frigates & Explorers**: *Sifter* (`350K`, Mining), *Viper* (`450K`, Combat), *Specter* (`1.65M`, Covert Explorer), *Harvester Mk II* (`2.4M`, Mining), *Talon* (`3.2M`, Destroyer) — *Requires Frigate Command*
3. **Mining Barges & Cryo-Barges**: *Frostbite Cryo-Barge* (`4.2M`, Ice Mining), *Excavator* (`18.5M`, Harvest Barge), *Vanguard Harvester* (`68M`, Harvest Barge), *Titan Freighter* (`6.5M`, Hauler) — *Requires Industrial Command*
4. **Cruisers & Battlecruisers**: *Corsair* (`24M`, Cruiser), *Bastion* (`85M`, Battlecruiser) — *Requires Cruiser Command*
5. **Deep Void & Capitals**: *Sovereign Bore* (`380M`, Exhumer), *Colossus* (`420M`, Battleship — *Requires Battleship Command*), *Aegis Sovereign* (`1.85B`, Capital Dreadnought — *Requires Capital Command*)

### Smart Module Designer & Upgrade Badges
- Modules in Starport Fitting automatically filter to display candidates suitable for your active ship role (Mining vs Combat vs Exploration vs Transport). Use `[ ] Show All Modules` to view the full catalog.
- Candidate modules that offer superior stats over fitted gear feature a bright green **`[UPGRADE]`** pill.

---

## 6. Home Hub, Auto-Insurance & Sector AFK Mining Balance

- **Home Hub**: Click **`SET AS HOME HUB`** in Starport Services to bind your respawn station.
- **Auto-Insurance**: New ships auto-insure on purchase/manufacture (`18%` hull price). Click **`INSURE ALL`** in Hangar to batch insure uninsured hulls.
- **Sector AFK Mining Threat Balance**:
  - **Core-Sec (`0.5`–`1.0`)**: Threat Level `15`. Safe AFK mining for all ships.
  - **Border-Sec (`0.1`–`0.4`)**: Threat Level `65`. Requires a Mining Barge or Cruiser + drones. Starter frigates get outclassed and auto-retreat to Starport.
  - **Void-Sec (`0.0`–`-1.0`)**: Threat Level `165`. Requires Heavy Exhumers or Battleships with active shield tanking.

---

## 7. Combat, Gatecamps, Standing & Miner Piracy

- **Warp Bubble Interdiction**: Warping into a bubbled Void-Sec gate drops your ship at the outer rim. Escape by target-locking the central orb, destroying tacklers, using **`Burn Out [B]`**, or crashing the gate (`E`).
- **Dreadnought Combat Rules**: Sub-capital ships deal only **6% glancing damage** to enemy Dreadnoughts while taking lethal capital DPS. Defeating Abyssal Dreadnoughts requires an **Aegis Sovereign Dreadnought** (`Capital Siege Lance I`).
- **Regional Standing & `-5` Kill-On-Sight**: At **`-5` standing**, **every NPC** on grid (AEGIS Police, Sentry Turrets, NPC Miners, and Allies) fires on you on sight — **except while safely tethered** at a Starport Citadel. Attacking AEGIS Police (including Police Dreadnoughts) actively pursue and orbit rather than staying stationary.
- **Looting NPC Miners**: If you can destroy an NPC Miner (by tanking/eliminating police or hunting in unpoliced Void-Sec belts), it drops a **Mining Wreck** packed with that belt's mined ores (`140–320` units per ore type), which transfer straight into your **Ore Hold** when looted or tractored.

---

## 8. Alien Space ("Xenorift" Mode)

1. Fit a **Xenorift Dimensional Drive** (`18M Cr`, Mid slot).
2. Click **`XENORIFT`** on your Module Rack. Every rock inside is a **Xenocrystal Cluster (`Abyssalite`)**.
3. Alien Leviathans warp in continuously (`XenoCore` loot `540,000 Cr` each). Extract by flying to the **Xenorift Extraction Conduit** (`20 km`).

---

## 9. Sovereignty & Passive Tax Income

Conquer Border-Sec or Void-Sec systems at the **Sovereignty Beacon** to earn passive Credits online and offline:
- **Base Tax**: `180,000 Cr/hr` per system
- **Outpost Upgrade** (`12M Cr`): `+270,000 Cr/hr`
- **System Upgrades** (`4M Cr` each): `+120,000 Cr/hr` per upgrade level
- **Sector Command Skill**: `+15%` tax income per level

---

## 10. Settings, Cloud Sync & Exit Auto-Sync

- Open **Settings (`Esc`)** for 4K display options, MSAA, Bloom, Audio, and **XSERVER Cloud Sync**.
- Click the top green **`SAVE & SYNC PROGRESS NOW`** button to save locally and push to your self-hosted sync server immediately.
- Clicking **"EXIT TO DESKTOP"** or closing the app automatically saves and pushes your save envelope before exiting.

---

## 11. Secret Messages (Wingman & Local Chat Commands)

Once you hire a **Contract Wingman** (*Kaelen Voss*, *Dax Mercer*, *Sera Vance*, or *Nyla Corvus*), you can type natural messages in **Local Chat** to issue live tactical orders, ask about their background, or trigger local space events.

### Wingman Movement & Positioning (Undocked)
| Command / Phrases | What Your Wingman Does |
| :--- | :--- |
| `come here`, `stay close`, `follow me`, `form up`, `on my wing`, `regroup` | Closes in to tight formation (`10 km` orbit) and stays on your wing. |
| `move away`, `back off`, `stay back`, `keep distance`, `give me space` | Widens orbit to `36 km` and gives you room. |
| `spread out`, `scatter`, `split up`, `flank`, `fan out` | Widens orbit (`28 km`) and engages secondary hostiles instead of your primary target. |
| `look around`, `scout`, `recon`, `scan`, `sweep` | Scans the current grid and reports exact counts of hostiles, asteroids, wrecks, and encrypted stashes. |
| `warp to the moon`, `scout moon` | Warps off-grid for 6 seconds to recon the local moon, then warps back to your wing. |
| `warp out`, `warp off`, `bug out`, `evac`, `retreat` | Initiates an emergency warp out to the nearest Starport / safe site. |

### Wingman Combat (Undocked)
| Command / Phrases | What Your Wingman Does |
| :--- | :--- |
| `focus`, `focus fire`, `primary`, `on my target` | Locks and focuses fire on your selected/locked hostile target. |
| `kill`, `attack`, `engage`, `open fire`, `weapons free`, `shoot` | Goes weapons hot and engages hostiles on grid. |
| `hold fire`, `stand down`, `cease fire`, `passive` | Safes weapons and holds fire until ordered to engage again. |

### Wingman Mining, Looting & Hacking (Undocked)
| Command / Phrases | What Your Wingman Does |
| :--- | :--- |
| `mine`, `harvest` | Spools mining lasers on an available asteroid on grid and deposits ore into your hold. |
| `other rock`, `different rock`, `different ore`, `move further`, `mine another` | Moves further out to mine a different asteroid away from your ship. |
| `loot`, `scoop`, `salvage` | Scoops all wrecks on grid directly into your credits, loot hold, and ore hold. |
| `decrypt`, `hack`, `crack`, `stash` | Decrypts all encrypted stashes on grid for credits and loot. |

### Wingman Personality & Lore (Docked or Undocked)
| Command / Phrases | What Your Wingman Does |
| :--- | :--- |
| `whats your name`, `what's your name`, `your name`, `who is this` | Introduces themselves by name and reports their current Loyalty Rank. |
| `who are you`, `tell me about yourself`, `what do you do`, `your specialty` | Explains their combat/mining specialty, contract cut rate, and role on your wing. |
| `where are you from`, `homeworld`, `where were you born`, `your origin` | Shares their personal home-system backstory (unique for each Wingman). |
| `status`, `sitrep`, `how are you`, `you good` | Reports their active tactical stance, Loyalty Rank, and completed runs. |

### Other Local Space Secret Messages
- **`help` / `sos` / `mayday` / `backup`**: Calls in an allied **Defense Fleet** to warp in and assist if hostiles are on grid.
- **`omw` / `on my way` / `coming`**: Replies to distressed NPC miners under ganker attack.
- **Taunting / Provoking in Local**: Talking trash in Local Chat twice provokes **Vex "Reaper" Kane** into dropping a heavily tanked Cartel Gank Squad on your grid!
