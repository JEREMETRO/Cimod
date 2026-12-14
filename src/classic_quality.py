"""Classic-only conservative tracking of quality reads, with reversible IL sites."""
def edit(m,remove=False):
    from Mono.Cecil import FieldDefinition,FieldAttributes,ArrayType,TypeReference
    from Mono.Cecil.Cil import OpCodes as O,Instruction as I,VariableDefinition
    owner=m.GetType('CIM2ArrivalMargin')
    action=m.GetType('PathManager/PathFindAction')
    segment=m.GetType('PathManager/Segment')
    job=m.GetType('CIM2ArrivalMargin/TransitJob')
    work=m.GetType('CIM2ArrivalMargin/TimedSearchWork')
    def field(t,name):
        result,=[f for f in t.Fields if f.Name==name]
        return result
    def extra(t,name,typ):
        if remove:return field(t,name)
        assert not any(f.Name==name for f in t.Fields)
        x=FieldDefinition(name,FieldAttributes.Public|FieldAttributes.NotSerialized,typ)
        t.Fields.Add(x)
        return x
    mark=extra(segment,'CIM2_QualityKey',m.TypeSystem.Int32)
    mask=extra(action,'CIM2_QualityReads',ArrayType(m.TypeSystem.Int32))
    def method(n):
        f,=[f for f in owner.Methods if f.Name==n]
        return f
    hooks={str(f.Name):f for f in m.GetType('CIM2.Bus.ClassicQuality').Methods}
    def get(f):return I.Create(O.Ldfld,f)
    def call(n):return I.Create(O.Call,hooks[n])
    def arg():return I.Create(O.Ldarg_0)
    def named(fn,key):
        return [i for i in fn.Body.Instructions if str(getattr(i.Operand,'Name',''))==key]
    def place(fn,anchor,ops,after=False):
        il=fn.Body.GetILProcessor()
        if remove:
            cursor=anchor.Next if after else anchor
            if not after:
                for op in ops:cursor=cursor.Previous
            for op in ops:
                if cursor.OpCode!=op.OpCode or cursor.Operand!=op.Operand:
                    raise ValueError((fn.Name,str(cursor),str(op)))
                following=cursor.Next
                il.Remove(cursor)
                cursor=following
        else:
            if not after:
                assert not any(i.Operand==anchor for i in fn.Body.Instructions if str(i.OpCode.OperandType).endswith('BrTarget'))
            for op in ops:
                if after:
                    il.InsertAfter(anchor,op)
                    anchor=op
                else:il.InsertBefore(anchor,op)
    # Each marker is immediately before the original data load. No label or
    # alternative can contribute a segment without recording its quality read.
    def record(fn,load):
        for i in named(fn,'m_quality'):
            place(fn,i,[I.Create(O.Dup),I.Create(O.Ldflda,mark)]+load()+[get(mask),call('Read')])
        for i in named(fn,'GetQuality'):
            place(fn,i,[I.Create(O.Dup)]+load()+[get(mask),call('Platform')])
    weight=method('SearchWeight')
    transfer=method('EarlierTimedTransfer')
    assert len(named(weight,'m_quality'))==1 and len(named(transfer,'m_quality'))==2 and len(named(transfer,'GetQuality'))==2
    record(weight,lambda:[arg()])
    record(transfer,lambda:[arg(),get(field(work,'Action'))])
    timed=method('TimedSlice')
    head,=named(timed,'TimedWork')[:1]
    place(timed,head,[I.Create(O.Dup),get(field(job,'Action')),I.Create(O.Ldflda,mask),call('Begin')])
    stale=method('Stale')
    # Any future new caller must be audited for exclusive ownership.
    callers={str(f.Name) for f in owner.Methods if f.HasBody and any(
        i.Operand==stale for i in f.Body.Instructions if i.OpCode==O.Call)}
    # The token suffix depends on which optional patches were installed first.
    import re
    assert len(callers)==3 and {'Poll','TryBatch'} <= callers,callers
    backup,=callers-{'Poll','TryBatch'}
    assert re.fullmatch(r'CIM2_SimOriginal_[0-9]+',backup),backup
    assert str(method(backup).FullName)==(
        'System.Boolean CIM2ArrivalMargin::'+backup+'(PathManager/PathFindAction,PathManager/Layer)')
    anchor,=named(stale,'CompareExchange')
    place(stale,anchor,[arg(),get(field(job,'Generation')),arg(),get(field(job,'Completed')),
                         arg(),get(field(job,'Action')),get(mask),call('Compare')],True)
    change=method('ChangedSegment')
    gen=field(owner,'DataGeneration')
    if remove:old=change.Body.Variables[change.Body.Variables.Count-1]
    else:
        old=VariableDefinition(m.TypeSystem.Int32)
        change.Body.Variables.Add(old)
    anchor,=named(change,'CIM2_TransitLayer')
    place(change,anchor,[I.Create(O.Ldsfld,gen),I.Create(O.Stloc,old)])
    anchor,=named(change,'ChangedRouting')
    ops=[I.Create(O.Ldloc,old),I.Create(O.Ldsfld,gen),I.Create(O.Ldarg_1),I.Create(O.Ldflda,mark),call('Key')]
    for n,key in [(2,'m_length'),(4,'m_cost')]:
        ops.extend([I.Create(O.Ldarg_1),get(field(segment,key)),I.Create(O.Ldarg,change.Parameters[n])])
    place(change,anchor,ops+[call('Record')],True)
    if remove:
        change.Body.Variables.Remove(old)
        segment.Fields.Remove(mark)
        action.Fields.Remove(mask)
