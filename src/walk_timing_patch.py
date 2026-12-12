"""Native contracts for the directed pedestrian-distance helper."""

def ensure_access_contract(module):
    """Validate before reusing the per-request endpoint-preparation attachment."""
    from Mono.Cecil import FieldDefinition, FieldAttributes
    action = module.GetType('PathManager/PathFindAction')
    fields = [f for f in action.Fields if f.Name == 'CIM2_AccessWalk']
    if not fields:
        action.Fields.Add(FieldDefinition('CIM2_AccessWalk', FieldAttributes.Public, module.TypeSystem.Object))
    validate_access_contract(module)


def validate_access_contract(module):
    """Read-only check: a current runtime must not repair a missing or altered field."""
    from Mono.Cecil import FieldAttributes
    fields = [f for f in module.GetType('PathManager/PathFindAction').Fields if f.Name == 'CIM2_AccessWalk']
    if (len(fields) != 1 or str(fields[0].FieldType.FullName) != 'System.Object'
            or fields[0].Attributes != FieldAttributes.Public):
        raise RuntimeError('首末接驳请求字段与已安装组件冲突')

_SEGMENT_INDEX_GETTER = 'CIM2_GetWalkSegmentIndex'


def _walk_segment_index_field(character):
    fields = [f for f in character.Fields if f.Name == 'm_segmentIndex']
    if len(fields) != 1 or fields[0].IsStatic or fields[0].FieldType.FullName != 'System.Int32':
        raise RuntimeError('原生步行路段索引字段异常')
    return fields[0]


def _validate_walk_segment_index(character):
    from Mono.Cecil import FieldReference, MethodAttributes, MethodImplAttributes
    matches = [m for m in character.Methods if m.Name == _SEGMENT_INDEX_GETTER]
    if len(matches) != 1:
        raise RuntimeError('步行路段索引读取方法缺失或重复')
    method = matches[0]
    flags = MethodAttributes.Public | MethodAttributes.HideBySig
    if (method.Attributes != flags or method.ImplAttributes != MethodImplAttributes.IL
            or method.HasParameters or method.HasGenericParameters or not method.HasBody
            or method.ReturnType.FullName != 'System.Int32'):
        raise RuntimeError('步行路段索引读取方法签名异常')
    body = method.Body
    instructions = list(body.Instructions)
    if (body.HasVariables or body.HasExceptionHandlers
            or [str(i.OpCode) for i in instructions] != ['ldarg.0', 'ldfld', 'ret']
            or not isinstance(instructions[1].Operand, FieldReference)
            or instructions[1].Operand.Resolve() != _walk_segment_index_field(character)):
        raise RuntimeError('步行路段索引读取方法体异常')
    return method


def ensure_walk_segment_index(module):
    from Mono.Cecil import MethodDefinition, MethodAttributes
    from Mono.Cecil.Cil import Instruction, OpCodes
    character = module.GetType('CharacterData')
    if not any(m.Name == _SEGMENT_INDEX_GETTER for m in character.Methods):
        field = _walk_segment_index_field(character)
        flags = MethodAttributes.Public | MethodAttributes.HideBySig
        getter = MethodDefinition(_SEGMENT_INDEX_GETTER, flags, module.TypeSystem.Int32)
        character.Methods.Add(getter)
        il = getter.Body.GetILProcessor()
        for op in (Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, field), Instruction.Create(OpCodes.Ret)):
            il.Append(op)
    return _validate_walk_segment_index(character)


def add_measurement_contracts(mod):
    from System import Array
    from Mono.Cecil import (MethodDefinition, MethodAttributes, ParameterDefinition,
                            ParameterAttributes, FieldDefinition, FieldAttributes)
    from Mono.Cecil.Cil import Instruction, OpCodes, OperandType, VariableDefinition
    from simulation_optimization_core import clone_method
    I, O = Instruction, OpCodes
    ensure_access_contract(mod)
    t=mod.GetType('CharacterData')
    old=[m for m in t.Methods if str(m.Name) in ('AddPath','UpdateTargetPosition','SetCurrentRoad')];assert len(old)==4
    clones={}
    for m in old:
     new=clone_method(t,m,'CIM2_Measure'+str(m.Name));clones[str(m.FullName)]=new
     new.Attributes=MethodAttributes.Public|MethodAttributes.HideBySig
     if str(m.Name)=='SetCurrentRoad':
      new.Body.Instructions.Clear()
      # Preserve scratch walker's two state fields, suppress road crossing counter mutations.
      for i in m.Body.Instructions:
       if i.Offset>=0x73:
        op=Instruction.Create(OpCodes.Nop);op.OpCode=i.OpCode;op.Operand=i.Operand;new.Body.Instructions.Add(op)
     else:
      for i,ni in zip(m.Body.Instructions,new.Body.Instructions):
       if i.OpCode.OperandType==OperandType.InlineSwitch:
        offsets={srcOp.Offset:dstOp for srcOp,dstOp in zip(m.Body.Instructions,new.Body.Instructions)}
        ni.Operand=Array[Instruction]([offsets[v.Offset] for v in i.Operand])
    for new in clones.values():
     for op in new.Body.Instructions:
      if str(op.OpCode) in ('call','callvirt') and str(op.Operand) in clones:op.Operand=clones[str(op.Operand)]
    # The driver validates each copied segment in bounded chunks.
    m=clones[next(key for key in clones if '::AddPath(' in key)]
    native=next(v for v in old if v.Name=='AddPath')
    index={i.Offset:n for n,i in enumerate(native.Body.Instructions)}
    assert any(str(i.Operand)=='RoadData RoadPathSegment::m_road' for i in native.Body.Instructions if 0x15<i.Offset<0x45)
    start=m.Body.Instructions[index[0x15]];start.OpCode=OpCodes.Br;start.Operand=m.Body.Instructions[index[0x45]]

    path=mod.GetType('PathManager/PathFindAction');pm=mod.GetType('PathManager');base=mod.GetType('PathManager/Action')
    marker=FieldDefinition('CIM2_WalkLayerRequest',FieldAttributes.Assembly,mod.TypeSystem.Boolean);path.Fields.Add(marker)
    tag=MethodDefinition('CIM2_TagWalkRequest',MethodAttributes.Public|MethodAttributes.Static|MethodAttributes.HideBySig,mod.TypeSystem.Void)
    tag.Parameters.Add(ParameterDefinition('layer',ParameterAttributes(0),mod.TypeSystem.Int32));tag.Parameters.Add(ParameterDefinition('action',ParameterAttributes(0),base))
    pm.Methods.Add(tag);il=tag.Body.GetILProcessor();v=VariableDefinition(path);tag.Body.Variables.Add(v)
    ret=I.Create(O.Ret)
    for op in [I.Create(O.Ldarg_1),I.Create(O.Isinst,path),I.Create(O.Stloc,v),I.Create(O.Ldloc,v),I.Create(O.Brfalse,ret),I.Create(O.Ldloc,v),I.Create(O.Ldarg_0),I.Create(O.Ldc_I4_2),I.Create(O.Ceq),I.Create(O.Stfld,marker),ret]:il.Append(op)
    m=next(m for m in pm.Methods if m.Name=='AddAction');target=m.Body.Instructions[0];il=m.Body.GetILProcessor()
    for op in [I.Create(O.Ldarg_1),I.Create(O.Ldarg_2),I.Create(O.Call,tag)]:il.InsertBefore(target,op)
    m=next(m for m in path.Methods if m.Name=='Execute')
    hits=[op for op in m.Body.Instructions if str(op.Operand)=='System.Int32 PathManager/Segment::m_startOffset' and str(op.Previous.Previous.Operand)=='System.UInt32 PathManager/Segment::m_length']
    assert len(hits)==1
    read=hits[0];old=read.Previous;source=old.Previous.Previous
    assert str(old.Operand)=='V_10' and str(source.Operand)=='V_12'
    il=m.Body.GetILProcessor()
    for op in [I.Create(O.Ldarg_0),I.Create(O.Ldfld,marker),I.Create(O.Brfalse,old),I.Create(source.OpCode,source.Operand),I.Create(O.Br,read)]:il.InsertBefore(old,op)

    # An empty native result alone can also mean an exception or a corrupt path.
    # Record only the ordinary exhausted-frontier branch, after the last heap pop.
    exhausted=FieldDefinition('CIM2_WalkExhausted',FieldAttributes.Assembly,mod.TypeSystem.Boolean)
    path.Fields.Add(exhausted)
    get=MethodDefinition('CIM2_ConfirmedNoWalk',MethodAttributes.Public|MethodAttributes.HideBySig,mod.TypeSystem.Boolean)
    path.Methods.Add(get);getil=get.Body.GetILProcessor()
    for op in (I.Create(O.Ldarg_0),I.Create(O.Ldfld,exhausted),I.Create(O.Ret)):getil.Append(op)
    tagil=tag.Body.GetILProcessor()
    after=next(op for op in tag.Body.Instructions if op.OpCode==O.Stfld).Next
    for op in (I.Create(O.Ldloc,v),I.Create(O.Ldc_I4_0),I.Create(O.Stfld,exhausted)):tagil.InsertBefore(after,op)
    ends=[op for op in m.Body.Instructions if str(op.OpCode)=='brfalse' and str(op.Previous.Operand)=='V_9'
          and str(op.Previous.Previous.OpCode)=='brtrue' and str(op.Previous.Previous.Previous.OpCode)=='ldloc.1']
    if len(ends)!=1:raise RuntimeError('无法识别步行道路搜索穷尽边界')
    end=ends[0];cleanup=end.Operand;success=end.Next
    end.OpCode=O.Brtrue;end.Operand=success
    for op in (I.Create(O.Ldarg_0),I.Create(O.Ldc_I4_1),I.Create(O.Stfld,exhausted),I.Create(O.Br,cleanup)):il.InsertBefore(success,op)

    pm=mod.GetType('PathManager');layer=mod.GetType('PathManager/Layer')
    def field(t,n):return next(f for f in t.Fields if f.Name==n)
    def method(t,n,typ):
     m=MethodDefinition(n,MethodAttributes.Public|MethodAttributes.HideBySig,typ);t.Methods.Add(m);return m
    m=method(layer,'CIM2_WalkQueueGate',mod.TypeSystem.Object);il=m.Body.GetILProcessor()
    no=I.Create(O.Ldnull)
    for op in [I.Create(O.Ldarg_0),I.Create(O.Ldfld,field(layer,'m_destroyed')),I.Create(O.Brtrue,no),I.Create(O.Ldarg_0),I.Create(O.Ldfld,field(layer,'m_queueLock')),I.Create(O.Ret),no,I.Create(O.Ret)]:il.Append(op)
    m=method(pm,'CIM2_WalkQueueGate',mod.TypeSystem.Object);il=m.Body.GetILProcessor();no=I.Create(O.Ldnull);pop=I.Create(O.Pop)
    for op in [I.Create(O.Ldarg_0),I.Create(O.Ldfld,field(pm,'m_layers')),I.Create(O.Dup),I.Create(O.Brfalse,pop),I.Create(O.Dup),I.Create(O.Ldlen),I.Create(O.Conv_I4),I.Create(O.Ldc_I4_2),I.Create(O.Ble,pop),I.Create(O.Ldc_I4_2),I.Create(O.Ldelem_Ref),I.Create(O.Dup),I.Create(O.Brfalse,pop),I.Create(O.Call,next(x for x in layer.Methods if x.Name=='CIM2_WalkQueueGate')),I.Create(O.Ret),pop,no,I.Create(O.Ret)]:il.Append(op)

def install_frame_hook(module, helper):
    """Preserve both incoming control-flow edges and the native speed read."""
    from Mono.Cecil.Cil import Instruction, OpCodes
    state = module.GetType('GameState')
    step = next(method for method in state.Methods if method.Name == 'SimulationStep')
    frame = next(method for method in helper.Methods if method.Name == 'Frame')
    native = list(step.Body.Instructions)
    if any(str(op.Operand).startswith('CIM2_MULTIPLAYER_BEGIN:') for op in native):
        from multiplayer_sync_patch import _blocks
        foreign={op for block in _blocks(step) for op in block}
        native=[op for op in native if op not in foreign]
    reads = [op for index,op in enumerate(native) if index>=2 and
             str(op.Operand)=='System.Int32 GameState::m_simulationSpeed' and
             native[index-1].OpCode==OpCodes.Ldarg_0 and
             str(native[index-2].Operand)=='System.Void ActionManager::ApplyFrame()']
    if len(reads) != 1:
        raise RuntimeError('无法识别暂停前的模拟帧入口')
    il = step.Body.GetILProcessor()
    il.InsertBefore(reads[0], Instruction.Create(OpCodes.Dup))
    il.InsertBefore(reads[0], Instruction.Create(OpCodes.Call, frame))

def install_walk_timing(module):
    import base64
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from runtime_import import merge_helper
    from walk_timing_blob import BLOB, MOVEMENT_SHA256
    if module.GetType('CIM2WalkTiming') is not None:
        raise RuntimeError('已有步行组件，需先检验已安装版本')
    if module.GetType('CIM2MultiplayerSync') is not None:
        from multiplayer_sync_patch import inspect as inspect_multiplayer
        if not inspect_multiplayer(module)['enabled']:raise RuntimeError('联机模拟帧契约缺失')
    stream = MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    template = AssemblyDefinition.ReadAssembly(stream)
    try:
        add_measurement_contracts(module)
        if movement_contract(module)!=MOVEMENT_SHA256:raise RuntimeError('步行采样的原生闭包与已核验游戏版本不符')
        ensure_walk_segment_index(module)
        helper = merge_helper(module, template, 'CIM2WalkTiming')
        install_frame_hook(module, helper)
        install_walk_invalidation(module, helper)
        from Mono.Cecil.Cil import Instruction, OpCodes
        manager = module.GetType('PathManager')
        shutdown = next(m for m in manager.Methods if m.Name=='OnDestroy')
        end = next(m for m in helper.Methods if m.Name=='LayerStopped')
        anchor = next(i for i in shutdown.Body.Instructions if str(i.Operand)=='System.Void PathManager::OnShutdownThreads()')
        il = shutdown.Body.GetILProcessor()
        call = Instruction.Create(OpCodes.Call, end)
        il.InsertAfter(anchor, call)
        il.InsertBefore(call, Instruction.Create(OpCodes.Ldarg_0))
        return helper
    finally:
        template.Dispose()
        stream.Dispose()


def bind_arrival_wake(module, wake):
    from Mono.Cecil.Cil import Instruction, OpCodes
    step = next(m for m in module.GetType('GameState').Methods if m.Name=='SimulationStep')
    existing=[i for i in step.Body.Instructions if str(i.Operand)==str(wake.FullName)]
    optimizer=next(m for m in wake.DeclaringType.Methods if m.Name=='RoutingOptimizationEnabled')
    if existing:
        if len(existing)!=1:raise RuntimeError('步行请求唤醒调用重复')
        hook=existing[0];toggle=hook.Previous.Previous.Previous.Previous.Previous
        if (str(hook.Previous.OpCode)!='dup' or str(hook.Previous.Previous.Operand)!='System.Void CIM2WalkTiming::Frame(GameState)'
                or str(toggle.Operand)!=str(optimizer.FullName) or str(toggle.Next.OpCode)!='brfalse' or toggle.Next.Operand!=hook.Next):
            raise RuntimeError('步行帧开关和请求唤醒契约异常')
        # Fresh installation can replace the Arrival type object while retaining
        # both public signatures. Rebind surviving native callsites to its new owner.
        hook.Operand=wake;toggle.Operand=optimizer
        return
    frame = next(i for i in step.Body.Instructions if str(i.Operand)=='System.Void CIM2WalkTiming::Frame(GameState)')
    read = frame.Next
    il = step.Body.GetILProcessor()
    optimizer=next(m for m in wake.DeclaringType.Methods if m.Name=='RoutingOptimizationEnabled')
    duplicate=frame.Previous
    il.InsertBefore(duplicate,Instruction.Create(OpCodes.Call,optimizer))
    il.InsertBefore(duplicate,Instruction.Create(OpCodes.Brfalse,read))
    il.InsertBefore(read, Instruction.Create(OpCodes.Dup))
    il.InsertBefore(read, Instruction.Create(OpCodes.Call, wake))

def install_walk_invalidation(module, helper):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O, VariableDefinition
    def member(owner, name):
        return next(m for m in owner.Methods if m.Name == name)
    def steps_before(method, target, instructions):
        il=method.Body.GetILProcessor()
        for op in instructions:il.InsertBefore(target, op)
    def capture(method, getter, finish):
        il=method.Body.GetILProcessor()
        entry=method.Body.Instructions[0]
        variables=[]
        for instructions, typ in getter:
            local=VariableDefinition(typ)
            method.Body.Variables.Add(local)
            steps_before(method,entry,instructions+[I.Create(O.Stloc,local)])
            variables.append(local)
        for ret in list(method.Body.Instructions):
            if ret.OpCode!=O.Ret:continue
            # A branch to the original return must also execute the change check.
            ret.OpCode=O.Ldarg_0
            tail=ret
            for op in [*[I.Create(O.Ldloc,v) for v in variables],I.Create(O.Call,finish),I.Create(O.Ret)]:
                il.InsertAfter(tail,op);tail=op
    road=module.GetType('RoadData')
    capture(member(road,'UpdateLaneData'),[([I.Create(O.Ldarg_0),I.Create(O.Call,member(helper,'CaptureLanes'))],module.TypeSystem.Object)],member(helper,'FinishLanes'))
    stop=module.GetType('StopData')
    fields=[next(f for f in module.GetType(owner).Fields if f.Name==name) for owner,name in
            [('PlacementData','m_position'),('PlacementData','m_angle'),('StopData','m_entrance')]]
    for name in ('UpdatePosition','UpdateTeleportPosition'):
        capture(member(stop,name),[([I.Create(O.Ldarg_0),I.Create(O.Ldfld,f)],f.FieldType) for f in fields],member(helper,'FinishStop'))
    manager=module.GetType('PathManager')
    enqueue=member(manager,'AddAction')
    target=next(i for i in enqueue.Body.Instructions if str(i.Operand)=='System.Void PathManager/Layer::AddAction(PathManager/Action)')
    mark=I.Create(O.Ldarg_0)
    mutations=[module.GetType('PathManager/'+name) for name in ('AddSegmentAction','RemoveSegmentAction','UpdateSegmentAction')]
    steps_before(enqueue,target,[I.Create(O.Ldarg_1),I.Create(O.Ldc_I4_2),I.Create(O.Bne_Un,target),
                                *[op for klass in mutations for op in (I.Create(O.Ldarg_2),I.Create(O.Isinst,klass),I.Create(O.Brtrue,mark))],
                                I.Create(O.Br,target),mark,I.Create(O.Ldarg_2),I.Create(O.Call,member(helper,'TrackRoadEdit'))])
    for typ in mutations:
        execute=member(typ,'Execute')
        ready=[i for i in execute.Body.Instructions if str(i.Operand)=='System.Void PathManager/Action::Execute(PathManager/Layer)']
        if not ready:raise RuntimeError('缺少原生步行图变更完成通知')
        for at in ready:steps_before(execute,at,[I.Create(O.Ldarg_0),I.Create(O.Call,member(helper,'EndRoadEdit'))])

def frame_payload(method):
    """Validate the exact peer calls and their stack contract before projecting native IL."""
    items=list(method.Body.Instructions)
    helper=method.Module.GetType('CIM2WalkTiming')
    hits=[i for i in items if str(i.Operand)=='System.Void CIM2WalkTiming::Frame(GameState)']
    if helper is None and not hits:return []
    if len(hits)!=1:raise RuntimeError('步行模拟帧调用数量异常')
    frame=hits[0];start=frame.Previous
    if frame.Operand.Resolve().DeclaringType!=helper or str(frame.OpCode)!='call' or str(start.OpCode)!='dup':
        raise RuntimeError('步行模拟帧调用签名异常')
    result=[start,frame];nextop=frame.Next
    if str(nextop.OpCode)=='dup':
        wake=nextop.Next
        if str(wake.OpCode)!='call' or str(wake.Operand)!='System.Void CIM2ArrivalMargin::WakeWalkRequests(GameState)' or wake.Operand.Resolve().Module!=method.Module:
            raise RuntimeError('步行模拟帧唤醒调用签名异常')
        result.extend([nextop,wake]);nextop=wake.Next
    if str(nextop.Operand)!='System.Int32 GameState::m_simulationSpeed':raise RuntimeError('步行模拟帧挂点异常')
    before=start.Previous
    if str(before.OpCode) in ('brfalse','brfalse.s'):
        enabled=before.Previous
        if before.Operand!=nextop or str(enabled.OpCode)!='call' or str(enabled.Operand)!='System.Boolean CIM2ArrivalMargin::RoutingOptimizationEnabled()':
            raise RuntimeError('步行模拟帧开关异常')
        result=[enabled,before]+result;before=enabled.Previous
    if str(before.OpCode)!='ldarg.0':raise RuntimeError('步行模拟帧接收者异常')
    return result

def walk_contract(helper):
    import hashlib,json
    from autosave_patch import walk, fingerprint, method_shape, type_shape, field_shape
    rows={}
    for t in walk([helper]):
        rows['type '+str(t.FullName)]=type_shape(t)[:-1]
        for f in t.Fields:
            if t==helper and str(f.Name).startswith('CIM2_Access_'):continue
            rows['field '+str(f.FullName)]=field_shape(f)
        for m in t.Methods:
            rows['method '+str(m.FullName)]=(method_shape(m),fingerprint(m)) if m.HasBody else (int(m.Attributes),int(m.ImplAttributes),str(m.FullName))
    return hashlib.sha256(json.dumps(rows,sort_keys=True).encode()).hexdigest()


ACCESS_035_SHA256 = 'e0e7258c2834e2bc0bb1f39f1ff32824a2894637f21690ebf3cc408b8d5ce41d'


def validate_walk_timing(module):
    from walk_timing_blob import HELPER_SHA256, MOVEMENT_SHA256
    from walk_timing_legacy_v2 import HELPER_SHA256 as LEGACY_SHA256
    from walk_timing_legacy_access_v3 import HELPER_SHA256 as ACCESS_V3_SHA256
    from walk_timing_legacy_access_v4 import HELPER_SHA256 as ACCESS_V4_SHA256
    from walk_timing_legacy_access_128 import HELPER_SHA256 as ACCESS_128_SHA256
    from walk_timing_legacy_access_cohort import HELPER_SHA256 as ACCESS_COHORT_SHA256
    h=module.GetType('CIM2WalkTiming')
    helper_sha = walk_contract(h) if h is not None else None
    if (helper_sha not in (HELPER_SHA256, LEGACY_SHA256, ACCESS_V3_SHA256, ACCESS_V4_SHA256,
                           ACCESS_128_SHA256, ACCESS_COHORT_SHA256, ACCESS_035_SHA256)
            or movement_contract(module) != MOVEMENT_SHA256):
        raise RuntimeError('步行图运行时契约不匹配')
    character = module.GetType('CharacterData')
    if helper_sha in (HELPER_SHA256, ACCESS_035_SHA256) or any(m.Name == _SEGMENT_INDEX_GETTER for m in character.Methods):
        _validate_walk_segment_index(character)
    step=next(m for m in module.GetType('GameState').Methods if m.Name=='SimulationStep')
    frame_payload(step)
    return True


def refresh_walk_timing(module):
    """Replace only a verified helper, preserving all native and peer callsites."""
    import base64
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition, MethodReference, FieldReference, TypeReference, FieldDefinition
    from autosave_patch import walk
    from runtime_import import merge_helper
    from walk_timing_blob import BLOB, HELPER_SHA256
    validate_walk_timing(module)
    old = module.GetType('CIM2WalkTiming')
    if walk_contract(old) == HELPER_SHA256:
        ensure_access_contract(module)
        return False
    stream = MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    template = AssemblyDefinition.ReadAssembly(stream)
    try:
        source = template.MainModule.GetType('CIM2WalkTiming')
        names = {str(v.FullName) for t in walk([source]) for v in [t, *t.Methods, *t.Fields]}
        external = [t for t in walk(module.Types) if t != old and not str(t.FullName).startswith('CIM2WalkTiming/')]
        hooks = []
        for t in external:
            for method in t.Methods:
                if not method.HasBody:
                    continue
                for instruction in method.Body.Instructions:
                    value = instruction.Operand
                    owner = getattr(value, 'DeclaringType', None)
                    if owner is not None and (str(owner.FullName) == 'CIM2WalkTiming' or str(owner.FullName).startswith('CIM2WalkTiming/')):
                        if not isinstance(value, (MethodReference, FieldReference, TypeReference)) or str(value.FullName) not in names:
                            raise RuntimeError('步行升级缺少外部引用契约：' + str(value))
                        hooks.append((instruction, str(value.FullName)))
        records = [f for f in old.Fields if str(f.Name).startswith('CIM2_Access_')]
        ensure_access_contract(module)
        ensure_walk_segment_index(module)
        module.Types.Remove(old)
        new = merge_helper(module, template, 'CIM2WalkTiming')
        members = {str(v.FullName): v for t in walk([new]) for v in [t, *t.Methods, *t.Fields]}
        for instruction, name in hooks:
            instruction.Operand = members[name]
        # These records describe earlier access changes; retain them for component ownership.
        known = {str(f.Constant) for f in new.Fields if str(f.Name).startswith('CIM2_Access_')}
        index = len(known)
        for field in records:
            if str(field.Constant) in known:
                continue
            retained = FieldDefinition('CIM2_Access_' + str(index), field.Attributes, module.TypeSystem.String)
            retained.Constant = field.Constant
            new.Fields.Add(retained)
            known.add(str(field.Constant)); index += 1
        validate_walk_timing(module)
        if walk_contract(new) != HELPER_SHA256:
            raise RuntimeError('步行升级后的组件契约不匹配')
        return True
    finally:
        template.Dispose(); stream.Dispose()

def movement_contract(module):
    """Pin all executable game methods reachable by the scratch walker."""
    import hashlib,json
    from autosave_patch import fingerprint,method_shape
    character=module.GetType('CharacterData')
    methods=[m for m in character.Methods if str(m.Name).startswith('CIM2_Measure')]
    if len(methods)!=4:raise RuntimeError('步行采样入口不完整')
    rows={}
    while methods:
        method=methods.pop()
        name=str(method.FullName)
        if name in rows:continue
        shape=list(method_shape(method))
        # Reversible co-installed helpers may widen a game method to internal.
        # Visibility does not change dispatch, instructions or scratch writes.
        shape[0] &= ~7
        rows[name]=(shape,fingerprint(method))
        for op in method.Body.Instructions:
            if str(op.OpCode) not in ('call','callvirt','newobj'):continue
            ref=op.Operand
            if str(ref.DeclaringType.Scope.Name) not in (str(module.Name),str(module.Assembly.Name.Name)):continue
            target=ref.Resolve()
            if target is None or not target.HasBody or str(op.OpCode)=='callvirt' and (target.IsVirtual or target.IsAbstract):
                raise RuntimeError('步行采样存在未核验的游戏方法')
            methods.append(target)
    return hashlib.sha256(json.dumps(rows,sort_keys=True).encode()).hexdigest()
