#!/usr/bin/env python3
"""Validate format and replay all puzzle solutions through JellBell native physics."""
from collections import deque
import ctypes as c
import hashlib
import json
import math
from pathlib import Path
import re
import sys
from uuid import UUID

class Body(c.Structure):
    _fields_=[(key,c.c_double) for key in ('x','y','z','scale')]
class Environment(c.Structure):
    _fields_=[(key,c.c_double) for key in ('x','z','limit','speed')]

def validate(directory, library):
    lib=c.CDLL(str(library.resolve()))
    lib.jb_physics_move.argtypes=[c.POINTER(Body),c.POINTER(Environment),c.c_double,c.c_double,c.c_double,c.POINTER(Body),c.c_uint32,c.POINTER(Body)]
    lib.jb_physics_move.restype=c.c_int32
    lib.jb_physics_goals.argtypes=[c.POINTER(Body),c.POINTER(Body),c.c_uint32,c.POINTER(c.c_uint8),c.c_uint32]
    lib.jb_physics_goals.restype=c.c_int32
    signatures=set()
    project_ids=set()
    dirs={p.parent for p in directory.glob('*/*/scene.jellbell.json')}
    assert len(dirs)==1000 and len({p.parent for p in dirs})==25
    assert all(sum(p.parent==group for p in dirs)==40 for group in {p.parent for p in dirs})
    index=json.loads((directory/'catalog.json').read_text())
    assert index['count']==len(index['projects'])==1000
    assert {directory/x['path'] for x in index['projects']}==dirs
    total_moves=0
    total_goals=0
    for path in sorted(dirs):
        extra={p.name for p in path.iterdir()}
        assert extra=={'scene.jellbell.json','game.jellbell.json','project.jellbell.json'},(path,extra)
        metadata=json.loads((path/'project.jellbell.json').read_text())
        game=json.loads((path/'game.jellbell.json').read_text())
        scene=json.loads((path/'scene.jellbell.json').read_text())
        assert metadata['format']==1 and len(metadata['name'])<=48 and bool(re.fullmatch('[A-Za-z0-9][A-Za-z0-9 _-]+',metadata['name']))
        assert metadata['name']==game['Title'] and UUID(metadata['id']).int and metadata['id'] not in project_ids
        project_ids.add(metadata['id'])
        assert set(game)=={'Title','Width','Height','PlayerSpeed'}
        assert 640<=game['Width']<=3840 and 400<=game['Height']<=2160 and .5<=game['PlayerSpeed']<=12
        assert set(scene)=={'Version','Entities'} and scene['Version']==1 and 5<len(scene['Entities'])<=1024
        entities=scene['Entities']
        role=lambda e,q:e.get(q,False)
        allowed={'Id','Name','Shape','Color','X','Y','Z','Scale','Rotation','Spin','Gravity','Player','Goal','Solid'}
        for e in entities:
            assert not set(e)-allowed and e['Shape'] in ('Cube','Plane','Pyramid') and re.fullmatch(r'#[\da-fA-F]{6}',e['Color'])
            assert bool(e['Name']) and len(e['Name'])<=100 and UUID(e['Id']).int
            assert all(math.isfinite(e[k]) and abs(e[k])<=100_000 for k in ('X','Y','Z')) and 0<e['Scale']<=512
            roles=sum(role(e,q) for q in ('Player','Goal','Solid'))
            assert roles<=1 and not (roles>0 and e['Shape']=='Plane')
            assert not role(e,'Gravity')
        assert len({x['Id'] for x in entities})==len(entities)
        ground,=[e for e in entities if e['Shape']=='Plane']
        player,=[e for e in entities if role(e,'Player')]
        goals=[e for e in entities if role(e,'Goal')]
        solids=[e for e in entities if role(e,'Solid')]
        assert 3<=len(goals)<=6 and solids
        layout=[(e['X'],e['Z'],e['Scale'],role(e,'Player'),role(e,'Goal'),role(e,'Solid')) for e in entities if any(role(e,q) for q in ('Player','Goal','Solid'))]
        key=hashlib.sha256(json.dumps(sorted(layout)).encode()).digest()
        assert key not in signatures,(path,'duplicate layout')
        signatures.add(key)
        xy=lambda e:(e['X'],e['Z'])
        grid={xy(e) for e in solids}
        spawn=xy(player)
        env=Environment(ground['X'],ground['Z'],ground['Scale']/2,game['PlayerSpeed'])
        clearance=env.limit-player['Scale']/2
        assert all(abs(x-ground['X'])<=clearance and abs(z-ground['Z'])<=clearance for x,z in [spawn,*map(xy,goals)])
        trace={spawn:None}; q=deque([spawn])
        while q:
            x,z=q.popleft()
            for a,b in ((1,0),(-1,0),(0,1),(0,-1)):
                p=(x+a,z+b)
                if abs(p[0]-env.x)>clearance or abs(p[1]-env.z)>clearance or p in grid or p in trace:continue
                trace[p]=(x,z);q.append(p)
        shape=lambda e:Body(e['X'],e['Y'],e['Z'],e['Scale'])
        csolids=(Body*len(solids))(*map(shape,solids)); cgoals=(Body*len(goals))(*map(shape,goals))
        contacts=(c.c_uint8*len(goals))()
        actual=shape(player)
        total_goals+=len(goals); collected=set()
        # Solve via BFS witnesses, then actually drive the native movement/contact ABI
        # at valid tick intervals. Reuse the reachable tree to go back to spawn.
        for goal in goals:
            dest=xy(goal)
            assert dest in trace,(path,'not reachable',dest)
            chain=[dest]
            while trace[chain[-1]] is not None:chain.append(trace[chain[-1]])
            itinerary=chain[::-1]+chain[1:]
            ticks=math.ceil(1/(.1*env.speed)-1e-9)
            for (x0,z0),(x1,z1) in zip(itinerary,itinerary[1:]):
                for _ in range(ticks):
                    step=Body()
                    assert lib.jb_physics_move(c.byref(actual),c.byref(env),1/(ticks*env.speed),x1-x0,z1-z0,csolids,len(csolids),c.byref(step))==0,(path,'move ABI')
                    actual=step
                    assert lib.jb_physics_goals(c.byref(actual),cgoals,len(cgoals),contacts,len(contacts))==0,(path,'goal ABI')
                    collected.update(i for i,value in enumerate(contacts) if value)
                    total_moves+=1
                assert abs(actual.x-x1)<1e-7 and abs(actual.z-z1)<1e-7,(path,'blocked witness')
        assert len(collected)==len(goals),(path,'runtime win not achieved')
    print(f'PASS: {len(signatures):,} distinct playable projects in 25 families, {total_goals:,} goals collected after {total_moves:,} native ticks')

if __name__=='__main__':
    if len(sys.argv)!=3:raise SystemExit('usage: verify-examples.py examples/ /path/to/libjellbell_physics.so')
    validate(Path(sys.argv[1]),Path(sys.argv[2]))
