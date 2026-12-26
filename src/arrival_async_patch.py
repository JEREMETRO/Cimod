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
                for handler in m.Body.ExceptionHandlers:
                    for name in ('TryStart','TryEnd','HandlerStart','HandlerEnd','FilterStart'):
                        if getattr(handler,name) in removed:
                            setattr(handler,name,anchor)
                for i in removed:m.Body.GetILProcessor().Remove(i)
                items=list(m.Body.Instructions)

def install_save_pause(types,methods):
    """Install reversible save hooks without changing the native save format."""
    if 'BeginTransitSave' not in methods:
        return  # Frozen Arrival templates used by the upgrade builder.
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O

    def marked(method,anchor,instructions):
        il=method.Body.GetILProcessor()
        for instruction in [I.Create(O.Ldstr,'CIM2_ASYNC_BEGIN'),I.Create(O.Pop)]+instructions+[I.Create(O.Ldstr,'CIM2_ASYNC_END'),I.Create(O.Pop)]:
            il.InsertBefore(anchor,instruction)

    def calls(method,signature):
        return [i for i in method.Body.Instructions if str(getattr(i.Operand,'FullName',''))==signature]

    def installed(method,helper,count):
        found=calls(method,str(methods[helper].FullName))
        if found and len(found)!=count:raise RuntimeError('Incomplete transit save hook: '+helper)
        return bool(found)

    for save in types['GameState'].Methods:
        if str(save.Name) not in ('SaveToStream','CIM2_BusOriginal_SaveToStream'):
            continue
        has_begin=installed(save,'BeginTransitSave',1)
        has_end=installed(save,'EndTransitSave',1)
        if has_begin!=has_end:raise RuntimeError('Unbalanced transit save hooks')
        if has_begin:continue
        wait=calls(save,'System.Void PathManager::WaitUntilReady()')
        exit=calls(save,'System.Void GameState::ExitSimulationData()')
        if len(wait)!=1 or len(exit)!=1 or exit[0].Next is None or exit[0].Next.OpCode!=O.Endfinally:
            raise RuntimeError('Unexpected native save synchronization boundary')
        # Both calls remain native. The scope is inside its original finally
        # and preserves Bus's BeginSave/EndSave and compatibility projection.
        marked(save,wait[0],[I.Create(O.Ldarg_0),I.Create(O.Call,methods['BeginTransitSave'])])
        marked(save,exit[0],[I.Create(O.Ldarg_0),I.Create(O.Call,methods['EndTransitSave'])])

    manager=types['PathManager']
    wait=next(m for m in manager.Methods if str(m.Name)=='WaitUntilReady')
    if not installed(wait,'SavingPathManager',1):
        original=next(m for m in manager.Methods if str(m.Name)=='CIM2_NativeWaitUntilReady')
        first=wait.Body.Instructions[0]
        marked(wait,first,[I.Create(O.Ldarg_0),I.Create(O.Call,methods['SavingPathManager']),
                           I.Create(O.Brfalse,first),I.Create(O.Ldarg_0),I.Create(O.Call,original),I.Create(O.Ret)])

    # Older installed Arrival templates put the final invalidation on the
    # protected side of the original exception boundary. Repair the marked
    # block when upgrading the runtime in place as well as on a fresh install.
    owners={'LineData':{'SetTimeTables':'Changed','SetActive':'ChangedGraph',
                        'StopsUpdated':'ChangedGraph','PreReplaceStop':'ChangedGraph'},
            'TransportManager':{'set_serializableData':'ChangedGraph'}}
    for owner, names in owners.items():
        for method in types[owner].Methods:
            helper=names.get(str(method.Name))
            if helper is None or not method.HasBody:continue
            for handler in method.Body.ExceptionHandlers:
                for name in ('TryEnd','HandlerEnd'):
                    ret=getattr(handler,name)
                    if ret is None or ret.OpCode!=O.Ret:continue
                    preceding=[];cursor=ret.Previous
                    while cursor is not None and len(preceding)<5:
                        preceding.append(cursor);cursor=cursor.Previous
                    if len(preceding)!=5:continue
                    trailing,finish,call,pop,entry=preceding
                    if (trailing.OpCode==O.Pop and finish.OpCode==O.Ldstr and str(finish.Operand)=='CIM2_ASYNC_END'
                        and call.OpCode==O.Call and str(getattr(call.Operand,'FullName',''))==str(methods[helper].FullName)
                        and pop.OpCode==O.Pop and entry.OpCode==O.Ldstr and str(entry.Operand)=='CIM2_ASYNC_BEGIN'):
                        setattr(handler,name,entry)

    serialize=next(m for m in types['CitizenData'].Methods if str(m.Name)=='Serialize')
    if not installed(serialize,'TransitSaveProjection',3):
        fields={'m_timer': O.Ldc_I4_6,'m_transportPath': O.Ldnull,'m_pathFindAction': O.Ldnull}
        for name,projected in fields.items():
            matches=[i for i in serialize.Body.Instructions if i.OpCode==O.Ldfld
                     and str(i.Operand.Name)==name and str(i.Operand.DeclaringType.FullName)=='CitizenData']
            if len(matches)!=1:
                raise RuntimeError('Unexpected serialized citizen field: '+name)
            field=matches[0];native=field.Previous;writer=field.Next
            expected='System.Void DataSerializer::WriteInt32(System.Int32)' if name=='m_timer' else 'System.Void DataSerializer::WriteObject(IDataContainer)'
            if native.OpCode!=O.Ldarg_0 or str(getattr(writer.Operand,'FullName',''))!=expected:
                raise RuntimeError('Unexpected native citizen serialization layout')
            ops=[I.Create(O.Ldarg_0),I.Create(O.Call,methods['TransitSaveProjection'])]
            if name!='m_pathFindAction':
                ops.extend([I.Create(O.Ldc_I4_1),I.Create(O.Ceq)])
            ops.extend([I.Create(O.Brfalse,native),I.Create(projected),I.Create(O.Br,writer)])
            marked(serialize,native,ops)


def install_candidate_cleanup(types,methods):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    cleanup=methods.get('EndCandidateCapture')
    if cleanup is None:
        return
    idle=next(m for m in types['CitizenData'].Methods if str(m.Name)=='TickIdle')
    items=list(idle.Body.Instructions)
    existing=[i for i in items if str(getattr(i.Operand,'FullName',''))==str(cleanup.FullName)]
    if existing:
        if (len(existing)!=1 or existing[0].Previous.OpCode!=O.Ldarg_0 or
                str(existing[0].Next.Operand)!='CIM2_ASYNC_END' or existing[0].Next.Next.Next.OpCode!=O.Ret):
            raise RuntimeError('Passenger candidate cleanup conflicts with the native return')
        existing[0].Operand=cleanup
        return
    constructor=next(i for i in items if i.OpCode==O.Newobj and
                     str(i.Operand.DeclaringType.FullName)=='PathManager/PathFindAction')
    stages=[list(i.Operand) for i in items if i.OpCode==O.Switch and len(i.Operand)==6]
    if len(stages)!=1:
        raise RuntimeError('Cannot identify the native passenger candidate stages')
    candidate,waiting=stages[0][5],stages[0][4]
    if not items.index(candidate)<items.index(constructor)<items.index(waiting):
        raise RuntimeError('Unexpected native passenger candidate stage ordering')
    between=items[items.index(candidate):items.index(waiting)]
    stops=[i for i in between if str(getattr(i.Operand,'FullName',''))==
           'LineData/Stop TransportManager::GetStops(FixedVector3D,System.Int32,System.Int32&)']
    returns=[i for i in between if i.OpCode==O.Ret]
    if len(stops)!=2 or len(returns)!=1 or returns[0].Previous.OpCode!=O.Ldc_I4_0:
        raise RuntimeError('Cannot identify both native passenger candidate queries and their return')
    processor=idle.Body.GetILProcessor()
    for operation in (I.Create(O.Ldstr,'CIM2_ASYNC_BEGIN'),I.Create(O.Pop),I.Create(O.Ldarg_0),
                      I.Create(O.Call,cleanup),I.Create(O.Ldstr,'CIM2_ASYNC_END'),I.Create(O.Pop)):
        processor.InsertBefore(returns[0],operation)


def install_delivered_boarding_guard(types,methods):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    guard=methods.get('MayAdvanceDeliveredTransit')
    if guard is None:
        return
    citizen=types['CitizenData']
    native=[m for m in citizen.Methods if str(m.Name)=='TickWalkTransport']
    if (len(native)!=1 or not native[0].HasBody or str(native[0].ReturnType.FullName)!='System.Boolean' or
            [str(p.ParameterType.FullName) for p in native[0].Parameters]!=['System.UInt32','System.UInt64&']):
        raise RuntimeError('Unexpected native pedestrian boarding boundary')
    method=native[0]
    instructions=list(method.Body.Instructions)
    matches=[i for i in instructions if str(getattr(i.Operand,'FullName',''))==str(guard.FullName)]
    if matches:
        if (len(matches)!=1 or matches[0].Previous.OpCode!=O.Ldarg_0 or matches[0].Next.OpCode!=O.Brtrue or
                matches[0].Next.Next.OpCode!=O.Ldc_I4_0 or matches[0].Next.Next.Next.OpCode!=O.Ret):
            raise RuntimeError('Unexpected delivered boarding guard')
        matches[0].Operand=guard
        return
    first=instructions[0]
    processor=method.Body.GetILProcessor()
    for operation in (I.Create(O.Ldstr,'CIM2_ASYNC_BEGIN'),I.Create(O.Pop),I.Create(O.Ldarg_0),
                      I.Create(O.Call,guard),I.Create(O.Brtrue,first),I.Create(O.Ldc_I4_0),I.Create(O.Ret),
                      I.Create(O.Ldstr,'CIM2_ASYNC_END'),I.Create(O.Pop)):
        processor.InsertBefore(first,operation)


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
    install_candidate_cleanup(types,methods)
    install_delivered_boarding_guard(types,methods)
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
    install_save_pause(types,methods)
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
                for handler in m.Body.ExceptionHandlers:
                    if handler.TryEnd==ret:handler.TryEnd=entry
                    if handler.HandlerEnd==ret:handler.HandlerEnd=entry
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
        for handler in setter.Body.ExceptionHandlers:
            if handler.TryEnd==ret:handler.TryEnd=entry
            if handler.HandlerEnd==ret:handler.HandlerEnd=entry
