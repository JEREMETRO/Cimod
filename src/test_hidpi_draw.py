"""OnFill screen-coordinate masks with a controlled camera/texture boundary."""
from pathlib import Path
import os,subprocess
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'jobs/test_workspace/hidpi-draw';OUT.mkdir(parents=True,exist_ok=True)
CSC=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'
import clr
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition,MethodReference,FieldReference
from Mono.Cecil.Cil import Instruction,OpCodes,MethodBody,VariableDefinition

def inject_native_pivot_oracle(path):
    """Execute the actual original UpdateGeometry offset IL, not a guessed pivot rule."""
    source=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    target=AssemblyDefinition.ReadAssembly(str(path))
    try:
        widget=next(t for t in source.MainModule.Types if str(t.Name)=='UIWidget')
        update=next(m for m in widget.Methods if str(m.Name)=='UpdateGeometry')
        code=list(update.Body.Instructions)
        def call_index(name):return next(i for i,x in enumerate(code) if str(getattr(x.Operand,'Name',''))==name)
        onfill,pivot,size,apply,transform=map(call_index,('OnFill','get_pivotOffset','get_relativeSize','ApplyOffset','ApplyTransform'))
        assert onfill<pivot<size<apply<transform,'native pipeline order differs from reviewed OnFill/pivot/offset/transform sequence'
        last_y=max(i for i in range(size,apply) if code[i].OpCode==OpCodes.Stfld and str(code[i].Operand)=='System.Single UnityEngine.Vector3::y')
        block=code[pivot-1:last_y+1]
        assert sum(x.OpCode==OpCodes.Mul for x in block)==2,'native offset no longer multiplies both components by relativeSize'
        offset_method=next(m for t in source.MainModule.Types if str(t.Name)=='UIGeometry' for m in t.Methods if str(m.Name)=='ApplyOffset')
        assert any(str(x.Operand)=='UnityEngine.Vector3 UnityEngine.Vector3::op_Addition(UnityEngine.Vector3,UnityEngine.Vector3)' for x in offset_method.Body.Instructions),'native ApplyOffset is no longer addition'
        (OUT/'native-pivot-offset.il.txt').write_text(str(update.FullName)+'\n'+'\n'.join(map(str,code))+'\n\n'+str(offset_method.FullName)+'\n'+'\n'.join(map(str,offset_method.Body.Instructions)),encoding='utf-8')
        types={str(t.FullName):t for t in target.MainModule.Types}
        oracle=next(m for m in types['NativePivotOracle'].Methods if str(m.Name)=='Offset')
        oracle.Body=MethodBody(oracle);oracle.Body.InitLocals=True;oracle.Body.MaxStackSize=8
        oracle.Body.Variables.Add(VariableDefinition(types['UnityEngine.Vector3']))
        oracle.Body.Variables.Add(VariableDefinition(types['UnityEngine.Vector2']))
        for old in block:
            new=Instruction.Create(OpCodes.Nop);new.OpCode=old.OpCode
            operand=old.Operand
            if isinstance(operand,MethodReference):
                owner=types[str(operand.DeclaringType.FullName)]
                operand=next(m for m in owner.Methods if str(m.Name)==str(operand.Name) and str(m.ReturnType.FullName)==str(operand.ReturnType.FullName))
            elif isinstance(operand,FieldReference):operand=next(f for f in types[str(operand.DeclaringType.FullName)].Fields if str(f.Name)==str(operand.Name))
            elif isinstance(operand,VariableDefinition):operand=oracle.Body.Variables[operand.Index]
            new.Operand=operand;oracle.Body.Instructions.Add(new)
        oracle.Body.Instructions.Add(Instruction.Create(OpCodes.Ldloc_0));oracle.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
        target.Write(str(path)+'.instrumented')
    finally:source.Dispose();target.Dispose()
    os.replace(str(path)+'.instrumented',path)
identity_source=ROOT/'src/runtime/HiDpiFontLabelIdentity.cs'
sources=[ROOT/'src/hidpi_draw_harness.cs',identity_source]
draw=ROOT/'src/runtime/HiDpiDraw.cs'
if draw.exists():sources.append(draw)
exe=OUT/'hidpi-draw-tests.exe'
subprocess.run([str(CSC),'/nologo','/out:'+str(exe),*map(str,sources)],check=True)
inject_native_pivot_oracle(exe)
subprocess.run([str(exe)],check=True,timeout=30)
managed=Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
clr2_exe=OUT/'hidpi-draw-clr2-tests.exe'
subprocess.run([str(CSC),'/nologo','/noconfig','/nostdlib+','/platform:x86','/out:'+str(clr2_exe),
                *['/reference:'+str(managed/(n+'.dll')) for n in ('mscorlib','System')],*map(str,sources)],check=True)
inject_native_pivot_oracle(clr2_exe)
subprocess.run([str(clr2_exe)],check=True,timeout=30)
native=OUT/'HiDpiDraw.Native.dll'
names=('HiDpiRuntime.cs','HiDpiPacing.cs','HiDpiWindow.cs','HiDpiMonitor.cs','HiDpiFont.cs','HiDpiMemory.cs','HiDpiInitial.cs','HiDpiInk.cs',
       'HiDpiSpacing.cs','HiDpiTextLayout.cs','HiDpiLabelBounds.cs','HiDpiLineTitle.cs','HiDpiGlyph.cs','HiDpiDirectWrite.cs',
       'HiDpiDraw.cs','HiDpiOrder.cs','HiDpiHud.cs','HiDpiSettings.cs','HiDpiViewport.cs')
subprocess.run([str(CSC),'/nologo','/noconfig','/nostdlib+','/target:library','/platform:x86','/optimize+',
                '/out:'+str(native),
                *['/reference:'+str(managed/(n+'.dll')) for n in ('mscorlib','System','UnityEngine')],
                '/reference:'+str(ROOT/'data/test_Assembly-CSharp.dll'),
                str(identity_source),*[str(ROOT/'src/runtime'/n) for n in names]],check=True)
print('PASS complete draw helper compiles against original CLR2 / Unity 4.3 / native NGUI')
