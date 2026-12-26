"""Match native path reconstruction terminals before counting line groups."""

FINITE = 'CIM2_SimPathHasTerminal'
GUARD = 'CIM2_PathWithinMaxLines'


def has_liveness_fix(module):
    path = next((t for t in module.Types if str(t.Name) == 'PathManager'), None)
    action = next((t for t in path.NestedTypes if str(t.Name) == 'PathFindAction'), None) if path else None
    names = {str(m.Name) for m in action.Methods} if action else set()
    return FINITE in names


# Normalized IL from the unaccelerated 0.3.6 path guard after exact rev. 2 removal.
_RELEASE_036_GUARD = 'c9d31726921ae77471f13a56e4f0d221f14d0d2718f04288d3c1bb01b03a6e4c'


def migrate_shared_guard(module):
    """Establish the shared line-limit guard when moving from a released runtime."""
    action=module.GetType('PathManager/PathFindAction')
    if action is None:
        return False
    guards=[m for m in action.Methods if str(m.Name)==GUARD]
    if not guards:
        return False
    markers=[m for m in action.Methods if str(m.Name)==FINITE]
    if len(guards)!=1 or len(markers)>1:
        raise RuntimeError('线路数检查组件重复。')
    if markers:
        calls=[i for i in guards[0].Body.Instructions if str(i.OpCode)=='call' and i.Operand==markers[0]]
        if len(calls)!=1:
            raise RuntimeError('线路数检查组件的原生引用不匹配。')
        return False
    from simulation_optimization import method_digest
    if method_digest(guards[0])!=_RELEASE_036_GUARD:
        raise RuntimeError('旧版线路数检查组件校验失败。')
    repair_max_lines(module,action,module.GetType('PathManager/Segment'))
    return True


def repair_max_lines(module, action, segment):
    from Mono.Cecil import MethodDefinition, MethodAttributes, ParameterDefinition, ParameterAttributes
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O, VariableDefinition

    guard = next(m for m in action.Methods if str(m.Name) == GUARD)
    fields = {str(f.Name): f for f in segment.Fields}
    nxt, end = fields['m_tempPathNext'], fields['m_end']
    finite = MethodDefinition(FINITE, MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig,
                              module.TypeSystem.Boolean)
    finite.Parameters.Add(ParameterDefinition('candidate', ParameterAttributes(0), segment))
    previous=next((m for m in action.Methods if str(m.Name)==FINITE),None)
    if previous is not None:
        action.Methods.Remove(previous)
    action.Methods.Add(finite)
    finite.Body.InitLocals = True
    slow, fast, following = [VariableDefinition(segment) for _ in range(3)]
    for variable in (slow, fast, following): finite.Body.Variables.Add(variable)
    il = finite.Body.GetILProcessor()
    loop, ready, success, fail = [I.Create(O.Nop) for _ in range(4)]

    def emit(op, value=None):
        instruction = I.Create(op) if value is None else I.Create(op, value)
        il.Append(instruction)

    # Native reconstruction emits an initial end/start segment once and moves
    # forward when its successor differs. The next end is the actual terminal.
    emit(O.Ldarg_0); emit(O.Brfalse, success)
    emit(O.Ldarg_0); emit(O.Stloc, fast)
    emit(O.Ldloc, fast); emit(O.Ldfld, end); emit(O.Brfalse, ready)
    emit(O.Ldloc, fast); emit(O.Ldfld, nxt); emit(O.Ldloc, fast); emit(O.Beq, ready)
    emit(O.Ldloc, fast); emit(O.Ldfld, nxt); emit(O.Stloc, fast)
    il.Append(ready); emit(O.Ldloc, fast); emit(O.Stloc, slow)
    il.Append(loop)
    emit(O.Ldloc, fast); emit(O.Brfalse, success)
    emit(O.Ldloc, fast); emit(O.Ldfld, end); emit(O.Brtrue, success)
    emit(O.Ldloc, fast); emit(O.Ldfld, nxt); emit(O.Stloc, following)
    emit(O.Ldloc, following); emit(O.Brfalse, success)
    emit(O.Ldloc, following); emit(O.Ldloc, fast); emit(O.Beq, success)
    emit(O.Ldloc, following); emit(O.Ldfld, end); emit(O.Brtrue, success)
    emit(O.Ldloc, following); emit(O.Ldfld, nxt); emit(O.Stloc, fast)
    emit(O.Ldloc, fast); emit(O.Brfalse, success)
    emit(O.Ldloc, fast); emit(O.Ldloc, following); emit(O.Beq, success)
    emit(O.Ldloc, fast); emit(O.Ldfld, end); emit(O.Brtrue, success)
    emit(O.Ldloc, slow); emit(O.Ldfld, nxt); emit(O.Stloc, slow)
    emit(O.Ldloc, slow); emit(O.Ldloc, fast); emit(O.Beq, fail)
    emit(O.Br, loop)
    il.Append(success); emit(O.Ldc_I4_1); emit(O.Ret)
    il.Append(fail); emit(O.Ldc_I4_0); emit(O.Ret)
    finite.Body.MaxStackSize = 4

    body = guard.Body
    items = list(body.Instructions)
    current = body.Variables[0]
    first = VariableDefinition(module.TypeSystem.Boolean)
    body.Variables.Add(first)
    gil = body.GetILProcessor()
    success = next(i for i in reversed(items) if str(i.OpCode) == 'ldc.i4.1' and str(i.Next.OpCode) == 'ret')
    fail = next(i for i in reversed(items) if str(i.OpCode) == 'ldc.i4.0' and str(i.Next.OpCode) == 'ret')
    entry = items[0]
    # Disabled max-lines retains its exact bypass behavior.
    for instruction in (I.Create(O.Ldarg_1), I.Create(O.Brfalse, entry), I.Create(O.Ldarg_0),
                        I.Create(O.Call, finite), I.Create(O.Brfalse, fail)):
        gil.InsertBefore(entry, instruction)
    # Set the first-visit flag once, before the existing counting-loop label.
    previous_group = body.Variables[2]
    store = next(i for i in items if i.Operand == previous_group and str(i.OpCode) in ('stloc', 'stloc.s'))
    one, set_first = I.Create(O.Ldc_I4_1), I.Create(O.Stloc, first)
    gil.InsertAfter(store, one); gil.InsertAfter(one, set_first)
    # Existing branches converge on the original self-terminal check. Add the
    # native end condition there, after counting this segment's group.
    self_test = next(i.Previous for i in items if str(i.OpCode) == 'ldfld' and i.Operand == nxt)
    skip = I.Create(O.Nop)
    for instruction in (I.Create(O.Ldloc, current), I.Create(O.Ldfld, end), I.Create(O.Brfalse, skip),
                        I.Create(O.Ldloc, first), I.Create(O.Brfalse, success), skip,
                        I.Create(O.Ldc_I4_0), I.Create(O.Stloc, first)):
        gil.InsertBefore(self_test, instruction)
    body.MaxStackSize = max(8, body.MaxStackSize)
