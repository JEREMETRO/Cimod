"""Install the isolated native bus timetable component, with exact reversible backups."""
from pathlib import Path
import base64, hashlib, json
PREFIX='CIM2.Bus.'
BACKUP='CIM2_BusOriginal_'
# CLR generates a different array holder for each published timetable template.
# Verify the complete historical contract, including its actual holder, before
# detaching any helpers. Other components' generated types stay untouched.
LEGACY_CONTRACTS = {
    '<PrivateImplementationDetails>{BB97F9B6-BE8D-4A3F-A4F6-F727B58F79A3}':
        '3f6f6b16c4b78a19bfe1321f6d0d6b6f0995860505f4eaf3688cbbf92d7bc16b',
    '<PrivateImplementationDetails>{18F6F726-CECB-4D74-8348-82EA4E47A033}':
        '9fd952137257357e478585597db95d42235188c873722ad7e690ef56cc10c1f3',
    '<PrivateImplementationDetails>{83062811-D574-46BB-B30E-B886A511FEDB}':
        '6dde7d6f94fd573aa949ad6954af5e1c709598508625b229bd7f6ce81f1bd5d7',
    '<PrivateImplementationDetails>{5D556F69-DC85-4B81-9AF5-A51EA1373622}':
        'd31bf82f15f3836786effc6a8b731e694a914aaa361559d943ea41d7082fabd0',
    '<PrivateImplementationDetails>{BE4AFB5F-4324-4C80-B166-B67278E586E0}':
        '4da920de5992b1f0750427d4fdf1c940c360783b7cdfaece9493d4934e17a5f2',
    '<PrivateImplementationDetails>{49B3CFB3-F46E-4DA1-81CA-47F4660ECA74}':
        '9fcb91a2b706a180758a075b6f77e3012818d047f977e1f89b4790a1d7d4285d',
    '<PrivateImplementationDetails>{03B56FAB-B735-4056-B9F9-6F1891284678}':
        'c55bebc7ed90aa5f09c340259264c279c8129433691906482e3bcb40976ac41e',
}
LEGACY_TARGETS=(('TimetableDialog','CreateInstance',2),('TimetableDialog','OnOK',0),('TimetableDialog','OnCopyTimetable',0),
         ('TimetableDialog','OnCustomizeOK',1),('TimetableDialog','OnCustomizeCancel',0),
         ('LineData','TickVehicleSpawning',0),('LineData','TickRunningVehicles',0),('LineData','StopsUpdated',0),
         ('LineData','Serialize',1),('LineData','GetObjectData',2),
         ('GameState','SaveToStream',1),('GameState','LoadFromStream',2),('CloudStream','.ctor',4),
         ('CitizenData','TickTransport',2),('InfoTool','OnGUI',0),
         ('LinePanel','CalculateNeededVehicles',0),('SelectionPanel','CalculateNeededVehicles',0),
         ('InfoTool','GetVehiclesByLine',5),
         ('LocalPlayer','FrameFinished',2),('ActionManager/PlayerActionGroup','ApplyAction',1),
         ('ActionManager','ApplyFrame',0),('MainMenu','Start',0))
TARGETS=LEGACY_TARGETS+(('LineTool','LateUpdate',0),)
PATH_OWNER='PathManager/PathFindAction'
PRE_DEPOT_DISPLAY_CONTRACTS = {
    # Walking candidate 7770256 preceding cross-mode timetable copies.
    '<PrivateImplementationDetails>{CA19D1E9-68F3-4362-9ADB-DDDDD54EFE5C}':
        '9bedaa650990a4e0fda341b723b1743b28c3568115d3f2247db1274559703ca7',
    # Distance candidate f27616a before the loop reservation order check.
    '<PrivateImplementationDetails>{129E87EB-3020-40B9-9C1E-6A2F043DE028}':
        'd63d832bc96cc39cf80a467fb42baad204d29a2445ed532f6de66efaf00677f5',
    # Distance candidate a254451 preceding the directional shift buttons.
    '<PrivateImplementationDetails>{2316E589-B18F-4440-AA7F-2F343409B040}':
        '79b1f72b6ec82796ea7e8c0fe0755476b23aefd2d2e4abf6e7cfd32f41fff219',
    # Distance candidate 4bc9c37 with the verified preview and lazy row installation.
    '<PrivateImplementationDetails>{1EFA55DA-5824-47E2-A503-85644406B209}':
        '2693b7607fdfcf854fe3f6c75262a63db003874ae12593619a25cb799060809c',
    # Indexed 0.3.6 candidate before temporary line preview repair.
    '<PrivateImplementationDetails>{FEF57E3D-D26E-4D8D-B251-6466C39DE6E6}':
        '01aa82b85485f309d98052939849379b62c26c1c0991e83c228079d42cd6522a',
    # Original 0.3.6 display and dispatch before the indexed plan registry.
    '<PrivateImplementationDetails>{89F2CC76-A28B-4FBB-9FFF-5C655303F148}':
        '05311663c83d92d38ca9eac9cdb23ad6959aba8abdfddf2886b1e05522a9e01d',
    '<PrivateImplementationDetails>{227DBF1E-63E5-439F-95A8-7CE4A04BC81D}':
        '4d9813a579e03fcccacf8d844c5ded6f0971a84d2af5e94c828a387b38a03146',
    # Localized 0.3.6 candidate before the logical viewport correction.
    '<PrivateImplementationDetails>{15662F78-B0FC-4028-A15E-F8BEE483B70B}':
        '3747f6bb802ad1b5967b89784161d045fde5bd3a1ab5b399408b705d422cbcad',
}


def _path_method(module):
    return next(m for m in _types(module)[PATH_OWNER].Methods if str(m.Name)=='Execute')


def _path_backup(module):
    choices=[m for m in _types(module)[PATH_OWNER].Methods if str(m.Name)==BACKUP+'Execute']
    if len(choices)>1:raise RuntimeError('Duplicate bus passenger path backup')
    return choices[0] if choices else None


def _types(module):
    def walk(items):
        for t in items:
            yield t
            yield from walk(t.NestedTypes)
    return {str(t.FullName):t for t in walk(module.Types)}


def _targets(module, legacy=False):
    types=_types(module);result={}
    for owner,name,argc in (LEGACY_TARGETS if legacy else TARGETS):
        choices=[m for m in types[owner].Methods if str(m.Name)==name and m.Parameters.Count==argc]
        if len(choices)!=1:raise RuntimeError('Unknown bus timetable hook: '+owner+'.'+name)
        result[owner+'.'+name]=choices[0]
    return result


def _target_backup(method):
    name=BACKUP+str(method.Name).replace('.','_')
    params=tuple(str(p.ParameterType.FullName) for p in method.Parameters)
    return next(m for m in method.DeclaringType.Methods if str(m.Name)==name and
                tuple(str(p.ParameterType.FullName) for p in m.Parameters)==params)


def _clone_body(source,target):
    from Mono.Cecil import MethodReference,FieldReference,TypeReference,ParameterDefinition
    from Mono.Cecil.Cil import MethodBody,VariableDefinition,Instruction,ExceptionHandler
    from System import Array,Int32,Int64,SByte,Single,Double
    from Mono.Cecil.Cil import OpCodes
    target.Body=MethodBody(target);target.Body.InitLocals=source.Body.InitLocals
    target.Body.MaxStackSize=source.Body.MaxStackSize
    mapping={}
    for v in source.Body.Variables:
        nv=VariableDefinition(v.VariableType);target.Body.Variables.Add(nv);mapping[v]=nv
    for i in source.Body.Instructions:
        n=Instruction.Create(OpCodes.Nop);n.OpCode=i.OpCode;target.Body.Instructions.Add(n);mapping[i]=n
    for i,n in [(i,mapping[i]) for i in source.Body.Instructions]:
        v=i.Operand
        if isinstance(v,Array[Instruction]):v=Array[Instruction]([mapping[x] for x in v])
        elif isinstance(v,Instruction) or isinstance(v,VariableDefinition):v=mapping[v]
        elif isinstance(v,ParameterDefinition):v=target.Parameters[v.Index]
        elif v is not None:
            box={'InlineI':Int32,'InlineI8':Int64,'ShortInlineI':SByte,'InlineR':Double,'ShortInlineR':Single}.get(str(i.OpCode.OperandType))
            if box:v=box(v)
        n.Operand=v
    for e in source.Body.ExceptionHandlers:
        ne=ExceptionHandler(e.HandlerType);ne.CatchType=e.CatchType
        for attr in ('TryStart','TryEnd','HandlerStart','HandlerEnd','FilterStart'):setattr(ne,attr,mapping.get(getattr(e,attr)))
        target.Body.ExceptionHandlers.Add(ne)


def _backup(method):
    from Mono.Cecil import MethodDefinition,MethodAttributes,ParameterDefinition
    copy=MethodDefinition(BACKUP+str(method.Name).replace('.','_'),MethodAttributes.Assembly|MethodAttributes.HideBySig,method.ReturnType)
    for p in method.Parameters:copy.Parameters.Add(ParameterDefinition(p.Name,p.Attributes,p.ParameterType))
    method.DeclaringType.Methods.Add(copy);_clone_body(method,copy)
    return copy


def _member(helpers,owner,name):
    matches=[m for m in helpers[PREFIX+owner].Methods if str(m.Name)==name]
    if len(matches)!=1:raise RuntimeError('Unknown bus runtime interface '+owner+'.'+name)
    return matches[0]


def _prepend(method,ops):
    il=method.Body.GetILProcessor();anchor=method.Body.Instructions[0]
    for i in ops:il.InsertBefore(anchor,i)
    method.Body.MaxStackSize=max(16,method.Body.MaxStackSize)


def _install_hooks(module,helpers):
    from Mono.Cecil import MethodAttributes,FieldAttributes,MethodDefinition,ParameterDefinition,ParameterAttributes
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O,MethodBody,ExceptionHandler,ExceptionHandlerType
    from System import Int32
    targets=_targets(module);backups={key:_backup(m) for key,m in targets.items()}
    _install_vehicle_need_hooks(module,helpers,targets)
    _install_depot_direction_hooks(module,helpers,targets)
    from depot_vehicle_display import install as install_depot_display
    install_depot_display(module,_member(helpers,'BusDualDispatch','DisplayedDepotTotal'))
    for native_name,callback in (('OnCustomizeOK','TryAcceptNativeTrain'),('OnCustomizeCancel','TryCancelNativeTrain')):
        method=targets['TimetableDialog.'+native_name];original=method.Body.Instructions[0]
        ops=[I.Create(O.Ldarg_0)]
        if method.Parameters.Count:ops.append(I.Create(O.Ldarg_1))
        ops.extend((I.Create(O.Call,_member(helpers,'BusTimetableWindow',callback)),I.Create(O.Brfalse,original),I.Create(O.Ret)))
        _prepend(method,ops)
    # Reuse the original entitlement check instead of inventing ownership from
    # an option label or the presence of a persisted foreign configuration.
    original_create=targets['TimetableDialog.CreateInstance']
    own=[i for i in original_create.Body.Instructions if str(getattr(i.Operand,'Name',''))=='OwnItem']
    if len(own)!=1 or str(own[0].Previous.Previous.Operand)!='cim2.custom_metro' or int(own[0].Previous.Operand)!=225426:
        raise RuntimeError('Native custom-metro entitlement check changed')
    instance=own[0].Previous.Previous.Previous
    if str(getattr(instance.Operand,'Name',''))!='get_instance' or 'PigsManager' not in str(instance.Operand):
        raise RuntimeError('Native custom-metro ownership provider changed')
    entitlement=_member(helpers,'BusGameAdapter','HasCustomMetro');entitlement.Body=MethodBody(entitlement)
    for ins in (I.Create(O.Call,instance.Operand),I.Create(O.Ldstr,'cim2.custom_metro'),
                I.Create(O.Ldc_I4,Int32(225426)),I.Create(O.Callvirt,own[0].Operand),I.Create(O.Ret)):
        entitlement.Body.Instructions.Add(ins)
    entitlement.Body.MaxStackSize=3
    _prepend(targets['LineData.StopsUpdated'],[I.Create(O.Ldarg_0),
        I.Create(O.Call,_member(helpers,'BusVehicleCondition','Invalidate')),I.Create(O.Ldarg_0),
        I.Create(O.Call,_member(helpers,'BusGameAdapter','NormalizeBusMain'))])
    from bus_native_routing import install_path_filters,install_onboard_filter
    if module.GetType('CIM2ArrivalMargin') is None:
        path=_path_method(module);_backup(path)
        install_path_filters(path,helpers[PREFIX+'BusNativeRouting'])
    install_onboard_filter(targets['CitizenData.TickTransport'],helpers[PREFIX+'BusNativeRouting'])
    from bus_native_spawning import install_depot_transitions
    install_depot_transitions(targets, _member(helpers,'BusGameAdapter','RestorePreviewMain'),
        _member(helpers,'BusDualDispatch','NeedsTerminalAlight'))
    info=targets['InfoTool.OnGUI'];native=info.Body.Instructions[0]
    _prepend(info,[I.Create(O.Call,_member(helpers,'BusTimetableWindow','BlocksMapSelection')),
        I.Create(O.Brfalse,native),I.Create(O.Ret)])
    _prepend(targets['LocalPlayer.FrameFinished'],[I.Create(O.Ldarg_0),
        I.Create(O.Call,_member(helpers,'BusTimetableSync','Announce'))])
    _prepend(targets['MainMenu.Start'],[I.Create(O.Call,_member(helpers,'BusGameAdapter','InitializeTemplates'))])
    _prepend(targets['ActionManager/PlayerActionGroup.ApplyAction'],[I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),
        I.Create(O.Call,_member(helpers,'BusTimetableSync','Observe'))])
    manager_state=next(f for f in module.GetType('ActionManager').Fields if str(f.Name)=='m_gameState')
    manager_access=int(manager_state.Attributes)
    manager_state.Attributes=(manager_state.Attributes & ~FieldAttributes.FieldAccessMask)|FieldAttributes.Assembly
    _prepend(targets['ActionManager.ApplyFrame'],[I.Create(O.Ldarg_0),I.Create(O.Ldfld,manager_state),
        I.Create(O.Call,_member(helpers,'BusTimetableSync','BeginFrame'))])
    # New creation returns the same native TimetableDialog object expected by its panel.
    create=targets['TimetableDialog.CreateInstance'];native=create.Body.Instructions[0]
    tail=I.Create(O.Pop)
    _prepend(create,[I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Ldarg_2),
        I.Create(O.Call,_member(helpers,'BusGameAdapter','TryOpen')),I.Create(O.Dup),I.Create(O.Brfalse,tail),I.Create(O.Ret),tail])
    ok=targets['TimetableDialog.OnOK'];native=ok.Body.Instructions[0]
    _prepend(ok,[I.Create(O.Ldarg_0),I.Create(O.Call,_member(helpers,'BusGameAdapter','TryApplyLegacy')),I.Create(O.Brfalse,native),I.Create(O.Ret)])
    copy=targets['TimetableDialog.OnCopyTimetable'];native=copy.Body.Instructions[0]
    _prepend(copy,[I.Create(O.Ldarg_0),I.Create(O.Call,_member(helpers,'BusGameAdapter','CanCopyLegacyTable')),I.Create(O.Brtrue,native),I.Create(O.Ret)])
    spawn=targets['LineData.TickVehicleSpawning'];native=spawn.Body.Instructions[0]
    # Keep native timing, equipment checks and depot selection. Predict faults
    # during candidate selection and check platform priority once on acceptance.
    from Mono.Cecil import ArrayType
    from Mono.Cecil.Cil import VariableDefinition
    matches=[i for i in spawn.Body.Instructions
             if str(getattr(i.Operand,'Name',''))=='SizeClassMatch' and i.Next.OpCode in (O.Brfalse,O.Brfalse_S)]
    if len(matches)!=1 or matches[0].Next.Next.OpCode!=O.Ldarg_0:
        raise ValueError('Unknown native continuation candidate layout')
    gate=matches[0].Next
    accept=gate.Next
    distances=VariableDefinition(ArrayType(module.TypeSystem.Int64))
    spawn.Body.Variables.Add(distances)
    spawn.Body.InitLocals=True
    for op in (I.Create(O.Ldarg_0),I.Create(O.Ldloc,spawn.Body.Variables[14]),
               I.Create(O.Ldloc,spawn.Body.Variables[9]),I.Create(O.Ldloc,spawn.Body.Variables[10]),
               I.Create(O.Ldloca,distances),I.Create(O.Call,_member(helpers,'BusVehicleCondition','AllowsContinuation')),
               I.Create(O.Brfalse,gate.Operand)):
        spawn.Body.GetILProcessor().InsertBefore(accept,op)
    # The final ETA rejection goes to the native depot lead-time check. Reuse
    # that branch without claiming this slot or changing the pending timetable.
    reservations=[i for i in spawn.Body.Instructions if i.OpCode==O.Stfld and
                  str(i.Operand)=='System.Int64 LineData/Vehicle::m_nextDeparture' and
                  i.Previous.OpCode==O.Ldfld and str(i.Previous.Operand)=='System.Int64 LineData::m_nextDeparture']
    if len(reservations)!=1:
        raise ValueError('Unknown native loop reservation write')
    claim=reservations[0].Previous.Previous.Previous
    window=claim.Previous
    if not (claim.OpCode in (O.Ldloc,O.Ldloc_S) and claim.Operand==spawn.Body.Variables[13] and
            claim.Next.OpCode==O.Ldarg_0 and window.OpCode in (O.Bge,O.Bge_S) and
            window.Operand.OpCode==O.Ldarg_0 and str(window.Operand.Next.Operand)=='System.Int64 LineData::m_nextDeparture'):
        raise ValueError('Unknown native loop reservation fallback')
    arrivals=[i for i in spawn.Body.Instructions if i.OpCode in (O.Ldloc,O.Ldloc_S) and
              i.Operand==spawn.Body.Variables[17] and i.Next.OpCode==O.Sub and
              str(i.Previous.Operand)=='System.Int64 LineData::m_nextDeparture']
    if len(arrivals)!=1 or str(arrivals[0].Operand.VariableType)!='System.Int64':
        raise ValueError('Unknown native loop arrival estimate')
    for op in (I.Create(O.Ldarg_0),I.Create(O.Ldloc,claim.Operand),
               I.Create(O.Ldloc,spawn.Body.Variables[9]),I.Create(O.Ldloc,spawn.Body.Variables[10]),
               I.Create(O.Ldloc,arrivals[0].Operand),I.Create(O.Ldloc,distances),
               I.Create(O.Call,_member(helpers,'BusDualDispatch','CanReserveLoop')),I.Create(O.Brfalse,window.Operand)):
        spawn.Body.GetILProcessor().InsertBefore(claim,op)
    _prepend(spawn,[I.Create(O.Ldarg_0),I.Create(O.Call,_member(helpers,'BusGameAdapter','EnsureRegistered')),
        I.Create(O.Ldarg_0),I.Create(O.Call,_member(helpers,'BusDualDispatch','TryTickSpawning')),I.Create(O.Brfalse,native),I.Create(O.Ret)])
    # Hook the stable empty-stack transition after native unloading, before advance.
    running=targets['LineData.TickRunningVehicles'];items=list(running.Body.Instructions)
    from bus_native_spawning import terminal_anchors
    branch,original_destination,continue_loop=terminal_anchors(running)
    il=running.Body.GetILProcessor();anchor=I.Create(O.Ldarg_0)
    for ins in (anchor,I.Create(O.Ldloc,running.Body.Variables[0]),
                I.Create(O.Call,_member(helpers,'BusDualDispatch','TryCompleteAtDepot')),
                I.Create(O.Brtrue,continue_loop),I.Create(O.Br,original_destination)):
        il.InsertBefore(continue_loop,ins)
    branch.Operand=anchor
    running.Body.MaxStackSize=max(16,running.Body.MaxStackSize)
    saved_fields={str(f.Name):f for f in module.GetType('LineData').Fields if str(f.Name) in ('m_timeTables','m_lastDeparture','m_nextDeparture')}
    getters={'m_timeTables':'TablesForSerialization','m_lastDeparture':'LastDepartureForSerialization','m_nextDeparture':'NextDepartureForSerialization'}
    for key in ('LineData.Serialize','LineData.GetObjectData'):
        method=targets[key]
        for ins in method.Body.Instructions:
            field_name=str(getattr(ins.Operand,'Name',''))
            if ins.OpCode==O.Ldfld and field_name in saved_fields and ins.Operand==saved_fields[field_name]:
                ins.OpCode=O.Call;ins.Operand=_member(helpers,'BusGameAdapter',getters[field_name])
    # Native footer is emitted after the final existing Deflate stream is closed.
    save=targets['GameState.SaveToStream'];closes=[i for i in save.Body.Instructions if str(getattr(i.Operand,'Name',''))=='Close']
    if not closes:raise RuntimeError('Native save has no final compression close')
    il=save.Body.GetILProcessor();closed=closes[-1]
    if closed.Next is None or closed.Next.OpCode!=O.Endfinally:
        raise RuntimeError('Final native compression cleanup changed')
    anchor=closed.Next.Next
    if anchor is None:raise RuntimeError('Native save completion anchor missing')
    original=I.Create(O.Nop);original.OpCode=anchor.OpCode;original.Operand=anchor.Operand
    anchor.OpCode=O.Ldarg_0;anchor.Operand=None;last=anchor
    for ins in (I.Create(O.Ldarg_1),I.Create(O.Call,_member(helpers,'BusGameAdapter','WriteExtension')),original):
        il.InsertAfter(last,ins);last=ins
    # Begin/End projection share the native save's simulation lock; finally also runs on errors.
    _wrap_save_projection(save,helpers)
    load=targets['GameState.LoadFromStream']
    for ret in list(load.Body.Instructions):
        if ret.OpCode==O.Ret:
            ret.OpCode=O.Ldarg_0;ret.Operand=None;il=load.Body.GetILProcessor();last=ret
            for ins in (I.Create(O.Ldarg_1),I.Create(O.Call,_member(helpers,'BusGameAdapter','ReadExtension')),I.Create(O.Ret)):
                il.InsertAfter(last,ins);last=ins
    # Only private CloudStream base stream access is widened, recorded for restoration.
    cloud=module.GetType('CloudStream');field=next(f for f in cloud.Fields if str(f.Name)=='m_stream')
    access=int(field.Attributes);field.Attributes=(field.Attributes & ~FieldAttributes.FieldAccessMask)|FieldAttributes.Assembly
    base=_member(helpers,'BusGameAdapter','BaseStream');base.Body=MethodBody(base)
    for ins in (I.Create(O.Ldarg_0),I.Create(O.Ldfld,field),I.Create(O.Ret)):base.Body.Instructions.Add(ins)
    access_records=[(str(field.FullName),access),(str(manager_state.FullName),manager_access)]
    for method_name,owner,field_name,static in (
        ('OriginalMapName','GameState','m_originalMapName',False),
        ('IsMultiplayer','SessionData','m_multiPlayer',True),
        ('LegacyCopySources','TimetableDialog','m_lines',False)):
        native_field=next(f for f in module.GetType(owner).Fields if str(f.Name)==field_name)
        access_records.append((str(native_field.FullName),int(native_field.Attributes)))
        native_field.Attributes=(native_field.Attributes & ~FieldAttributes.FieldAccessMask)|FieldAttributes.Assembly
        method=_member(helpers,'BusGameAdapter',method_name);method.Body=MethodBody(method)
        if not static:method.Body.Instructions.Add(I.Create(O.Ldarg_0))
        method.Body.Instructions.Add(I.Create(O.Ldsfld if static else O.Ldfld,native_field))
        method.Body.Instructions.Add(I.Create(O.Ret))
    # SaveCarrier's idempotent replacement needs readable new temporary files.
    for method in cloud.Methods:
        if str(method.Name)!='.ctor' or not method.HasBody:continue
        for ins in list(method.Body.Instructions):
            op=ins.Operand
            if 'System.IO.FileStream::.ctor(' in str(op):
                # Pin the exact constructor signature before changing FileAccess.Write.
                args=[str(p.ParameterType.FullName) for p in op.Parameters]
                if args==['System.String','System.IO.FileMode','System.IO.FileAccess','System.IO.FileShare']:
                    access_ins=ins.Previous.Previous
                    if access_ins.OpCode==O.Ldc_I4_2:access_ins.OpCode=O.Ldc_I4_3
    from Mono.Cecil import FieldDefinition
    ledger=FieldDefinition('CIM2_BusAccessLedger',FieldAttributes.Private|FieldAttributes.Static|FieldAttributes.Literal|FieldAttributes.HasDefault,module.TypeSystem.String)
    ledger.Constant=json.dumps(access_records,sort_keys=True)
    helpers[PREFIX+'Calendar'].Fields.Add(ledger)
    return backups,access_records


def _install_vehicle_need_hooks(module,helpers,targets):
    from Mono.Cecil import MethodDefinition,MethodAttributes,ParameterDefinition,ParameterAttributes
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O,VariableDefinition
    from System import Single
    line=module.GetType('LineData');panel=module.GetType('SelectionPanel')
    def field(owner,name):
        return next(f for f in owner.Fields if str(f.Name)==name)
    native=next(m for m in line.Methods if str(m.Name)=='CalculateSegmentLength'
                and m.Parameters.Count==1 and str(m.Parameters[0].ParameterType)=='System.Int32'
                and str(m.ReturnType)=='System.UInt32' and not m.IsStatic)
    # The proxy belongs to LineData, so its private native calculation keeps
    # its original visibility. The importer/remover proves all added methods.
    proxy=MethodDefinition('CIM2_BusSegmentLength',MethodAttributes.Assembly|
        MethodAttributes.Static|MethodAttributes.HideBySig,module.TypeSystem.UInt32)
    proxy.Parameters.Add(ParameterDefinition('line',getattr(ParameterAttributes,'None'),line))
    proxy.Parameters.Add(ParameterDefinition('start',getattr(ParameterAttributes,'None'),module.TypeSystem.Int32))
    line.Methods.Add(proxy)
    for ins in (I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Call,native),I.Create(O.Ret)):
        proxy.Body.Instructions.Add(ins)
    from bus_native_spawning import _bind
    _bind(module,_member(helpers,'BusDualDispatch','NativeSegmentLength'),proxy)
    for owner_name in ('LinePanel','SelectionPanel'):
        owner=module.GetType(owner_name);method=targets[owner_name+'.CalculateNeededVehicles']
        original=method.Body.Instructions[0]
        actual=VariableDefinition(line);peak=VariableDefinition(module.TypeSystem.Int32)
        average=VariableDefinition(module.TypeSystem.Int32)
        for local in (actual,peak,average):method.Body.Variables.Add(local)
        method.Body.InitLocals=True
        ops=[I.Create(O.Ldarg_0),I.Create(O.Ldfld,field(panel,'m_object')),I.Create(O.Isinst,line),I.Create(O.Stloc,actual),
             I.Create(O.Ldloc,actual),I.Create(O.Ldarg_0),I.Create(O.Ldfld,field(panel,'m_tempLine')),
             I.Create(O.Call,_member(helpers,'BusVehicleNeeds','SameTopology')),I.Create(O.Brfalse,original),
             I.Create(O.Ldloc,actual)]
        if owner_name=='LinePanel':
            ops.extend((I.Create(O.Ldarg_0),I.Create(O.Ldfld,field(owner,'m_estimatedDuration'))))
        else:
            ops.extend((I.Create(O.Ldloc,actual),I.Create(O.Ldfld,field(line,'m_estimatedDuration'))))
        ops.extend((I.Create(O.Ldloca,peak),I.Create(O.Ldloca,average),
            I.Create(O.Call,_member(helpers,'BusVehicleNeeds','TryCalculate')),I.Create(O.Brfalse,original)))
        if owner_name=='LinePanel':
            ops.extend((I.Create(O.Ldarg_0),I.Create(O.Ldloc,peak),I.Create(O.Stfld,field(owner,'m_vehiclesNeededTop')),
                I.Create(O.Ldarg_0),I.Create(O.Ldloc,average),I.Create(O.Conv_R4),I.Create(O.Ldc_R4,Single(1024)),
                I.Create(O.Div),I.Create(O.Stfld,field(owner,'m_vehiclesNeededAvg'))))
        else:
            ops.extend((I.Create(O.Ldloc,actual),I.Create(O.Ldloc,peak),I.Create(O.Stfld,field(line,'m_vehiclesNeededTop')),
                I.Create(O.Ldloc,actual),I.Create(O.Ldloc,average),I.Create(O.Stfld,field(line,'m_vehiclesNeededAvg'))))
        ops.append(I.Create(O.Ret));_prepend(method,ops)


def _install_depot_direction_hooks(module,helpers,targets):
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O,VariableDefinition
    method=targets['InfoTool.GetVehiclesByLine'];body=method.Body;il=body.GetILProcessor()
    instructions=list(body.Instructions)
    line=body.Variables[4];running=body.Variables[8]
    if str(line.VariableType)!='LineData' or str(running.VariableType)!='System.Int32':
        raise RuntimeError('Unknown depot line-list locals')
    filters=[i for i in instructions if str(getattr(i.Operand,'FullName',''))=='DepotData LineData::m_depot']
    names=[i for i in instructions if str(getattr(i.Operand,'FullName',''))=='System.String LineData::GetName()']
    stores=[i for i in instructions if i.OpCode.Code==O.Stloc_S.Code and i.Operand==running]
    needs=[i for i in instructions if str(getattr(i.Operand,'FullName',''))=='System.Int32 LineData::m_vehiclesNeededTop']
    joins=[i for i in instructions if i.OpCode==O.Ldloc_2 and i.Next.OpCode==O.Ldloc_0]
    if len(filters)!=1 or len(names)!=1 or len(stores)!=1 or not needs or len(joins)!=1 or str(body.Variables[10].VariableType)!='System.String':
        raise RuntimeError('Unknown native depot line-list shape')
    # Keep native formatting, links, row colours and localized route names.
    # Only the departure-depot filter and the row's two counts change.
    check=filters[0];arg=check.Next;branch=arg.Next
    if arg.OpCode!=O.Ldarg_1 or branch.OpCode!=O.Bne_Un:
        raise RuntimeError('Unknown native depot line-list filter')
    check.OpCode=O.Ldarg_1;check.Operand=None
    arg.OpCode=O.Call;arg.Operand=_member(helpers,'BusVehicleNeeds','ServesDepot')
    branch.OpCode=O.Brfalse
    top=VariableDefinition(module.TypeSystem.Int32);body.Variables.Add(top);body.InitLocals=True
    anchor=stores[0]
    ops=[I.Create(O.Ldloc,line),I.Create(O.Ldarg_1),I.Create(O.Ldloc,running),
         I.Create(O.Call,_member(helpers,'BusVehicleNeeds','RunningForDepot')),I.Create(O.Stloc,running),
         I.Create(O.Ldloc,line),I.Create(O.Ldarg_1),
         I.Create(O.Call,_member(helpers,'BusVehicleNeeds','NeedForDepot')),I.Create(O.Stloc,top)]
    for op in ops:il.InsertAfter(anchor,op);anchor=op
    for ins in needs:
        il.InsertBefore(ins,I.Create(O.Pop));ins.OpCode=O.Ldloc;ins.Operand=top
    anchor=names[0]
    for op in (I.Create(O.Ldloc,line),I.Create(O.Ldarg_1),
               I.Create(O.Call,_member(helpers,'BusVehicleNeeds','NameForDepot'))):
        il.InsertAfter(anchor,op);anchor=op
    # All original colour branches still target this same instruction. Keep
    # their join as an anchor so none can bypass the unavailable-value text.
    anchor=joins[0];anchor.OpCode=O.Nop;anchor.Operand=None
    text=body.Variables[10]
    for op in (I.Create(O.Ldloc,text),I.Create(O.Ldloc,line),I.Create(O.Ldarg_1),
               I.Create(O.Ldloc,running),I.Create(O.Ldloc,top),
               I.Create(O.Call,_member(helpers,'BusVehicleNeeds','CountsForDepot')),
               I.Create(O.Stloc,text),I.Create(O.Ldloc_2)):
        il.InsertAfter(anchor,op);anchor=op
    body.MaxStackSize=max(16,body.MaxStackSize)


def _wrap_save_projection(save,helpers):
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O
    waits=[i for i in save.Body.Instructions if str(getattr(i.Operand,'Name',''))=='WaitUntilReady']
    exits=[i for i in save.Body.Instructions if str(getattr(i.Operand,'Name',''))=='ExitSimulationData']
    if len(waits)!=1 or len(exits)!=1:raise RuntimeError('Native save synchronization layout changed')
    il=save.Body.GetILProcessor();anchor=waits[0].Next
    il.InsertBefore(anchor,I.Create(O.Ldarg_0))
    il.InsertBefore(anchor,I.Create(O.Call,_member(helpers,'BusGameAdapter','BeginSave')))
    il.InsertBefore(exits[0],I.Create(O.Call,_member(helpers,'BusGameAdapter','EndSave')))
    save.Body.MaxStackSize=max(16,save.Body.MaxStackSize)


def _template():
    from bus_runtime_blob import BLOB,SOURCE_SHA256
    from System import Array,Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    for name,digest in SOURCE_SHA256.items():
        path=Path(__file__).parent/'runtime'/name
        if path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest()!=digest:raise RuntimeError('Bus runtime source changed without rebuilding: '+name)
    stream=MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    return AssemblyDefinition.ReadAssembly(stream),stream


def _install(module):
    from bus_runtime_import import merge_helpers
    template,stream=_template()
    try:helpers=merge_helpers(module,template)
    finally:template.Dispose();stream.Dispose()
    from bus_native_spawning import install_native_spawner
    install_native_spawner(module,helpers[PREFIX+'BusDualDispatch'])
    _install_hooks(module,helpers)
    return helpers


def _method_contract(method):
    from stage_transit_patch import fingerprint,method_shape
    # Strip only the marked peer payload here. The peer's complete helper and
    # every native hook are independently proved in _verify_peers, after our
    # already-proved outer hooks are unwrapped. This avoids recursive inspectors.
    foreign=None
    if any(str(i.Operand).startswith(('CIM2_MULTIPLAYER_BEGIN:','CIM2_MULTIPLAYER_END:'))
           for i in method.Body.Instructions):
        from multiplayer_sync_patch import _blocks
        foreign={str(method.FullName):_blocks(method)}
    return fingerprint(method,native=True,foreign=foreign),method_shape(method,native=True,foreign=foreign)


def _verify_peers(module, *, allow_previous_access=False):
    from simulation_optimization import OWNERS as SIMULATION_HELPERS
    if any(module.GetType(name) is not None for name in SIMULATION_HELPERS):
        # Existing peer inspectors read the original simulation entry points.
        # Normalize a disposable copy using the simulation component's own full
        # proof, exactly as the editor's other readers do. Keep the live input
        # module, its verified wrappers and their object identities untouched.
        from System.IO import MemoryStream
        from Mono.Cecil import AssemblyDefinition
        from simulation_optimization import remove
        stream=MemoryStream();copy=None
        try:
            module.Write(stream);stream.Position=0
            copy=AssemblyDefinition.ReadAssembly(stream)
            if not remove(copy.MainModule):raise RuntimeError('Incomplete simulation peer')
            _verify_native_peers(copy.MainModule, allow_previous_access=allow_previous_access)
        finally:
            if copy is not None:copy.Dispose()
            stream.Dispose()
        return
    _verify_native_peers(module, allow_previous_access=allow_previous_access)


def _verify_native_peers(module, *, allow_previous_access=False):
    if any(str(t.FullName).startswith('CIM2MultiplayerSync') for t in module.Types):
        from multiplayer_sync_patch import inspect as inspect_multiplayer
        if not inspect_multiplayer(module)['enabled']:
            raise RuntimeError('Bus timetable multiplayer peer is unverified')
    if module.GetType('CIM2ArrivalMargin') is not None:
        from bus_native_routing import verify_arrival_path_filters
        verify_arrival_path_filters(module, allow_previous_access=allow_previous_access)


def contracts(module,owned_names,legacy=False):
    from autosave_patch import type_shape,type_header,fingerprint,method_shape
    types=_types(module)
    def method_snapshot(method):
        if method.HasBody:return method_shape(method),fingerprint(method)
        return int(method.Attributes),int(method.ImplAttributes),str(method.ReturnType.FullName),tuple(str(p.ParameterType.FullName) for p in method.Parameters)
    roots=set(owned_names)
    names=[name for name in types if name.startswith(PREFIX) or name in roots or
           any(name.startswith(root+'/') for root in roots)]
    helpers={name:(type_header(types[name]),type_shape(types[name]),
        {str(m.FullName):method_snapshot(m) for m in types[name].Methods},
        {str(f.Name):tuple(str(a.AttributeType.FullName) for a in f.CustomAttributes)
         for f in types[name].Fields},
        tuple((str(p.Name),str(p.PropertyType.FullName),
               str(p.GetMethod.FullName) if p.GetMethod else None,
               str(p.SetMethod.FullName) if p.SetMethod else None)
              for p in types[name].Properties))
        for name in names}
    targets={key:_method_contract(method) for key,method in _targets(module,legacy).items()}
    added={str(m.FullName):_method_contract(m) for t in types.values() for m in t.Methods
        if str(m.Name).startswith('CIM2_Bus') and not
        (str(t.FullName)==PATH_OWNER and str(m.Name)==BACKUP+'Execute')}
    # Access changes are owned by this patch and restored on removal. Verify their
    # installed values as well as the ledger itself before trusting restoration.
    calendar=types[PREFIX+'Calendar']
    access_names=set()
    for f in calendar.Fields:
        if str(f.Name)=='CIM2_BusAccessLedger':
            access_names.update(name for name,_ in json.loads(str(f.Constant)))
        elif str(f.Name).startswith('CIM2_Access_'):
            access_names.add(str(f.Constant).split('|')[1])
    access={str(m.FullName):int(m.Attributes) for t in types.values()
            for m in list(t.Fields)+list(t.Methods) if str(m.FullName) in access_names}
    if set(access)!=access_names:raise RuntimeError('Bus access contract target missing')
    return dict(helpers=helpers,targets=targets,added=added,access=access)


def _canonical(value):
    return json.dumps(value,sort_keys=True,ensure_ascii=True)


def inspect(module):
    return inspect_version(module) is not None


def inspect_version(module):
    from bus_hook_signatures import INSTALLED,OWNED,PATH_BACKUP,PATH_INSTALLED
    from depot_vehicle_display import display_sites, has_reader
    types=_types(module)
    present=any(name in types for name in OWNED)
    if not present:
        if any(str(m.Name).startswith('CIM2_Bus') for t in types.values() for m in t.Methods):
            raise RuntimeError('Incomplete bus timetable component')
        return None
    if PREFIX+'Calendar' not in types:raise RuntimeError('Incomplete bus timetable runtime')
    # Walking fences wrap StopsUpdated even without the vehicle recovery hook.
    # Check the outer proof before comparing timetable bodies on the copy.
    from simulation_optimization import WALK_ONLY, RECOVERY, remove
    if WALK_ONLY in types or RECOVERY in types:
        from System.IO import MemoryStream
        from Mono.Cecil import AssemblyDefinition
        stream=MemoryStream()
        copy=None
        try:
            module.Write(stream)
            stream.Position=0
            copy=AssemblyDefinition.ReadAssembly(stream)
            if not remove(copy.MainModule) or any(copy.MainModule.GetType(n) is not None for n in (WALK_ONLY, RECOVERY)):
                raise RuntimeError('Incomplete simulation or walk preparation peer')
            return inspect_version(copy.MainModule)
        finally:
            if copy is not None:copy.Dispose()
            stream.Dispose()
    current_holder=any(name in types for name in OWNED if name.startswith('<PrivateImplementationDetails>'))
    previous_display=any(name in types for name in PRE_DEPOT_DISPLAY_CONTRACTS)
    legacy=not (current_holder or previous_display)
    actual = _canonical(contracts(module, (*OWNED, *LEGACY_CONTRACTS, *PRE_DEPOT_DISPLAY_CONTRACTS), legacy=legacy))
    if current_holder and has_reader(module) and actual == _canonical(INSTALLED):
        display_sites(module, installed=True)
        version = 'current'
    else:
        supported = LEGACY_CONTRACTS if legacy else PRE_DEPOT_DISPLAY_CONTRACTS
        holders = [name for name in supported if name in types]
        if len(holders) != 1 or hashlib.sha256(actual.encode('ascii')).hexdigest() != supported[holders[0]]:
            raise RuntimeError('Bus timetable native/runtime contract changed')
        version = '0.3.4' if legacy else 'previous-display'
    backup=_path_backup(module)
    if module.GetType('CIM2ArrivalMargin') is None:
        if backup is None or _canonical(_method_contract(backup))!=_canonical(PATH_BACKUP):
            raise RuntimeError('Bus native passenger backup changed')
        if _canonical(_method_contract(_path_method(module)))!=_canonical(PATH_INSTALLED):
            raise RuntimeError('Bus native passenger filter changed')
    else:
        if backup is not None:raise RuntimeError('Duplicate native/Arrival bus passenger filtering')
        # Fixed bus bodies and all restoration metadata were verified above.
        # Only now unwrap them for the independently strict Arrival verifier.
    with _native_view_unchecked(module, legacy=legacy):
        _verify_peers(module, allow_previous_access=version != 'current')
    return version


def _restore_access(module):
    from Mono.Cecil import FieldAttributes
    owner=module.GetType(PREFIX+'Calendar')
    ledger=next(f for f in owner.Fields if str(f.Name)=='CIM2_BusAccessLedger')
    for name,attributes in json.loads(str(ledger.Constant)):
        field=next(f for t in _types(module).values() for f in t.Fields if str(f.FullName)==name)
        field.Attributes=FieldAttributes(attributes)
    records=[str(f.Constant) for f in owner.Fields if str(f.Name).startswith('CIM2_Access_')]
    for record in reversed(records):
        kind,name,attributes=record.split('|')
        for t in _types(module).values():
            members=t.Fields if kind=='F' else t.Methods
            member=next((m for m in members if str(m.FullName)==name),None)
            if member is not None:
                if kind=='F':member.Attributes=FieldAttributes(int(attributes))
                else:
                    from Mono.Cecil import MethodAttributes
                    member.Attributes=MethodAttributes(int(attributes))
                break
        else:raise RuntimeError('Bus access restoration target missing: '+name)


def _owned_runtime_roots(module):
    from bus_hook_signatures import OWNED
    known = set(OWNED) | LEGACY_CONTRACTS.keys() | PRE_DEPOT_DISPLAY_CONTRACTS.keys()
    # Inspection has proved every CIM2.Bus root, including classes renamed
    # between verified releases. Remove a root and its nested types together.
    return [t for t in module.Types if str(t.FullName).startswith(PREFIX) or str(t.FullName) in known]


def _remove(module, legacy=False):
    from depot_vehicle_display import has_reader, restore as restore_depot_display
    if has_reader(module):restore_depot_display(module)
    targets=_targets(module,legacy)
    for key,method in targets.items():
        _clone_body(_target_backup(method),method)
    path_backup=_path_backup(module)
    if path_backup is not None:_clone_body(path_backup,_path_method(module))
    _restore_access(module)
    for t in _owned_runtime_roots(module):
        module.Types.Remove(t)
    for t in list(_types(module).values()):
        for m in list(t.Methods):
            if str(m.Name).startswith('CIM2_Bus'):t.Methods.Remove(m)


def apply(module,enabled):
    if type(enabled) is not bool:raise ValueError('Bus timetable enabled must be boolean')
    version = inspect_version(module)
    if version == 'current' and enabled or version is None and not enabled:return False
    # Direct editor calls can also see a verified outer installation. Remove
    # it first so a timetable restore cannot overwrite StopsUpdated's fence.
    from simulation_optimization import (OWNERS, WALK_ONLY, remove, install,
                                          install_walk_preparation)
    if any(module.GetType(name) is not None for name in OWNERS):
        restore = install_walk_preparation if module.GetType(WALK_ONLY) is not None else install
        if not remove(module):
            raise RuntimeError('Missing simulation or walk preparation proof')
        changed = apply(module,enabled)
        if not restore(module):
            raise RuntimeError('Could not restore timetable peer')
        return changed
    if version is not None:_remove(module,legacy=version=='0.3.4')
    if enabled:
        from bus_hook_signatures import NATIVE,PATH_NATIVE
        from arrival_patch import refresh_routing_runtime, routing_runtime_version
        # The released 0.3.5 DLL used the previous Access 4 helper. Upgrade it
        # with the validated timetable hooks detached, then require the current
        # routing and native hook contracts before installing the new timetable.
        if module.GetType('CIM2ArrivalMargin') is not None and routing_runtime_version(module) in ('access-v4-cohort','pre-candidate-refresh','pre-quality'):
            refresh_routing_runtime(module)
        _verify_peers(module)
        current={key:_method_contract(m) for key,m in _targets(module).items()}
        if _canonical(current)!=_canonical(NATIVE):raise RuntimeError('Unknown native bus dispatch hooks')
        if module.GetType('CIM2ArrivalMargin') is None:
            if _canonical(_method_contract(_path_method(module)))!=_canonical(PATH_NATIVE):
                raise RuntimeError('Unknown native bus passenger search')
        _install(module)
    if inspect_version(module)!=('current' if enabled else None):raise RuntimeError('Bus timetable installation readback mismatch')
    return True


from contextlib import contextmanager
from contextvars import ContextVar
_NATIVE_VIEWS = ContextVar('bus_native_views', default=frozenset())


@contextmanager
def native_view(module):
    """Temporarily expose verified pre-bus methods to existing component guards.

    Only the disposable in-memory inspection image is changed; restore the exact
    method objects, field access and insertion order even if an inspector fails.
    """
    if module in _NATIVE_VIEWS.get() or not any(str(t.FullName).startswith(PREFIX) for t in module.Types):
        yield
        return
    version=inspect_version(module)
    if version is None:
        yield
        return
    with _native_view_unchecked(module,legacy=version=='0.3.4'):yield


@contextmanager
def _native_view_unchecked(module,legacy=False):
    """Internal only: the caller has already proved every fixed bus contract."""
    from depot_vehicle_display import native_display
    with native_display(module), _original_bus_body_view(module, legacy):
        yield


@contextmanager
def _original_bus_body_view(module,legacy):
    token=_NATIVE_VIEWS.set(_NATIVE_VIEWS.get()|{module})
    bodies=[];removed_methods=[];removed_types=[];attributes=[]
    try:
        methods=list(_targets(module,legacy).values())
        if _path_backup(module) is not None:methods.append(_path_method(module))
        for method in methods:
            saved=_target_backup(method)
            bodies.append((method,method.Body));_clone_body(saved,method)
        for t in _types(module).values():
            for member in list(t.Fields)+list(t.Methods):attributes.append((member,member.Attributes))
        _restore_access(module)
        for t in _owned_runtime_roots(module):
            removed_types.append((module.Types.IndexOf(t),t));module.Types.Remove(t)
        for t in list(_types(module).values()):
            for method in list(t.Methods):
                if str(method.Name).startswith('CIM2_Bus'):
                    removed_methods.append((t,t.Methods.IndexOf(method),method));t.Methods.Remove(method)
        yield
    finally:
        for index,t in reversed(removed_types):module.Types.Insert(index,t)
        for owner,index,method in reversed(removed_methods):owner.Methods.Insert(index,method)
        for member,previous in attributes:member.Attributes=previous
        for method,body in bodies:method.Body=body
        _NATIVE_VIEWS.reset(token)
