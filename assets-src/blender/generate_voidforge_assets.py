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

def bm_add_sculpted_pod(bm, x, y, z, rx, ry, length, segs=18, mat=0, chine=0.82):
    """Add a sleek, tapered, smooth-shaded aerodynamic nacelle/sponson/hull pod along Z (zero blockiness!)."""
    half = length * 0.5
    stations = [
        (z - half,        rx * 0.45, ry * 0.45, y, chine),
        (z - half * 0.72, rx * 0.92, ry * 0.90, y, chine),
        (z,               rx,        ry,        y, chine),
        (z + half * 0.68, rx * 0.88, ry * 0.84, y, chine),
        (z + half,        rx * 0.30, ry * 0.28, y, chine),
    ]
    sub = bmesh.new()
    rings = []
    for (sz, srx, sry, sy, sch) in stations:
        ring = []
        for j in range(segs):
            a = (j / segs) * math.tau
            c, s = math.cos(a), math.sin(a)
            px = x + math.copysign(abs(c) ** sch, c) * srx
            py = sy + math.copysign(abs(s) ** sch, s) * sry
            ring.append(sub.verts.new(Vector((px, py, sz))))
        rings.append(ring)
    for i in range(len(rings) - 1):
        for j in range(segs):
            nj = (j + 1) % segs
            f = sub.faces.new((rings[i][j], rings[i][nj], rings[i + 1][nj], rings[i + 1][j]))
            f.material_index = mat
            f.smooth = True
    c0 = sub.verts.new(Vector((x, y, z - half - 0.02)))
    cl = sub.verts.new(Vector((x, y, z + half + 0.03)))
    for j in range(segs):
        nj = (j + 1) % segs
        f1 = sub.faces.new((c0, rings[0][nj], rings[0][j])); f1.material_index = mat; f1.smooth = True
        f2 = sub.faces.new((cl, rings[-1][j], rings[-1][nj])); f2.material_index = mat; f2.smooth = True
    merge_bmesh(bm, sub)
    sub.free()


def bm_add_turret(bm, x, y, z, scale=1.0, barrels=2):
    """Add a sleek domed armored gun turret solidly embedded into the hull at y."""
    bm_add_cylinder(bm, (x, y - 0.04 * scale, z), 0.16 * scale, 0.13 * scale, 0.18 * scale, segs=14, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_sphere(bm, (x, y + 0.05 * scale, z), (0.12 * scale, 0.08 * scale, 0.14 * scale), segs=14, rings=8, mat=MAT_PRIMARY)
    if barrels == 2:
        for s in (-0.042 * scale, 0.042 * scale):
            bm_add_cylinder(bm, (x + s, y + 0.06 * scale, z + 0.19 * scale), 0.019 * scale, 0.013 * scale, 0.34 * scale, segs=10, mat=MAT_DARK)
    else:
        bm_add_cylinder(bm, (x, y + 0.06 * scale, z + 0.21 * scale), 0.025 * scale, 0.016 * scale, 0.38 * scale, segs=10, mat=MAT_DARK)


def bm_add_sensor_mast(bm, x, y, z, height=0.45):
    """Add a swept dorsal comms/sensor fin solidly anchored into the hull at y."""
    bm_add_cylinder(bm, (x, y + height * 0.40, z), 0.035, 0.014, height + 0.16, segs=10, rot=(math.radians(90) - 0.18, 0, 0), mat=MAT_DARK)
    bm_add_sphere(bm, (x, y + height * 0.88, z - height * 0.08), (0.042, 0.042, 0.042), segs=10, rings=6, mat=MAT_EMISSIVE)


def build_ship_0_corvette():
    """Drifter Mk I — crisp hard-surface beveled utility corvette (Aegis design language)."""
    bm = bmesh.new()
    hull = [(-0.78, -1.55), (0.78, -1.55), (1.05, -0.45), (0.58, 0.95), (0.18, 1.85), (-0.18, 1.85), (-0.58, 0.95), (-1.05, -0.45)]
    bm_add_hull_prism(bm, hull, -0.26, 0.24, bevel=0.05, mat=MAT_PRIMARY, taper_top=0.86)
    deck = [(-0.48, -1.35), (0.48, -1.35), (0.55, -0.20), (0.28, 0.75), (-0.28, 0.75), (-0.55, -0.20)]
    bm_add_hull_prism(bm, deck, 0.18, 0.44, bevel=0.04, mat=MAT_DARK, taper_top=0.84)
    bm_add_box(bm, (0, 0.34, 0.68), (0.46, 0.10, 0.16), mat=MAT_EMISSIVE)
    bm_add_capital_turret(bm, 0, 0.42, -0.25, scale=0.65, barrels=2)
    bm_add_sensor_mast(bm, 0, 0.42, -1.05, height=0.40)
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.35, 1.68, 0.20, -1.25, -0.48, -1.45, 0.0, -0.06, thick=0.14, mat=MAT_PRIMARY)
        bm_add_box(bm, (s * 1.02, 0.04, -0.25), (0.22, 0.16, 1.35), mat=MAT_DARK, bevel=0.03)
        bm_add_box(bm, (s * 1.02, 0.12, 0.10), (0.06, 0.04, 0.65), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.42, 0.0, -1.55, radius=0.22, length=0.62)
    return bm


def build_ship_1_mining_frigate():
    """Sifter — high-detail hard-surface industrial mining frigate with layered armor ribs, triple-bow, side sponsons & quad thrusters."""
    bm = bmesh.new()

    # 1. Main armored chassis core (deep industrial hull with ventral keel)
    core = [
        (-0.80, -2.05), ( 0.80, -2.05),
        ( 0.88, -0.50), ( 0.86,  1.25),
        ( 0.54,  1.95), (-0.54,  1.95),
        (-0.86,  1.25), (-0.88, -0.50),
    ]
    bm_add_hull_prism(bm, core, -0.44, 0.40, bevel=0.05, mat=MAT_PRIMARY, taper_top=0.94)

    # Ventral armored keel & underbelly ribs
    keel = [(-0.56, -1.75), (0.56, -1.75), (0.62, 1.35), (-0.62, 1.35)]
    bm_add_hull_prism(bm, keel, -0.58, -0.38, bevel=0.04, mat=MAT_DARK, taper_top=0.92)
    for rz in (-1.30, -0.75, -0.20, 0.35, 0.90):
        bm_add_box(bm, (0.0, -0.54, rz), (0.98, 0.10, 0.22), mat=MAT_DARK, bevel=0.02)

    # 2. Layered dorsal armor spine + transverse panel ribs (breaks up flat surfaces)
    dorsal = [
        (-0.66, -1.85), ( 0.66, -1.85),
        ( 0.72,  0.95), ( 0.44,  1.68),
        (-0.44,  1.68), (-0.72,  0.95),
    ]
    bm_add_hull_prism(bm, dorsal, 0.36, 0.58, bevel=0.04, mat=MAT_DARK, taper_top=0.90)

    # Raised armored deck plates & transverse spine ribs
    for rz, rw, rl in ((-1.55, 1.05, 0.32), (-0.95, 1.18, 0.42), (-0.25, 1.24, 0.48), (0.45, 1.16, 0.46), (1.05, 0.94, 0.38)):
        bm_add_box(bm, (0.0, 0.58, rz), (rw, 0.10, rl), mat=MAT_PRIMARY, bevel=0.025)
    # Recessed center spine channel & cooling louvers
    bm_add_box(bm, (0.0, 0.63, 0.15), (0.28, 0.06, 2.35), mat=MAT_DARK, bevel=0.015)
    for lz in (-0.30, 0.05, 0.40, 0.75, 1.10):
        bm_add_box(bm, (0.0, 0.66, lz), (0.20, 0.04, 0.12), mat=MAT_PRIMARY, bevel=0.01)

    # 3. Aft-mid multi-tiered armored command bridge (no antennas)
    bridge_base = [(-0.44, -1.42), (0.44, -1.42), (0.40, -0.40), (-0.40, -0.40)]
    bm_add_hull_prism(bm, bridge_base, 0.56, 0.78, bevel=0.035, mat=MAT_DARK, taper_top=0.88)
    bridge_top = [(-0.32, -1.28), (0.32, -1.28), (0.28, -0.52), (-0.28, -0.52)]
    bm_add_hull_prism(bm, bridge_top, 0.76, 0.96, bevel=0.03, mat=MAT_PRIMARY, taper_top=0.84)
    # Recessed panoramic bridge visor + roof vents
    bm_add_box(bm, (0.0, 0.84, -0.48), (0.50, 0.09, 0.12), mat=MAT_EMISSIVE, bevel=0.015)
    bm_add_box(bm, (0.0, 0.97, -0.92), (0.36, 0.05, 0.38), mat=MAT_DARK, bevel=0.015)

    # 4. Center forward armored prow + recessed cockpit/sensor block + chin bumper
    bm_add_box(bm, (0.0, 0.06, 1.96), (0.56, 0.54, 0.56), mat=MAT_DARK, bevel=0.04)
    bm_add_box(bm, (0.0, 0.24, 1.94), (0.46, 0.22, 0.50), mat=MAT_PRIMARY, bevel=0.03)
    bm_add_box(bm, (0.0, 0.08, 2.24), (0.38, 0.14, 0.10), mat=MAT_EMISSIVE, bevel=0.015)
    bm_add_box(bm, (0.0, -0.24, 2.02), (0.48, 0.16, 0.42), mat=MAT_DARK, bevel=0.025)

    # 5. Symmetric Left & Right: Heavy Forward Extraction Booms, Side Sponsons, Greebles & Quad Thrusters
    for s in (-1, 1):
        # Forward blocky flanking extraction boom (upper + lower armored cowlings)
        bm_add_box(bm, (s * 0.64,  0.02, 1.48), (0.46, 0.58, 1.24), mat=MAT_PRIMARY, bevel=0.045)
        bm_add_box(bm, (s * 0.64,  0.26, 1.44), (0.38, 0.18, 1.05), mat=MAT_DARK, bevel=0.03)
        bm_add_box(bm, (s * 0.64, -0.26, 1.50), (0.38, 0.18, 1.08), mat=MAT_DARK, bevel=0.03)
        # Ribbed armor collars around each forward boom
        for bz in (1.15, 1.55, 1.90):
            bm_add_box(bm, (s * 0.64, 0.02, bz), (0.50, 0.62, 0.12), mat=MAT_DARK, bevel=0.02)
        # Dual stacked glowing forward headlights / mining emitter barrels
        bm_add_cylinder(bm, (s * 0.64,  0.12, 2.14), 0.13, 0.10, 0.22, segs=12, mat=MAT_DARK)
        bm_add_box(bm, (s * 0.64,  0.12, 2.25), (0.20, 0.14, 0.08), mat=MAT_EMISSIVE, bevel=0.015)
        bm_add_cylinder(bm, (s * 0.64, -0.16, 2.10), 0.12, 0.09, 0.20, segs=12, mat=MAT_DARK)
        bm_add_box(bm, (s * 0.64, -0.16, 2.20), (0.18, 0.12, 0.07), mat=MAT_EMISSIVE, bevel=0.015)

        # Mid-hull heavy armored side equipment sponson + layered plates + radiator fins
        bm_add_box(bm, (s * 1.06, -0.06, 0.18), (0.44, 0.56, 1.92), mat=MAT_DARK, bevel=0.045)
        bm_add_box(bm, (s * 1.18,  0.04, 0.42), (0.28, 0.38, 1.12), mat=MAT_PRIMARY, bevel=0.035)
        bm_add_box(bm, (s * 1.16, -0.22, -0.10), (0.26, 0.22, 1.25), mat=MAT_PRIMARY, bevel=0.03)
        # Side armor ribs & recessed trim
        for sz in (-0.45, 0.05, 0.55, 0.95):
            bm_add_box(bm, (s * 1.28, -0.02, sz), (0.12, 0.44, 0.14), mat=MAT_DARK, bevel=0.02)
        # Lateral stabilizer / utility arm
        bm_add_box(bm, (s * 1.38, -0.18, 0.32), (0.34, 0.14, 0.22), mat=MAT_DARK, bevel=0.02)
        bm_add_cylinder(bm, (s * 1.52, -0.18, 0.32), 0.08, 0.06, 0.26, segs=10, mat=MAT_PRIMARY)

        # Massive rear-outboard armored thruster shoulder pod (chamfered upper + lower housings)
        bm_add_box(bm, (s * 1.06,  0.18, -1.32), (0.56, 0.46, 1.22), mat=MAT_PRIMARY, bevel=0.05)
        bm_add_box(bm, (s * 1.06,  0.38, -1.30), (0.44, 0.14, 0.96), mat=MAT_DARK, bevel=0.025)
        bm_add_box(bm, (s * 1.18, -0.22, -1.24), (0.58, 0.52, 1.24), mat=MAT_DARK, bevel=0.05)
        bm_add_box(bm, (s * 1.26, -0.22, -1.24), (0.46, 0.38, 0.86), mat=MAT_PRIMARY, bevel=0.035)
        # Side thruster-pod warning/nav glow bar & cooling ribs
        bm_add_box(bm, (s * 1.48, -0.22, -1.24), (0.06, 0.18, 0.54), mat=MAT_EMISSIVE, bevel=0.01)
        for tz in (-1.65, -1.35, -1.05):
            bm_add_box(bm, (s * 1.18, 0.02, tz), (0.52, 0.10, 0.12), mat=MAT_DARK, bevel=0.015)

        # Quad-cluster rear engines with heavy armored exhaust shrouds (2 upper-inboard + 2 lower-outboard)
        bm_add_engine_pod(bm, s * 0.50,  0.16, -2.08, radius=0.30, length=0.74)
        bm_add_engine_pod(bm, s * 1.16, -0.22, -1.90, radius=0.28, length=0.66)

    return bm


def build_ship_2_mining_barge():
    """Excavator / Vanguard / Sovereign Bore — MASSIVE hard-surface industrial mining juggernaut."""
    bm = bmesh.new()
    core = [(-1.55, -3.10), (1.55, -3.10), (1.85, -0.80), (1.45, 1.80), (0.85, 2.95), (-0.85, 2.95), (-1.45, 1.80), (-1.85, -0.80)]
    bm_add_hull_prism(bm, core, -0.62, 0.58, bevel=0.08, mat=MAT_PRIMARY, taper_top=0.88)
    deck = [(-1.05, -2.75), (1.05, -2.75), (1.15, -0.60), (0.78, 1.25), (-0.78, 1.25), (-1.15, -0.60)]
    bm_add_hull_prism(bm, deck, 0.50, 1.15, bevel=0.06, mat=MAT_DARK, taper_top=0.84)
    bridge = [(-1.10, -2.45), (1.10, -2.45), (0.95, -1.45), (-0.95, -1.45)]
    bm_add_hull_prism(bm, bridge, 1.08, 1.62, bevel=0.05, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_box(bm, (0, 1.42, -1.46), (1.45, 0.14, 0.16), mat=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, -0.55, 1.50, -1.95, height=0.82)
    bm_add_sensor_mast(bm,  0.55, 1.50, -1.95, height=0.68)
    bm_add_cylinder(bm, (0, 0.92, 0.45), 0.54, 0.54, 1.65, segs=16, mat=MAT_DARK)
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.85, 2.45, 1.95, -2.25, 2.25, -2.45, 0.02, 0.0, thick=0.42, mat=MAT_DARK)
        pontoon = [(s * 1.65, -2.55), (s * 2.55, -2.55), (s * 2.65, 2.55), (s * 1.75, 2.85)]
        if s < 0: pontoon = list(reversed(pontoon))
        bm_add_hull_prism(bm, pontoon, -0.48, 0.48, bevel=0.06, mat=MAT_PRIMARY, taper_top=0.88)
        # Dual forward plasma-bore mining arms per side (4 total!) — seated deeply inside pontoon front
        bm_add_cylinder(bm, (s * 2.12,  0.18, 2.82), 0.24, 0.14, 1.15, segs=12, mat=MAT_DARK)
        bm_add_cylinder(bm, (s * 2.12,  0.18, 3.42), 0.14, 0.08, 0.28, segs=10, mat=MAT_EMISSIVE)
        bm_add_cylinder(bm, (s * 2.12, -0.18, 2.74), 0.20, 0.12, 1.05, segs=12, mat=MAT_DARK)
        bm_add_cylinder(bm, (s * 2.12, -0.18, 3.30), 0.12, 0.07, 0.24, segs=10, mat=MAT_EMISSIVE)
        bm_add_box(bm, (s * 2.52, 0.06, -0.45), (0.14, 0.16, 2.65), mat=MAT_EMISSIVE)
        bm_add_capital_turret(bm, s * 2.10, 0.44, -0.65, scale=1.05, barrels=2)
        bm_add_engine_pod(bm, s * 2.05, 0.0, -2.58, radius=0.44, length=1.15)
        bm_add_engine_pod(bm, s * 0.95, 0.0, -2.98, radius=0.48, length=1.20)
    bm_add_engine_pod(bm, 0.0, 0.02, -3.04, radius=0.54, length=1.25)
    return bm


def build_ship_3_combat_frigate():
    """Viper — high-detail razor-sharp delta-wing combat frigate matching Viper.png (tandem canopy, triple dorsal cannons, central tail fin, twin heavy nacelles)."""
    bm = bmesh.new()

    # 1. Razor-sharp delta-spear central fuselage (long pointed nose, wide rear body)
    hull = [
        (-0.92, -1.78), ( 0.92, -1.78),
        ( 1.24, -0.45), ( 0.72,  0.95),
        ( 0.28,  2.15), ( 0.08,  2.65),
        (-0.08,  2.65), (-0.28,  2.15),
        (-0.72,  0.95), (-1.24, -0.45),
    ]
    bm_add_hull_prism(bm, hull, -0.26, 0.24, bevel=0.045, mat=MAT_PRIMARY, taper_top=0.84)

    # Dark armored nose-tip cap & ventral chin keel
    nose_tip = [(-0.18, 1.95), (0.18, 1.95), (0.08, 2.66), (-0.08, 2.66)]
    bm_add_hull_prism(bm, nose_tip, -0.18, 0.20, bevel=0.025, mat=MAT_DARK, taper_top=0.80)
    keel = [(-0.55, -1.55), (0.55, -1.55), (0.36, 1.35), (-0.36, 1.35)]
    bm_add_hull_prism(bm, keel, -0.38, -0.20, bevel=0.03, mat=MAT_DARK, taper_top=0.90)

    # 2. Stepped upper fuselage spine & flush tandem dark armored cockpit canopy
    spine = [(-0.52, -1.65), (0.52, -1.65), (0.48, 0.45), (0.22, 1.85), (-0.22, 1.85), (-0.48, 0.45)]
    bm_add_hull_prism(bm, spine, 0.18, 0.44, bevel=0.04, mat=MAT_PRIMARY, taper_top=0.78)
    # Recessed dark tandem cockpit glass + frame rib
    canopy = [(-0.24, 0.55), (0.24, 0.55), (0.16, 1.68), (-0.16, 1.68)]
    bm_add_hull_prism(bm, canopy, 0.36, 0.54, bevel=0.03, mat=MAT_DARK, taper_top=0.68)
    bm_add_box(bm, (0.0, 0.48, 1.12), (0.36, 0.06, 0.08), mat=MAT_PRIMARY, bevel=0.01)

    # 3. Center dorsal recessed twin-barrel weapon module (behind cockpit)
    bm_add_box(bm, (0.0, 0.48, 0.02), (0.38, 0.20, 0.68), mat=MAT_DARK, bevel=0.025)
    for bx in (-0.09, 0.09):
        bm_add_cylinder(bm, (bx, 0.50, 0.48), 0.045, 0.035, 0.42, segs=10, mat=MAT_DARK)
    bm_add_box(bm, (0.0, 0.52, -0.30), (0.22, 0.08, 0.10), mat=MAT_EMISSIVE)

    # 4. Central swept-back dorsal vertical tail fin (between the two engines)
    fin_base = [(-0.07, -1.65), (0.07, -1.65), (0.06, -0.52), (-0.06, -0.52)]
    bm_add_hull_prism(bm, fin_base, 0.36, 0.72, bevel=0.02, mat=MAT_PRIMARY, taper_top=0.80)
    fin_top = [(-0.05, -1.78), (0.05, -1.78), (0.04, -1.05), (-0.04, -1.05)]
    bm_add_hull_prism(bm, fin_top, 0.66, 1.12, bevel=0.02, mat=MAT_DARK, taper_top=0.72)

    # 5. Swept-back angular delta wings, flanking dorsal twin-barrel cannons & massive twin rear engine nacelles
    for s in (-1, 1):
        # Wide swept delta wing (sharp leading edge, angular tip)
        bm_add_wing(bm, s, 0.42, 2.35, 0.45, -1.10, -0.78, -1.55, 0.0, -0.10, thick=0.14, mat=MAT_PRIMARY)
        # Wing root dark armored intake cheek + glowing side nav slit
        bm_add_box(bm, (s * 0.96, -0.04, 0.25), (0.34, 0.26, 1.12), mat=MAT_DARK, bevel=0.03)
        bm_add_box(bm, (s * 1.14, -0.04, 0.32), (0.06, 0.07, 0.26), mat=MAT_EMISSIVE)
        # Wingtip dark trim & nav light
        bm_add_box(bm, (s * 2.28, -0.09, -1.32), (0.14, 0.08, 0.38), mat=MAT_DARK, bevel=0.015)
        bm_add_box(bm, (s * 2.34, -0.09, -1.32), (0.04, 0.05, 0.16), mat=MAT_EMISSIVE)

        # Flanking dorsal twin-barrel autocannon pod (forward of each engine nacelle)
        bm_add_box(bm, (s * 0.62, 0.24, 0.18), (0.32, 0.24, 0.66), mat=MAT_DARK, bevel=0.025)
        for bx in (-0.06, 0.06):
            bm_add_cylinder(bm, (s * 0.62 + bx, 0.26, 0.68), 0.04, 0.03, 0.52, segs=10, mat=MAT_DARK)
        bm_add_box(bm, (s * 0.62, 0.26, -0.14), (0.18, 0.08, 0.10), mat=MAT_EMISSIVE)

        # Massive heavy cylindrical rear engine nacelle with armored housing & ribbed collar
        bm_add_box(bm, (s * 0.62, 0.16, -0.92), (0.56, 0.44, 1.15), mat=MAT_PRIMARY, bevel=0.05)
        bm_add_cylinder(bm, (s * 0.62, 0.14, -1.48), 0.34, 0.32, 0.62, segs=18, mat=MAT_DARK)
        bm_add_cylinder(bm, (s * 0.62, 0.14, -1.38), 0.36, 0.36, 0.14, segs=18, mat=MAT_PRIMARY)
        bm_add_engine_pod(bm, s * 0.62, 0.14, -1.86, radius=0.31, length=0.72)

    return bm


def build_ship_4_cruiser():
    """Corsair / Bastion — crisp hard-surface angular heavy cruiser."""
    bm = bmesh.new()
    hull = [(-1.45, -2.45), (1.45, -2.45), (1.85, -0.85), (1.25, 1.25), (0.42, 2.85), (-0.42, 2.85), (-1.25, 1.25), (-1.85, -0.85)]
    bm_add_hull_prism(bm, hull, -0.44, 0.42, bevel=0.06, mat=MAT_PRIMARY, taper_top=0.86)
    deck = [(-0.92, -2.15), (0.92, -2.15), (1.05, -0.45), (0.58, 1.25), (-0.58, 1.25), (-1.05, -0.45)]
    bm_add_hull_prism(bm, deck, 0.36, 0.82, bevel=0.05, mat=MAT_DARK, taper_top=0.84)
    bridge = [(-0.88, -1.95), (0.88, -1.95), (0.75, -1.15), (-0.75, -1.15)]
    bm_add_hull_prism(bm, bridge, 0.76, 1.22, bevel=0.04, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_box(bm, (0, 1.04, -1.15), (1.15, 0.12, 0.14), mat=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, 0, 1.20, -1.55, height=0.58)
    bm_add_capital_turret(bm, 0, 0.80, 0.35, scale=1.05, barrels=2)
    bm_add_capital_turret(bm, 0, 0.42, 1.75, scale=0.95, barrels=2)
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.55, 2.55, 0.35, -1.75, -0.85, -2.15, 0.0, -0.10, thick=0.22, mat=MAT_PRIMARY)
        bm_add_box(bm, (s * 1.45, 0.12, 0.15), (0.38, 0.24, 1.75), mat=MAT_DARK, bevel=0.04)
        bm_add_box(bm, (s * 1.62, 0.14, 0.15), (0.08, 0.08, 1.30), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.68, 0.0, -2.48, radius=0.34, length=0.88)
    bm_add_engine_pod(bm, 0.0, -0.02, -2.55, radius=0.38, length=0.92)
    return bm


def build_ship_5_battleship():
    """Colossus — monumental hard-surface battleship (sister class to Aegis Sovereign)."""
    bm = bmesh.new()
    hull = [(-2.15, -3.55), (2.15, -3.55), (2.75, -1.35), (1.85, 1.45), (0.72, 3.85), (-0.72, 3.85), (-1.85, 1.45), (-2.75, -1.35)]
    bm_add_hull_prism(bm, hull, -0.58, 0.54, bevel=0.07, mat=MAT_PRIMARY, taper_top=0.88)
    deck1 = [(-1.35, -3.15), (1.35, -3.15), (1.55, -0.85), (0.95, 1.55), (-0.95, 1.55), (-1.55, -0.85)]
    bm_add_hull_prism(bm, deck1, 0.48, 1.08, bevel=0.06, mat=MAT_DARK, taper_top=0.84)
    bridge = [(-1.25, -2.85), (1.25, -2.85), (1.10, -1.85), (-1.10, -1.85)]
    bm_add_hull_prism(bm, bridge, 1.00, 1.58, bevel=0.05, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_box(bm, (0, 1.38, -1.85), (1.75, 0.14, 0.16), mat=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, -0.65, 1.56, -2.35, height=0.72)
    bm_add_sensor_mast(bm,  0.65, 1.56, -2.35, height=0.60)
    bm_add_capital_turret(bm, 0, 1.04, 0.55, scale=1.35, barrels=3)
    bm_add_capital_turret(bm, 0, 0.54, 2.35, scale=1.25, barrels=3)
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.75, 3.35, 0.55, -2.55, -1.10, -3.05, 0.0, -0.14, thick=0.32, mat=MAT_PRIMARY)
        bm_add_box(bm, (s * 2.15, 0.14, -0.65), (0.55, 0.42, 2.85), mat=MAT_DARK, bevel=0.06)
        bm_add_box(bm, (s * 2.40, 0.16, -0.65), (0.10, 0.12, 2.25), mat=MAT_EMISSIVE)
        bm_add_capital_turret(bm, s * 1.75, 0.54, 0.25, scale=1.15, barrels=3)
        bm_add_engine_pod(bm, s * 1.15,  0.12, -3.60, radius=0.42, length=1.05)
        bm_add_engine_pod(bm, s * 0.52, -0.18, -3.66, radius=0.36, length=0.98)
    return bm


def build_ship_6_explorer():
    """Specter — razor-sharp hard-surface stealth recon craft."""
    bm = bmesh.new()
    hull = [(-0.62, -1.65), (0.62, -1.65), (0.78, -0.35), (0.38, 1.15), (0.08, 2.45), (-0.08, 2.45), (-0.38, 1.15), (-0.78, -0.35)]
    bm_add_hull_prism(bm, hull, -0.20, 0.24, bevel=0.04, mat=MAT_PRIMARY, taper_top=0.80)
    bm_add_box(bm, (0, 0.22, 0.45), (0.34, 0.10, 0.36), mat=MAT_EMISSIVE)
    bm_add_cylinder(bm, (0, 0.28, -0.62), 0.14, 0.12, 0.24, segs=12, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_cylinder(bm, (0, 0.40, -0.62), 0.42, 0.36, 0.08, segs=20, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_sphere(bm, (0, 0.44, -0.62), (0.10, 0.08, 0.10), segs=12, rings=8, mat=MAT_EMISSIVE)
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.25, 2.25, -0.05, -1.15, -1.22, -1.65, 0.0, 0.16, thick=0.12, mat=MAT_DARK)
        bm_add_box(bm, (s * 1.25, 0.08, -1.02), (0.72, 0.05, 0.08), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.32, 0.0, -1.68, radius=0.20, length=0.65)
    return bm


def build_ship_7_hauler():
    """Titan Freighter — heavy hard-surface industrial freighter."""
    bm = bmesh.new()
    spine = [(-0.92, -2.75), (0.92, -2.75), (0.92, 2.65), (0.48, 3.10), (-0.48, 3.10), (-0.92, 2.65)]
    bm_add_hull_prism(bm, spine, -0.46, 0.42, bevel=0.06, mat=MAT_DARK, taper_top=0.90)
    cab = [(-0.85, 1.85), (0.85, 1.85), (0.72, 2.85), (-0.72, 2.85)]
    bm_add_hull_prism(bm, cab, 0.36, 0.88, bevel=0.05, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_box(bm, (0, 0.68, 2.84), (1.05, 0.14, 0.14), mat=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, 0, 0.86, 2.25, height=0.50)
    for z_c in (-1.35, -0.10, 1.15):
        for s in (-1, 1):
            pod = [(s * 0.65, z_c - 0.48), (s * 1.48, z_c - 0.48), (s * 1.48, z_c + 0.48), (s * 0.65, z_c + 0.48)]
            if s < 0: pod = list(reversed(pod))
            bm_add_hull_prism(bm, pod, -0.44, 0.44, bevel=0.05, mat=MAT_PRIMARY, taper_top=0.92)
            bm_add_box(bm, (s * 1.08, 0.44, z_c), (0.52, 0.06, 0.14), mat=MAT_EMISSIVE)
    for s in (-1, 1):
        bm_add_engine_pod(bm, s * 0.62,  0.14, -2.85, radius=0.34, length=0.88)
        bm_add_engine_pod(bm, s * 0.62, -0.24, -2.85, radius=0.28, length=0.84)
    return bm


def bm_add_hull_prism(bm, profile_xz, y_bot, y_top, bevel=0.06, mat=MAT_PRIMARY, taper_top=0.88):
    """
    Create a crisp hard-surface beveled armor hull plate from a 2D (x, z) polygon profile.
    taper_top < 1.0 angles the upper deck inward for real sloped warship glacis armor!
    """
    sub = bmesh.new()
    cx = sum(p[0] for p in profile_xz) / len(profile_xz)
    cz = sum(p[1] for p in profile_xz) / len(profile_xz)
    bot_verts = [sub.verts.new(Vector((x, y_bot, z))) for (x, z) in profile_xz]
    top_verts = [sub.verts.new(Vector((cx + (x - cx) * taper_top, y_top, cz + (z - cz) * taper_top))) for (x, z) in profile_xz]
    n = len(profile_xz)
    sub.faces.new(list(reversed(bot_verts)))
    sub.faces.new(top_verts)
    for i in range(n):
        ni = (i + 1) % n
        sub.faces.new((bot_verts[i], bot_verts[ni], top_verts[ni], top_verts[i]))
    bmesh.ops.recalc_face_normals(sub, faces=sub.faces)
    if bevel > 0.0:
        bmesh.ops.bevel(
            sub,
            geom=list(sub.edges),
            offset=bevel,
            offset_type='OFFSET',
            segments=2,
            profile=0.5,
            affect='EDGES',
        )
    for f in sub.faces:
        f.material_index = mat
        f.smooth = False  # Crisp hard-surface warship armor facets!
    merge_bmesh(bm, sub)
    sub.free()


def bm_add_capital_turret(bm, x, y, z, scale=1.0, barrels=3):
    """Hard-surface angular capital warship turret with recessed mantlet and tapered barrels."""
    # Armored barbette base deeply embedded
    bm_add_cylinder(bm, (x, y - 0.06 * scale, z), 0.24 * scale, 0.20 * scale, 0.22 * scale, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    # Sloped angular turret housing
    prof = [
        (x - 0.20 * scale, z - 0.24 * scale),
        (x + 0.20 * scale, z - 0.24 * scale),
        (x + 0.16 * scale, z + 0.20 * scale),
        (x - 0.16 * scale, z + 0.20 * scale),
    ]
    bm_add_hull_prism(bm, prof, y, y + 0.18 * scale, bevel=0.025 * scale, mat=MAT_PRIMARY, taper_top=0.82)
    # Multi-barrel railgun battery
    offsets = [-0.075 * scale, 0.0, 0.075 * scale] if barrels == 3 else [-0.055 * scale, 0.055 * scale]
    for ox in offsets:
        bm_add_cylinder(bm, (x + ox, y + 0.09 * scale, z + 0.34 * scale), 0.026 * scale, 0.016 * scale, 0.56 * scale, segs=8, mat=MAT_DARK)


def build_ship_8_dreadnought():
    """
    Aegis Sovereign — True hard-surface Capital Dreadnought.
    Sloped angular glacis armor, twin split-prow mandibles flanking a recessed glowing
    Siege Lance accelerator trench, stepped battle-decks, armored Command Citadel,
    6 triple-barrel capital turrets, recessed broadside hangar bays, and 6 armored thruster bells.
    """
    bm = bmesh.new()

    # 1. MAIN LOWER ARMORED KEEL & CORE CHASSIS (wide, sloped angular warship wedge)
    lower_hull = [
        (-2.85, -4.60), ( 2.85, -4.60),
        ( 3.65, -2.20), ( 2.55,  1.20),
        ( 1.25,  4.40), ( 0.48,  5.60),
        (-0.48,  5.60), (-1.25,  4.40),
        (-2.55,  1.20), (-3.65, -2.20),
    ]
    bm_add_hull_prism(bm, lower_hull, -0.72, 0.12, bevel=0.08, mat=MAT_DARK, taper_top=1.02)

    # 2. TWIN SPLIT-PROW ARMORED UPPER MANDIBLE HULLS (leaving deep central Siege Lance trench!)
    for s in (-1, 1):
        mandible = [
            (s * 0.42, -3.90), (s * 2.75, -3.90),
            (s * 3.45, -1.90), (s * 2.40,  1.25),
            (s * 1.28,  4.55), (s * 0.58,  5.85),
            (s * 0.38,  5.85), (s * 0.38,  1.20),
        ]
        if s < 0:
            mandible = list(reversed(mandible))
        bm_add_hull_prism(bm, mandible, 0.02, 0.74, bevel=0.07, mat=MAT_PRIMARY, taper_top=0.90)

        # Raised outer armored glacis shoulder plates
        shoulder = [
            (s * 1.35, -3.60), (s * 2.85, -3.40),
            (s * 3.15, -1.40), (s * 2.15,  1.45),
            (s * 1.15,  2.85), (s * 0.95,  1.20),
        ]
        if s < 0:
            shoulder = list(reversed(shoulder))
        bm_add_hull_prism(bm, shoulder, 0.62, 0.98, bevel=0.05, mat=MAT_DARK, taper_top=0.86)

        # Recessed glowing tactical armor light strips along flanks
        bm_add_box(bm, (s * 3.32, 0.18, -1.85), (0.20, 0.14, 2.85), mat=MAT_EMISSIVE)
        # Recessed illuminated side Hangar Bay slit (shows capital scale!)
        bm_add_box(bm, (s * 2.95, -0.18, 0.25), (0.28, 0.34, 1.55), mat=MAT_DARK)
        bm_add_box(bm, (s * 3.04, -0.18, 0.25), (0.10, 0.18, 1.28), mat=MAT_ENGINE)

        # 2x Heavy Flank Triple-Barrel Capital Turrets per side
        bm_add_capital_turret(bm, s * 1.65, 0.96,  1.05, scale=1.45, barrels=3)
        bm_add_capital_turret(bm, s * 2.25, 0.96, -1.15, scale=1.55, barrels=3)

        # Armored Engine Cowling + 3 massive recessed thruster bells per side (6 total!)
        bm_add_box(bm, (s * 1.75, 0.05, -4.45), (1.85, 1.18, 0.95), mat=MAT_DARK, bevel=0.08)
        bm_add_engine_pod(bm, s * 2.25,  0.18, -4.85, radius=0.44, length=0.90)
        bm_add_engine_pod(bm, s * 1.35,  0.22, -4.92, radius=0.48, length=0.95)
        bm_add_engine_pod(bm, s * 1.80, -0.32, -4.88, radius=0.40, length=0.88)

    # 3. CENTRAL RECESSED SIEGE LANCE ACCELERATOR TRENCH (glowing plasma coils + cross-ribs)
    bm_add_box(bm, (0, 0.18, 1.95), (0.76, 0.30, 6.80), mat=MAT_DARK)
    bm_add_box(bm, (0, 0.36, 2.45), (0.22, 0.12, 6.10), mat=MAT_ENGINE)
    for z_coil in (-0.4, 0.8, 2.0, 3.2, 4.4):
        bm_add_box(bm, (0, 0.44, z_coil), (0.86, 0.12, 0.18), mat=MAT_DARK, bevel=0.02)
        bm_add_box(bm, (0, 0.50, z_coil), (0.34, 0.06, 0.08), mat=MAT_EMISSIVE)

    # 4. STEPPED ARMORED SUPERSTRUCTURE & COMMAND CITADEL TOWER (stern)
    deck1 = [
        (-1.65, -4.15), ( 1.65, -4.15),
        ( 1.85, -1.80), ( 1.15,  0.35),
        (-1.15,  0.35), (-1.85, -1.80),
    ]
    bm_add_hull_prism(bm, deck1, 0.55, 1.28, bevel=0.06, mat=MAT_PRIMARY, taper_top=0.84)

    deck2 = [
        (-1.15, -3.95), ( 1.15, -3.95),
        ( 1.25, -2.25), ( 0.82, -1.10),
        (-0.82, -1.10), (-1.25, -2.25),
    ]
    bm_add_hull_prism(bm, deck2, 1.18, 1.78, bevel=0.05, mat=MAT_DARK, taper_top=0.82)

    # Wide Commanding T-Bridge Tower + Glowing Panoramic Command Visor
    bridge_head = [
        (-1.75, -3.55), ( 1.75, -3.55),
        ( 1.55, -2.55), (-1.55, -2.55),
    ]
    bm_add_hull_prism(bm, bridge_head, 1.68, 2.18, bevel=0.05, mat=MAT_PRIMARY, taper_top=0.88)
    bm_add_box(bm, (0, 1.96, -2.55), (2.45, 0.16, 0.18), mat=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, -1.15, 2.16, -3.05, height=0.85)
    bm_add_sensor_mast(bm,  1.15, 2.16, -3.05, height=0.85)

    # 2x Centerline Heavy Dorsal Siege Turrets (6 triple-barrel turrets total!)
    bm_add_capital_turret(bm, 0, 1.24, -0.35, scale=1.75, barrels=3)
    bm_add_capital_turret(bm, 0, 1.74, -1.75, scale=1.55, barrels=3)

    # Ventral armored keel spine
    bm_add_box(bm, (0, -0.82, -0.95), (1.35, 0.45, 6.20), mat=MAT_DARK, bevel=0.08)

    return bm


def build_ship_9_alien():
    """Mantis Hunter / Alien Stinger — swept tri-blade predator scythe-wing vessel."""
    bm = bmesh.new()
    # Sleek tapered central predator fuselage
    core = [(-0.42, -1.55), (0.42, -1.55), (0.68, -0.35), (0.52, 0.95), (0.14, 2.05), (-0.14, 2.05), (-0.52, 0.95), (-0.68, -0.35)]
    bm_add_hull_prism(bm, core, -0.24, 0.28, bevel=0.04, mat=MAT_PRIMARY, taper_top=0.76)
    # Raised dorsal spine crest + glowing plasma core
    crest = [(-0.14, -1.35), (0.14, -1.35), (0.20, 0.35), (0.08, 1.45), (-0.08, 1.45), (-0.20, 0.35)]
    bm_add_hull_prism(bm, crest, 0.20, 0.68, bevel=0.03, mat=MAT_DARK, taper_top=0.65)
    bm_add_box(bm, (0.0, 0.30, 0.35), (0.36, 0.16, 0.95), mat=MAT_EMISSIVE)
    # Ventral keel blade
    bm_add_hull_prism(bm, [(-0.10, -1.10), (0.10, -1.10), (0.08, 1.15), (-0.08, 1.15)], -0.58, -0.18, bevel=0.02, mat=MAT_DARK, taper_top=0.80)
    # Forward-swept scythe wings + side plasma stingers
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.45, 2.25, 0.20, -0.95, 1.65, 0.55, 0.02, -0.12, thick=0.14, mat=MAT_PRIMARY)
        bm_add_box(bm, (s * 1.45, -0.05, 0.55), (0.26, 0.18, 1.25), mat=MAT_DARK, bevel=0.02)
        bm_add_box(bm, (s * 1.45, -0.05, 1.12), (0.12, 0.10, 0.38), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.44, 0.0, -1.52, radius=0.22, length=0.68)
    bm_add_engine_pod(bm, 0.0, 0.02, -1.60, radius=0.26, length=0.72)
    return bm


def build_ship_10_pirate_frigate():
    """Onyx Fang / Cinder Fang — aggressive forward-swept twin-mandible pirate interceptor."""
    bm = bmesh.new()
    # Compact angular rear body
    body = [(-0.85, -1.55), (0.85, -1.55), (1.05, -0.25), (0.72, 0.65), (-0.72, 0.65), (-1.05, -0.25)]
    bm_add_hull_prism(bm, body, -0.28, 0.30, bevel=0.04, mat=MAT_PRIMARY, taper_top=0.82)
    # Armored cockpit hump + glowing crimson slit visor
    cockpit = [(-0.42, -0.95), (0.42, -0.95), (0.34, 0.45), (-0.34, 0.45)]
    bm_add_hull_prism(bm, cockpit, 0.24, 0.54, bevel=0.03, mat=MAT_DARK, taper_top=0.72)
    bm_add_box(bm, (0.0, 0.38, 0.40), (0.54, 0.10, 0.18), mat=MAT_EMISSIVE)
    # Twin long serrated forward mandible prongs (distinctive fork silhouette!)
    for s in (-1, 1):
        prong = [(s * 0.42, -0.40), (s * 0.98, -0.40), (s * 0.88, 1.35), (s * 0.48, 2.25), (s * 0.34, 1.95)]
        if s < 0: prong = list(reversed(prong))
        bm_add_hull_prism(bm, prong, -0.22, 0.22, bevel=0.03, mat=MAT_PRIMARY, taper_top=0.84)
        # Inner glowing weapon rail on each mandible
        bm_add_box(bm, (s * 0.46, 0.02, 1.15), (0.14, 0.12, 1.25), mat=MAT_EMISSIVE)
        # Stubby aggressive side stabilizer fins
        bm_add_wing(bm, s, 0.85, 1.75, -0.15, -1.25, -0.55, -1.45, 0.0, 0.16, thick=0.14, mat=MAT_DARK)
        bm_add_engine_pod(bm, s * 0.52, 0.0, -1.52, radius=0.28, length=0.72)
    return bm


def build_ship_11_pirate_cruiser():
    """Ravager / Void-Reaver — brutalist hammerhead pirate gunship cruiser with broadside sponsons."""
    bm = bmesh.new()
    # Heavy central spine hull
    spine = [(-0.92, -2.65), (0.92, -2.65), (1.12, -0.45), (0.88, 1.65), (-0.88, 1.65), (-1.12, -0.45)]
    bm_add_hull_prism(bm, spine, -0.48, 0.50, bevel=0.06, mat=MAT_PRIMARY, taper_top=0.86)
    # Wide armored hammerhead prow across the front!
    prow = [(-2.15, 1.25), (2.15, 1.25), (1.85, 2.55), (-1.85, 2.55)]
    bm_add_hull_prism(bm, prow, -0.38, 0.42, bevel=0.06, mat=MAT_DARK, taper_top=0.88)
    bm_add_box(bm, (0.0, 0.04, 2.48), (2.85, 0.16, 0.18), mat=MAT_EMISSIVE)
    # Raised armored bridge citadel & dorsal gun battery
    bridge = [(-0.68, -2.05), (0.68, -2.05), (0.58, -0.75), (-0.58, -0.75)]
    bm_add_hull_prism(bm, bridge, 0.42, 1.05, bevel=0.04, mat=MAT_PRIMARY, taper_top=0.80)
    bm_add_box(bm, (0.0, 0.82, -0.78), (0.86, 0.12, 0.16), mat=MAT_EMISSIVE)
    bm_add_capital_turret(bm, 0.0, 0.46, 0.45, scale=0.95, barrels=2)
    # Heavy broadside weapon sponsons & triple rear thrusters
    for s in (-1, 1):
        bm_add_box(bm, (s * 1.28, 0.02, -0.45), (0.72, 0.54, 2.15), mat=MAT_DARK, bevel=0.05)
        bm_add_box(bm, (s * 1.56, 0.02, -0.45), (0.14, 0.18, 1.55), mat=MAT_EMISSIVE)
        bm_add_capital_turret(bm, s * 1.25, 0.28, -0.45, scale=0.78, barrels=2)
        bm_add_engine_pod(bm, s * 0.72, 0.0, -2.62, radius=0.38, length=0.95)
    bm_add_engine_pod(bm, 0.0, 0.02, -2.68, radius=0.44, length=1.02)
    return bm


def build_ship_12_pirate_dread():
    """Abyssal Dreadnought — colossal spiked obsidian siege fortress with twin ram prows."""
    bm = bmesh.new()
    # Massive central fortress hull
    core = [(-2.15, -4.40), (2.15, -4.40), (2.55, -1.20), (2.10, 2.40), (-2.10, 2.40), (-2.55, -1.20)]
    bm_add_hull_prism(bm, core, -1.05, 1.05, bevel=0.10, mat=MAT_PRIMARY, taper_top=0.86)
    # Towering stepped citadel superstructure
    cit1 = [(-1.45, -3.55), (1.45, -3.55), (1.35, 0.85), (-1.35, 0.85)]
    bm_add_hull_prism(bm, cit1, 0.92, 1.85, bevel=0.08, mat=MAT_DARK, taper_top=0.84)
    cit2 = [(-0.95, -3.15), (0.95, -3.15), (0.82, -1.35), (-0.82, -1.35)]
    bm_add_hull_prism(bm, cit2, 1.72, 2.55, bevel=0.06, mat=MAT_PRIMARY, taper_top=0.80)
    bm_add_box(bm, (0.0, 2.18, -1.38), (1.28, 0.20, 0.22), mat=MAT_EMISSIVE)
    # Exposed molten furnace core down the dorsal center
    bm_add_box(bm, (0.0, 1.45, 0.85), (0.72, 0.42, 2.45), mat=MAT_EMISSIVE)
    # Twin massive forward siege ram prows + broadside armor wings + 4 capital turrets
    for s in (-1, 1):
        ram = [(s * 0.72, 1.65), (s * 2.05, 1.65), (s * 1.72, 4.85), (s * 0.85, 5.25)]
        if s < 0: ram = list(reversed(ram))
        bm_add_hull_prism(bm, ram, -0.78, 0.78, bevel=0.08, mat=MAT_PRIMARY, taper_top=0.82)
        bm_add_box(bm, (s * 1.32, 0.0, 3.65), (0.34, 0.45, 2.65), mat=MAT_EMISSIVE)
        # Heavy spiked broadside armor sponsons
        bm_add_wing(bm, s, 2.10, 3.95, 1.25, -3.25, -0.45, -3.65, 0.0, -0.15, thick=0.68, mat=MAT_DARK)
        bm_add_capital_turret(bm, s * 1.45, 0.95, 1.45, scale=1.35, barrels=3)
        bm_add_capital_turret(bm, s * 1.85, 0.95, -1.65, scale=1.35, barrels=3)
        bm_add_engine_pod(bm, s * 1.45, 0.0, -4.35, radius=0.68, length=1.45)
    bm_add_engine_pod(bm, 0.0, 0.0, -4.42, radius=0.82, length=1.55)
    return bm


def build_ship_13_cryo_barge():
    """Frostbite Cryo-Barge — heavy industrial cobalt/gunmetal ice harvester matching Frostbite.png."""
    bm = bmesh.new()

    # 1. Main heavy rectangular armored barge fuselage + stepped dorsal spine
    bm_add_box(bm, (0.0, 0.0, -0.15), (1.72, 0.86, 3.10), mat=MAT_PRIMARY, bevel=0.08)
    bm_add_box(bm, (0.0, 0.42, 0.15), (0.96, 0.24, 2.35), mat=MAT_DARK, bevel=0.05)

    # 2. Forward blunt armored nose prow with recessed cyan visor light
    bm_add_box(bm, (0.0, 0.04, 1.52), (0.86, 0.62, 0.56), mat=MAT_DARK, bevel=0.06)
    bm_add_box(bm, (0.0, 0.08, 1.81), (0.38, 0.09, 0.05), mat=MAT_ENGINE)

    # 3. Raised central command bridge / cockpit cabin + rear comm antenna masts
    bm_add_box(bm, (0.0, 0.68, -0.18), (0.92, 0.40, 0.92), mat=MAT_PRIMARY, bevel=0.06)
    bm_add_box(bm, (0.0, 0.72, 0.29), (0.70, 0.16, 0.08), mat=MAT_DARK, bevel=0.02)
    bm_add_box(bm, (0.0, 0.56, 0.29), (0.44, 0.06, 0.05), mat=MAT_ENGINE)
    # Comm antenna masts solidly embedded into dorsal spine behind bridge
    bm_add_cylinder(bm, (0.20, 0.72, -0.78), 0.032, 0.014, 0.62, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_cylinder(bm, (-0.12, 0.68, -0.88), 0.026, 0.012, 0.44, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)

    # 4. Left & right heavy armored side sponsons, structural ribs, cryo barrels, glowing rings, and U-shaped cryo claws
    for s in (-1, 1):
        # Heavy side sponson hull pods
        bm_add_box(bm, (s * 1.06, -0.02, -0.10), (0.52, 0.78, 2.85), mat=MAT_PRIMARY, bevel=0.07)
        # Armored rib bands wrapping the side pods
        for rz in (-1.10, -0.35, 0.40, 1.05):
            bm_add_box(bm, (s * 1.08, 0.0, rz), (0.58, 0.84, 0.22), mat=MAT_DARK, bevel=0.03)
        # Subtle cyan side running lights embedded into side pods
        bm_add_box(bm, (s * 1.29, 0.08, 0.10), (0.10, 0.07, 0.28), mat=MAT_ENGINE)
        bm_add_box(bm, (s * 1.29, -0.16, -1.25), (0.10, 0.07, 0.18), mat=MAT_ENGINE)

        # Massive forward cylindrical cryo-emitter barrel
        bx = s * 0.88
        bm_add_cylinder(bm, (bx, -0.04, 1.56), 0.30, 0.27, 0.68, segs=16, mat=MAT_DARK)
        # Glowing cyan cryo-accelerator collar ring around barrel tip
        bm_add_torus(bm, (bx, -0.04, 1.88), 0.26, 0.065, major_segs=20, minor_segs=8, axis='Z', mat=MAT_ENGINE)

        # Twin frost-encrusted U-shaped cryo-claw jaws extending forward from barrel
        bm_add_box(bm, (bx, -0.04, 2.02), (0.52, 0.42, 0.24), mat=MAT_PRIMARY, bevel=0.04)
        # Left & right prongs of each U-shaped claw
        bm_add_box(bm, (bx - 0.20, -0.04, 2.38), (0.14, 0.38, 0.68), mat=MAT_PRIMARY, bevel=0.03)
        bm_add_box(bm, (bx + 0.20, -0.04, 2.38), (0.14, 0.38, 0.68), mat=MAT_PRIMARY, bevel=0.03)
        # Bottom tray of U-claw
        bm_add_box(bm, (bx, -0.20, 2.36), (0.46, 0.10, 0.62), mat=MAT_DARK, bevel=0.02)
        # Glowing cyan cryo-harvesting energy bar across the open jaw tips
        bm_add_box(bm, (bx, -0.06, 2.68), (0.34, 0.06, 0.06), mat=MAT_ENGINE)

        # Rear heavy engine nacelles
        bm_add_engine_pod(bm, s * 0.68, -0.04, -1.85, radius=0.34, length=0.72)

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
