"""Rasterize the owned integer-grid SVG, retaining its deliberately native pixel style."""
from pathlib import Path
import base64
import hashlib
import re
import struct
import xml.etree.ElementTree as ET
import zlib
from build_provenance import begin,finish

root=Path(__file__).resolve().parents[1]
folder,record=begin(root,'bus-period-icon')
source=root/'src/runtime/assets/period-add.svg'
svg=ET.fromstring(source.read_bytes())
assert svg.attrib['width']==svg.attrib['height']=='20'
pixels=[[(0,0,0,0) for x in range(20)] for y in range(20)]
for rectangle in svg:
    assert rectangle.tag.endswith('}rect'), 'Only integer SVG rectangles are expected'
    x,y,w,h=(int(rectangle.attrib[n]) for n in ('x','y','width','height'))
    assert 0<=x<x+w<=20 and 0<=y<y+h<=20
    fill=rectangle.attrib['fill'].removeprefix('#')
    color=tuple(bytes.fromhex(fill))+(255,)
    for yy in range(y,y+h):
        for xx in range(x,x+w): pixels[yy][xx]=color
def chunk(kind,data):
    return struct.pack('>I',len(data))+kind+data+struct.pack('>I',zlib.crc32(kind+data)&0xffffffff)
raw=b''.join(b'\0'+bytes(value for pixel in row for value in pixel) for row in pixels)
png=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',20,20,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(raw,9))+chunk(b'IEND',b'')
target=folder/'period-add.png';target.write_bytes(png)
runtime=root/'src/runtime/BusTimetablePreview.cs'
text=runtime.read_text(encoding='utf-8')
text,count=re.subn(r'const string AddIconPng = "[^"]*";',
                  'const string AddIconPng = "'+base64.b64encode(png).decode()+'";',text)
assert count==1,'Owned icon constant changed'
runtime.write_text(text,encoding='utf-8',newline='\n')
record['svg_sha256']=hashlib.sha256(source.read_bytes()).hexdigest()
finish(folder,record,[target])
