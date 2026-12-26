"""Bounded continuation for the classic timed worker. Never touch simulation steps."""
def edit(module, remove=False):
    from System import Int32
    from Mono.Cecil.Cil import OpCodes as O, Instruction as I, VariableDefinition
    def method(key):
        fn,=[f for f in module.GetType('CIM2ArrivalMargin').Methods if f.Name==key]
        return fn
    batch=method('TryBatch')
    body=batch.Body
    il=body.GetILProcessor()
    call,=[i for i in body.Instructions if i.OpCode==O.Call and i.Operand.Name=='TimedSlice']
    assert call.Previous.OpCode==O.Ldloc_0
    first=call.Previous
    assert body.Variables[0].VariableType.FullName=='CIM2ArrivalMargin/TransitJob'
    if remove:
        remaining=body.Variables[body.Variables.Count-1]
        assert remaining.VariableType.FullName=='System.Int32'
        resume=call.Next
        for _ in range(16):resume=resume.Next
    else:
        remaining=VariableDefinition(module.TypeSystem.Int32)
        body.Variables.Add(remaining)
        resume=call.Next
        assert not any(i.Operand==first for i in body.Instructions if str(i.OpCode.OperandType).endswith('BrTarget'))
    assert resume.OpCode in (O.Brtrue,O.Brtrue_S)
    # Leave the original boolean on stack for every original exit. All original
    # cancellation, generation, budget and completion checks continue to apply.
    init=[I.Create(O.Ldc_I4,Int32(64)),I.Create(O.Stloc,remaining)]
    tail=[I.Create(O.Dup),I.Create(O.Brtrue,resume),
          I.Create(O.Ldloc_0),I.Create(O.Call,method('IsCancelled')),I.Create(O.Brtrue,resume),
          I.Create(O.Ldloc_0),I.Create(O.Call,method('Stale')),I.Create(O.Brtrue,resume),
          I.Create(O.Ldloc,remaining),I.Create(O.Ldc_I4_1),I.Create(O.Sub),I.Create(O.Dup),
          I.Create(O.Stloc,remaining),I.Create(O.Brfalse,resume),I.Create(O.Pop),
          I.Create(O.Br,first)]
    if not remove:
        for anchor,ops in [(first,init),(resume,tail)]:
            for i in ops:il.InsertBefore(anchor,i)
        return
    for cursor,ops in [(first.Previous.Previous,init),(call.Next,tail)]:
        for expected in ops:
            if cursor.OpCode!=expected.OpCode or cursor.Operand!=expected.Operand:
                raise ValueError('Classic worker continuation mismatch')
            following=cursor.Next
            il.Remove(cursor)
            cursor=following
    body.Variables.RemoveAt(body.Variables.Count-1)
