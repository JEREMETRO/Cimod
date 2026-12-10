"""Run endpoint lifecycle/boarding/lease regressions against an installed game fixture."""
from pathlib import Path
import os
import subprocess
import tempfile
import clr

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition, FieldAttributes, FieldDefinition
from Mono.Cecil.Cil import Instruction, MethodBody, OpCodes
from System import Array, Int32, Type
from System.Threading import Thread
from transit_install import install_transit_guards


def make_retained_fixture(target, fixture):
    """Isolate frame scheduling from native road latency with retained requests."""
    assembly = AssemblyDefinition.ReadAssembly(str(target))
    try:
        module = assembly.MainModule
        owner = next(t for t in module.GetType('CIM2WalkTiming').NestedTypes if t.Name == 'AccessRequest')
        fields = {}
        for name, field_type in [('FixtureVisits', module.TypeSystem.Int32),
                                 ('FixtureWaypoints', module.TypeSystem.Int32),
                                 ('FixtureMicros', module.TypeSystem.Int32),
                                 ('FixtureDelay', module.TypeSystem.Boolean),
                                 ('FixtureFinish', module.TypeSystem.Boolean)]:
            fields[name] = FieldDefinition(name, FieldAttributes.Public, field_type)
            owner.Fields.Add(fields[name])
        advance = next(m for m in owner.Methods if m.Name == 'Advance')
        advance.Body = MethodBody(advance)
        il = advance.Body.GetILProcessor()
        sleep = clr.GetClrType(Thread).GetMethod('Sleep', Array[Type]([clr.GetClrType(Int32)]))
        status = next(f for f in owner.Fields if f.Name == 'Status')
        finish = Instruction.Create(OpCodes.Ldarg_0)
        done = Instruction.Create(OpCodes.Ret)
        for op in [
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Dup),
            Instruction.Create(OpCodes.Ldfld, fields['FixtureVisits']),
            Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Add),
            Instruction.Create(OpCodes.Stfld, fields['FixtureVisits']),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_1),
            Instruction.Create(OpCodes.Stfld, fields['FixtureWaypoints']),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_2),
            Instruction.Create(OpCodes.Stfld, fields['FixtureMicros']),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, fields['FixtureDelay']),
            Instruction.Create(OpCodes.Brfalse, finish), Instruction.Create(OpCodes.Ldc_I4, Int32(5)),
            Instruction.Create(OpCodes.Call, module.ImportReference(sleep)), finish,
            Instruction.Create(OpCodes.Ldfld, fields['FixtureFinish']), Instruction.Create(OpCodes.Brfalse, done),
            Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldc_I4_1),
            Instruction.Create(OpCodes.Stfld, status), done,
        ]:
            il.Append(op)
        assembly.Write(str(fixture))
    finally:
        assembly.Dispose()


def main():
    folder = ROOT / 'jobs/test_workspace/access-walk'
    folder.mkdir(parents=True, exist_ok=True)
    managed = Path(os.environ.get('CIM2_MANAGED_ROOT', r'D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed'))
    compiler = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
    with tempfile.TemporaryDirectory(dir=folder) as temp:
        temp = Path(temp)
        assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
        try:
            install_transit_guards(assembly.MainModule, 0, True, 180, 30)
            target = temp / 'Assembly-CSharp.dll'
            assembly.Write(str(target))
        finally:
            assembly.Dispose()
        exe = temp / 'access-tests.exe'
        subprocess.run([str(compiler), '/nologo', '/out:' + str(exe), str(ROOT / 'src/access_walk_contract_harness.cs')], check=True)
        subprocess.run([str(exe), str(target), str(managed)], check=True, timeout=60)
        fixture = temp / 'retained.dll'
        make_retained_fixture(target, fixture)
        subprocess.run([str(exe), str(fixture), str(managed), '--retained'], check=True, timeout=60)
        from arrival_patch import bind_routing_optimization
        stage = temp / 'stage-fixture.dll'
        assembly = AssemblyDefinition.ReadAssembly(str(fixture))
        try:
            bind_routing_optimization(assembly.MainModule, True)
            assembly.Write(str(stage))
        finally:
            assembly.Dispose()
        subprocess.run([str(exe), str(stage), str(managed), '--access-phases'], check=True, timeout=60)


if __name__ == '__main__':
    main()
