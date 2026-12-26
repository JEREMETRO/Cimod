"""Run endpoint lifecycle/boarding/lease regressions against an installed game fixture."""
from pathlib import Path
import os
import subprocess
import tempfile
import clr

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition, FieldAttributes, FieldDefinition, TypeAttributes, TypeDefinition
from Mono.Cecil.Cil import Instruction, MethodBody, OpCodes
from System import Array, Int32, Type
from System.Threading import Thread
from transit_install import install_transit_guards
from test_unity_fixture import scene_free_unity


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


def make_anchor_fixture(target, fixture):
    """Count building probes independently of native roads and stop geometry."""
    assembly = AssemblyDefinition.ReadAssembly(str(target))
    try:
        module = assembly.MainModule
        driver = next(t for t in module.GetType('CIM2WalkTiming').NestedTypes if t.Name == 'NativeLayerWalkDriver')
        count = FieldDefinition('FixtureBuildingProbes', FieldAttributes.Public | FieldAttributes.Static,
                                module.TypeSystem.Int32)
        driver.Fields.Add(count)
        building = next(m for m in driver.Methods if m.Name == 'BuildingAnchor')
        building.Body = MethodBody(building)
        il = building.Body.GetILProcessor()
        for opcode, operand in [(OpCodes.Ldsfld, count), (OpCodes.Ldc_I4_1, None),
                                (OpCodes.Add, None), (OpCodes.Stsfld, count),
                                (OpCodes.Ldnull, None), (OpCodes.Ret, None)]:
            il.Append(Instruction.Create(opcode) if operand is None else Instruction.Create(opcode, operand))
        stop = next(m for m in driver.Methods if m.Name == 'Anchor' and m.Parameters.Count == 5)
        stop.Body = MethodBody(stop)
        il = stop.Body.GetILProcessor()
        end = next(t for t in driver.NestedTypes if t.Name == 'End')
        constructor = next(m for m in end.Methods if m.IsConstructor)
        for instruction in [Instruction.Create(OpCodes.Ldarg, stop.Parameters[4]),
                            Instruction.Create(OpCodes.Ldc_I4_0), Instruction.Create(OpCodes.Stind_I1),
                            Instruction.Create(OpCodes.Newobj, constructor), Instruction.Create(OpCodes.Ret)]:
            il.Append(instruction)
        assembly.Write(str(fixture))
    finally:
        assembly.Dispose()


def make_waiting_fixture(target, fixture, optimized):
    """Count lease sweeps on the same walker with process optimization on or off."""
    assembly = AssemblyDefinition.ReadAssembly(str(target))
    try:
        module = assembly.MainModule
        if optimized:
            marker = TypeDefinition('', 'CIM2SimulationParallel',
                                    TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
                                    module.TypeSystem.Object)
            module.Types.Add(marker)
        lease = next(t for t in module.GetType('CIM2WalkTiming').NestedTypes if t.Name == 'WalkQueueLease')
        count = FieldDefinition('FixturePolls', FieldAttributes.Public | FieldAttributes.Static,
                                module.TypeSystem.Int32)
        lease.Fields.Add(count)
        poll = next(m for m in lease.Methods if m.Name == 'Poll')
        first = poll.Body.Instructions[0]
        il = poll.Body.GetILProcessor()
        for instruction in [Instruction.Create(OpCodes.Ldsfld, count), Instruction.Create(OpCodes.Ldc_I4_1),
                            Instruction.Create(OpCodes.Add), Instruction.Create(OpCodes.Stsfld, count)]:
            il.InsertBefore(first, instruction)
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
        # The standalone CLR has no engine to resolve CompareBaseObjects.
        # Keep the native walk, queue and frame code intact in the game DLL.
        scene_free_unity(managed / 'UnityEngine.dll', temp / 'UnityEngine.dll')
        assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
        try:
            install_transit_guards(assembly.MainModule, 0, True, 180, 30)
            target = temp / 'Assembly-CSharp.dll'
            assembly.Write(str(target))
        finally:
            assembly.Dispose()
        exe = temp / 'access-tests.exe'
        subprocess.run([str(compiler), '/nologo', '/out:' + str(exe), str(ROOT / 'src/access_walk_contract_harness.cs')], check=True)
        anchor_fixture = temp / 'anchor-fixture.dll'
        make_anchor_fixture(target, anchor_fixture)
        subprocess.run([str(exe), str(anchor_fixture), str(managed), '--anchor-cache'], check=True, timeout=60)
        for mode in ('off', 'on'):
            waiting_fixture = temp / f'waiting-{mode}.dll'
            make_waiting_fixture(target, waiting_fixture, mode == 'on')
            subprocess.run([str(exe), str(waiting_fixture), str(managed), f'--access-wait-{mode}'],
                           check=True, timeout=60)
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
