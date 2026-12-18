#!/usr/bin/env python3
"""Generate the first authored Voidforge heavy assault frigate GLB.
Requires: pip install trimesh numpy
Coordinate convention: forward -X, aft +X, up +Z; units are meters.
"""
import os
import numpy as np
import trimesh
from trimesh.visual.material import PBRMaterial

OUT = os.path.join(os.path.dirname(__file__), "Voidforge_Heavy_Assault_Frigate_v01.glb")
M = {
 "armor": PBRMaterial(name="Ceramic_Armour", baseColorFactor=[174,181,184,255], metallicFactor=.72, roughnessFactor=.34),
 "secondary": PBRMaterial(name="Secondary_Armour", baseColorFactor=[105,120,130,255], metallicFactor=.76, roughnessFactor=.38),
 "structure": PBRMaterial(name="Graphite_Structure", baseColorFactor=[36,47,57,255], metallicFactor=.82, roughnessFactor=.43),
 "glass": PBRMaterial(name="Cyan_Bridge_Glazing", baseColorFactor=[40,190,215,255], metallicFactor=.3, roughnessFactor=.18, emissiveFactor=[.02,.28,.42]),
 "amber": PBRMaterial(name="Amber_Emitters", baseColorFactor=[255,130,35,255], metallicFactor=.2, roughnessFactor=.22, emissiveFactor=[1,.16,.01]),
 "recess": PBRMaterial(name="Deep_Recesses", baseColorFactor=[10,17,23,255], metallicFactor=.4, roughnessFactor=.6),
}
scene = trimesh.Scene()
def add(name, mesh, material):
    mesh.visual = trimesh.visual.TextureVisuals(material=M[material])
    scene.add_geometry(mesh, geom_name=name, node_name=name)
def box(name, pos, size, material):
    mesh = trimesh.creation.box(extents=size)
    mesh.apply_translation(pos)
    add(name, mesh, material)
def cyl_x(name, pos, radius, length, material):
    mesh = trimesh.creation.cylinder(radius=radius, height=length, sections=16)
    mesh.apply_transform(trimesh.transformations.rotation_matrix(np.pi/2, [0,1,0]))
    mesh.apply_translation(pos)
    add(name, mesh, material)

# Faceted wedge hull: pointed bow at -X, broad armored stern at +X.
sections = [(-15,.10,.28),(-13.5,1,.72),(-10.5,2.35,1.45),(-6,3.65,2.05),(0,4.35,2.35),(7.5,4.55,2.45),(12.5,4,2.25),(15,3.1,1.9)]
ring = [(0,1),(.72,.82),(1,.35),(.88,-.48),(.52,-.88),(0,-1),(-.52,-.88),(-.88,-.48),(-1,.35),(-.72,.82)]
v = np.array([[x,y*w,z*h] for x,w,h in sections for y,z in ring])
f=[]
n=len(ring)
for s in range(len(sections)-1):
    for j in range(n):
        a=s*n+j; b=s*n+(j+1)%n; c=(s+1)*n+(j+1)%n; d=(s+1)*n+j
        f.extend([[a,b,c],[a,c,d]])
for j in range(1,n-1):
    f.extend([[0,j+1,j],[(len(sections)-1)*n,(len(sections)-1)*n+j,(len(sections)-1)*n+j+1]])
add("Primary_Wedge_Hull", trimesh.Trimesh(vertices=v, faces=np.array(f), process=True), "armor")

# Structural spine and keel.
box("Dorsal_Spine",(1,0,1.82),(22,1.55,.72),"structure")
box("Ventral_Keel",(2,0,-1.82),(23,1.8,.72),"structure")

# Layered shoulder armor, repeated as distinct geometry.
for side in (-1,1):
    for i,(x,w,z,sx,sy,sz) in enumerate([(-10.5,1.65,1.48,5.2,1.15,.42),(-5.5,2.65,2.12,6,1.35,.48),(1,3.1,2.35,6.8,1.45,.5),(7.8,3,2.28,5.4,1.4,.48)]):
        box(f"Shoulder_Plate_{side}_{i}",(x,side*w,z),(sx,sy,sz),"secondary")
        box(f"Plate_Underlay_{side}_{i}",(x+.1,side*w,z-.27),(sx*.92,sy*.88,.16),"structure")
    for i,x in enumerate([-7,-3,1,5,9]):
        box(f"Side_Rib_{side}_{i}",(x,side*3.6,.05),(2,.24,.9),"structure")
        box(f"Maintenance_Hatch_{side}_{i}",(x+.12,side*3.74,.12),(1.05,.06,.42),"secondary")

# Dorsal modular armor.
for i,x in enumerate([-8,-4,0,4,8,11]):
    box(f"Dorsal_Armor_{i}",(x,0,2.58),(2.6,2.05,.36),"armor")
    box(f"Dorsal_Inset_{i}",(x,0,2.79),(1.45,1.1,.07),"secondary")

# Elevated, stepped bridge and cyan glazing.
box("Bridge_Base",(3.5,0,3.05),(4.8,2.65,.62),"structure")
box("Bridge_Cabin",(3,0,3.58),(3.65,2,.82),"armor")
box("Bridge_Fore_Slope",(1,0,3.58),(1.25,2.02,.68),"secondary")
box("Bridge_Canopy",(1.15,0,3.88),(1.55,1.55,.16),"glass")
box("Bridge_Aft_Block",(5.2,0,3.65),(1.25,2.2,.72),"secondary")
for side in (-1,1):
    box(f"Bridge_Side_Window_{side}",(3.2,side*1.015,3.7),(1.7,.035,.22),"glass")
    box(f"Sensor_Mast_{side}",(5.2,side*.72,4.25),(.22,.22,1.05),"structure")

# Aft engineering block and triple armored engine nacelles.
box("Aft_Engineering_Block",(11.1,0,1.1),(5.2,5.7,2.55),"structure")
for side in (-1,0,1):
    y=side*2.35
    cyl_x(f"Engine_Nacelle_{side}",(13.3,y,.45),.92,4,"secondary")
    cyl_x(f"Engine_Recess_{side}",(15.34,y,.45),.68,.22,"recess")
    cyl_x(f"Engine_Emitter_{side}",(15.48,y,.45),.43,.12,"amber")
    box(f"Engine_Top_Armor_{side}",(12.5,y,1.28),(3.8,1.45,.42),"armor")

# Twin dorsal weapon stations, each with paired forward barrels.
for side in (-1,1):
    for i,x in enumerate([6.4,10]):
        box(f"Turret_Base_{side}_{i}",(x,side*2.35,2.75),(1.7,1.15,.42),"structure")
        box(f"Turret_Mantlet_{side}_{i}",(x-.2,side*2.35,3.05),(1.1,.88,.48),"secondary")
        for j,dy in enumerate([-.22,.22]):
            cyl_x(f"Turret_Barrel_{side}_{i}_{j}",(x-1.05,side*2.35+dy,3.08),.105,1.7,"structure")

box("Forward_Sensor_Housing",(-11.2,0,1.2),(2.4,1.35,.42),"structure")
box("Forward_Cyan_Sensor",(-12.25,0,1.22),(.16,.88,.18),"glass")
for side in (-1,1):
    for i,x in enumerate([8.8,11.2,13.1]):
        box(f"Amber_Navigation_Light_{side}_{i}",(x,side*3.55,.9),(.28,.12,.18),"amber")

os.makedirs(os.path.dirname(OUT), exist_ok=True)
scene.export(OUT)
print(f"Wrote {OUT} with {len(scene.geometry)} named mesh components")
