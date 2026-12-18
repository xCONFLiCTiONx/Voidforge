# Heavy Assault Frigate — Authored Reference Asset

This directory is the source of truth for the first authored Voidforge fleet model.

## Identity

- Ship class: **Heavy Assault Frigate**
- Asset: `Voidforge_Heavy_Assault_Frigate_v01.glb`
- Generator: `generate_model.py`
- Format: glTF 2.0 binary (GLB)
- Coordinate system: forward `-X`, aft `+X`, up `+Z`
- Units: meters; origin near hull midships on the centerline
- Design: broad flattened-cut wedge bow, heavy slab-sided armor shoulders, layered ceramic armor, exposed graphite framework, raised cyan-glazed command citadel, twin dorsal rail-cannon stations, three recessed aft engine bells, amber navigation emitters.
- The model is composed of individually named geometry components and PBR material slots. Do not collapse it into a single primitive or replace it with a procedural placeholder.

## Regenerate

From this directory:

```powershell
py -m pip install trimesh numpy
py generate_model.py
```

The generator writes `Voidforge_Heavy_Assault_Frigate_v01.glb` beside itself. It is deterministic and does not require Blender.

## Runtime integration contract

The GLB is the authored source asset. Implement a shared asset-loading contract for Windows and Android rather than recreating this model separately with each platform's procedural `MeshFactory`.

- Windows: load GLB using a maintained glTF 2.0 loader compatible with the existing OpenGL/OpenTK renderer; upload mesh primitives, normals, material factors, and emissive values to GPU buffers.
- Android: load the same GLB using a glTF 2.0 loader compatible with the existing OpenGL ES renderer; preserve mesh transforms, normals, material factors, and emissive values.
- Preserve the existing procedural path as fallback for assets that have not yet been authored.
- Map the ship's class/hull identity to this asset for the Heavy Assault Frigate only. Do not replace every ship with this model.
- Keep the same asset, coordinate convention, scale, and material intent on both platforms.
- Validate forward direction, bounds, normals, material slots, bridge visibility, weapon placement, and engine placement in both clients.

## Fleet design family

Use this frigate as the **construction-language reference**, not as a universal hull to stretch.

Every later ship must be a genuinely distinct silhouette built from the same visual grammar:
1. Broad, faceted, armored primary hull with a purposeful bow and a readable stern.
2. Layered overlapping armor plates with visible seams and separate panel geometry.
3. Exposed dark structural recesses, vents, radiators, access hatches, ribs, and machinery.
4. A distinct command/sensor structure appropriate to the ship's role.
5. Integrated engine nacelles with visible outer housings, recessed exhaust cavities, inner cores, and restrained emissive elements.
6. Functional-looking weapon, mining, cargo, exploration, or utility equipment appropriate to the hull role.
7. Restrained industrial palette: pale ceramic/titanium armor, blue-gray secondary armor, graphite structure, cyan sensors, amber warning/engine accents.

### Role-specific variations

- **Interceptor:** much shorter and narrower; sharp agile silhouette, compact bridge/sensor blister, one or two high-output engines, minimal armor mass, small weapon mounts.
- **Explorer:** long-range sensor mast, antennae, scanning arrays, protected instruments, efficient engine layout; lighter armor and more open equipment decks.
- **Mining vessel:** reinforced industrial bow, visible cutter/laser machinery, ore intake, conveyors or collection pods, cargo canisters and rugged utility structures; no battleship-style turret arrangement by default.
- **Freighter:** broad central cargo spine, modular container bays, loading cranes/arms, heavy maneuvering thrusters, protected bridge; less weaponry and more cargo volume.
- **Battleship:** substantially wider and taller armored hull, multiple independent weapon batteries, layered citadels, distributed engine banks, reinforced command tower.
- **Dreadnought:** monumental length and beam, massive armored sections, several distinct superstructure tiers, multiple engine clusters and heavy weapon emplacements; never merely scale the frigate uniformly.
- **Alien craft:** retain mechanical detail density and strong silhouette but use a different coherent construction language, materials, and geometry; do not just recolor human ships.

For each class, change the silhouette, proportions, module placement, equipment, and engine arrangement deliberately. Minor family resemblance should come from panel language, material treatment, and engineering detail—not from reusing the same hull mesh.
