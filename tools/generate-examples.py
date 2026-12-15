#!/usr/bin/env python3
"""Generate 25 layout families x 40 deterministic short JellBell games."""
from collections import deque
import hashlib
import json
from pathlib import Path
from random import Random
import sys
import uuid

FAMILIES = [
 ('offset-gates','Offset Gates','Pass three transverse barriers through staggered gaps.'),
 ('parallel-locks','Parallel Locks','Read three parallel lock walls and cross at alternate ends.'),
 ('four-courts','Four Courts','Traverse four linked courts using the openings in a central cross.'),
 ('inner-circuit','Inner Circuit','Circle a square island and reach its goals through two small entrances.'),
 ('nested-squares','Nested Squares','Follow offset entrances through two rings of walls.'),
 ('lantern-columns','Lantern Columns','Slip through a grid of independent pillars and collect from several lanes.'),
 ('staggered-orchard','Staggered Orchard','Weave around staggered pillar rows rather than straight lanes.'),
 ('river-crossings','River Crossings','Choose one of the open crossings through a two-tile-wide divider.'),
 ('diagonal-steps','Diagonal Steps','Use breaks in two diagonally stepped wall chains.'),
 ('switchback-lanes','Switchback Lanes','Alternate direction through long horizontal switchbacks.'),
 ('comb-teeth','Comb Teeth','Circle the tips of a row of connected teeth.'),
 ('double-comb','Double Comb','Find alternating gaps between opposing comb teeth.'),
 ('broken-grid','Broken Grid','Move between gridded yards through intentional doorway cuts.'),
 ('twin-courtyards','Twin Courtyards','Use facing doors between two rectangular enclosures.'),
 ('sluice-chicane','Sluice Chicane','Navigate alternating baffles on both sides of a central opening.'),
 ('pocket-corridors','Pocket Corridors','Enter and leave pockets tucked between long corridor walls.'),
 ('corner-alcoves','Corner Alcoves','Check all four corner rooms through inward-facing doors.'),
 ('spiral-approach','Spiral Approach','Follow an interrupted inward spiral and exit through its outer gap.'),
 ('t-junctions','T Junctions','Read branching T-shaped dividers and loop around their endpoints.'),
 ('zigzag-islands','Zigzag Islands','Pass between staggered 2×2 islands across four strips.'),
 ('radial-spokes','Radial Spokes','Cross the hub and split tracks around its diagonal and axis spokes.'),
 ('hourglass','Hourglass','Move between diagonal funnels via the narrow middle connection.'),
 ('tapered-rows','Tapered Rows','Angle through bars with varying length and a moving side opening.'),
 ('gatehouses','Gatehouses','Reach three small gatehouses with entrances on different faces.'),
 ('interleaved-bends','Interleaved Bends','Thread interleaved L-shaped walls using their open elbows.'),
]
PALETTES=[('#283849','#80D8F5','#DDA25C','#C57FE8'),('#283E36','#87E3BC','#F1D469','#768DD2'),
          ('#372C47','#E3A8F0','#F8AD83','#8FC4F6'),('#3E3530','#FFD3A0','#69CFC6','#CE87AF'),
          ('#2D3348','#B9C9FA','#F4A96F','#7DCBAB'),('#40303B','#F5AABC','#CCD891','#88BFEC')]
DIRECTIONS=((1,0),(-1,0),(0,1),(0,-1))
NAMESPACE=uuid.UUID('ed5f4138-91e5-5182-8e25-29889ce66955')
R=11

def shape(number, rng, difficulty):
    blocks=set()
    def row(z, start=-9, stop=9, holes=()):
        blocks.update((x,z) for x in range(start,stop+1) if x not in holes)
    def col(x, start=-9, stop=9, holes=()):
        blocks.update((x,z) for z in range(start,stop+1) if z not in holes)
    def rect(x,z,w,h,doors):
        for face, fixed, a,b in (('N',z,x,x+w),('S',z+h,x,x+w),('W',x,z,z+h),('E',x+w,z,z+h)):
            opening=[a+offset for side,offset in doors if side==face]
            (row if face in 'NS' else col)(fixed,a,b,opening)
    narrow=1 if difficulty<2 else 0
    def gate(center):
        return range(center-narrow,center+narrow+1)
    if number==0:
        for i,z in enumerate((-5,0,5)):row(z,-10,10,gate(rng.randint(-8,-3) if i%2==0 else rng.randint(3,8)))
    elif number==1:
        for i,x in enumerate((-6,0,6)):col(x,-10,10,gate(rng.randint(4,8) if i%2==0 else rng.randint(-8,-4)))
    elif number==2:
        row(0,-10,10,[*gate(rng.randint(-8,-4)),*gate(rng.randint(4,8))]);col(0,-10,10,[*gate(rng.randint(-8,-4)),*gate(rng.randint(4,8))])
    elif number==3:
        rect(-5,-5,10,10,[('N',rng.randint(2,7)),('E',rng.randint(2,7)),('W',rng.randint(2,7))])
    elif number==4:
        rect(-8,-8,16,16,[('N',rng.randint(3,12)),('S',rng.randint(3,12))]);rect(-4,-4,8,8,[('W',rng.randint(2,6)),('E',rng.randint(2,6))])
    elif number==5:
        for x in range(-8,9,4):
            for z in range(-8,9,4):
                if rng.random()>.18:blocks.add((x+rng.choice((0,0,1)),z))
    elif number==6:
        for i,z in enumerate(range(-8,9,3)):
            for x in range(-9+(i%2)*2,10,4):
                if rng.random()>.12:blocks.add((x,z+rng.choice((0,0,1))))
    elif number==7:
        holes=[*gate(rng.randint(-8,-4)),*gate(rng.randint(4,8))]
        row(-1,-10,10,holes);row(0,-10,10,holes)
    elif number==8:
        for x in range(-8,9):
            if x not in gate(-4) and x not in gate(4):
                blocks.add((x,x//2+rng.randint(-1,0)));blocks.add((x,x//2+4+rng.randint(0,1)))
    elif number==9:
        for i,z in enumerate((-7,-3,1,5)):
            row(z,-10 if i%2==0 else -rng.randint(4,8),rng.randint(4,8) if i%2==0 else 10)
    elif number==10:
        col(-8,-8,8)
        for z in (-8,-4,0,4,8):row(z,-8,rng.randint(2,8))
    elif number==11:
        col(-8,-9,9);col(8,-9,9)
        for i,z in enumerate((-8,-5,-2,1,4,7)):
            if i%2==0:row(z,-8,rng.randint(1,5))
            else:row(z,-rng.randint(1,5),8)
    elif number==12:
        for x in (-6,0,6):
            col(x,-9,9,[*gate(rng.randint(-7,-3)),*gate(rng.randint(3,7))])
        for z in (-6,0,6):
            row(z,-9,9,[*gate(rng.randint(-7,-3)),*gate(rng.randint(3,7))])
    elif number==13:
        rect(-9,-6,7,12,[('E',rng.randint(3,8)),('N',rng.randint(2,5))])
        rect(2,-6,7,12,[('W',rng.randint(3,8)),('S',rng.randint(2,5))])
    elif number==14:
        row(0,-9,9,gate(rng.randint(-3,3)))
        for x in (-8,-4,4,8):col(x,-rng.randint(3,7),rng.randint(3,7),[-1,1] if difficulty==0 else [])
    elif number==15:
        for i,z in enumerate((-7,-1,5)):
            row(z,-9,5);col(5,z,z+rng.randint(2,4));col(-5,z-2,z)
    elif number==16:
        rect(-10,-10,6,6,[('S',rng.randint(1,5))]);rect(4,-10,6,6,[('S',rng.randint(1,5))])
        rect(-10,4,6,6,[('N',rng.randint(1,5))]);rect(4,4,6,6,[('N',rng.randint(1,5))])
    elif number==17:
        row(-9,-9,9,gate(rng.randint(-7,-3)));col(9,-9,8);row(8,-8,9);col(-8,-5,8)
        row(-5,-8,5);col(5,-5,4);row(4,-3,5,gate(rng.randint(-2,1)));col(-3,-1,4)
    elif number==18:
        for i,(x,z) in enumerate(((-6,-5),(5,-4),(-4,3),(5,6))):
            row(z,x-3,x+3);col(x,z+(0 if i%2==0 else -rng.randint(2,4)),z+(rng.randint(2,4) if i%2==0 else 0))
    elif number==19:
        for i,z in enumerate((-8,-4,0,4,8)):
            for base in (-8,-3,3,8):
                x=base+i%2+rng.choice((-1,0,1));blocks.update((x+dx,z+dz) for dx in (0,1) for dz in (0,1))
    elif number==20:
        xgap=rng.randint(3,5)
        for i in range(2,9):
            if i!=xgap:blocks.update(((i,i),(-i,-i),(i,-i),(-i,i)))
        row(0,-8,-3,gate(-5));row(0,3,8,gate(5));col(0,-8,-3);col(0,3,8)
    elif number==21:
        for i in range(2,10):
            if i not in gate(rng.randint(5,7)):
                blocks.update(((i,i//2),(-i,i//2),(i,-i//2),(-i,-i//2)))
    elif number==22:
        for i,z in enumerate((-8,-4,0,4,8)):
            limit=2+i+rng.randint(0,2);row(z,-limit,limit,gate(rng.choice((-limit+1,limit-1))))
    elif number==23:
        for (x,z,face) in [(-8,-6,'E'),(3,-7,'S'),(-2,4,'N')]:
            rect(x,z,5,5,[(face,rng.randint(1,4))])
    else:
        for i,(x,z) in enumerate(((-8,-6),(2,-6),(-7,2),(3,3))):
            span=rng.randint(3,5);row(z,x,x+span);col(x if i%2==0 else x+span,z,z+span)
    return blocks

def flood(start,blocks):
    dist={start:0}; queue=deque([start])
    while queue:
        x,z=queue.popleft()
        for a,b in DIRECTIONS:
            point=(x+a,z+b)
            if max(map(abs,point))<=R and point not in blocks and point not in dist:
                dist[point]=dist[(x,z)]+1;queue.append(point)
    return dist

def plan(index, n):
    rng=Random(f'jellbell-v5:{index}:{n}')
    difficulty=(n-1)//10
    blocks=shape(index,rng,difficulty)
    free=[(x,z) for x in range(-R,R+1) for z in range(-R,R+1) if (x,z) not in blocks]
    edge=[point for point in free if max(map(abs,point))>=9]
    spawn=rng.choice(edge)
    distances=flood(spawn,blocks)
    candidates=[p for p,d in sorted(distances.items()) if d>=7 and max(map(abs,p))<10]
    goals=[]
    need=3+difficulty
    for k in range(need):
        viable=[p for p in candidates if all(abs(p[0]-q[0])+abs(p[1]-q[1])>=3 for q in goals)]
        if not viable:raise ValueError((index,n,'invalid goals'))
        ranked=sorted(viable,key=lambda p:(distances[p]+rng.uniform(-4,8),p),reverse=True)
        # The furthest group stays interesting without putting every goal at the same corner.
        goals.append(rng.choice(ranked[:max(1,len(ranked)//2)]))
    return rng, difficulty, blocks, spawn, goals

def make(dest):
    dest.mkdir(parents=True,exist_ok=False)
    metadata=[]
    for index,(slug,label,description) in enumerate(FAMILIES):
        for n in range(1,41):
            rng,difficulty,blocks,spawn,goals=plan(index,n)
            mode=('Scout','Runner','Navigator','Expert')[difficulty]
            title=f'{label} {mode} {(n-1)%10+1:02}'
            project=dest/slug/f'{mode.lower()}-{(n-1)%10+1:02}'
            project.mkdir(parents=True)
            tag=project.relative_to(dest).as_posix()
            def uid(name):return str(uuid.uuid5(NAMESPACE,f'{tag}:{name}'))
            floor,wall,coin,player=PALETTES[(index+n)%len(PALETTES)]
            def entity(name,x,z,scale,color,shape='Cube',**role):
                # Match actual GameSession contact; decorative grounds have no role.
                return dict(Id=uid(name),Name=name,Shape=shape,Color=color,X=x,Y=scale/2 if shape!='Plane' else -.05,Z=z,
                    Scale=scale,**role)
            entities=[entity('Arena ground',0,0,24,floor,'Plane'),entity('Player beacon',*spawn,.54,player,Player=True)]
            for i,point in enumerate(goals,1):
                entities.append(entity(f'Goal {i:02}',*point,.46,coin,'Pyramid' if (i+n)%2 else 'Cube',Goal=True,Spin=True))
            for i,(x,z) in enumerate(sorted(blocks),1):
                entities.append(entity(f'Wall block {i:02}',x,z,.94,wall,Solid=True))
            for i,(x,z) in enumerate(((-11.25,-11.25),(-11.25,11.25),(11.25,-11.25),(11.25,11.25)),1):
                entities.append(entity(f'Corner landmark {i}',x,z,.29,coin,'Pyramid'))
            def save(name,value):
                (project/name).write_text(json.dumps(value,separators=(',',':'))+'\n',encoding='utf-8')
            save('scene.jellbell.json',dict(Version=1,Entities=entities))
            save('game.jellbell.json',dict(Title=title,Width=1050,Height=710,PlayerSpeed=round(2.6+difficulty*.47+(n%5)*.11,2)))
            save('project.jellbell.json',dict(format=1,id=uid('project'),name=title,createdUtc='2026-12-15T00:00:00Z'))
            metadata.append(dict(path=tag,title=title,layout=slug,goals=len(goals),walls=len(blocks)))
    (dest/'catalog.json').write_text(json.dumps(dict(format=1,count=len(metadata),projects=metadata),separators=(',',':'))+'\n',encoding='utf-8')
    lines=['# 1,000 playable Hub projects','',
        'Each family has 40 projects: ten layouts each at Scout, Runner, Navigator, and Expert. Difficulty changes the route, number of beacons, and player movement speed. Some stage geometries also narrow or move the openings. These are puzzle layouts using the same real collect-all game mode, not different game engines.',
        '', 'Open the example folder (or its project.jellbell.json) in JellBell Hub, then launch the editor and choose Play. Move the marked player with the game movement keys and collect every beacon. Copy an example outside the repository to customize it without editing the original.',
        '', 'Each project includes a complete scene, playable game settings, and a Hub manifest. No assets or scripts download. The catalog lists the 1,000 folders, and tools/generate-examples.py reproduces them in a new destination.',
        '', '## Layout families','']
    for slug,label,description in FAMILIES:
        lines.append(f'- [{label}]({slug}/): {description}')
    (dest/'README.md').write_text('\n'.join(lines)+'\n',encoding='utf-8')

if __name__=='__main__':
    if len(sys.argv)!=2:raise SystemExit('usage: generate-examples.py DESTINATION (must not already exist)')
    make(Path(sys.argv[1]))
