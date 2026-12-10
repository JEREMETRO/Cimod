"""Real GDI/DirectWrite masks, x86/x64 CLR2/CLR4 execution and Cecil import.

This catches binary/empty masks, truncated descenders, lost fractional origins,
reference-metric changes, leaked COM owners and a non-executable imported helper.
"""
from pathlib import Path
import os
import subprocess
import sys

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'jobs/test_workspace/hidpi-directwrite'
MANAGED=Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
OUT.mkdir(parents=True,exist_ok=True)
CSC=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'
sources=[ROOT/'src/runtime/HiDpiGlyph.cs']
backend=ROOT/'src/runtime/HiDpiDirectWrite.cs'
if backend.exists():sources.append(backend)
sources.append(ROOT/'src/hidpi_directwrite_harness.cs')
resource='/resource:'+str(ROOT/'src/runtime/fonts/IBMPlexSans-Regular.ttf')+',CIM2.HiDPI.Font.IBMPlexSans-Regular.ttf,private'
exe=OUT/'hidpi-directwrite-tests.exe'
subprocess.run([str(CSC),'/nologo','/platform:x86','/optimize+','/out:'+str(exe),resource,
                '/reference:'+str(MANAGED/'UnityEngine.dll'),*map(str,sources)],check=True)
subprocess.run([str(exe),str(MANAGED)],check=True,timeout=30)

native=OUT/'HiDpiDirectWrite.Native.dll'
subprocess.run([str(CSC),'/nologo','/noconfig','/nostdlib+','/target:library','/platform:x86','/optimize+',
                '/out:'+str(native),resource,
                *['/reference:'+str(MANAGED/(n+'.dll')) for n in ('mscorlib','System','UnityEngine')],
                *map(str,sources)],check=True)
native_exe=OUT/'hidpi-directwrite-clr2-tests.exe'
subprocess.run([str(CSC),'/nologo','/noconfig','/nostdlib+','/platform:x86','/optimize+',
                '/out:'+str(native_exe),resource,
                *['/reference:'+str(MANAGED/(n+'.dll')) for n in ('mscorlib','System','UnityEngine')],
                *map(str,sources)],check=True)
subprocess.run([str(native_exe),str(MANAGED)],check=True,timeout=30)
wide_exe=OUT/'hidpi-directwrite-x64-tests.exe'
subprocess.run([str(CSC),'/nologo','/platform:x64','/optimize+','/out:'+str(wide_exe),resource,
                '/reference:'+str(MANAGED/'UnityEngine.dll'),*map(str,sources)],check=True)
subprocess.run([str(wide_exe),str(MANAGED)],check=True,timeout=30)
wide_native_exe=OUT/'hidpi-directwrite-x64-clr2-tests.exe'
subprocess.run([str(CSC),'/nologo','/noconfig','/nostdlib+','/platform:x64','/optimize+',
                '/out:'+str(wide_native_exe),resource,
                *['/reference:'+str(MANAGED/(n+'.dll')) for n in ('mscorlib','System','UnityEngine')],
                *map(str,sources)],check=True)
subprocess.run([str(wide_native_exe),str(MANAGED)],check=True,timeout=30)

sys.path.insert(0,str(ROOT/'src'))
import clr
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition,EmbeddedResource,ManifestResourceAttributes
from runtime_import import merge_helper
source=AssemblyDefinition.ReadAssembly(str(native))
target=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
try:
    merge_helper(target.MainModule,source,'CIM2HiDpiV1')
    for r in source.MainModule.Resources:
        if str(r.Name)=='CIM2.HiDPI.Font.IBMPlexSans-Regular.ttf':
            target.MainModule.Resources.Add(EmbeddedResource(r.Name,ManifestResourceAttributes.Private,r.GetResourceData()))
    merged=OUT/'imported-directwrite.dll'
    target.Write(str(merged))
finally:
    source.Dispose();target.Dispose()
subprocess.run([str(exe),str(MANAGED),str(merged)],check=True,timeout=30)
subprocess.run([str(native_exe),str(MANAGED),str(merged)],check=True,timeout=30)
subprocess.run([str(wide_exe),str(MANAGED),str(merged)],check=True,timeout=30)
subprocess.run([str(wide_native_exe),str(MANAGED),str(merged)],check=True,timeout=30)
print('PASS DirectWrite x86/x64 native masks / original CLR2 execution / executable Cecil import')
