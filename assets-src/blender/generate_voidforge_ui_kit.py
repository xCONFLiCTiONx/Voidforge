"""
Voidforge 3D HUD, Menu Frame & Icon Kit (Blender 5.3)
Builds a dark-gray + orange sci-fi 3D UI kit (modal menu frame, nav button plate,
and 6 sculpted 3D HUD icons), saves voidforge_ui_kit.blend, and renders a preview PNG.
"""
import bpy
import bmesh
import math
import os
from mathutils import Vector, Matrix, Euler

BLEND_OUT = r"E:\Voidforge\assets-src\blender\voidforge_ui_kit.blend"
PREVIEW_OUT = r"C:\Users\Michael\.gemini\antigravity\brain\9e231d83-7024-475f-a07b-9cff805a9af7\voidforge_ui_kit_preview.png"

def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)

def make_mat(name, base_col, metallic=0.85, rough=0.28, em_col=None, em_str=0.0):
    m = bpy.data.materials.new(name=name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = (*base_col, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = rough
    if em_col and "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = (*em_col, 1.0)
        bsdf.inputs["Emission Strength"].default_value = em_str
    return m

def add_box(bm, center, size, rot=(0, 0, 0), mat=0, bevel=0.02):
    sub = bmesh.new()
    bmesh.ops.create_cube(sub, size=1.0)
    bmesh.ops.transform(sub, matrix=Matrix.Diagonal((size[0], size[1], size[2], 1.0)), verts=sub.verts)
    if bevel > 0:
        bmesh.ops.bevel(sub, geom=list(sub.edges), offset=bevel, offset_type='OFFSET', segments=2, profile=0.5, affect='EDGES')
    m = Matrix.Translation(Vector(center)) @ Euler(rot, 'XYZ').to_matrix().to_4x4()
    bmesh.ops.transform(sub, matrix=m, verts=sub.verts)
    for f in sub.faces:
        f.material_index = mat
    # merge into bm
    vert_map = {}
    for v in sub.verts:
        vert_map[v.index] = bm.verts.new(v.co)
    for f in sub.faces:
        try:
            nf = bm.faces.new([vert_map[v.index] for v in f.verts])
            nf.material_index = f.material_index
        except ValueError:
            pass
    sub.free()

def add_cyl(bm, center, r1, r2, depth, segs=24, rot=(0, 0, 0), mat=0):
    sub = bmesh.new()
    bmesh.ops.create_cone(sub, cap_ends=True, cap_tris=False, segments=segs, radius1=r1, radius2=r2, depth=depth)
    m = Matrix.Translation(Vector(center)) @ Euler(rot, 'XYZ').to_matrix().to_4x4()
    bmesh.ops.transform(sub, matrix=m, verts=sub.verts)
    vert_map = {}
    for v in sub.verts:
        vert_map[v.index] = bm.verts.new(v.co)
    for f in sub.faces:
        try:
            nf = bm.faces.new([vert_map[v.index] for v in f.verts])
            nf.material_index = mat
        except ValueError:
            pass
    sub.free()

def create_obj(name, bm, mats, location=(0, 0, 0)):
    mesh = bpy.data.meshes.new(name)
    bm.normal_update()
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    for m in mats:
        obj.data.materials.append(m)
    obj.location = Vector(location)
    return obj

def build_modal_frame(mats):
    bm = bmesh.new()
    w, h = 6.4, 3.8
    # Dark recessed glass backplate
    add_box(bm, (0, 0, -0.10), (w - 0.16, h - 0.16, 0.08), mat=1, bevel=0.01)
    # Top, bottom, left, right beveled titanium armor rails
    add_box(bm, (0, h * 0.5, 0), (w, 0.22, 0.24), mat=0, bevel=0.03)
    add_box(bm, (0, -h * 0.5, 0), (w, 0.22, 0.24), mat=0, bevel=0.03)
    add_box(bm, (-w * 0.5, 0, 0), (0.22, h, 0.24), mat=0, bevel=0.03)
    add_box(bm, (w * 0.5, 0, 0), (0.22, h, 0.24), mat=0, bevel=0.03)
    # Header bar plate
    add_box(bm, (0, h * 0.5 - 0.42, -0.02), (w - 0.36, 0.48, 0.10), mat=0, bevel=0.02)
    # Glowing orange top accent strip + header divider
    add_box(bm, (0, h * 0.5 + 0.08, 0.10), (w * 0.65, 0.05, 0.06), mat=2, bevel=0.01)
    add_box(bm, (0, h * 0.5 - 0.68, 0.04), (w - 0.50, 0.035, 0.05), mat=3, bevel=0.008)
    # 4 Corner reinforced tactical brackets
    for sx in (-1, 1):
        for sy in (-1, 1):
            add_box(bm, (sx * (w * 0.5 - 0.04), sy * (h * 0.5 - 0.04), 0.06), (0.48, 0.48, 0.28), mat=0, bevel=0.03)
            add_box(bm, (sx * (w * 0.5 - 0.04), sy * (h * 0.5 - 0.04), 0.20), (0.16, 0.16, 0.05), mat=2, bevel=0.01)
    # Interior bento card slots
    add_box(bm, (-1.45, -0.35, -0.03), (2.75, 2.25, 0.08), mat=0, bevel=0.02)
    add_box(bm, (1.45, -0.35, -0.03), (2.75, 2.25, 0.08), mat=0, bevel=0.02)
    return create_obj("VF_UI_ModalFrame", bm, mats, location=(0.0, 0.6, 0.0))

def build_nav_button(mats, loc):
    bm = bmesh.new()
    add_box(bm, (0, 0, 0), (1.75, 0.52, 0.16), mat=0, bevel=0.03)
    add_box(bm, (-0.78, 0, 0.08), (0.09, 0.36, 0.05), mat=2, bevel=0.01)
    add_box(bm, (0.10, 0, 0.07), (1.30, 0.12, 0.03), mat=3, bevel=0.005)
    return create_obj("VF_UI_NavButton", bm, mats, location=loc)

def build_icon_cargo(mats, loc):
    bm = bmesh.new()
    add_box(bm, (0, 0, 0), (0.76, 0.64, 0.64), mat=0, bevel=0.04)
    add_box(bm, (0, 0, 0.32), (0.82, 0.14, 0.08), mat=2, bevel=0.01)
    add_box(bm, (0, 0.24, 0.32), (0.52, 0.08, 0.06), mat=3, bevel=0.01)
    return create_obj("VF_Icon_Cargo", bm, mats, location=loc)

def build_icon_shield(mats, loc):
    bm = bmesh.new()
    add_cyl(bm, (0, 0, 0), 0.44, 0.44, 0.18, segs=6, rot=(math.pi * 0.5, 0, 0), mat=0)
    add_cyl(bm, (0, 0, 0.10), 0.28, 0.28, 0.08, segs=6, rot=(math.pi * 0.5, 0, 0), mat=3)
    return create_obj("VF_Icon_Shield", bm, mats, location=loc)

def build_icon_relic(mats, loc):
    bm = bmesh.new()
    add_cyl(bm, (0, 0, 0), 0.42, 0.08, 0.78, segs=6, rot=(0, 0, 0), mat=0)
    add_cyl(bm, (0, 0, 0), 0.46, 0.46, 0.10, segs=18, rot=(math.pi * 0.5, 0, 0), mat=4)
    return create_obj("VF_Icon_Relic", bm, mats, location=loc)

def build_icon_skill(mats, loc):
    bm = bmesh.new()
    add_cyl(bm, (0, 0, 0), 0.36, 0.36, 0.22, segs=12, rot=(math.pi * 0.5, 0, 0), mat=0)
    add_box(bm, (0, 0, 0.12), (0.58, 0.10, 0.08), rot=(0, 0, 0.6), mat=2, bevel=0.01)
    add_box(bm, (0, 0, 0.12), (0.58, 0.10, 0.08), rot=(0, 0, -0.6), mat=3, bevel=0.01)
    return create_obj("VF_Icon_Skills", bm, mats, location=loc)

def main():
    clear_scene()
    mats = [
        make_mat("UI_Titanium", (0.14, 0.15, 0.19), metallic=0.88, rough=0.26),
        make_mat("UI_DarkGlass", (0.04, 0.05, 0.07), metallic=0.15, rough=0.10),
        make_mat("UI_OrangeGlow", (0.95, 0.50, 0.12), metallic=0.1, rough=0.15, em_col=(0.95, 0.50, 0.12), em_str=5.5),
        make_mat("UI_CyanGlow", (0.22, 0.78, 1.0), metallic=0.1, rough=0.15, em_col=(0.22, 0.78, 1.0), em_str=4.5),
        make_mat("UI_VioletGlow", (0.72, 0.42, 1.0), metallic=0.1, rough=0.15, em_col=(0.72, 0.42, 1.0), em_str=5.0),
    ]

    build_modal_frame(mats)
    build_nav_button(mats, (-2.3, -2.05, 0.0))
    build_icon_cargo(mats, (-0.5, -2.05, 0.0))
    build_icon_shield(mats, (0.7, -2.05, 0.0))
    build_icon_relic(mats, (1.9, -2.05, 0.0))
    build_icon_skill(mats, (3.1, -2.05, 0.0))

    # Studio lighting + Camera
    scene = bpy.context.scene
    scene.world = bpy.data.worlds.new("UI_World")
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.025, 0.028, 0.040, 1.0)
        bg.inputs["Strength"].default_value = 0.8

    cam_data = bpy.data.cameras.new("Cam")
    cam_obj = bpy.data.objects.new("Cam", cam_data)
    scene.collection.objects.link(cam_obj)
    cam_obj.location = Vector((0.4, -3.2, 8.6))
    direction = Vector((0.1, -0.35, 0.0)) - cam_obj.location
    cam_obj.rotation_euler = direction.to_track_quat('-Z', 'Y').to_euler()
    scene.camera = cam_obj

    for name, loc, energy, col in [
        ("KeyLight", (4.5, -3.5, 6.5), 450.0, (1.0, 0.88, 0.76)),
        ("RimLight", (-5.0, 4.0, 4.0), 320.0, (0.45, 0.78, 1.0)),
    ]:
        ldata = bpy.data.lights.new(name, type='AREA')
        ldata.energy = energy
        ldata.color = col
        ldata.size = 3.5
        lobj = bpy.data.objects.new(name, ldata)
        scene.collection.objects.link(lobj)
        lobj.location = Vector(loc)

    os.makedirs(os.path.dirname(BLEND_OUT), exist_ok=True)
    os.makedirs(os.path.dirname(PREVIEW_OUT), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUT)

    scene.render.engine = 'BLENDER_EEVEE'
    scene.render.resolution_x = 1280
    scene.render.resolution_y = 720
    scene.render.filepath = PREVIEW_OUT
    bpy.ops.render.render(write_still=True)

    # Export transparent orthographic PNG sprites to both Windows and Android
    win_ui_dir = r"E:\Voidforge\windows\Assets\UI"
    and_ui_dir = r"E:\Voidforge\android\app\src\main\assets\ui"
    os.makedirs(win_ui_dir, exist_ok=True)
    os.makedirs(and_ui_dir, exist_ok=True)

    scene.render.film_transparent = True
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGBA'

    ortho_cam_data = bpy.data.cameras.new("OrthoUICam")
    ortho_cam_data.type = 'ORTHO'
    ortho_cam = bpy.data.objects.new("OrthoUICam", ortho_cam_data)
    scene.collection.objects.link(ortho_cam)
    scene.camera = ortho_cam

    exports = [
        ("VF_UI_ModalFrame", "ui_modal_frame.png", 1024, 640, 6.9),
        ("VF_UI_NavButton",  "ui_nav_button.png",  256,  80,  1.95),
        ("VF_Icon_Cargo",    "icon_cargo.png",     128,  128, 1.10),
        ("VF_Icon_Shield",   "icon_shield.png",    128,  128, 1.10),
        ("VF_Icon_Relic",    "icon_relic.png",     128,  128, 1.10),
        ("VF_Icon_Skills",   "icon_skills.png",    128,  128, 1.10),
    ]
    all_ui_objs = [bpy.data.objects[e[0]] for e in exports]
    import shutil
    for obj_name, fname, rx, ry, ortho_scale in exports:
        for o in all_ui_objs:
            o.hide_render = (o.name != obj_name)
        target = bpy.data.objects[obj_name]
        ortho_cam.location = Vector((target.location.x, target.location.y, target.location.z + 5.0))
        ortho_cam.rotation_euler = Euler((0.0, 0.0, 0.0), 'XYZ')
        ortho_cam_data.ortho_scale = ortho_scale
        scene.render.resolution_x = rx
        scene.render.resolution_y = ry
        out_win = os.path.join(win_ui_dir, fname)
        out_and = os.path.join(and_ui_dir, fname)
        scene.render.filepath = out_win
        bpy.ops.render.render(write_still=True)
        shutil.copy2(out_win, out_and)
        print(f"Exported {fname} -> Windows & Android")

    for o in all_ui_objs:
        o.hide_render = False
    scene.camera = cam_obj
    scene.render.film_transparent = False
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUT)
    print(f"Saved {BLEND_OUT} and rendered all UI sprites!")

if __name__ == "__main__":
    main()
