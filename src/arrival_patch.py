"""Merge the reviewed C# runtime into the game; retain native search and cleanup."""
import base64
from arrival_runtime_blob import BLOB

def routing_optimization_method(module):
    owners=[t for t in module.Types if str(t.FullName)=='CIM2ArrivalMargin']
    if len(owners)>1:raise RuntimeError('Duplicate Arrival runtime owner')
    if not owners:return None
    matches=[m for m in owners[0].Methods if str(m.Name)=='RoutingOptimizationEnabled']
    if len(matches)>1:raise RuntimeError('Duplicate Arrival routing configuration getter')
    return matches[0] if matches else None


def _routing_optimization_literal(method):
    from Mono.Cecil.Cil import OpCodes
    if method is None:
        return None
    if not method.HasBody or method.HasThis or method.HasParameters or str(method.ReturnType.FullName) != 'System.Boolean':
        raise RuntimeError('算路算法优化状态校验失败。')
    operations = method.Body.Instructions
    if (operations.Count != 2 or operations[0].OpCode not in (OpCodes.Ldc_I4_0, OpCodes.Ldc_I4_1)
            or operations[1].OpCode != OpCodes.Ret):
        raise RuntimeError('算路算法优化状态校验失败。')
    return operations[0]


def routing_optimization_state(module):
    from Mono.Cecil.Cil import OpCodes
    literal = _routing_optimization_literal(routing_optimization_method(module))
    return literal.OpCode == OpCodes.Ldc_I4_1 if literal is not None else None


def bind_routing_optimization(module, enabled):
    from Mono.Cecil.Cil import OpCodes
    literal = _routing_optimization_literal(routing_optimization_method(module))
    operation = OpCodes.Ldc_I4_1 if enabled else OpCodes.Ldc_I4_0
    if literal is None or literal.OpCode == operation:
        return False
    literal.OpCode = operation
    return True


# Digests cover the entire installed 0.2.7 owner, with and without its verified
# simulation bridges. Only the three validated configuration literals vary.
_RELEASED_ROUTING = frozenset({
    '2a1946d6bd66acbef2ce32266d57b3498958c59683fdbc1294eda538f142df12',
    '7d2648fcd4e7bd09970ae47d56aa173168938c37486edae140e7490a726c6067',
})


# Produced from released installers on the original game fixture. Absence of
# newer types/getters is never sufficient to authorize a legacy full reinstall.
_LEGACY_ROUTING = frozenset({
    'ea3f904d682fdbfbf468e1dbd874987c297ca81fa380b62c563a942223895dfa',  # 0.2.4–0.2.6
    '0d2ca5f100563a9704d52cb789f646ac40080cd0bdc62bc042fe26c13562776e',  # 0.2.3
    '0f1283eeee50413ff8360f59cc6dfb1abea4cfe37b32dde549fe986905ee6ff8',  # 0.2.2
    '2c9b4e0b01f4cb19fb162ed942fccb92ddbaf58b6beccaba7b0803274e138360',  # 0.2.1
    'ddd429399b75ef17f80a0ecefa230b73d4572b799f00970771bf17cd85739fab',  # 0.2.0
})


def _contract_hash(value):
    import hashlib,json
    return hashlib.sha256(json.dumps(value,sort_keys=True,ensure_ascii=True).encode()).hexdigest()


def _routing_members(module, *, without_simulation=False):
    from autosave_patch import _prime,walk,type_shape,method_shape,field_shape,fingerprint
    from transit_budget import validate_search_strength
    _prime(module)
    owners=[t for t in module.Types if str(t.FullName)=='CIM2ArrivalMargin']
    if len(owners)!=1:raise RuntimeError('Arrival runtime owner count is invalid')
    # Simulation backup names contain the original method's metadata row ID.
    # Other installed helpers can change that ID. Resolve only backups in the
    # simulation component's validated proof to their exact original names.
    aliases={};record={};originals={};added_fields=set();added_methods=set()
    if any(str(m.Name).startswith('CIM2_SimOriginal_') for m in owners[0].Methods):
        from simulation_optimization import _validated_state
        verified=_validated_state(module)
        if verified is None:raise RuntimeError('Arrival simulation backup is unverified')
        if without_simulation:
            record=verified[0];originals={name:verified[2][saved] for name,saved in record['backups']}
            added_fields=set(record['added_fields']);added_methods=set(record['added_methods'])
        aliases={saved:'simulation backup of '+original for original,saved in verified[0]['backups']}
    rows={}
    def add(kind,member,value):
        name=str(member.FullName)
        key=kind+' '+aliases.get(name,name)
        if key in rows:raise RuntimeError('Duplicate Arrival runtime member: '+key)
        rows[key]=_contract_hash(value)
    for t in walk(owners):
        shape=list(type_shape(t)[:-1])
        if str(t.FullName) in record.get('original_types',{}):shape[1]=record['original_types'][str(t.FullName)]
        add('type',t,shape)
        for f in t.Fields:
            if str(f.FullName) in added_fields:continue
            shape=list(field_shape(f))
            if str(f.FullName) in record.get('original_fields',{}):shape[0]=record['original_fields'][str(f.FullName)]
            add('field',f,shape)
        for m in t.Methods:
            if str(m.FullName) in added_methods:continue
            if not m.HasBody:
                # CLR delegate entry points are runtime-implemented, not empty IL.
                # Keep their complete signature/flags inside the same pinned contract.
                if (str(t.FullName).startswith('CIM2ArrivalMargin/Bus')
                        and t.BaseType is not None and str(t.BaseType.FullName)=='System.MulticastDelegate'
                        and m.IsRuntime and str(m.Name) in ('.ctor','Invoke','BeginInvoke','EndInvoke')
                        and not (m.HasGenericParameters or m.HasCustomAttributes or m.HasSecurityDeclarations
                                 or m.HasOverrides or m.HasPInvokeInfo)):
                    shape=(int(m.Attributes),int(m.ImplAttributes),bool(m.HasThis),bool(m.ExplicitThis),
                           str(m.CallingConvention),str(m.ReturnType.FullName),
                           tuple((str(p.Name),int(p.Attributes),str(p.ParameterType.FullName),
                                  bool(p.HasCustomAttributes),bool(p.HasMarshalInfo)) for p in m.Parameters))
                    add('method',m,(shape,'CLR runtime delegate'))
                    continue
                raise RuntimeError('Missing Arrival runtime method body')
            name=str(m.Name)
            if t==owners[0] and name in ('CorrectedMaxLines','SearchLimit','RoutingOptimizationEnabled','RoutingCandidatePercent'):
                ins=m.Body.Instructions
                if name=='RoutingOptimizationEnabled':
                    _routing_optimization_literal(m)
                elif name=='RoutingCandidatePercent':
                    from transit_budget import candidate_percent
                    candidate_percent(module)
                else:
                    if len(ins)!=2 or str(ins[0].OpCode)!='ldc.i4' or str(ins[1].OpCode)!='ret':
                        raise RuntimeError('Arrival configuration getter is malformed: '+name)
                    value=int(ins[0].Operand)
                    if name=='SearchLimit':validate_search_strength(value)
                    elif not 0<=value<=100:raise RuntimeError('Invalid maximum lines')
                body='configuration'
            else:body=fingerprint(originals.get(str(m.FullName),m))
            shape=list(method_shape(originals.get(str(m.FullName),m)))
            if str(m.FullName) in record.get('original_method_attrs',{}):shape[0]=record['original_method_attrs'][str(m.FullName)]
            add('method',m,(shape,body))
    return rows


def routing_runtime_version(module):
    from arrival_runtime_blob import UPGRADE_MEMBERS
    if module.GetType('CIM2ArrivalMargin') is None:
        manager=module.GetType('PathManager')
        action=next((t for t in manager.NestedTypes if str(t.Name)=='PathFindAction'),None) if manager is not None else None
        if action is not None:
            execute=next((m for m in action.Methods if str(m.Name)=='Execute'),None)
            if (any(str(m.Name)=='CIM2_ExecuteArrivalSearch' for m in action.Methods) or
                    execute is not None and execute.HasBody and any(str(i.Operand)=='CIM2_PREFLIGHT_BEGIN' for i in execute.Body.Instructions)):
                raise RuntimeError('Arrival runtime owner is missing from installed routing hooks')
        return 'absent'
    rows=_routing_members(module,without_simulation=True)
    digest=_contract_hash(rows)
    if digest in _LEGACY_ROUTING:return 'legacy'
    if digest in _RELEASED_ROUTING:
        if any(rows.get(key)!=old for key,(old,new) in UPGRADE_MEMBERS.items()):
            raise RuntimeError('Arrival 升级成员与其他组件冲突。')
        return '0.2.7'
    from arrival_legacy_028 import UPGRADE_MEMBERS as old028
    from arrival_legacy_029 import UPGRADE_MEMBERS as old029, BOARDING_BODIES
    boarding = dict(old029)
    for key, body in BOARDING_BODIES.items():
        boarding[key] = (UPGRADE_MEMBERS[key][0], body)
    from arrival_legacy_selection import SELECTION_MEMBERS
    from arrival_legacy_032 import UPGRADE_MEMBERS as old032
    from arrival_legacy_access_v3 import UPGRADE_MEMBERS as old_access_v3
    from arrival_legacy_access_v4 import UPGRADE_MEMBERS as old_access_v4
    from arrival_legacy_033 import UPGRADE_MEMBERS as old033
    from arrival_legacy_036 import UPGRADE_MEMBERS as old036
    from arrival_legacy_serial import UPGRADE_MEMBERS as serial
    from arrival_legacy_pre_candidate_refresh import UPGRADE_MEMBERS as pre_candidate
    from arrival_legacy_pre_partial_station import UPGRADE_MEMBERS as pre_partial_station
    from arrival_legacy_pre_shared_transfer import UPGRADE_MEMBERS as pre_shared_transfer
    from arrival_legacy_quality import UPGRADE_MEMBERS as pre_quality
    for version, delta in (('current', UPGRADE_MEMBERS), ('pre-quality',pre_quality), ('pre-shared-transfer',pre_shared_transfer), ('pre-partial-station',pre_partial_station), ('pre-candidate-refresh',pre_candidate), ('serial-nsf',serial), ('0.3.6',old036), ('0.3.3',old033), ('access-v4',old_access_v4), ('access-v3',old_access_v3), ('0.3.2', old032), ('selection',dict(old029, **SELECTION_MEMBERS)), ('boarding', boarding), ('0.2.9', old029), ('0.2.8', old028)):
        projected = dict(rows)
        for key, (old, new) in delta.items():
            if projected.get(key) != new:
                break
            if old is None:
                del projected[key]
            else:
                projected[key] = old
        else:
            if _contract_hash(projected) in _RELEASED_ROUTING:
                if version != '0.2.8':
                    _validate_transit_taste(module)
                if version in ('current', 'pre-quality', 'pre-shared-transfer', 'pre-partial-station', 'pre-candidate-refresh', 'serial-nsf', '0.3.6', '0.3.3', '0.3.2', 'access-v3', 'access-v4') and any(m.Name=='InspectTimedChoicesV2' for m in module.GetType('CIM2ArrivalMargin').Methods):
                    from walk_timing_patch import validate_walk_timing, walk_contract
                    validate_walk_timing(module)
                    if version in ('current','pre-quality', 'pre-shared-transfer', 'pre-partial-station','pre-candidate-refresh','serial-nsf','0.3.6','0.3.3','access-v3','access-v4') and any(m.Name == 'InspectTimedChoicesV3' for m in module.GetType('CIM2ArrivalMargin').Methods):
                        from walk_timing_patch import (ACCESS_035_SHA256, ACCESS_036_SHA256, ACCESS_SERIAL_SHA256,
                                                       ACCESS_ADAPTIVE_SHA256, ACCESS_BOUNDED_WARMUP_SHA256,
                                                       ACCESS_ALL_NEIGHBORS_SHA256, ACCESS_BUILDING_LOAD_SHA256, ACCESS_INCREMENTAL_SHA256,
                                                       ACCESS_BEFORE_BOUNDED_STATION_SHA256, ACCESS_BEFORE_PARTIAL_STATION_SHA256,
                                                       ACCESS_BEFORE_NEARBY_ALIGHT_SHA256, ACCESS_BEFORE_SHARED_TRANSFER_SHA256, ACCESS_BEFORE_LOCAL_BUILDING_SHA256, ACCESS_BEFORE_BUILDING_GRACE_SHA256, ACCESS_BEFORE_LOAD_PROGRESS_SHA256, ACCESS_BEFORE_LOADING_DISPLAY_SHA256, ACCESS_BEFORE_DEMAND_EGRESS_SHA256, ACCESS_BEFORE_NATIVE_COVERAGE_SHA256, ACCESS_BEFORE_BUILDING_USER_INDEX_SHA256, ACCESS_BEFORE_LOCAL_REMOVAL_SHA256, ACCESS_BEFORE_SUCCESSIVE_REMOVAL_SHA256, ACCESS_BEFORE_REPLACEMENT_REMOVAL_SHA256, ACCESS_BEFORE_NUMERIC_NEGATIVE_PROOF_SHA256, ACCESS_BEFORE_MANAGED_OWNER_SHA256,
                                                       ACCESS_BEFORE_SHARED_LOAD_SHA256, ACCESS_BEFORE_ACCESS_READ_SHA256, ACCESS_BEFORE_DEFAULT_WORKERS_SHA256, validate_access_contract)
                        validate_access_contract(module)
                        from walk_timing_blob import HELPER_SHA256
                        from walk_timing_legacy_access_v3 import HELPER_SHA256 as ACCESS_V3_SHA256
                        from walk_timing_legacy_access_v4 import HELPER_SHA256 as ACCESS_V4_SHA256
                        from walk_timing_legacy_access_128 import HELPER_SHA256 as ACCESS_128_SHA256
                        from walk_timing_legacy_access_cohort import HELPER_SHA256 as ACCESS_COHORT_SHA256
                        expected = {'current': (HELPER_SHA256,),
                                    'pre-quality': (ACCESS_BEFORE_MANAGED_OWNER_SHA256, ACCESS_BEFORE_NUMERIC_NEGATIVE_PROOF_SHA256),
                                    'pre-shared-transfer': (HELPER_SHA256, ACCESS_BEFORE_SHARED_TRANSFER_SHA256),
                                    'pre-partial-station': (HELPER_SHA256, ACCESS_BEFORE_PARTIAL_STATION_SHA256, ACCESS_BEFORE_BOUNDED_STATION_SHA256),
                                    'pre-candidate-refresh': (HELPER_SHA256, ACCESS_INCREMENTAL_SHA256,
                                                              ACCESS_BUILDING_LOAD_SHA256, ACCESS_ALL_NEIGHBORS_SHA256),
                                    'serial-nsf': (ACCESS_SERIAL_SHA256,), '0.3.6': (ACCESS_036_SHA256, ACCESS_035_SHA256, ACCESS_COHORT_SHA256), '0.3.3': (HELPER_SHA256, ACCESS_036_SHA256, ACCESS_035_SHA256, ACCESS_ADAPTIVE_SHA256), 'access-v3': (ACCESS_V3_SHA256,),
                                    'access-v4': (ACCESS_V4_SHA256, ACCESS_128_SHA256)}
                        walk_hash=walk_contract(module.GetType('CIM2WalkTiming'))
                        if version=='current' and walk_hash!=HELPER_SHA256 and walk_hash in (
                                ACCESS_COHORT_SHA256, ACCESS_035_SHA256, ACCESS_036_SHA256,
                                ACCESS_ADAPTIVE_SHA256, ACCESS_BOUNDED_WARMUP_SHA256, ACCESS_ALL_NEIGHBORS_SHA256,
                                ACCESS_BUILDING_LOAD_SHA256, ACCESS_INCREMENTAL_SHA256,
                                ACCESS_BEFORE_BOUNDED_STATION_SHA256, ACCESS_BEFORE_PARTIAL_STATION_SHA256, ACCESS_BEFORE_NEARBY_ALIGHT_SHA256, ACCESS_BEFORE_SHARED_TRANSFER_SHA256, ACCESS_BEFORE_LOCAL_BUILDING_SHA256, ACCESS_BEFORE_BUILDING_GRACE_SHA256, ACCESS_BEFORE_LOAD_PROGRESS_SHA256, ACCESS_BEFORE_LOADING_DISPLAY_SHA256, ACCESS_BEFORE_DEMAND_EGRESS_SHA256, ACCESS_BEFORE_NATIVE_COVERAGE_SHA256, ACCESS_BEFORE_BUILDING_USER_INDEX_SHA256, ACCESS_BEFORE_LOCAL_REMOVAL_SHA256, ACCESS_BEFORE_SUCCESSIVE_REMOVAL_SHA256, ACCESS_BEFORE_REPLACEMENT_REMOVAL_SHA256, ACCESS_BEFORE_NUMERIC_NEGATIVE_PROOF_SHA256, ACCESS_BEFORE_MANAGED_OWNER_SHA256,
                                ACCESS_BEFORE_SHARED_LOAD_SHA256, ACCESS_BEFORE_ACCESS_READ_SHA256, ACCESS_BEFORE_DEFAULT_WORKERS_SHA256):
                            # The Arrival owner is unchanged. Refresh only the verified walking helper.
                            return 'access-v4-cohort'
                        if walk_hash not in expected[version]:
                            raise RuntimeError('首末接驳运行时与当前算路组件不匹配')
                return version
    raise RuntimeError('未知的 Arrival 算路运行时指纹，无法安全升级。')


def _validate_transit_taste(module):
    from Mono.Cecil import FieldAttributes
    owner=module.GetType('CIM2ArrivalMargin')
    if owner is None:return
    needs=any(str(getattr(i.Operand,'Name',''))=='CIM2_TransitTaste'
              for m in owner.Methods if m.HasBody for i in m.Body.Instructions)
    if not needs:return
    manager=module.GetType('PathManager')
    action=next(t for t in manager.NestedTypes if str(t.Name)=='PathFindAction')
    fields=[f for f in action.Fields if str(f.Name)=='CIM2_TransitTaste']
    if (len(fields)!=1 or str(fields[0].FieldType.FullName)!='System.Int32'
            or fields[0].Attributes != FieldAttributes.Assembly):
        raise RuntimeError('乘客稳定偏好字段损坏，拒绝修改算路组件')


def routing_runtime_needs_upgrade(module):
    return routing_runtime_version(module) in ('legacy','0.2.7','0.2.8','0.2.9','boarding','selection','0.3.2','access-v3','access-v4','access-v4-cohort','pre-candidate-refresh','pre-quality', 'pre-shared-transfer', 'pre-partial-station','serial-nsf','0.3.6')


def refresh_routing_runtime(module):
    """Update the known released owner in place, retaining all external hook references."""
    version=routing_runtime_version(module)
    if version=='current':return False
    if version not in ('0.2.7','0.2.8','0.2.9','boarding','selection','0.3.2','0.3.3','access-v3','access-v4','access-v4-cohort','pre-candidate-refresh','pre-quality', 'pre-shared-transfer', 'pre-partial-station','serial-nsf','0.3.6'):raise RuntimeError('Expected a verified released Arrival runtime')
    from simulation_optimization import WALK_ONLY, remove, install_walk_preparation
    shared = module.GetType(WALK_ONLY) is not None
    if shared and not remove(module):
        raise RuntimeError('步行准备升级缺少原始入口')
    changed = _refresh_released_routing(module, version)
    _upgrade_retired_stage_peer(module)
    if shared and not install_walk_preparation(module):
        raise RuntimeError('步行准备入口未能恢复')
    return changed


def _upgrade_retired_stage_peer(module):
    from walk_timing_blob import SOURCE_SHA256
    from stage_transit_patch import _v9, install_stage_transit
    if 'TransitStagePublishedWalk.cs' in SOURCE_SHA256 and _v9(module):
        if not install_stage_transit(module) or _v9(module):
            raise RuntimeError('Shared walking upgrade left its Stage predecessor installed')


def _refresh_released_routing(module, version):
    if version=='access-v4-cohort':
        from walk_timing_patch import refresh_walk_timing
        from walk_timing_blob import SOURCE_SHA256
        if 'TransitStagePublishedWalk.cs' in SOURCE_SHA256 and module.GetType('CIM2SimulationParallel') is not None:
            from simulation_optimization import remove_simulation_optimization, install_simulation_optimization
            if not remove_simulation_optimization(module):raise RuntimeError('步行模拟帧更新缺少可验证的模拟证明')
            refreshed=refresh_walk_timing(module)
            install_simulation_optimization(module)
            return refreshed
        return refresh_walk_timing(module)
    owner=module.GetType('CIM2ArrivalMargin')
    if any(str(m.Name).startswith('CIM2_SimOriginal_') for m in owner.Methods):
        from simulation_optimization import remove_simulation_optimization, install_simulation_optimization
        remove_simulation_optimization(module)
        if routing_runtime_version(module)!=version:raise RuntimeError('模拟优化的原始算路契约不匹配')
        _refresh_released_routing(module,version)
        install_simulation_optimization(module)
        if routing_runtime_version(module)!='current':raise RuntimeError('模拟优化恢复后算路契约校验失败')
        return True
    from arrival_runtime_blob import UPGRADE_MEMBERS, UPGRADE_FROM_029, UPGRADE_FROM_BOARDING, UPGRADE_FROM_SELECTION, UPGRADE_FROM_032
    from arrival_legacy_access_v3 import UPGRADE_MEMBERS as old_access_v3
    from arrival_legacy_access_v4 import UPGRADE_MEMBERS as old_access_v4
    access_v3_members = tuple(key for key,(old,new) in UPGRADE_MEMBERS.items() if old_access_v3.get(key,(old,old))[1]!=new)
    access_v4_members = tuple(key for key,(old,new) in UPGRADE_MEMBERS.items() if old_access_v4.get(key,(old,old))[1]!=new)
    from arrival_legacy_033 import UPGRADE_MEMBERS as old033
    from033 = tuple(key for key,(old,new) in UPGRADE_MEMBERS.items() if old033.get(key,(old,old))[1]!=new)
    from arrival_legacy_036 import UPGRADE_MEMBERS as old036
    from arrival_legacy_serial import UPGRADE_MEMBERS as serial
    from arrival_legacy_pre_candidate_refresh import UPGRADE_MEMBERS as pre_candidate
    from036 = tuple(key for key,(old,new) in UPGRADE_MEMBERS.items() if old036.get(key,(old,old))[1]!=new)
    from_serial = tuple(key for key,(old,new) in UPGRADE_MEMBERS.items() if serial.get(key,(old,old))[1]!=new)
    from_pre_candidate = tuple(key for key,(old,new) in UPGRADE_MEMBERS.items() if pre_candidate.get(key,(old,old))[1]!=new)
    from arrival_legacy_pre_partial_station import UPGRADE_MEMBERS as pre_partial_station
    from_pre_partial_station = tuple(key for key,(old,new) in UPGRADE_MEMBERS.items() if pre_partial_station.get(key,(old,old))[1]!=new)
    from arrival_legacy_pre_shared_transfer import UPGRADE_MEMBERS as pre_shared_transfer
    from arrival_legacy_quality import UPGRADE_MEMBERS as pre_quality
    from_pre_shared_transfer = tuple(key for key,(old,new) in UPGRADE_MEMBERS.items() if pre_shared_transfer.get(key,(old,old))[1]!=new)
    from_pre_quality = tuple(key for key,(old,new) in UPGRADE_MEMBERS.items() if pre_quality.get(key,(old,old))[1]!=new)
    members = {'pre-quality': from_pre_quality, 'pre-shared-transfer': from_pre_shared_transfer, 'pre-partial-station': from_pre_partial_station, 'pre-candidate-refresh': from_pre_candidate, 'serial-nsf': from_serial, '0.3.6': from036, '0.3.3': from033, '0.2.9': UPGRADE_FROM_029, 'boarding': UPGRADE_FROM_BOARDING, 'selection': UPGRADE_FROM_SELECTION, '0.3.2': UPGRADE_FROM_032, 'access-v3': access_v3_members, 'access-v4': access_v4_members}.get(version, UPGRADE_MEMBERS)
    _install_arrival_margin(module, False, 0, 0, 0, refresh=True, refresh_members=members)
    if routing_runtime_version(module)!='current':
        raise RuntimeError('Arrival runtime upgrade did not reach the current contract')
    return True


def install_arrival_margin(module, enabled, gap, buffer, max_lines=0):
    routing_runtime_version(module)
    _install_arrival_margin(module, enabled, gap, buffer, max_lines, refresh=False)


def _install_arrival_margin(module, enabled, gap, buffer, max_lines, *, refresh, refresh_members=None):
    from System import Array, Byte, SByte, Int32, Int64, Single, Double
    from System.IO import MemoryStream
    from Mono.Cecil import (AssemblyDefinition, TypeDefinition, MethodDefinition, FieldDefinition,
        ParameterDefinition, ParameterAttributes, MethodAttributes, FieldAttributes, ArrayType, ByReferenceType,
        TypeReference, MethodReference, FieldReference, RequiredModifierType, OptionalModifierType)
    from Mono.Cecil.Cil import Instruction, OpCodes, VariableDefinition, ExceptionHandler
    def walk(ts):
        for t in ts:
            yield t
            yield from walk(t.NestedTypes)
    stream=MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    template=AssemblyDefinition.ReadAssembly(stream)
    source=next(t for t in template.MainModule.Types if str(t.Name)=='CIM2ArrivalMargin')
    if any(m.Name=='InspectTimedChoicesV2' for m in source.Methods) and module.GetType('CIM2WalkTiming') is None:
        from walk_timing_patch import install_walk_timing
        install_walk_timing(module)
    if any(m.Name=='InspectTimedChoicesV3' for m in source.Methods):
        from walk_timing_patch import refresh_walk_timing
        refresh_walk_timing(module)
    types={str(t.FullName):t for t in walk(module.Types)}
    path=types['PathManager/PathFindAction']
    execute=next(m for m in path.Methods if str(m.Name)=='Execute')
    from arrival_async_patch import (remove_hooks, install_hooks, install_save_pause, install_candidate_cleanup,
                                     install_delivered_boarding_guard)
    if not refresh:
        remove_hooks(module)
        for name in ('CIM2_TransitJob',):
            if not any(str(f.Name)==name for f in path.Fields):
                path.Fields.Add(FieldDefinition(name,FieldAttributes.Assembly,module.TypeSystem.Object))
        layer_type=types['PathManager/Layer']
        if not any(str(f.Name)=='CIM2_TransitLayer' for f in layer_type.Fields):
            layer_type.Fields.Add(FieldDefinition('CIM2_TransitLayer',FieldAttributes.Assembly,module.TypeSystem.Boolean))
        snapshot_field=next((f for f in path.Fields if str(f.Name)=='CIM2_TransitSnapshot'),None)
        if snapshot_field is None:
            snapshot_field=FieldDefinition('CIM2_TransitSnapshot',FieldAttributes.Assembly,module.TypeSystem.Object)
            path.Fields.Add(snapshot_field)
        # Remove our entry block and per-node guard before cloning on repeat saves.
        entry=list(execute.Body.Instructions)
        if entry and str(entry[0].Operand)=='CIM2_PREFLIGHT_BEGIN':
            end=next(i for i in entry if str(i.Operand)=='CIM2_PREFLIGHT_END')
            cut=entry.index(end)+2
            for ins in entry[:cut]:execute.Body.GetILProcessor().Remove(ins)
        for call in list(execute.Body.Instructions):
            if str(call.OpCode)=='call' and str(getattr(call.Operand,'Name',''))=='SegmentAllowed':
                for ins in (call.Previous.Previous,call.Previous,call.Next,call):execute.Body.GetILProcessor().Remove(ins)
            if str(call.OpCode)=='stfld' and str(getattr(call.Operand,'Name',''))=='CIM2_TransitSnapshot':
                for ins in (call.Previous.Previous,call.Previous,call):execute.Body.GetILProcessor().Remove(ins)
        # Remove only our previous end-of-search hook before cloning fresh native IL.
        il=execute.Body.GetILProcessor()
        for call in list(execute.Body.Instructions):
            if str(call.OpCode)=='call' and str(getattr(call.Operand,'Name',''))=='Finish':
                block=[call];p=call.Previous
                for _ in range(5): block.append(p);p=p.Previous
                for ins in block: il.Remove(ins)
        old=types.get('CIM2ArrivalMargin')
        if old is not None:
            from walk_timing_patch import detach_arrival_frame
            detach_arrival_frame(module)
            module.Types.Remove(old)
        for m in list(path.Methods):
            if str(m.Name)=='CIM2_ExecuteArrivalSearch':path.Methods.Remove(m)
    if any(str(getattr(i.Operand,'Name',''))=='CIM2_TransitTaste'
           for m in source.Methods if m.HasBody for i in m.Body.Instructions):
        fields=[f for f in path.Fields if str(f.Name)=='CIM2_TransitTaste']
        if not fields:
            path.Fields.Add(FieldDefinition('CIM2_TransitTaste',FieldAttributes.Assembly,module.TypeSystem.Int32))
        _validate_transit_taste_shape=next(f for f in path.Fields if str(f.Name)=='CIM2_TransitTaste')
        if (len([f for f in path.Fields if str(f.Name)=='CIM2_TransitTaste'])!=1
                or str(_validate_transit_taste_shape.FieldType.FullName)!='System.Int32'
                or _validate_transit_taste_shape.Attributes != FieldAttributes.Assembly):
            raise RuntimeError('乘客稳定偏好字段与新算路组件冲突')
    mapping={};new_types=set()
    def declare(t,parent=None):
        if refresh and str(t.FullName) in types:
            mapping[t]=types[str(t.FullName)]
            for child in t.NestedTypes:declare(child,mapping[t])
            return
        if refresh and 'type '+str(t.FullName) not in refresh_members:
            raise RuntimeError('Unverified Arrival runtime type addition: '+str(t.FullName))
        n=TypeDefinition(t.Namespace,t.Name,t.Attributes,module.TypeSystem.Object)
        if parent is None:module.Types.Add(n)
        else:parent.NestedTypes.Add(n)
        mapping[t]=n;types[str(t.FullName)]=n;new_types.add(t)
        for child in t.NestedTypes:declare(child,n)
    declare(source)
    def typ(t):
        if isinstance(t,RequiredModifierType):return RequiredModifierType(typ(t.ModifierType),typ(t.ElementType))
        if isinstance(t,OptionalModifierType):return OptionalModifierType(typ(t.ModifierType),typ(t.ElementType))
        if isinstance(t,ArrayType):return ArrayType(typ(t.ElementType),t.Rank)
        if isinstance(t,ByReferenceType):return ByReferenceType(typ(t.ElementType))
        if str(t.FullName) in types:return types[str(t.FullName)]
        primitive=getattr(module.TypeSystem,str(t.MetadataType),None)
        if primitive is not None:return primitive
        if str(getattr(t.Scope,'Name',''))=='mscorlib':
            return TypeReference(t.Namespace,t.Name,module,module.TypeSystem.CoreLibrary,t.IsValueType)
        return module.ImportReference(t)
    for t in walk([source]):
        nt=mapping[t]
        if not refresh or t in new_types:nt.BaseType=typ(t.BaseType)
        old_fields={str(f.FullName):f for f in nt.Fields}
        old_methods={str(m.FullName):m for m in nt.Methods}
        for f in t.Fields:
            if refresh and str(f.FullName) in old_fields:
                mapping[f]=old_fields[str(f.FullName)]
                continue
            nf=FieldDefinition(f.Name,f.Attributes,typ(f.FieldType));nt.Fields.Add(nf);mapping[f]=nf
            if f.HasConstant:nf.Constant=Int64(f.Constant) if str(f.FieldType.FullName)=="System.Int64" else Int32(f.Constant)
        for m in t.Methods:
            if refresh and str(m.FullName) in old_methods:
                nm=old_methods[str(m.FullName)]
                mapping[m]=nm
                for p,np in zip(m.Parameters,nm.Parameters):
                    # Signature and identity remain intact; align the owned
                    # parameter metadata with a fresh current installation.
                    np.Name=p.Name
                    mapping[p]=np
                continue
            nm=MethodDefinition(m.Name,m.Attributes,typ(m.ReturnType));nm.ImplAttributes=m.ImplAttributes;nt.Methods.Add(nm);mapping[m]=nm
            for p in m.Parameters:
                np=ParameterDefinition(p.Name,p.Attributes,typ(p.ParameterType));nm.Parameters.Add(np);mapping[p]=np
    def operand(o):
        if o is None:return None
        if o in mapping:return mapping[o]
        if isinstance(o,TypeReference):return typ(o)
        if isinstance(o,FieldReference):
            owner=types.get(str(o.DeclaringType.FullName))
            if owner is not None:
                while owner is not None:
                    f=next((f for f in owner.Fields if str(f.Name)==str(o.Name)),None)
                    if f is not None:
                        if str(f.FieldType.FullName)!=str(o.FieldType.FullName):
                            raise RuntimeError("Runtime contract type mismatch: "+str(o.FullName))
                        if not f.IsPublic:f.Attributes=(f.Attributes & ~FieldAttributes.FieldAccessMask)|FieldAttributes.Assembly
                        return f
                    owner=owner.BaseType.Resolve() if owner.BaseType else None
                raise RuntimeError('Missing runtime contract field '+str(o.FullName))
            return FieldReference(o.Name,typ(o.FieldType),typ(o.DeclaringType))
        if isinstance(o,MethodReference):
            owner=types.get(str(o.DeclaringType.FullName))
            if owner is not None:
                m=next((m for m in owner.Methods if str(m.Name)==str(o.Name) and
                     [str(p.ParameterType.FullName) for p in m.Parameters]==[str(p.ParameterType.FullName) for p in o.Parameters]),None)
                if m is None:raise RuntimeError('Missing runtime contract method '+str(o.FullName))
                if not m.IsPublic:m.Attributes=(m.Attributes & ~MethodAttributes.MemberAccessMask)|MethodAttributes.Assembly
                return m
            r=MethodReference(o.Name,typ(o.ReturnType),typ(o.DeclaringType))
            r.HasThis=o.HasThis;r.ExplicitThis=o.ExplicitThis;r.CallingConvention=o.CallingConvention
            for p in o.Parameters:r.Parameters.Add(ParameterDefinition(typ(p.ParameterType)))
            return r
        # Branch tables are the only non-scalar operands not covered above.
        if isinstance(o,Array[Instruction]):return Array[Instruction]([mapping[x] for x in o])
        return o
    def body(src,dst):
        dst.Body.InitLocals=src.Body.InitLocals;dst.Body.MaxStackSize=src.Body.MaxStackSize
        for v in src.Body.Variables:
            nv=VariableDefinition(typ(v.VariableType));dst.Body.Variables.Add(nv);mapping[v]=nv
        for ins in src.Body.Instructions:
            ni=Instruction.Create(OpCodes.Nop);ni.OpCode=ins.OpCode;dst.Body.Instructions.Add(ni);mapping[ins]=ni
        for ins in src.Body.Instructions:
            value=operand(ins.Operand)
            boxes={'InlineI':Int32,'InlineI8':Int64,'ShortInlineI':SByte,'InlineR':Double,'ShortInlineR':Single}
            box=boxes.get(str(ins.OpCode.OperandType))
            mapping[ins].Operand=box(value) if box is not None else value
        for e in src.Body.ExceptionHandlers:
            ne=ExceptionHandler(e.HandlerType)
            for name in ('TryStart','TryEnd','HandlerStart','HandlerEnd','FilterStart'):
                setattr(ne,name,mapping.get(getattr(e,name)))
            if e.CatchType is not None:ne.CatchType=typ(e.CatchType)
            dst.Body.ExceptionHandlers.Add(ne)
    if any(m.Name=='WakeWalkRequests' for m in source.Methods):
        from walk_timing_patch import bind_arrival_wake
        bind_arrival_wake(module, mapping[next(m for m in source.Methods if m.Name=='WakeWalkRequests')])
    if refresh:
        from Mono.Cecil.Cil import MethodBody
        try:
            for t in walk([source]):
                for m in t.Methods:
                    if m.HasBody and 'method '+str(m.FullName) in refresh_members:
                        target=mapping[m]
                        target.Body=MethodBody(target)
                        body(m,target)
            methods={str(m.Name):m for m in types['CIM2ArrivalMargin'].Methods}
            install_save_pause(types,methods)
            install_candidate_cleanup(types,methods)
            install_delivered_boarding_guard(types,methods)
        finally:
            template.Dispose();stream.Dispose()
        return
    for t in walk([source]):
        for m in t.Methods:
            if m.HasBody:body(m,mapping[m])
    helper=types['CIM2ArrivalMargin']
    methods={str(m.Name):m for m in helper.Methods}
    maximum=methods['CorrectedMaxLines']
    maximum.Body.Instructions.Clear()
    maximum.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4,Int32(max_lines)))
    maximum.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
    # TickIdle end candidates are incoming segments at the destination stop.
    # The offset is only egress walking; the corrected core adds the whole ride.
    idle=next(m for m in types['CitizenData'].Methods if str(m.Name)=='TickIdle')
    native_items=list(idle.Body.Instructions)
    ctor=next(i for i in native_items if str(i.OpCode)=='newobj' and str(getattr(i.Operand.DeclaringType,'FullName',''))=='PathManager/PathFindAction')
    prefix=native_items[:native_items.index(ctor)]
    distances=[i for i in prefix if str(getattr(i.Operand,'Name',''))=='VectorLength3D']
    if len(distances)!=2:raise RuntimeError('公交端点距离入口不匹配')
    distance=distances[-1];position=prefix.index(distance)
    location=next(i for i in reversed(prefix[:position]) if str(getattr(i.Operand,'Name','')) in ('m_sourceLocation','m_targetLocation'))
    # Repair experimental builds which changed the field operand permanently.
    location.Operand=next(f for f in types['CitizenData'].Fields if str(f.Name)=='m_sourceLocation')
    # The early v8 guard may reject only absent service data, never current time.
    single=next(m for m in path.Methods if str(m.Name)=='CIM2_PathWithinServiceHoursSegment')
    single.Body.Instructions.Clear();single.Body.Variables.Clear();single.Body.ExceptionHandlers.Clear()
    # Full verification is deferred until native queue cleanup. Even malformed
    # stop offsets cannot veto a segment merely passed through while on board.
    single.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1))
    single.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
    # Apply the same immutable request snapshot in both initial and retry search.
    queue=next(i for i in execute.Body.Instructions if str(i.OpCode)=='ldloc.1' and str(i.Next.OpCode) in ('brtrue','brtrue.s'))
    popped=next(i for i in execute.Body.Instructions if str(i.OpCode)=='stloc.1' and str(i.Previous.OpCode)=='sub' and str(i.Previous.Previous.OpCode)=='ldc.i4.1' and str(i.Previous.Previous.Previous.OpCode)=='ldloc.1')
    pop_anchor=popped.Next
    for ins in (Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldloc,execute.Body.Variables[10]),Instruction.Create(OpCodes.Call,methods['SegmentAllowed']),Instruction.Create(OpCodes.Brfalse,queue)):
        il.InsertBefore(pop_anchor,ins)
    core=MethodDefinition('CIM2_ExecuteArrivalSearch',MethodAttributes.Assembly,module.TypeSystem.Void)
    path.Methods.Add(core)
    for p in execute.Parameters:
        np=ParameterDefinition(p.Name,p.Attributes,p.ParameterType);core.Parameters.Add(np);mapping[p]=np
    bans=ParameterDefinition('bans',getattr(ParameterAttributes,'None'),types['CIM2ArrivalMargin/Exclusion']);core.Parameters.Add(bans)
    body(execute,core)
    ci=core.Body.GetILProcessor();items=list(core.Body.Instructions)
    # Reject a banned edge before native visited checks, without modifying graph arrays.
    store=next(i for i in items if str(i.OpCode) in ('stloc','stloc.s') and str(i.Operand)=='V_12')
    anchor=store.Next
    nulltest=anchor.Next
    skip=nulltest.Operand
    for ins in (Instruction.Create(OpCodes.Ldarg,bans),Instruction.Create(OpCodes.Ldloc,core.Body.Variables[12]),
                Instruction.Create(OpCodes.Ldloc,core.Body.Variables[10]),Instruction.Create(OpCodes.Call,methods['Allowed']),
                Instruction.Create(OpCodes.Brfalse,skip)):
        ci.InsertBefore(anchor,ins)
    # An excluded origin remains an ordinary traversable graph node. Skip its
    # start marking, rather than rejecting all paths through that shared node.
    start_store=next(i for i in items if str(i.OpCode) in ('stloc','stloc.s') and str(i.Operand)=='V_4')
    anchor=start_store.Next
    skip=anchor.Next.Operand
    for ins in (Instruction.Create(OpCodes.Ldarg,bans),Instruction.Create(OpCodes.Ldnull),
                Instruction.Create(OpCodes.Ldloc,core.Body.Variables[4]),Instruction.Create(OpCodes.Call,methods['Allowed']),
                Instruction.Create(OpCodes.Brfalse,skip)):
        ci.InsertBefore(anchor,ins)
    run=methods['RunNative'];run.Body.Instructions.Clear();run.Body.ExceptionHandlers.Clear()
    for op in (OpCodes.Ldarg_0,OpCodes.Ldarg_1,OpCodes.Ldarg_2):run.Body.Instructions.Add(Instruction.Create(op))
    run.Body.Instructions.Add(Instruction.Create(OpCodes.Call,core));run.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
    # Retries retain request arrays and must NOT signal Action.m_ready. The
    # outer native finally publishes completion only after filtering finishes.
    for ins in list(core.Body.Instructions):
        if str(ins.OpCode)=='stfld' and str(getattr(ins.Operand,'Name','')) in ('m_startSegments','m_endSegments'):
            for x in (ins.Previous.Previous,ins.Previous,ins):x.OpCode=OpCodes.Nop;x.Operand=None
        if str(ins.OpCode)=='call' and str(getattr(ins.Operand,'FullName','')).endswith('PathManager/Action::Execute(PathManager/Layer)'):
            for x in (ins.Previous.Previous,ins.Previous,ins):x.OpCode=OpCodes.Nop;x.Operand=None
    # All queue/node cleanup has finished, but request arrays still exist and
    # the base Action has not published readiness to a waiting simulation thread.
    clear=next(i for i in execute.Body.Instructions if str(i.OpCode)=='stfld' and str(getattr(i.Operand,'Name',''))=='m_startSegments')
    anchor=clear.Previous.Previous
    for ins in (Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldarg_1),
                Instruction.Create(OpCodes.Ldc_I4,Int32(enabled)),Instruction.Create(OpCodes.Ldc_I4,Int32(gap)),
                Instruction.Create(OpCodes.Ldc_I4,Int32(buffer)),Instruction.Create(OpCodes.Call,methods['Finish'])):
        il.InsertBefore(anchor,ins)
    for ins in (Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldnull),Instruction.Create(OpCodes.Stfld,snapshot_field)):
        il.InsertBefore(anchor,ins)
    # Preflight touches no native queue state. A disconnected request still
    # clears its arrays/result and publishes the native completion notification.
    first=execute.Body.Instructions[0]
    end=Instruction.Create(OpCodes.Ldstr,'CIM2_PREFLIGHT_END')
    base_call=next(i.Operand for i in execute.Body.Instructions if str(i.OpCode)=='call' and str(getattr(i.Operand,'FullName','')).endswith('PathManager/Action::Execute(PathManager/Layer)'))
    block=[Instruction.Create(OpCodes.Ldstr,'CIM2_PREFLIGHT_BEGIN'),Instruction.Create(OpCodes.Pop),
           Instruction.Create(OpCodes.Ldc_I4,Int32(enabled)),Instruction.Create(OpCodes.Brfalse,end),
           Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldc_I4,Int32(gap)),Instruction.Create(OpCodes.Ldc_I4,Int32(buffer)),Instruction.Create(OpCodes.Call,methods['Prepare']),Instruction.Create(OpCodes.Brtrue,end)]
    for name in ('m_startSegments','m_endSegments','m_result','CIM2_TransitSnapshot'):
        field=next(f for f in path.Fields if str(f.Name)==name)
        block.extend([Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldnull),Instruction.Create(OpCodes.Stfld,field)])
    length=next(f for f in path.Fields if str(f.Name)=='m_length')
    block.extend([Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldc_I4_0),Instruction.Create(OpCodes.Stfld,length),Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Ldarg_1),Instruction.Create(OpCodes.Call,base_call),Instruction.Create(OpCodes.Ret),end,Instruction.Create(OpCodes.Pop)])
    for ins in block:il.InsertBefore(first,ins)
    # Edited geometry invalidates cached offsets just as newly created stops do.
    line=types['LineData']
    for method in line.Methods:
        if str(method.Name) not in ('InsertStop','RemoveStop','PostReplaceStop'):continue
        li=method.Body.GetILProcessor()
        for call in list(method.Body.Instructions):
            if str(call.OpCode)=='call' and str(getattr(call.Operand,'Name',''))=='InvalidateOffsets':
                block=[call,call.Previous,call.Previous.Previous,call.Previous.Previous.Previous]
                for branch in method.Body.Instructions:
                    if branch.Operand==block[-1]:branch.Operand=call.Next
                for ins in block:li.Remove(ins)
        for call in list(method.Body.Instructions):
            if str(call.OpCode) in ('call','callvirt') and str(getattr(call.Operand,'Name',''))==('StopsUpdated' if str(method.Name)=='PostReplaceStop' else 'CreateAllSegments'):
                anchor=call.Previous
                entry=Instruction.Create(OpCodes.Ldc_I4,Int32(enabled))
                for branch in list(method.Body.Instructions):
                    if branch.Operand==anchor:branch.Operand=entry
                for ins in (entry,Instruction.Create(OpCodes.Brfalse,anchor),
                            Instruction.Create(OpCodes.Ldarg_0),Instruction.Create(OpCodes.Call,methods['InvalidateOffsets'])):
                    li.InsertBefore(anchor,ins)
    install_hooks(module,types,methods,path,execute,core,enabled,gap,buffer,location)
    from stage_transit_patch import rebind_stage_service_bridge, stage_has_optimization
    rebind_stage_service_bridge(module, enabled=enabled, gap=gap, buffer=buffer)
    bind_routing_optimization(module, stage_has_optimization(module))
    template.Dispose();stream.Dispose()
