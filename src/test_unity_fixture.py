"""Run managed probes without a Unity scene. Write a new engine copy for the test only."""
from pathlib import Path

repo = Path(__file__).resolve().parents[1]


def scene_free_unity(source,dest):
    # This executable has no Unity scene and only uses live, uninitialized prefab
    # references. Unity's native destroyed-object comparison is unavailable here.
    import clr
    clr.AddReference(str(repo/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from Mono.Cecil import AssemblyDefinition
    from Mono.Cecil.Cil import OpCodes,Instruction
    engine=AssemblyDefinition.ReadAssembly(str(source))
    try:
        obj=engine.MainModule.GetType('UnityEngine.Object')
        for op in ('op_Equality','op_Inequality'):
            fn,=[m for m in obj.Methods if m.Name==op]
            call,=[i for i in fn.Body.Instructions if i.OpCode==OpCodes.Call]
            assert call.Operand.Name=='CompareBaseObjects' and call.Operand.Parameters.Count==2
            fn.Body.GetILProcessor().Replace(call,Instruction.Create(OpCodes.Ceq))
        assert not dest.exists()
        engine.Write(str(dest))
    finally:engine.Dispose()
