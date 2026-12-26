"""Attest the native pedestrian search used with isolated loading graphs."""

CONTRACT_METHOD = 'CIM2_CanUseLoadingWalk'
OBSERVER_FIELD = 'CIM2_WalkRoadObserver'
OBSERVER_METHOD = 'RecordNativeWalkExpansion'
# The checked implementation of Execute only mutates its action, priority
# buffer and the scratch fields on the supplied graph. See the companion
# kernels for the road-only exits and request-local random generator.
NATIVE_BODIES = (
    ('PathManager/PathFindAction','CIM2_ConfirmedNoWalk','3c8ae47992cf29311dae0282de1fabe6ac9df92b5ea1756fe9819c7025d599d3'),
    ('PathManager/PathFindAction','CIM2_PathWithinMaxLines','04c29db1b6ec03dc7189066b3e81ddc3df467d5b51d7fe45446bbffe23244595'),
    ('PathManager/PathFindAction','CIM2_PathWithinServiceHoursSegment','8577312f494b106fc1f776ed612a228301039a1d5a24826033b662730716ecd5'),
    ('PathManager/PathFindAction','CIM2_SimPathHasTerminal','da0d8b7c89b7679b5084c847f9c2f8b7362a18fb9081290ec764c3166c9e3a8a'),
    ('PathManager/Segment','GetConnectionLengthFrom','c9ef07e1c32bdda169cf72264f8d9eebb8e1f5d20bee334f4a293dc17b2b040d'),
    ('PathManager/Action','Execute','de1f170668450a2fc31f1a626c017abdca6a53498e4b28b6e9b42390b5fea56a'),
    ('PathManager','CIM2_TagWalkRequest','08dca100b1b1c5bf71bb5dbf603119c1e11331bb1b0f33cc21fc58c406ceb035'),
    ('CIM2ArrivalMargin','GetWindow','9e21247a25fed31dad732e85a7acd02f80233c8a467d6f2e864dfd06fd34b2b3'),
    ('CIM2ArrivalMargin','SegmentAllowed','bc87fbcbfa8358fb7e0f24e0b789ddc8a662e5a69912afc37544866d2d1f70b0'),
    # The shared-layout branch follows the unchanged no-transit exit.
    ('CIM2ArrivalMargin','Prepare',(
        'f624b4fdacb4689cf5be2f1307254ace4eaafa74233e0bd565ed95c8a40b266f',
        '7c526cab796a8927c89194dbe898b938ecfe52ad270bc2adbc81505ff4df3931',
    )),
    ('CIM2ArrivalMargin','Failure','54a958a749800047cdf7106bbaa70489e59571e3a29a5264a5ad2d2f8eec8e07'),
    ('CIM2ArrivalMargin','FailureCore',(
        'e84ae830e6113ea63e557e3e70f9d1b1519124e08c72010cb34c0c53717a7de1',
        '2ffc894d02cd698a0dadd497d5a072adafbea08cbd9ccc75280bc9adfb7fb011',
    )),
    ('CIM2ArrivalMargin','Finish','b4acc59f0ccfb53be80234fe135b62a1d85f905ba12edaa0715906db75bd8101'),
    ('CIM2ArrivalMargin','TryBatch',(
        '42d655c6bd2dd89acfaa6d965dcb71fd64690587df5255418b5bcecb31f4f674',
        '6f70297274d7d7fbfe7be5e7f80c0ecf786884da789414cdc4616283dc6ac1a8',
        'e9ce1c2b5637231075680e33062ee3b2311f3a9648bba3f589ef06f0bd409050',
    )),
)
EXECUTE_BODY = 'f230ef4910524849c2059193a81608bc4c3aa6a56b8dc40ae56db2fb672c62fd'
REQUEST_PARAMETERS = ('requiredMask','groupPenalty','qualityPenalty','costPenalty',
                      'start1','startOffset1','end1','endOffset1',
                      'start2','startOffset2','end2','endOffset2','seed')


def execute_digest(method):
    """Normalize only fixed slots for the public service/max-line options."""
    from simulation_optimization import method_digest
    targets = {('CIM2ArrivalMargin','Prepare'):2, ('CIM2ArrivalMargin','Finish'):3,
               ('PathManager/PathFindAction','CIM2_PathWithinServiceHoursSegment'):3,
               ('PathManager/PathFindAction','CIM2_PathWithinMaxLines'):1}
    options = set()
    for instruction in method.Body.Instructions:
        if (str(instruction.OpCode)=='ldstr' and str(instruction.Operand)=='CIM2_PREFLIGHT_BEGIN'
                and str(instruction.Next.OpCode)=='pop'):
            options.add(instruction.Next.Next)
        if str(instruction.OpCode)!='call':
            continue
        target = instruction.Operand
        key = (str(target.DeclaringType.FullName), str(target.Name))
        predecessor = instruction.Previous
        for _ in range(targets.get(key,0)):
            options.add(predecessor)
            predecessor = predecessor.Previous
    if len(options)!=10 or any(str(i.OpCode)!='ldc.i4' for i in options):
        return None
    return method_digest(method,normalized_literals=options)


def recognized(module):
    from simulation_optimization import _method, method_digest
    road = module.GetType('RoadPathSegment')
    if road is None or str(road.BaseType.FullName)!='PathManager/Segment' or any(
            m.Name=='GetConnectionLengthFrom' for m in road.Methods):
        return False
    try:
        for owner,name,digest in NATIVE_BODIES:
            approved=(digest,) if isinstance(digest,str) else digest
            if method_digest(_method(module.GetType(owner),name)) not in approved:
                return False
        action = module.GetType('PathManager/PathFindAction')
        random = module.GetType('FixedMath')
        constructors = [m for m in action.Methods if m.Name=='.ctor' and m.Parameters.Count==13]
        generator = [m for m in random.Methods if m.Name=='Random' and m.Parameters.Count==2]
        return (len(constructors)==len(generator)==1 and
                tuple(str(p.Name) for p in constructors[0].Parameters)==REQUEST_PARAMETERS and
                method_digest(constructors[0])=='29b989d8ec95bbd7281b49d2f77393fe8ee41f25bfc20bc74c1e0b31465bdad7' and
                method_digest(generator[0])=='da2a36a9049c076a9b2ae88dd7e91b32280a0a81f040d629723fc8c99ae496c0' and
                execute_digest(_method(action,'Execute'))==EXECUTE_BODY)
    except (AttributeError,RuntimeError):
        return False


def observer_field(module,create=False):
    from Mono.Cecil import FieldAttributes, FieldDefinition
    owner=module.GetType('PathManager/PathFindAction')
    fields=[f for f in owner.Fields if f.Name==OBSERVER_FIELD]
    if not fields and create:
        field=FieldDefinition(OBSERVER_FIELD,FieldAttributes.Assembly,module.TypeSystem.Object)
        owner.Fields.Add(field)
        return field
    if (len(fields)!=1 or fields[0].Attributes!=FieldAttributes.Assembly
            or str(fields[0].FieldType.FullName)!='System.Object'):
        raise RuntimeError('加载道路依赖记录字段契约不匹配。')
    return fields[0]


def install_observer(module):
    """Attach after recognizing the complete native search."""
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    from simulation_optimization import _method, _widen
    owner=module.GetType('CIM2WalkTiming')
    if owner is None or not any(m.Name==OBSERVER_METHOD for m in owner.Methods):
        return
    field=observer_field(module)
    observer=_method(owner,OBSERVER_METHOD)
    execute=_method(module.GetType('PathManager/PathFindAction'),'Execute')
    if (not observer.IsStatic or str(observer.ReturnType.FullName)!='System.Void' or
            [str(p.ParameterType.FullName) for p in observer.Parameters]!=['PathManager/PathFindAction','PathManager/Segment']):
        raise RuntimeError('加载道路依赖记录方法契约不匹配。')
    checks=[i for i in execute.Body.Instructions if str(i.OpCode)=='call' and
            str(i.Operand)=='System.Boolean CIM2ArrivalMargin::SegmentAllowed(PathManager/PathFindAction,PathManager/Segment)']
    if len(checks)!=1:
        raise RuntimeError('无法识别原生步行队列展开位置。')
    node=checks[0].Previous
    anchor=node.Previous
    if str(node.OpCode)!='ldloc' or str(node.Operand)!='V_10' or anchor.OpCode!=O.Ldarg_0:
        raise RuntimeError('原生步行展开栈契约不匹配。')
    if any(i.Operand==anchor for i in execute.Body.Instructions):
        raise RuntimeError('原生步行展开入口存在预期外跳转。')
    il=execute.Body.GetILProcessor()
    for item in (I.Create(O.Ldarg_0),I.Create(O.Ldfld,field),I.Create(O.Brfalse,anchor),
                 I.Create(O.Ldarg_0),I.Create(O.Ldloc,node.Operand),I.Create(O.Call,observer)):
        il.InsertBefore(anchor,item)
    _widen(execute)


def install(module):
    from Mono.Cecil import MethodAttributes, MethodDefinition
    from Mono.Cecil.Cil import Instruction, OpCodes
    owner = module.GetType('PathManager')
    if any(m.Name==CONTRACT_METHOD for m in owner.Methods):
        raise RuntimeError('加载期并行步行契约已被占用。')
    if not recognized(module):
        return False
    flags = MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig
    contract = MethodDefinition(CONTRACT_METHOD,flags,module.TypeSystem.Boolean)
    owner.Methods.Add(contract)
    contract.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1))
    contract.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
    install_observer(module)
    return True


def loading_calls(module):
    """Find walking calls at the patched load handoff and the original StartGame."""
    from simulation_optimization import _method
    sites = (('GameState','Update'),('LoadingBar','Update'),('GameState','StartGame'))
    return tuple([str(i.Operand.Name) for i in _method(module.GetType(owner),name).Body.Instructions
                  if str(i.OpCode)=='call' and str(i.Operand.DeclaringType.FullName)=='CIM2WalkTiming']
                 for owner,name in sites)
