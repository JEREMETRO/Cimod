"""Execute original/patched UI capacity IL; real Unity geometry tests complement this."""
from pathlib import Path
import hashlib,json,sys
import clr
ROOT=Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition

class Buffer:
    def __init__(self,n):self.length=n
class List:
    def __init__(self,size,capacity):self.size=size;self.buffer=Buffer(capacity)
class Draw:
    mMesh=object()

def execute(method,args,start=0,upload=False):
    instructions=list(method.Body.Instructions);stack=[];locals={};pc=start
    for _ in range(3000):
        ins=instructions[pc];pc+=1;op=str(ins.OpCode);operand=ins.Operand
        if op.startswith('ldarg'):
            index=int(op.rsplit('.',1)[1]) if op.rsplit('.',1)[-1].isdigit() else int(operand.Index)+(0 if method.IsStatic else 1)
            stack.append(args[index])
        elif op.startswith('ldloc'):
            index=int(op.rsplit('.',1)[1]) if op.rsplit('.',1)[-1].isdigit() else int(operand.Index);stack.append(locals[index])
        elif op.startswith('stloc'):
            index=int(op.rsplit('.',1)[1]) if op.rsplit('.',1)[-1].isdigit() else int(operand.Index);locals[index]=stack.pop()
        elif op.startswith('ldc.i4'):
            suffix=op.rsplit('.',1)[-1];stack.append(-1 if suffix=='m1' else int(suffix) if suffix.isdigit() else int(operand))
        elif op=='ldfld':stack.append(getattr(stack.pop(),str(operand.Name)))
        elif op=='ldlen':stack.append(stack.pop().length)
        elif op=='conv.i4':pass
        elif op in ('mul','shr'):
            b,a=stack.pop(),stack.pop();stack.append(a*b if op=='mul' else a>>b)
        elif op in ('call','callvirt'):
            name=str(operand.FullName)
            if 'Mesh::set_vertices' in name:return stack[-1].length
            if 'System.Math::Min' in name:b,a=stack.pop(),stack.pop();stack.append(min(a,b))
            elif 'BetterList`1' in name and '::Trim(System.Int32)' in name:
                n,obj=stack.pop(),stack.pop();n=max(n,obj.size)
                if n<obj.buffer.length:obj.buffer=Buffer(n)
            elif str(operand.Name)=='CIM2_NormalizeUIBuffersV1':
                values=stack[-5:];del stack[-5:];execute(operand.Resolve(),values)
            else:raise AssertionError(name)
        elif op in ('br','br.s'):pc=instructions.index(operand)
        elif op in ('brfalse','brfalse.s','brtrue','brtrue.s'):
            value=bool(stack.pop());jump=value if op.startswith('brtrue') else not value
            if jump:pc=instructions.index(operand)
        elif op in ('blt','blt.s','ble','ble.s','bge','bge.s','bgt','bgt.s'):
            b,a=stack.pop(),stack.pop();prefix=op.split('.')[0];jump={'blt':a<b,'ble':a<=b,'bge':a>=b,'bgt':a>b}[prefix]
            if jump:pc=instructions.index(operand)
        elif op=='ret':return None
        elif op=='nop':pass
        else:raise AssertionError((op,str(operand)))
    raise AssertionError('capacity IL did not terminate')

def set_method(module):return next(m for t in module.Types if str(t.Name)=='UIDrawCall' for m in t.Methods if str(m.Name)=='Set')
def verify(method):
    ins=list(method.Body.Instructions)
    start=next(i-1 for i,x in enumerate(ins) if str(x.OpCode)=='ldfld' and str(getattr(x.Operand,'Name',''))=='buffer' and str(ins[i+1].OpCode)=='ldlen')
    cases=[(58456,65536,None),(40000,65536,None),(60000,65536,None),(62000,65536,None),(64000,131072,None),(64996,65536,None),(62000,65536,65536),(62000,65000,65536)]
    for logical,capacity,norm_capacity in cases:
        lists=[List(logical,capacity),List(logical,norm_capacity) if norm_capacity else None,List(logical,norm_capacity) if norm_capacity else None,List(logical,capacity),List(logical,capacity)]
        actual=execute(method,[Draw(),*lists],start,True)
        assert logical<=actual<=65000,(logical,capacity,actual)
        assert all(x is None or x.buffer.length==actual for x in lists),[(x.buffer.length if x else None) for x in lists]
        before=[x.buffer for x in lists if x];assert execute(method,[Draw(),*lists],start,True)==actual
        assert before==[x.buffer for x in lists if x],'same geometry reallocated buffers'

a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
try:
    if '--original' in sys.argv:
        verify(set_method(a.MainModule))
        raise SystemExit('original unexpectedly passed capacity regression')
    from ui_mesh_patch import install_ui_mesh_capacity
    before={str(m.FullName):[str(i) for i in m.Body.Instructions] for t in a.MainModule.Types for m in t.Methods if m.HasBody and str(t.Name)!='UIDrawCall'}
    assert install_ui_mesh_capacity(a.MainModule)
    verify(set_method(a.MainModule));assert not install_ui_mesh_capacity(a.MainModule)
    assert before=={str(m.FullName):[str(i) for i in m.Body.Instructions] for t in a.MainModule.Types for m in t.Methods if m.HasBody and str(t.Name)!='UIDrawCall'}
    out=ROOT/'jobs/test_workspace/ui-mesh';out.mkdir(parents=True,exist_ok=True);target=out/'patched.dll';a.Write(str(target))
    b=AssemblyDefinition.ReadAssembly(str(target))
    try:verify(set_method(b.MainModule));assert not install_ui_mesh_capacity(b.MainModule)
    finally:b.Dispose()
    # A named but corrupted helper must never be mistaken for a complete fix.
    from Mono.Cecil.Cil import Instruction,OpCodes
    helper=next(m for t in a.MainModule.Types if str(t.Name)=='UIDrawCall' for m in t.Methods if str(m.Name)=='CIM2_NormalizeUIBuffersV1')
    helper.Body.Instructions.Clear();helper.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
    try:install_ui_mesh_capacity(a.MainModule)
    except RuntimeError:pass
    else:raise AssertionError('corrupted existing helper was accepted')
    c=AssemblyDefinition.ReadAssembly(str(target))
    try:
        method=set_method(c.MainModule)
        limit=next(i for i in method.Body.Instructions if str(i.OpCode)=='ldc.i4' and int(i.Operand)==65000)
        from System import Int32
        limit.Operand=Int32(66000)
        try:install_ui_mesh_capacity(c.MainModule)
        except RuntimeError:pass
        else:raise AssertionError('corrupted existing Set was accepted')
    finally:c.Dispose()
    # Cecil's untouched original Set has an exact stack bound of four after
    # serialization; the shipped assembly uses a conservative larger bound.
    c=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        set_method(c.MainModule).Body.MaxStackSize=4
        assert install_ui_mesh_capacity(c.MainModule);assert not install_ui_mesh_capacity(c.MainModule)
        verify(set_method(c.MainModule))
    finally:c.Dispose()
    c=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    try:
        set_method(c.MainModule).Body.Variables[0].VariableType=c.MainModule.TypeSystem.Int64
        try:install_ui_mesh_capacity(c.MainModule)
        except RuntimeError:pass
        else:raise AssertionError('corrupted original locals were accepted')
    finally:c.Dispose()
finally:a.Dispose()
print('UI capacity IL: 8 cases, matching attributes, reused buffers, idempotence, roundtrip and unrelated code preservation passed')
