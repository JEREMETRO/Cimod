"""Exercise actual reference-cache code with bounded deterministic raster inputs."""
from pathlib import Path
import os
import subprocess

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'jobs/test_workspace/hidpi-reference-cache'
OUT.mkdir(parents=True, exist_ok=True)
CSC = Path(os.environ.get('WINDIR', 'C:/Windows')) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
MANAGED = Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
import clr
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import Instruction, OpCodes, MethodBody


def replace_raster_boundary(path):
    assembly = AssemblyDefinition.ReadAssembly(str(path))
    try:
        helper = next(t for t in assembly.MainModule.Types if str(t.Name) == 'CIM2HiDpiV1')
        oracle = next(t for t in assembly.MainModule.Types if str(t.Name) == 'ReferenceRasterOracle')
        for original, replacement in [('GlyphRaster', 'Raster'), ('GlyphGetFontForChar', 'Font')]:
            method = next(m for m in helper.Methods if str(m.Name) == original)
            target = next(m for m in oracle.Methods if str(m.Name) == replacement)
            assert [str(p.ParameterType) for p in method.Parameters] == [str(p.ParameterType) for p in target.Parameters]
            assert str(method.ReturnType) == str(target.ReturnType)
            method.Body = MethodBody(method)
            method.Body.MaxStackSize = 4
            for parameter in method.Parameters:
                method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldarg, parameter))
            method.Body.Instructions.Add(Instruction.Create(OpCodes.Call, target))
            method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
        assembly.Write(str(path) + '.instrumented')
    finally:
        assembly.Dispose()
    os.replace(str(path) + '.instrumented', path)


for suffix, references in [('clr4', []), ('clr2', ['/noconfig', '/nostdlib+', *['/reference:' + str(MANAGED / (n + '.dll')) for n in ('mscorlib', 'System')]])]:
    exe = OUT / ('reference-cache-' + suffix + '.exe')
    subprocess.run([str(CSC), '/nologo', '/platform:x86', '/out:' + str(exe), *references,
                    '/resource:' + str(ROOT / 'src/runtime/fonts/IBMPlexSans-Regular.ttf') + ',CIM2.HiDPI.Font.IBMPlexSans-Regular.ttf,private',
                    str(ROOT / 'src/runtime/HiDpiGlyph.cs'), str(ROOT / 'src/hidpi_reference_cache_harness.cs')], check=True)
    subprocess.run([str(exe), 'real'], check=True, timeout=30)
    replace_raster_boundary(exe)
    subprocess.run([str(exe)], check=True, timeout=30)
print('PASS bounded GDI reference cache / real GDI regeneration / CLR2 and CLR4')
