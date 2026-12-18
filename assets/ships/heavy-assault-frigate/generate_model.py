#!/usr/bin/env python3
"""Build Voidforge's authored Heavy Assault Frigate GLB. pip install trimesh numpy.
Axes: forward -X, aft +X, up +Z. Units: meters. Run from any directory.
"""
from pathlib import Path
import numpy as np
import trimesh
from trimesh.visual.material import PBRMaterial

OUT=Path(__file__).with_name("Voidforge_Heavy_Assault_Frigate_v01.glb")
M={
 "armor":PBRMaterial(name="Titanium_Ceramic_Armor",baseColorFactor=[166,177,184,255],metallicFactor=.78,roughnessFactor=.34),
 "light":PBRMaterial(name="Pale_Armor_Edges",baseColorFactor=[207,211,211,255],metallicFactor=.72,roughnessFactor=.30),
 "secondary":PBRMaterial(name="Secondary_Armor",baseColorFactor=[83,101,113,255],metallicFactor=.8,roughnessFactor=.4),
 "structure":PBRMaterial(name="Graphite_Structure",baseColorFactor=[28,39,49,255],metallicFactor=.84,roughnessFactor=.48),
 "glass":PBRMaterial(name="Cyan_Sensor_Glass",baseColorFactor=[28,155,184,255],metallicFactor=.35,roughnessFactor=.16,emissiveFactor=[.01,.16,.24]),
 "amber":PBRMaterial(name="Amber_Light",baseColorFactor=[255,116,27,255],metallicFactor=.2,roughnessFactor=.2,emissiveFactor=[.8,.12,.015]),
 "black":PBRMaterial(name="Recess_Black",baseColorFactor=[7,12,18,255],metallicFactor=.45,roughnessFactor=.62)}
S=trimesh.Scene()
def add(n,m,mat):
 m.visual=trimesh.visual.TextureVisuals(material=M[mat]); S.add_geometry(m,geom_name=n,node_name=n)
def box(n,p,d,mat,rot=None):
 m=trimesh.creation.box(extents=d)
 if rot is not None:m.apply_transform(trimesh.transformations.euler_matrix(*rot,axes="sxyz"))
 m.apply_translation(p);add(n,m,mat)
def cyl(n,p,r,h,mat,axis="x",seg=20):
 m=trimesh.creation.cylinder(radius=r,height=h,sections=seg)
 if axis=="x":m.apply_transform(trimesh.transformations.rotation_matrix(np.pi/2,[0,1,0]))
 elif axis=="y":m.apply_transform(trimesh.transformations.rotation_matrix(np.pi/2,[1,0,0]))
 m.apply_translation(p);add(n,m,mat)
def hull(n,st,mat):
 ring=[(0,1),(.55,.94),(.94,.55),(1,.05),(.88,-.55),(.5,-.92),(0,-1),(-.5,-.92),(-.88,-.55),(-1,.05),(-.94,.55),(-.55,.94)]
 v=np.array([[x,y*w,z*h] for x,w,h in st for y,z in ring]); f=[]; q=len(ring)
 for i in range(len(st)-1):
  for j in range(q):
   a=i*q+j;b=i*q+(j+1)%q;c=(i+1)*q+(j+1)%q;d=(i+1)*q+j;f.extend([[a,b,c],[a,c,d]])
 for j in range(1,q-1):
  f.extend([[0,j+1,j],[(len(st)-1)*q,(len(st)-1)*q+j,(len(st)-1)*q+j+1]])
 add(n,trimesh.Trimesh(vertices=v,faces=np.asarray(f),process=True),mat)

# Broad, flattened-cut bow and heavy wedge hull; broad shoulders and a deep keel.
hull("01_Primary_Armored_Wedge_Hull",[(-18,.52,.28),(-16.5,1.05,.52),(-14,1.8,.78),(-10.5,2.75,1.18),(-6,3.75,1.55),(0,4.15,1.70),(6,4.35,1.74),(10.5,4.05,1.62),(14,3.45,1.38),(16,2.75,1.16)],"armor")
hull("02_Ventral_Keel",[(-12,.55,.25),(-8,1.05,.42),(0,1.25,.52),(9,1.35,.55),(14,.95,.4)],"structure")
box("03_Dorsal_Spine",(1,0,1.92),(25,1.55,.56),"structure")
# Distinct layered shoulder armor, service panels, ribs, and fasteners.
for side in (-1,1):
 for i,(x,y,z,l,w,h) in enumerate([(-11,1.6,1.1,5.3,1,.32),(-6.3,2.55,1.55,5.4,1.1,.36),(-1,3.05,1.82,6.4,1.25,.4),(5.2,3.1,1.82,6.2,1.2,.4),(10.7,2.75,1.65,4.6,1.05,.36)]):
  box(f"Armor_Shoulder_{side}_{i}",(x,side*y,z),(l,w,h),"secondary",rot=(0,side*.035,side*.025))
  box(f"Armor_Shoulder_Cap_{side}_{i}",(x-.12,side*y,z+h*.62),(l*.88,w*.78,.13),"light",rot=(0,side*.035,side*.025))
 for i,x in enumerate([-10,-6,-2,2,6,10,13]):
  box(f"External_Structural_Rib_{side}_{i}",(x,side*3.52,.0),(1.65,.22,.78),"structure")
  box(f"Side_Service_Panel_{side}_{i}",(x+.08,side*3.66,.12),(1,.07,.34),"secondary")
  for j in range(3):box(f"Panel_Fastener_{side}_{i}_{j}",(x-.34+j*.34,side*3.715,.13),(.055,.025,.055),"light")
# Raised dorsal armor blocks with dark inset channels and bright edge rails.
for i,x in enumerate([-9,-5,-1,3,7,11]):
 box(f"Dorsal_Armor_Module_{i}",(x,0,2.18),(2.7,1.92,.32),"armor")
 box(f"Dorsal_Recessed_Channel_{i}",(x,0,2.36),(1.65,.72,.055),"black")
 for side in (-1,1):box(f"Dorsal_Channel_Rail_{i}_{side}",(x,side*.48,2.4),(2.2,.09,.10),"light")
# Raised command citadel, sloped cyan canopy, side glazing, sensor masts.
box("Bridge_Armored_Foundation",(3.4,0,2.65),(5.2,2.45,.62),"structure")
box("Bridge_Main_Citadel",(3.4,0,3.18),(4,2.12,.82),"armor")
box("Bridge_Fore_Slope",(1.25,0,3.18),(1.25,2.16,.7),"secondary",rot=(0,-.22,0))
box("Bridge_Forward_Canopy",(.95,0,3.48),(.72,1.62,.16),"glass",rot=(0,-.18,0))
box("Bridge_Aft_Armor",(5.45,0,3.3),(1,2.3,.88),"secondary")
for side in (-1,1):
 box(f"Bridge_Side_Window_{side}",(3.45,side*1.075,3.28),(2.15,.035,.23),"glass")
 box(f"Bridge_Side_Armor_Brow_{side}",(3.45,side*1.13,3.48),(2.4,.16,.12),"light")
 box(f"Sensor_Mast_{side}",(5.25,side*.7,4.02),(.18,.18,1.05),"structure")
 box(f"Sensor_Mast_Crossbar_{side}",(5.25,side*.7,4.42),(.72,.15,.12),"secondary")
 box(f"Sensor_Mast_Lens_{side}",(5.25,side*.79,4.42),(.22,.07,.16),"glass")
# Armored aft reactor block, three independent recessed engine bells, inner emitters.
box("Aft_Reactor_Housing",(11.8,0,.55),(5.2,5.8,2.45),"structure")
box("Aft_Housing_Upper_Armor",(11.3,0,1.82),(5.4,4.8,.38),"secondary")
for idx,side in enumerate([-1,0,1]):
 y=side*2.25
 cyl(f"Engine_Nacelle_{idx}",(14,y,.22),.86,4.5,"secondary")
 cyl(f"Engine_Outer_Rim_{idx}",(16.28,y,.22),.91,.22,"light")
 cyl(f"Engine_Exhaust_Recess_{idx}",(16.42,y,.22),.68,.18,"black")
 cyl(f"Engine_Core_{idx}",(16.53,y,.22),.43,.12,"amber")
 cyl(f"Engine_Inner_Hub_{idx}",(16.6,y,.22),.18,.08,"glass")
 box(f"Engine_Upper_Cowl_{idx}",(13.6,y,1.12),(4.1,1.48,.38),"armor")
 for fin in range(4):box(f"Engine_Radiator_Fin_{idx}_{fin}",(12.5+fin*.62,y+side*.72,.15),(.16,.65,.92),"structure")
# Twin dorsal weapon stations with separate rings, mantlets, barrels and muzzles.
for side in (-1,1):
 for ti,x in enumerate([6.1,10.]):
  box(f"Turret_Ring_{side}_{ti}",(x,side*2.35,2.28),(1.85,1.42,.28),"structure")
  box(f"Turret_Armored_Mantlet_{side}_{ti}",(x-.12,side*2.35,2.58),(1.3,1.02,.5),"secondary")
  for bi,dy in enumerate([-.28,.28]):
   cyl(f"Forward_Rail_Cannon_{side}_{ti}_{bi}",(x-1.18,side*2.35+dy,2.62),.105,2,"structure")
   cyl(f"Cannon_Muzzle_{side}_{ti}_{bi}",(x-2.2,side*2.35+dy,2.62),.13,.16,"light")
# Bow sensors, deck vents, radiator slats, warning lamps and comms array.
box("Bow_Sensor_Armor",(-13.1,0,1.12),(2,1.55,.5),"structure")
box("Bow_Sensor_Glass",(-14.16,0,1.13),(.12,.92,.22),"glass")
for side in (-1,1):
 for i,x in enumerate([-7.5,-3.5,.5,4.5,8.5]):
  box(f"Deck_Vent_Housing_{side}_{i}",(x,side*1.38,2.34),(1.15,.38,.16),"structure")
  for sl in range(4):box(f"Deck_Vent_Slat_{side}_{i}_{sl}",(x-.38+sl*.25,side*1.38,2.44),(.08,.31,.035),"light")
 for i,x in enumerate([8.2,10.2,12.2,14.]):
  box(f"Amber_Navigation_Lamp_{side}_{i}",(x,side*3.28,.88),(.24,.12,.16),"amber")
box("Long_Range_Sensor_Base",(7.4,0,2.52),(1.2,1,.3),"structure")
box("Long_Range_Sensor_Dish",(7.4,0,2.94),(.22,1.55,.82),"secondary")
for i in range(3):cyl(f"Comms_Array_Rod_{i}",(8.5+i*.35,0,3.1),.045,.95,"light",axis="z")
# Broad proportions: maintain the heavy industrial silhouette in all orthographic views.
for node in list(S.graph.nodes_geometry):
 _,gn=S.graph.get(node);S.geometry[gn].apply_scale([1,1.28,1])
S.metadata.update({"asset":"Voidforge Heavy Assault Frigate v01","class":"heavy_assault_frigate","forward_axis":"-X","up_axis":"+Z","units":"meters"})
S.export(OUT)
print(f"Exported {OUT} with {len(S.geometry)} named mesh components")
