"""Produce the official inert JellBell starter ZIP reproducibly."""
from pathlib import Path
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED
from uuid import NAMESPACE_URL, uuid5
from hashlib import sha256
import json

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'public'/'packs'/'jellbell-starter-arenas-1.0.0.zip'
SLUG='jellbell-starter-arenas'
def entity(scene,name,x,y,z,shape='Cube',color='#A6B5DA',scale=1,**kw):
    return dict(Id=str(uuid5(NAMESPACE_URL,'jellbell://starter/'+scene+'/'+name)),Name=name,Shape=shape,Color=color,
                X=x,Y=y,Z=z,Scale=scale,Rotation=kw.get('Rotation',0),Spin=kw.get('Spin',False),Gravity=False,
                Player=kw.get('Player',False),Goal=kw.get('Goal',False),Solid=kw.get('Solid',False))

def arena(name,palette,start,goals,walls,decoration):
    a=lambda n,x,y,z,**kw:entity(name,n,x,y,z,**kw)
    e=[a('Floor',0,-.08,0,shape='Plane',color=palette[0],scale=9),
       a('Player',start[0],.34,start[1],color=palette[1],scale=.68,Player=True)]
    e += [a('Beacon '+str(i+1),x,.31,z,color=palette[2],scale=.56,Goal=True,Spin=True) for i,(x,z) in enumerate(goals)]
    e += [a('Blocker '+str(i+1),x,max(.3,s/2),z,color=palette[3],scale=s,Solid=True) for i,(x,z,s) in enumerate(walls)]
    e += [a('Marker '+str(i+1),x,.37,z,shape='Pyramid',color=palette[2],scale=.52,Rotation=45*i) for i,(x,z) in enumerate(decoration)]
    return dict(Version=1,Entities=e)

arenas={
 'Moon Dock':arena('Moon Dock',('#263849','#95D8EC','#FFE18B','#637D9C'),(-3.3,2.9),
    [(3.1,2.4),(3.2,-2.6),(-2.6,-2.6)],[(-.9,.2,1.4),(1.25,.25,1.0),(-.8,-1.6,.9),(.65,-1.7,1.0)],[(-3.7,-3.1),(3.5,3.2)]),
 'Pump Room':arena('Pump Room',('#29362F','#C4EBB6','#E9BCFF','#686C63'),(0,3.3),
    [(-3.2,0.7),(2.9,.6),(.3,-3.15)],[(-1.25,.9,1.08),(1.25,.9,1.08),(-1.25,-.8,1.08),(1.25,-.8,1.08),(.2,-1.75,.85)],[(-3,2.8),(3,2.8),(3,-3)]),
 'Sun Circuit':arena('Sun Circuit',('#433039','#FBC690','#84EBD0','#AF7686'),(-2.8,2.5),
    [(3,2.8),(3,-2.8),(-3,-2.8),(-2.6,.0)],[(-.6,.0,1.4),(.9,0,1.4),(-.6,-1.6,1.1),(.9,-1.6,1.1)],[(-3.3,-3.3),(3.3,-3.3),(3.3,3.3),(-3.3,3.3)])
}
docs='JellBell Starter Arenas\n\nThree original CC0 scenes. In JellBell Editor 0.2+, use Import Scene to open a JSON file, then Save into your project. Press Run Game; move with WASD or arrows, find each beacon, press R to restart.\n'
def entry(z,name,data):
    info=ZipInfo(name,(2026,12,14,0,0,0)); info.compress_type=ZIP_DEFLATED
    info.external_attr=0o100644<<16
    z.writestr(info,data)
with ZipFile(OUT,'w',compression=ZIP_DEFLATED,compresslevel=9) as z:
    entry(z,'README.txt',docs)
    for name,scene in arenas.items():
        entry(z,'Templates/'+name.lower().replace(' ','-')+'.json',json.dumps(scene,indent=2)+'\n')
meta={'id':'jellbell-official-starter-arenas','slug':SLUG,'title':'Starter Arenas',
      'description':'Three playable JellBell scenes: Moon Dock, Pump Room, and Sun Circuit. Includes editable beacons, obstacles, and player starts.',
      'category':'Mixed','version':'1.0.0','sha256':sha256(OUT.read_bytes()).hexdigest(),'sizeBytes':OUT.stat().st_size,
      'downloadUrl':'/api/assets/'+SLUG+'/download?version=1.0.0','updatedAt':'2026-12-15T00:00:00.000Z','publisher':'JellBell'}
(ROOT/'lib'/'starter-pack.mjs').write_text('export const firstParty = Object.freeze('+json.dumps(meta,indent=2)+');\n'+
  'export const firstPartyPath = "/packs/'+OUT.name+'";\n',encoding='utf-8')
print(meta['sha256'],meta['sizeBytes'])
