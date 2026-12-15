#!/usr/bin/env python3
"""Package only verified scene files and catalog metadata for the native browser."""
import hashlib
import json
from pathlib import Path
import sys
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED

def pack(projects,output):
    source=json.loads((projects/'catalog.json').read_text(encoding='utf-8'))
    if source['count']!=1000 or len(source['projects'])!=1000:raise ValueError('Expected exactly 1,000 examples.')
    descriptions = {}
    for line in (projects/'README.md').read_text(encoding='utf-8').splitlines():
        if '](' in line and '/): ' in line:
            key,desc=line.split('](',1)[1].split('/): ',1)
            descriptions[key]=desc
    entries=[]
    def put(z,name,content):
        info=ZipInfo(name,date_time=(2026,12,15,0,0,0));info.compress_type=ZIP_DEFLATED
        z.writestr(info,content)
    with ZipFile(output,'x') as z:
        for item in source['projects']:
            path=item['path']+'/scene.jellbell.json'
            data=(projects/path).read_bytes()
            put(z,path,data)
            entries.append(dict(id=item['path'].replace('/','-'),title=item['title'],category=item['layout'],
                description=f"{descriptions[item['layout']]} {item['goals']} beacons to collect.",
                path=path,sha256=hashlib.sha256(data).hexdigest()))
        put(z,'manifest.json',json.dumps(dict(examples=entries),separators=(',',':')).encode())

if __name__=='__main__':
    if len(sys.argv)!=3:raise SystemExit('usage: build-example-browser-archive.py examples/ OUTPUT.zip')
    pack(Path(sys.argv[1]),Path(sys.argv[2]))
