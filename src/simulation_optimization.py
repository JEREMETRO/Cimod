"""Reversible, in-assembly exact transit and allocation optimization.

The existing v12 arrival runtime supplies the unchanged service settings and
search budget. There is no clock, save-compression or adaptive-pacing hook.
"""
import base64
import hashlib
import json

HELPERS=('CIM2SimulationParallel','CIM2SimulationWindow','CIM2SimulationReach')
WALK_ONLY='CIM2WalkPreparation'
OWNERS=HELPERS+(WALK_ONLY,)
PROOF='CIM2_SimulationProof'
SCHEMA=1
BACKUP='CIM2_SimOriginal_'
REVISION=13
BEFORE_DEFAULT_WORKERS_REVISION=12
BEFORE_PARTIAL_STATION_REVISION=11
SERIAL_REVISIONS=(3,4)
PARALLEL_REVISION=2
FIRST_ADAPTIVE_REVISION=5
STARTUP_FALLBACK_REVISION=6
BOUNDED_WARMUP_REVISION=7
ISOLATED_LOADING_REVISION=8
INCREMENTAL_WALK_REVISION=9
BEFORE_BOUNDED_STATION_REVISION=10
EXACT_HELPERS=HELPERS[1:]
RECOVERY='CIM2VehicleRecovery'
RECOVERY_VERSION=2
SERIAL_V4_HELPER_SHAPES={
    'CIM2SimulationWindow':'40da027d3004b15b663813b40987f47fd71964bbdbb6331d21a8b7719fc3214d',
    'CIM2SimulationReach':'6c606194bd51c27e7c1b8639a8a69d3a7fb0ee02c11b03a2d2f89587667e716b',
}
# Exact normalized helper shapes from c775fa7, before the startup fallback.
PARALLEL_V5_HELPER_SHAPES={
    **SERIAL_V4_HELPER_SHAPES,
    'CIM2SimulationParallel':'adec7378d80424883b6d50ab29011e212578be929ec9aca65eeca80daaaa7bd7',
}
PARALLEL_V6_HELPER_SHAPES={
    **SERIAL_V4_HELPER_SHAPES,
    'CIM2SimulationParallel':'308c1c9ab804382781b4b83892f16326c93905eedb457251e8f6600e576703c9',
}

def _helper_names(record):
    if record.get('walk_only') is True:
        return (WALK_ONLY,)
    if record.get('revision') in SERIAL_REVISIONS:
        return EXACT_HELPERS
    return HELPERS+((RECOVERY,) if record.get('vehicle_recovery_version') in (1,RECOVERY_VERSION) else ())

def _helper_type(name,names):
    return any(name==n or name.startswith(n+'/') for n in names)

def _references_helpers(value,names,seen=None):
    """Include signatures, arrays/generics and direct type operands in teardown."""
    if value is None:return False
    full=str(getattr(value,'FullName',''))
    if not any(n in full for n in names):return False
    if seen is None:seen=set()
    identity=(type(value).__name__,str(getattr(value,'FullName',value)))
    if identity in seen:return False
    seen.add(identity)
    if _helper_type(str(getattr(value,'FullName','')),names):return True
    for attr in ('DeclaringType','ElementType','FieldType','ReturnType','ParameterType','VariableType'):
        child=getattr(value,attr,None)
        if child is not None and _references_helpers(child,names,seen):return True
    for attr in ('GenericArguments','Parameters'):
        for child in getattr(value,attr,()):
            if _references_helpers(child,names,seen):return True
    return False

def walk(types):
    for owner in types:
        yield owner
        yield from walk(owner.NestedTypes)

def _types(module):return {str(t.FullName):t for t in walk(module.Types)}

def _method(owner,name):
    items=[m for m in owner.Methods if str(m.Name)==name]
    if len(items)!=1:raise RuntimeError('模拟进程优化方法不匹配：'+str(owner.FullName)+'::'+name)
    return items[0]

def _hash(value):return hashlib.sha256(json.dumps(value,ensure_ascii=True,separators=(',',':'),sort_keys=True).encode()).hexdigest()

def method_digest(method,include_attributes=True,*,normalized_literals=()):
    from System import Array
    from Mono.Cecil.Cil import Instruction,VariableDefinition
    from Mono.Cecil import ParameterDefinition
    shape=[int(method.Attributes) if include_attributes else 0,int(method.ImplAttributes),bool(method.HasThis),bool(method.ExplicitThis),str(method.CallingConvention),
           str(method.ReturnType.FullName),[str(p.ParameterType.FullName) for p in method.Parameters],bool(method.HasGenericParameters)]
    if not method.HasBody:return _hash(shape)
    body=method.Body;items=list(body.Instructions)
    positions={item:index for index,item in enumerate(items)}
    def at(item):return positions[item] if item is not None else None
    def value(o):
        if isinstance(o,Instruction):return ['target',at(o)]
        if isinstance(o,Array[Instruction]):return [value(i) for i in o]
        if isinstance(o,VariableDefinition):return ['local',int(o.Index)]
        if isinstance(o,ParameterDefinition):return ['parameter',int(o.Index)]
        return str(o)
    rows=[]
    for ins in items:
        op=str(ins.OpCode)
        if str(ins.OpCode.OperandType)=='ShortInlineBrTarget':op=op[:-2]
        rows.append([op,'option' if ins in normalized_literals else value(None if str(ins.OpCode.OperandType)=='InlineNone' else ins.Operand)])
    return _hash([shape,bool(body.InitLocals),[str(v.VariableType.FullName) for v in body.Variables],rows,
                  [[str(e.HandlerType),at(e.TryStart),at(e.TryEnd),at(e.HandlerStart),at(e.HandlerEnd),at(e.FilterStart),str(e.CatchType)] for e in body.ExceptionHandlers]])

def _field_shape(field):
    return [str(field.FullName),int(field.Attributes),str(field.Constant) if field.HasConstant else None,[str(a.AttributeType.FullName) for a in field.CustomAttributes]]

def _helper_shape(owner):
    return {str(t.FullName):[int(t.Attributes),(str(t.BaseType.FullName) if t.BaseType is not None else None),[str(i.InterfaceType.FullName) for i in t.Interfaces],
            [_field_shape(f) for f in t.Fields if str(f.Name)!=PROOF],
            {str(m.FullName):method_digest(m) for m in t.Methods}] for t in walk([owner])}

def _template(legacy=False):
    from System import Array,Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    if legacy:
        from simulation_optimization_previous import BLOB
    else:
        from simulation_optimization_blob import BLOB
    stream=MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    return AssemblyDefinition.ReadAssembly(stream),stream

def _proof(module,all_types=None):
    if all_types is None:all_types=list(walk(module.Types))
    for name in OWNERS+(RECOVERY,):
        if sum(str(t.FullName)==name for t in all_types)>1:raise RuntimeError('模拟进程优化组件重复。')
    types={str(t.FullName):t for t in all_types};present=[name in types for name in HELPERS]
    walk_only=WALK_ONLY in types
    if not any(present) and not walk_only:
        if RECOVERY in types or any(str(m.Name).startswith(BACKUP) for t in types.values() for m in t.Methods):raise RuntimeError('模拟进程优化组件不完整。')
        return None
    owner=types[WALK_ONLY] if walk_only else types[HELPERS[0]] if present[0] else types.get(EXACT_HELPERS[0])
    if owner is None:raise RuntimeError('模拟进程优化组件不完整。')
    records=[f for f in owner.Fields if str(f.Name)==PROOF]
    from Mono.Cecil import FieldAttributes
    proof_attrs=int(FieldAttributes.Private|FieldAttributes.Static|FieldAttributes.Literal|FieldAttributes.HasDefault)
    if len(records)!=1 or not records[0].HasConstant or int(records[0].Attributes)!=proof_attrs or str(records[0].FieldType.FullName)!='System.String':raise RuntimeError('模拟进程优化证明缺失。')
    try:record=json.loads(str(records[0].Constant))
    except (ValueError,TypeError):raise RuntimeError('模拟进程优化证明损坏。') from None
    if not isinstance(record,dict) or type(record.get('schema')) is not int or record['schema']!=SCHEMA:raise RuntimeError('模拟进程优化版本不匹配。')
    revision=record.get('revision')
    recovery=record.get('vehicle_recovery_version')
    if walk_only:
        if (record.get('walk_only') is not True or type(revision) is not int or revision not in (BEFORE_DEFAULT_WORKERS_REVISION,REVISION) or
                'vehicle_recovery_version' in record or owner.Methods.Count or owner.NestedTypes.Count or
                owner.Fields.Count!=1 or owner.Interfaces.Count or not owner.IsSealed or not owner.IsAbstract or
                owner.BaseType is None or str(owner.BaseType.FullName)!='System.Object'):
            raise RuntimeError('步行接驳准备组件不完整。')
    elif 'walk_only' in record or not ((type(revision) is int and revision in SERIAL_REVISIONS and 'vehicle_recovery_version' not in record) or
            (type(revision) is int and type(recovery) is int and
             (revision,recovery) in ((PARALLEL_REVISION,1),(FIRST_ADAPTIVE_REVISION,2),
                                     (STARTUP_FALLBACK_REVISION,2),(BOUNDED_WARMUP_REVISION,2),(ISOLATED_LOADING_REVISION,2),
                                     (INCREMENTAL_WALK_REVISION,2),(BEFORE_BOUNDED_STATION_REVISION,2),
                                     (BEFORE_PARTIAL_STATION_REVISION,2),(BEFORE_DEFAULT_WORKERS_REVISION,2),(REVISION,RECOVERY_VERSION))) or
            ('revision' not in record and 'vehicle_recovery_version' not in record)):
        raise RuntimeError('模拟进程优化版本不匹配。')
    if set(_helper_names(record))!={name for name in OWNERS+(RECOVERY,) if name in types}:
        raise RuntimeError('模拟进程优化组件不完整。')
    for helper in walk([types[name] for name in _helper_names(record)]):
        if helper!=owner and any(str(f.Name)==PROOF for f in helper.Fields):
            raise RuntimeError('模拟进程优化证明重复。')
    return record

def _validated_state(module):
    """Validate once and retain only operation-local member lookups."""
    all_types=list(walk(module.Types));record=_proof(module,all_types)
    if record is None:return None
    types={str(t.FullName):t for t in all_types}
    methods={str(m.FullName):m for t in types.values() for m in t.Methods}
    fields={str(f.FullName):f for t in types.values() for f in t.Fields}
    for name,digest in record['methods'].items():
        if name not in methods or method_digest(methods[name])!=digest:raise RuntimeError('模拟进程优化方法校验失败：'+name)
    for name,shape in record['fields'].items():
        if name not in fields or _field_shape(fields[name])!=shape:raise RuntimeError('模拟进程优化字段校验失败：'+name)
    for original,backup in record['backups']:
        if original not in methods or backup not in methods:raise RuntimeError('模拟进程优化恢复方法缺失。')
    for name,attrs in record['types'].items():
        if name not in types or int(types[name].Attributes)!=attrs:raise RuntimeError('模拟进程优化类型校验失败：'+name)
    names=_helper_names(record)
    frozen_shapes={4:SERIAL_V4_HELPER_SHAPES,FIRST_ADAPTIVE_REVISION:PARALLEL_V5_HELPER_SHAPES,
                   STARTUP_FALLBACK_REVISION:PARALLEL_V6_HELPER_SHAPES,
                   BOUNDED_WARMUP_REVISION:PARALLEL_V6_HELPER_SHAPES,
                   ISOLATED_LOADING_REVISION:PARALLEL_V6_HELPER_SHAPES,
                   INCREMENTAL_WALK_REVISION:PARALLEL_V6_HELPER_SHAPES,
                   BEFORE_BOUNDED_STATION_REVISION:PARALLEL_V6_HELPER_SHAPES,
                   BEFORE_PARTIAL_STATION_REVISION:PARALLEL_V6_HELPER_SHAPES,
                   BEFORE_DEFAULT_WORKERS_REVISION:PARALLEL_V6_HELPER_SHAPES}
    frozen=frozen_shapes.get(record.get('revision'))
    if WALK_ONLY in names:
        from loading_walk_native import loading_calls
        if loading_calls(module)!=get_loading_sites():
            raise RuntimeError('步行准备入口不完整。')
    elif frozen is not None:
        for name,shape in frozen.items():
            if _hash(_helper_shape(types[name]))!=shape:
                raise RuntimeError('模拟进程优化运行时校验失败：'+name)
    else:
        template,stream=_template(record.get('revision')!=REVISION)
        try:
            expected=_types(template.MainModule)
            for name in (name for name in names if name!=RECOVERY):
                if _helper_shape(types[name])!=_helper_shape(expected[name]):raise RuntimeError('模拟进程优化运行时校验失败：'+name)
        finally:template.Dispose();stream.Dispose()
    if RECOVERY in names:
        from simulation_vehicle_recovery import validate
        validate(module,types,_helper_shape,record['vehicle_recovery_version'])
    # No unknown callers may retain a reference when this component is removed.
    allowed=set(record['methods'])
    from managed_inspection import candidate_methods
    candidates=set(candidate_methods(module,*names))
    for t in types.values():
        if _helper_type(str(t.FullName),names):continue
        if _references_helpers(t.BaseType,names) or any(_references_helpers(i.InterfaceType,names) for i in t.Interfaces):
            raise RuntimeError('模拟进程优化发现未知引用。')
        for field in t.Fields:
            if str(field.FullName) not in record['fields'] and _references_helpers(field.FieldType,names):
                raise RuntimeError('模拟进程优化发现未知引用。')
        for m in t.Methods:
            if m not in candidates:continue
            if str(m.FullName) in allowed:continue
            if _references_helpers(m,names):raise RuntimeError('模拟进程优化发现未知引用。')
            if not m.HasBody:continue
            if (any(_references_helpers(i.Operand,names) for i in m.Body.Instructions)
                    or any(_references_helpers(v.VariableType,names) for v in m.Body.Variables)
                    or any(_references_helpers(e.CatchType,names) for e in m.Body.ExceptionHandlers)):
                raise RuntimeError('模拟进程优化发现未知引用。')
    return record,types,methods,fields

def get_loading_sites():
    return (['ObserveWalkLoading','AdvanceBeforeGameStart'],
            ['KeepWalkLoadingScreen','ShowWalkLoadingProgress'],[])


def inspect_simulation_optimization(module):
    """Validate both reversible layers, reporting only the user's simulation switch."""
    state=_validated_state(module)
    return state is not None and not state[0].get('walk_only',False)

def requires_upgrade(module):
    validated=_validated_state(module)
    if validated is None:return False
    return validated[0].get('revision')!=REVISION

def _widen(method):
    from Mono.Cecil.Cil import OpCodes as O
    names=['Br_S','Brfalse_S','Brtrue_S','Beq_S','Bne_Un_S','Bge_S','Bge_Un_S','Bgt_S','Bgt_Un_S','Ble_S','Ble_Un_S','Blt_S','Blt_Un_S','Leave_S']
    shorts={str(getattr(O,n)):getattr(O,n[:-2]) for n in names}
    for ins in method.Body.Instructions:
        if str(ins.OpCode) in shorts:ins.OpCode=shorts[str(ins.OpCode)]

def _prefix(method,instructions):
    entry=method.Body.Instructions[0];il=method.Body.GetILProcessor()
    for ins in instructions:il.InsertBefore(entry,ins)
    method.Body.MaxStackSize=max(8,method.Body.MaxStackSize)
    _widen(method)

def _parallel_layer_contracts(module,types):
    from Mono.Cecil import MethodDefinition,MethodAttributes,FieldDefinition,FieldAttributes
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    layer=types['PathManager/Layer']
    index=FieldDefinition('CIM2_ParallelIndex',FieldAttributes.Assembly,module.TypeSystem.Int32)
    layer.Fields.Add(index)
    layer.Fields.Add(FieldDefinition('CIM2_ParallelController',FieldAttributes.Assembly,module.TypeSystem.Object))
    flags=MethodAttributes.Assembly|MethodAttributes.Static|MethodAttributes.HideBySig
    stop=MethodDefinition('CIM2_ParallelShouldStop',flags,module.TypeSystem.Boolean);layer.Methods.Add(stop)
    thread=types['Threading.ThreadBase']
    has=I.Create(O.Callvirt,_method(thread,'get_ShouldStop'))
    for ins in [I.Create(O.Call,_method(thread,'get_CurrentThread')),I.Create(O.Dup),
                I.Create(O.Brtrue,has),I.Create(O.Pop),I.Create(O.Ldc_I4_0),I.Create(O.Ret),
                has,I.Create(O.Ret)]:
        stop.Body.Instructions.Add(ins)
    return index,_install_multiplayer_gate(module,types)


def _install_multiplayer_gate(module,types):
    from Mono.Cecil import MethodDefinition,MethodAttributes,FieldAttributes
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    layer=types['PathManager/Layer']
    if any(str(m.Name)=='CIM2_ParallelMultiplayer' for m in layer.Methods):
        raise RuntimeError('步行接驳联网状态入口重复。')
    flags=MethodAttributes.Assembly|MethodAttributes.Static|MethodAttributes.HideBySig
    field=next(f for f in types['SessionData'].Fields if str(f.Name)=='m_multiPlayer')
    if not field.IsStatic or str(field.FieldType.FullName)!='System.Boolean':
        raise RuntimeError('模拟进程优化联网模式字段不匹配。')
    if not field.IsPublic and not field.IsAssembly:
        field.Attributes=(field.Attributes & ~FieldAttributes.FieldAccessMask)|FieldAttributes.Assembly
    multiplayer=MethodDefinition('CIM2_ParallelMultiplayer',flags,module.TypeSystem.Boolean)
    layer.Methods.Add(multiplayer)
    multiplayer.Body.Instructions.Add(I.Create(O.Volatile))
    multiplayer.Body.Instructions.Add(I.Create(O.Ldsfld,field))
    multiplayer.Body.Instructions.Add(I.Create(O.Ret))
    return multiplayer

def _connect_parallel_layer(module,types,parallel,index,multiplayer):
    from Mono.Cecil import ParameterDefinition,ParameterAttributes
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O,MethodBody
    from simulation_optimization_core import clone_method
    layer=types['PathManager/Layer'];arrival=types['CIM2ArrivalMargin']
    native_ctor=_method(layer,'.ctor')
    indexed=clone_method(layer,native_ctor,'CIM2_IndexedCtor')
    indexed.Name='.ctor';indexed.Attributes=native_ctor.Attributes;indexed.HasThis=True
    indexed.Parameters.Add(ParameterDefinition('index',ParameterAttributes(0),module.TypeSystem.Int32))
    object_ctor=[i for i in indexed.Body.Instructions if str(i.OpCode)=='call' and
                 str(i.Operand.FullName)=='System.Void System.Object::.ctor()']
    if len(object_ctor)!=1:raise RuntimeError('模拟进程优化初始化方法不匹配。')
    anchor=object_ctor[0].Next
    for ins in [I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Stfld,index)]:
        indexed.Body.GetILProcessor().InsertBefore(anchor,ins)
    awake=_method(types['PathManager'],'Awake')
    sites=[i for i in awake.Body.Instructions if str(i.OpCode)=='newobj' and i.Operand==native_ctor]
    if len(sites)!=1 or str(sites[0].Previous.OpCode)!='ldloc.0':
        raise RuntimeError('模拟进程优化初始化方法不匹配。')
    awake.Body.GetILProcessor().InsertBefore(sites[0],I.Create(O.Ldloc_0));sites[0].Operand=indexed
    _widen(awake);_widen(indexed)
    # Branching to the first instruction retains the original EH boundaries.
    thread=_method(layer,'ThreadFunction');original=thread.Body.Instructions[0]
    _prefix(thread,[I.Create(O.Ldarg_0),I.Create(O.Ldfld,index),I.Create(O.Ldc_I4_3),
                    I.Create(O.Bne_Un,original),I.Create(O.Call,parallel['Enabled']),I.Create(O.Brfalse,original),
                    I.Create(O.Call,multiplayer),I.Create(O.Brtrue,original),
                    I.Create(O.Ldarg_0),I.Create(O.Call,parallel['TryRun']),I.Create(O.Brfalse,original),I.Create(O.Ret)])
    _prefix(_method(layer,'OnDestroy'),[I.Create(O.Ldarg_0),I.Create(O.Call,parallel['Stop'])])
    _prefix(_method(types['ThreadHelper'],'OnDisable'),[I.Create(O.Call,parallel['StopAll'])])
    from System import Int32
    burst=_method(arrival,'TimedBatchLimit')
    burst.Body=MethodBody(burst)
    single=I.Create(O.Ldc_I4_1)
    burst.Body.Instructions.Add(I.Create(O.Call,multiplayer))
    burst.Body.Instructions.Add(I.Create(O.Brtrue,single))
    burst.Body.Instructions.Add(I.Create(O.Ldc_I4, Int32(64)))
    burst.Body.Instructions.Add(I.Create(O.Ret))
    burst.Body.Instructions.Add(single)
    burst.Body.Instructions.Add(I.Create(O.Ret))
    queue=_method(arrival,'QueueTimedSlice')
    queue.Body=MethodBody(queue)
    for ins in [I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Call,parallel['TrySchedule']),I.Create(O.Ret)]:
        queue.Body.Instructions.Add(ins)

def _forward(module):
    """Apply exact serial transforms and connect the bounded timed-slice scheduler."""
    from Mono.Cecil import MethodDefinition,MethodAttributes,FieldDefinition,FieldAttributes
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O,MethodBody,VariableDefinition
    from simulation_optimization_core import clone_method,optimize
    types=_types(module)
    arrival=types.get('CIM2ArrivalMargin')
    if arrival is None:raise RuntimeError('启用模拟进程优化前需要安装当前公交运行时。')
    core=_method(types['PathManager/PathFindAction'],'CIM2_ExecuteArrivalSearch')
    optimize(module,core.DeclaringType,core)
    _widen(core)
    window=_method(arrival,'WindowActive')
    streamed=clone_method(arrival,window,'CIM2_SimWindowStream')
    streamed.Attributes=window.Attributes
    streamed.HasThis=window.HasThis
    index,multiplayer=_parallel_layer_contracts(module,types)
    template,stream=_template()
    try:
        from simulation_optimization_import import merge_helper
        helpers={name:merge_helper(module,template,name) for name in HELPERS}
    finally:
        template.Dispose()
        stream.Dispose()
    _connect_parallel_layer(module,types,{str(m.Name):m for m in helpers[HELPERS[0]].Methods},index,multiplayer)
    win={str(m.Name):m for m in helpers[EXACT_HELPERS[0]].Methods}
    reach={str(m.Name):m for m in helpers[EXACT_HELPERS[1]].Methods}
    board=_method(arrival,'BoardFor')
    board.Body=MethodBody(board)
    for parameter in board.Parameters:
        board.Body.Instructions.Add(I.Create(O.Ldarg,parameter))
    board.Body.Instructions.Add(I.Create(O.Call,win['BoardCached']))
    board.Body.Instructions.Add(I.Create(O.Ret))
    board.Body.MaxStackSize=8
    window.Body=MethodBody(window)
    for parameter in window.Parameters:
        window.Body.Instructions.Add(I.Create(O.Ldarg,parameter))
    window.Body.Instructions.Add(I.Create(O.Call,win['Evaluate']))
    window.Body.Instructions.Add(I.Create(O.Ret))
    window.Body.MaxStackSize=8
    local=streamed.Body.Variables[1]
    if str(local.VariableType.FullName)!='System.Collections.ArrayList':raise RuntimeError('模拟进程优化窗口局部变量不匹配。')
    local.VariableType=next(t for t in helpers[HELPERS[1]].NestedTypes if str(t.Name)=='View');rewrites=[]
    for ins in list(streamed.Body.Instructions):
        if str(ins.OpCode)=='call' and str(getattr(ins.Operand,'Name',''))=='Departures':ins.Operand=win['Open'];rewrites.append('open')
        elif str(ins.OpCode)=='callvirt' and str(ins.Operand.DeclaringType)=='System.Collections.ArrayList':
            name=str(ins.Operand.Name)
            if name not in ('get_Count','get_Item'):raise RuntimeError('模拟进程优化窗口调用不匹配。')
            address=ins.Previous if name=='get_Count' else ins.Previous.Previous
            if str(address.OpCode)!='ldloc.1':raise RuntimeError('模拟进程优化窗口加载不匹配。')
            address.OpCode=O.Ldloca;address.Operand=local;ins.OpCode=O.Call;ins.Operand=win['Count' if name=='get_Count' else 'At'];rewrites.append(name)
            if name=='get_Item':
                if str(ins.Next.OpCode)!='unbox.any':raise RuntimeError('模拟进程优化窗口装箱不匹配。')
                ins.Next.OpCode=O.Nop;ins.Next.Operand=None
    if sorted(rewrites)!=sorted(['open','get_Item']+['get_Count']*4):raise RuntimeError('模拟进程优化窗口重写数量不匹配。')
    _widen(streamed)
    # One immutable true object replaces repeated boxing in unchanged hash sets.
    boxed=FieldDefinition('CIM2_SimBoxedTrue',FieldAttributes.Private|FieldAttributes.Static|FieldAttributes.InitOnly,module.TypeSystem.Object);arrival.Fields.Add(boxed)
    _prefix(_method(arrival,'.cctor'),[I.Create(O.Ldc_I4_1),I.Create(O.Box,module.TypeSystem.Boolean),I.Create(O.Stsfld,boxed)])
    for method in arrival.Methods:
        if str(method.Name)=='.cctor' or not method.HasBody:continue
        for ins in method.Body.Instructions:
            if str(ins.OpCode)=='box' and str(ins.Operand)=='System.Boolean' and str(ins.Previous.OpCode)=='ldc.i4.1':ins.Previous.OpCode=O.Nop;ins.OpCode=O.Ldsfld;ins.Operand=boxed
    # Pool only at the original detached job.Reach=null lifecycle boundaries.
    reachtype=types['CIM2ArrivalMargin/Reachability'];reachfield=next(f for f in types['CIM2ArrivalMargin/TransitJob'].Fields if str(f.Name)=='Reach')
    rent=MethodDefinition('CIM2_SimRentReach',MethodAttributes.Private|MethodAttributes.Static|MethodAttributes.HideBySig,reachtype);arrival.Methods.Add(rent)
    cast=I.Create(O.Castclass,reachtype)
    for ins in [I.Create(O.Call,reach['Take']),I.Create(O.Dup),I.Create(O.Brtrue,cast),I.Create(O.Pop),I.Create(O.Newobj,_method(reachtype,'.ctor')),I.Create(O.Ret),cast,I.Create(O.Ret)]:rent.Body.Instructions.Add(ins)
    alloc=next(ins for ins in _method(arrival,'StartReach').Body.Instructions if str(ins.OpCode)=='newobj' and str(ins.Operand.DeclaringType.FullName)==str(reachtype.FullName));alloc.OpCode=O.Call;alloc.Operand=rent
    sites=[]
    for method in arrival.Methods:
        if not method.HasBody:continue
        changed=False;il=method.Body.GetILProcessor();previous=VariableDefinition(reachtype)
        for ins in list(method.Body.Instructions):
            if str(ins.OpCode)=='stfld' and ins.Operand==reachfield and str(ins.Previous.OpCode)=='ldnull':
                if any(other.Operand==ins for other in method.Body.Instructions):continue
                anchor=ins.Previous;first=I.Create(O.Dup)
                for other in method.Body.Instructions:
                    if other.Operand==anchor:other.Operand=first
                if not changed:method.Body.Variables.Add(previous);method.Body.InitLocals=True
                for new in [first,I.Create(O.Ldfld,reachfield),I.Create(O.Stloc,previous)]:il.InsertBefore(anchor,new)
                load=I.Create(O.Ldloc,previous);il.InsertAfter(ins,load);il.InsertAfter(load,I.Create(O.Call,reach['Return']));changed=True;sites.append(str(method.Name))
        if changed:method.Body.MaxStackSize=max(8,method.Body.MaxStackSize);_widen(method)
    if sorted(sites)!=['Complete','ResetSearch','TryBatch']:raise RuntimeError('模拟进程优化可达性释放位置不匹配。')

def install_walk_preparation(module):
    """Install only the common walk dependencies for an enabled actual-distance router."""
    from arrival_patch import routing_optimization_state
    if routing_optimization_state(module) is not True:
        return False
    return _install(module,walk_only=True)


def install_simulation_optimization(module):
    return _install(module,walk_only=False)


def _install(module,*,walk_only):
    from Mono.Cecil import FieldDefinition,FieldAttributes,MethodAttributes,TypeDefinition,TypeAttributes
    from simulation_optimization_core import clone_method
    state=_validated_state(module)
    if state is not None:
        installed=state[0]
        if installed.get('revision')==REVISION and installed.get('walk_only',False)==walk_only:
            return False
        remove_simulation_optimization(module)
    # A simulation-only save can start with the released shared routing layer.
    # Refresh the verified shared component before recording reversible edits.
    if module.GetType('CIM2ArrivalMargin') is not None:
        from arrival_patch import routing_runtime_version,refresh_routing_runtime
        if routing_runtime_version(module)!='current':
            refresh_routing_runtime(module)
            if routing_runtime_version(module)!='current':
                raise RuntimeError('加载模拟进程优化前，公交算路组件未完成升级。')
    from simulation_path_liveness import migrate_shared_guard
    migrate_shared_guard(module)
    types=_types(module)
    affected={'PathManager','PathManager/Layer','PathManager/Action','PathManager/PathFindAction',
              'ThreadHelper','CIM2ArrivalMargin','GameState','LoadingBar','RoadData','StopData',
              'LineData','TransportManager','SessionData'}
    original_methods={m:(method_digest(m) if str(t.FullName) in affected else None) for t in types.values() for m in t.Methods}
    original_bodies={m:method_digest(m,False) for m in original_methods if original_methods[m] is not None}
    method_attrs={m:int(m.Attributes) for m in original_methods}
    original_fields={f:int(f.Attributes) for t in types.values() for f in t.Fields}
    original_types={t:int(t.Attributes) for t in types.values()}
    # Preserve exact CLR bodies before any instruction is transformed.
    snapshots={}
    for n,m in enumerate(original_methods):
        if str(m.DeclaringType.FullName) not in affected or not m.HasBody:continue
        clone=clone_method(m.DeclaringType,m,BACKUP+str(n));clone.Attributes=m.Attributes & ~(MethodAttributes.SpecialName|MethodAttributes.RTSpecialName);clone.ImplAttributes=m.ImplAttributes;clone.HasThis=m.HasThis;clone.ExplicitThis=m.ExplicitThis;clone.CallingConvention=m.CallingConvention;m.DeclaringType.Methods.Remove(clone);snapshots[m]=clone
    from loading_walk_native import install as install_loading_walk_contract
    install_loading_walk_contract(module)
    from walk_timing_patch import fence_walk_writers
    fence_walk_writers(module)
    if walk_only:
        _install_multiplayer_gate(module,types)
        marker=TypeDefinition('',WALK_ONLY,TypeAttributes.Abstract|TypeAttributes.Sealed,module.TypeSystem.Object)
        module.Types.Add(marker)
    else:
        _forward(module)
    from walk_warmup_patch import install as install_walk_warmup
    install_walk_warmup(module)
    if not walk_only:
        from simulation_vehicle_recovery import install as install_recovery
        install_recovery(module)
    # No method bodies change after this point. Reuse digests within this one
    # install while selecting backups and assembling its proof; the final
    # independent inspection below still recomputes and validates every digest.
    final_digests={}
    def final_digest(method):
        if method not in final_digests:final_digests[method]=method_digest(method)
        return final_digests[method]
    backups=[]
    for old,clone in snapshots.items():
        if method_digest(old,False)!=original_bodies[old]:old.DeclaringType.Methods.Add(clone);backups.append([str(old.FullName),str(clone.FullName)])
    all_types=_types(module);all_methods=[m for t in all_types.values() for m in t.Methods];all_fields=[f for t in all_types.values() for f in t.Fields]
    names=(WALK_ONLY,) if walk_only else HELPERS+(RECOVERY,)
    record=dict(schema=SCHEMA,revision=REVISION,backups=backups,
                methods={str(m.FullName):final_digest(m) for m in all_methods if not _helper_type(str(m.DeclaringType.FullName),names) and (m not in original_methods or int(m.Attributes)!=method_attrs[m] or (original_methods[m] is not None and final_digest(m)!=original_methods[m]))},
                fields={str(f.FullName):_field_shape(f) for f in all_fields if (f not in original_fields or int(f.Attributes)!=original_fields[f]) and not _helper_type(str(f.DeclaringType.FullName),names)},
                types={str(t.FullName):int(t.Attributes) for t in original_types if int(t.Attributes)!=original_types[t]},
                original_method_attrs={str(m.FullName):attrs for m,attrs in method_attrs.items() if int(m.Attributes)!=attrs or (m in snapshots and final_digest(m)!=original_methods[m])},
                original_fields={str(f.FullName):attrs for f,attrs in original_fields.items() if int(f.Attributes)!=attrs},
                original_types={str(t.FullName):attrs for t,attrs in original_types.items() if int(t.Attributes)!=attrs},
                added_methods=[str(m.FullName) for m in all_methods if m not in original_methods and not _helper_type(str(m.DeclaringType.FullName),names)],
                added_fields=[str(f.FullName) for f in all_fields if f not in original_fields and not _helper_type(str(f.DeclaringType.FullName),names)])
    if walk_only:
        record['walk_only']=True
    else:
        record['vehicle_recovery_version']=RECOVERY_VERSION
    proof=FieldDefinition(PROOF,FieldAttributes.Private|FieldAttributes.Static|FieldAttributes.Literal|FieldAttributes.HasDefault,module.TypeSystem.String);proof.Constant=json.dumps(record,ensure_ascii=True,separators=(',',':'));all_types[names[0]].Fields.Add(proof)
    if _validated_state(module) is None:raise RuntimeError('模拟进程优化安装校验失败。')
    return True

def remove_simulation_optimization(module):
    from Mono.Cecil import FieldAttributes,MethodAttributes,TypeAttributes
    from simulation_optimization_core import clone_method
    validated=_validated_state(module)
    if validated is None:return False
    record,types,methods,fields=validated
    for original,backup in record['backups']:
        old=methods[original];saved=methods[backup];restored=clone_method(old.DeclaringType,saved,'CIM2_SimRestore');restored.Attributes=saved.Attributes;restored.HasThis=saved.HasThis;restored.ExplicitThis=saved.ExplicitThis;restored.CallingConvention=saved.CallingConvention;old.Body=restored.Body;old.DeclaringType.Methods.Remove(restored)
        # ParameterDefinition operands must belong to the surviving method.
        from Mono.Cecil import ParameterDefinition
        for ins in old.Body.Instructions:
            if isinstance(ins.Operand,ParameterDefinition):ins.Operand=old.Parameters[ins.Operand.Index]
        old.Attributes=saved.Attributes;old.ImplAttributes=saved.ImplAttributes;old.HasThis=saved.HasThis;old.ExplicitThis=saved.ExplicitThis;old.CallingConvention=saved.CallingConvention
    for name in record['added_methods']:
        method=methods[name];method.DeclaringType.Methods.Remove(method)
    for name,attrs in record['original_method_attrs'].items():methods[name].Attributes=MethodAttributes(attrs)
    for name in record['added_fields']:
        field=fields[name];field.DeclaringType.Fields.Remove(field)
    for name,attrs in record['original_fields'].items():fields[name].Attributes=FieldAttributes(attrs)
    for name,attrs in record['original_types'].items():types[name].Attributes=TypeAttributes(attrs)
    for name in _helper_names(record):module.Types.Remove(types[name])
    if inspect_simulation_optimization(module):raise RuntimeError('模拟进程优化卸载校验失败。')
    return True

inspect=inspect_simulation_optimization
install=install_simulation_optimization
remove=remove_simulation_optimization
