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
    from loading_walk_native import observer_field
    I, O = Instruction, OpCodes
    ensure_access_contract(mod)
    observer_field(mod,create=True)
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
        _configure_native_anchor_shadow(module, helper)
        install_frame_hook(module, helper)
        install_walk_invalidation(module, helper)
        _walk_subject_hooks(module, helper, install=True)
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
    stage_owner=next((m for m in module.GetType('CIM2WalkTiming').Methods if m.Name=='StageOwnsWalkFrame'),None)
    if stage_owner is not None:
        _bind_independent_stage_frame(step,optimizer,wake,stage_owner)
        return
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

def detach_arrival_frame(module):
    """Unlink the verified peer while its owner still resolves in this module."""
    step=next(m for m in module.GetType('GameState').Methods if m.Name=='SimulationStep')
    previous=frame_payload(step)
    if len(previous)<=2:return
    frame=next(i for i in previous if str(i.Operand)=='System.Void CIM2WalkTiming::Frame(GameState)')
    _replace_frame_payload(step,previous,[frame.Previous,frame])


def _bind_independent_stage_frame(step, optimizer, wake, stage_owner):
    from Mono.Cecil.Cil import Instruction, OpCodes as O
    previous=frame_payload(step)
    if not previous:raise RuntimeError('步行模拟帧缺失')
    frame=next(i.Operand for i in previous if str(i.Operand)=='System.Void CIM2WalkTiming::Frame(GameState)')
    native_read=previous[-1].Next
    duplicate=Instruction.Create(O.Dup)
    payload=[Instruction.Create(O.Call,optimizer),Instruction.Create(O.Brtrue,duplicate),
             Instruction.Create(O.Call,stage_owner),Instruction.Create(O.Brfalse,native_read),duplicate,
             Instruction.Create(O.Call,frame),Instruction.Create(O.Call,optimizer),Instruction.Create(O.Brfalse,native_read),
             Instruction.Create(O.Dup),Instruction.Create(O.Call,wake)]
    _replace_frame_payload(step,previous,payload)


def _replace_frame_payload(step,previous,payload):
    from System import Array
    from Mono.Cecil.Cil import Instruction
    native_read=previous[-1].Next
    owned=set(previous)
    # A native branch or exception region must never enter the middle of our
    # branch sequence. The incoming state on the evaluation stack is required.
    for op in step.Body.Instructions:
        if op in owned:continue
        arg=op.Operand
        if isinstance(arg,Instruction) and arg in owned or isinstance(arg,Array[Instruction]) and any(target in owned for target in arg):
            raise RuntimeError('本机模拟帧分支进入步行钩子')
    for region in step.Body.ExceptionHandlers:
        if any(getattr(region,key) in owned for key in ('TryStart','TryEnd','HandlerStart','HandlerEnd','FilterStart')):
            raise RuntimeError('本机模拟帧异常区间穿过步行钩子')
    il=step.Body.GetILProcessor()
    for op in previous:il.Remove(op)
    for op in payload:il.InsertBefore(native_read,op)
    # Earlier native short branches may span the new IL.
    from simulation_optimization import _widen
    _widen(step)
    frame_payload(step)


# Endpoint and service mutations are independent of the optional search and
# simulation patches. Hook the actual membership changes, not SetTimeTables.
_SUBJECT_WRITERS = (
    ('StopData', 'OnAddToSimulation', 0, 1),
    ('StopData', 'OnRemoveFromSimulation', 0, 17),
    ('BuildingData', 'OnAddToSimulation', 0, 2),
    ('BuildingData', 'OnRemoveFromSimulation', 0, 18),
    ('BuildingData', 'UpdatePosition', 0, 34),
    ('TransportManager', 'AddLine', 1, 4),
    ('TransportManager', 'RemoveLine', 1, 20),
    ('StopData', 'AddToLine', 0, 4),
    ('StopData', 'RemoveFromLine', 0, 4),
    ('LineData', 'CreateAllSegments', 0, 4),
    ('LineData', 'RemoveAllSegments', 0, 4),
)


def _walk_subject_hooks(module, helper, install=False):
    from System import Int32
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    signature = 'System.Void CIM2WalkTiming::WalkSubjectChanged(ObjectData,System.Int32)'
    callbacks = [m for m in helper.Methods if str(m.FullName) == signature and m.IsStatic]
    if not callbacks:  # Frozen helpers predate the shared transfer graph.
        return
    if len(callbacks) != 1:
        raise RuntimeError('步行主体变化通知重复')
    for owner, name, argument, operation in _SUBJECT_WRITERS:
        methods = [m for m in module.GetType(owner).Methods if m.Name == name and m.HasBody
                   and not m.IsStatic and str(m.ReturnType.FullName) == 'System.Void']
        if len(methods) != 1 or argument and (methods[0].Parameters.Count != 1 or
                str(methods[0].Parameters[0].ParameterType.FullName) != 'LineData'):
            raise RuntimeError('步行主体变更入口不匹配 ' + owner + '.' + name)
        method = methods[0]
        body = method.Body.Instructions
        returns = [op for op in body if op.OpCode == O.Ret]
        calls = [op for op in body if op.OpCode == O.Call and str(op.Operand) == signature]
        load = O.Ldarg_1 if argument else O.Ldarg_0
        if install and not calls:
            il = method.Body.GetILProcessor()
            for ret in returns:
                # Branch targets keep their original instruction identity.
                ret.OpCode = load
                tail = ret
                for step in (I.Create(O.Ldc_I4, Int32(operation)), I.Create(O.Call, callbacks[0]), I.Create(O.Ret)):
                    il.InsertAfter(tail, step)
                    tail = step
            method.Body.MaxStackSize = max(2, method.Body.MaxStackSize)
            continue
        if not returns or len(returns) != len(calls):
            raise RuntimeError('步行主体变化通知缺失 ' + owner + '.' + name)
        for ret in returns:
            call = ret.Previous
            if (call not in calls or call.Previous is None or call.Previous.OpCode != O.Ldc_I4 or
                    int(call.Previous.Operand) != operation or call.Previous.Previous is None or
                    call.Previous.Previous.OpCode != load or any(op.Operand == ret for op in body)):
                raise RuntimeError('步行主体变化通知已变更 ' + owner + '.' + name)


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


def fence_walk_writers(module):
    from Mono.Cecil.Cil import (ExceptionHandler, ExceptionHandlerType, Instruction as I,
                                OpCodes as O, VariableDefinition)
    from simulation_optimization import _method, _widen
    helper=module.GetType('CIM2WalkTiming')
    if helper is None or not any(m.Name=='BeginWalkMutation' for m in helper.Methods):
        return
    begin,end=(_method(helper,name) for name in ('BeginWalkMutation','EndWalkMutation'))
    if (not begin.IsStatic or begin.HasParameters or str(begin.ReturnType.FullName)!='System.Boolean' or
            not end.IsStatic or str(end.ReturnType.FullName)!='System.Void' or
            [str(p.ParameterType.FullName) for p in end.Parameters]!=['System.Boolean']):
        raise RuntimeError('道路和站点编辑开始/结束契约不匹配。')
    owners=(('RoadData',('UpdateLaneData',)),
            ('StopData',('UpdatePosition','UpdateTeleportPosition')),
            ('LineData',('SetActive','StopsUpdated','PreReplaceStop')),
            ('TransportManager',('set_serializableData',)))
    for type_name,names in owners:
        owner=module.GetType(type_name)
        for name in names:
            method=_method(owner,name)
            if not method.HasBody or str(method.ReturnType.FullName)!='System.Void':
                raise RuntimeError('道路与站点编辑边界签名异常：'+str(method.FullName))
            body=method.Body
            original=list(body.Instructions)
            first=original[0]
            exit_scope=I.Create(O.Nop)
            terminal=I.Create(O.Ret)
            entered=VariableDefinition(module.TypeSystem.Boolean)
            body.Variables.Add(entered);body.InitLocals=True
            processor=body.GetILProcessor()
            processor.InsertBefore(first,I.Create(O.Call,begin))
            processor.InsertBefore(first,I.Create(O.Stloc,entered))
            processor.Append(exit_scope)
            processor.Append(I.Create(O.Ldloc,entered))
            processor.Append(I.Create(O.Call,end))
            processor.Append(I.Create(O.Endfinally))
            processor.Append(terminal)
            for previous in body.ExceptionHandlers:
                if previous.TryEnd is None:previous.TryEnd=exit_scope
                if previous.HandlerEnd is None:previous.HandlerEnd=exit_scope
            for i in original:
                if i.OpCode==O.Ret:
                    i.OpCode=O.Leave;i.Operand=terminal
            fence=ExceptionHandler(ExceptionHandlerType.Finally)
            fence.TryStart=first;fence.TryEnd=exit_scope
            fence.HandlerStart=exit_scope;fence.HandlerEnd=terminal
            body.ExceptionHandlers.Add(fence)
            _widen(method)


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
    optimizer_signature='System.Boolean CIM2ArrivalMargin::RoutingOptimizationEnabled()'
    stage_signature='System.Boolean CIM2WalkTiming::StageOwnsWalkFrame()'
    wake_signature='System.Void CIM2ArrivalMargin::WakeWalkRequests(GameState)'
    if str(nextop.Operand)==optimizer_signature:
        optimize_after=nextop;skip_wake=optimize_after.Next;wake_receiver=skip_wake.Next;wake=wake_receiver.Next
        native_read=wake.Next
        skip_frame=start.Previous;stage_owner=skip_frame.Previous;take_frame=stage_owner.Previous;optimize_before=take_frame.Previous
        if (str(optimize_before.Previous.OpCode)!='ldarg.0' or
                [str(op.OpCode).removesuffix('.s') for op in (optimize_before,take_frame,stage_owner,skip_frame,
                  optimize_after,skip_wake,wake_receiver,wake)]!=['call','brtrue','call','brfalse','call','brfalse','dup','call'] or
                str(optimize_before.Operand)!=optimizer_signature or optimize_before.Operand!=optimize_after.Operand or
                str(stage_owner.Operand)!=stage_signature or stage_owner.Operand.Resolve().DeclaringType!=helper or
                str(wake.Operand)!=wake_signature or wake.Operand.Resolve().Module!=method.Module or
                take_frame.Operand!=start or skip_frame.Operand!=native_read or skip_wake.Operand!=native_read or
                str(native_read.Operand)!='System.Int32 GameState::m_simulationSpeed'):
            raise RuntimeError('独立乘客阶段模拟帧契约异常')
        return [optimize_before,take_frame,stage_owner,skip_frame,*result,optimize_after,skip_wake,wake_receiver,wake]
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

_NATIVE_ANCHOR_SHADOW_FLAG = 'CIM2_WalkNativeAnchorBoundsVerified'
_NATIVE_ANCHOR_SHADOW_INPUTS = (
    ('CitizenData', 'FindRoadPosition', 'PlacementData', '31318e77a526f3a3e41a964e8446c85d8c8ae6df0a3ec492eb9a4aef0ed32e14'),
    ('ObjectManager', 'GetLargeObjects', 'FixedBounds3D', '2dac681c3c53ef272552f946a2c4ab37402205ec4342c8c8b19569b8d99d573c'),
    ('BuildingData', 'GetDoorPosition', 'System.UInt64&', '2fdbeb7e78405df2c9e3e59619366a2cfafa652f97b1e44ead1d96da124139c8'),
    ('PlacementData', 'GetDoorPosition', 'System.UInt64&', '2f36a2eaca7dd5fbddaf707fbc0ee059251829e9c26af48ce830b749cb15b9cb'),
)


def _native_anchor_shadow_marker(field):
    return (str(field.Name) == _NATIVE_ANCHOR_SHADOW_FLAG and field.IsPrivate and
            field.IsStatic and field.IsLiteral and str(field.FieldType.FullName) == 'System.Boolean')


def _configure_native_anchor_shadow(module, helper):
    """Enable only the optional shadow collector for the verified native lookup."""
    import hashlib
    import json
    from Mono.Cecil import FieldAttributes, FieldDefinition
    from autosave_patch import fingerprint
    for field in list(helper.Fields):
        if _native_anchor_shadow_marker(field):
            helper.Fields.Remove(field)
    if not any(str(method.Name) == 'ObserveNativeAnchorRange' for method in helper.Methods):
        return False
    try:
        for type_name, method_name, argument, expected in _NATIVE_ANCHOR_SHADOW_INPUTS:
            native = module.GetType(type_name)
            methods = [method for method in native.Methods if str(method.Name) == method_name and method.HasBody
                       and any(str(parameter.ParameterType.FullName) == argument for parameter in method.Parameters)]
            if len(methods) != 1 or hashlib.sha256(json.dumps(fingerprint(methods[0]), sort_keys=True).encode()).hexdigest() != expected:
                return False
        attributes = FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault
        marker = FieldDefinition(_NATIVE_ANCHOR_SHADOW_FLAG, attributes, module.TypeSystem.Boolean)
        marker.Constant = True
        helper.Fields.Add(marker)
        return True
    except Exception:
        return False


def walk_contract(helper):
    import hashlib,json
    from autosave_patch import walk, fingerprint, method_shape, type_shape, field_shape
    rows={}
    for t in walk([helper]):
        rows['type '+str(t.FullName)]=type_shape(t)[:-1]
        for f in t.Fields:
            if t==helper and (str(f.Name).startswith('CIM2_Access_') or _native_anchor_shadow_marker(f)):continue
            rows['field '+str(f.FullName)]=field_shape(f)
        for m in t.Methods:
            rows['method '+str(m.FullName)]=(method_shape(m),fingerprint(m)) if m.HasBody else (int(m.Attributes),int(m.ImplAttributes),str(m.FullName))
    return hashlib.sha256(json.dumps(rows,sort_keys=True).encode()).hexdigest()


ACCESS_036_SHA256 = '8689014994dffdddceb48a19f651fd8789a37197e9e9f159f90f291576f15c11'
ACCESS_035_SHA256 = 'e0e7258c2834e2bc0bb1f39f1ff32824a2894637f21690ebf3cc408b8d5ce41d'
ACCESS_SERIAL_SHA256 = 'ac9db76d76ece1bcf8fe71cc4b757798765fed246a6f6649ccf9da08c00f3297'
ACCESS_ADAPTIVE_SHA256 = 'a3155e246f9c12c8789db97f2cf5e3c6d70776dea69d935f4cd4557ec23fbc3f'
ACCESS_BOUNDED_WARMUP_SHA256 = 'a374eeb24708450ccfd06885c8961dfcebecd8ff5c081e7d6d8da251525fd321'
ACCESS_ALL_NEIGHBORS_SHA256 = '29b3f16331b7022db212eea4ecaee973753028c8f4a6db9c53569b5e7e062722'
ACCESS_BUILDING_LOAD_SHA256 = 'f0723e132fe1cc9808a1e2aebf63d109c0a2c54fa46bc7b5098316becd1a64c2'
ACCESS_INCREMENTAL_SHA256 = '7e3b880ff83020823c19e0b2b070617ff9ea30ce6aa369dcae421d0dae8032cb'
ACCESS_BEFORE_DEFAULT_WORKERS_SHA256 = '7efe0c4773e128a137a6f564e80db30273c342e98f50b29ff96ac17d00d2fb78'
ACCESS_BEFORE_ACCESS_READ_SHA256 = 'a4dc8fa3ca8470511c4620c33c33c6450bbefc5261a2e5990d06a37facb3edfa'
ACCESS_BEFORE_SHARED_LOAD_SHA256 = '86b6127ee46a4c7890cb37bc000fbb4780cd918e9a1eec8f1a2885e200deec45'
ACCESS_BEFORE_MANAGED_OWNER_SHA256 = '164bb13a7b192a704d742cd659c03b0a83cc5ad460d7dbfeaf0b4f445456ef19'
ACCESS_BEFORE_NUMERIC_NEGATIVE_PROOF_SHA256 = 'e07a517e71731161db7d384d1854c74cb3cee50d0d00f443c25f87a2dba2de8c'
ACCESS_BEFORE_REPLACEMENT_REMOVAL_SHA256 = '28d65f9983785896351e142ae296e36e190313799ab34d30b541d6395634ad43'
ACCESS_BEFORE_SUCCESSIVE_REMOVAL_SHA256 = '74821e54987b40d5bde5b005495fa754717e56b71a870286c770d43a49123445'
ACCESS_BEFORE_LOCAL_REMOVAL_SHA256 = '039e14ad6b76c7e62759c479a5a7b979515ff6016b6d16c5e0228cf4b93d3036'
ACCESS_BEFORE_BUILDING_USER_INDEX_SHA256 = 'ee9436a666c1a0dfee4e05572963d619ddb9c9ce8e8acfc4b4a980ed5384e753'
ACCESS_BEFORE_NATIVE_COVERAGE_SHA256 = 'fe3c1438d8e4147d5977bc89a12fe562aad25b1e2b979fd3ae4a7c50ec979921'
ACCESS_BEFORE_DEMAND_EGRESS_SHA256 = '837a7ee2f5823f43ba2c61b55d79ffaf1d89b0100f85826794f153de51d2ce72'
ACCESS_BEFORE_LOADING_DISPLAY_SHA256 = '84436f16e244b390a8405e277dbc4e190fb2d24ba97bed0ba2028c788c87fe85'
ACCESS_BEFORE_LOAD_PROGRESS_SHA256 = '91228981fef403641055d47f8b1fa5c5e9b24c51517d58a51cd3c224c7354b63'
ACCESS_BEFORE_BUILDING_GRACE_SHA256 = '2419c1afeeb4f10f0fb6f03641f312606c24bedf2b9877c124b3335294ea4e5d'
ACCESS_BEFORE_LOCAL_BUILDING_SHA256 = '2c666d50abaee9e7d09e451464ae554b4b7315f23d9e9a779f12883ad95321c4'
ACCESS_BEFORE_SHARED_TRANSFER_SHA256 = 'e57236a2bca228b7c935cc2427a7d81b5d9f996aa74eb95679910b80e9496155'
ACCESS_BEFORE_NEARBY_ALIGHT_SHA256 = '545f0239a5d700069b216e8b0ed38f93d770817f15cfc384b1bebba55dd81899'
ACCESS_BEFORE_PARTIAL_STATION_SHA256 = 'c0e71e3bf4a585782bf9b0a35102eac1395da204d8c7fc8a3a14a112091523b8'
ACCESS_BEFORE_BOUNDED_STATION_SHA256 = 'cd2cdba09c8d32a7dbb436b67ac142fd3e4699c0b8622accd1a8d60fcdb4ade6'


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
                           ACCESS_128_SHA256, ACCESS_COHORT_SHA256, ACCESS_035_SHA256,
                           ACCESS_036_SHA256, ACCESS_SERIAL_SHA256, ACCESS_ADAPTIVE_SHA256, ACCESS_BOUNDED_WARMUP_SHA256,
                           ACCESS_ALL_NEIGHBORS_SHA256, ACCESS_BUILDING_LOAD_SHA256, ACCESS_INCREMENTAL_SHA256,
                           ACCESS_BEFORE_BOUNDED_STATION_SHA256, ACCESS_BEFORE_PARTIAL_STATION_SHA256, ACCESS_BEFORE_NEARBY_ALIGHT_SHA256, ACCESS_BEFORE_SHARED_TRANSFER_SHA256, ACCESS_BEFORE_LOCAL_BUILDING_SHA256, ACCESS_BEFORE_BUILDING_GRACE_SHA256, ACCESS_BEFORE_LOAD_PROGRESS_SHA256, ACCESS_BEFORE_LOADING_DISPLAY_SHA256, ACCESS_BEFORE_DEMAND_EGRESS_SHA256, ACCESS_BEFORE_NATIVE_COVERAGE_SHA256, ACCESS_BEFORE_BUILDING_USER_INDEX_SHA256, ACCESS_BEFORE_LOCAL_REMOVAL_SHA256, ACCESS_BEFORE_SUCCESSIVE_REMOVAL_SHA256, ACCESS_BEFORE_REPLACEMENT_REMOVAL_SHA256, ACCESS_BEFORE_NUMERIC_NEGATIVE_PROOF_SHA256, ACCESS_BEFORE_MANAGED_OWNER_SHA256,
                           ACCESS_BEFORE_SHARED_LOAD_SHA256, ACCESS_BEFORE_ACCESS_READ_SHA256, ACCESS_BEFORE_DEFAULT_WORKERS_SHA256)
            or movement_contract(module) != MOVEMENT_SHA256):
        raise RuntimeError('步行图运行时契约不匹配')
    _walk_subject_hooks(module, h)
    if any(m.Name=='GetWalkRuntimeWorkerDiagnostics' for m in h.Methods):
        fields = [f for f in h.Fields if str(f.Name) == 'runtimeThreadStats']
        if len(fields) != 1 or not fields[0].IsStatic or [str(a.AttributeType.FullName) for a in fields[0].CustomAttributes] != ['System.ThreadStaticAttribute']:
            raise RuntimeError('步行运行线程诊断的线程静态字段失效')
    if any(m.Name=='RecordNativeWalkExpansion' for m in h.Methods):
        from loading_walk_native import observer_field
        observer_field(module)
    character = module.GetType('CharacterData')
    if helper_sha in (HELPER_SHA256, ACCESS_035_SHA256, ACCESS_036_SHA256, ACCESS_SERIAL_SHA256,
                      ACCESS_ADAPTIVE_SHA256, ACCESS_BOUNDED_WARMUP_SHA256, ACCESS_ALL_NEIGHBORS_SHA256,
                      ACCESS_BUILDING_LOAD_SHA256, ACCESS_INCREMENTAL_SHA256,
                      ACCESS_BEFORE_BOUNDED_STATION_SHA256, ACCESS_BEFORE_PARTIAL_STATION_SHA256, ACCESS_BEFORE_NEARBY_ALIGHT_SHA256, ACCESS_BEFORE_SHARED_TRANSFER_SHA256, ACCESS_BEFORE_LOCAL_BUILDING_SHA256, ACCESS_BEFORE_BUILDING_GRACE_SHA256, ACCESS_BEFORE_LOAD_PROGRESS_SHA256, ACCESS_BEFORE_LOADING_DISPLAY_SHA256, ACCESS_BEFORE_DEMAND_EGRESS_SHA256, ACCESS_BEFORE_NATIVE_COVERAGE_SHA256, ACCESS_BEFORE_BUILDING_USER_INDEX_SHA256, ACCESS_BEFORE_LOCAL_REMOVAL_SHA256, ACCESS_BEFORE_SUCCESSIVE_REMOVAL_SHA256, ACCESS_BEFORE_REPLACEMENT_REMOVAL_SHA256, ACCESS_BEFORE_NUMERIC_NEGATIVE_PROOF_SHA256, ACCESS_BEFORE_MANAGED_OWNER_SHA256,
                      ACCESS_BEFORE_SHARED_LOAD_SHA256, ACCESS_BEFORE_ACCESS_READ_SHA256, ACCESS_BEFORE_DEFAULT_WORKERS_SHA256) or any(m.Name == _SEGMENT_INDEX_GETTER for m in character.Methods):
        _validate_walk_segment_index(character)
    step=next(m for m in module.GetType('GameState').Methods if m.Name=='SimulationStep')
    payload=frame_payload(step)
    if any(m.Name=='StageOwnsWalkFrame' for m in h.Methods) and len(payload) not in (2,10):
        raise RuntimeError('乘客阶段步行模拟帧必须独立于算路开关')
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
        _configure_native_anchor_shadow(module, old)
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
        from loading_walk_native import observer_field
        observer_field(module,create=True)
        module.Types.Remove(old)
        new = merge_helper(module, template, 'CIM2WalkTiming')
        _configure_native_anchor_shadow(module, new)
        members = {str(v.FullName): v for t in walk([new]) for v in [t, *t.Methods, *t.Fields]}
        for instruction, name in hooks:
            instruction.Operand = members[name]
        if any(m.Name=='StageOwnsWalkFrame' for m in new.Methods):
            step=next(m for m in module.GetType('GameState').Methods if m.Name=='SimulationStep')
            wake=next((op.Operand for op in frame_payload(step) if
                str(op.Operand)=='System.Void CIM2ArrivalMargin::WakeWalkRequests(GameState)'),None)
            if wake is not None:bind_arrival_wake(module,wake.Resolve())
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
        _walk_subject_hooks(module, new, install=True)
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
