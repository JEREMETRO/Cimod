"""Run the real batching source against recording Unity/NGUI contracts."""
from pathlib import Path
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'src'))
import clr
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition

original = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
try:
    method = next(m for t in original.MainModule.Types if str(t.Name) == 'UIDrawCall'
                  for m in t.Methods if str(m.Name) == 'Set')
    items = list(method.Body.Instructions)
    limit = next(i for i in items if str(i.OpCode) == 'ldc.i4' and i.Operand == 65000)
    assert str(limit.Next.OpCode) == 'bge'
    target = items.index(limit.Next.Operand)
    assert any(str(getattr(i.Operand, 'FullName', '')) == 'System.Void UnityEngine.Mesh::Clear()'
               for i in items[target:target + 9])
    if '--original' in sys.argv:
        # The exact original branch loses the whole aggregate at this count.
        count = 65000
        retained = 0 if count >= int(limit.Operand) else count
        assert retained == count, f'original Set loses {count - retained} vertices at the verified branch'
finally:
    original.Dispose()

out = ROOT / 'jobs/test_workspace/object-display-runtime'
out.mkdir(parents=True, exist_ok=True)
exe = out / 'ObjectDisplayHarness.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe', '/nologo',
                '/target:exe', '/unsafe+', '/optimize+', '/out:' + str(exe),
                str(ROOT / 'src/object_display_harness.cs'),
                str(ROOT / 'src/runtime/ObjectDisplay.cs')], check=True)
subprocess.run([str(exe)], check=True)

# Exercise the same aggregate calculation with the original Unity value types.
import shutil
managed = Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
shutil.copy2(managed / 'UnityEngine.dll', out / 'UnityEngine.dll')
native = out / 'ObjectDisplayNativeBounds.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe', '/nologo',
                '/noconfig', '/nostdlib', '/target:exe', '/unsafe+', '/optimize+', '/out:' + str(native),
                *['/reference:' + str(managed / (name + '.dll')) for name in ('mscorlib', 'System', 'UnityEngine')],
                str(ROOT / 'src/object_display_native_bounds_harness.cs'),
                str(ROOT / 'src/runtime/ObjectDisplayContracts.cs'),
                str(ROOT / 'src/runtime/ObjectDisplay.cs')], check=True)
subprocess.run([str(native)], cwd=out, check=True, timeout=30)


def native_map_oracle(out, managed, enable=True):
    from Mono.Cecil import FieldAttributes, FieldDefinition
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    from object_display_patch import set_enabled

    out.mkdir(parents=True, exist_ok=True)
    assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
    try:
        if enable:
            assert set_enabled(assembly.MainModule, True)
        assembly.Write(str(out / 'Assembly-CSharp.dll'))
    finally:
        assembly.Dispose()
    unity = AssemblyDefinition.ReadAssembly(str(managed / 'UnityEngine.dll'))
    try:
        # Shim only Unity runtime boundaries in this copy. The no-atlas
        # widget still runs native OnUpdate, UpdateUVs and all map bridges.
        module = unity.MainModule
        for compare in module.GetType('UnityEngine.Object').Methods:
            compare_name = str(compare.Name)
            if compare_name not in ('op_Equality', 'op_Inequality'):
                continue
            compare.Body.Instructions.Clear()
            compare.Body.MaxStackSize = 2
            ops = [O.Ldarg_0, O.Ldarg_1, O.Ceq]
            if compare_name == 'op_Inequality':
                ops += [O.Ldc_I4_0, O.Ceq]
            for op in ops + [O.Ret]:
                compare.Body.Instructions.Add(I.Create(op))
        transform = module.GetType('UnityEngine.Transform')
        fixture_matrix = FieldDefinition('CIM2_TestLocalToWorld', FieldAttributes.Public,
                                         module.GetType('UnityEngine.Matrix4x4'))
        transform.Fields.Add(fixture_matrix)
        matrix_getter = next(m for m in transform.Methods if str(m.Name) == 'get_localToWorldMatrix')
        matrix_getter.Body.Instructions.Clear()
        for instruction in (I.Create(O.Ldarg_0), I.Create(O.Ldfld, fixture_matrix), I.Create(O.Ret)):
            matrix_getter.Body.Instructions.Add(instruction)
        unity.Write(str(out / 'UnityEngine.dll'))
    finally:
        unity.Dispose()
    map_exe = out / 'ObjectDisplayMapHarness.exe'
    subprocess.run(['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe', '/nologo',
                    '/noconfig', '/nostdlib+', '/platform:x86', '/out:' + str(map_exe),
                    *['/reference:' + str(managed / (name + '.dll')) for name in ('mscorlib', 'System')],
                    *['/reference:' + str(out / (name + '.dll')) for name in ('UnityEngine', 'Assembly-CSharp')],
                    str(ROOT / 'src/object_display_map_harness.cs')], check=True, timeout=30)
    return subprocess.run([str(map_exe)], cwd=out, timeout=30, check=enable,
                          capture_output=not enable, encoding='utf-8', errors='replace')


if '--map-original' in sys.argv:
    result = native_map_oracle(out / 'map-original', managed, enable=False)
    assert result.returncode == 1 and 'unchanged setter should skip redundant fill' in result.stderr, result.stderr
    print('PASS original map setter fails the unchanged-fill oracle')
else:
    native_map_oracle(out / 'map', managed)
