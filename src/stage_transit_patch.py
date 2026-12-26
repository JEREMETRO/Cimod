"""Reversible passenger routing and boarding repair."""
import base64,hashlib,json
HELPER='CIM2StageTransit'
BEGIN='CIM2_STAGE_BEGIN';END='CIM2_STAGE_END'
ENTRY_HOOKS={('CitizenData','TickInitTransport'):'Normalize',
    ('CitizenData','AfterDeserialize'):'InspectSavedPlan',
    ('TransportManager','AddStop'):'Invalidate',('TransportManager','RemoveStop'):'Invalidate',
    ('LineData','PreReplaceStop'):'Invalidate',('LineData','SetTimeTables'):'Invalidate',('GameState','OnDestroy'):'Reset'}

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
    from bus_timetable_patch import native_view
    # The timetable's independently verified frame hook is outside the
    # multiplayer contract. Expose originals only for the peer read.
    with native_view(method.Module):
        if not inspect_multiplayer(method.Module)['enabled']:
            raise RuntimeError('Unverified multiplayer teardown block')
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
    if len(result)!=10:raise RuntimeError('游戏方法校验失败。')
    return result



def _template(*, v3=False, v4=False, v5=False, v6=False, v7=False, v8=False, v9=False):
    from System import Array,Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    if v9:
        from stage_frozen_pre_shared_walk import BLOB
    elif v8:
        from stage_frozen_pre_nearby_alight import BLOB
    elif v7:
        from stage_frozen_pre_partial import BLOB
    elif v6:
        from stage_frozen_033 import BLOB
    elif v3:
        from stage_v3_blob import BLOB
    elif v5:
        from stage_v5_blob import BLOB
    elif v4:
        from stage_v4_blob import BLOB
    else:
        from stage_runtime_blob import BLOB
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
    # CLR delegate entry points have no IL body, so the method-body check
    # below cannot detect changes to their signatures or implementation flags.
    bodyless = tuple((str(method.FullName), int(method.Attributes), int(method.ImplAttributes),
                      bool(method.HasThis), bool(method.ExplicitThis), str(method.CallingConvention),
                      tuple((str(parameter.Name), int(parameter.Attributes), bool(parameter.HasMarshalInfo))
                            for parameter in method.Parameters))
                     for method in owner.Methods if not method.HasBody)
    return (int(owner.Attributes),str(owner.BaseType.FullName),
        tuple((str(f.Name),int(f.Attributes),str(f.FieldType.FullName),str(f.Constant) if f.HasConstant else None)
              for f in owner.Fields if not str(f.Name).startswith('CIM2_Access_')), bodyless)

def _legacy(module):
    helper=next((t for t in module.Types if str(t.FullName)==HELPER),None)
    return helper is not None and any(str(m.Name)=='ServiceAllowed' for m in helper.Methods)

def _v2(module):
    helper=next((t for t in module.Types if str(t.FullName)==HELPER),None)
    return helper is not None and not _legacy(module) and not any(str(m.Name)=='TimingOptions' for m in helper.Methods)

def stage_has_optimization(module):
    helper = next((t for t in module.Types if str(t.FullName) == HELPER), None)
    return helper is not None and any(str(m.Name) == 'TimingOptions' for m in helper.Methods)


def _v3(module):
    helper = next((t for t in module.Types if str(t.FullName) == HELPER), None)
    if helper is None:
        return False
    methods = {str(method.Name) for method in helper.Methods}
    return 'TimingOptions' in methods and 'NearbyWalk' not in methods and 'StageNearbyAlightWalkVersion' not in methods


def _v4(module):
    helper = next((t for t in module.Types if str(t.FullName) == HELPER), None)
    if helper is None:
        return False
    methods = {str(method.Name) for method in helper.Methods}
    return ('TimingOptions' in methods and 'NearbyWalk' in methods and 'OriginalForecast' not in methods
            and 'StageNearbyAlightWalkVersion' not in methods)


def _v5(module):
    helper=module.GetType(HELPER)
    return helper is not None and any(m.Name=='OriginalForecast' for m in helper.Methods) and not any(m.Name=='PhysicalStageWalk' for m in helper.Methods)


def _v6(module):
    helper=module.GetType(HELPER)
    return helper is not None and any(m.Name=='PhysicalStageWalk' for m in helper.Methods) and not any(m.Name=='BusTryNextBoard' for m in helper.Methods)


def _v7(module):
    helper=module.GetType(HELPER)
    return helper is not None and any(m.Name=='BusTryNextBoard' for m in helper.Methods) and not any(m.Name=='StageTransferDistance' for m in helper.Methods)


def _v8(module):
    helper=module.GetType(HELPER)
    return helper is not None and any(m.Name=='StageTransferDistance' for m in helper.Methods) and not any(
        m.Name=='StageNearbyAlightWalkVersion' for m in helper.Methods)


def _v9(module):
    helper=module.GetType(HELPER)
    if helper is None:
        return False
    getter=next((m for m in helper.Methods if str(m.Name)=='StageNearbyAlightWalkVersion'),None)
    return getter is not None and getter.HasBody and [str(i.OpCode) for i in getter.Body.Instructions]==['ldc.i4.1','ret']


def _stage_entry(method):
    items=list(method.Body.Instructions)
    # Reinstalling Arrival prepends its validated no-argument change signal
    # before Stage's timetable/stop invalidation. No other foreign prefix is allowed.
    changes={'SetTimeTables':'Changed','PreReplaceStop':'ChangedGraph'}
    if str(method.DeclaringType.FullName)=='LineData' and str(method.Name) in changes and str(items[0].Operand)=='CIM2_ASYNC_BEGIN':
        if len(items)<6 or [str(i.OpCode) for i in items[:5]]!=['ldstr','pop','call','ldstr','pop'] or str(items[3].Operand)!='CIM2_ASYNC_END':raise RuntimeError('Stage timetable entry invalid')
        call=items[2].Operand
        if str(call.DeclaringType.FullName)!='CIM2ArrivalMargin' or str(call.Name)!=changes[str(method.Name)] or bool(call.HasThis) or call.Parameters.Count!=0 or str(call.ReturnType.FullName)!='System.Void':raise RuntimeError('Stage change signal invalid')
        return items[5]
    return items[0]


def _timing_options(method):
    items = list(method.Body.Instructions)
    if len(items) != 2 or str(items[0].OpCode) not in ('ldc.i4', 'ldc.i4.s') or str(items[1].OpCode) != 'ret':
        raise RuntimeError('Stage timetable getter invalid')
    value = int(items[0].Operand)
    gap, buffer = (value >> 1) & 2047, (value >> 12) & 2047
    if value < 0 or value >> 23 or not 1 <= gap <= 1440 or not 0 <= buffer <= 1440:
        raise RuntimeError('Stage timetable controls invalid')
    return {'enabled': bool(value & 1), 'gap': gap, 'buffer': buffer}


def rebind_stage_service_bridge(module, *, enabled=None,gap=None,buffer=None):
    """Keep old service callers compatible without coupling the new runtime."""
    if _legacy(module):
        from stage_legacy_reader import rebind_stage_service_bridge as rebind_legacy
        return rebind_legacy(module,enabled=enabled,gap=gap,buffer=buffer)
    if _v2(module):return False
    helper=next((t for t in module.Types if str(t.FullName)==HELPER),None)
    if helper is None:return False
    if enabled is None:
        from stage_legacy_reader import _service
        enabled,gap,buffer=_service(module)
        if gap==0:gap,buffer=180,45
    if type(enabled) is not bool or not 1<=int(gap)<=1440 or not 0<=int(buffer)<=1440:raise ValueError('Stage timetable controls invalid')
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    from System import Int32
    method=next(m for m in helper.Methods if str(m.Name)=='TimingOptions')
    method.Body.Instructions.Clear()
    method.Body.Instructions.Add(I.Create(O.Ldc_I4,Int32(int(enabled)|(int(gap)<<1)|(int(buffer)<<12))))
    method.Body.Instructions.Add(I.Create(O.Ret))
    return True


def inspect_stage_transit(module):
    from bus_timetable_patch import native_view
    with native_view(module):
        return _inspect_stage_transit(module)


def _inspect_stage_transit(module):
    if _legacy(module):
        from stage_legacy_reader import inspect_stage_transit as inspect_legacy
        return inspect_legacy(module)
    if _v2(module):
        from stage_v2_reader import inspect_stage_transit as inspect_v2
        return inspect_v2(module)
    from stage_hook_signatures import NATIVE,NATIVE_SHAPE,ACCESS,ACCESS_NATIVE
    helpers=[t for t in module.Types if str(t.FullName)==HELPER]
    if len(helpers)>1:raise RuntimeError('修复组件重复。')
    present=bool(helpers)
    own_methods={str(m.Name):m for m in helpers[0].Methods} if present else {}
    if _v3(module) or _v4(module):
        # Older exact templates expose only the members in their own frozen
        # ledger. A current geometry helper may need additional native methods.
        from stage_frozen_access import ACCESS,ACCESS_NATIVE
    if 'StageNearbyAlightWalkVersion' in own_methods:
        from stage_frozen_access import ACCESS as direct_access, ACCESS_NATIVE as direct_native
        installed=tuple(str(f.Constant) for f in helpers[0].Fields if str(f.Name).startswith('CIM2_Access_'))
        # Fresh Stage no longer borrows the local Character geometry methods.
        # A verified migrated Stage can retain its old access ledger for undo.
        if installed==direct_access:ACCESS,ACCESS_NATIVE=direct_access,direct_native
    targets=_targets(module)
    shutdown=next(m for m,hook in targets if str(m.DeclaringType.FullName)=='GameState' and str(m.Name)=='OnDestroy')
    foreign={str(shutdown.FullName):_multiplayer_teardown(shutdown)}
    for method,hook in targets:
        if hook=='InspectSavedPlan':
            # This native load callback has no Arrival/async co-owner. Strip
            # only our own verified block, never a foreign marker envelope.
            owned={i for block in _blocks(method) for i in block}
            native=[i for i in method.Body.Instructions if i not in owned]
            if len(native)!=4 or [str(i.OpCode) for i in native]!=['ldarg.0','ldarg.1','call','ret'] or str(native[2].Operand)!='System.Void OwnerBase::AfterDeserialize(DataSerializer)':
                raise RuntimeError('游戏方法校验失败。'+str(method.FullName))
        if fingerprint(method,native=True,foreign=foreign)!=NATIVE[str(method.FullName)]:raise RuntimeError('游戏方法校验失败。'+str(method.FullName))
        if method_shape(method,native=True,foreign=foreign)!=NATIVE_SHAPE[str(method.FullName)]:raise RuntimeError('游戏方法校验失败。'+str(method.FullName))
        blocks=_blocks(method)
        if hook=='SetStoppedVehicle':
            calls=[i for i in method.Body.Instructions if str(i.OpCode)=='call' and str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName',''))==HELPER]
            expected=6 if str(method.Name)=='TickRunningVehicles' else 1
            if len(calls)!=(expected if present else 0) or blocks:raise RuntimeError('修复代码不完整。')
        else:
            # Published helpers predate the saved-plan load check. Their exact
            # helper template is still verified below; no other hook is optional.
            hooked=present and (hook!='InspectSavedPlan' or hook in own_methods)
            if len(blocks)!=(1 if hooked else 0):raise RuntimeError('修复代码不完整。')
            if hooked:
                payload=blocks[0][2:-2];opcodes=[str(i.OpCode) for i in payload]
                expected=(['ldarg.0','call','brfalse'] if hook=='Choose' else ['ldarg.0','call'] if hook in ('Normalize','InspectSavedPlan') else ['call'])
                call=payload[-2 if hook=='Choose' else -1]
                if opcodes!=expected or str(getattr(call.Operand,'FullName',''))!=str(own_methods[hook].FullName) or bool(call.Operand.HasThis):raise RuntimeError('修复代码不完整。')
                if hook=='Choose':
                    vehicle=next(i for i in method.Body.Instructions if str(i.OpCode)=='ldfld' and str(getattr(i.Operand,'Name',''))=='m_stoppedVehicle')
                    if blocks[0][-1].Next!=vehicle.Previous.Previous or payload[-1].Operand!=vehicle.Next.Operand:
                        raise RuntimeError('游戏方法校验失败。')
                elif hook=='InspectSavedPlan':
                    before=blocks[0][0].Previous;after=blocks[0][-1].Next
                    if before is None or str(before.OpCode)!='call' or str(before.Operand)!='System.Void OwnerBase::AfterDeserialize(DataSerializer)' or after is None or str(after.OpCode)!='ret':
                        raise RuntimeError('游戏方法校验失败。')
                elif blocks[0][0]!=_stage_entry(method):raise RuntimeError('游戏方法校验失败。')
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
    from managed_inspection import candidate_methods
    candidates=set(candidate_methods(module,HELPER))
    for t in walk(module.Types):
        if str(t.FullName).startswith(HELPER):continue
        for m in t.Methods:
            if m not in candidates:continue
            if m.HasBody and any(str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName','')).startswith(HELPER) for i in m.Body.Instructions) and str(m.FullName) not in allowed:
                raise RuntimeError('修复组件校验失败。')
    template,stream=_template(v3=_v3(module), v4=_v4(module), v5=_v5(module), v6=_v6(module), v7=_v7(module), v8=_v8(module), v9=_v9(module))
    try:
        expected_types={str(t.FullName):type_shape(t) for t in walk(template.MainModule.Types) if str(t.FullName).startswith(HELPER)}
        actual_types={str(t.FullName):type_shape(t) for t in walk([helpers[0]])}
        if actual_types!=expected_types:raise RuntimeError('修复组件校验失败。')
        expected={str(m.FullName):(fingerprint(m),method_shape(m)) for t in walk(template.MainModule.Types) if str(t.FullName).startswith(HELPER) for m in t.Methods if m.HasBody}
        actual={str(m.FullName):(fingerprint(m),method_shape(m)) for t in walk([helpers[0]]) for m in t.Methods if m.HasBody}
        options=own_methods['TimingOptions']
        _timing_options(options)
        # Only this bounded configuration literal is mutable. Its full CLR
        # signature/locals/attributes still match the reviewed template.
        actual[str(options.FullName)]=(expected[str(options.FullName)][0],method_shape(options))
        if actual!=expected:raise RuntimeError('修复组件校验失败。')
    finally:template.Dispose();stream.Dispose()
    return True

def needs_upgrade(module):
    from arrival_patch import routing_runtime_version
    version=routing_runtime_version(module)
    if not any(str(t.FullName) == HELPER for t in module.Types):
        return False
    if version!='current' or _legacy(module) or _v2(module) or _v3(module) or _v4(module) or _v5(module) or _v6(module) or _v7(module) or _v8(module) or _v9(module):
        return inspect_stage_transit(module)
    return False


def _refresh_current_stage_helper(module):
    """Upgrade the verified helper without rewriting co-owned native hook bodies."""
    from Mono.Cecil import FieldDefinition
    from runtime_import import merge_helper

    if not ((_v7(module) or _v8(module) or _v9(module)) and inspect_stage_transit(module)):
        raise RuntimeError('Expected a verified Stage predecessor')
    _ensure_stage_walk_contract(module)
    if not (_v7(module) or _v8(module) or _v9(module)):
        return inspect_stage_transit(module)  # Arrival may have refreshed this verified peer.
    old=module.GetType(HELPER)
    old_index=module.Types.IndexOf(old)
    # Cecil resolves constants through the current owner module. Read them
    # before detaching the verified predecessor from that module.
    ledger=[(str(field.Name),field.Attributes,str(field.Constant)) for field in old.Fields
            if str(field.Name).startswith('CIM2_Access_')]
    timing=_timing_options(next(m for m in old.Methods if str(m.Name)=='TimingOptions'))
    template,stream=_template()
    source=template.MainModule.GetType(HELPER)
    allowed={str(member.FullName) for t in walk([source]) for member in [t,*t.Methods,*t.Fields]}
    attributes=[(member,member.Attributes) for t in walk(module.Types) for member in [*t.Methods,*t.Fields]]
    references=list(module.AssemblyReferences)
    hooks=[]
    try:
        for t in walk(module.Types):
            if t==old or str(t.FullName).startswith(HELPER+'/'):continue
            for method in t.Methods:
                if not method.HasBody:continue
                for instruction in method.Body.Instructions:
                    value=instruction.Operand
                    owner=getattr(value,'DeclaringType',None)
                    if owner is None or (str(owner.FullName)!=HELPER and not str(owner.FullName).startswith(HELPER+'/')):
                        continue
                    if str(value.FullName) not in allowed:
                        raise RuntimeError('Stage upgrade cannot bind peer reference: '+str(value.FullName))
                    hooks.append((instruction,value))
        module.Types.Remove(old)
        try:
            new=merge_helper(module,template,HELPER)
            if any(str(f.Name).startswith('CIM2_Access_') for f in new.Fields):
                raise RuntimeError('Stage upgrade attempted to change native member access')
            for name,flags,value in ledger:
                saved=FieldDefinition(name,flags,module.TypeSystem.String)
                saved.Constant=value;new.Fields.Add(saved)
            members={str(member.FullName):member for t in walk([new]) for member in [t,*t.Methods,*t.Fields]}
            for instruction,previous in hooks:instruction.Operand=members[str(previous.FullName)]
            rebind_stage_service_bridge(module,**timing)
            if not inspect_stage_transit(module):raise RuntimeError('Stage upgrade did not validate')
        except BaseException:
            for instruction,previous in hooks:instruction.Operand=previous
            for member,flags in attributes:member.Attributes=flags
            current=module.GetType(HELPER)
            if current is not None:module.Types.Remove(current)
            module.Types.Insert(old_index,old)
            module.AssemblyReferences.Clear()
            for reference in references:module.AssemblyReferences.Add(reference)
            raise
        return True
    finally:
        template.Dispose();stream.Dispose()


def _ensure_stage_walk_contract(module):
    from walk_timing_blob import SOURCE_SHA256
    if 'TransitStagePublishedWalk.cs' not in SOURCE_SHA256:
        return
    required = {
        'System.Object CIM2WalkTiming::PublishedStageWalkHandle(GameState)',
        'System.Int32 CIM2WalkTiming::TryGetPublishedStageTransferWalk(System.Object,GameState,TransportPathSegment,TransportPathSegment,System.Int64&)',
        'System.Int32 CIM2WalkTiming::TryGetPublishedStageBuildingWalk(System.Object,GameState,BuildingData,System.Int32,IStopData,System.Int64&)',
    }
    from walk_timing_patch import install_walk_timing, refresh_walk_timing
    from arrival_patch import routing_runtime_needs_upgrade, refresh_routing_runtime
    walk=module.GetType('CIM2WalkTiming')
    if walk is None:
        install_walk_timing(module)
    elif not required.issubset(str(m.FullName) for m in walk.Methods if m.IsStatic and m.IsPublic):
        if module.GetType('CIM2ArrivalMargin') is not None and routing_runtime_needs_upgrade(module):
            refresh_routing_runtime(module)
        else:
            refresh_walk_timing(module)
    walk=module.GetType('CIM2WalkTiming')
    if walk is None or not required.issubset(str(m.FullName) for m in walk.Methods if m.IsStatic and m.IsPublic):
        raise RuntimeError('Shared Stage walking contract did not install')


def install_stage_transit(module):
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    if _v7(module) or _v8(module) or _v9(module):return _refresh_current_stage_helper(module)
    timing = {}
    if _legacy(module):
        from stage_legacy_reader import remove_stage_transit as remove_legacy
        remove_legacy(module)
    elif _v2(module):
        from stage_v2_reader import remove_stage_transit as remove_v2
        remove_v2(module)
    elif _v3(module) or _v4(module) or _v5(module) or _v6(module):
        helper = next(t for t in module.Types if str(t.FullName) == HELPER)
        options = next(m for m in helper.Methods if str(m.Name) == 'TimingOptions')
        remove_stage_transit(module)
        timing = _timing_options(options)
    elif inspect_stage_transit(module):
        from arrival_patch import bind_routing_optimization
        return bind_routing_optimization(module, True)
    template,stream=_template()
    try:
        from runtime_import import merge_helper
        authored=template.MainModule.GetType(HELPER)
        if any(m.Name=='PhysicalStageWalk' for m in authored.Methods) and module.GetType('CIM2WalkTiming') is None:
            from walk_timing_patch import install_walk_timing
            install_walk_timing(module)
        _ensure_stage_walk_contract(module)
        helper=merge_helper(module,template,HELPER)
    finally:template.Dispose();stream.Dispose()
    methods={str(m.Name):m for m in helper.Methods}
    for method,hook in _targets(module):
        if hook=='InspectSavedPlan' and hook not in methods:continue
        il=method.Body.GetILProcessor();original=list(method.Body.Instructions)
        if hook=='SetStoppedVehicle':
            for ins in original:
                if str(ins.OpCode)=='stfld' and str(ins.Operand.FullName)=='LineData/Vehicle LineData/Stop::m_stoppedVehicle':ins.OpCode=O.Call;ins.Operand=methods[hook]
            continue
        anchor=original[0];payload=[]
        if hook=='Choose':
            test=next(i for i in original if str(i.OpCode)=='ldfld' and str(getattr(i.Operand,'Name',''))=='m_stoppedVehicle')
            anchor=test.Previous.Previous;wait=test.Next.Operand
            payload=[I.Create(O.Ldarg_0),I.Create(O.Call,methods[hook]),I.Create(O.Brfalse,wait)]
        elif hook=='InspectSavedPlan':
            if len(original)!=4 or [str(i.OpCode) for i in original]!=['ldarg.0','ldarg.1','call','ret'] or str(original[2].Operand)!='System.Void OwnerBase::AfterDeserialize(DataSerializer)':
                raise RuntimeError('游戏方法校验失败。')
            anchor=original[-1]
            payload=[I.Create(O.Ldarg_0),I.Create(O.Call,methods[hook])]
        elif hook=='Normalize':payload=[I.Create(O.Ldarg_0),I.Create(O.Call,methods[hook])]
        else:payload=[I.Create(O.Call,methods[hook])]
        block=[I.Create(O.Ldstr,BEGIN),I.Create(O.Pop)]+payload+[I.Create(O.Ldstr,END),I.Create(O.Pop)]
        for ins in original:
            if ins.Operand==anchor:ins.Operand=block[0]
            if str(ins.OpCode.OperandType)=='ShortInlineBrTarget':ins.OpCode=getattr(O,str(ins.OpCode.Code)[:-2])
        for ins in block:il.InsertBefore(anchor,ins)
    rebind_stage_service_bridge(module, **timing)
    if not inspect_stage_transit(module):raise RuntimeError('修复安装校验失败。')
    from arrival_patch import bind_routing_optimization
    bind_routing_optimization(module, stage_has_optimization(module))
    return True

def remove_stage_transit(module):
    if _legacy(module):
        from stage_legacy_reader import remove_stage_transit as remove_legacy
        return remove_legacy(module)
    if _v2(module):
        from stage_v2_reader import remove_stage_transit as remove_v2
        return remove_v2(module)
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
    from arrival_patch import bind_routing_optimization
    bind_routing_optimization(module, False)
    if inspect_stage_transit(module):raise RuntimeError('修复卸载校验失败。')
    return True
