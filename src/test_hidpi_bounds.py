"""Native UILabel oracle using original DLL IL, plus original CLR2 API compile."""
from pathlib import Path
import os
import subprocess

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'jobs/hidpi-20261101/bounds-tests'
OUT.mkdir(parents=True,exist_ok=True)
CSC=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'
HELPER=ROOT/'src/runtime/HiDpiLabelBounds.cs'
identity_source=ROOT/'src/runtime/HiDpiFontLabelIdentity.cs'
EXE=OUT/'bounds-model.exe'
sources=[HELPER,identity_source,ROOT/'src/runtime/HiDpiTextLayout.cs',ROOT/'src/hidpi_bounds_harness.cs']
subprocess.run([str(CSC),'/nologo','/out:'+str(EXE),*map(str,sources)],check=True)

import clr
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import (AssemblyDefinition,MethodReference,FieldReference,TypeReference,
                        ParameterDefinition)
from Mono.Cecil.Cil import MethodBody,Instruction,VariableDefinition,OpCodes
from System import Array,Int32,Int64,Single,Double,SByte

original=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
model=AssemblyDefinition.ReadAssembly(str(EXE))
types={str(t.FullName):t for t in model.MainModule.Types}
original_types={str(t.FullName):t for t in original.MainModule.Types}
module=model.MainModule


def mapped_type(value):
    return types.get(str(value.FullName)) or module.ImportReference(value)


def mapped_member(value):
    owner=types.get(str(value.DeclaringType.FullName))
    if owner is None:return module.ImportReference(value)
    if isinstance(value,FieldReference):
        return next(f for f in owner.Fields if str(f.Name)==str(value.Name))
    candidates=[m for m in owner.Methods if str(m.Name)==str(value.Name) and len(m.Parameters)==len(value.Parameters)]
    return next(m for m in candidates if all(str(a.ParameterType.FullName)==str(b.ParameterType.FullName)
                                            for a,b in zip(m.Parameters,value.Parameters)))


def install_native(type_name,original_name,target_name):
    source=next(m for m in original_types[type_name].Methods if str(m.Name)==original_name)
    target=next(m for m in types[type_name].Methods if str(m.Name)==target_name)
    target.Body=MethodBody(target)
    target.Body.InitLocals=source.Body.InitLocals
    target.Body.MaxStackSize=source.Body.MaxStackSize
    for value in source.Body.Variables:target.Body.Variables.Add(VariableDefinition(mapped_type(value.VariableType)))
    copies={}
    for value in source.Body.Instructions:
        copied=Instruction.Create(OpCodes.Nop);copied.OpCode=value.OpCode
        target.Body.Instructions.Add(copied);copies[int(value.Offset)]=copied
    for value in source.Body.Instructions:
        operand=value.Operand
        if isinstance(operand,Instruction):operand=copies[int(operand.Offset)]
        elif (original_name=='get_relativeSize' and isinstance(operand,MethodReference)
              and str(operand.DeclaringType.FullName)=='UILabel' and str(operand.Name)=='get_processedText'):
            operand=next(m for m in types['UILabel'].Methods if str(m.Name)=='NativeProcessedText')
        elif isinstance(operand,MethodReference) or isinstance(operand,FieldReference):operand=mapped_member(operand)
        elif isinstance(operand,TypeReference):operand=mapped_type(operand)
        elif isinstance(operand,VariableDefinition):operand=target.Body.Variables[operand.Index]
        elif isinstance(operand,ParameterDefinition):operand=target.Parameters[operand.Index]
        elif isinstance(operand,Array):operand=Array[Instruction]([copies[int(v.Offset)] for v in operand])
        elif str(value.OpCode.OperandType)=='InlineI':operand=Int32(operand)
        elif str(value.OpCode.OperandType)=='InlineI8':operand=Int64(operand)
        elif str(value.OpCode.OperandType)=='ShortInlineI':operand=SByte(operand)
        elif str(value.OpCode.OperandType)=='ShortInlineR':operand=Single(operand)
        elif str(value.OpCode.OperandType)=='InlineR':operand=Double(operand)
        copies[int(value.Offset)].Operand=operand
    assert source.Body.ExceptionHandlers.Count==0
    # Preserve the source opcode sequence rather than replace the native rule
    # with a second text-wrap implementation in the test fixture.
    assert [str(i.OpCode) for i in target.Body.Instructions]==[str(i.OpCode) for i in source.Body.Instructions]


for values in [('UIFont','WrapText','NativeWrapText'),
               ('UIFont','CalculatePrintedSize','NativeCalculatePrintedSize'),
               ('UIFont','EndLine','EndLine'),
               ('UILabel','get_processedText','NativeProcessedText'),
               ('UILabel','get_relativeSize','NativeRelativeSize')]:install_native(*values)
native_exe=OUT/'bounds-native-oracle.exe'
model.Write(str(native_exe))
model.Dispose();original.Dispose()
subprocess.run([str(native_exe)],check=True,timeout=30)

managed=ROOT/'jobs/hidpi-20261026/game/CIM2_Data/Managed'
compiled=OUT/'HiDpiLabelBounds.Native.dll'
# This compile-only oracle isolates label bounds from the selection-title
# and draw lifecycles, both exercised in their separate harnesses.
ordinary=OUT/'OrdinaryLabelOnly.cs'
ordinary.write_text("public static partial class CIM2HiDpiV1 {"
                    "internal static bool FontLineTitleWrap(UILabel label,UIFont font,string text,bool encoding,out string result)"
                    "{ result=null;return false; } internal static void FontLineTitleForget(UILabel label){} "
                    "internal static void FontDrawForget(UILabel label){} }",encoding='utf-8')

subprocess.run([str(CSC),'/nologo','/noconfig','/nostdlib+','/target:library','/platform:x86','/optimize+',
                '/out:'+str(compiled),
                *['/reference:'+str(managed/(name+'.dll')) for name in ('mscorlib','System','UnityEngine')],
                '/reference:'+str(ROOT/'data/test_Assembly-CSharp.dll'),str(HELPER),str(identity_source),str(ordinary)],check=True)
actual=AssemblyDefinition.ReadAssembly(str(compiled))
try:
    helper=next(m for t in actual.MainModule.Types if str(t.Name)=='CIM2HiDpiV1'
                for m in t.Methods if str(m.Name)=='FontNativeLabelMeasure')
    calls=[i.Operand for i in helper.Body.Instructions if str(i.OpCode.Code) in ('Call','Callvirt')]
    assert any(str(c.DeclaringType.FullName)=='UIFont' and str(c.Name)=='WrapText' for c in calls)
    assert any(str(c.DeclaringType.FullName)=='UIFont' and str(c.Name)=='CalculatePrintedSize' for c in calls)
    assert not any(str(c.Name) in ('get_processedText','get_relativeSize','FontWrapLabel','FontMeasureLabel') for c in calls)
    relative=next(m for t in actual.MainModule.Types if str(t.Name)=='CIM2HiDpiV1'
                  for m in t.Methods if str(m.Name)=='FontNativeLabelRelativeSize')
    relative_calls=[i.Operand for i in relative.Body.Instructions if str(i.OpCode.Code) in ('Call','Callvirt')]
    assert any(str(c.Name)=='FontNativeLabelMeasure' for c in relative_calls)
    assert not any(str(c.Name) in ('get_processedText','get_relativeSize','FontWrapLabel','FontMeasureLabel') for c in relative_calls)
finally:actual.Dispose()
print('PASS original UILabel/UIFont IL oracle and unhooked UIFont APIs; original Unity4/CLR2 compilation')
