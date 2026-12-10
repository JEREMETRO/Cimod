"""Execute original CreatePanel/set_material IL with the actual prebind bridge."""
from pathlib import Path
import os
import subprocess
import clr

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'jobs/test_workspace/hidpi-initial'
OUT.mkdir(parents=True,exist_ok=True)
CSC=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'
EXE=OUT/'initial-model.exe'
subprocess.run([str(CSC),'/nologo','/out:'+str(EXE),str(ROOT/'src/hidpi_initial_harness.cs'),
                str(ROOT/'src/runtime/HiDpiInitial.cs')],check=True)
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition,MethodReference,FieldReference,TypeReference,ParameterDefinition
from Mono.Cecil.Cil import MethodBody,Instruction,VariableDefinition,OpCodes
from hidpi_patch import _initial_material_bridge,_remove_bridge
from autosave_patch import fingerprint,method_shape

native=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
model=AssemblyDefinition.ReadAssembly(str(EXE))
try:
    types={str(t.FullName):t for t in model.MainModule.Types}
    owner=next(t for t in native.MainModule.Types if str(t.Name)=='UIWidget')
    def mapped_member(value):
        target=types.get(str(value.DeclaringType.FullName))
        if target is None:return model.MainModule.ImportReference(value)
        if isinstance(value,FieldReference):return next(f for f in target.Fields if str(f.Name)==str(value.Name))
        return next(m for m in target.Methods if str(m.Name)==str(value.Name) and m.Parameters.Count==value.Parameters.Count
                    and all(str(a.ParameterType.FullName)==str(b.ParameterType.FullName) for a,b in zip(m.Parameters,value.Parameters)))
    for name in ('CreatePanel','set_material'):
        source=next(m for m in owner.Methods if str(m.Name)==name)
        target=next(m for m in types['UIWidget'].Methods if str(m.Name)==name)
        target.Body=MethodBody(target)
        target.Body.InitLocals=source.Body.InitLocals
        target.Body.MaxStackSize=source.Body.MaxStackSize
        assert source.Body.Variables.Count==source.Body.ExceptionHandlers.Count==0
        copies={}
        for ins in source.Body.Instructions:
            copied=Instruction.Create(OpCodes.Nop);copied.OpCode=ins.OpCode
            target.Body.Instructions.Add(copied);copies[int(ins.Offset)]=copied
        for ins in source.Body.Instructions:
            value=ins.Operand
            if isinstance(value,Instruction):value=copies[int(value.Offset)]
            elif isinstance(value,(MethodReference,FieldReference)):value=mapped_member(value)
            elif isinstance(value,TypeReference):value=types.get(str(value.FullName)) or model.MainModule.ImportReference(value)
            elif isinstance(value,ParameterDefinition):value=target.Parameters[value.Index]
            copies[int(ins.Offset)].Operand=value
        assert [str(i.OpCode) for i in target.Body.Instructions]==[str(i.OpCode) for i in source.Body.Instructions]
    baseline=OUT/'initial-native.exe';model.Write(str(baseline))
    subprocess.run([str(baseline)],check=True,timeout=30)
    create=next(m for m in types['UIWidget'].Methods if str(m.Name)=='CreatePanel')
    before=(fingerprint(create),method_shape(create))
    selector=next(m for m in types['CIM2HiDpiV1'].Methods if str(m.Name)=='FontInitialMaterial')
    _initial_material_bridge(create,selector)
    patched=OUT/'initial-patched.exe';model.Write(str(patched))
    subprocess.run([str(patched),'patched'],check=True,timeout=30)
    _remove_bridge(create,'FontInitialMaterial')
    assert (fingerprint(create),method_shape(create))==before, 'Uninstall must restore exact native CreatePanel'
    print('PASS initial material bridge exact native roundtrip')
finally:
    model.Dispose();native.Dispose()
