"""Real GDI glyphs plus Unity 4.3 geometry and original CLR2 compilation."""
from pathlib import Path
import os
import subprocess
import struct
import zlib

root=Path(__file__).resolve().parents[1]
managed=Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
out=root/'jobs/test_workspace/hidpi-font'
out.mkdir(parents=True,exist_ok=True)
csc=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'
exe=out/'hidpi-font-tests.exe'
font_asset=root/'src/runtime/fonts/IBMPlexSans-Regular.ttf'
font_resource=f'/resource:{font_asset},CIM2.HiDPI.Font.IBMPlexSans-Regular.ttf,private'
identity_source=root/'src/runtime/HiDpiFontLabelIdentity.cs'
subprocess.run([str(csc),'/nologo','/platform:x86','/optimize+',
                '/out:'+str(exe),font_resource,'/reference:'+str(managed/'UnityEngine.dll'),'/reference:'+str(root/'data/test_Assembly-CSharp.dll'),str(identity_source),
                *[str(root/'src/runtime'/n) for n in ('HiDpiFont.cs','HiDpiMemory.cs','HiDpiInitial.cs','HiDpiInk.cs','HiDpiSpacing.cs','HiDpiTextLayout.cs','HiDpiLabelBounds.cs','HiDpiLineTitle.cs','HiDpiGlyph.cs','HiDpiDirectWrite.cs','HiDpiDraw.cs','HiDpiOrder.cs','HiDpiHud.cs')],str(root/'src/hidpi_font_harness.cs')],check=True)
subprocess.run([str(exe),str(managed)],check=True,timeout=30)
width,height=map(int,(out/'zhong-28.size').read_text().split())
alpha=(out/'zhong-28.alpha').read_bytes()
def chunk(kind,data):
    return struct.pack('>I',len(data))+kind+data+struct.pack('>I',zlib.crc32(kind+data)&0xffffffff)
rows=b''.join(b'\0'+b''.join(bytes((0,0,0,a)) for a in alpha[y*width:(y+1)*width]) for y in range(height))
(out/'zhong-28.png').write_bytes(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',width,height,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(rows))+chunk(b'IEND',b''))
subprocess.run([str(csc),'/nologo','/noconfig','/nostdlib+','/target:library','/platform:x86','/optimize+',
                '/out:'+str(out/'HiDpiFont.Native.dll'),str(identity_source),
                *['/reference:'+str(root/'data/test_Assembly-CSharp.dll' if n=='Assembly-CSharp' else managed/(n+'.dll')) for n in ('mscorlib','System','UnityEngine','Assembly-CSharp')],
                *[str(root/'src/runtime'/n) for n in ('HiDpiMonitor.cs','HiDpiRuntime.cs','HiDpiPacing.cs','HiDpiWindow.cs','HiDpiSettings.cs','HiDpiViewport.cs','HiDpiFont.cs','HiDpiMemory.cs','HiDpiInitial.cs','HiDpiInk.cs','HiDpiSpacing.cs','HiDpiTextLayout.cs','HiDpiLabelBounds.cs','HiDpiLineTitle.cs','HiDpiGlyph.cs','HiDpiDirectWrite.cs','HiDpiDraw.cs','HiDpiOrder.cs','HiDpiHud.cs')]],check=True)
print('PASS original Unity 4.3 / CLR2 font compilation')
