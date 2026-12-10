"""Apply independently audited transit corrections to a Cecil module before writing."""
def revise_transit(module, service_name, candidate_name, max_name):
    from Mono.Cecil import MethodAttributes, MethodDefinition, ParameterDefinition
    from Mono.Cecil.Cil import VariableDefinition
    from Mono.Cecil.Cil import Instruction, OpCodes
    def walk(types):
        for t in types:
            yield t
            yield from walk(t.NestedTypes)
    types=list(walk(module.Types))
    line=next(t for t in types if str(t.Name)=="LineData")
    path=next(t for t in types if str(t.Name)=="PathFindAction")
    segment=next(t for t in types if str(t.Name)=="Segment")
    nxt=next(f for f in segment.Fields if str(f.Name)=="m_tempPathNext")
    service=next(m for m in line.Methods if str(m.Name)==service_name)
    service.Attributes=MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig
    il=service.Body.GetILProcessor()
    # I4 * I8 is not valid ECMA-335 arithmetic; widen before loading ticks.
    for ins in list(service.Body.Instructions):
        if str(ins.OpCode)=="ldc.i8" and int(ins.Operand)==10000000 and str(ins.Previous.OpCode)=="mul":
            il.InsertBefore(ins, Instruction.Create(OpCodes.Conv_I8))
    for name in (candidate_name,max_name):
        m=next(m for m in path.Methods if str(m.Name)==name)
        il=m.Body.GetILProcessor()
        current=m.Body.Variables[0]
        items=list(m.Body.Instructions)
        success=next(i for i in reversed(items) if str(i.OpCode)=="ldc.i4.1" and str(i.Next.OpCode)=="ret")
        # A terminal seed links to itself in the native graph, not to null.
        advance=next(i.Previous for i in reversed(items) if str(i.OpCode)=="ldfld" and getattr(i.Operand,"Name","")=="m_tempPathNext")
        if str(advance.Previous.OpCode) in ("beq", "beq.s") and advance.Previous.Operand == success:
            continue
        for x in (Instruction.Create(OpCodes.Ldloc,current),Instruction.Create(OpCodes.Ldfld,nxt),Instruction.Create(OpCodes.Ldloc,current),Instruction.Create(OpCodes.Beq,success)):
            il.InsertBefore(advance,x)
    execute=next(m for m in path.Methods if str(m.Name)=="Execute")
    items=list(execute.Body.Instructions)
    # Native queue test is ldloc.1 / brtrue; selected result is ldloc V_9.
    queue=next(i for i in items if str(i.OpCode)=="ldloc.1" and str(i.Next.OpCode) in ("brtrue","brtrue.s"))
    for ins in items:
        if str(ins.OpCode)=="call" and getattr(ins.Operand,"Name","") in (candidate_name,candidate_name + "Segment",max_name):
            if str(ins.Next.OpCode) not in ("brfalse","brfalse.s"):
                raise RuntimeError("Unexpected transit guard branch")
            ins.Next.Operand=queue

    # Native branches jump directly to the original candidate load. Route them
    # through the max-lines guard too; InsertBefore alone does not retarget IL.
    maximum_call=next(i for i in items if str(i.OpCode)=="call" and getattr(i.Operand,"Name","")==max_name)
    maximum_start=maximum_call.Previous.Previous
    candidate_load=next(i.Previous for i in items
                        if str(i.OpCode) in ("stloc","stloc.s") and str(i.Operand)=="V_9"
                        and str(i.Previous.OpCode) in ("ldloc","ldloc.s"))
    for branch in items:
        if branch.Operand==candidate_load:branch.Operand=maximum_start

    # A dedicated one-node helper avoids rescanning the already validated suffix.
    source=next(m for m in path.Methods if str(m.Name)==candidate_name)
    single_name=candidate_name + "Segment"
    single=next((m for m in path.Methods if str(m.Name)==single_name),None)
    if single is None:
        single=MethodDefinition(single_name,source.Attributes,source.ReturnType)
        path.Methods.Add(single)
    single.Parameters.Clear(); single.Body.Instructions.Clear(); single.Body.Variables.Clear(); single.Body.ExceptionHandlers.Clear()
    single.Body.InitLocals=True
    mapping={}
    for p in source.Parameters:
        n=ParameterDefinition(p.Name,p.Attributes,p.ParameterType); single.Parameters.Add(n); mapping[p]=n
    for v in source.Body.Variables:
        n=VariableDefinition(v.VariableType); single.Body.Variables.Add(n); mapping[v]=n
    for i in source.Body.Instructions:
        n=Instruction.Create(OpCodes.Nop); n.OpCode=i.OpCode; single.Body.Instructions.Add(n); mapping[i]=n
    for i in source.Body.Instructions:
        mapping[i].Operand=mapping.get(i.Operand,i.Operand) if i.Operand is not None else None
    sil=single.Body.GetILProcessor()
    success=next(i for i in reversed(list(single.Body.Instructions)) if str(i.OpCode)=="ldc.i4.1" and str(i.Next.OpCode)=="ret")
    service_call=next(i for i in single.Body.Instructions if str(i.OpCode)=="call" and getattr(i.Operand,"Name","")==service_name)
    skip=service_call.Next.Next
    sil.InsertAfter(skip,Instruction.Create(OpCodes.Br,success))
    first=single.Body.Instructions[0]
    for i in (Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Brfalse,success)):
        sil.InsertBefore(first,i)
    # Filter each popped segment before expanding predecessors. A closed route
    # must not mark shared upstream walking nodes visited and hide an open route.
    # Relocate the existing service call, preserving its configured literals.
    call=next(i for i in items if str(i.OpCode)=="call" and getattr(i.Operand,"Name","") in (candidate_name,single_name))
    call.Operand=module.ImportReference(single)
    # Finish native pop bookkeeping first: the node must enter the cleanup
    # chain and queue count must decrease even if service filtering rejects it.
    popped=next(i for i in items if str(i.OpCode)=="stloc.1"
                and str(i.Previous.OpCode)=="sub"
                and str(i.Previous.Previous.OpCode)=="ldc.i4.1"
                and str(i.Previous.Previous.Previous.OpCode)=="ldloc.1")
    anchor=popped.Next
    block=[call.Next,call,call.Previous,call.Previous.Previous,call.Previous.Previous.Previous,call.Previous.Previous.Previous.Previous]
    if block[-1] != anchor:
        il=execute.Body.GetILProcessor()
        for i in reversed(block):
            il.Remove(i)
            il.InsertBefore(anchor,i)
