"""Reversible, in-assembly exact transit and allocation optimization.

The existing v12 arrival runtime supplies the unchanged service settings and
search budget. There is no clock, save-compression or adaptive-pacing hook.
"""
import base64
import hashlib
import json

HELPERS=('CIM2SimulationParallel','CIM2SimulationWindow','CIM2SimulationReach')
PROOF='CIM2_SimulationProof'
SCHEMA=1
BACKUP='CIM2_SimOriginal_'
REVISION=2
RECOVERY='CIM2VehicleRecovery'

def _helper_names(record):
    return HELPERS+((RECOVERY,) if record.get('vehicle_recovery_version')==1 else ())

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

def method_digest(method,include_attributes=True):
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
        rows.append([op,value(None if str(ins.OpCode.OperandType)=='InlineNone' else ins.Operand)])
    return _hash([shape,bool(body.InitLocals),[str(v.VariableType.FullName) for v in body.Variables],rows,
                  [[str(e.HandlerType),at(e.TryStart),at(e.TryEnd),at(e.HandlerStart),at(e.HandlerEnd),at(e.FilterStart),str(e.CatchType)] for e in body.ExceptionHandlers]])

def _field_shape(field):
    return [str(field.FullName),int(field.Attributes),str(field.Constant) if field.HasConstant else None,[str(a.AttributeType.FullName) for a in field.CustomAttributes]]

def _helper_shape(owner):
    return {str(t.FullName):[int(t.Attributes),str(t.BaseType.FullName),[str(i.InterfaceType.FullName) for i in t.Interfaces],
            [_field_shape(f) for f in t.Fields if str(f.Name)!=PROOF],
            {str(m.FullName):method_digest(m) for m in t.Methods}] for t in walk([owner])}

def _template():
    from System import Array,Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from simulation_optimization_blob import BLOB
    stream=MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    return AssemblyDefinition.ReadAssembly(stream),stream

def _proof(module,all_types=None):
    if all_types is None:all_types=list(walk(module.Types))
    for name in HELPERS+(RECOVERY,):
        if sum(str(t.FullName)==name for t in all_types)>1:raise RuntimeError('模拟进程优化组件重复。')
    types={str(t.FullName):t for t in all_types};present=[name in types for name in HELPERS]
    if not any(present):
        if RECOVERY in types or any(str(m.Name).startswith(BACKUP) for t in types.values() for m in t.Methods):raise RuntimeError('模拟进程优化组件不完整。')
        return None
    if not all(present):raise RuntimeError('模拟进程优化组件不完整。')
    records=[f for f in types[HELPERS[0]].Fields if str(f.Name)==PROOF]
    from Mono.Cecil import FieldAttributes
    proof_attrs=int(FieldAttributes.Private|FieldAttributes.Static|FieldAttributes.Literal|FieldAttributes.HasDefault)
    if len(records)!=1 or not records[0].HasConstant or int(records[0].Attributes)!=proof_attrs or str(records[0].FieldType.FullName)!='System.String':raise RuntimeError('模拟进程优化证明缺失。')
    try:record=json.loads(str(records[0].Constant))
    except (ValueError,TypeError):raise RuntimeError('模拟进程优化证明损坏。') from None
    if record.get('schema')!=SCHEMA:raise RuntimeError('模拟进程优化版本不匹配。')
    legacy='revision' not in record and 'vehicle_recovery_version' not in record
    if not legacy and (record.get('revision')!=REVISION or record.get('vehicle_recovery_version')!=1):raise RuntimeError('模拟进程优化版本不匹配。')
    if legacy and RECOVERY in types:raise RuntimeError('模拟进程优化组件不完整。')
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
    template,stream=_template()
    try:
        expected=_types(template.MainModule)
        for name in HELPERS:
            if _helper_shape(types[name])!=_helper_shape(expected[name]):raise RuntimeError('模拟进程优化运行时校验失败：'+name)
    finally:template.Dispose();stream.Dispose()
    names=_helper_names(record)
    if RECOVERY in names:
        from simulation_vehicle_recovery import validate
        validate(module,types,_helper_shape)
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

def inspect_simulation_optimization(module):
    """Validate actual IL and CLR shape, rejecting partial or modified installs."""
    return _validated_state(module) is not None

def requires_upgrade(module):
    validated=_validated_state(module)
    if validated is None:return False
    from simulation_path_liveness import has_liveness_fix
    return validated[0].get('vehicle_recovery_version')!=1 or not has_liveness_fix(module)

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

def _forward(module):
    """Apply the reviewed transformations to a clean, already installed v12 core."""
    from System import Int32
    from Mono.Cecil import MethodDefinition,MethodAttributes,ParameterDefinition,ParameterAttributes,FieldDefinition,FieldAttributes
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O,MethodBody,VariableDefinition
    from simulation_optimization_core import clone_method,optimize
    ts=_types(module);pm=ts['PathManager'];pfa=ts['PathManager/PathFindAction'];layer=ts['PathManager/Layer'];segment=ts['PathManager/Segment'];act=ts['PathManager/Action']
    arrival=ts.get('CIM2ArrivalMargin')
    if arrival is None:raise RuntimeError('启用模拟进程优化前需要安装当前公交运行时。')
    core=_method(pfa,'CIM2_ExecuteArrivalSearch');optimize(module,pfa,core)
    from simulation_path_liveness import repair_max_lines
    repair_max_lines(module,pfa,segment)
    # Two scratch-field sets isolate both kernels; graph topology remains shared.
    idx=FieldDefinition('CIM2_ParallelIndex',FieldAttributes.Assembly,module.TypeSystem.Int32);layer.Fields.Add(idx)
    layer.Fields.Add(FieldDefinition('CIM2_ParallelController',FieldAttributes.Assembly,module.TypeSystem.Object))
    segment.Fields.Add(FieldDefinition('CIM2_PreviousOffset',FieldAttributes.Assembly,module.TypeSystem.Int32))
    segment.Fields.Add(FieldDefinition('CIM2_OffsetSequence',FieldAttributes.Assembly,module.TypeSystem.Int64))
    scratch=['m_tempBufferNext','m_tempPathNext','m_tempLength','m_tempRefValue','m_start','m_end','m_startOffset','m_endOffset']
    fields={str(f.Name):f for f in segment.Fields if str(f.Name) in scratch};slots=[]
    if len(fields)!=8:raise RuntimeError('模拟进程优化搜索字段不匹配。')
    for slot in range(2):
        mapping={}
        for name,f in fields.items():
            new=FieldDefinition(name+'P'+str(slot),FieldAttributes.Assembly,f.FieldType);segment.Fields.Add(new);mapping[name]=new
        slots.append(mapping)
    originals={str(m.Name):m for m in pfa.Methods};needed={core};todo=[core]
    while todo:
        method=todo.pop()
        for ins in method.Body.Instructions:
            if str(ins.OpCode) in ('call','callvirt') and str(ins.Operand.DeclaringType.FullName)==str(pfa.FullName):
                target=originals.get(str(ins.Operand.Name))
                if target is not None and target not in needed:needed.add(target);todo.append(target)
    maps=[]
    for slot in range(2):
        mapping={}
        # Stable order makes output and proof reproducible.
        for old in sorted(needed,key=lambda m:str(m.FullName)):
            new=clone_method(pfa,old,str(old.Name)+'P'+str(slot));new.Attributes=old.Attributes;new.ImplAttributes=old.ImplAttributes;new.HasThis=old.HasThis;new.ExplicitThis=old.ExplicitThis;new.CallingConvention=old.CallingConvention;mapping[old]=new
        for old,new in mapping.items():
            for ins in new.Body.Instructions:
                if str(ins.OpCode) in ('call','callvirt') and ins.Operand in mapping:ins.Operand=mapping[ins.Operand]
        maps.append(mapping)
    publish=MethodDefinition('CIM2_ParallelPublish',MethodAttributes.Assembly|MethodAttributes.Static|MethodAttributes.HideBySig,module.TypeSystem.Void)
    publish.Parameters.Add(ParameterDefinition('action',ParameterAttributes(0),act));publish.Parameters.Add(ParameterDefinition('layer',ParameterAttributes(0),layer));pfa.Methods.Add(publish)
    base_execute=_method(act,'Execute')
    for ins in [I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Call,base_execute),I.Create(O.Ret)]:publish.Body.Instructions.Add(ins)
    tb=ts['Threading.ThreadBase'];stop=MethodDefinition('CIM2_ParallelShouldStop',MethodAttributes.Assembly|MethodAttributes.Static|MethodAttributes.HideBySig,module.TypeSystem.Boolean);layer.Methods.Add(stop)
    has=I.Create(O.Callvirt,_method(tb,'get_ShouldStop'))
    for ins in [I.Create(O.Call,_method(tb,'get_CurrentThread')),I.Create(O.Dup),I.Create(O.Brtrue,has),I.Create(O.Pop),I.Create(O.Ldc_I4_0),I.Create(O.Ret),has,I.Create(O.Ret)]:stop.Body.Instructions.Add(ins)
    oldctor=_method(layer,'.ctor');newctor=clone_method(layer,oldctor,'CIM2_IndexedCtor');newctor.Name='.ctor';newctor.Attributes=oldctor.Attributes;newctor.HasThis=True;newctor.Parameters.Add(ParameterDefinition('index',ParameterAttributes(0),module.TypeSystem.Int32))
    anchor=next(ins for ins in newctor.Body.Instructions if str(ins.OpCode)=='call' and str(getattr(ins.Operand,'Name',''))=='.ctor').Next
    for ins in [I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Stfld,idx)]:newctor.Body.GetILProcessor().InsertBefore(anchor,ins)
    awake=_method(pm,'Awake');allocs=[ins for ins in awake.Body.Instructions if str(ins.OpCode)=='newobj' and ins.Operand==oldctor]
    if len(allocs)!=1:raise RuntimeError('模拟进程优化初始化方法不匹配。')
    awake.Body.GetILProcessor().InsertBefore(allocs[0],I.Create(O.Ldloc_0));allocs[0].Operand=newctor
    thread=_method(layer,'ThreadFunction');serial=clone_method(layer,thread,'CIM2_SerialThreadFunction');serial.Attributes=thread.Attributes;serial.HasThis=True
    board=_method(arrival,'BoardFor');saved=clone_method(arrival,board,'CIM2_SimBoardFor');saved.Attributes=board.Attributes;saved.HasThis=board.HasThis
    window=_method(arrival,'WindowActive');streamed=clone_method(arrival,window,'CIM2_SimWindowStream');streamed.Attributes=window.Attributes;streamed.HasThis=window.HasThis
    # Merge only our own source helpers. Compile-only contracts never enter output.
    template,stream=_template()
    try:
        from simulation_optimization_import import merge_helper
        helpers={name:merge_helper(module,template,name) for name in HELPERS}
    finally:template.Dispose();stream.Dispose()
    parallel={str(m.Name):m for m in helpers[HELPERS[0]].Methods}
    win={str(m.Name):m for m in helpers[HELPERS[1]].Methods}
    reach={str(m.Name):m for m in helpers[HELPERS[2]].Methods}
    for slot,mapping in enumerate(maps):
        for old,new in mapping.items():
            for ins in new.Body.Instructions:
                if str(ins.OpCode) in ('ldfld','stfld') and str(getattr(ins.Operand,'DeclaringType',''))==str(segment.FullName) and str(ins.Operand.Name) in scratch:
                    name=str(ins.Operand.Name)
                    if name=='m_startOffset' and str(ins.OpCode)=='ldfld':ins.OpCode=O.Call;ins.Operand=parallel['StartOffset']
                    else:ins.Operand=slots[slot][name]
                elif str(ins.OpCode)=='ldfld' and str(getattr(ins.Operand,'Name',''))=='m_priorityBuffer':ins.OpCode=O.Call;ins.Operand=parallel['Priority']
            _widen(new)
    def bridge(method,target):
        method.Body=MethodBody(method)
        for p in method.Parameters:method.Body.Instructions.Add(I.Create(O.Ldarg,p))
        method.Body.Instructions.Add(I.Create(O.Call,target));method.Body.Instructions.Add(I.Create(O.Ret));method.Body.MaxStackSize=8
    bridge(_method(arrival,'RunNative'),parallel['Native']);bridge(board,parallel['BoardCached']);bridge(window,win['Evaluate'])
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
    thread.Body=MethodBody(thread);fallback=I.Create(O.Ldarg_0)
    for ins in [I.Create(O.Ldarg_0),I.Create(O.Ldfld,idx),I.Create(O.Ldc_I4_3),I.Create(O.Bne_Un,fallback),I.Create(O.Ldarg_0),I.Create(O.Call,parallel['Run']),I.Create(O.Ret),fallback,I.Create(O.Call,serial),I.Create(O.Ret)]:thread.Body.Instructions.Add(ins)
    add=_method(layer,'AddAction');entry=add.Body.Instructions[0]
    _prefix(add,[I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Call,parallel['TryDeferEnqueue']),I.Create(O.Brfalse,entry),I.Create(O.Ret)])
    entry=base_execute.Body.Instructions[0]
    _prefix(base_execute,[I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Call,parallel['TryDeferReady']),I.Create(O.Brfalse,entry),I.Create(O.Ret)])
    _prefix(_method(layer,'OnDestroy'),[I.Create(O.Ldarg_0),I.Create(O.Call,parallel['Stop'])])
    _prefix(_method(ts['ThreadHelper'],'OnDisable'),[I.Create(O.Call,parallel['StopAll'])])
    _widen(awake);_widen(newctor);_widen(core)
    # One immutable true object replaces repeated boxing in unchanged hash sets.
    boxed=FieldDefinition('CIM2_SimBoxedTrue',FieldAttributes.Private|FieldAttributes.Static|FieldAttributes.InitOnly,module.TypeSystem.Object);arrival.Fields.Add(boxed)
    _prefix(_method(arrival,'.cctor'),[I.Create(O.Ldc_I4_1),I.Create(O.Box,module.TypeSystem.Boolean),I.Create(O.Stsfld,boxed)])
    for method in arrival.Methods:
        if str(method.Name)=='.cctor' or not method.HasBody:continue
        for ins in method.Body.Instructions:
            if str(ins.OpCode)=='box' and str(ins.Operand)=='System.Boolean' and str(ins.Previous.OpCode)=='ldc.i4.1':ins.Previous.OpCode=O.Nop;ins.OpCode=O.Ldsfld;ins.Operand=boxed
    # Pool only at the original detached job.Reach=null lifecycle boundaries.
    reachtype=ts['CIM2ArrivalMargin/Reachability'];reachfield=next(f for f in ts['CIM2ArrivalMargin/TransitJob'].Fields if str(f.Name)=='Reach')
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

def install_simulation_optimization(module):
    from Mono.Cecil import FieldDefinition,FieldAttributes,MethodAttributes
    from simulation_optimization_core import clone_method
    if inspect_simulation_optimization(module):
        if not requires_upgrade(module):return False
        remove_simulation_optimization(module)
    types=_types(module)
    affected={'PathManager','PathManager/Layer','PathManager/Action','PathManager/PathFindAction','ThreadHelper','CIM2ArrivalMargin','GameState'}
    original_methods={m:(method_digest(m) if str(t.FullName) in affected else None) for t in types.values() for m in t.Methods}
    original_bodies={m:method_digest(m,False) for m in original_methods if original_methods[m] is not None}
    method_attrs={m:int(m.Attributes) for m in original_methods}
    original_fields={f:int(f.Attributes) for t in types.values() for f in t.Fields}
    original_types={t:int(t.Attributes) for t in types.values()}
    # Preserve exact CLR bodies before any instruction is transformed.
    snapshots={}
    affected={'PathManager','PathManager/Layer','PathManager/Action','PathManager/PathFindAction','ThreadHelper','CIM2ArrivalMargin','GameState'}
    for n,m in enumerate(original_methods):
        if str(m.DeclaringType.FullName) not in affected or not m.HasBody:continue
        clone=clone_method(m.DeclaringType,m,BACKUP+str(n));clone.Attributes=m.Attributes & ~(MethodAttributes.SpecialName|MethodAttributes.RTSpecialName);clone.ImplAttributes=m.ImplAttributes;clone.HasThis=m.HasThis;clone.ExplicitThis=m.ExplicitThis;clone.CallingConvention=m.CallingConvention;m.DeclaringType.Methods.Remove(clone);snapshots[m]=clone
    _forward(module)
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
    names=HELPERS+(RECOVERY,)
    record=dict(schema=SCHEMA,revision=REVISION,vehicle_recovery_version=1,backups=backups,
                methods={str(m.FullName):final_digest(m) for m in all_methods if not _helper_type(str(m.DeclaringType.FullName),names) and (m not in original_methods or int(m.Attributes)!=method_attrs[m] or (original_methods[m] is not None and final_digest(m)!=original_methods[m]))},
                fields={str(f.FullName):_field_shape(f) for f in all_fields if (f not in original_fields or int(f.Attributes)!=original_fields[f]) and not _helper_type(str(f.DeclaringType.FullName),names)},
                types={str(t.FullName):int(t.Attributes) for t in original_types if int(t.Attributes)!=original_types[t]},
                original_method_attrs={str(m.FullName):attrs for m,attrs in method_attrs.items() if int(m.Attributes)!=attrs or (m in snapshots and final_digest(m)!=original_methods[m])},
                original_fields={str(f.FullName):attrs for f,attrs in original_fields.items() if int(f.Attributes)!=attrs},
                original_types={str(t.FullName):attrs for t,attrs in original_types.items() if int(t.Attributes)!=attrs},
                added_methods=[str(m.FullName) for m in all_methods if m not in original_methods and not _helper_type(str(m.DeclaringType.FullName),names)],
                added_fields=[str(f.FullName) for f in all_fields if f not in original_fields and not _helper_type(str(f.DeclaringType.FullName),names)])
    proof=FieldDefinition(PROOF,FieldAttributes.Private|FieldAttributes.Static|FieldAttributes.Literal|FieldAttributes.HasDefault,module.TypeSystem.String);proof.Constant=json.dumps(record,ensure_ascii=True,separators=(',',':'));all_types[HELPERS[0]].Fields.Add(proof)
    if not inspect_simulation_optimization(module):raise RuntimeError('模拟进程优化安装校验失败。')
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
