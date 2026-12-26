"""Strict, reversible deferred multiplayer action hooks for the reviewed game build."""
import base64
import hashlib
import json
from contextvars import ContextVar
from functools import wraps
from managed_inspection import read_proof

_READ_PROOFS=ContextVar('multiplayer_peer_read_proofs',default=None)

def _validated_read(function):
    """Share proofs only within one nonmutating validation/planning call."""
    @wraps(function)
    def run(*args,**kwargs):
        if _READ_PROOFS.get() is not None:return function(*args,**kwargs)
        token=_READ_PROOFS.set({})
        try:return function(*args,**kwargs)
        finally:_READ_PROOFS.reset(token)
    return run

def _peer_read(function):
    @wraps(function)
    def run(method):
        proofs=_READ_PROOFS.get()
        if proofs is None:return function(method)
        key=(function.__name__,method)
        if key not in proofs:proofs[key]=function(method)
        return proofs[key]
    return run

HELPER='CIM2MultiplayerSync'
RPC='CIM2SyncControl'
BEGIN='CIM2_MULTIPLAYER_BEGIN:'
END='CIM2_MULTIPLAYER_END:'
VERSION=1
SPECS={
    'Receive':('RemotePlayer','DataAvailable',('System.Int32','System.Int32','System.Byte[]')),
    'Peek':('ActionManager/PlayerAction','Deserialize',('DataSerializer',)),
    'TryApplyFrame':('ActionManager','ApplyFrame',()),
    'ContinueFrame':('ActionManager','UpdateFrame',('System.Boolean',)),
    'BeforeStep':('GameState','SimulationStep',('System.Boolean',)),
    'Pump':('GameState','Update',()),
    'Reset':('GameState','OnDestroy',()),
    'BeginShutdown':('GameState','OnShutdownThreads',()),
    'TrackSent':('LocalPlayer','SendAction',('ActionManager/PlayerAction',)),
    'RecordLookup':('ObjectManager','GetObject',('System.UInt32',)),
}

def walk(types):
    for t in types:
        yield t
        yield from walk(t.NestedTypes)

def _targets(module):
    types={str(t.FullName):t for t in walk(module.Types)}
    result={}
    for hook,(owner,name,args) in SPECS.items():
        found=[m for m in types.get(owner,()).Methods if str(m.Name)==name and tuple(str(p.ParameterType.FullName) for p in m.Parameters)==args] if owner in types else []
        if len(found)!=1 or not found[0].HasBody:raise RuntimeError('Unknown multiplayer target: '+owner+'::'+name)
        result[hook]=found[0]
    return result

def _blocks(method):
    items=list(method.Body.Instructions);result=[];j=0
    while j<len(items):
        marker=str(items[j].Operand)
        if marker.startswith(END):raise RuntimeError('Orphan multiplayer hook end')
        if not marker.startswith(BEGIN):j+=1;continue
        end=END+marker[len(BEGIN):]
        k=next((k for k in range(j+1,len(items)) if str(items[k].Operand).startswith((BEGIN,END))),None)
        if k is None or str(items[k].Operand)!=end or k+1>=len(items):raise RuntimeError('Incomplete multiplayer hook')
        if str(items[j].OpCode)!='ldstr' or str(items[j+1].OpCode)!='pop' or str(items[k].OpCode)!='ldstr' or str(items[k+1].OpCode)!='pop':raise RuntimeError('Invalid multiplayer marker')
        result.append(items[j:k+2]);j=k+2
    return result

@_peer_read
def _autosave_shutdown(method):
    """Validate the other owner's complete helper without calling its inspector.

    Autosave's native view calls inspect() here, so read_autosave() would recurse.
    Only its reviewed literal-setting variants and exact shutdown payload may be
    removed while recovering our original native target.
    """
    module=method.Module;items=list(method.Body.Instructions)
    helpers=[t for t in walk(module.Types) if str(t.FullName).startswith('CIM2AutosaveV1')]
    marked=any(str(i.Operand) in ('CIM2_AUTOSAVE_BEGIN','CIM2_AUTOSAVE_END') for i in items)
    if not helpers and not marked:return []
    import autosave_patch as autosave
    from autosave_hook_signatures import HELPER_SNAPSHOT
    roots=[t for t in helpers if str(t.FullName)==autosave.HELPER]
    if len(roots)!=1 or len(helpers)!=len(HELPER_SNAPSHOT[0]) or set(str(t.FullName) for t in helpers)!=set(HELPER_SNAPSHOT[0]):
        raise RuntimeError('Unknown independent autosave helper types')
    for t in helpers:
        if len({str(m.FullName) for m in t.Methods})!=t.Methods.Count or len({str(f.Name) for f in t.Fields})!=t.Fields.Count:
            raise RuntimeError('Duplicate independent autosave helper definitions')
    autosave._prime(module)
    if autosave._helper_snapshot(roots[0]) not in autosave._reviewed_helper_snapshots():
        raise RuntimeError('Independent autosave helper differs from its reviewed template')
    # Validate the only permitted mutable methods as canonical literal getters.
    from autosave_editor import normalize_settings
    settings={}
    for name,key in autosave.GETTERS.items():
        found=[m for m in roots[0].Methods if str(m.Name)==name]
        if len(found)!=1:raise RuntimeError('Missing independent autosave setting')
        code=list(found[0].Body.Instructions)
        if len(code)!=2 or str(code[-1].OpCode)!='ret':raise RuntimeError('Unknown independent autosave getter')
        op=str(code[0].OpCode)
        if key in ('quicksave_enabled','daily_enabled'):
            if op not in ('ldc.i4.0','ldc.i4.1'):raise RuntimeError('Unknown independent autosave boolean')
            settings[key]=op=='ldc.i4.1'
        elif key=='interval_minutes':
            if op!='ldc.i4':raise RuntimeError('Unknown independent autosave interval')
            settings[key]=int(code[0].Operand)
        else:
            if op!='ldstr':raise RuntimeError('Unknown independent autosave text')
            settings[key]=code[0].Operand
    if normalize_settings(settings)!=settings:raise RuntimeError('Noncanonical independent autosave settings')
    template,stream=autosave._template()
    template.Dispose();stream.Dispose()
    blocks=autosave._blocks(method)
    if len(blocks)!=1 or [str(i.OpCode) for i in blocks[0]]!=['ldstr','pop','ldarg.0','call','ldstr','pop']:
        raise RuntimeError('Unknown independent autosave shutdown payload')
    call=blocks[0][3]
    shutdown=[m for m in roots[0].Methods if str(m.FullName)=='System.Void CIM2AutosaveV1::Shutdown(GameState)']
    if len(shutdown)!=1 or call.Operand!=shutdown[0] or bool(call.Operand.HasThis):
        raise RuntimeError('Unknown independent autosave shutdown destination')
    own=_blocks(method)
    if own:
        if len(own)!=1 or str(own[0][0].Operand)!=BEGIN+'BeginShutdown:0' or own[0][0]!=items[0] or own[0][-1].Next!=blocks[0][0]:
            raise RuntimeError('Independent shutdown components are out of order')
    elif blocks[0][0]!=items[0]:raise RuntimeError('Independent autosave shutdown moved from entry')
    return blocks

@_peer_read
def _stage_teardown(method):
    items=list(method.Body.Instructions);module=method.Module
    helpers=[t for t in module.Types if str(t.FullName)=='CIM2StageTransit']
    marked=any(str(i.Operand) in ('CIM2_STAGE_BEGIN','CIM2_STAGE_END') for i in items)
    if not helpers and not marked:return []
    if len(helpers)!=1:raise RuntimeError('Unknown independent Stage teardown helper')
    import stage_transit_patch as stage
    reader=stage
    if hasattr(stage,'_legacy') and stage._legacy(module):
        import stage_legacy_reader as reader
    elif hasattr(stage,'_v2') and stage._v2(module):
        import stage_v2_reader as reader
    blocks=reader._blocks(method)
    if len(blocks)!=1 or [str(i.OpCode) for i in blocks[0]]!=['ldstr','pop','call','ldstr','pop'] or blocks[0][0]!=items[0]:
        raise RuntimeError('Unknown independent Stage teardown payload')
    reset=[m for m in helpers[0].Methods if str(m.FullName)=='System.Void CIM2StageTransit::Reset()']
    if len(reset)!=1 or blocks[0][2].Operand!=reset[0] or bool(reset[0].HasThis):raise RuntimeError('Unknown independent Stage reset destination')
    # The teardown belongs to the installed generation, including released
    # Stage v4. Validate its own reviewed template before a migration replaces it.
    if reader is stage:
        template,stream=stage._template(v3=stage._v3(module), v4=stage._v4(module),
                                        v5=stage._v5(module), v6=stage._v6(module), v7=stage._v7(module),
                                        v8=stage._v8(module), v9=stage._v9(module))
    else:
        template,stream=reader._template()
    try:
        source=next(t for t in template.MainModule.Types if str(t.FullName)=='CIM2StageTransit')
        expected=next(m for m in source.Methods if str(m.FullName)=='System.Void CIM2StageTransit::Reset()')
        if reader.type_shape(helpers[0])!=reader.type_shape(source) or method_signature(reset[0])!=method_signature(expected):
            raise RuntimeError('Independent Stage teardown differs from its reviewed template')
    finally:template.Dispose();stream.Dispose()
    return blocks

def _items(method,native=False):
    items=list(method.Body.Instructions)
    if not native:return items
    remove={i for block in _blocks(method) for i in block}
    if str(method.DeclaringType.FullName)=='GameState' and str(method.Name)=='SimulationStep':
        from walk_timing_patch import frame_payload
        remove.update(frame_payload(method))
        recovery=[i for i in items if str(i.Operand)=='System.Void CIM2VehicleRecovery::Tick(GameState)']
        if recovery:
            from simulation_optimization import _validated_state
            proof=_validated_state(method.Module)
            if (len(recovery)!=1 or proof is None or str(method.FullName) not in proof[0]['methods']
                    or str(recovery[0].OpCode)!='call' or str(recovery[0].Previous.OpCode)!='ldarg.0'):
                raise RuntimeError('Unverified simulation vehicle-recovery frame hook')
            remove.update((recovery[0].Previous,recovery[0]))
    if str(method.DeclaringType.FullName)=='GameState' and str(method.Name)=='OnDestroy':
        remove.update(i for block in _stage_teardown(method) for i in block)
    if str(method.DeclaringType.FullName)=='GameState' and str(method.Name)=='OnShutdownThreads':
        remove.update(i for block in _autosave_shutdown(method) for i in block)
    return [i for i in items if i not in remove]

def method_signature(method,native=False):
    from System import Array
    from Mono.Cecil.Cil import Instruction
    items=_items(method,native)
    indexes={i:k for k,i in enumerate(items)}
    def at(o):
        while o is not None and o not in indexes:o=o.Next
        return indexes[o] if o is not None else None
    def val(o):
        if hasattr(o,'OpCode'):return ['target',at(o)]
        if isinstance(o,Array[Instruction]):return [val(x) for x in o]
        return str(o)
    body=method.Body
    rows=[]
    for i in items:
        op=str(i.OpCode)
        if native and str(i.OpCode.OperandType)=='ShortInlineBrTarget':op=op[:-2]
        rows.append([op,val(i.Operand)])
    shape=[int(method.Attributes),int(method.ImplAttributes),bool(method.HasThis),bool(method.ExplicitThis),str(method.CallingConvention),str(method.ReturnType.FullName),[str(p.ParameterType.FullName) for p in method.Parameters],bool(method.HasGenericParameters),bool(body.InitLocals),[str(v.VariableType.FullName) for v in body.Variables],[(str(e.HandlerType),at(e.TryStart),at(e.TryEnd),at(e.HandlerStart),at(e.HandlerEnd),at(e.FilterStart),str(e.CatchType)) for e in body.ExceptionHandlers]]
    return hashlib.sha256(json.dumps([shape,rows],sort_keys=True).encode()).hexdigest()

def _template():
    from System import Array,Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from multiplayer_sync_blob import BLOB
    stream=MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    return AssemblyDefinition.ReadAssembly(stream),stream

def _legacy_template():
    from System import Array,Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from multiplayer_sync_legacy_v1 import BLOB
    stream=MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    return AssemblyDefinition.ReadAssembly(stream),stream

def _clock_legacy_template():
    from System import Array,Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from multiplayer_sync_legacy_clock_v1 import BLOB
    if hashlib.sha256(base64.b64decode(BLOB)).hexdigest()!='be69b71489e72931f727f4b15495ee142f71ff27307cd640472b47032cc5414d':
        raise RuntimeError('Unreviewed pre-clock-fix multiplayer template')
    stream=MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    return AssemblyDefinition.ReadAssembly(stream),stream


def _bridges(module,helper):
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    from System import Int32
    targets=_targets(module);receive=targets['Receive']
    calls=[i.Operand for i in _items(receive,True) if str(i.OpCode)=='call']
    unzip=next(x for x in calls if str(x.FullName)=='System.Byte[] Ionic.Zlib.DeflateStream::UncompressBuffer(System.Byte[])')
    deserialize=next(x for x in calls if str(x.FullName)=='IDataContainer DataSerializer::Deserialize(System.IO.Stream,System.Boolean,System.Int32,PlayerBase)')
    methods={str(m.Name):m for m in helper.Methods}
    for name,payload in {
        'Uncompress':[I.Create(O.Ldarg_0),I.Create(O.Call,unzip),I.Create(O.Ret)],
        'Deserialize':[I.Create(O.Ldarg_0),I.Create(O.Ldc_I4_1),I.Create(O.Ldc_I4,Int32(128)),I.Create(O.Ldarg_1),I.Create(O.Castclass,deserialize.Parameters[3].ParameterType),I.Create(O.Call,deserialize),I.Create(O.Ret)],
    }.items():
        m=methods[name];m.Body.Instructions.Clear();m.Body.Variables.Clear();m.Body.ExceptionHandlers.Clear();m.Body.InitLocals=False;m.Body.MaxStackSize=8
        for i in payload:m.Body.Instructions.Add(i)
    return methods

@_validated_read
def _plans(targets,methods):
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    result=[]
    def add(hook,method,anchor,payload,redirect=False):
        marker=hook+':'+str(sum(1 for x in result if x[0]==method))
        result.append((method,anchor,[I.Create(O.Ldstr,BEGIN+marker),I.Create(O.Pop)]+payload+[I.Create(O.Ldstr,END+marker),I.Create(O.Pop)],redirect))
    for hook,m in targets.items():
        native=_items(m,True);anchor=native[0]
        call=I.Create(O.Call,methods[hook])
        if hook=='Receive':payload=[I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Ldarg_2),I.Create(O.Ldarg_3),call,I.Create(O.Brfalse,anchor),I.Create(O.Ret)]
        elif hook=='TryApplyFrame':payload=[I.Create(O.Ldarg_0),call,I.Create(O.Brfalse,anchor),I.Create(O.Ret)]
        elif hook=='BeforeStep':payload=[I.Create(O.Ldarg_0),call,I.Create(O.Brtrue,anchor),I.Create(O.Ret)]
        elif hook=='ContinueFrame':
            anchor=native[6];epilogue=native[-2]
            cleanup=[e for e in m.Body.ExceptionHandlers if str(e.HandlerType)=='Finally' and
                (e.TryStart==anchor or str(e.TryStart.Operand)==BEGIN+'ContinueFrame:0') and e.HandlerEnd==epilogue]
            if str(anchor.OpCode)!='ldc.i4.0' or str(native[7].OpCode)!='stloc.0' or str(epilogue.OpCode)!='ldloc.3' or str(native[-1].OpCode)!='ret' or len(cleanup)!=1:
                raise RuntimeError('Unknown multiplayer native frame-wait boundary')
            add(hook,m,anchor,[I.Create(O.Ldarg_0),call,I.Create(O.Brtrue,anchor),I.Create(O.Ldc_I4_0),I.Create(O.Stloc_3),I.Create(O.Leave,epilogue)],True)
            continue
        elif hook=='Peek':
            fields=[i for i in native if str(i.OpCode)=='stfld' and str(getattr(i.Operand,'FullName',''))=='System.Int32 ActionManager/PlayerAction::m_frameIndex']
            if len(fields)!=1:raise RuntimeError('Unknown multiplayer frame header')
            anchor=native[native.index(fields[0])+1];payload=[I.Create(O.Ldarg_0),call]
        elif hook=='TrackSent':
            sites=[i for i in native if str(getattr(i.Operand,'FullName',''))=='System.Byte[] System.IO.MemoryStream::ToArray()']
            if len(sites)!=1:raise RuntimeError('Unknown multiplayer sender bytes')
            anchor=native[native.index(sites[0])+1];payload=[I.Create(O.Dup),I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),call]
        elif hook=='Reset':
            shutdown=[i for i in native if str(getattr(i.Operand,'FullName',''))=='System.Void GameState::OnShutdownThreads()']
            if len(shutdown)!=1 or native.index(shutdown[0])!=1:raise RuntimeError('Unknown multiplayer worker shutdown boundary')
            anchor=native[2];payload=[I.Create(O.Ldarg_0),call]
        elif hook=='BeginShutdown':
            autosave=_autosave_shutdown(m)
            if autosave:anchor=autosave[0][0]
            payload=[I.Create(O.Ldarg_0),call]
        elif hook=='RecordLookup':
            for ret in [i for i in native if str(i.OpCode)=='ret']:
                add(hook,m,ret,[I.Create(O.Dup),I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Call,methods[hook])],True)
            continue
        else:payload=[I.Create(O.Ldarg_0),call]
        add(hook,m,anchor,payload)
        if hook=='BeforeStep':
            sites=[i for i in native if str(getattr(i.Operand,'FullName',''))=='System.Void ActionManager::ApplyFrame()']
            if len(sites)!=1:raise RuntimeError('Unknown multiplayer simulation frame boundary')
            anchor=native[native.index(sites[0])+1]
            epilogue=native[-1]
            indexes={i:k for k,i in enumerate(native)}
            cleanup=[e for e in m.Body.ExceptionHandlers if str(e.HandlerType)=='Finally' and
                indexes[e.TryStart]<=indexes[sites[0]]<indexes[e.TryEnd] and indexes[e.HandlerEnd]<=indexes[epilogue]]
            if str(epilogue.OpCode)!='ret' or str(getattr(native[-2].Operand,'FullName',''))!='System.Void GameState::AddUpdatedObjects()' or not cleanup:
                raise RuntimeError('Unknown multiplayer simulation cleanup epilogue')
            # ApplyFrame runs while native simulation-data ownership is held.
            # Leave executes its finally; ret here would strand both lock flags.
            add('ContinueStep',m,anchor,[I.Create(O.Ldarg_0),I.Create(O.Call,methods['ContinueStep']),I.Create(O.Brtrue,anchor),I.Create(O.Leave,epilogue)])
    return result

def _rpc(module,methods):
    from Mono.Cecil import MethodDefinition,MethodAttributes,ParameterDefinition,ParameterAttributes,CustomAttribute
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    state=next(t for t in module.Types if str(t.FullName)=='GameState')
    m=MethodDefinition(RPC,MethodAttributes.Public|MethodAttributes.HideBySig,module.TypeSystem.Void)
    for name,typ in [('kind',module.TypeSystem.Int32),('player',module.TypeSystem.Int32),('frame',module.TypeSystem.Int32),('payload',module.TypeSystem.String)]:m.Parameters.Add(ParameterDefinition(name,getattr(ParameterAttributes,'None'),typ))
    attrs=[a for native in state.Methods for a in native.CustomAttributes if str(a.AttributeType.FullName)=='UnityEngine.RPC']
    if not attrs:raise RuntimeError('Missing native Unity RPC contract')
    m.CustomAttributes.Add(CustomAttribute(attrs[0].Constructor))
    m.Body.MaxStackSize=8
    m.Body.Instructions.Add(I.Create(O.Ldarg_0))
    for p in m.Parameters:m.Body.Instructions.Add(I.Create(O.Ldarg,p))
    m.Body.Instructions.Add(I.Create(O.Call,methods['OnControl']));m.Body.Instructions.Add(I.Create(O.Ret))
    return state,m

def _type_signature(t):
    return (int(t.Attributes),str(t.BaseType),[(str(f.Name),int(f.Attributes),str(f.FieldType.FullName),str(f.Constant) if f.HasConstant else None) for f in t.Fields],[(str(m.FullName),method_signature(m) if m.HasBody else (int(m.Attributes),int(m.ImplAttributes))) for m in t.Methods],[(str(i.InterfaceType.FullName)) for i in t.Interfaces])

@read_proof
@_validated_read
def inspect(module):
    targets=_targets(module)
    helpers=[t for t in module.Types if str(t.FullName)==HELPER]
    if len(helpers)>1:raise RuntimeError('Duplicate multiplayer helper')
    for hook,m in targets.items():
        if method_signature(m,True)!=NATIVE[hook][0]:raise RuntimeError('Unknown native multiplayer shape: '+str(m.FullName))
    helper=helpers[0] if helpers else None
    state=next(t for t in module.Types if str(t.FullName)=='GameState')
    rpcs=[m for m in state.Methods if str(m.Name)==RPC]
    allowed={str(m.FullName) for m in targets.values()}
    backups={}
    from managed_inspection import candidate_methods
    candidates=set(candidate_methods(module,HELPER,BEGIN,END))
    if any(m.Name.startswith('CIM2_SimOriginal_') for m in candidates):
        from simulation_optimization import _validated_state
        proof=_validated_state(module)
        if proof is not None:backups={saved:proof[2][source] for source,saved in proof[0]['backups'] if source in allowed}
    for t in walk(module.Types):
        own=str(t.FullName)==HELPER or str(t.FullName).startswith(HELPER+'/')
        if own:continue
        for m in t.Methods:
            if m not in candidates:continue
            if not m.HasBody:continue
            blocks=_blocks(m)
            refs=[i for i in m.Body.Instructions if str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName','')).startswith(HELPER)]
            if (blocks or refs) and str(m.FullName) in backups:
                original=backups[str(m.FullName)]
                claimed={i for b in blocks for i in b}
                if helper is None or any(i not in claimed for i in refs):raise RuntimeError('Unverified multiplayer simulation backup call')
                def layout(block):
                    return [(str(i.OpCode).removesuffix('.s'),str(i.Operand) if not hasattr(i.Operand,'OpCode') else 'target') for i in block]
                if [layout(b) for b in blocks]!=[layout(b) for b in _blocks(original)]:raise RuntimeError('Multiplayer simulation backup has different hooks')
                continue
            if (blocks or refs) and (helper is None or (str(m.FullName) not in allowed and m not in rpcs)):raise RuntimeError('Unexpected multiplayer hook/caller '+str(m.FullName))
    if helper is None:
        if rpcs or any(str(t.FullName).startswith(HELPER) for t in module.GetTypeReferences()):raise RuntimeError('Residual multiplayer metadata')
        return {'enabled':False,'version':VERSION}
    template,stream=_template()
    try:
        expected=next(t for t in template.MainModule.Types if str(t.FullName)==HELPER)
        _bridges(module,expected)
        actual_signature={str(t.FullName):_type_signature(t) for t in walk([helper])}
        if actual_signature!={str(t.FullName):_type_signature(t) for t in walk([expected])}:
            matched=False
            for load in (_legacy_template,_clock_legacy_template):
                legacy,legacy_stream=load()
                try:
                    reviewed=next(t for t in legacy.MainModule.Types if str(t.FullName)==HELPER)
                    _bridges(module,reviewed)
                    if actual_signature=={str(t.FullName):_type_signature(t) for t in walk([reviewed])}:
                        matched=True;break
                finally:legacy.Dispose();legacy_stream.Dispose()
            if not matched:raise RuntimeError('Multiplayer runtime differs from reviewed source')
        methods={str(m.Name):m for m in helper.Methods}
        plans=_plans(targets,methods)
        for m in targets.values():
            actual=_blocks(m);expected_blocks=[b for owner,anchor,b,redirect in plans if owner==m]
            if len(actual)!=len(expected_blocks):raise RuntimeError('Incomplete multiplayer hooks')
            for block,exp in zip(actual,expected_blocks):
                if len(block)!=len(exp) or any(str(a.OpCode)!=str(b.OpCode) or a.Operand!=b.Operand for a,b in zip(block,exp)):raise RuntimeError('Unknown multiplayer hook shape')
            for owner,anchor,block,redirect in plans:
                if owner!=m:continue
                actual_block=next(b for b in actual if str(b[0].Operand)==str(block[0].Operand))
                if actual_block[-1].Next!=anchor:raise RuntimeError('Moved multiplayer hook')
                if anchor==_items(m,True)[0] and actual_block[0]!=m.Body.Instructions[0]:raise RuntimeError('Moved multiplayer entry')
                if str(block[0].Operand)==BEGIN+'BeginShutdown:0' and actual_block[0]!=m.Body.Instructions[0]:raise RuntimeError('Multiplayer shutdown must precede independent shutdown components')
                # Native paths into lookup returns must pass through its observation.
                if redirect and any(i.Operand==anchor for i in _items(m,True)):raise RuntimeError('Lookup bypasses multiplayer identity observation')
                if str(block[0].Operand)==BEGIN+'ContinueFrame:0' and not any(e.TryStart==actual_block[0] and str(e.HandlerType)=='Finally' for e in m.Body.ExceptionHandlers):
                    raise RuntimeError('Frame-wait guard bypasses native frame-lock cleanup')
        _,rpc=_rpc(module,methods)
        if len(rpcs)!=1 or method_signature(rpcs[0])!=method_signature(rpc) or [(str(a.AttributeType.FullName),str(a.Constructor.FullName),len(a.ConstructorArguments),len(a.Fields),len(a.Properties)) for a in rpcs[0].CustomAttributes]!=[('UnityEngine.RPC',str(rpc.CustomAttributes[0].Constructor.FullName),0,0,0)]:raise RuntimeError('Unknown multiplayer control RPC')
    finally:template.Dispose();stream.Dispose()
    return {'enabled':True,'version':VERSION}

def needs_upgrade(module):
    """Recognize only fully validated reviewed predecessors."""
    if not inspect(module)['enabled']:return False
    helper=next(t for t in module.Types if str(t.FullName)==HELPER)
    template,stream=_template()
    try:
        expected=next(t for t in template.MainModule.Types if str(t.FullName)==HELPER)
        _bridges(module,expected)
        return {str(t.FullName):_type_signature(t) for t in walk([helper])}!={str(t.FullName):_type_signature(t) for t in walk([expected])}
    finally:template.Dispose();stream.Dispose()

def set_enabled(module,enabled):
    from Mono.Cecil.Cil import OpCodes as O
    current=inspect(module)['enabled']
    if current==bool(enabled):
        if not current or not needs_upgrade(module):return
        set_enabled(module,False)
    targets=_targets(module)
    if enabled:
        from runtime_import import merge_helper
        template,stream=_template()
        try:helper=merge_helper(module,template,HELPER)
        finally:template.Dispose();stream.Dispose()
        methods=_bridges(module,helper)
        for m in targets.values():
            for i in m.Body.Instructions:
                if str(i.OpCode.OperandType)=='ShortInlineBrTarget':i.OpCode=getattr(O,str(i.OpCode.Code)[:-2])
        for m,anchor,block,redirect in _plans(targets,methods):
            if redirect:
                for i in m.Body.Instructions:
                    if i.Operand==anchor:i.Operand=block[0]
            if str(block[0].Operand)==BEGIN+'ContinueFrame:0':
                for e in m.Body.ExceptionHandlers:
                    if e.TryStart==anchor:e.TryStart=block[0]
            il=m.Body.GetILProcessor()
            for i in block:il.InsertBefore(anchor,i)
        state,rpc=_rpc(module,methods);state.Methods.Add(rpc)
    else:
        for hook,m in targets.items():
            il=m.Body.GetILProcessor()
            for block in _blocks(m):
                for i in m.Body.Instructions:
                    if i.Operand in block:i.Operand=block[-1].Next
                for e in m.Body.ExceptionHandlers:
                    for name in ('TryStart','TryEnd','HandlerStart','HandlerEnd','FilterStart'):
                        if getattr(e,name) in block:setattr(e,name,block[-1].Next)
                for i in block:il.Remove(i)
            native=_items(m,True)
            for index,opcode in NATIVE[hook][1].items():native[index].OpCode=getattr(O,opcode)
        state=next(t for t in module.Types if str(t.FullName)=='GameState')
        state.Methods.Remove(next(m for m in state.Methods if str(m.Name)==RPC))
        module.Types.Remove(next(t for t in module.Types if str(t.FullName)==HELPER))
    if inspect(module)['enabled']!=bool(enabled):raise RuntimeError('Multiplayer patch verification failed')

# Reviewed fixture SHA256 2bd1ca1353c228fbbcc04df2355d9cbc545f29ddd06ec1c10a6dd62d7bfda4d2.
NATIVE = {'Receive': ('6ef2ebbf7d3d36642b5beb739e5cd027664bc1638470fbea99af7887ff0750b6', {}), 'Peek': ('4e0ae3b252ccfd8b6c6a24f10ec6a183908c73488beb6c5f0cd6cca563ad1f9c', {}), 'TryApplyFrame': ('1c5bda74dec0f7b98de4f9547173fd5bc935778562184825d56e8cc3be36807b', {}), 'BeforeStep': ('6e1bf351250f16c9f84bdd9b4ba7abdf42dac30a338c6a1f781d1b9f8feb93ce', {}), 'Pump': ('6f5d27c9e16e5de32bcede242883e0dee07f6afdff8cffa9cbfb9744caa921d2', {}), 'Reset': ('f72cd1ff07b1bea3326baf9e135a0281c5e3dd006500cd61c80fb6c5729ec337', {}), 'TrackSent': ('fc62bf7f5e9f47facbb077fb232980faf51a1a299c34affc01095b9c3afe3d65', {}), 'RecordLookup': ('47251562948a8ae78e08e61e2a47ff99e1ee127c1ff2e9a1090949bd9acb4224', {})}
NATIVE['ContinueFrame']=('6f877fb3809e7eda16df243756735c709cde342436eb8be1c5f9ed8dac5205c2',{})
NATIVE['BeginShutdown']=('f2e426a08f1f204442eb6f25a003d677b4b5e08ba08f19392c637bbf09fc511a',{})

