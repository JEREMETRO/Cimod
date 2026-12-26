"""Async hooks are separately marked so repeated saves restore native entry IL."""
def remove_hooks(module):
    from Mono.Cecil.Cil import OpCodes
    def walk(ts):
        for t in ts:
            yield t
            yield from walk(t.NestedTypes)
    types={str(t.FullName):t for t in walk(module.Types)}
    setters={'SetOffset':('LineData/Stop','m_timeOffset'),'SetDirty':('LineData/Stop','m_pathDirty'),'SetDuration':('LineData','m_estimatedDuration'),'SetDepartureOffset':('LineData','m_departureOffset')}
    for t in types.values():
        if str(t.FullName).startswith('CIM2ArrivalMargin'): continue
        for m in t.Methods:
            if not m.HasBody: continue
            for i in m.Body.Instructions:
                if str(i.OpCode)=='call' and str(getattr(getattr(i.Operand,'DeclaringType',None),'Name',''))=='CIM2ArrivalMargin' and str(getattr(i.Operand,'Name','')) in setters:
                    owner,name=setters[str(i.Operand.Name)]
                    i.OpCode=OpCodes.Stfld;i.Operand=next(f for f in types[owner].Fields if str(f.Name)==name)
            items=list(m.Body.Instructions)
            while True:
                start=next((i for i in items if str(i.Operand)=='CIM2_ASYNC_BEGIN'),None)
                if start is None: break
                p=items.index(start)
                q=next(k for k in range(p+1,len(items)) if str(items[k].Operand)=='CIM2_ASYNC_END')+2
                removed=items[p:q];anchor=items[q] if q<len(items) else None
                for i in items:
                    if i.Operand in removed:i.Operand=anchor
                for i in removed:m.Body.GetILProcessor().Remove(i)
                items=list(m.Body.Instructions)

def install_hooks(module,types,methods,path,execute,core,enabled,gap,buffer,destination_location):
    from Mono.Cecil import MethodDefinition, MethodAttributes
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O, MethodBody, ExceptionHandler, ExceptionHandlerType
    from System import Int32
    def block(method,anchor,items):
        il=method.Body.GetILProcessor()
        for i in [I.Create(O.Ldstr,'CIM2_ASYNC_BEGIN'),I.Create(O.Pop)]+items+[I.Create(O.Ldstr,'CIM2_ASYNC_END'),I.Create(O.Pop)]:
            il.InsertBefore(anchor,i)
    base=next(m for m in types['PathManager/Action'].Methods if str(m.Name)=='Execute')
    publish=methods['Publish'];publish.Body.Instructions.Clear();publish.Body.ExceptionHandlers.Clear()
    for i in (I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Call,base),I.Create(O.Ret)):publish.Body.Instructions.Add(i)
    first=execute.Body.Instructions[0]
    block(execute,first,[I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Call,methods['TryBatch']),I.Create(O.Brfalse,first),I.Create(O.Ret)])
    manager=types['PathManager']
    add=next(m for m in manager.Methods if str(m.Name)=='AddAction')
    block(add,add.Body.Instructions[0],[I.Create(O.Ldarg_1),I.Create(O.Ldarg_2),I.Create(O.Ldc_I4,Int32(enabled)),I.Create(O.Ldc_I4,Int32(gap)),I.Create(O.Ldc_I4,Int32(buffer)),I.Create(O.Call,methods['Enroll'])])
    citizen=types['CitizenData']
    idle=next(m for m in citizen.Methods if str(m.Name)=='TickIdle')
    target=next(f for f in citizen.Fields if str(f.Name)=='m_targetLocation')
    block(idle,destination_location,[
        I.Create(O.Call,methods['RoutingOptimizationEnabled']),
        I.Create(O.Brfalse,destination_location),
        I.Create(O.Ldfld,target),
        I.Create(O.Br,destination_location.Next),
    ])
    # Decorrelate simultaneous identical-OD passengers before enqueue, when
    # the simulation thread owns identity/time. Bind-after-enqueue is too late
    # and would make random choice depend on worker scheduling.
    constructor=next(i for i in idle.Body.Instructions if str(i.OpCode)=='newobj' and str(i.Operand.DeclaringType.FullName)=='PathManager/PathFindAction')
    block(idle,constructor.Next,[I.Create(O.Ldarg_0),I.Create(O.Call,methods['MixPassengerSeed'])])
    first=idle.Body.Instructions[0]
    block(idle,first,[I.Create(O.Ldarg_0),I.Create(O.Call,methods['Poll']),I.Create(O.Brtrue,first),I.Create(O.Ldc_I4_0),I.Create(O.Ret)])
    # Bind the owner after the native enqueue; other request types have no job.
    for call in list(idle.Body.Instructions):
        if str(call.OpCode)=='callvirt' and str(getattr(call.Operand,'FullName','')).endswith('PathManager::AddAction(System.Int32,PathManager/Action)'):
            block(idle,call.Next,[I.Create(O.Ldarg_0),I.Create(O.Call,methods['Bind'])])
    remove=next(m for m in citizen.Methods if str(m.Name)=='RemoveCitizen')
    block(remove,remove.Body.Instructions[0],[I.Create(O.Ldarg_0),I.Create(O.Call,methods['CancelCitizen'])])
    # The popped node is already on the native cleanup list at this point.
    items=list(core.Body.Instructions)
    popped=next(i for i in items if str(i.OpCode)=='stloc.1' and str(i.Previous.OpCode)=='sub' and str(i.Previous.Previous.OpCode)=='ldc.i4.1')
    cleanup=[i for i in items if str(i.OpCode)=='stfld' and str(getattr(i.Operand,'Name',''))=='m_length'][-1].Next
    il=core.Body.GetILProcessor()
    anchor=popped.Next
    for i in (I.Create(O.Ldarg_0),I.Create(O.Call,methods['CheckCancelled']),I.Create(O.Brtrue,cleanup)):
        il.InsertBefore(anchor,i)
    # Preserve the actual native drain method once, then wrap with try/finally.
    for name in ('WaitUntilReady','OnShutdownThreads'):
        outer=next(m for m in manager.Methods if str(m.Name)==name)
        saved=next((m for m in manager.Methods if str(m.Name)=='CIM2_Native'+name),None)
        if saved is None:
            saved=MethodDefinition('CIM2_Native'+name,MethodAttributes.Private,module.TypeSystem.Void)
            manager.Methods.Add(saved);saved.Body=outer.Body
        outer.Body=MethodBody(outer)
        start=I.Create(O.Ldarg_0);end=I.Create(O.Ret);handler=I.Create(O.Call,methods['EndDrain'])
        for i in (I.Create(O.Call,methods['BeginDrain']),start,I.Create(O.Call,saved),I.Create(O.Leave,end),handler,I.Create(O.Endfinally),end):outer.Body.Instructions.Add(i)
        eh=ExceptionHandler(ExceptionHandlerType.Finally);eh.TryStart=start;eh.TryEnd=handler;eh.HandlerStart=handler;eh.HandlerEnd=end
        outer.Body.ExceptionHandlers.Add(eh)
    line=types['LineData']
    for m in line.Methods:
        if not m.HasBody:continue
        if str(m.Name) in ('SetTimeTables','SetActive','StopsUpdated','PreReplaceStop'):
            change=methods['Changed' if str(m.Name)=='SetTimeTables' else 'ChangedGraph']
            block(m,m.Body.Instructions[0],[I.Create(O.Call,change)])
            for ret in [i for i in m.Body.Instructions if str(i.OpCode)=='ret']:
                # Redirect existing return branches through the invalidation.
                before=set(m.Body.Instructions)
                block(m,ret,[I.Create(O.Call,change)])
                entry=next(i for i in m.Body.Instructions if i not in before)
                for i in before:
                    if i.Operand==ret:i.Operand=entry
        for i in m.Body.Instructions:
            setters={'m_timeOffset':'SetOffset','m_pathDirty':'SetDirty','m_estimatedDuration':'SetDuration','m_departureOffset':'SetDepartureOffset'}
            if str(i.OpCode)=='stfld' and str(getattr(i.Operand,'Name','')) in setters:
                name=str(i.Operand.Name);i.OpCode=O.Call;i.Operand=methods[setters[name]]
    for typename in ('AddSegmentAction','RemoveSegmentAction','UpdateSegmentAction'):
        action_type=types['PathManager/'+typename]
        m=next(m for m in action_type.Methods if str(m.Name)=='Execute')
        if typename=='UpdateSegmentAction':
            instructions=[I.Create(O.Ldarg_1)]
            for field_name in ('m_segment','m_length','m_quality','m_cost'):
                field=next(f for f in action_type.Fields if str(f.Name)==field_name)
                instructions.extend([I.Create(O.Ldarg_0),I.Create(O.Ldfld,field)])
            instructions.append(I.Create(O.Call,methods['ChangedSegment']))
            block(m,m.Body.Instructions[0],instructions)
        else:
            block(m,m.Body.Instructions[0],[I.Create(O.Ldarg_1),I.Create(O.Call,methods['ChangedLayer'])])
            for call in list(m.Body.Instructions):
                if str(call.OpCode)=='call' and str(getattr(call.Operand,'FullName',''))=='System.Void PathManager/Action::Execute(PathManager/Layer)':
                    block(m,call,[I.Create(O.Ldarg_1),I.Create(O.Call,methods['ChangedLayer'])])
    # Loading a world replaces its transport graph after WaitUntilReady has
    # returned. Fence that replacement independently of the queue drain.
    setter=next(m for m in types['TransportManager'].Methods if str(m.Name)=='set_serializableData')
    block(setter,setter.Body.Instructions[0],[I.Create(O.Call,methods['ChangedGraph'])])
    for ret in [i for i in setter.Body.Instructions if str(i.OpCode)=='ret']:
        before=set(setter.Body.Instructions);block(setter,ret,[I.Create(O.Call,methods['ChangedGraph'])])
        entry=next(i for i in setter.Body.Instructions if i not in before)
        for i in before:
            if i.Operand==ret:i.Operand=entry
