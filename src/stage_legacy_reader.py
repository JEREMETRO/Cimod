"""Independent reversible execution repair; never changes native TickIdle costs."""
import base64,hashlib,json
HELPER='CIM2StageTransit'
BEGIN='CIM2_STAGE_BEGIN';END='CIM2_STAGE_END'
ENTRY_HOOKS={('CitizenData','TickInitTransport'):'Normalize',
    ('TransportManager','AddStop'):'Invalidate',('TransportManager','RemoveStop'):'Invalidate',
    ('LineData','PreReplaceStop'):'Invalidate',('GameState','OnDestroy'):'Reset'}

def walk(types):
    for t in types:
        yield t
        yield from walk(t.NestedTypes)

def _blocks(method):
    items=list(method.Body.Instructions);blocks=[]
    i=0
    while i<len(items):
        if str(items[i].Operand)==END:raise RuntimeError('补丁起止标记异常。')
        if str(items[i].Operand)!=BEGIN:i+=1;continue
        end=next((k for k in range(i+1,len(items)) if str(items[k].Operand)==END),None)
        if end is None or end+1>=len(items) or str(items[end+1].OpCode)!='pop':raise RuntimeError('补丁起止标记异常。')
        block=items[i:end+2]
        if str(block[0].OpCode)!='ldstr' or str(block[1].OpCode)!='pop':raise RuntimeError('补丁起止标记异常。')
        blocks.append(block);i=end+2
    return blocks

def _multiplayer_teardown(method):
    if str(method.DeclaringType.FullName)!='GameState' or str(method.Name)!='OnDestroy':return []
    items=list(method.Body.Instructions)
    if not any(str(i.Operand).startswith(('CIM2_MULTIPLAYER_BEGIN:','CIM2_MULTIPLAYER_END:')) for i in items) and not any(str(t.FullName).startswith('CIM2MultiplayerSync') for t in method.Module.Types):return []
    from multiplayer_sync_patch import inspect as inspect_multiplayer, _blocks as multiplayer_blocks
    if not inspect_multiplayer(method.Module)['enabled']:raise RuntimeError('Unverified multiplayer teardown block')
    return multiplayer_blocks(method)


def _instructions(method,native=False,foreign=None):
    items=list(method.Body.Instructions)
    if native:
        remove={i for b in _blocks(method) for i in b}
        shared=foreign.get(str(method.FullName),[]) if foreign is not None else _multiplayer_teardown(method)
        remove.update(i for b in shared for i in b)
        j=0
        while j<len(items):
            if str(items[j].Operand)=='CIM2_ASYNC_BEGIN':
                end=next(k for k in range(j+1,len(items)) if str(items[k].Operand)=='CIM2_ASYNC_END')
                remove.update(items[j:end+2]);j=end+2
            else:j+=1
        items=[i for i in items if i not in remove]
    return items

def fingerprint(method, native=False,foreign=None):
    from System import Array
    from Mono.Cecil.Cil import Instruction
    items=_instructions(method,native,foreign)
    def value(o):
        if hasattr(o,'OpCode'):
            # Removing an entry block preserves branches to its following code.
            while o not in items and o is not None:o=o.Next
            return ['target',items.index(o)]
        if isinstance(o,Array[Instruction]):return [value(x) for x in o]
        return str(o)
    rows=[]
    for i in items:
        op=str(i.OpCode);operand=i.Operand
        if str(i.OpCode.OperandType)=='ShortInlineBrTarget':op=op[:-2]
        if native and op=='call' and str(getattr(getattr(operand,'DeclaringType',None),'FullName',''))==HELPER and str(operand.Name)=='SetStoppedVehicle':
            op='stfld';operand='LineData/Vehicle LineData/Stop::m_stoppedVehicle'
        if native and op=='call' and str(getattr(getattr(operand,'DeclaringType',None),'FullName',''))=='CIM2ArrivalMargin':
            setters={'SetOffset':'System.Int64 LineData/Stop::m_timeOffset','SetDirty':'System.Boolean LineData/Stop::m_pathDirty',
                     'SetDuration':'System.Int64 LineData::m_estimatedDuration','SetDepartureOffset':'System.Int64 LineData::m_departureOffset'}
            if str(operand.Name) in setters:op='stfld';operand=setters[str(operand.Name)]
        rows.append([op,value(operand)])
    return hashlib.sha256(json.dumps(rows,sort_keys=True).encode()).hexdigest()

def _targets(module):
    result=[]
    for t in module.Types:
        for m in t.Methods:
            if not m.HasBody:continue
            key=(str(t.FullName),str(m.Name))
            if key in ENTRY_HOOKS:
                if key[0]=='TransportManager' and str(m.Parameters[0].ParameterType.FullName)!='LineData/Stop':continue
                result.append((m,ENTRY_HOOKS[key]))
            elif key==('CitizenData','TickWalkTransport'):result.append((m,'Choose'))
            elif key in (('LineData','TickRunningVehicles'),('LineData','RemoveVehicle')):result.append((m,'SetStoppedVehicle'))
    if len(result)!=8:raise RuntimeError('游戏方法校验失败。')
    return result

def _service(module):
    types={str(t.FullName):t for t in walk(module.Types)}
    if 'CIM2ArrivalMargin' not in types:return False,0,0
    execute=next(m for m in types['PathManager/PathFindAction'].Methods if str(m.Name)=='Execute')
    items=list(execute.Body.Instructions)
    marker=next((i for i in items if str(i.Operand)=='CIM2_PREFLIGHT_BEGIN'),None)
    if marker is None:raise RuntimeError('公交运营时间设置读取失败。')
    flag=marker.Next.Next
    if str(flag.OpCode)!='ldc.i4' or int(flag.Operand) not in (0,1):raise RuntimeError('公交运营时间设置读取失败。')
    finish=next((i for i in items if str(getattr(i.Operand,'Name',''))=='Finish'),None)
    if finish is None:raise RuntimeError('公交运营时间设置读取失败。')
    vals=[finish.Previous.Previous.Previous,finish.Previous.Previous,finish.Previous]
    if any(str(i.OpCode)!='ldc.i4' for i in vals) or int(vals[0].Operand)!=int(flag.Operand):raise RuntimeError('公交运营时间设置读取失败。')
    return bool(flag.Operand),int(vals[1].Operand),int(vals[2].Operand)

def rebind_stage_service_bridge(module, *, enabled=None,gap=None,buffer=None):
    from System import Int32
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    helper=next((t for t in module.Types if str(t.FullName)==HELPER),None)
    if helper is None:return False
    if enabled is None:enabled,gap,buffer=_service(module)
    bridge=next(m for m in helper.Methods if str(m.Name)=='ServiceAllowed')
    bridge.Body.Instructions.Clear();bridge.Body.Variables.Clear();bridge.Body.ExceptionHandlers.Clear()
    bridge.Body.MaxStackSize=8
    if enabled:
        arrival=next((t for t in module.Types if str(t.Name)=='CIM2ArrivalMargin'),None)
        target=next((m for m in arrival.Methods if str(m.Name)=='StageRemaining'),None) if arrival else None
        if target is None:raise RuntimeError('公交运营时间修复需要更新。')
        for p in bridge.Parameters:bridge.Body.Instructions.Add(I.Create(O.Ldarg,p))
        bridge.Body.Instructions.Add(I.Create(O.Ldc_I4,Int32(gap)))
        bridge.Body.Instructions.Add(I.Create(O.Ldc_I4,Int32(buffer)))
        bridge.Body.Instructions.Add(I.Create(O.Call,target))
    else:bridge.Body.Instructions.Add(I.Create(O.Ldc_I4_1))
    bridge.Body.Instructions.Add(I.Create(O.Ret));return True

def _template():
    from System import Array,Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from stage_legacy_blob import BLOB
    stream=MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    return AssemblyDefinition.ReadAssembly(stream),stream

def method_shape(method,native=False,foreign=None):
    body=method.Body;items=_instructions(method,native,foreign)
    def at(i):
        while i is not None and i not in items:i=i.Next
        return items.index(i) if i is not None else None
    return (int(method.Attributes),int(method.ImplAttributes),bool(method.HasThis),bool(method.ExplicitThis),
        str(method.CallingConvention),str(method.ReturnType.FullName),
        tuple(str(p.ParameterType.FullName) for p in method.Parameters),bool(method.HasGenericParameters),
        bool(body.InitLocals),tuple(str(v.VariableType.FullName) for v in body.Variables),
        tuple((str(e.HandlerType),at(e.TryStart),at(e.TryEnd),at(e.HandlerStart),at(e.HandlerEnd),at(e.FilterStart),str(e.CatchType)) for e in body.ExceptionHandlers))

def type_shape(owner):
    return (int(owner.Attributes),str(owner.BaseType.FullName),
        tuple((str(f.Name),int(f.Attributes),str(f.FieldType.FullName),str(f.Constant) if f.HasConstant else None)
              for f in owner.Fields if not str(f.Name).startswith('CIM2_Access_')))

def inspect_stage_transit(module):
    from stage_hook_signatures import NATIVE,NATIVE_SHAPE,ACCESS,ACCESS_NATIVE
    helpers=[t for t in module.Types if str(t.FullName)==HELPER]
    if len(helpers)>1:raise RuntimeError('修复组件重复。')
    present=bool(helpers)
    own_methods={str(m.Name):m for m in helpers[0].Methods} if present else {}
    targets=_targets(module)
    shutdown=next(m for m,hook in targets if str(m.DeclaringType.FullName)=='GameState' and str(m.Name)=='OnDestroy')
    foreign={str(shutdown.FullName):_multiplayer_teardown(shutdown)}
    for method,hook in targets:
        if fingerprint(method,native=True,foreign=foreign)!=NATIVE[str(method.FullName)]:raise RuntimeError('游戏方法校验失败。'+str(method.FullName))
        if method_shape(method,native=True,foreign=foreign)!=NATIVE_SHAPE[str(method.FullName)]:raise RuntimeError('游戏方法校验失败。'+str(method.FullName))
        blocks=_blocks(method)
        if hook=='SetStoppedVehicle':
            calls=[i for i in method.Body.Instructions if str(i.OpCode)=='call' and str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName',''))==HELPER]
            expected=6 if str(method.Name)=='TickRunningVehicles' else 1
            if len(calls)!=(expected if present else 0) or blocks:raise RuntimeError('修复代码不完整。')
        else:
            if len(blocks)!=(1 if present else 0):raise RuntimeError('修复代码不完整。')
            if present:
                payload=blocks[0][2:-2];opcodes=[str(i.OpCode) for i in payload]
                expected=(['ldarg.0','call','brfalse'] if hook=='Choose' else ['ldarg.0','call'] if hook=='Normalize' else ['call'])
                call=payload[-2 if hook=='Choose' else -1]
                if opcodes!=expected or str(getattr(call.Operand,'FullName',''))!=str(own_methods[hook].FullName) or bool(call.Operand.HasThis):raise RuntimeError('修复代码不完整。')
                if hook=='Choose':
                    vehicle=next(i for i in method.Body.Instructions if str(i.OpCode)=='ldfld' and str(getattr(i.Operand,'Name',''))=='m_stoppedVehicle')
                    if blocks[0][-1].Next!=vehicle.Previous.Previous or payload[-1].Operand!=vehicle.Next.Operand:
                        raise RuntimeError('游戏方法校验失败。')
                else:
                    from stage_transit_patch import _stage_entry
                    if blocks[0][0]!=_stage_entry(method):raise RuntimeError('游戏方法校验失败。')
    from Mono.Cecil import MethodAttributes
    native_types={str(t.FullName):t for t in walk(module.Types)}
    for name,(expected_fingerprint,original_shape) in ACCESS_NATIVE.items():
        owner=native_types.get(name.split('::')[0].split(' ')[-1])
        member=next((m for m in owner.Methods if str(m.FullName)==name),None) if owner is not None else None
        expected=list(original_shape)
        if present:expected[0]=(expected[0]&~int(MethodAttributes.MemberAccessMask))|int(MethodAttributes.Assembly)
        if member is None or fingerprint(member)!=expected_fingerprint or method_shape(member)!=tuple(expected):
            raise RuntimeError('游戏方法校验失败。'+name)
    if not present:
        if any(str(t.FullName).startswith(HELPER) for t in module.GetTypeReferences()):
            raise RuntimeError('修复代码不完整。')
        return False
    records=[f for f in helpers[0].Fields if str(f.Name).startswith('CIM2_Access_')]
    from Mono.Cecil import FieldAttributes
    access_attrs=int(FieldAttributes.Private|FieldAttributes.Static|FieldAttributes.Literal|FieldAttributes.HasDefault)
    if tuple(str(f.Constant) for f in records)!=ACCESS or any(str(f.Name)!='CIM2_Access_'+str(i) or
        int(f.Attributes)!=access_attrs or str(f.FieldType.FullName)!='System.String' or not f.HasConstant for i,f in enumerate(records)):
        raise RuntimeError('修复组件校验失败。')
    for record in ACCESS:
        kind,name,original=record.split('|')
        owner=native_types.get(name.split('::')[0].split(' ')[-1])
        member=next((x for x in (owner.Fields if kind=='F' else owner.Methods) if str(x.FullName)==name),None) if owner is not None else None
        mask=int(FieldAttributes.FieldAccessMask if kind=='F' else MethodAttributes.MemberAccessMask)
        assembly=int(FieldAttributes.Assembly if kind=='F' else MethodAttributes.Assembly)
        if member is None or int(member.Attributes)!=((int(original)&~mask)|assembly):
            raise RuntimeError('游戏方法校验失败。'+name)
    # References anywhere else must not become dangling on disable.
    allowed={str(m.FullName) for m,_ in targets}
    for t in walk(module.Types):
        if str(t.FullName).startswith(HELPER):continue
        for m in t.Methods:
            if m.HasBody and any(str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName','')).startswith(HELPER) for i in m.Body.Instructions) and str(m.FullName) not in allowed:
                raise RuntimeError('修复组件校验失败。')
    template,stream=_template()
    try:
        expected_types={str(t.FullName):type_shape(t) for t in walk(template.MainModule.Types) if str(t.FullName).startswith(HELPER)}
        actual_types={str(t.FullName):type_shape(t) for t in walk([helpers[0]])}
        if actual_types!=expected_types:raise RuntimeError('修复组件校验失败。')
        expected={str(m.FullName):(fingerprint(m),method_shape(m)) for t in walk(template.MainModule.Types) if str(t.FullName).startswith(HELPER) for m in t.Methods if m.HasBody and str(m.Name)!='ServiceAllowed'}
        actual={str(m.FullName):(fingerprint(m),method_shape(m)) for t in walk([helpers[0]]) for m in t.Methods if m.HasBody and str(m.Name)!='ServiceAllowed'}
        if actual!=expected:raise RuntimeError('修复组件校验失败。')
        bridge=next(m for m in helpers[0].Methods if str(m.Name)=='ServiceAllowed')
        source_bridge=next(m for t in template.MainModule.Types if str(t.Name)==HELPER for m in t.Methods if str(m.Name)=='ServiceAllowed')
        if method_shape(bridge)!=method_shape(source_bridge):raise RuntimeError('算路算法优化与运营时间设置不一致。')
        old=fingerprint(bridge)
        # Inspection does not mutate the supplied DLL.
        from Mono.Cecil import MethodDefinition
        from Mono.Cecil.Cil import MethodBody
        body=bridge.Body;bridge.Body=MethodBody(bridge)
        try:rebind_stage_service_bridge(module);valid=fingerprint(bridge)==old
        finally:bridge.Body=body
        if not valid:raise RuntimeError('算路算法优化与运营时间设置不一致。')
    finally:template.Dispose();stream.Dispose()
    return True


def remove_stage_transit(module):
    from Mono.Cecil import MethodAttributes,FieldAttributes
    from Mono.Cecil.Cil import OpCodes as O
    if not inspect_stage_transit(module):return False
    types={str(t.FullName):t for t in walk(module.Types)};helper=types[HELPER]
    stopped=next(f for f in types['LineData/Stop'].Fields if str(f.Name)=='m_stoppedVehicle')
    for method,hook in _targets(module):
        il=method.Body.GetILProcessor()
        for block in _blocks(method):
            for i in method.Body.Instructions:
                if i.Operand in block:i.Operand=block[-1].Next
            for i in block:il.Remove(i)
        for i in method.Body.Instructions:
            if str(i.OpCode)=='call' and str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName',''))==HELPER:
                i.OpCode=O.Stfld;i.Operand=stopped
    for f in helper.Fields:
        if not str(f.Name).startswith('CIM2_Access_'):continue
        kind,name,attrs=str(f.Constant).split('|');owner=types[name.split('::')[0].split(' ')[-1]]
        member=next(x for x in (owner.Fields if kind=='F' else owner.Methods) if str(x.FullName)==name)
        member.Attributes=FieldAttributes(int(attrs)) if kind=='F' else MethodAttributes(int(attrs))
    module.Types.Remove(helper)
    if inspect_stage_transit(module):raise RuntimeError('修复卸载校验失败。')
    return True
