"""Bind standalone bus passenger guards to independently verified native methods."""

PATH_SIGNATURE = 'System.Void PathManager/PathFindAction::Execute(PathManager/Layer)'
ONBOARD_SIGNATURE = 'System.Boolean CitizenData::TickTransport(System.UInt32,System.UInt64&)'
SEGMENT = 'PathManager/Segment'
TRANSPORT = 'TransportPathSegment'
OWNER = 'CIM2.Bus.BusNativeRouting'


def _local(instruction, operation, slot):
    return instruction is not None and (
        str(instruction.OpCode) == f'{operation}.{slot}' or (
            str(instruction.OpCode) in (operation, operation + '.s')
            and int(getattr(instruction.Operand, 'Index', -1)) == slot))


def _field(instruction, signature):
    return instruction is not None and str(instruction.OpCode) == 'ldfld' and str(instruction.Operand) == signature


def _branch(instruction, opcode):
    return instruction is not None and str(instruction.OpCode) in (opcode, opcode + '.s')


def _body(method, signature, locals_):
    if str(method.FullName) != signature or not method.HasBody or not method.HasThis:
        raise RuntimeError('Invalid native bus passenger method: ' + str(method.FullName))
    variables = method.Body.Variables
    if any(slot >= variables.Count or str(variables[slot].VariableType.FullName) != kind for slot, kind in locals_.items()):
        raise RuntimeError('Native bus passenger local types changed: ' + signature)
    return list(method.Body.Instructions), variables


def _member(owner, name, *parameters):
    expected = f'System.Boolean {OWNER}::{name}({",".join(parameters)})'
    found = [method for method in owner.Methods if str(method.FullName) == expected and not method.HasThis]
    if str(owner.FullName) != OWNER or len(found) != 1:
        raise RuntimeError('Native bus routing contract missing: ' + expected)
    return found[0]


def _increment_loop(target, slot):
    return (_local(target, 'ldloc', slot) and str(target.Next.OpCode) == 'ldc.i4.1'
            and str(target.Next.Next.OpCode) == 'add' and _local(target.Next.Next.Next, 'stloc', slot))


def _path_anchor(items, slot, loop, producer, list_name):
    found = []
    for index, store in enumerate(items):
        if index < 5 or index + 2 >= len(items) or not _local(store, 'stloc', slot):
            continue
        load, branch = store.Next, store.Next.Next
        if not _local(load, 'ldloc', slot) or not _branch(branch, 'brfalse') or not _increment_loop(branch.Operand, loop):
            continue
        if producer == 'endpoint':
            if not (_field(items[index-1], f'{SEGMENT} PathManager/PathFindAction/SegmentItem::m_segment')
                    and _field(items[index-4], f'PathManager/PathFindAction/SegmentItem[] PathManager/PathFindAction::{list_name}')):
                continue
        else:
            if not (str(items[index-1].OpCode) == 'ldelem.ref' and _local(items[index-2], 'ldloc', loop)
                    and _field(items[index-3], f'{SEGMENT}[] {SEGMENT}::m_connectedFrom')
                    and _local(items[index-4], 'ldloc', 10)):
                continue
        found.append((branch.Next, branch.Operand))
    if len(found) != 1:
        raise RuntimeError('Native bus path loop anchor changed: ' + (list_name or producer))
    return found[0]


def path_filter_anchors(method):
    items, variables = _body(method, PATH_SIGNATURE, {4: SEGMENT, 6: SEGMENT, 10: SEGMENT, 12: SEGMENT})
    return (
        (_path_anchor(items, 4, 3, 'endpoint', 'm_startSegments'), (variables[4],), 'CanBoard'),
        (_path_anchor(items, 6, 5, 'endpoint', 'm_endSegments'), (variables[6],), 'CanAlight'),
        (_path_anchor(items, 12, 11, 'neighbor', None), (variables[12], variables[10]), 'CanTraverse'),
    )


def _widen_branches(method):
    from Mono.Cecil.Cil import OpCodes
    for instruction in method.Body.Instructions:
        if str(instruction.OpCode.OperandType) == 'ShortInlineBrTarget':
            instruction.OpCode = getattr(OpCodes, str(instruction.OpCode.Code)[:-2])


def install_path_filters(method, helper):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    anchors = [(points, variables, _member(helper, name, *([SEGMENT] * len(variables))))
               for points, variables, name in path_filter_anchors(method)]
    calls = []
    il = method.Body.GetILProcessor()
    for (anchor, skip), variables, target in anchors:
        call = I.Create(O.Call, target)
        for instruction in [*(I.Create(O.Ldloc, v) for v in variables), call, I.Create(O.Brfalse, skip)]:
            il.InsertBefore(anchor, instruction)
        calls.append(call)
    method.Body.MaxStackSize = max(method.Body.MaxStackSize, 4)
    _widen_branches(method)
    return tuple(calls)


def onboard_filter_anchor(method):
    items, variables = _body(method, ONBOARD_SIGNATURE, {1: TRANSPORT, 3: 'LineData', 4: TRANSPORT})
    found = []
    for index in range(2, len(items) - 5):
        store, load, line, current_line, matches, transfers = items[index:index+6]
        if (not _local(store, 'stloc', 4) or str(items[index-1].OpCode) != 'castclass'
                or str(items[index-1].Operand) != TRANSPORT or str(items[index-2].OpCode) != 'ldelem.ref'
                or not _local(load, 'ldloc', 4) or not _field(line, f'LineData {TRANSPORT}::m_line')
                or not _local(current_line, 'ldloc', 3) or not _branch(matches, 'beq')
                or not _branch(transfers, 'br')):
            continue
        if (_local(matches.Operand, 'ldloc', 4) and _local(matches.Operand.Next, 'stloc', 1)
                and _local(transfers.Operand, 'ldloc', 1)
                and _field(transfers.Operand.Next, f'LineData {TRANSPORT}::m_line')):
            found.append((matches, transfers.Operand))
    if len(found) != 1:
        raise RuntimeError('Native bus same-line continuation anchor changed')
    return found[0], (variables[1], variables[4])


def install_onboard_filter(method, helper):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    (takes_same_line, leaves_same_line), (current, following) = onboard_filter_anchor(method)
    target = _member(helper, 'CanContinue', 'CitizenData', TRANSPORT, TRANSPORT)
    anchor = takes_same_line.Operand
    il = method.Body.GetILProcessor()
    entry = I.Create(O.Ldarg_0)
    call = I.Create(O.Call, target)
    for instruction in (entry, I.Create(O.Ldloc, current), I.Create(O.Ldloc, following), call, I.Create(O.Brfalse, leaves_same_line)):
        il.InsertBefore(anchor, instruction)
    takes_same_line.Operand = entry
    method.Body.MaxStackSize = max(method.Body.MaxStackSize, 4)
    _widen_branches(method)
    return call


def verify_arrival_path_filters(module, *, allow_previous_access=False):
    """An existing Arrival owner can replace the standalone path guards."""
    from arrival_patch import routing_runtime_version
    owner = module.GetType('CIM2ArrivalMargin')
    version = routing_runtime_version(module)
    if owner is None or (version not in ('current', 'serial-nsf', '0.3.6') and not
                         (allow_previous_access and version in ('access-v4-cohort','pre-candidate-refresh','pre-quality'))):
        raise RuntimeError('Bus routing requires the verified current Arrival component')
    path = module.GetType('PathManager/PathFindAction')
    execute = next((m for m in path.Methods if str(m.FullName) == PATH_SIGNATURE), None)
    if execute is None:
        raise RuntimeError('Arrival passenger path entry missing')
    instructions, _ = _body(execute, PATH_SIGNATURE, {10: SEGMENT})
    for name in ('SegmentAllowed', 'Finish'):
        methods = [m for m in owner.Methods if str(m.Name) == name]
        calls = [instruction for instruction in instructions if str(instruction.OpCode) == 'call'
                 and len(methods) == 1 and instruction.Operand == methods[0]]
        if len(calls) != 1:
            raise RuntimeError('Arrival bus routing call missing: ' + name)
        call = calls[0]
        if name == 'SegmentAllowed':
            if (not _local(call.Previous, 'ldloc', 10) or str(call.Previous.Previous.OpCode) != 'ldarg.0'
                    or not _branch(call.Next, 'brfalse') or not _local(call.Next.Operand, 'ldloc', 1)):
                raise RuntimeError('Arrival passenger filter position changed')
        elif (str(call.Next.OpCode) != 'ldarg.0' or str(call.Next.Next.OpCode) != 'ldnull'
              or str(call.Next.Next.Next.OpCode) != 'stfld'
              or str(getattr(call.Next.Next.Next.Operand, 'Name', '')) != 'CIM2_TransitSnapshot'):
            raise RuntimeError('Arrival passenger result filter position changed')
    return True
