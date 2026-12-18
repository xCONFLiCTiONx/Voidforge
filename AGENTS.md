# Global Gemini Instructions

Load and follow my complete private global instructions:

@%USERPROFILE%/.gemini/GEMINI.md

# Platform Parity Requirement

- ALWAYS ensure full feature parity and data/UI alignment between the Windows version (`windows/`) and the Android version (`android/`).
- Whenever a feature, fix, balance tweak, resource value, or UI capability is added or modified in the Windows client, the exact same change MUST also be implemented in the Android client (and vice versa).

---

# Product Direction & Development Priorities

## Gameplay Modes

Voidforge should offer four selectable gameplay modes. These modes are intended to provide distinct risk and economic experiences while preserving the core progression loop, galaxy, ship progression, and endgame objectives.

1. **Easy — AFK-Friendly**
   - Designed for relaxed play and unattended progression.
   - Players should not lose ships or suffer combat destruction simply because they are temporarily away from the game.
   - Use the most forgiving economy and recovery rules.

2. **Normal — Standard Risk**
   - Preserve the intended baseline experience and current economy.
   - Ships remain vulnerable to the existing world hazards and NPC threats, including while the player is away.
   - This is the reference mode for balancing the core game.

3. **Hard — Constrained Economy**
   - Retain Normal's combat, survival, and AFK-risk rules.
   - Make progression and recovery more demanding through a substantially less generous economy, lower effective earnings, and/or higher operating and replacement costs.
   - Difficulty should come from meaningful economic decisions, not arbitrary damage inflation alone.

4. **Survivor — Severe Economic Simulation**
   - Retain Hard's danger and ship-loss rules.
   - Use the most demanding economic model: very slow income, limited financial recovery, high consequences for poor planning, and long-term resource management.
   - Reward deliberate route planning, fitting choices, risk assessment, specialization, and efficient use of time and assets.

### Mode Design Requirements
- Keep the core game objective and endgame encounters available in every mode; tune the challenge and economic path rather than removing the progression arc.
- Make the selected mode clear before a pilot starts and visible during play.
- Persist the mode with the pilot save and preserve it through cross-device synchronization.
- Apply mode rules consistently across the Windows and Android clients.
- Avoid mode-specific exploits that allow players to earn rewards under one mode and transfer them into a more restrictive mode.
- Treat proposed economy values as balancing parameters. Final values should be established through repeated playtesting and recorded observations, not assumptions.
- Evaluate income rates, ship replacement time, insurance value, operating costs, mining returns, passive income, mission/anomaly rewards, and the time required to reach major progression milestones.

## Ship Visual Quality & Asset Pipeline

Ship presentation is a major remaining visual-quality priority. The target is a premium, polished, distinctive sci-fi fleet aesthetic comparable to high-end commercial game production. “Microsoft quality” is a visual-quality aspiration, not a request to use Microsoft-owned assets, branding, or proprietary material.

### Current Architecture
- The Windows client builds ship geometry procedurally in `windows/Render/MeshFactory.cs` and uploads hull meshes through `windows/Render/SpaceRenderer.cs`.
- The Android client has a parallel procedural implementation in `android/app/src/main/java/com/voidforge/game/render/MeshFactory.kt`, rendered by `SpaceGLRenderer.kt`.
- Ship identity currently maps through `HullShapeId` to a small set of shared hull archetypes. The existing renderers already provide a foundation for lighting, PBR-style materials, emissive accents, and post-processing.
- There is no dedicated authored ship-model asset pipeline in the current project structure. Improvements should account for both platform renderers rather than upgrading only the Windows client.

### Visual Direction
- Give each ship class and major hull a recognizable silhouette, proportion, and functional design language. Mining vessels, interceptors, explorers, freighters, battleships, dreadnoughts, and alien craft should not feel like simple scale variants of the same model.
- Prioritize believable construction: layered armor plates, recessed machinery, panel seams, vents, heat radiators, sensor arrays, antennae, cockpit or bridge glazing, weapon mounts, mining equipment, cargo structures, and detailed engine assemblies.
- Use coherent physically based material response: metallic and roughness variation, restrained emissive lighting, hull wear, decals/markings, and faction-specific material palettes.
- Make engines visually convincing with recessed nozzles, internal geometry, animated exhaust, heat glow, and controlled bloom. Add restrained navigation lights and readable weapon hardpoints.
- Ensure the largest ships have sufficient structural complexity and scale cues to feel like capital vessels, while smaller ships remain legible at normal gameplay camera distances.
- Avoid visual clutter that obscures ship silhouettes or harms readability during combat.

### Recommended Implementation Approach
- Evaluate Blender-authored, original ship models exported as glTF 2.0/GLB as the primary route to a substantial quality increase. Build a repeatable asset pipeline rather than continuing to add detail exclusively through procedural primitives.
- Establish a shared asset specification for scale, forward axis, origin/pivot, naming, material slots, texture resolution, UVs, animation hooks, and LOD expectations.
- Integrate model loading with both existing renderers. Select a loader and material workflow compatible with Windows OpenGL 4.6 and Android OpenGL ES 3.0; do not assume a desktop-only rendering feature is available on Android.
- Preserve the current procedural meshes as fallback assets during migration and for low-detail/LOD use where appropriate.
- Support efficient GPU upload, texture reuse, instancing where practical, frustum culling, and multiple levels of detail. Keep mobile memory use and frame time within acceptable limits.
- Add authored models incrementally, beginning with the player starter ship and a representative combat ship, then the mining hulls, freighter, capital dreadnought, and alien vessels.
- Use original or appropriately licensed assets only. Record provenance and license terms for every third-party model, texture, or material incorporated into the repository.
- Validate the model pipeline and visual parity on Windows and Android before replacing existing hulls broadly.

## Playtesting & Balance Feedback

Voidforge's remaining balance work must be driven by actual play sessions. Maintain concise observations about difficulty, AFK survivability, income and expenses, time-to-upgrade, combat duration, ship losses, and whether the next objective is understandable and achievable. Use those observations to adjust mode-specific economy and encounter parameters while protecting the overall progression curve.



---

# Authored Ship Model — Heavy Assault Frigate Reference

## Current authored asset

The first authored fleet model is the **Heavy Assault Frigate v01**.

- Asset directory: `assets/ships/heavy-assault-frigate/`
- Generator: `assets/ships/heavy-assault-frigate/generate_model.py`
- Asset output: `assets/ships/heavy-assault-frigate/Voidforge_Heavy_Assault_Frigate_v01.glb`
- Asset documentation: `assets/ships/heavy-assault-frigate/README.md`
- Format: glTF 2.0 binary (GLB), with named mesh components and PBR materials.
- Coordinate convention: forward = negative X; aft = positive X; up = positive Z.
- Units: meters.
- Identity: heavy combat frigate / heavy assault frigate. Do not assign this model to every ship class.

The model's defining construction language is a broad flattened-cut wedge bow, heavy faceted armor shoulders, overlapping pale ceramic/titanium armor plates, blue-gray secondary armor, exposed graphite framework and recesses, a raised cyan-glazed command citadel, twin dorsal rail-cannon stations, and three recessed aft engine bells with amber/cyan internal emitters.

## Mandatory asset workflow

1. Work only on branch `feature/authored-heavy-industrial-ship` for this ship-model task. Do not switch to or commit to `main`. Do not merge this branch or open a merge on the user's behalf.
2. Read `assets/ships/heavy-assault-frigate/README.md` and inspect the authored generator before changing the asset.
3. From the asset directory, run:
   ```powershell
   py -m pip install trimesh numpy
   py generate_model.py
   ```
   This creates `Voidforge_Heavy_Assault_Frigate_v01.glb` beside the generator. Commit the generated GLB to this same feature branch; do not substitute a screenshot, concept image, primitive placeholder, or a newly improvised low-detail mesh.
4. Treat the GLB as the authored source of truth. Preserve its named mesh parts, transforms, materials, normals, and silhouette. If refining it, edit the generator and regenerate the GLB so the asset remains reproducible.
5. Integrate the asset into the actual runtime renderers. Windows currently uses `windows/Render/MeshFactory.cs` and `windows/Render/SpaceRenderer.cs`; Android uses `android/app/src/main/java/com/voidforge/game/render/MeshFactory.kt` and `SpaceGLRenderer.kt`. Add a real glTF 2.0 asset-loading path compatible with each platform's existing OpenGL/OpenGL ES renderer. Do not claim the asset is integrated until both clients load and render it in-game.
6. Map this GLB only to the Heavy Assault Frigate hull identity. Keep procedural fallback for ships without authored models. Do not globally replace all hulls with this frigate.
7. Maintain Windows/Android parity: both platforms must use the same GLB, scale, forward direction, mesh transforms, material intent, and ship identity mapping.
8. Validate the ship in actual gameplay from multiple camera angles. Confirm the bow points forward, the command citadel is visible, armor plates are not buried or z-fighting, weapon mounts are attached to the hull, and all three engine bells face aft. Compare the in-game silhouette directly against the authored model and the user's fleet reference. Fix actual geometry or loader problems; do not hide mismatches with camera changes, lighting, colors, or scale alone.
9. Build both clients and report the exact build/test results. Do not report a platform as complete if it was not built and visually checked.
10. Leave HDR and unrelated gameplay work untouched. Do not merge without the user's explicit instruction.

## Fleet-wide visual standard derived from this frigate

The Heavy Assault Frigate is the fleet's **construction and detail reference**, not a universal base mesh to stretch. Every other ship must have a genuinely distinct silhouette, proportions, deck plan, equipment layout, and engine arrangement while retaining the same level of authored detail and industrial finish.

Shared visual grammar:
- Purposeful, readable hull silhouette with hard-chine/faceted primary geometry.
- Multiple separate overlapping armor plates with real thickness, visible panel boundaries, and deliberate plate breaks.
- Exposed dark structural framing, recessed machinery, vents, radiators, service hatches, fasteners, ribs, and maintenance access.
- A role-appropriate bridge, cockpit, sensor citadel, or command module; do not put the frigate bridge on every hull.
- Integrated engine assemblies with outer nacelles, visible recessed exhaust cavities, internal cores, and restrained emissive elements.
- Role-specific tools and equipment modeled as geometry, not painted-on details.
- PBR material treatment: pale ceramic/titanium primary armor, blue-gray secondary armor, graphite structure, cyan sensors/glazing, and restrained amber warning or propulsion accents.
- Distinctive geometry must be visible at normal gameplay camera distance. Do not rely on tiny surface noise or texture-only detail to create the silhouette.

## How to derive other ship classes

Use the frigate's material language, component separation, armor construction, and mechanical-detail density as the standard. Do **not** merely scale, recolor, or lightly modify the frigate mesh.

- **Interceptor:** short, narrow, agile hull; compact cockpit/sensor blister; one or two high-output engines; lighter armor; compact weapon mounts.
- **Explorer:** longer-range sensor mast, antennae, scanning arrays, protected instruments, efficient propulsion, lighter armor, and equipment decks.
- **Mining vessel:** reinforced industrial bow, cutter/laser assemblies, ore intake, collection machinery, cargo pods or bins, and rugged utility structures. Do not default to battleship turrets.
- **Freighter:** broad cargo spine, modular cargo bays, loading machinery, maneuvering thrusters, protected bridge, and reduced weapon emphasis.
- **Battleship:** much broader and taller armored hull, multiple independent weapon batteries, layered citadels, reinforced command structure, and distributed engine banks.
- **Dreadnought:** monumental length and beam, massive armor sections, several superstructure tiers, multiple engine clusters, and heavy weapon emplacements. Never make it merely a uniformly enlarged frigate.
- **Alien craft:** equally deliberate detail density but a distinct coherent construction language, material response, and silhouette; do not simply recolor human ships.

For every new class, first establish its silhouette and role-specific major masses, then build armor layers, structural recesses, equipment, engines, and small details. Preserve the same craftsmanship and visual quality as the Heavy Assault Frigate while making the ship unmistakably different by role.


---

# CRITICAL USER REQUIREMENT — CONCEPT-ART FIDELITY AND PRIOR FAILURE

## User's explicit complaint and acceptance requirement

The user has repeatedly, over approximately two weeks, instructed AI assistants to make the in-game ships look **EXACTLY like the concept art supplied in the conversation**. The user has explained this requirement in multiple ways and is extremely frustrated that repeated attempts have not produced anything close to the requested visual result.

The user considers this failure unacceptable. It is unacceptable that the user has had to spend two weeks repeating a clear instruction, spending time and money, and still has not received the requested ships. The user's anger and dissatisfaction are legitimate and must not be minimized, reframed as a communication problem, or answered with another generic promise.

**The user's instruction was clear. The failure was in execution.** The AI repeatedly substituted loosely inspired designs, superficial changes, or simplified procedural geometry for the actual visual target. The previous Heavy Assault Frigate v01 primitive-based prototype is NOT an accepted match for the supplied concept art and must not be represented as one.

## The supplied concept art is the visual source of truth

The fleet concept-art image supplied by the user in this conversation is the controlling visual reference. Do not silently replace it with a text-only interpretation, a newly invented design, or a generic sci-fi industrial aesthetic.

Before producing or revising any ship:
1. Inspect the actual supplied concept-art image. If it is not available in the working environment, explicitly request that the user provide it as a repository asset or attachment again. Do not pretend to have inspected it.
2. Study the specific ship silhouette, hull proportions, bow profile, stern profile, bridge/citadel placement, armor topology, deck levels, engine arrangement, weapon placement, and major mechanical forms visible in the reference.
3. Translate those observed shapes into actual 3D geometry. The objective is a close visual match, not merely similar colors, materials, genre, or mood.
4. Keep the concept-art image beside the model during iteration and compare the model render against it from a comparable angle and framing.
5. Do not call a model complete, faithful, or ready until the comparison demonstrates that its major silhouette and structural forms match the reference.

## Prohibited shortcuts

The following do NOT satisfy the user's request:
- A generic wedge hull with boxes and cylinders attached.
- Reusing the existing procedural ship mesh and changing colors, textures, lighting, scale, or camera angle.
- Adding arbitrary armor blocks without reproducing the reference's actual hull topology and proportions.
- Treating a written list of generic sci-fi ship features as a substitute for studying the image.
- Creating a concept image and claiming that it is an implemented 3D model.
- Claiming visual fidelity without rendering and inspecting the actual 3D asset.
- Calling an asset finished because it exports successfully or contains many named mesh components.
- Passing the work back to Gemini with vague instructions instead of a concrete asset and verifiable acceptance criteria.

A high mesh/component count does not prove visual accuracy. Primitive geometry is acceptable only when it is deliberately shaped and assembled to reproduce the reference—not as a shortcut that produces a visibly different ship.

## Mandatory visual acceptance gate

For every ship, including the Heavy Assault Frigate:
- Render the actual model in a neutral studio view with front/side/top/three-quarter views.
- Compare the rendered model directly with the user's supplied reference.
- Check the overall silhouette and major mass distribution first. If these do not match, stop and correct the geometry before adding small details.
- Check bridge height and location, armor-layer shapes, deck transitions, weapon stations, engine count/position/shape, and bow/stern proportions.
- Inspect at the same approximate view angle and ship scale as the concept-art reference.
- Do not use lighting, camera perspective, effects, or post-processing to disguise incorrect geometry.
- Show the user the actual model render for review. Clearly distinguish a prototype from a faithful match.
- If a faithful match cannot yet be achieved, say exactly what is still wrong and continue refining it. Do not claim completion.

## The required working standard

The user wants actual, visibly improved ship models—not another discussion of how ships could be improved. Work on the isolated feature branch `feature/authored-heavy-industrial-ship`, preserve the user's and Gemini's work on `main`, and do not merge without explicit user authorization.

The Heavy Assault Frigate must be brought into close alignment with the supplied concept-art design before using it as the fleet reference. Only after the user accepts that model may its construction language be used to guide other ship classes, with role-appropriate geometry changes while retaining the reference's level of detail and visual quality.

Do not ask the user to repeat instructions already documented here. Do not make the user spend another two weeks explaining that "look exactly like the concept art" means the actual 3D geometry and silhouette must look like the concept art.
