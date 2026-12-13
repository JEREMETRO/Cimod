def bridge(m, capture=None, record=None):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O, VariableDefinition

    def method(owner, name):
        result, = [x for x in m.GetType(owner).Methods if x.Name == name]
        return result

    def arg(fn, n):
        return I.Create(O.Ldarg, fn.Parameters[n])

    def prefix(fn, ops):
        if capture:
            return capture(fn,ops)
        if record is not None:
            record.append((fn,len(ops),fn.Name not in ('Allowed','WindowActive')))
        il = fn.Body.GetILProcessor()
        first = fn.Body.Instructions[0]
        for op in ops:
            il.InsertBefore(first, op)
        fn.Body.MaxStackSize = max(10, fn.Body.MaxStackSize)

    def dispatch(name):
        return I.Create(O.Call, method('CIM2.Bus.BusDualDispatch', name))

    arrival = 'CIM2ArrivalMargin'
    stage = 'CIM2StageTransit'
    window = method(arrival, 'WindowActive')
    prefix(window, [arg(window, 0), dispatch('HasRoutingSchedule'),
                    I.Create(O.Brfalse, window.Body.Instructions[0]), I.Create(O.Ldc_I4_1), I.Create(O.Ret)])
    # All original search engines share the same segment and adjacency checks.
    fn = method(arrival, 'SegmentAllowed')
    segment = m.GetType('TransportPathSegment')
    fields = {str(f.Name):f for f in segment.Fields}
    node = VariableDefinition(segment)
    fn.Body.Variables.Add(node)
    original = fn.Body.Instructions[0]
    prefix(fn, [arg(fn, 1), I.Create(O.Isinst, segment), I.Create(O.Stloc, node),
                I.Create(O.Ldloc, node), I.Create(O.Brfalse, original),
                I.Create(O.Ldloc, node), I.Create(O.Ldfld, fields['m_line']),
                I.Create(O.Ldloc, node), I.Create(O.Ldfld, fields['m_stopIndex']),
                I.Create(O.Dup), I.Create(O.Ldc_I4_1), I.Create(O.Add),
                dispatch('IsContinuationAllowed'), I.Create(O.Brtrue, original),
                I.Create(O.Ldc_I4_0), I.Create(O.Ret)])
    fn = method(arrival, 'Allowed')
    prefix(fn, [arg(fn, 1), arg(fn, 2), I.Create(O.Call, method('CIM2.Bus.BusNativeRouting', 'CanTraverse')),
                I.Create(O.Brtrue, fn.Body.Instructions[0]), I.Create(O.Ldc_I4_0), I.Create(O.Ret)])

    for owner, name in [(arrival, 'NextBoard'), (arrival, 'ExpandedNextBoard'), (arrival, 'TimedBoard'),
                        (arrival, 'TimingBoard'), (stage, 'TimingBoard'), (stage, 'VehicleDeparture')]:
        if m.GetType(owner) is None:
            continue
        fn = method(owner, name)
        result = VariableDefinition(m.TypeSystem.Int64)
        fn.Body.Variables.Add(result)
        ops = [arg(fn, 0)]
        if name == 'TimedBoard':
            field, = [f for f in m.GetType(arrival+'/TimedLineView').Fields if f.Name == 'Line']
            ops.extend([I.Create(O.Brfalse, fn.Body.Instructions[0]), arg(fn, 0), I.Create(O.Ldfld, field)])
        ops.extend([arg(fn, 1), arg(fn, 2)])
        if name == 'TimingBoard':
            buffer = arg(fn, 5)
            gap = arg(fn, 4)
            ops.extend([arg(fn, 3), I.Create(O.Brtrue, gap), I.Create(O.Ldc_I4_M1),
                        I.Create(O.Br, buffer), gap, buffer])
        else:
            ops.extend(arg(fn, k) for k in range(3, fn.Parameters.Count))
        # A handled query returning -1 is final, even for empty schedules.
        prefix(fn, ops + [I.Create(O.Ldloca, result),
                          dispatch('TryVehicleDeparture' if name == 'VehicleDeparture' else 'TryNextBoard'),
                          I.Create(O.Brfalse, fn.Body.Instructions[0]), I.Create(O.Ldloc, result), I.Create(O.Ret)])


