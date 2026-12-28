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
    """Studio-grade engine nacelle: armored shroud, intake collar, radial cooling fins, stepped bell & glowing plasma core."""
    # Main armored outer cowling
    bm_add_cylinder(bm, (x, y, z), radius * 0.94, radius * 1.06, length, segs=18, rot=(0, 0, 0), mat=mat_shell)
    # Forward armored intake collar ring
    bm_add_cylinder(bm, (x, y, z + length * 0.36), radius * 1.12, radius * 1.04, length * 0.16, segs=18, rot=(0, 0, 0), mat=MAT_PRIMARY)
    # Mid-body structural reinforcement band
    bm_add_cylinder(bm, (x, y, z - length * 0.08), radius * 1.08, radius * 1.08, length * 0.12, segs=18, rot=(0, 0, 0), mat=MAT_PRIMARY)
    # 4 radial cooling louver fins / gimbal actuator struts around nacelle
    for k in range(4):
        ang = k * (math.pi * 0.5) + math.pi * 0.25
        fx = x + math.cos(ang) * radius * 0.96
        fy = y + math.sin(ang) * radius * 0.96
        bm_add_box(bm, (fx, fy, z - length * 0.05), (radius * 0.22, radius * 0.16, length * 0.68), rot=(0, 0, ang), mat=MAT_DARK, bevel=radius * 0.03)
    # Stepped inner thruster exhaust bell
    bm_add_cylinder(bm, (x, y, z - length * 0.46), radius * 0.80, radius * 0.92, length * 0.22, segs=18, rot=(0, 0, 0), mat=MAT_PRIMARY)
    # Recessed dark nozzle lip
    bm_add_cylinder(bm, (x, y, z - length * 0.54), radius * 0.74, radius * 0.80, length * 0.08, segs=18, rot=(0, 0, 0), mat=MAT_DARK)
    # Glowing plasma thruster core + bright inner injector cone
    bm_add_cylinder(bm, (x, y, z - length * 0.53), radius * 0.66, radius * 0.66, 0.08, segs=18, rot=(0, 0, 0), mat=MAT_ENGINE)
    bm_add_cylinder(bm, (x, y, z - length * 0.50), radius * 0.24, radius * 0.08, 0.14, segs=12, rot=(0, 0, 0), mat=MAT_DARK)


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
    src.verts.index_update()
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


def finalize_and_export(name, bm, mats, col, display_offset=(0, 0, 0), export_vfmesh=True):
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

    if export_vfmesh:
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
        print(f"Exported {name}.vfmesh ({vert_count} verts, {len(payload) // 1024} KB)")

    obj = bpy.data.objects.new(name, mesh)
    # Place in .blend scene (convert Y-up to Blender Z-up for nice viewport preview)
    obj.rotation_euler = (math.radians(90), 0, 0)
    obj.location = display_offset
    col.objects.link(obj)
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
    """Multi-tiered comms/radar sensor mast with armored base, yardarms, transceiver fins & beacon tip."""
    # Armored base housing solidly seated into hull
    bm_add_box(bm, (x, y + height * 0.04, z), (0.14, 0.14, 0.16), mat=MAT_DARK, bevel=0.015)
    # Main swept mast spire
    bm_add_cylinder(bm, (x, y + height * 0.44, z - height * 0.04), 0.042, 0.015, height + 0.14, segs=10, rot=(math.radians(90) - 0.14, 0, 0), mat=MAT_DARK)
    # Lower horizontal radar yardarm + winglet tips
    bm_add_box(bm, (x, y + height * 0.56, z - height * 0.06), (height * 0.52, 0.032, 0.036), mat=MAT_PRIMARY, bevel=0.006)
    bm_add_box(bm, (x, y + height * 0.56, z - height * 0.04), (height * 0.18, 0.06, 0.08), mat=MAT_DARK, bevel=0.01)
    # Upper secondary crossbar
    bm_add_box(bm, (x, y + height * 0.76, z - height * 0.08), (height * 0.30, 0.026, 0.028), mat=MAT_PRIMARY, bevel=0.005)
    # Glowing navigation/comms beacon tip
    bm_add_sphere(bm, (x, y + height * 0.94, z - height * 0.10), (0.040, 0.040, 0.040), segs=10, rings=6, mat=MAT_EMISSIVE)


def bm_add_ciws_turret(bm, x, y, z, scale=1.0, flip_y=False):
    """Compact point-defense CIWS / flak turret (can mount dorsally or ventrally)."""
    dy = -1.0 if flip_y else 1.0
    bm_add_cylinder(bm, (x, y - dy * 0.03 * scale, z), 0.11 * scale, 0.09 * scale, 0.12 * scale, segs=10, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_box(bm, (x, y + dy * 0.05 * scale, z), (0.14 * scale, 0.10 * scale, 0.16 * scale), mat=MAT_PRIMARY, bevel=0.015 * scale)
    for bx in (-0.032 * scale, 0.032 * scale):
        bm_add_cylinder(bm, (x + bx, y + dy * 0.06 * scale, z + 0.14 * scale), 0.014 * scale, 0.010 * scale, 0.22 * scale, segs=8, mat=MAT_DARK)


def bm_add_vls_bank(bm, x, y, z, cols=2, rows=4, cell_size=0.14, mat_frame=MAT_DARK):
    """Recessed vertical-launch missile silo grid (VLS cells) embedded into a warship deck."""
    step = cell_size * 1.18
    w = cols * step + cell_size * 0.35
    l = rows * step + cell_size * 0.35
    bm_add_box(bm, (x, y, z), (w, 0.09, l), mat=mat_frame, bevel=0.015)
    for r in range(rows):
        for c in range(cols):
            cx = x + (c - (cols - 1) * 0.5) * step
            cz = z + (r - (rows - 1) * 0.5) * step
            bm_add_box(bm, (cx, y + 0.032, cz), (cell_size * 0.82, 0.045, cell_size * 0.82), mat=MAT_PRIMARY, bevel=0.008)
    # Subtle emissive status strip along side of VLS bank
    bm_add_box(bm, (x, y + 0.035, z + l * 0.42), (w * 0.72, 0.04, 0.035), mat=MAT_EMISSIVE)


def bm_add_radiator_bank(bm, x, y, z, width, height, length, fins=5, axis='Z', mat_frame=MAT_DARK, mat_fin=MAT_PRIMARY):
    """Recessed cooling louver / radiator fin array."""
    bm_add_box(bm, (x, y, z), (width, height, length), mat=mat_frame, bevel=0.015)
    for i in range(fins):
        t = (i / max(1, fins - 1)) - 0.5 if fins > 1 else 0.0
        if axis == 'Z':
            fz = z + t * (length * 0.78)
            bm_add_box(bm, (x, y + height * 0.28, fz), (width * 0.86, height * 0.62, length / (fins * 2.1)), mat=mat_fin, bevel=0.006)
        else:
            fx = x + t * (width * 0.78)
            bm_add_box(bm, (fx, y + height * 0.28, z), (width / (fins * 2.1), height * 0.62, length * 0.86), mat=mat_fin, bevel=0.006)


def bm_add_rcs_pod(bm, x, y, z, scale=1.0):
    """Maneuvering thruster cluster (RCS block) with twin micro-nozzles."""
    bm_add_box(bm, (x, y, z), (0.16 * scale, 0.12 * scale, 0.18 * scale), mat=MAT_DARK, bevel=0.015 * scale)
    bm_add_cylinder(bm, (x, y + 0.04 * scale, z), 0.036 * scale, 0.024 * scale, 0.08 * scale, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    bm_add_cylinder(bm, (x, y - 0.04 * scale, z), 0.036 * scale, 0.024 * scale, 0.08 * scale, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)


def bm_add_bridge_visor(bm, x, y, z, width, height, depth=0.14, mullions=3, mat_glow=MAT_EMISSIVE):
    """Recessed panoramic command bridge visor with armored frame mullions."""
    # Armored eyebrow brow & sill solidly fused into visor frame
    bm_add_box(bm, (x, y + height * 0.46, z), (width + 0.08, height * 0.42, depth + 0.04), mat=MAT_DARK, bevel=0.015)
    bm_add_box(bm, (x, y - height * 0.46, z), (width + 0.08, height * 0.42, depth + 0.04), mat=MAT_DARK, bevel=0.015)
    # Glowing panoramic glass band
    bm_add_box(bm, (x, y, z), (width, height, depth), mat=mat_glow)
    # Vertical armored window mullions
    for i in range(mullions):
        mx = x + ((i + 1) / (mullions + 1) - 0.5) * width
        bm_add_box(bm, (mx, y, z + depth * 0.10), (0.045, height * 1.15, depth * 0.92), mat=MAT_DARK, bevel=0.006)


def bm_add_ventral_keel_ribs(bm, x, y_bot, z_start, z_end, width, height, count=5):
    """Armored ventral keel spine with transverse structural ribs."""
    length = abs(z_end - z_start)
    zc = (z_start + z_end) * 0.5
    bm_add_box(bm, (x, y_bot, zc), (width * 0.65, height, length), mat=MAT_DARK, bevel=0.025)
    for i in range(count):
        t = i / max(1, count - 1)
        rz = z_start + t * (z_end - z_start)
        bm_add_box(bm, (x, y_bot - height * 0.15, rz), (width, height * 0.72, max(0.14, length / (count * 3.2))), mat=MAT_PRIMARY, bevel=0.015)


def bm_add_armor_plates(bm, x, y, z_start, z_end, width, height, count=4, gap=0.14, mat_plate=MAT_PRIMARY, mat_seam=MAT_DARK):
    """Layered stepped armor hull plates with inset dark expansion seams & bolt strips."""
    total_len = abs(z_end - z_start)
    zc = (z_start + z_end) * 0.5
    # Dark recessed backing channel solidly seated into hull
    bm_add_box(bm, (x, y - height * 0.35, zc), (width * 0.96, height * 0.9, total_len), mat=mat_seam, bevel=0.012)
    seg_len = (total_len - gap * max(0, count - 1)) / max(1, count)
    for i in range(count):
        pz = min(z_start, z_end) + seg_len * 0.5 + i * (seg_len + gap)
        # Slightly alternating plate heights for authentic multi-piece aerospace armor
        h_mod = height * (1.0 if i % 2 == 0 else 0.82)
        bm_add_box(bm, (x, y + h_mod * 0.15, pz), (width, h_mod, seg_len), mat=mat_plate, bevel=min(0.018, h_mod * 0.25))


def bm_add_conduit_bundle(bm, x, y, z_start, z_end, radius=0.028, pipes=2, spacing=0.075, clamps=4, mat_pipe=MAT_DARK, mat_clamp=MAT_PRIMARY):
    """Exposed mechanical fuel/coolant conduit pipes with periodic armored clamp brackets."""
    length = abs(z_end - z_start)
    zc = (z_start + z_end) * 0.5
    for p in range(pipes):
        px = x + (p - (pipes - 1) * 0.5) * spacing
        bm_add_cylinder(bm, (px, y, zc), radius, radius, length, segs=8, mat=mat_pipe)
    span_w = max(spacing * pipes + radius * 1.6, radius * 3.2)
    for i in range(clamps):
        t = (i + 0.5) / max(1, clamps)
        cz = min(z_start, z_end) + t * length
        bm_add_box(bm, (x, y - radius * 0.15, cz), (span_w, radius * 2.4, max(0.05, radius * 2.2)), mat=mat_clamp, bevel=radius * 0.25)


def bm_add_airlock_hatch(bm, x, y, z, scale=1.0, axis='Y', mat_frame=MAT_DARK, mat_door=MAT_PRIMARY):
    """Recessed circular docking collar / airlock hatch with outer ring, inner bulkhead door & status beacon."""
    rot = (math.radians(90), 0, 0) if axis == 'Y' else (0, math.radians(90), 0)
    bm_add_cylinder(bm, (x, y, z), 0.18 * scale, 0.15 * scale, 0.10 * scale, segs=12, rot=rot, mat=mat_frame)
    bm_add_cylinder(bm, (x, y, z), 0.12 * scale, 0.11 * scale, 0.12 * scale, segs=12, rot=rot, mat=mat_door)
    # Cross-brace locking bar
    if axis == 'Y':
        bm_add_box(bm, (x, y + 0.055 * scale, z), (0.20 * scale, 0.025 * scale, 0.035 * scale), mat=mat_frame, bevel=0.005 * scale)
        bm_add_box(bm, (x + 0.14 * scale, y + 0.045 * scale, z), (0.03 * scale, 0.025 * scale, 0.045 * scale), mat=MAT_EMISSIVE)
    else:
        bm_add_box(bm, (x, y, z), (0.13 * scale, 0.035 * scale, 0.20 * scale), mat=mat_frame, bevel=0.005 * scale)


def bm_add_intake_grille(bm, x, y, z, width, height, depth, slats=4, mat_frame=MAT_DARK, mat_slat=MAT_PRIMARY):
    """Armored forward/side heat-exchanger intake housing with recessed horizontal louver slats."""
    bm_add_box(bm, (x, y, z), (width, height, depth), mat=mat_frame, bevel=0.018)
    for i in range(slats):
        t = (i / max(1, slats - 1)) - 0.5 if slats > 1 else 0.0
        sy = y + t * (height * 0.65)
        bm_add_box(bm, (x, sy, z + depth * 0.16), (width * 0.84, height / (slats * 2.3), depth * 0.78), mat=mat_slat, bevel=0.004)


def bm_add_sensor_blister(bm, x, y, z, scale=1.0, flip_y=False, mat_glow=MAT_ENGINE):
    """Low-profile optical/targeting sensor blister pod with glowing lens eye."""
    dy = -1.0 if flip_y else 1.0
    bm_add_box(bm, (x, y, z), (0.16 * scale, 0.10 * scale, 0.24 * scale), mat=MAT_DARK, bevel=0.018 * scale)
    bm_add_sphere(bm, (x, y + dy * 0.04 * scale, z + 0.06 * scale), (0.06 * scale, 0.045 * scale, 0.07 * scale), segs=10, rings=6, mat=mat_glow)


def bm_add_wing_greebles(bm, side, x_inner, x_outer, y_surf, z_mid, chord, scale=1.0):
    """Fine mechanical wing details: actuator fairings, flap hinges, armor strake & recessed trim."""
    xm = side * (x_inner + x_outer) * 0.5
    # 2 aerodynamic flap-actuator fairings along the wing
    for frac in (0.35, 0.72):
        fx = side * (x_inner + (x_outer - x_inner) * frac)
        bm_add_box(bm, (fx, y_surf + 0.02 * scale, z_mid - chord * 0.12), (0.07 * scale, 0.06 * scale, chord * 0.58), mat=MAT_DARK, bevel=0.012 * scale)
        bm_add_cylinder(bm, (fx, y_surf + 0.03 * scale, z_mid + chord * 0.05), 0.022 * scale, 0.016 * scale, chord * 0.42, segs=8, mat=MAT_PRIMARY)
    # Recessed mid-wing inspection hatch
    bm_add_box(bm, (xm, y_surf + 0.015 * scale, z_mid), (abs(x_outer - x_inner) * 0.32, 0.035 * scale, chord * 0.28), mat=MAT_DARK, bevel=0.008 * scale)


def bm_add_cargo_pod(bm, x, y, z, w, h, l, mat_body=MAT_PRIMARY, mat_glow=MAT_EMISSIVE):
    """Heavily detailed ribbed industrial cargo container with corner bumpers & status light."""
    bm_add_box(bm, (x, y, z), (w, h, l), mat=mat_body, bevel=0.04)
    # Heavy dark end-frame bumper collars
    for sz in (-l * 0.40, 0.0, l * 0.40):
        bm_add_box(bm, (x, y, z + sz), (w + 0.06, h + 0.06, l * 0.12), mat=MAT_DARK, bevel=0.018)
    # Dorsal & lateral status bars
    bm_add_box(bm, (x, y + h * 0.50, z), (w * 0.55, 0.05, l * 0.18), mat=mat_glow)
    bm_add_box(bm, (x + (w * 0.50 if x >= 0 else -w * 0.50), y, z), (0.05, h * 0.24, l * 0.52), mat=mat_glow)


def bm_add_mining_arm(bm, x, y, z, length=1.15, radius=0.20, mat_glow=MAT_EMISSIVE):
    """Articulated industrial plasma-bore mining boom with hydraulic housing, focusing collars & glowing emitter."""
    # Heavy armored rear housing
    bm_add_box(bm, (x, y, z - length * 0.28), (radius * 1.9, radius * 1.7, length * 0.42), mat=MAT_DARK, bevel=0.025)
    # Main cylindrical bore barrel
    bm_add_cylinder(bm, (x, y, z + length * 0.06), radius * 0.92, radius * 0.68, length * 0.85, segs=14, mat=MAT_PRIMARY)
    # Focusing collar rings
    for fz in (0.12, 0.34):
        bm_add_cylinder(bm, (x, y, z + length * fz), radius * 1.05, radius * 1.05, length * 0.09, segs=14, mat=MAT_DARK)
    # Glowing emitter lens tip
    bm_add_cylinder(bm, (x, y, z + length * 0.50), radius * 0.62, radius * 0.40, length * 0.18, segs=12, mat=mat_glow)


def build_ship_0_corvette():
    """Drifter Mk I — studio-grade hard-surface beveled utility corvette (layered armor, mullioned bridge, ventral keel, RCS, wing hardpoints)."""
    bm = bmesh.new()
    # 1. Primary hull chassis + ventral armored keel & ribs
    hull = [(-0.78, -1.55), (0.78, -1.55), (1.05, -0.45), (0.58, 0.95), (0.18, 1.85), (-0.18, 1.85), (-0.58, 0.95), (-1.05, -0.45)]
    bm_add_hull_prism(bm, hull, -0.26, 0.24, bevel=0.05, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_ventral_keel_ribs(bm, 0.0, -0.28, -1.25, 1.15, 0.62, 0.14, count=5)
    # Forward armored prow nose-cap & chin sensor dome
    nose = [(-0.24, 1.15), (0.24, 1.15), (0.16, 1.86), (-0.16, 1.86)]
    bm_add_hull_prism(bm, nose, -0.18, 0.26, bevel=0.03, mat=MAT_DARK, taper_top=0.82)
    bm_add_box(bm, (0.0, 0.26, 1.38), (0.26, 0.05, 0.42), mat=MAT_PRIMARY, bevel=0.012)
    bm_add_cylinder(bm, (0.0, -0.22, 1.25), 0.12, 0.08, 0.14, segs=12, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_sphere(bm, (0.0, -0.28, 1.25), (0.07, 0.05, 0.07), segs=10, rings=6, mat=MAT_EMISSIVE)

    # 2. Stepped dorsal superstructure, radiator bank, mullioned bridge & dorsal turret
    deck = [(-0.48, -1.35), (0.48, -1.35), (0.55, -0.20), (0.28, 0.75), (-0.28, 0.75), (-0.55, -0.20)]
    bm_add_hull_prism(bm, deck, 0.18, 0.44, bevel=0.04, mat=MAT_DARK, taper_top=0.84)
    # Raised dorsal armor spine plates, conduit runs & docking hatch
    bm_add_armor_plates(bm, 0.0, 0.44, -0.58, 0.62, 0.46, 0.06, count=4, gap=0.06)
    bm_add_bridge_visor(bm, 0.0, 0.36, 0.68, 0.46, 0.09, depth=0.14, mullions=3)
    bm_add_radiator_bank(bm, 0.0, 0.44, -0.82, 0.44, 0.06, 0.48, fins=5)
    bm_add_airlock_hatch(bm, 0.0, 0.24, 1.05, scale=0.82, axis='Y')
    bm_add_sensor_blister(bm, 0.0, 0.25, 1.56, scale=0.75, mat_glow=MAT_ENGINE)
    bm_add_capital_turret(bm, 0, 0.42, -0.18, scale=0.68, barrels=2)
    bm_add_sensor_mast(bm, 0, 0.42, -1.12, height=0.44)

    # 3. Wings, intake cheek cowlings, underwing hardpoints, RCS pods & twin detailed engines
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.35, 1.72, 0.20, -1.25, -0.48, -1.45, 0.0, -0.06, thick=0.14, mat=MAT_PRIMARY)
        bm_add_wing_greebles(bm, s, 0.72, 1.55, 0.04, -0.82, 0.85, scale=0.78)
        bm_add_conduit_bundle(bm, s * 0.44, 0.24, -1.25, 0.55, radius=0.022, pipes=2, spacing=0.06, clamps=4)
        # Wing-root armored intake cowling, louver grille & glowing strip
        bm_add_box(bm, (s * 1.02, 0.04, -0.25), (0.24, 0.18, 1.38), mat=MAT_DARK, bevel=0.03)
        bm_add_intake_grille(bm, s * 1.02, 0.04, 0.42, 0.20, 0.14, 0.14, slats=3)
        bm_add_box(bm, (s * 1.02, 0.13, 0.10), (0.07, 0.04, 0.68), mat=MAT_EMISSIVE)
        # Wing surface armor plate & underwing weapon pylon
        bm_add_box(bm, (s * 1.28, 0.05, -0.78), (0.42, 0.06, 0.56), mat=MAT_DARK, bevel=0.015)
        bm_add_box(bm, (s * 1.28, -0.12, -0.68), (0.14, 0.12, 0.44), mat=MAT_DARK, bevel=0.015)
        bm_add_cylinder(bm, (s * 1.28, -0.16, -0.58), 0.045, 0.032, 0.52, segs=10, mat=MAT_PRIMARY)
        # Wingtip nav housing & RCS maneuvering pod
        bm_add_box(bm, (s * 1.66, -0.05, -1.12), (0.12, 0.08, 0.44), mat=MAT_DARK, bevel=0.015)
        bm_add_box(bm, (s * 1.72, -0.05, -1.12), (0.04, 0.04, 0.18), mat=MAT_EMISSIVE)
        bm_add_rcs_pod(bm, s * 0.54, 0.02, 0.85, scale=0.75)
        bm_add_engine_pod(bm, s * 0.44, 0.0, -1.55, radius=0.23, length=0.66)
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
    # Recessed panoramic bridge visor with mullions + roof radiator vents
    bm_add_bridge_visor(bm, 0.0, 0.85, -0.48, 0.50, 0.09, depth=0.12, mullions=3)
    bm_add_radiator_bank(bm, 0.0, 0.96, -0.92, 0.38, 0.06, 0.42, fins=4)
    # Ventral ore-hopper chute, dorsal airlock, sensor blister & industrial piping conduits
    bm_add_box(bm, (0.0, -0.58, 0.20), (0.68, 0.14, 1.25), mat=MAT_PRIMARY, bevel=0.03)
    bm_add_airlock_hatch(bm, 0.0, 0.62, 1.42, scale=0.95, axis='Y')
    bm_add_sensor_blister(bm, 0.0, 0.38, 1.85, scale=0.85, mat_glow=MAT_ENGINE)
    for s in (-1, 1):
        bm_add_conduit_bundle(bm, s * 0.42, 0.60, -0.35, 1.18, radius=0.028, pipes=2, spacing=0.075, clamps=5)
        bm_add_intake_grille(bm, s * 1.06, 0.08, 1.12, 0.32, 0.24, 0.16, slats=4)
        bm_add_rcs_pod(bm, s * 0.86, 0.22, 1.25, scale=0.75)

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
    """Excavator / Vanguard / Sovereign Bore — MASSIVE studio-grade industrial mining juggernaut."""
    bm = bmesh.new()
    # 1. Main hull core + heavy ventral keel & ore-bay ribs
    core = [(-1.55, -3.10), (1.55, -3.10), (1.85, -0.80), (1.45, 1.80), (0.85, 2.95), (-0.85, 2.95), (-1.45, 1.80), (-1.85, -0.80)]
    bm_add_hull_prism(bm, core, -0.62, 0.58, bevel=0.08, mat=MAT_PRIMARY, taper_top=0.88)
    bm_add_ventral_keel_ribs(bm, 0.0, -0.66, -2.55, 2.35, 1.85, 0.24, count=7)

    # 2. Stepped industrial refinery deck, twin ore-processing silos, overhead pipe gantry & radiators
    deck = [(-1.05, -2.75), (1.05, -2.75), (1.15, -0.60), (0.78, 1.25), (-0.78, 1.25), (-1.15, -0.60)]
    bm_add_hull_prism(bm, deck, 0.50, 1.15, bevel=0.06, mat=MAT_DARK, taper_top=0.84)
    # Forward central refinery hopper + layered armor plates + airlock + radiator banks
    bm_add_cylinder(bm, (0, 0.92, 0.55), 0.52, 0.48, 1.65, segs=18, mat=MAT_PRIMARY)
    for rz in (-0.05, 0.55, 1.15):
        bm_add_cylinder(bm, (0, 0.92, rz), 0.57, 0.57, 0.14, segs=18, mat=MAT_DARK)
    bm_add_radiator_bank(bm, 0.0, 0.62, 2.05, 1.15, 0.12, 0.95, fins=6)
    bm_add_airlock_hatch(bm, 0.0, 0.58, 2.68, scale=1.15, axis='Y')
    for s in (-1, 1):
        bm_add_conduit_bundle(bm, s * 0.82, 0.62, -1.35, 1.65, radius=0.042, pipes=2, spacing=0.11, clamps=6)
        bm_add_armor_plates(bm, s * 2.12, 0.48, -1.65, 1.85, 0.72, 0.08, count=5, gap=0.12)
        bm_add_intake_grille(bm, s * 2.12, 0.06, 2.55, 0.58, 0.34, 0.20, slats=4)
    # Overhead refinery gantry arch + conduits
    for gz in (0.15, 1.05):
        bm_add_box(bm, (0.0, 1.48, gz), (1.45, 0.12, 0.16), mat=MAT_DARK, bevel=0.02)
        for s in (-1, 1):
            bm_add_box(bm, (s * 0.66, 1.18, gz), (0.14, 0.55, 0.16), mat=MAT_DARK, bevel=0.02)

    # 3. Commanding multi-tier industrial bridge with mullioned visor & dual sensor masts
    bridge = [(-1.10, -2.45), (1.10, -2.45), (0.95, -1.45), (-0.95, -1.45)]
    bm_add_hull_prism(bm, bridge, 1.08, 1.62, bevel=0.05, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_bridge_visor(bm, 0.0, 1.42, -1.46, 1.45, 0.14, depth=0.16, mullions=5)
    bm_add_radiator_bank(bm, 0.0, 1.62, -1.98, 1.10, 0.08, 0.52, fins=4)
    bm_add_sensor_mast(bm, -0.62, 1.56, -1.95, height=0.86)
    bm_add_sensor_mast(bm,  0.62, 1.56, -1.95, height=0.72)

    # 4. Heavy outrigger pontoons, ribbed armor collars, 4 articulated plasma-bore mining arms, turrets & 5 engines
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.85, 2.45, 1.95, -2.25, 2.25, -2.45, 0.02, 0.0, thick=0.42, mat=MAT_DARK)
        pontoon = [(s * 1.65, -2.55), (s * 2.55, -2.55), (s * 2.65, 2.55), (s * 1.75, 2.85)]
        if s < 0: pontoon = list(reversed(pontoon))
        bm_add_hull_prism(bm, pontoon, -0.48, 0.48, bevel=0.06, mat=MAT_PRIMARY, taper_top=0.88)
        # Heavy transverse armor ribs wrapping each pontoon
        for pz in (-1.85, -0.85, 0.15, 1.15, 2.05):
            bm_add_box(bm, (s * 2.15, 0.0, pz), (0.98, 1.02, 0.22), mat=MAT_DARK, bevel=0.03)
        # Dual articulated forward plasma-bore mining arms per side (4 total!)
        bm_add_mining_arm(bm, s * 2.12,  0.20, 2.92, length=1.22, radius=0.22, mat_glow=MAT_EMISSIVE)
        bm_add_mining_arm(bm, s * 2.12, -0.20, 2.84, length=1.12, radius=0.19, mat_glow=MAT_EMISSIVE)
        # Illuminated industrial side trim & RCS thrusters
        bm_add_box(bm, (s * 2.58, 0.06, -0.45), (0.14, 0.16, 2.65), mat=MAT_EMISSIVE)
        bm_add_rcs_pod(bm, s * 2.56, 0.25, 2.35, scale=1.1)
        bm_add_capital_turret(bm, s * 2.10, 0.46, -0.65, scale=1.05, barrels=2)
        bm_add_ciws_turret(bm, s * 2.10, 0.46, 1.35, scale=1.1)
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

    # 3. Center dorsal recessed twin-barrel weapon module (behind cockpit) + dorsal radiator & conduits
    bm_add_box(bm, (0.0, 0.48, 0.02), (0.38, 0.20, 0.68), mat=MAT_DARK, bevel=0.025)
    for bx in (-0.09, 0.09):
        bm_add_cylinder(bm, (bx, 0.50, 0.48), 0.045, 0.035, 0.42, segs=10, mat=MAT_DARK)
    bm_add_box(bm, (0.0, 0.52, -0.30), (0.22, 0.08, 0.10), mat=MAT_EMISSIVE)
    bm_add_radiator_bank(bm, 0.0, 0.44, -0.68, 0.38, 0.06, 0.48, fins=5)
    bm_add_sensor_blister(bm, 0.0, -0.26, 1.75, scale=0.80, flip_y=True, mat_glow=MAT_ENGINE)

    # 4. Central swept-back dorsal vertical tail fin (between the two engines)
    fin_base = [(-0.07, -1.65), (0.07, -1.65), (0.06, -0.52), (-0.06, -0.52)]
    bm_add_hull_prism(bm, fin_base, 0.36, 0.72, bevel=0.02, mat=MAT_PRIMARY, taper_top=0.80)
    fin_top = [(-0.05, -1.78), (0.05, -1.78), (0.04, -1.05), (-0.04, -1.05)]
    bm_add_hull_prism(bm, fin_top, 0.66, 1.12, bevel=0.02, mat=MAT_DARK, taper_top=0.72)

    # 5. Swept-back angular delta wings, flanking dorsal twin-barrel cannons & massive twin rear engine nacelles
    for s in (-1, 1):
        # Wide swept delta wing (sharp leading edge, angular tip)
        bm_add_wing(bm, s, 0.42, 2.35, 0.45, -1.10, -0.78, -1.55, 0.0, -0.10, thick=0.14, mat=MAT_PRIMARY)
        bm_add_wing_greebles(bm, s, 0.95, 2.05, 0.02, -0.82, 0.95, scale=0.85)
        bm_add_intake_grille(bm, s * 0.96, -0.04, 0.80, 0.28, 0.18, 0.16, slats=3)
        bm_add_conduit_bundle(bm, s * 0.38, 0.26, -1.15, 0.45, radius=0.022, pipes=2, spacing=0.06, clamps=4)
        # Wing root dark armored intake cheek + glowing side nav slit
        bm_add_box(bm, (s * 0.96, -0.04, 0.25), (0.34, 0.26, 1.12), mat=MAT_DARK, bevel=0.03)
        bm_add_box(bm, (s * 1.14, -0.04, 0.32), (0.06, 0.07, 0.26), mat=MAT_EMISSIVE)
        # Wing surface armor strake + underwing missile rail pylon
        bm_add_box(bm, (s * 1.52, 0.02, -0.78), (0.62, 0.05, 0.54), mat=MAT_DARK, bevel=0.012)
        bm_add_box(bm, (s * 1.48, -0.14, -0.72), (0.14, 0.12, 0.52), mat=MAT_DARK, bevel=0.015)
        bm_add_cylinder(bm, (s * 1.48, -0.19, -0.62), 0.045, 0.028, 0.64, segs=10, mat=MAT_PRIMARY)
        # Wingtip dark trim & nav light
        bm_add_box(bm, (s * 2.28, -0.09, -1.32), (0.14, 0.08, 0.38), mat=MAT_DARK, bevel=0.015)
        bm_add_box(bm, (s * 2.34, -0.09, -1.32), (0.04, 0.05, 0.16), mat=MAT_EMISSIVE)

        # Flanking dorsal twin-barrel autocannon pod with cooling jackets & muzzle brakes
        bm_add_box(bm, (s * 0.62, 0.24, 0.18), (0.32, 0.24, 0.66), mat=MAT_DARK, bevel=0.025)
        for bx in (-0.06, 0.06):
            bm_add_cylinder(bm, (s * 0.62 + bx, 0.26, 0.68), 0.04, 0.03, 0.52, segs=10, mat=MAT_DARK)
            bm_add_cylinder(bm, (s * 0.62 + bx, 0.26, 0.92), 0.048, 0.042, 0.08, segs=10, mat=MAT_PRIMARY)
        bm_add_box(bm, (s * 0.62, 0.26, -0.14), (0.18, 0.08, 0.10), mat=MAT_EMISSIVE)

        # Massive heavy cylindrical rear engine nacelle with armored housing & ribbed collar
        bm_add_box(bm, (s * 0.62, 0.16, -0.92), (0.56, 0.44, 1.15), mat=MAT_PRIMARY, bevel=0.05)
        bm_add_cylinder(bm, (s * 0.62, 0.14, -1.48), 0.34, 0.32, 0.62, segs=18, mat=MAT_DARK)
        bm_add_cylinder(bm, (s * 0.62, 0.14, -1.38), 0.36, 0.36, 0.14, segs=18, mat=MAT_PRIMARY)
        bm_add_engine_pod(bm, s * 0.62, 0.14, -1.86, radius=0.31, length=0.72)

    return bm


def build_ship_4_cruiser():
    """Corsair / Bastion — studio-grade angular heavy cruiser (VLS silos, glacis armor, CIWS, wing-bridges, ventral keel)."""
    bm = bmesh.new()
    hull = [(-1.45, -2.45), (1.45, -2.45), (1.85, -0.85), (1.25, 1.25), (0.42, 2.85), (-0.42, 2.85), (-1.25, 1.25), (-1.85, -0.85)]
    bm_add_hull_prism(bm, hull, -0.44, 0.42, bevel=0.06, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_ventral_keel_ribs(bm, 0.0, -0.48, -2.15, 2.15, 1.15, 0.20, count=6)

    # Forward VLS missile silo deck & armored prow cap
    bm_add_vls_bank(bm, 0.0, 0.42, 1.08, cols=4, rows=2, cell_size=0.14)
    prow = [(-0.46, 2.15), (0.46, 2.15), (0.36, 2.86), (-0.36, 2.86)]
    bm_add_hull_prism(bm, prow, -0.32, 0.44, bevel=0.04, mat=MAT_DARK, taper_top=0.82)

    deck = [(-0.92, -2.15), (0.92, -2.15), (1.05, -0.45), (0.58, 1.25), (-0.58, 1.25), (-1.05, -0.45)]
    bm_add_hull_prism(bm, deck, 0.36, 0.82, bevel=0.05, mat=MAT_DARK, taper_top=0.84)
    bm_add_radiator_bank(bm, 0.0, 0.82, -0.55, 0.86, 0.08, 0.72, fins=6)
    bm_add_airlock_hatch(bm, 0.0, 0.42, 2.42, scale=1.0, axis='Y')
    bm_add_sensor_blister(bm, 0.0, -0.42, 2.25, scale=1.0, flip_y=True, mat_glow=MAT_ENGINE)

    # Commanding bridge with wing-bridges, mullioned visor & sensor mast
    bridge = [(-0.88, -1.95), (0.88, -1.95), (0.75, -1.15), (-0.75, -1.15)]
    bm_add_hull_prism(bm, bridge, 0.76, 1.22, bevel=0.04, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_bridge_visor(bm, 0.0, 1.04, -1.15, 1.15, 0.12, depth=0.14, mullions=5)
    bm_add_sensor_mast(bm, 0, 1.20, -1.55, height=0.64)
    bm_add_capital_turret(bm, 0, 0.80, 0.35, scale=1.05, barrels=2)
    bm_add_capital_turret(bm, 0, 0.42, 1.82, scale=0.95, barrels=2)

    for s in (-1, 1):
        bm_add_wing(bm, s, 0.55, 2.55, 0.35, -1.75, -0.85, -2.15, 0.0, -0.10, thick=0.22, mat=MAT_PRIMARY)
        bm_add_wing_greebles(bm, s, 1.15, 2.28, 0.06, -1.25, 1.25, scale=1.0)
        bm_add_armor_plates(bm, s * 0.72, 0.82, -1.05, 0.95, 0.44, 0.06, count=4, gap=0.10)
        bm_add_conduit_bundle(bm, s * 0.58, 0.44, -1.65, 1.55, radius=0.032, pipes=2, spacing=0.085, clamps=5)
        # Wing armor strake & broadside weapon sponson
        bm_add_box(bm, (s * 1.45, 0.12, 0.15), (0.38, 0.26, 1.78), mat=MAT_DARK, bevel=0.04)
        bm_add_intake_grille(bm, s * 1.45, 0.12, 1.02, 0.32, 0.20, 0.16, slats=4)
        bm_add_box(bm, (s * 1.62, 0.14, 0.15), (0.08, 0.08, 1.32), mat=MAT_EMISSIVE)
        bm_add_ciws_turret(bm, s * 1.45, 0.26, 0.65, scale=0.95)
        bm_add_rcs_pod(bm, s * 1.05, 0.06, 1.45, scale=0.9)
        bm_add_engine_pod(bm, s * 0.68, 0.0, -2.48, radius=0.34, length=0.88)
    bm_add_engine_pod(bm, 0.0, -0.02, -2.55, radius=0.38, length=0.92)
    return bm


def build_ship_5_battleship():
    """Colossus — monumental studio-grade battleship (4 triple turrets, 4 CIWS, VLS banks, broadside hangars, ventral keel)."""
    bm = bmesh.new()
    hull = [(-2.15, -3.55), (2.15, -3.55), (2.75, -1.35), (1.85, 1.45), (0.72, 3.85), (-0.72, 3.85), (-1.85, 1.45), (-2.75, -1.35)]
    bm_add_hull_prism(bm, hull, -0.58, 0.54, bevel=0.07, mat=MAT_PRIMARY, taper_top=0.88)
    bm_add_ventral_keel_ribs(bm, 0.0, -0.64, -3.15, 3.05, 1.85, 0.28, count=8)

    # Forward VLS missile silo grid + armored ram-prow cap
    bm_add_vls_bank(bm, 0.0, 0.54, 1.42, cols=4, rows=3, cell_size=0.16)
    prow = [(-0.76, 3.05), (0.76, 3.05), (0.62, 3.88), (-0.62, 3.88)]
    bm_add_hull_prism(bm, prow, -0.44, 0.56, bevel=0.05, mat=MAT_DARK, taper_top=0.84)

    deck1 = [(-1.35, -3.15), (1.35, -3.15), (1.55, -0.85), (0.95, 1.55), (-0.95, 1.55), (-1.55, -0.85)]
    bm_add_hull_prism(bm, deck1, 0.48, 1.08, bevel=0.06, mat=MAT_DARK, taper_top=0.84)
    bm_add_radiator_bank(bm, 0.0, 1.08, -0.75, 1.25, 0.10, 0.95, fins=7)
    bm_add_airlock_hatch(bm, 0.0, 0.54, 3.25, scale=1.25, axis='Y')
    bm_add_sensor_blister(bm, 0.0, -0.58, 3.15, scale=1.25, flip_y=True, mat_glow=MAT_ENGINE)

    bridge = [(-1.25, -2.85), (1.25, -2.85), (1.10, -1.85), (-1.10, -1.85)]
    bm_add_hull_prism(bm, bridge, 1.00, 1.58, bevel=0.05, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_bridge_visor(bm, 0.0, 1.38, -1.85, 1.75, 0.14, depth=0.16, mullions=6)
    bm_add_sensor_mast(bm, -0.68, 1.56, -2.35, height=0.76)
    bm_add_sensor_mast(bm,  0.68, 1.56, -2.35, height=0.64)
    bm_add_capital_turret(bm, 0, 1.04, 0.55, scale=1.35, barrels=3)
    bm_add_capital_turret(bm, 0, 0.54, 2.35, scale=1.25, barrels=3)

    for s in (-1, 1):
        bm_add_wing(bm, s, 0.75, 3.35, 0.55, -2.55, -1.10, -3.05, 0.0, -0.14, thick=0.32, mat=MAT_PRIMARY)
        bm_add_wing_greebles(bm, s, 1.65, 3.05, 0.10, -1.85, 1.75, scale=1.25)
        bm_add_armor_plates(bm, s * 1.02, 1.08, -1.65, 1.25, 0.56, 0.08, count=5, gap=0.12)
        bm_add_conduit_bundle(bm, s * 0.85, 0.56, -2.25, 2.15, radius=0.042, pipes=2, spacing=0.11, clamps=6)
        bm_add_box(bm, (s * 2.15, 0.14, -0.65), (0.55, 0.44, 2.88), mat=MAT_DARK, bevel=0.06)
        bm_add_intake_grille(bm, s * 2.15, 0.14, 0.78, 0.46, 0.34, 0.22, slats=5)
        bm_add_box(bm, (s * 2.40, 0.16, -0.65), (0.10, 0.12, 2.25), mat=MAT_EMISSIVE)
        # Recessed broadside hangar slit
        bm_add_box(bm, (s * 2.38, -0.18, -0.35), (0.16, 0.22, 1.15), mat=MAT_ENGINE)
        bm_add_capital_turret(bm, s * 1.75, 0.54, 0.25, scale=1.15, barrels=3)
        bm_add_ciws_turret(bm, s * 1.25, 1.08, -0.95, scale=1.05)
        bm_add_ciws_turret(bm, s * 1.15, 0.54, 1.65, scale=1.0)
        bm_add_rcs_pod(bm, s * 1.45, 0.10, 2.05, scale=1.1)
        bm_add_engine_pod(bm, s * 1.15,  0.12, -3.60, radius=0.42, length=1.05)
        bm_add_engine_pod(bm, s * 0.52, -0.18, -3.66, radius=0.36, length=0.98)
    return bm


def build_ship_6_explorer():
    """Specter — studio-grade faceted stealth recon craft (AWACS radome, chin LIDAR pod, stealth vents, RCS)."""
    bm = bmesh.new()
    hull = [(-0.62, -1.65), (0.62, -1.65), (0.78, -0.35), (0.38, 1.15), (0.08, 2.45), (-0.08, 2.45), (-0.38, 1.15), (-0.78, -0.35)]
    bm_add_hull_prism(bm, hull, -0.20, 0.24, bevel=0.04, mat=MAT_PRIMARY, taper_top=0.80)
    # Faceted stealth dorsal spine & recessed mullioned cockpit
    spine = [(-0.34, -1.45), (0.34, -1.45), (0.28, 0.75), (0.10, 1.85), (-0.10, 1.85), (-0.28, 0.75)]
    bm_add_hull_prism(bm, spine, 0.20, 0.34, bevel=0.03, mat=MAT_DARK, taper_top=0.72)
    bm_add_bridge_visor(bm, 0.0, 0.26, 0.52, 0.34, 0.08, depth=0.32, mullions=2)
    # Chin optical/LIDAR recon sensor turret
    bm_add_cylinder(bm, (0.0, -0.22, 1.15), 0.14, 0.10, 0.16, segs=12, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_sphere(bm, (0.0, -0.28, 1.15), (0.09, 0.06, 0.09), segs=12, rings=8, mat=MAT_ENGINE)
    # Detailed AWACS dorsal radome with support pylon, receiver vanes & glowing core
    bm_add_cylinder(bm, (0, 0.34, -0.62), 0.15, 0.12, 0.28, segs=12, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_cylinder(bm, (0, 0.46, -0.62), 0.46, 0.38, 0.09, segs=22, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_torus(bm, (0, 0.46, -0.62), 0.44, 0.03, major_segs=24, minor_segs=6, axis='Y', mat=MAT_PRIMARY)
    bm_add_sphere(bm, (0, 0.51, -0.62), (0.11, 0.08, 0.11), segs=12, rings=8, mat=MAT_EMISSIVE)
    bm_add_radiator_bank(bm, 0.0, 0.34, -1.25, 0.36, 0.05, 0.42, fins=4)
    bm_add_armor_plates(bm, 0.0, 0.34, 0.88, 1.75, 0.24, 0.04, count=3, gap=0.05)
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.25, 2.28, -0.05, -1.15, -1.22, -1.65, 0.0, 0.16, thick=0.12, mat=MAT_DARK)
        bm_add_wing_greebles(bm, s, 0.72, 1.95, 0.08, -1.02, 0.65, scale=0.72)
        bm_add_conduit_bundle(bm, s * 0.36, 0.22, -1.28, 0.45, radius=0.018, pipes=2, spacing=0.05, clamps=4)
        bm_add_box(bm, (s * 1.25, 0.08, -1.02), (0.72, 0.05, 0.08), mat=MAT_EMISSIVE)
        bm_add_box(bm, (s * 2.22, 0.15, -1.42), (0.12, 0.08, 0.32), mat=MAT_PRIMARY, bevel=0.015)
        bm_add_rcs_pod(bm, s * 0.48, 0.02, 0.65, scale=0.65)
        bm_add_engine_pod(bm, s * 0.34, 0.0, -1.68, radius=0.20, length=0.68)
    return bm


def build_ship_7_hauler():
    """Titan Freighter — heavy studio-grade industrial freighter (ribbed cargo pods, spine conduits, mullioned cab, CIWS, ventral docking frame)."""
    bm = bmesh.new()
    spine = [(-0.92, -2.75), (0.92, -2.75), (0.92, 2.65), (0.48, 3.10), (-0.48, 3.10), (-0.92, 2.65)]
    bm_add_hull_prism(bm, spine, -0.46, 0.42, bevel=0.06, mat=MAT_DARK, taper_top=0.90)
    bm_add_ventral_keel_ribs(bm, 0.0, -0.50, -2.25, 2.35, 1.35, 0.18, count=7)
    # Dorsal fuel pipes, armored deck plates, airlock & radiator bank along freighter spine
    for s in (-1, 1):
        bm_add_conduit_bundle(bm, s * 0.36, 0.46, -2.35, 1.55, radius=0.042, pipes=2, spacing=0.10, clamps=7)
    bm_add_armor_plates(bm, 0.0, 0.42, -1.05, 1.65, 0.52, 0.06, count=5, gap=0.12)
    bm_add_airlock_hatch(bm, 0.0, 0.42, 1.62, scale=1.05, axis='Y')
    bm_add_radiator_bank(bm, 0.0, 0.44, -1.75, 0.92, 0.10, 1.05, fins=6)
    bm_add_ciws_turret(bm, 0.0, 0.42, 0.55, scale=0.95)

    # Forward armored command cab with mullioned panoramic visor, roof vents & comms mast
    cab = [(-0.85, 1.85), (0.85, 1.85), (0.72, 2.85), (-0.72, 2.85)]
    bm_add_hull_prism(bm, cab, 0.36, 0.88, bevel=0.05, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_bridge_visor(bm, 0.0, 0.68, 2.84, 1.05, 0.14, depth=0.14, mullions=4)
    bm_add_radiator_bank(bm, 0.0, 0.88, 2.25, 0.82, 0.06, 0.42, fins=3)
    bm_add_sensor_mast(bm, 0, 0.86, 2.05, height=0.55)

    # 6 heavily ribbed industrial cargo pods with corner bumper frames & status bars
    for z_c in (-1.35, -0.10, 1.15):
        for s in (-1, 1):
            bm_add_cargo_pod(bm, s * 1.12, 0.0, z_c, 0.86, 0.86, 0.96, mat_body=MAT_PRIMARY, mat_glow=MAT_EMISSIVE)
            # Structural clamp arm locking pod to spine
            bm_add_box(bm, (s * 0.72, 0.0, z_c), (0.34, 0.24, 0.28), mat=MAT_DARK, bevel=0.02)
    for s in (-1, 1):
        bm_add_rcs_pod(bm, s * 0.82, 0.12, 2.65, scale=0.95)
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
    """Studio-grade hard-surface capital warship turret: octagonal barbette, sloped casemate, bustle, optics, cooling jackets & muzzle brakes."""
    # Armored octagonal barbette base + bolted collar ring deeply embedded
    bm_add_cylinder(bm, (x, y - 0.06 * scale, z), 0.26 * scale, 0.22 * scale, 0.22 * scale, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_cylinder(bm, (x, y + 0.01 * scale, z), 0.24 * scale, 0.23 * scale, 0.05 * scale, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    # Sloped angular turret casemate housing
    prof = [
        (x - 0.22 * scale, z - 0.26 * scale),
        (x + 0.22 * scale, z - 0.26 * scale),
        (x + 0.18 * scale, z + 0.20 * scale),
        (x - 0.18 * scale, z + 0.20 * scale),
    ]
    bm_add_hull_prism(bm, prof, y, y + 0.19 * scale, bevel=0.025 * scale, mat=MAT_PRIMARY, taper_top=0.80)
    # Rear armored ammo bustle & roof targeting rangefinder pod
    bm_add_box(bm, (x, y + 0.11 * scale, z - 0.27 * scale), (0.30 * scale, 0.13 * scale, 0.12 * scale), mat=MAT_DARK, bevel=0.015 * scale)
    bm_add_box(bm, (x, y + 0.20 * scale, z - 0.04 * scale), (0.22 * scale, 0.07 * scale, 0.14 * scale), mat=MAT_DARK, bevel=0.01 * scale)
    bm_add_box(bm, (x, y + 0.20 * scale, z + 0.02 * scale), (0.12 * scale, 0.045 * scale, 0.06 * scale), mat=MAT_EMISSIVE)
    # Recessed gun mantlet shield
    bm_add_box(bm, (x, y + 0.09 * scale, z + 0.20 * scale), (0.28 * scale, 0.12 * scale, 0.08 * scale), mat=MAT_DARK, bevel=0.012 * scale)
    # Multi-barrel railgun battery with cooling jackets & muzzle brakes
    offsets = [-0.082 * scale, 0.0, 0.082 * scale] if barrels == 3 else [-0.058 * scale, 0.058 * scale]
    for ox in offsets:
        # Cooling jacket sleeve
        bm_add_cylinder(bm, (x + ox, y + 0.09 * scale, z + 0.29 * scale), 0.034 * scale, 0.030 * scale, 0.24 * scale, segs=8, mat=MAT_PRIMARY)
        # Main tapered barrel
        bm_add_cylinder(bm, (x + ox, y + 0.09 * scale, z + 0.42 * scale), 0.025 * scale, 0.017 * scale, 0.56 * scale, segs=8, mat=MAT_DARK)
        # Muzzle brake tip
        bm_add_cylinder(bm, (x + ox, y + 0.09 * scale, z + 0.69 * scale), 0.028 * scale, 0.024 * scale, 0.07 * scale, segs=8, mat=MAT_PRIMARY)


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

        # 2x Heavy Flank Triple-Barrel Capital Turrets + 2x CIWS + VLS bank + armor plates & conduits per side
        bm_add_capital_turret(bm, s * 1.65, 0.96,  1.05, scale=1.45, barrels=3)
        bm_add_capital_turret(bm, s * 2.25, 0.96, -1.15, scale=1.55, barrels=3)
        bm_add_vls_bank(bm, s * 1.15, 0.74, 3.05, cols=2, rows=4, cell_size=0.16)
        bm_add_armor_plates(bm, s * 1.05, 0.74, 3.85, 5.25, 0.68, 0.08, count=3, gap=0.10)
        bm_add_conduit_bundle(bm, s * 0.66, 0.74, 0.45, 4.95, radius=0.048, pipes=2, spacing=0.12, clamps=8)
        bm_add_intake_grille(bm, s * 2.05, 0.72, 2.25, 0.62, 0.36, 0.24, slats=5)
        bm_add_airlock_hatch(bm, s * 1.85, 0.98, -2.55, scale=1.25, axis='Y')
        bm_add_ciws_turret(bm, s * 0.95, 0.74, 4.65, scale=1.1)
        bm_add_ciws_turret(bm, s * 2.65, 0.96, -2.65, scale=1.15)
        bm_add_rcs_pod(bm, s * 1.05, 0.25, 5.15, scale=1.35)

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
    bm_add_bridge_visor(bm, 0.0, 1.96, -2.55, 2.45, 0.16, depth=0.18, mullions=8)
    bm_add_radiator_bank(bm, 0.0, 2.18, -3.12, 1.95, 0.10, 0.56, fins=6)
    bm_add_sensor_mast(bm, -1.15, 2.16, -3.05, height=0.92)
    bm_add_sensor_mast(bm,  1.15, 2.16, -3.05, height=0.92)

    # 2x Centerline Heavy Dorsal Siege Turrets (6 triple-barrel turrets total!)
    bm_add_capital_turret(bm, 0, 1.24, -0.35, scale=1.75, barrels=3)
    bm_add_capital_turret(bm, 0, 1.74, -1.75, scale=1.55, barrels=3)

    # Ventral armored keel spine with heavy transverse ribs
    bm_add_ventral_keel_ribs(bm, 0.0, -0.82, -4.05, 3.85, 2.15, 0.42, count=10)

    return bm


def build_ship_9_alien():
    """Mantis Hunter / Alien Stinger — studio-grade biomechanical tri-blade predator scythe-wing vessel."""
    bm = bmesh.new()
    core = [(-0.42, -1.55), (0.42, -1.55), (0.68, -0.35), (0.52, 0.95), (0.14, 2.05), (-0.14, 2.05), (-0.52, 0.95), (-0.68, -0.35)]
    bm_add_hull_prism(bm, core, -0.24, 0.28, bevel=0.04, mat=MAT_PRIMARY, taper_top=0.76)
    # Layered overlapping carapace spine ribs + glowing plasma core
    crest = [(-0.14, -1.35), (0.14, -1.35), (0.20, 0.35), (0.08, 1.45), (-0.08, 1.45), (-0.20, 0.35)]
    bm_add_hull_prism(bm, crest, 0.20, 0.68, bevel=0.03, mat=MAT_DARK, taper_top=0.65)
    for cz in (-0.85, -0.35, 0.15, 0.65, 1.15):
        bm_add_box(bm, (0.0, 0.48, cz), (0.42, 0.12, 0.14), mat=MAT_PRIMARY, bevel=0.02)
    bm_add_box(bm, (0.0, 0.30, 0.35), (0.36, 0.16, 0.95), mat=MAT_EMISSIVE)
    # Ventral predator keel blade
    bm_add_hull_prism(bm, [(-0.10, -1.10), (0.10, -1.10), (0.08, 1.15), (-0.08, 1.15)], -0.58, -0.18, bevel=0.02, mat=MAT_DARK, taper_top=0.80)
    bm_add_sensor_blister(bm, 0.0, 0.28, 1.58, scale=0.85, mat_glow=MAT_EMISSIVE)
    bm_add_radiator_bank(bm, 0.0, 0.28, -1.15, 0.42, 0.06, 0.44, fins=4)
    # Forward-swept scythe wings + side plasma stingers with focusing rings, conduits & wing greebles
    for s in (-1, 1):
        bm_add_wing(bm, s, 0.45, 2.28, 0.20, -0.95, 1.65, 0.55, 0.02, -0.12, thick=0.14, mat=MAT_PRIMARY)
        bm_add_wing_greebles(bm, s, 0.78, 1.88, 0.02, 0.35, 0.78, scale=0.78)
        bm_add_conduit_bundle(bm, s * 0.42, 0.24, -1.15, 0.75, radius=0.024, pipes=2, spacing=0.06, clamps=4)
        bm_add_box(bm, (s * 1.45, -0.05, 0.55), (0.28, 0.20, 1.28), mat=MAT_DARK, bevel=0.025)
        for sz in (0.15, 0.55, 0.95):
            bm_add_box(bm, (s * 1.45, -0.05, sz), (0.34, 0.24, 0.10), mat=MAT_PRIMARY, bevel=0.015)
        bm_add_box(bm, (s * 1.45, -0.05, 1.16), (0.14, 0.12, 0.42), mat=MAT_EMISSIVE)
        bm_add_engine_pod(bm, s * 0.44, 0.0, -1.52, radius=0.22, length=0.68)
    bm_add_engine_pod(bm, 0.0, 0.02, -1.60, radius=0.26, length=0.72)
    return bm


def build_ship_10_pirate_frigate():
    """Onyx Fang / Cinder Fang — studio-grade forward-swept twin-mandible pirate interceptor."""
    bm = bmesh.new()
    body = [(-0.85, -1.55), (0.85, -1.55), (1.05, -0.25), (0.72, 0.65), (-0.72, 0.65), (-1.05, -0.25)]
    bm_add_hull_prism(bm, body, -0.28, 0.30, bevel=0.04, mat=MAT_PRIMARY, taper_top=0.82)
    bm_add_ventral_keel_ribs(bm, 0.0, -0.30, -1.35, 0.45, 0.85, 0.14, count=4)
    # Armored cockpit hump + mullioned crimson visor + dorsal radiator + autocannon
    cockpit = [(-0.42, -0.95), (0.42, -0.95), (0.34, 0.45), (-0.34, 0.45)]
    bm_add_hull_prism(bm, cockpit, 0.24, 0.54, bevel=0.03, mat=MAT_DARK, taper_top=0.72)
    bm_add_bridge_visor(bm, 0.0, 0.38, 0.40, 0.54, 0.10, depth=0.18, mullions=3)
    bm_add_radiator_bank(bm, 0.0, 0.32, -1.18, 0.68, 0.08, 0.42, fins=5)
    bm_add_sensor_blister(bm, 0.0, -0.28, 0.22, scale=0.82, flip_y=True, mat_glow=MAT_EMISSIVE)
    bm_add_ciws_turret(bm, 0.0, 0.54, -0.45, scale=0.85)
    # Twin long serrated forward mandible prongs with armored rib clamps, conduits & glowing weapon rails
    for s in (-1, 1):
        prong = [(s * 0.42, -0.40), (s * 0.98, -0.40), (s * 0.88, 1.35), (s * 0.48, 2.25), (s * 0.34, 1.95)]
        if s < 0: prong = list(reversed(prong))
        bm_add_hull_prism(bm, prong, -0.22, 0.22, bevel=0.03, mat=MAT_PRIMARY, taper_top=0.84)
        bm_add_armor_plates(bm, s * 0.68, 0.22, -0.15, 1.45, 0.36, 0.05, count=4, gap=0.08)
        bm_add_conduit_bundle(bm, s * 0.56, 0.30, -1.25, 0.25, radius=0.024, pipes=2, spacing=0.06, clamps=4)
        bm_add_intake_grille(bm, s * 0.88, 0.02, 0.15, 0.24, 0.18, 0.16, slats=3)
        for mz in (0.35, 0.95, 1.55):
            bm_add_box(bm, (s * 0.68, 0.0, mz), (0.44, 0.48, 0.14), mat=MAT_DARK, bevel=0.02)
        bm_add_box(bm, (s * 0.46, 0.02, 1.15), (0.14, 0.12, 1.25), mat=MAT_EMISSIVE)
        bm_add_wing(bm, s, 0.85, 1.78, -0.15, -1.25, -0.55, -1.45, 0.0, 0.16, thick=0.14, mat=MAT_DARK)
        bm_add_wing_greebles(bm, s, 1.05, 1.62, 0.08, -0.88, 0.72, scale=0.75)
        bm_add_engine_pod(bm, s * 0.52, 0.0, -1.52, radius=0.28, length=0.72)
    return bm


def build_ship_11_pirate_cruiser():
    """Ravager / Void-Reaver — brutalist studio-grade hammerhead pirate gunship cruiser."""
    bm = bmesh.new()
    spine = [(-0.92, -2.65), (0.92, -2.65), (1.12, -0.45), (0.88, 1.65), (-0.88, 1.65), (-1.12, -0.45)]
    bm_add_hull_prism(bm, spine, -0.48, 0.50, bevel=0.06, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_ventral_keel_ribs(bm, 0.0, -0.52, -2.25, 1.55, 1.25, 0.22, count=6)
    # Wide armored hammerhead prow with vertical ramming ribs & glowing furnace slit
    prow = [(-2.15, 1.25), (2.15, 1.25), (1.85, 2.55), (-1.85, 2.55)]
    bm_add_hull_prism(bm, prow, -0.38, 0.42, bevel=0.06, mat=MAT_DARK, taper_top=0.88)
    bm_add_bridge_visor(bm, 0.0, 0.04, 2.48, 2.85, 0.16, depth=0.18, mullions=7)
    for rx in (-1.45, -0.72, 0.0, 0.72, 1.45):
        bm_add_box(bm, (rx, 0.44, 1.88), (0.22, 0.10, 0.95), mat=MAT_PRIMARY, bevel=0.02)
    # Raised armored bridge citadel, mullioned visor, radiators & dorsal gun battery
    bridge = [(-0.68, -2.05), (0.68, -2.05), (0.58, -0.75), (-0.58, -0.75)]
    bm_add_hull_prism(bm, bridge, 0.42, 1.05, bevel=0.04, mat=MAT_PRIMARY, taper_top=0.80)
    bm_add_bridge_visor(bm, 0.0, 0.82, -0.78, 0.86, 0.12, depth=0.16, mullions=4)
    bm_add_radiator_bank(bm, 0.0, 1.05, -1.62, 0.82, 0.08, 0.58, fins=5)
    bm_add_airlock_hatch(bm, 0.0, 0.50, 1.15, scale=1.05, axis='Y')
    bm_add_sensor_blister(bm, 0.0, -0.42, 2.15, scale=1.05, flip_y=True, mat_glow=MAT_EMISSIVE)
    bm_add_sensor_mast(bm, 0.0, 1.05, -1.55, height=0.58)
    bm_add_capital_turret(bm, 0.0, 0.48, 0.45, scale=0.98, barrels=2)
    for s in (-1, 1):
        bm_add_armor_plates(bm, s * 0.62, 0.50, -0.55, 1.15, 0.46, 0.07, count=4, gap=0.10)
        bm_add_conduit_bundle(bm, s * 0.78, 0.50, -2.15, 1.25, radius=0.036, pipes=2, spacing=0.09, clamps=6)
        bm_add_box(bm, (s * 1.28, 0.02, -0.45), (0.72, 0.54, 2.15), mat=MAT_DARK, bevel=0.05)
        bm_add_intake_grille(bm, s * 1.28, 0.02, 0.62, 0.52, 0.36, 0.20, slats=4)
        bm_add_box(bm, (s * 1.56, 0.02, -0.45), (0.14, 0.18, 1.55), mat=MAT_EMISSIVE)
        bm_add_capital_turret(bm, s * 1.25, 0.28, -0.45, scale=0.80, barrels=2)
        bm_add_ciws_turret(bm, s * 1.45, 0.42, 1.75, scale=0.95)
        bm_add_engine_pod(bm, s * 0.72, 0.0, -2.62, radius=0.38, length=0.95)
    bm_add_engine_pod(bm, 0.0, 0.02, -2.68, radius=0.44, length=1.02)
    return bm


def build_ship_12_pirate_dread():
    """Abyssal Dreadnought — colossal studio-grade spiked obsidian siege fortress with twin ram prows."""
    bm = bmesh.new()
    core = [(-2.15, -4.40), (2.15, -4.40), (2.55, -1.20), (2.10, 2.40), (-2.10, 2.40), (-2.55, -1.20)]
    bm_add_hull_prism(bm, core, -1.05, 1.05, bevel=0.10, mat=MAT_PRIMARY, taper_top=0.86)
    bm_add_ventral_keel_ribs(bm, 0.0, -1.12, -3.65, 2.05, 2.65, 0.45, count=8)
    # Towering stepped citadel superstructure with mullioned visor & dual sensor spires
    cit1 = [(-1.45, -3.55), (1.45, -3.55), (1.35, 0.85), (-1.35, 0.85)]
    bm_add_hull_prism(bm, cit1, 0.92, 1.85, bevel=0.08, mat=MAT_DARK, taper_top=0.84)
    cit2 = [(-0.95, -3.15), (0.95, -3.15), (0.82, -1.35), (-0.82, -1.35)]
    bm_add_hull_prism(bm, cit2, 1.72, 2.55, bevel=0.06, mat=MAT_PRIMARY, taper_top=0.80)
    bm_add_bridge_visor(bm, 0.0, 2.18, -1.38, 1.28, 0.20, depth=0.22, mullions=5)
    bm_add_radiator_bank(bm, 0.0, 2.55, -2.35, 1.25, 0.12, 0.82, fins=6)
    bm_add_sensor_mast(bm, -0.58, 2.54, -2.35, height=0.95)
    bm_add_sensor_mast(bm,  0.58, 2.54, -2.35, height=0.95)
    # Exposed molten furnace core caged in armored ribs
    bm_add_box(bm, (0.0, 1.45, 0.85), (0.72, 0.42, 2.45), mat=MAT_EMISSIVE)
    for fz in (-0.05, 0.55, 1.15, 1.75):
        bm_add_box(bm, (0.0, 1.62, fz), (0.96, 0.16, 0.18), mat=MAT_DARK, bevel=0.02)
    # Twin massive forward siege ram prows + broadside armor wings + 4 capital turrets + 4 CIWS + greebles
    for s in (-1, 1):
        ram = [(s * 0.72, 1.65), (s * 2.05, 1.65), (s * 1.72, 4.85), (s * 0.85, 5.25)]
        if s < 0: ram = list(reversed(ram))
        bm_add_hull_prism(bm, ram, -0.78, 0.78, bevel=0.08, mat=MAT_PRIMARY, taper_top=0.82)
        bm_add_armor_plates(bm, s * 1.38, 0.78, 2.15, 4.65, 0.78, 0.09, count=4, gap=0.12)
        bm_add_conduit_bundle(bm, s * 1.15, 1.05, -3.25, 1.65, radius=0.052, pipes=2, spacing=0.14, clamps=7)
        bm_add_intake_grille(bm, s * 1.95, 0.45, 1.95, 0.65, 0.42, 0.26, slats=5)
        bm_add_airlock_hatch(bm, s * 1.65, 1.05, -0.15, scale=1.35, axis='Y')
        bm_add_vls_bank(bm, s * 0.95, 1.85, -0.45, cols=2, rows=3, cell_size=0.16)
        for rz in (2.35, 3.25, 4.15):
            bm_add_box(bm, (s * 1.38, 0.0, rz), (1.15, 1.62, 0.22), mat=MAT_DARK, bevel=0.03)
        bm_add_box(bm, (s * 1.32, 0.0, 3.65), (0.34, 0.45, 2.65), mat=MAT_EMISSIVE)
        bm_add_wing(bm, s, 2.10, 3.95, 1.25, -3.25, -0.45, -3.65, 0.0, -0.15, thick=0.68, mat=MAT_DARK)
        bm_add_wing_greebles(bm, s, 2.45, 3.65, 0.28, -1.65, 2.15, scale=1.45)
        bm_add_capital_turret(bm, s * 1.45, 0.95, 1.45, scale=1.35, barrels=3)
        bm_add_capital_turret(bm, s * 1.85, 0.95, -1.65, scale=1.35, barrels=3)
        bm_add_ciws_turret(bm, s * 1.15, 1.84, -0.35, scale=1.15)
        bm_add_ciws_turret(bm, s * 1.25, 0.78, 3.55, scale=1.15)
        bm_add_engine_pod(bm, s * 1.45, 0.0, -4.35, radius=0.68, length=1.45)
    bm_add_engine_pod(bm, 0.0, 0.0, -4.42, radius=0.82, length=1.55)
    return bm


def build_ship_13_cryo_barge():
    """Frostbite Cryo-Barge — studio-grade heavy industrial cobalt/gunmetal ice harvester."""
    bm = bmesh.new()

    # 1. Main heavy rectangular armored barge fuselage + stepped dorsal spine + ventral ice-hopper ribs
    bm_add_box(bm, (0.0, 0.0, -0.15), (1.72, 0.86, 3.10), mat=MAT_PRIMARY, bevel=0.08)
    bm_add_box(bm, (0.0, 0.42, 0.15), (0.96, 0.24, 2.35), mat=MAT_DARK, bevel=0.05)
    bm_add_armor_plates(bm, 0.0, 0.54, 0.35, 1.25, 0.78, 0.06, count=3, gap=0.08)
    bm_add_airlock_hatch(bm, 0.0, 0.44, 1.12, scale=0.95, axis='Y')
    bm_add_ventral_keel_ribs(bm, 0.0, -0.46, -1.35, 1.15, 1.35, 0.18, count=6)
    # Dorsal cryo-cooling radiator bank behind bridge + cryogenic coolant conduits
    bm_add_radiator_bank(bm, 0.0, 0.54, -1.15, 0.78, 0.08, 0.62, fins=5)
    for s in (-1, 1):
        bm_add_conduit_bundle(bm, s * 0.62, 0.44, -1.35, 1.15, radius=0.032, pipes=2, spacing=0.08, clamps=6)
        bm_add_intake_grille(bm, s * 1.06, 0.06, 1.30, 0.38, 0.30, 0.18, slats=4)

    # 2. Forward blunt armored nose prow with recessed cyan visor light
    bm_add_box(bm, (0.0, 0.04, 1.52), (0.86, 0.62, 0.56), mat=MAT_DARK, bevel=0.06)
    bm_add_bridge_visor(bm, 0.0, 0.08, 1.81, 0.42, 0.09, depth=0.06, mullions=2, mat_glow=MAT_ENGINE)

    # 3. Raised central command bridge / cockpit cabin with mullioned cyan visor + rear comm antenna masts
    bm_add_box(bm, (0.0, 0.68, -0.18), (0.92, 0.40, 0.92), mat=MAT_PRIMARY, bevel=0.06)
    bm_add_bridge_visor(bm, 0.0, 0.72, 0.29, 0.70, 0.14, depth=0.08, mullions=3, mat_glow=MAT_ENGINE)
    bm_add_sensor_mast(bm,  0.22, 0.86, -0.52, height=0.52)
    bm_add_sensor_mast(bm, -0.18, 0.86, -0.58, height=0.38)

    # 4. Left & right heavy armored side sponsons, structural ribs, cryo barrels, glowing rings, and U-shaped cryo claws
    for s in (-1, 1):
        bm_add_box(bm, (s * 1.06, -0.02, -0.10), (0.52, 0.78, 2.85), mat=MAT_PRIMARY, bevel=0.07)
        for rz in (-1.10, -0.35, 0.40, 1.05):
            bm_add_box(bm, (s * 1.08, 0.0, rz), (0.58, 0.84, 0.22), mat=MAT_DARK, bevel=0.03)
        bm_add_box(bm, (s * 1.29, 0.08, 0.10), (0.10, 0.07, 0.28), mat=MAT_ENGINE)
        bm_add_box(bm, (s * 1.29, -0.16, -1.25), (0.10, 0.07, 0.18), mat=MAT_ENGINE)
        bm_add_rcs_pod(bm, s * 1.32, 0.24, 0.95, scale=0.85)

        bx = s * 0.88
        bm_add_cylinder(bm, (bx, -0.04, 1.56), 0.30, 0.27, 0.68, segs=16, mat=MAT_DARK)
        bm_add_torus(bm, (bx, -0.04, 1.88), 0.26, 0.065, major_segs=20, minor_segs=8, axis='Z', mat=MAT_ENGINE)

        bm_add_box(bm, (bx, -0.04, 2.02), (0.52, 0.42, 0.24), mat=MAT_PRIMARY, bevel=0.04)
        bm_add_box(bm, (bx - 0.20, -0.04, 2.38), (0.14, 0.38, 0.68), mat=MAT_PRIMARY, bevel=0.03)
        bm_add_box(bm, (bx + 0.20, -0.04, 2.38), (0.14, 0.38, 0.68), mat=MAT_PRIMARY, bevel=0.03)
        bm_add_box(bm, (bx, -0.20, 2.36), (0.46, 0.10, 0.62), mat=MAT_DARK, bevel=0.02)
        bm_add_box(bm, (bx, -0.06, 2.68), (0.34, 0.06, 0.06), mat=MAT_ENGINE)

        bm_add_engine_pod(bm, s * 0.68, -0.04, -1.85, radius=0.34, length=0.72)

    return bm


# ==============================================================================
# 2. STATION EXTERIOR (Sovereign-Class Megastructure Citadel + Orbital Ring)
#    (Legacy station preserved below as build_citadel_*_legacy in Station_Legacy)
# ==============================================================================

def build_citadel_core_legacy():
    """Legacy Citadel station exterior (kept in voidforge_assets.blend for reference)."""
    bm = bmesh.new()
    bm_add_cylinder(bm, (0,  0.0, 0), 2.15, 1.95, 3.60, segs=16, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    bm_add_cylinder(bm, (0,  2.8, 0), 1.65, 1.15, 2.40, segs=16, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_cylinder(bm, (0,  4.8, 0), 0.95, 0.35, 2.10, segs=12, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    bm_add_cylinder(bm, (0,  6.8, 0), 0.14, 0.05, 2.40, segs=10, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_sphere(bm, (0, 8.05, 0), (0.22, 0.22, 0.22), segs=12, rings=8, mat=MAT_EMISSIVE)
    bm_add_cylinder(bm, (0, -2.8, 0), 1.25, 1.85, 2.40, segs=16, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_cylinder(bm, (0, -4.6, 0), 0.45, 1.05, 1.60, segs=12, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    bm_add_sphere(bm, (0, -5.55, 0), (0.55, 0.45, 0.55), segs=16, rings=10, mat=MAT_ENGINE)
    for y_band, r_band in ((1.15, 2.12), (-0.95, 2.18), (2.55, 1.52)):
        bm_add_torus(bm, (0, y_band, 0), r_band, 0.11, major_segs=32, minor_segs=8, axis='Y', mat=MAT_EMISSIVE)
    for i in range(4):
        ang = (i / 4.0) * math.tau
        ca, sa = math.cos(ang), math.sin(ang)
        bm_add_box(bm, (ca * 3.15, 0.0, sa * 3.15), (2.75, 1.55, 1.75), rot=(0, -ang, 0), mat=MAT_PRIMARY, bevel=0.10)
        bm_add_box(bm, (ca * 4.55, 0.0, sa * 4.55), (0.25, 0.95, 1.25), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.03)
        bm_add_box(bm, (ca * 4.65, 0.0, sa * 4.65), (0.08, 0.72, 0.98), rot=(0, -ang, 0), mat=MAT_ENGINE)
        bm_add_box(bm, (ca * 2.45,  1.65, sa * 2.45), (2.10, 0.34, 0.44), rot=(0, -ang, 0.42), mat=MAT_DARK, bevel=0.04)
        bm_add_box(bm, (ca * 2.45, -1.65, sa * 2.45), (2.10, 0.34, 0.44), rot=(0, -ang, -0.42), mat=MAT_DARK, bevel=0.04)
        bm_add_box(bm, (ca * 4.20, 0.84, sa * 4.20), (0.65, 0.10, 0.16), rot=(0, -ang, 0), mat=MAT_EMISSIVE)
    return bm


def build_citadel_outer_ring_legacy():
    """Legacy counter-rotating outer ring (kept in voidforge_assets.blend for reference)."""
    bm = bmesh.new()
    bm_add_torus(bm, (0,  0.32, 0), 6.20, 0.36, major_segs=56, minor_segs=10, axis='Y', mat=MAT_PRIMARY)
    bm_add_torus(bm, (0, -0.32, 0), 6.20, 0.36, major_segs=56, minor_segs=10, axis='Y', mat=MAT_DARK)
    bm_add_torus(bm, (0,  0.00, 0), 6.56, 0.10, major_segs=56, minor_segs=8,  axis='Y', mat=MAT_EMISSIVE)
    for i in range(8):
        ang = (i / 8.0) * math.tau
        ca, sa = math.cos(ang), math.sin(ang)
        bm_add_box(bm, (ca * 6.20, 0.0, sa * 6.20), (1.05, 1.15, 1.35), rot=(0, -ang, 0), mat=MAT_PRIMARY, bevel=0.07)
        bm_add_box(bm, (ca * 6.75, 0.0, sa * 6.75), (0.12, 0.55, 0.72), rot=(0, -ang, 0), mat=MAT_ENGINE)
        if i % 2 == 0:
            bm_add_box(bm, (ca * 4.95, 0.0, sa * 4.95), (2.20, 0.28, 0.36), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.03)
    return bm


def build_citadel_core():
    """Monumental Sovereign-Class Megastructure Citadel core."""
    bm = bmesh.new()

    # 1. Central Armored Octagonal Fortress Core (stepped megastructure tiers)
    bm_add_cylinder(bm, (0,  0.00, 0), 3.45, 3.25, 4.40, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    bm_add_cylinder(bm, (0,  0.00, 0), 3.68, 3.68, 1.10, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    # Upper stepped command citadel tiers
    bm_add_cylinder(bm, (0,  3.20, 0), 2.85, 2.35, 2.60, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_cylinder(bm, (0,  5.30, 0), 2.10, 1.45, 2.20, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    bm_add_cylinder(bm, (0,  7.25, 0), 1.25, 0.65, 2.10, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    # Sovereign Command Crown & Observation Spire
    bm_add_cylinder(bm, (0,  9.20, 0), 0.55, 0.18, 2.20, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    bm_add_cylinder(bm, (0, 11.20, 0), 0.14, 0.04, 2.40, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_sphere(bm, (0, 12.50, 0), (0.30, 0.30, 0.30), segs=14, rings=10, mat=MAT_EMISSIVE)
    # Crown halo antenna ring
    bm_add_torus(bm, (0, 8.65, 0), 1.35, 0.10, major_segs=32, minor_segs=8, axis='Y', mat=MAT_DARK)
    bm_add_torus(bm, (0, 8.65, 0), 1.45, 0.05, major_segs=32, minor_segs=6, axis='Y', mat=MAT_EMISSIVE)

    # 2. Deep Ventral Fusion Reactor Keel & Containment Cage
    bm_add_cylinder(bm, (0, -3.15, 0), 2.30, 3.05, 2.50, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    bm_add_cylinder(bm, (0, -5.20, 0), 1.35, 2.10, 2.10, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_PRIMARY)
    bm_add_cylinder(bm, (0, -6.95, 0), 0.60, 1.20, 1.70, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
    # Exposed Glowing Cyan Fusion Core + Containment Rings
    bm_add_sphere(bm, (0, -8.10, 0), (1.05, 0.90, 1.05), segs=20, rings=14, mat=MAT_ENGINE)
    bm_add_torus(bm, (0, -7.75, 0), 1.35, 0.12, major_segs=32, minor_segs=8, axis='Y', mat=MAT_DARK)
    bm_add_torus(bm, (0, -8.45, 0), 1.15, 0.10, major_segs=32, minor_segs=8, axis='Y', mat=MAT_DARK)

    # 3. Illuminated Megacity Observation Decks (multi-tier glowing amber window bands)
    for y_band, r_band, tube in (
        ( 1.55, 3.42, 0.12),
        ( 0.85, 3.56, 0.10),
        (-0.85, 3.56, 0.10),
        (-1.60, 3.42, 0.12),
        ( 3.55, 2.68, 0.11),
        ( 5.45, 1.88, 0.10),
        (-3.45, 2.75, 0.10),
    ):
        bm_add_torus(bm, (0, y_band, 0), r_band, tube, major_segs=40, minor_segs=8, axis='Y', mat=MAT_EMISSIVE)

    # 4. Four Colossal Cardinal Capital Docking Pylons / Super-Hangars
    for i in range(4):
        ang = (i / 4.0) * math.tau
        ca, sa = math.cos(ang), math.sin(ang)
        # Massive armored hangar superstructure arm
        bm_add_box(bm, (ca * 4.55, 0.0, sa * 4.55), (4.10, 2.20, 2.65), rot=(0, -ang, 0), mat=MAT_PRIMARY, bevel=0.14)
        # Upper & lower cantilevered flight-deck armor overhangs
        bm_add_box(bm, (ca * 5.20,  1.32, sa * 5.20), (3.40, 0.42, 2.15), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.06)
        bm_add_box(bm, (ca * 5.20, -1.32, sa * 5.20), (3.40, 0.42, 2.15), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.06)
        # Recessed dark capital hangar mouth frame
        bm_add_box(bm, (ca * 6.62, 0.0, sa * 6.62), (0.36, 1.48, 1.95), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.04)
        # Glowing cyan hangar atmospheric containment field
        bm_add_box(bm, (ca * 6.76, 0.0, sa * 6.76), (0.10, 1.12, 1.56), rot=(0, -ang, 0), mat=MAT_ENGINE)
        # Illuminated amber approach guide strips on roof & floor
        bm_add_box(bm, (ca * 6.05,  1.56, sa * 6.05), (1.35, 0.12, 0.24), rot=(0, -ang, 0), mat=MAT_EMISSIVE)
        bm_add_box(bm, (ca * 6.05, -1.56, sa * 6.05), (1.35, 0.12, 0.24), rot=(0, -ang, 0), mat=MAT_EMISSIVE)
        # Heavy angled structural buttress ribs tying pylon to upper & lower citadel
        bm_add_box(bm, (ca * 3.70,  2.75, sa * 3.70), (3.45, 0.48, 0.68), rot=(0, -ang,  0.52), mat=MAT_DARK, bevel=0.05)
        bm_add_box(bm, (ca * 3.70, -2.75, sa * 3.70), (3.45, 0.48, 0.68), rot=(0, -ang, -0.52), mat=MAT_DARK, bevel=0.05)
        # Upper command bridge balcony jutting from tier 3
        bm_add_box(bm, (ca * 2.55,  5.35, sa * 2.55), (1.55, 0.72, 1.05), rot=(0, -ang, 0), mat=MAT_PRIMARY, bevel=0.06)
        bm_add_box(bm, (ca * 3.30,  5.35, sa * 3.30), (0.14, 0.34, 0.72), rot=(0, -ang, 0), mat=MAT_EMISSIVE)
        # Ventral reactor radiator fin
        bm_add_box(bm, (ca * 2.35, -5.80, sa * 2.35), (2.25, 2.40, 0.28), rot=(0, -ang, -0.35), mat=MAT_DARK, bevel=0.04)

    # 5. Four Diagonal Armored Shield-Generator & Sensor Bastions (8-fold megastructure richness)
    for i in range(4):
        ang = (i / 4.0) * math.tau + math.pi * 0.25
        ca, sa = math.cos(ang), math.sin(ang)
        # Armored vertical bastion tower
        bm_add_box(bm, (ca * 3.95,  0.40, sa * 3.95), (1.85, 4.60, 1.65), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.10)
        bm_add_box(bm, (ca * 4.35,  0.40, sa * 4.35), (1.15, 3.60, 1.15), rot=(0, -ang, 0), mat=MAT_PRIMARY, bevel=0.08)
        # Vertical glowing amber city-tower light strip
        bm_add_box(bm, (ca * 4.95,  0.40, sa * 4.95), (0.10, 2.85, 0.24), rot=(0, -ang, 0), mat=MAT_EMISSIVE)
        # Dorsal sensor spire atop each bastion
        bm_add_cylinder(bm, (ca * 4.15, 3.85, sa * 4.15), 0.18, 0.06, 2.40, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
        bm_add_sphere(bm, (ca * 4.15, 5.10, sa * 4.15), (0.18, 0.18, 0.18), segs=10, rings=8, mat=MAT_ENGINE)

    return bm


def build_citadel_outer_ring():
    """Massive tri-tiered counter-rotating orbital habitat & capital drydock ring."""
    bm = bmesh.new()

    # Main tri-tiered armored orbital ring (radius 9.20)
    bm_add_torus(bm, (0,  0.00, 0), 9.20, 0.56, major_segs=64, minor_segs=12, axis='Y', mat=MAT_PRIMARY)
    bm_add_torus(bm, (0,  0.66, 0), 9.20, 0.36, major_segs=64, minor_segs=10, axis='Y', mat=MAT_DARK)
    bm_add_torus(bm, (0, -0.66, 0), 9.20, 0.36, major_segs=64, minor_segs=10, axis='Y', mat=MAT_DARK)
    # Twin continuous glowing amber habitat window bands on outer rim
    bm_add_torus(bm, (0,  0.26, 0), 9.74, 0.09, major_segs=64, minor_segs=8, axis='Y', mat=MAT_EMISSIVE)
    bm_add_torus(bm, (0, -0.26, 0), 9.74, 0.09, major_segs=64, minor_segs=8, axis='Y', mat=MAT_EMISSIVE)
    # Inner glowing cyan magnetic stabilizer track
    bm_add_torus(bm, (0,  0.00, 0), 8.62, 0.10, major_segs=64, minor_segs=8, axis='Y', mat=MAT_ENGINE)

    # 8 Monumental Ring-Mounted Modules (alternating Capital Drydocks & Defense Bastions)
    for i in range(8):
        ang = (i / 8.0) * math.tau
        ca, sa = math.cos(ang), math.sin(ang)
        if i % 2 == 0:
            # Heavy Capital Drydock Cradle
            bm_add_box(bm, (ca * 9.20,  0.00, sa * 9.20), (1.85, 2.25, 2.40), rot=(0, -ang, 0), mat=MAT_PRIMARY, bevel=0.10)
            bm_add_box(bm, (ca * 9.65,  1.25, sa * 9.65), (1.50, 0.35, 1.95), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.05)
            bm_add_box(bm, (ca * 9.65, -1.25, sa * 9.65), (1.50, 0.35, 1.95), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.05)
            bm_add_box(bm, (ca * 10.15, 0.00, sa * 10.15), (0.14, 1.15, 1.55), rot=(0, -ang, 0), mat=MAT_ENGINE)
            bm_add_box(bm, (ca * 9.85,  1.48, sa * 9.85), (0.85, 0.10, 0.25), rot=(0, -ang, 0), mat=MAT_EMISSIVE)
            # Heavy structural spoke connecting inward toward docking plane
            bm_add_box(bm, (ca * 7.65,  0.00, sa * 7.65), (2.20, 0.42, 0.54), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.04)
        else:
            # Tall Armored Sensor / Defense Bastion straddling the ring
            bm_add_box(bm, (ca * 9.20,  0.00, sa * 9.20), (1.45, 3.10, 1.65), rot=(0, -ang, 0), mat=MAT_DARK, bevel=0.08)
            bm_add_box(bm, (ca * 9.55,  0.00, sa * 9.55), (0.95, 2.35, 1.15), rot=(0, -ang, 0), mat=MAT_PRIMARY, bevel=0.06)
            bm_add_box(bm, (ca * 10.05, 0.00, sa * 10.05), (0.10, 1.85, 0.22), rot=(0, -ang, 0), mat=MAT_EMISSIVE)
            # Dorsal & ventral antenna spires
            bm_add_cylinder(bm, (ca * 9.20,  2.35, sa * 9.20), 0.14, 0.05, 1.75, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)
            bm_add_cylinder(bm, (ca * 9.20, -2.35, sa * 9.20), 0.05, 0.14, 1.75, segs=8, rot=(math.radians(90), 0, 0), mat=MAT_DARK)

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
# 6. MASSIVE ANOMALY STRUCTURES (COMBAT, RELIC, ORE MEGALITH)
# ==============================================================================

def build_anom_rock():
    """Colossal fractured deep-space megalith boulder (unit radius ~1.0, scaled huge in-engine)."""
    bm = bmesh.new()
    rng = random.Random(9001)
    bmesh.ops.create_icosphere(bm, subdivisions=3, radius=1.0)
    # Sculpt dramatic ridges, flat cleavage planes, and deep craters
    craters = [
        (Vector((0.65, 0.45, 0.35)).normalized(), 0.42, 0.22),
        (Vector((-0.55, 0.25, 0.65)).normalized(), 0.38, 0.18),
        (Vector((0.15, -0.75, -0.45)).normalized(), 0.48, 0.24),
        (Vector((-0.70, -0.35, -0.35)).normalized(), 0.36, 0.19),
    ]
    for v in bm.verts:
        p = v.co.copy()
        n = p.normalized()
        # Elongated monolithic proportions
        p.x *= 1.22
        p.y *= 0.88
        p.z *= 1.08
        # Multi-frequency angular strata
        ridge = math.sin(n.x * 4.3 + n.z * 2.7) * 0.12 + math.cos(n.y * 5.8 - n.x * 3.1) * 0.09
        crag = math.sin(n.x * 11.2 + n.y * 9.5 + n.z * 7.8) * 0.045
        scale = 1.0 + ridge + crag + (rng.random() - 0.5) * 0.03
        for c_dir, c_rad, c_depth in craters:
            ang_dist = (n - c_dir).length
            if ang_dist < c_rad:
                t = ang_dist / c_rad
                # Raised rim, depressed bowl
                bowl = -c_depth * (1.0 - t * t) + (c_depth * 0.28 * math.exp(-((t - 0.88) ** 2) / 0.015))
                scale += bowl
        v.co = p * scale
    for f in bm.faces:
        f.material_index = MAT_PRIMARY
    # Add two massive jutting basalt spire shards embedded in the boulder
    bm_add_cylinder(bm, (0.55, 0.35, 0.20), 0.36, 0.08, 0.95, segs=7, rot=(0.45, 0.2, -0.65), mat=MAT_DARK)
    bm_add_cylinder(bm, (-0.50, -0.25, -0.30), 0.32, 0.06, 0.85, segs=7, rot=(-0.55, -0.3, 0.50), mat=MAT_DARK)
    return bm


def build_anom_combat():
    """Colossal cracked asteroid relay fortress for Combat Anomalies (orbitable centerpiece)."""
    bm = build_anom_rock()
    # Impale the monolith with an armored tactical relay spire + stabilizer rings
    bm_add_cylinder(bm, (0.0, 0.15, 0.0), 0.34, 0.18, 2.55, segs=10, rot=(0.08, 0.0, -0.05), mat=MAT_DARK)
    bm_add_cylinder(bm, (0.0, 1.38, 0.0), 0.22, 0.04, 0.65, segs=8, rot=(0.08, 0.0, -0.05), mat=MAT_EMISSIVE)
    bm_add_torus(bm, (0.0, 0.68, 0.0), 0.62, 0.065, major_segs=28, minor_segs=8, axis='Y', mat=MAT_DARK)
    bm_add_torus(bm, (0.0, -0.65, 0.0), 0.56, 0.055, major_segs=24, minor_segs=8, axis='Y', mat=MAT_DARK)
    for i in range(4):
        ang = (i / 4.0) * math.tau + 0.35
        ca, sa = math.cos(ang), math.sin(ang)
        bm_add_box(bm, (ca * 0.92, 0.10, sa * 0.92), (0.48, 0.22, 0.18), rot=(0.0, -ang, 0.25), mat=MAT_DARK, bevel=0.02)
        bm_add_box(bm, (ca * 1.12, 0.16, sa * 1.12), (0.14, 0.36, 0.08), rot=(0.0, -ang, 0.0), mat=MAT_EMISSIVE)
    return bm


def build_anom_relic():
    """Colossal ancient hollowed relic megastructure with towering arches & hidden vault alcoves."""
    bm = bmesh.new()
    # Massive fractured foundation platform ring with hollow center
    bm_add_torus(bm, (0.0, -0.35, 0.0), 0.92, 0.22, major_segs=32, minor_segs=10, axis='Y', mat=MAT_PRIMARY)
    bm_add_torus(bm, (0.0, -0.35, 0.0), 0.72, 0.05, major_segs=32, minor_segs=8, axis='Y', mat=MAT_ENGINE)
    # Upper broken sanctuary crown ring
    bm_add_torus(bm, (0.0, 0.62, 0.0), 0.78, 0.12, major_segs=28, minor_segs=8, axis='Y', mat=MAT_DARK)
    # 6 towering ancient monolith pillars + recessed alcove ribs (vaults hide between & inside these!)
    for i in range(6):
        ang = (i / 6.0) * math.tau
        ca, sa = math.cos(ang), math.sin(ang)
        h = 1.45 if (i % 2 == 0) else 1.12
        bm_add_box(bm, (ca * 0.92, 0.12, sa * 0.92), (0.28, h, 0.34), rot=(0.0, -ang, 0.12 if i % 2 == 0 else -0.08), mat=MAT_PRIMARY, bevel=0.03)
        bm_add_box(bm, (ca * 0.80, 0.15, sa * 0.80), (0.08, h * 0.78, 0.10), rot=(0.0, -ang, 0.0), mat=MAT_EMISSIVE)
        # Outer buttress wing creating deep shadowed hiding pockets
        bm_add_box(bm, (ca * 1.18, -0.10, sa * 1.18), (0.42, 0.68, 0.22), rot=(0.0, -ang + 0.35, 0.18), mat=MAT_DARK, bevel=0.02)
    # Central suspended ancient obelisk core
    bm_add_cylinder(bm, (0.0, 0.18, 0.0), 0.24, 0.05, 1.35, segs=6, rot=(0.0, 0.0, 0.0), mat=MAT_DARK)
    bm_add_cylinder(bm, (0.0, -0.58, 0.0), 0.05, 0.24, 0.55, segs=6, rot=(0.0, 0.0, 0.0), mat=MAT_DARK)
    bm_add_torus(bm, (0.0, 0.15, 0.0), 0.38, 0.035, major_segs=24, minor_segs=8, axis='X', mat=MAT_ENGINE)
    bm_add_torus(bm, (0.0, 0.15, 0.0), 0.38, 0.035, major_segs=24, minor_segs=8, axis='Z', mat=MAT_EMISSIVE)
    return bm


# ==============================================================================
# MAIN PIPELINE
# ==============================================================================

def main():
    clear_scene()
    mats = create_materials()

    col_ships = ensure_collection("Ships")
    col_station = ensure_collection("Station_And_Dockyard")
    col_station_legacy = ensure_collection("Station_Legacy")
    col_ore = ensure_collection("Ore_Asteroids")
    col_anom = ensure_collection("Anomaly_Structures")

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
    finalize_and_export("citadel_legacy", build_citadel_core_legacy(), mats, col_station_legacy, display_offset=(-42.0, -22.0, 0.0), export_vfmesh=False)
    finalize_and_export("citadel_ring_legacy", build_citadel_outer_ring_legacy(), mats, col_station_legacy, display_offset=(-42.0, -22.0, 0.0), export_vfmesh=False)
    finalize_and_export("dockyard_hangar", build_dockyard_hangar(), mats, col_station, display_offset=(28.0, -22.0, 0.0))
    finalize_and_export("stargate", build_stargate(), mats, col_station, display_offset=(-20.0, -22.0, 0.0))

    for i in range(8):
        finalize_and_export(f"asteroid_{i}", build_asteroid_variant(i), mats, col_ore, display_offset=(i * 3.5, 36.0, 0.0))

    finalize_and_export("anom_rock", build_anom_rock(), mats, col_anom, display_offset=(-14.0, 48.0, 0.0))
    finalize_and_export("anom_combat", build_anom_combat(), mats, col_anom, display_offset=(0.0, 48.0, 0.0))
    finalize_and_export("anom_relic", build_anom_relic(), mats, col_anom, display_offset=(14.0, 48.0, 0.0))

    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUT)
    print(f"Saved master Blender file: {BLEND_OUT}")
    print("ALL VOIDFORGE ASSETS GENERATED SUCCESSFULLY!")


if __name__ == "__main__":
    main()
