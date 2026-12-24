"""
Voidforge Blender 5.3 Procedural 3D Asset Pipeline
Generates studio-grade 3D meshes for:
  - 14 Ship hulls (ship_0 .. ship_13)
  - 8 High-detail crystalline ore asteroids (asteroid_0 .. asteroid_7)
  - Station exterior (citadel, citadel_ring)
  - Station interior dockyard hangar (dockyard_hangar)
  - Stargate (stargate)

Exports compact binary .vfmesh files (VFM1 header + float32[N*9]: pos3, norm3, uv2, matId1)
directly to both Windows (windows/Assets/Models) and Android (android/app/src/main/assets/models),
and saves a master .blend scene (assets-src/blender/voidforge_assets.blend) for inspection in Blender.

Run headless:
  "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe" --background --python E:\Voidforge\assets-src\blender\generate_voidforge_assets.py
"""

import bpy
import bmesh
import math
import os
import random
import struct
from mathutils import Vector, Matrix, Euler

ROOT_DIR = r"E:\Voidforge"
WIN_OUT = os.path.join(ROOT_DIR, "windows", "Assets", "Models")
AND_OUT = os.path.join(ROOT_DIR, "android", "app", "src", "main", "assets", "models")
BLEND_OUT = os.path.join(ROOT_DIR, "assets-src", "blender", "voidforge_assets.blend")

os.makedirs(WIN_OUT, exist_ok=True)
os.makedirs(AND_OUT, exist_ok=True)
os.makedirs(os.path.dirname(BLEND_OUT), exist_ok=True)

# Material IDs matching Voidforge shaders:
# 0 = primary hull / rock
# 1 = dark armor / trim / structural ribs
# 2 = emissive accent / windows / hangar lights
# 3 = engine glow / plasma / thruster core
# 4 = crystalline ore vein
MAT_PRIMARY = 0
MAT_DARK    = 1
MAT_EMISSIVE = 2
MAT_ENGINE  = 3
MAT_ORE     = 4


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def create_materials():
    specs = [
        ("VF_Primary",  (0.48, 0.52, 0.58, 1.0), 0.80, 0.30, (0.0, 0.0, 0.0), 0.0),
        ("VF_DarkTrim", (0.14, 0.15, 0.18, 1.0), 0.85, 0.42, (0.0, 0.0, 0.0), 0.0),
        ("VF_Emissive", (0.96, 0.55, 0.16, 1.0), 0.20, 0.15, (0.96, 0.55, 0.16), 3.5),
        ("VF_Engine",   (0.22, 0.78, 1.00, 1.0), 0.10, 0.10, (0.22, 0.78, 1.00), 6.0),
        ("VF_OreVein",  (0.95, 0.65, 0.18, 1.0), 0.35, 0.18, (0.95, 0.65, 0.18), 2.2),
    ]
    mats = []
    for name, color, metallic, rough, em_col, em_str in specs:
        m = bpy.data.materials.new(name=name)
        m.use_nodes = True
        bsdf = m.node_tree.nodes.get("Principled BSDF")
        if bsdf:
            bsdf.inputs["Base Color"].default_value = color
            bsdf.inputs["Metallic"].default_value = metallic
            bsdf.inputs["Roughness"].default_value = rough
            if "Emission Color" in bsdf.inputs:
                bsdf.inputs["Emission Color"].default_value = (*em_col, 1.0)
                bsdf.inputs["Emission Strength"].default_value = em_str
        mats.append(m)
    return mats


def ensure_collection(name):
    col = bpy.data.collections.get(name)
    if col is None:
        col = bpy.data.collections.new(name)
        bpy.context.scene.collection.children.link(col)
    return col


def bm_add_box(bm, center, size, rot=(0.0, 0.0, 0.0), mat=0, bevel=0.0, bevel_segs=1):
    """Add a box in Voidforge Y-up coordinates (x, y, z) -> converted on export."""
    sub = bmesh.new()
    bmesh.ops.create_cube(sub, size=1.0)
    scale_m = Matrix.Diagonal((size[0], size[1], size[2], 1.0))
    bmesh.ops.transform(sub, matrix=scale_m, verts=sub.verts)
    if bevel > 0.0:
        bmesh.ops.bevel(
            sub,
            geom=list(sub.edges),
            offset=bevel,
            offset_type='OFFSET',
            segments=bevel_segs,
            profile=0.5,
            affect='EDGES',
        )
    rot_m = Euler(rot, 'XYZ').to_matrix().to_4x4()
    trans_m = Matrix.Translation(Vector(center))
    bmesh.ops.transform(sub, matrix=trans_m @ rot_m, verts=sub.verts)
    for f in sub.faces:
        f.material_index = mat
    merge_bmesh(bm, sub)
    sub.free()


def bm_add_cylinder(bm, center, radius1, radius2, depth, segs=16, rot=(0.0, 0.0, 0.0), mat=0, cap=True):
    sub = bmesh.new()
    bmesh.ops.create_cone(
        sub,
        cap_ends=cap,
        cap_tris=False,
        segments=segs,
        radius1=radius1,
        radius2=radius2,
        depth=depth,
    )
    rot_m = Euler(rot, 'XYZ').to_matrix().to_4x4()
    trans_m = Matrix.Translation(Vector(center))
    bmesh.ops.transform(sub, matrix=trans_m @ rot_m, verts=sub.verts)
    for f in sub.faces:
        f.material_index = mat
        f.smooth = True
    merge_bmesh(bm, sub)
    sub.free()


def bm_add_sphere(bm, center, radii, segs=16, rings=10, mat=0):
    sub = bmesh.new()
    bmesh.ops.create_uvsphere(sub, u_segments=segs, v_segments=rings, radius=1.0)
    scale_m = Matrix.Diagonal((radii[0], radii[1], radii[2], 1.0))
    trans_m = Matrix.Translation(Vector(center))
    bmesh.ops.transform(sub, matrix=trans_m @ scale_m, verts=sub.verts)
    for f in sub.faces:
        f.material_index = mat
        f.smooth = True
    merge_bmesh(bm, sub)
    sub.free()


def bm_add_torus(bm, center, major_r, minor_r, major_segs=48, minor_segs=12, axis='Y', mat=0):
    """Build a torus centered at `center` with ring lying in XZ (axis='Y') or XY (axis='Z')."""
    sub = bmesh.new()
    rings = []
    for i in range(major_segs):
        theta = (i / major_segs) * math.tau
        ct, st = math.cos(theta), math.sin(theta)
        ring = []
        for j in range(minor_segs):
            phi = (j / minor_segs) * math.tau
            cp, sp = math.cos(phi), math.sin(phi)
            r = major_r + minor_r * cp
            if axis == 'Y':
                p = Vector((r * ct, minor_r * sp, r * st))
            else:
                p = Vector((r * ct, r * st, minor_r * sp))
            ring.append(sub.verts.new(p + Vector(center)))
        rings.append(ring)
    for i in range(major_segs):
        ni = (i + 1) % major_segs
        for j in range(minor_segs):
            nj = (j + 1) % minor_segs
            f = sub.faces.new((rings[i][j], rings[ni][j], rings[ni][nj], rings[i][nj]))
            f.material_index = mat
            f.smooth = True
    merge_bmesh(bm, sub)
    sub.free()


def bm_add_loft(bm, stations, segs=20, mat=0, cap_tail=True, cap_nose=True, cap_mat=1):
    """
    Loft a smooth superellipse hull along Z.
    stations: list of (z, rx, ry, y_off, chine)
    """
    sub = bmesh.new()
    rings = []
    for (z, rx, ry, y_off, chine) in stations:
        ring = []
        for j in range(segs):
            a = (j / segs) * math.tau
            c, s = math.cos(a), math.sin(a)
            sx = math.copysign(abs(c) ** chine, c)
            sy = math.copysign(abs(s) ** chine, s)
            ring.append(sub.verts.new(Vector((sx * rx, y_off + sy * ry, z))))
        rings.append(ring)

    for i in range(len(rings) - 1):
        for j in range(segs):
            nj = (j + 1) % segs
            f = sub.faces.new((rings[i][j], rings[i][nj], rings[i + 1][nj], rings[i + 1][j]))
            f.material_index = mat
            f.smooth = True

    if cap_tail:
        st0 = stations[0]
        c0 = sub.verts.new(Vector((0.0, st0[3], st0[0] - 0.02)))
        for j in range(segs):
            nj = (j + 1) % segs
            f = sub.faces.new((c0, rings[0][nj], rings[0][j]))
            f.material_index = cap_mat
    if cap_nose:
        stl = stations[-1]
        cl = sub.verts.new(Vector((0.0, stl[3], stl[0] + 0.04)))
        for j in range(segs):
            nj = (j + 1) % segs
            f = sub.faces.new((cl, rings[-1][j], rings[-1][nj]))
            f.material_index = mat

    merge_bmesh(bm, sub)
    sub.free()


def bm_add_wing(bm, side, root_x, tip_x, root_zf, root_zb, tip_zf, tip_zb, root_y, tip_y, thick=0.10, mat=0):
    """Add a swept, tapered, beveled wing on +X (side=+1) or -X (side=-1)."""
    sub = bmesh.new()
    rx, tx = side * root_x, side * tip_x
    ht = thick * 0.5
    ht_tip = thick * 0.25
    v0 = sub.verts.new(Vector((rx, root_y + ht, root_zf)))
    v1 = sub.verts.new(Vector((tx, tip_y + ht_tip, tip_zf)))
    v2 = sub.verts.new(Vector((tx, tip_y + ht_tip, tip_zb)))
    v3 = sub.verts.new(Vector((rx, root_y + ht, root_zb)))
    v4 = sub.verts.new(Vector((rx, root_y - ht, root_zf)))
    v5 = sub.verts.new(Vector((tx, tip_y - ht_tip, tip_zf)))
    v6 = sub.verts.new(Vector((tx, tip_y - ht_tip, tip_zb)))
    v7 = sub.verts.new(Vector((rx, root_y - ht, root_zb)))

    if side > 0:
        faces = [
            (v0, v1, v2, v3), (v7, v6, v5, v4),
            (v0, v4, v5, v1), (v1, v5, v6, v2),
            (v2, v6, v7, v3), (v3, v7, v4, v0),
        ]
    else:
        faces = [
            (v3, v2, v1, v0), (v4, v5, v6, v7),
            (v1, v5, v4, v0), (v2, v6, v5, v1),
            (v3, v7, v6, v2), (v0, v4, v7, v3),
        ]
    for verts in faces:
        f = sub.faces.new(verts)
        f.material_index = mat
    bmesh.ops.recalc_face_normals(sub, faces=sub.faces)
    merge_bmesh(bm, sub)
    sub.free()


def bm_add_engine_pod(bm, x, y, z, radius=0.22, length=0.85, mat_shell=MAT_DARK):
    """Detailed engine nacelle with armored shroud and glowing thruster core."""
    # Outer shroud along Z (rotate X by 90 deg because Blender cone is Z-aligned -> wait: cone is already Z-aligned!)
    bm_add_cylinder(bm, (x, y, z), radius * 0.92, radius * 1.05, length, segs=16, rot=(0, 0, 0), mat=mat_shell)
    # Recessed inner nozzle ring
    bm_add_cylinder(bm, (x, y, z - length * 0.48), radius * 0.78, radius * 0.88, length * 0.18, segs=16, rot=(0, 0, 0), mat=MAT_PRIMARY)
    # Glowing engine core at rear (-Z)
    bm_add_cylinder(bm, (x, y, z - length * 0.52), radius * 0.66, radius * 0.66, 0.08, segs=16, rot=(0, 0, 0), mat=MAT_ENGINE)


def check_all_parts_connected(name, part_boxes):
    """Verify via AABB intersection graph that every part of a ship is physically connected to the hull."""
    n = len(part_boxes)
    if n <= 1:
        return
    # Build adjacency list where two parts touch/overlap (with -0.02 margin requiring real solid overlap!)
    adj = [[] for _ in range(n)]
    for i in range(n):
        a_min, a_max = part_boxes[i]
        for j in range(i + 1, n):
            b_min, b_max = part_boxes[j]
            if (a_min.x <= b_max.x - 0.01 and a_max.x >= b_min.x + 0.01 and
                a_min.y <= b_max.y - 0.01 and a_max.y >= b_min.y + 0.01 and
                a_min.z <= b_max.z - 0.01 and a_max.z >= b_min.z + 0.01):
                adj[i].append(j)
                adj[j].append(i)
    visited = set()
    stack = [0]
    while stack:
        cur = stack.pop()
        if cur in visited:
            continue
        visited.add(cur)
        for nxt in adj[cur]:
            if nxt not in visited:
                stack.append(nxt)
    if len(visited) != n:
        detached = [i for i in range(n) if i not in visited]
        raise RuntimeError(f"DETACHED PARTS DETECTED in {name}: part indices {detached} are not solidly fused to the hull!")


_ACTIVE_PART_BOXES = None


def merge_bmesh(dst, src):
    if _ACTIVE_PART_BOXES is not None and len(src.verts) > 0:
        xs = [v.co.x for v in src.verts]
        ys = [v.co.y for v in src.verts]
        zs = [v.co.z for v in src.verts]
        _ACTIVE_PART_BOXES.append((Vector((min(xs), min(ys), min(zs))), Vector((max(xs), max(ys), max(zs)))))
    vert_map = {}
    for v in src.verts:
        vert_map[v.index] = dst.verts.new(v.co)
    dst.verts.ensure_lookup_table()
    for f in src.faces:
        try:
            nf = dst.faces.new([vert_map[v.index] for v in f.verts])
            nf.material_index = f.material_index
            nf.smooth = f.smooth
        except ValueError:
            pass


def finalize_and_export(name, bm, mats, col, display_offset=(0, 0, 0)):
    """
    Convert bmesh (in Voidforge Y-up space) to a Blender Mesh, compute normals/UVs,
    export binary .vfmesh to Windows and Android, and place in the .blend scene.
    """
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bmesh.ops.triangulate(bm, faces=bm.faces)

    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()

    for m in mats:
        mesh.materials.append(m)

    # Compute triplanar-friendly box UVs and extract interleaved 9-float vertices
    mesh.calc_loop_triangles()
    verts = mesh.vertices
    polys = mesh.polygons

    # Build vertex array: pos(3), normal(3), uv(2), matId(1)
    floats = []
    for tri in mesh.loop_triangles:
        poly = polys[tri.polygon_index]
        mat_id = float(poly.material_index)
        use_smooth = poly.use_smooth
        fn = poly.normal
        # Triplanar projection axis
        ax, ay, az = abs(fn.x), abs(fn.y), abs(fn.z)
        for v_idx in tri.vertices:
            v = verts[v_idx]
            p = v.co
            n = v.normal if use_smooth else fn
            if ay >= ax and ay >= az:
                u, w = p.x * 0.35, p.z * 0.35
            elif ax >= ay and ax >= az:
                u, w = p.z * 0.35, p.y * 0.35
            else:
                u, w = p.x * 0.35, p.y * 0.35
            floats.extend((p.x, p.y, p.z, n.x, n.y, n.z, u, w, mat_id))

    vert_count = len(floats) // 9
    header = struct.pack("<4sI", b"VFM1", vert_count)
    body = struct.pack(f"<{len(floats)}f", *floats)
    payload = header + body

    for out_dir in (WIN_OUT, AND_OUT):
        out_path = os.path.join(out_dir, f"{name}.vfmesh")
        with open(out_path, "wb") as fp:
            fp.write(payload)

    obj = bpy.data.objects.new(name, mesh)
    # Place in .blend scene (convert Y-up to Blender Z-up for nice viewport preview)
    obj.rotation_euler = (math.radians(90), 0, 0)
    obj.location = display_offset
    col.objects.link(obj)
    print(f"Exported {name}.vfmesh ({vert_count} verts, {len(payload) // 1024} KB)")
    return obj


# ==============================================================================
# 1. SHIPS (0..13) — High-detail mechanical warships, mining rigs & dark NPCs
# ==============================================================================

def bm_add_turret(bm, x, y, z, scale=1.0, barrels=2):
    """Add a detailed armored gun turret solidly embedded into the hull at y."""
    # Deeply embedded pedestal collar so it never floats
    bm_add_cylinder(bm, (x, y - 0.04 * scale, z), 0.16 * scale, 0.13 * scale, 0.18 * scale, segs=12, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_box(bm, (x, y + 0.05 * scale, z), (0.18 * scale, 0.11 * scale, 0.22 * scale), mat=MAT_PRIMARY, bevel=0.015 * scale)
    if barrels == 2:
        for s in (-0.045 * scale, 0.045 * scale):
            bm_add_cylinder(bm, (x + s, y + 0.06 * scale, z + 0.20 * scale), 0.020 * scale, 0.015 * scale, 0.34 * scale, segs=8, mat=MAT_DARK)
    else:
        bm_add_cylinder(bm, (x, y + 0.06 * scale, z + 0.22 * scale), 0.026 * scale, 0.018 * scale, 0.38 * scale, segs=8, mat=MAT_DARK)


def bm_add_sensor_mast(bm, x, y, z, height=0.45):
    """Add a dorsal comms/sensor antenna mast solidly anchored into the hull at y."""
    bm_add_box(bm, (x, y + height * 0.40, z), (0.04, height + 0.16, 0.09), rot=(-0.18, 0, 0), mat=MAT_DARK)
    bm_add_sphere(bm, (x, y + height * 0.88, z - height * 0.08), (0.045, 0.045, 0.045), segs=8, rings=6, mat=MAT_EMISSIVE)


def build_ship_0_corvette():
    """Drifter Mk I — solid, single-body twin-boom utility corvette."""
    bm = bmesh.new()
    bm_add_loft(bm, [
        (-1.50, 0.44, 0.28, 0.0, 0.88),
        (-0.80, 0.62, 0.38, 0.02, 0.82),
        ( 0.20, 0.54, 0.32, 0.00, 0.80),
        ( 1.25, 0.26, 0.18, -0.04, 0.76),
        ( 1.85, 0.07, 0.07, -0.06, 0.92),
    ], segs=24, mat=MAT_PRIMARY)
    # Solidly embedded dorsal armor spine, canopy, turret, and sensor mast
    bm_add_box(bm, (0, 0.24, -0.35), (0.42, 0.24, 1.48), mat=MAT_DARK, bevel=0.04)
    bm_add_box(bm, (0, 0.34, -0.65), (0.26, 0.10, 0.75), mat=MAT_PRIMARY, bevel=0.02)
    bm_add_sphere(bm, (0, 0.22, 0.58), (0.25, 0.18, 0.50), segs=18, rings=12, mat=MAT_EMISSIVE)
    bm_add_box(bm, (0, 0.34, 0.48), (0.04, 0.10, 0.42), mat=MAT_DARK)
    bm_add_turret(bm, 0, 0.36, -0.25, scale=0.85, barrels=2)
    bm_add_sensor_mast(bm, 0, 0.32, -1.00, height=0.38)
    for s in (-1, 1):
        # Wing root embedded deep inside fuselage (root_x = 0.15)
        bm_add_wing(bm, s, 0.15, 1.62, 0.35, -1.15, -0.38, -1.32, 0.0, -0.06, thick=0.16, mat=MAT_PRIMARY)
        # Wing-mounted boom & gun barrel solidly embedded in wing
        bm_add_box(bm, (s * 0.92, -0.02, -0.20), (0.20, 0.18, 1.55), mat=MAT_DARK, bevel=0.03)
        bm_add_cylinder(bm, (s * 0.92, -0.02, 0.72), 0.065, 0.045, 0.46, segs=10, mat=MAT_PRIMARY)
        bm_add_box(bm, (s * 1.54, -0.06, -0.84), (0.10, 0.34, 0.78), mat=MAT_DARK, bevel=0.015)
        bm_add_box(bm, (s * 1.57, -0.06, -0.84), (0.06, 0.07, 0.56), mat=MAT_EMISSIVE)
        bm_add_box(bm, (s * 0.92, 0.07, 0.20), (0.07, 0.06, 0.65), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.36, 0.0, -1.38, radius=0.23, length=0.72)
    return bm


def build_ship_1_mining_frigate():
    """Prospector / Harvester Mk II — heavy industrial twin-prong mining frigate."""
    bm = bmesh.new()
    bm_add_box(bm, (0, 0.0, -0.40), (1.16, 0.72, 1.92), mat=MAT_PRIMARY, bevel=0.08, bevel_segs=2)
    bm_add_box(bm, (0, 0.44, -0.58), (0.78, 0.28, 1.32), mat=MAT_DARK, bevel=0.05)
    # Armored ore hopper ribs on dorsal deck
    for z_r in (-1.05, -0.70, -0.35):
        bm_add_box(bm, (0, 0.60, z_r), (0.64, 0.08, 0.14), mat=MAT_PRIMARY, bevel=0.02)
    # Forward industrial bridge
    bm_add_box(bm, (0, 0.42, 0.38), (0.60, 0.28, 0.58), mat=MAT_DARK, bevel=0.04)
    bm_add_box(bm, (0, 0.46, 0.65), (0.48, 0.14, 0.12), mat=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, 0.22, 0.56, 0.22, height=0.36)
    for s in (-1, 1):
        # Twin articulated mining booms with glowing cutter rings
        bm_add_box(bm, (s * 0.64, -0.05, 1.18), (0.32, 0.36, 1.72), mat=MAT_PRIMARY, bevel=0.05)
        bm_add_box(bm, (s * 0.64, 0.18, 1.18), (0.22, 0.10, 1.48), mat=MAT_DARK, bevel=0.02)
        bm_add_box(bm, (s * 0.64, -0.05, 1.75), (0.36, 0.38, 0.12), mat=MAT_DARK, bevel=0.02)
        bm_add_cylinder(bm, (s * 0.64, -0.05, 2.08), 0.12, 0.07, 0.32, segs=12, mat=MAT_EMISSIVE)
        # Side pressurized ore canisters + hazard light strips
        bm_add_cylinder(bm, (s * 0.84, -0.06, -0.35), 0.28, 0.28, 1.42, segs=16, mat=MAT_DARK)
        bm_add_box(bm, (s * 1.02, 0.06, -0.35), (0.06, 0.08, 1.12), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.50, 0.0, -1.48, radius=0.28, length=0.78)
    return bm


def build_ship_2_mining_barge():
    """Excavator / Vanguard / Sovereign Bore — heavy catamaran industrial mining platform."""
    bm = bmesh.new()
    bm_add_box(bm, (0, 0.15, -0.55), (1.40, 0.88, 2.60), mat=MAT_PRIMARY, bevel=0.10, bevel_segs=2)
    bm_add_box(bm, (0, 0.74, -0.92), (0.96, 0.44, 1.15), mat=MAT_DARK, bevel=0.06)
    bm_add_box(bm, (0, 0.78, -0.32), (0.80, 0.16, 0.12), mat=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, -0.32, 0.96, -1.10, height=0.52)
    bm_add_sensor_mast(bm,  0.32, 0.96, -1.10, height=0.40)
    # Central dorsal ore processing drum
    bm_add_cylinder(bm, (0, 0.55, 0.35), 0.42, 0.42, 1.15, segs=16, mat=MAT_DARK)
    for s in (-1, 1):
        bm_add_box(bm, (s * 1.22, 0.0, 0.15), (0.68, 0.76, 3.75), mat=MAT_PRIMARY, bevel=0.08)
        bm_add_box(bm, (s * 1.22, 0.44, 0.25), (0.48, 0.18, 3.05), mat=MAT_DARK, bevel=0.03)
        for z_b in (-0.9, 0.2, 1.25):
            bm_add_box(bm, (s * 0.72, 0.0, z_b), (0.64, 0.24, 0.26), mat=MAT_DARK, bevel=0.02)
        # Heavy strip-miner plasma bore heads
        bm_add_cylinder(bm, (s * 1.22, 0.0, 2.20), 0.24, 0.13, 0.55, segs=16, mat=MAT_DARK)
        bm_add_cylinder(bm, (s * 1.22, 0.0, 2.50), 0.13, 0.08, 0.22, segs=12, mat=MAT_EMISSIVE)
        # Dual outer ore silos + glowing level gauges solidly embedded
        bm_add_cylinder(bm, (s * 1.54, 0.0, -0.45), 0.32, 0.32, 1.95, segs=16, mat=MAT_DARK)
        bm_add_box(bm, (s * 1.54, 0.28, -0.45), (0.09, 0.08, 1.55), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.94, 0.0, -1.96, radius=0.36, length=0.90)
    bm_add_engine_pod(bm, 0.0, 0.05, -2.00, radius=0.40, length=0.95)
    return bm


def build_ship_3_combat_frigate():
    """Viper / Talon — razor-sharp delta-wing combat interceptor/destroyer."""
    bm = bmesh.new()
    bm_add_loft(bm, [
        (-1.65, 0.50, 0.28, 0.0, 0.78),
        (-0.70, 0.66, 0.38, 0.02, 0.74),
        ( 0.48, 0.44, 0.26, -0.02, 0.70),
        ( 1.60, 0.16, 0.12, -0.06, 0.68),
        ( 2.25, 0.04, 0.04, -0.08, 0.90),
    ], segs=24, mat=MAT_PRIMARY)
    bm_add_sphere(bm, (0, 0.28, 0.55), (0.22, 0.15, 0.50), segs=18, rings=12, mat=MAT_EMISSIVE)
    bm_add_box(bm, (0, 0.46, -0.88), (0.08, 0.46, 1.22), rot=(0.24, 0, 0), mat=MAT_DARK, bevel=0.015)
    bm_add_turret(bm, 0, 0.36, -0.15, scale=0.95, barrels=2)
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.15, 1.98, 0.22, -1.18, -0.68, -1.62, 0.0, -0.15, thick=0.14, mat=MAT_PRIMARY)
        # Canted wingtip stabilizers + twin heavy railgun pods
        bm_add_box(bm, (s * 1.94, -0.06, -1.18), (0.06, 0.34, 0.78), rot=(0, 0, s * -0.30), mat=MAT_DARK, bevel=0.015)
        bm_add_cylinder(bm, (s * 0.85, -0.06, 0.40), 0.12, 0.08, 1.78, segs=12, mat=MAT_DARK)
        bm_add_box(bm, (s * 1.22, 0.04, -0.78), (0.55, 0.05, 0.08), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.38, 0.0, -1.68, radius=0.24, length=0.78)
    return bm


def build_ship_4_cruiser():
    """Corsair / Bastion — armored wedge warship with bridge tower & turrets."""
    bm = bmesh.new()
    bm_add_loft(bm, [
        (-2.30, 0.95, 0.52, 0.0, 0.74),
        (-1.10, 1.22, 0.64, 0.02, 0.70),
        ( 0.45, 0.98, 0.52, -0.02, 0.68),
        ( 1.80, 0.54, 0.32, -0.06, 0.66),
        ( 2.75, 0.14, 0.12, -0.10, 0.78),
    ], segs=24, mat=MAT_PRIMARY)
    bm_add_box(bm, (0, 0.54, -0.55), (0.98, 0.34, 2.35), mat=MAT_DARK, bevel=0.06)
    bm_add_box(bm, (0, 0.86, -1.18), (0.62, 0.38, 0.88), mat=MAT_PRIMARY, bevel=0.05)
    bm_add_box(bm, (0, 0.92, -0.72), (0.50, 0.11, 0.08), mat=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, 0, 1.06, -1.32, height=0.55)
    # Twin dorsal railgun turrets
    bm_add_turret(bm, 0, 0.72, 0.35, scale=1.25, barrels=2)
    bm_add_turret(bm, 0, 0.56, 1.25, scale=1.10, barrels=2)
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.25, 2.32, 0.38, -1.60, -0.78, -2.02, 0.02, -0.10, thick=0.22, mat=MAT_PRIMARY)
        bm_add_box(bm, (s * 1.15, 0.16, 0.48), (0.36, 0.24, 1.65), mat=MAT_DARK, bevel=0.04)
        bm_add_box(bm, (s * 1.15, 0.29, 0.48), (0.09, 0.04, 1.32), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.58, 0.0, -2.35, radius=0.32, length=0.92)
    bm_add_engine_pod(bm, 0.0, -0.04, -2.42, radius=0.36, length=0.96)
    return bm


def build_ship_5_battleship():
    """Colossus — monumental flagship battleship with triple heavy turrets."""
    bm = bmesh.new()
    bm_add_loft(bm, [
        (-3.15, 1.32, 0.74, 0.0, 0.72),
        (-1.60, 1.68, 0.90, 0.04, 0.68),
        ( 0.45, 1.48, 0.78, 0.00, 0.66),
        ( 2.15, 0.90, 0.52, -0.06, 0.66),
        ( 3.45, 0.24, 0.20, -0.12, 0.75),
    ], segs=26, mat=MAT_PRIMARY)
    bm_add_box(bm, (0, 0.80, -0.88), (1.40, 0.50, 3.20), mat=MAT_DARK, bevel=0.08)
    bm_add_box(bm, (0, 1.24, -1.48), (0.90, 0.50, 1.40), mat=MAT_PRIMARY, bevel=0.06)
    bm_add_box(bm, (0, 1.32, -0.76), (0.72, 0.15, 0.10), mat=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, -0.25, 1.50, -1.68, height=0.68)
    bm_add_sensor_mast(bm,  0.25, 1.50, -1.68, height=0.52)
    for z_t in (0.45, 1.35, 2.20):
        bm_add_turret(bm, 0, 0.78 if z_t < 1.0 else 0.68, z_t, scale=1.55, barrels=2)
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.35, 2.95, 0.58, -2.20, -0.88, -2.72, 0.0, -0.14, thick=0.30, mat=MAT_PRIMARY)
        bm_add_box(bm, (s * 1.68, 0.18, -0.35), (0.54, 0.44, 2.75), mat=MAT_DARK, bevel=0.06)
        bm_add_box(bm, (s * 1.98, 0.20, -0.35), (0.09, 0.12, 2.20), mat=MAT_EMISSIVE)
        bm_add_turret(bm, s * 1.68, 0.42, 0.30, scale=1.15, barrels=2)
        bm_add_engine_pod(bm, s * 0.95, 0.10, -3.18, radius=0.40, length=1.10)
        bm_add_engine_pod(bm, s * 0.44, -0.18, -3.24, radius=0.34, length=1.00)
    return bm


def build_ship_6_explorer():
    """Specter — sleek covert needle-wing exploration craft."""
    bm = bmesh.new()
    bm_add_loft(bm, [
        (-1.68, 0.36, 0.22, 0.0, 0.84),
        (-0.50, 0.50, 0.28, 0.02, 0.78),
        ( 0.88, 0.28, 0.18, -0.02, 0.76),
        ( 2.32, 0.05, 0.05, -0.06, 0.92),
    ], segs=24, mat=MAT_PRIMARY)
    bm_add_sphere(bm, (0, 0.24, 0.38), (0.21, 0.13, 0.50), segs=18, rings=10, mat=MAT_EMISSIVE)
    # Dorsal stealth scanner dish solidly mounted on a pedestal into the hull
    bm_add_cylinder(bm, (0, 0.30, -0.58), 0.14, 0.12, 0.24, segs=12, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_cylinder(bm, (0, 0.42, -0.58), 0.40, 0.34, 0.08, segs=24, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_sphere(bm, (0, 0.46, -0.58), (0.11, 0.08, 0.11), segs=12, rings=8, mat=MAT_EMISSIVE)
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.12, 2.15, -0.05, -1.12, -1.18, -1.62, 0.0, 0.16, thick=0.12, mat=MAT_DARK)
        bm_add_box(bm, (s * 1.18, 0.08, -0.98), (0.72, 0.06, 0.08), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.28, 0.0, -1.62, radius=0.20, length=0.66)
    return bm


def build_ship_7_hauler():
    """Titan Freighter — heavy industrial spinal frame with modular cargo containers."""
    bm = bmesh.new()
    bm_add_box(bm, (0, 0.0, 0.0), (0.78, 0.66, 5.00), mat=MAT_DARK, bevel=0.06)
    bm_add_box(bm, (0, 0.38, 2.28), (1.14, 0.70, 0.98), mat=MAT_PRIMARY, bevel=0.08)
    bm_add_box(bm, (0, 0.50, 2.78), (0.90, 0.18, 0.10), mat=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, 0, 0.74, 2.15, height=0.45)
    for z_c in (-1.28, -0.10, 1.08):
        for s in (-1, 1):
            bm_add_box(bm, (s * 0.72, -0.02, z_c), (0.88, 0.86, 0.98), mat=MAT_PRIMARY, bevel=0.06)
            bm_add_box(bm, (s * 1.15, 0.0, z_c), (0.08, 0.58, 0.70), mat=MAT_DARK, bevel=0.02)
            bm_add_box(bm, (s * 0.72, 0.40, z_c), (0.54, 0.06, 0.12), mat=MAT_EMISSIVE)
    bm_add_box(bm, (0, 0.0, -2.38), (1.80, 0.98, 0.98), mat=MAT_DARK, bevel=0.08)
    for s in (-1, 1):
        bm_add_engine_pod(bm, s * 0.60, 0.15, -2.90, radius=0.35, length=0.92)
        bm_add_engine_pod(bm, s * 0.60, -0.27, -2.90, radius=0.29, length=0.86)
    return bm


def build_ship_8_dreadnought():
    """Aegis Sovereign — colossal capital dreadnought with twin-hull spinal siege trench."""
    bm = bmesh.new()
    for s in (-1, 1):
        bm_add_box(bm, (s * 1.18, 0.0, 0.75), (1.38, 1.22, 6.30), mat=MAT_PRIMARY, bevel=0.12, bevel_segs=2)
        bm_add_box(bm, (s * 1.38, 0.68, 0.35), (0.98, 0.28, 4.90), mat=MAT_DARK, bevel=0.06)
        bm_add_box(bm, (s * 2.14, -0.06, -0.45), (0.80, 0.84, 4.20), mat=MAT_DARK, bevel=0.08)
        bm_add_box(bm, (s * 2.56, 0.08, -0.45), (0.09, 0.15, 3.30), mat=MAT_EMISSIVE)
        # Capital broadside turrets
        bm_add_turret(bm, s * 1.38, 0.84, 1.65, scale=1.65, barrels=2)
        bm_add_turret(bm, s * 1.38, 0.84, -0.25, scale=1.65, barrels=2)
        bm_add_engine_pod(bm, s * 1.44,  0.26, -3.55, radius=0.48, length=1.30)
        bm_add_engine_pod(bm, s * 1.44, -0.36, -3.55, radius=0.44, length=1.25)
        bm_add_engine_pod(bm, s * 0.62,  0.00, -3.62, radius=0.52, length=1.35)
    bm_add_box(bm, (0, -0.05, -0.60), (2.40, 0.94, 6.50), mat=MAT_DARK, bevel=0.10)
    bm_add_cylinder(bm, (0, 0.05, 1.88), 0.28, 0.22, 4.50, segs=16, mat=MAT_DARK)
    bm_add_box(bm, (0, 0.30, 1.88), (0.15, 0.08, 4.20), mat=MAT_ENGINE)
    bm_add_box(bm, (0, 0.78, -2.08), (1.80, 0.96, 2.30), mat=MAT_PRIMARY, bevel=0.10)
    bm_add_box(bm, (0, 1.40, -2.38), (1.08, 0.58, 1.18), mat=MAT_DARK, bevel=0.06)
    bm_add_box(bm, (0, 1.46, -1.78), (0.90, 0.15, 0.10), mat=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, -0.35, 1.66, -2.55, height=0.80)
    bm_add_sensor_mast(bm,  0.35, 1.66, -2.55, height=0.62)
    return bm


def build_ship_9_alien():
    """Dark Spec-Ops NPC Interceptor (placeholder until Alien ships are designed later)."""
    return build_ship_10_pirate_frigate()


def build_ship_10_pirate_frigate():
    """Dark NPC Frigate — sleek armored rival warship similar to player's Viper/Drifter."""
    bm = bmesh.new()
    bm_add_loft(bm, [
        (-1.60, 0.48, 0.28, 0.0, 0.78),
        (-0.65, 0.64, 0.36, 0.02, 0.74),
        ( 0.50, 0.42, 0.25, -0.02, 0.72),
        ( 1.60, 0.16, 0.12, -0.05, 0.72),
        ( 2.15, 0.05, 0.05, -0.07, 0.88),
    ], segs=22, mat=MAT_PRIMARY)
    # Dark armored dorsal housing + glowing visor canopy + dorsal turret
    bm_add_box(bm, (0, 0.30, -0.45), (0.44, 0.18, 1.35), mat=MAT_DARK, bevel=0.04)
    bm_add_sphere(bm, (0, 0.26, 0.52), (0.22, 0.14, 0.46), segs=16, rings=10, mat=MAT_EMISSIVE)
    bm_add_turret(bm, 0, 0.40, -0.20, scale=0.90, barrels=2)
    for s in (-1, 1):
        # Swept twin-wing warship profile solidly fused into fuselage
        bm_add_wing(bm, s, 0.15, 1.88, 0.25, -1.12, -0.45, -1.52, 0.0, -0.10, thick=0.14, mat=MAT_PRIMARY)
        bm_add_box(bm, (s * 0.92, -0.05, 0.20), (0.16, 0.14, 1.65), mat=MAT_DARK, bevel=0.03)
        bm_add_box(bm, (s * 1.15, 0.04, -0.68), (0.48, 0.05, 0.08), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.38, 0.0, -1.62, radius=0.23, length=0.74)
    return bm


def build_ship_11_pirate_cruiser():
    """Dark NPC Cruiser — armored rival warship similar to player's Corsair/Bastion."""
    bm = bmesh.new()
    bm_add_loft(bm, [
        (-2.25, 0.92, 0.50, 0.0, 0.74),
        (-1.05, 1.18, 0.62, 0.02, 0.70),
        ( 0.50, 0.94, 0.50, -0.02, 0.68),
        ( 1.85, 0.50, 0.30, -0.06, 0.68),
        ( 2.70, 0.14, 0.12, -0.10, 0.78),
    ], segs=24, mat=MAT_PRIMARY)
    bm_add_box(bm, (0, 0.54, -0.58), (0.94, 0.34, 2.28), mat=MAT_DARK, bevel=0.06)
    bm_add_box(bm, (0, 0.86, -1.15), (0.60, 0.36, 0.85), mat=MAT_PRIMARY, bevel=0.05)
    bm_add_box(bm, (0, 0.92, -0.70), (0.48, 0.11, 0.08), mat=MAT_EMISSIVE)
    bm_add_turret(bm, 0, 0.72, 0.40, scale=1.25, barrels=2)
    bm_add_turret(bm, 0, 0.56, 1.30, scale=1.10, barrels=2)
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.25, 2.28, 0.36, -1.55, -0.68, -1.96, 0.02, -0.10, thick=0.22, mat=MAT_DARK)
        bm_add_box(bm, (s * 1.18, 0.16, 0.45), (0.36, 0.24, 1.65), mat=MAT_PRIMARY, bevel=0.04)
        bm_add_box(bm, (s * 1.34, 0.18, 0.45), (0.08, 0.08, 1.30), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.58, 0.0, -2.30, radius=0.32, length=0.90)
    bm_add_engine_pod(bm, 0.0, -0.04, -2.36, radius=0.35, length=0.94)
    return bm


def build_ship_12_pirate_dread():
    """Dark NPC Capital Dreadnought — armored twin-hull warship similar to player's Dreadnought."""
    bm = bmesh.new()
    for s in (-1, 1):
        bm_add_box(bm, (s * 1.14, 0.0, 0.65), (1.32, 1.18, 6.10), mat=MAT_PRIMARY, bevel=0.12, bevel_segs=2)
        bm_add_box(bm, (s * 1.34, 0.66, 0.25), (0.94, 0.28, 4.70), mat=MAT_DARK, bevel=0.06)
        bm_add_box(bm, (s * 2.08, -0.05, -0.45), (0.76, 0.80, 4.00), mat=MAT_DARK, bevel=0.08)
        bm_add_box(bm, (s * 2.48, 0.10, -0.45), (0.09, 0.15, 3.10), mat=MAT_EMISSIVE)
        bm_add_turret(bm, s * 1.34, 0.82, 1.55, scale=1.60, barrels=2)
        bm_add_turret(bm, s * 1.34, 0.82, -0.35, scale=1.60, barrels=2)
        bm_add_engine_pod(bm, s * 1.40,  0.24, -3.45, radius=0.46, length=1.25)
        bm_add_engine_pod(bm, s * 1.40, -0.34, -3.45, radius=0.42, length=1.20)
    bm_add_box(bm, (0, -0.05, -0.55), (2.30, 0.90, 6.20), mat=MAT_DARK, bevel=0.10)
    bm_add_cylinder(bm, (0, 0.05, 1.80), 0.26, 0.20, 4.30, segs=16, mat=MAT_DARK)
    bm_add_box(bm, (0, 0.28, 1.80), (0.14, 0.08, 4.00), mat=MAT_EMISSIVE)
    bm_add_box(bm, (0, 0.76, -2.02), (1.74, 0.94, 2.22), mat=MAT_PRIMARY, bevel=0.10)
    bm_add_box(bm, (0, 1.38, -2.32), (1.04, 0.56, 1.14), mat=MAT_DARK, bevel=0.06)
    bm_add_box(bm, (0, 1.44, -1.74), (0.86, 0.15, 0.10), mat=MAT_EMISSIVE)
    bm_add_engine_pod(bm, 0.0, 0.0, -3.52, radius=0.50, length=1.30)
    return bm


def build_ship_13_cryo_barge():
    """Frostbite Cryo-Barge — insulated cryogenic tanks + forward cryo-harvesters."""
    bm = bmesh.new()
    bm_add_box(bm, (0, 0.05, -0.35), (1.25, 0.78, 2.40), mat=MAT_PRIMARY, bevel=0.08)
    bm_add_box(bm, (0, 0.52, -0.75), (0.84, 0.38, 0.95), mat=MAT_DARK, bevel=0.05)
    bm_add_box(bm, (0, 0.58, -0.25), (0.68, 0.14, 0.12), mat=MAT_ENGINE)
    for s in (-1, 1):
        # Cryogenic insulated spheres & cooling fins
        bm_add_sphere(bm, (s * 1.05, 0.0, -0.55), (0.48, 0.48, 0.68), segs=18, rings=12, mat=MAT_PRIMARY)
        bm_add_sphere(bm, (s * 1.05, 0.0,  0.55), (0.46, 0.46, 0.62), segs=18, rings=12, mat=MAT_PRIMARY)
        bm_add_box(bm, (s * 1.05, 0.0, 1.55), (0.28, 0.28, 1.45), mat=MAT_DARK, bevel=0.04)
        bm_add_cylinder(bm, (s * 1.05, 0.0, 2.35), 0.16, 0.09, 0.32, segs=12, mat=MAT_ENGINE)
        bm_add_engine_pod(bm, s * 0.62, 0.0, -1.72, radius=0.30, length=0.78)
    return bm


# ==============================================================================
# 2. STATION EXTERIOR (Citadel Core + Rotating Outer Ring)
# ==============================================================================

def build_citadel_core():
    """Monumental multi-tiered orbital Citadel station exterior."""
    bm = bmesh.new()
    # Central vertical core tower (multi-tier)
    bm_add_cylinder(bm, (0,  0.0, 0), 2.15, 1.95, 3.60, segs=16, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    bm_add_cylinder(bm, (0,  2.8, 0), 1.65, 1.15, 2.40, segs=16, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_cylinder(bm, (0,  4.8, 0), 0.95, 0.35, 2.10, segs=12, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    # Upper comms spire & beacon
    bm_add_cylinder(bm, (0,  6.8, 0), 0.14, 0.05, 2.40, segs=10, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_sphere(bm, (0, 8.05, 0), (0.22, 0.22, 0.22), segs=12, rings=8, mat=MAT_EMISSIVE)
    # Lower reactor cone & glowing core
    bm_add_cylinder(bm, (0, -2.8, 0), 1.25, 1.85, 2.40, segs=16, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_cylinder(bm, (0, -4.6, 0), 0.45, 1.05, 1.60, segs=12, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    bm_add_sphere(bm, (0, -5.55, 0), (0.55, 0.45, 0.55), segs=16, rings=10, mat=MAT_ENGINE)

    # Illuminated observation decks (window bands)
    for y_band, r_band in ((1.15, 2.12), (-0.95, 2.18), (2.55, 1.52)):
        bm_add_torus(bm, (0, y_band, 0), r_band, 0.11, major_segs=32, minor_segs=8, axis='Y', mat=MAT_EMISSIVE)

    # 4 massive radial docking wings / hangar bays with illuminated landing guides
    for i in range(4):
        ang = (i / 4.0) * math.tau
        ca, sa = math.cos(ang), math.sin(ang)
        # Main armored bay housing
        bm_add_box(bm, (ca * 3.15, 0.0, sa * 3.15), (2.75, 1.55, 1.75), rot=(0, -ang, 0), mat=MAT_PRIMARY, bevel=0.10)
        # Recessed dark hangar mouth frame
        bm_add_box(bm, (ca * 4.55, 0.0, sa * 4.55), (0.25, 0.95, 1.25), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.03)
        # Glowing hangar entrance energy field / guide lights
        bm_add_box(bm, (ca * 4.65, 0.0, sa * 4.65), (0.08, 0.72, 0.98), rot=(0, -ang, 0), mat=MAT_ENGINE)
        # Upper & lower structural buttress struts
        bm_add_box(bm, (ca * 2.45,  1.65, sa * 2.45), (2.10, 0.34, 0.44), rot=(0, -ang, 0.42), mat=MAT_DARK, bevel=0.04)
        bm_add_box(bm, (ca * 2.45, -1.65, sa * 2.45), (2.10, 0.34, 0.44), rot=(0, -ang, -0.42), mat=MAT_DARK, bevel=0.04)
        # Approach light beacons on bay roof
        bm_add_box(bm, (ca * 4.20, 0.84, sa * 4.20), (0.65, 0.10, 0.16), rot=(0, -ang, 0), mat=MAT_EMISSIVE)

    return bm


def build_citadel_outer_ring():
    """Massive counter-rotating outer habitat & docking ring."""
    bm = bmesh.new()
    # Main double armored ring
    bm_add_torus(bm, (0,  0.32, 0), 6.20, 0.36, major_segs=56, minor_segs=10, axis='Y', mat=MAT_PRIMARY)
    bm_add_torus(bm, (0, -0.32, 0), 6.20, 0.36, major_segs=56, minor_segs=10, axis='Y', mat=MAT_DARK)
    bm_add_torus(bm, (0,  0.00, 0), 6.56, 0.10, major_segs=56, minor_segs=8,  axis='Y', mat=MAT_EMISSIVE)

    # 8 illuminated docking piers & habitat modules around the ring
    for i in range(8):
        ang = (i / 8.0) * math.tau
        ca, sa = math.cos(ang), math.sin(ang)
        bm_add_box(bm, (ca * 6.20, 0.0, sa * 6.20), (1.05, 1.15, 1.35), rot=(0, -ang, 0), mat=MAT_PRIMARY, bevel=0.07)
        bm_add_box(bm, (ca * 6.75, 0.0, sa * 6.75), (0.12, 0.55, 0.72), rot=(0, -ang, 0), mat=MAT_ENGINE)
        if i % 2 == 0:
            # Structural spoke connecting toward inner hub
            bm_add_box(bm, (ca * 4.95, 0.0, sa * 4.95), (2.20, 0.28, 0.36), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.03)
    return bm


# ==============================================================================
# 3. STATION INTERIOR DOCKYARD HANGAR (Rendered when FlightMode == Docked!)
# ==============================================================================

def build_dockyard_hangar():
    """
    Monumental 3D interior space station dockyard hangar.
    Player ship sits at (0, 0, 0) floating gently above the illuminated landing pad.
    Camera orbits inside the hangar (~radius 6..18).
    """
    bm = bmesh.new()

    # 1. Main Landing Pad Deck (Y = -2.4)
    bm_add_box(bm, (0, -2.8, 0), (26.0, 0.8, 32.0), mat=MAT_DARK, bevel=0.15)
    # Raised octagonal central docking pad platform
    bm_add_cylinder(bm, (0, -2.25, 0), 5.8, 5.2, 0.35, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    # Glowing pad perimeter ring
    bm_add_torus(bm, (0, -2.04, 0), 5.35, 0.08, major_segs=32, minor_segs=8, axis='Y', mat=MAT_EMISSIVE)
    bm_add_torus(bm, (0, -2.06, 0), 3.40, 0.05, major_segs=24, minor_segs=8, axis='Y', mat=MAT_ENGINE)

    # Illuminated runway guide strips leading toward the forward airlock (+Z)
    for s in (-1, 1):
        for z_g in (6.5, 9.5, 12.5):
            bm_add_box(bm, (s * 3.8, -2.36, z_g), (0.35, 0.08, 1.8), mat=MAT_EMISSIVE)
        # Side deck walkways / service trenches
        bm_add_box(bm, (s * 9.5, -1.8, 0.0), (5.5, 1.2, 30.0), mat=MAT_PRIMARY, bevel=0.10)
        bm_add_box(bm, (s * 6.8, -1.15, 0.0), (0.18, 0.14, 28.0), mat=MAT_EMISSIVE)

    # 2. Vaulted Ribbed Hangar Arch Ribs & Side Bulkheads
    for z_rib in (-12.0, -7.2, -2.4, 2.4, 7.2, 12.0):
        for s in (-1, 1):
            # Vertical armored wall pillar
            bm_add_box(bm, (s * 12.2, 3.2, z_rib), (1.35, 11.2, 1.15), mat=MAT_PRIMARY, bevel=0.08)
            # Angled upper arch rib
            bm_add_box(bm, (s * 8.6, 10.2, z_rib), (8.2, 1.25, 1.05), rot=(0, 0, s * -0.46), mat=MAT_DARK, bevel=0.08)
            # Vertical hangar floodlight strip on each pillar
            bm_add_box(bm, (s * 11.45, 3.6, z_rib), (0.14, 6.2, 0.24), mat=MAT_EMISSIVE)
        # Top ceiling cross-beam
        bm_add_box(bm, (0, 12.0, z_rib), (11.0, 1.15, 1.05), mat=MAT_DARK, bevel=0.08)
        # Overhead light fixture
        bm_add_box(bm, (0, 11.35, z_rib), (6.5, 0.16, 0.28), mat=MAT_ENGINE)

    # Outer side wall cladding panels & ceiling roof plates
    for s in (-1, 1):
        bm_add_box(bm, (s * 13.1, 3.5, 0.0), (0.6, 12.5, 32.0), mat=MAT_DARK)
    bm_add_box(bm, (0, 12.8, 0.0), (26.0, 0.6, 32.0), mat=MAT_DARK)

    # 3. Overhead Gantry Cranes & Docking Clamps
    for z_crane in (-4.8, 4.8):
        bm_add_box(bm, (0, 9.2, z_crane), (21.0, 0.65, 0.75), mat=MAT_PRIMARY, bevel=0.05)
        for s in (-1, 1):
            # Gantry service arms angled down toward ship
            bm_add_box(bm, (s * 6.2, 6.8, z_crane), (0.55, 4.4, 0.55), rot=(0, 0, s * 0.28), mat=MAT_DARK, bevel=0.04)
            bm_add_box(bm, (s * 5.6, 4.8, z_crane), (0.45, 0.45, 0.45), mat=MAT_EMISSIVE)

    # 4. Rear Bulkhead Wall (-Z = -15.5) with Control Tower Observation Window
    bm_add_box(bm, (0, 4.5, -15.6), (26.0, 16.0, 1.0), mat=MAT_DARK)
    bm_add_box(bm, (0, 3.2, -14.2), (9.5, 3.8, 2.2), mat=MAT_PRIMARY, bevel=0.12)
    # Illuminated hangar control tower window band
    bm_add_box(bm, (0, 3.6, -13.05), (7.8, 1.15, 0.14), mat=MAT_EMISSIVE)
    # Industrial cargo crates & fuel tanks along the side bays
    for s in (-1, 1):
        bm_add_box(bm, (s * 9.8, -0.35, -8.5), (2.2, 1.7, 2.8), mat=MAT_DARK, bevel=0.06)
        bm_add_cylinder(bm, (s * 9.8, -0.25, 8.0), 0.95, 0.95, 3.6, segs=16, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)

    # 5. Forward Airlock Forcefield Frame (+Z = +15.5) — open center so nebula/stars shine through!
    for s in (-1, 1):
        bm_add_box(bm, (s * 10.8, 4.5, 15.6), (5.0, 16.0, 1.4), mat=MAT_PRIMARY, bevel=0.10)
        bm_add_box(bm, (s * 8.2, 4.5, 15.6), (0.28, 13.0, 0.45), mat=MAT_ENGINE)
    bm_add_box(bm, (0, 11.4, 15.6), (17.5, 2.6, 1.4), mat=MAT_PRIMARY, bevel=0.10)
    bm_add_box(bm, (0, 10.0, 15.6), (16.4, 0.28, 0.45), mat=MAT_ENGINE)

    return bm


# ==============================================================================
# 4. HIGH-DETAIL CRYSTALLINE ORE ASTEROIDS (8 variants)
# ==============================================================================

def build_asteroid_variant(variant_idx):
    """
    Sculpted rocky asteroid with multi-octave craggy displacement, flat fractured facets,
    craters, and protruding 3D crystalline ore vein clusters (matId=4).
    """
    rng = random.Random(104729 + variant_idx * 7919)
    bm = bmesh.new()

    # Base icosphere (subdivisions=3 -> 1280 tris, super crisp silhouette & fast on mobile)
    bmesh.ops.create_icosphere(bm, subdivisions=3, radius=1.0)

    # Random stretch axes for natural asteroid proportions
    sx = rng.uniform(0.82, 1.24)
    sy = rng.uniform(0.68, 1.05)
    sz = rng.uniform(0.84, 1.26)

    # Generate 4 random crater centers & 5 fracture planes
    craters = []
    for _ in range(4):
        d = Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(-1, 1))).normalized()
        craters.append((d, rng.uniform(0.32, 0.58), rng.uniform(0.10, 0.20)))

    p1 = rng.uniform(0, 10)
    p2 = rng.uniform(0, 10)
    p3 = rng.uniform(0, 10)

    for v in bm.verts:
        d = v.co.normalized()
        # Multi-octave trig FBM displacement
        n1 = math.sin(d.x * 3.1 + p1) * math.cos(d.y * 2.9 + p2) * math.sin(d.z * 3.3 + p3)
        n2 = math.sin(d.x * 6.7 - d.z * 5.9 + p2) * math.cos(d.y * 7.1 + p1) * 0.45
        n3 = math.cos(d.x * 12.3 + d.y * 11.7 - d.z * 10.9) * 0.16
        # Ridged rock fracture
        ridge = (1.0 - abs(n1)) * 0.18
        r = 0.88 + n1 * 0.16 + n2 * 0.11 + n3 * 0.06 + ridge

        # Carve craters with slightly raised rims
        for (cdir, crad, cdepth) in craters:
            ang = math.acos(max(-1.0, min(1.0, d.dot(cdir))))
            if ang < crad:
                t = ang / crad
                bowl = (1.0 - t * t) * cdepth
                rim = math.exp(-((t - 0.88) / 0.14) ** 2) * (cdepth * 0.32)
                r = r - bowl + rim

        v.co = Vector((d.x * r * sx, d.y * r * sy, d.z * r * sz))

    for f in bm.faces:
        f.material_index = MAT_PRIMARY
        # Flat-faceted rocky look
        f.smooth = False

    # Embed 7-10 protruding 3D crystalline ore vein clusters on the surface!
    crystal_count = rng.randint(7, 10)
    for _ in range(crystal_count):
        # Pick a random surface normal direction
        cdir = Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(-1, 1))).normalized()
        base_pos = Vector((cdir.x * sx * 0.86, cdir.y * sy * 0.86, cdir.z * sz * 0.86))

        # Each cluster has 2-4 hexagonal crystal shards jutting out at slight angles
        shards = rng.randint(2, 4)
        for _s in range(shards):
            jitter = Vector((rng.uniform(-0.35, 0.35), rng.uniform(-0.35, 0.35), rng.uniform(-0.35, 0.35)))
            sdir = (cdir + jitter).normalized()
            q = Vector((0, 0, 1)).rotation_difference(sdir)
            shard_len = rng.uniform(0.24, 0.46)
            shard_rad = rng.uniform(0.055, 0.115)

            sub = bmesh.new()
            bmesh.ops.create_cone(
                sub,
                cap_ends=True,
                cap_tris=True,
                segments=6,
                radius1=shard_rad,
                radius2=shard_rad * 0.15,
                depth=shard_len,
            )
            rot_m = q.to_matrix().to_4x4()
            offset_pos = base_pos + sdir * (shard_len * 0.32)
            bmesh.ops.transform(sub, matrix=Matrix.Translation(offset_pos) @ rot_m, verts=sub.verts)
            for f in sub.faces:
                f.material_index = MAT_ORE
                f.smooth = False
            merge_bmesh(bm, sub)
            sub.free()

    return bm


# ==============================================================================
# 5. STARGATE
# ==============================================================================

def build_stargate():
    """High-detail armored jump gate with 6 radial pylons & accelerator coils."""
    bm = bmesh.new()
    # Main armored ring in XY plane (axis='Z')
    bm_add_torus(bm, (0, 0, 0), 5.20, 0.52, major_segs=56, minor_segs=12, axis='Z', mat=MAT_PRIMARY)
    bm_add_torus(bm, (0, 0, 0), 4.68, 0.16, major_segs=56, minor_segs=8,  axis='Z', mat=MAT_ENGINE)
    bm_add_torus(bm, (0, 0, 0), 5.72, 0.14, major_segs=56, minor_segs=8,  axis='Z', mat=MAT_DARK)

    for i in range(6):
        ang = (i / 6.0) * math.tau
        ca, sa = math.cos(ang), math.sin(ang)
        # Radial stabilization pylon
        bm_add_box(bm, (ca * 5.65, sa * 5.65, 0.0), (1.85, 0.95, 1.35), rot=(0, 0, ang), mat=MAT_DARK, bevel=0.08)
        # Glowing directional chevron emitter
        bm_add_box(bm, (ca * 4.85, sa * 4.85, 0.0), (0.65, 0.32, 0.95), rot=(0, 0, ang), mat=MAT_EMISSIVE, bevel=0.04)
        # Outer antenna fin
        bm_add_box(bm, (ca * 6.85, sa * 6.85, 0.0), (0.95, 0.24, 0.45), rot=(0, 0, ang), mat=MAT_PRIMARY, bevel=0.03)
    return bm


# ==============================================================================
# MAIN PIPELINE
# ==============================================================================

def main():
    clear_scene()
    mats = create_materials()

    col_ships = ensure_collection("Ships")
    col_station = ensure_collection("Station_And_Dockyard")
    col_ore = ensure_collection("Ore_Asteroids")

    ship_builders = [
        ("ship_0",  build_ship_0_corvette),
        ("ship_1",  build_ship_1_mining_frigate),
        ("ship_2",  build_ship_2_mining_barge),
        ("ship_3",  build_ship_3_combat_frigate),
        ("ship_4",  build_ship_4_cruiser),
        ("ship_5",  build_ship_5_battleship),
        ("ship_6",  build_ship_6_explorer),
        ("ship_7",  build_ship_7_hauler),
        ("ship_8",  build_ship_8_dreadnought),
        ("ship_9",  build_ship_9_alien),
        ("ship_10", build_ship_10_pirate_frigate),
        ("ship_11", build_ship_11_pirate_cruiser),
        ("ship_12", build_ship_12_pirate_dread),
        ("ship_13", build_ship_13_cryo_barge),
    ]

    for idx, (name, fn) in enumerate(ship_builders):
        col_x = (idx % 5) * 9.0
        row_y = (idx // 5) * 11.0
        global _ACTIVE_PART_BOXES
        _ACTIVE_PART_BOXES = []
        bm = fn()
        check_all_parts_connected(name, _ACTIVE_PART_BOXES)
        _ACTIVE_PART_BOXES = None
        finalize_and_export(name, bm, mats, col_ships, display_offset=(col_x, row_y, 0.0))

    finalize_and_export("citadel", build_citadel_core(), mats, col_station, display_offset=(0.0, -22.0, 0.0))
    finalize_and_export("citadel_ring", build_citadel_outer_ring(), mats, col_station, display_offset=(0.0, -22.0, 0.0))
    finalize_and_export("dockyard_hangar", build_dockyard_hangar(), mats, col_station, display_offset=(28.0, -22.0, 0.0))
    finalize_and_export("stargate", build_stargate(), mats, col_station, display_offset=(-20.0, -22.0, 0.0))

    for i in range(8):
        finalize_and_export(f"asteroid_{i}", build_asteroid_variant(i), mats, col_ore, display_offset=(i * 3.5, 36.0, 0.0))

    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUT)
    print(f"Saved master Blender file: {BLEND_OUT}")
    print("ALL VOIDFORGE ASSETS GENERATED SUCCESSFULLY!")


if __name__ == "__main__":
    main()
