"""Shared native transit patch, independent of daily-plan generation."""

TRANSIT_SERVICE_KEYS = ('transit_service_enabled', 'transit_service_gap_minutes',
                        'transit_first_departure_buffer_minutes')


def installed_transit_settings(module):
    """Return settings present in the executable, without supplying defaults."""
    from model_settings import MAX_LINES_HELPER_NAME, TRANSIT_CANDIDATE_HELPER_NAME
    result = {}
    arrival = module.GetType('CIM2ArrivalMargin')
    manager = module.GetType('PathManager')
    action = next(t for t in manager.NestedTypes if str(t.Name) == 'PathFindAction')
    execute = next(m for m in action.Methods if str(m.Name) == 'Execute')
    guards = {str(i.Operand.Name): i for i in execute.Body.Instructions
              if str(i.OpCode) == 'call' and str(getattr(i.Operand.DeclaringType, 'FullName', '')) == str(action.FullName)}
    maximum_call = guards.get(MAX_LINES_HELPER_NAME)
    if maximum_call is not None:
        result['max_lines'] = int(maximum_call.Previous.Operand)
    if arrival is not None:
        search_limit = next((m for m in arrival.Methods if str(m.Name) == 'SearchLimit'), None)
        if search_limit is not None:
            result['transit_search_strength'] = int(search_limit.Body.Instructions[0].Operand)
    if any(str(i.Operand) == 'CIM2_PREFLIGHT_BEGIN' for i in execute.Body.Instructions):
        from stage_legacy_reader import _service
        result.update(zip(TRANSIT_SERVICE_KEYS, _service(module)))
    else:
        # Older transit guards held these settings before Arrival added preflight.
        service_call = guards.get(TRANSIT_CANDIDATE_HELPER_NAME + 'Segment') or guards.get(TRANSIT_CANDIDATE_HELPER_NAME)
        if service_call is not None:
            flag, gap, buffer = (int(i.Operand) for i in (service_call.Previous.Previous.Previous,
                                                         service_call.Previous.Previous, service_call.Previous))
            result.update(zip(TRANSIT_SERVICE_KEYS, (bool(flag), gap, buffer)))
    return result


def ensure_routing_runtime(module, enabled):
    """On a Stage save, bootstrap the runtime or upgrade older installations."""
    from arrival_patch import routing_runtime_version, refresh_routing_runtime
    version=routing_runtime_version(module)
    if version=='current':
        from simulation_path_liveness import migrate_shared_guard
        return migrate_shared_guard(module)
    if version in ('0.2.7','0.2.8','0.2.9','boarding','selection','0.3.2','access-v3','access-v4','access-v4-cohort','pre-candidate-refresh','pre-quality','pre-shared-transfer','pre-partial-station','serial-nsf','0.3.3','0.3.6'):return refresh_routing_runtime(module)
    if not enabled:return False

    from model_settings import TRANSIT_FIRST_DEPARTURE_BUFFER_DEFAULT, TRANSIT_SERVICE_GAP_DEFAULT
    from transit_budget import configure_search_strength
    saved = installed_transit_settings(module)
    install_transit_guards(module, saved.get('max_lines', 0), saved.get('transit_service_enabled', False),
                           saved.get('transit_service_gap_minutes', TRANSIT_SERVICE_GAP_DEFAULT),
                           saved.get('transit_first_departure_buffer_minutes', TRANSIT_FIRST_DEPARTURE_BUFFER_DEFAULT))
    configure_search_strength(module, saved.get('transit_search_strength', 256))
    return True


def install_transit_guards(module, max_lines, transit_service_enabled,
                           transit_service_gap_minutes, transit_first_departure_buffer_minutes):
    # Direct transit/daily saves also reach this installer. Validate ownership
    # before changing any native guard, even when the caller bypasses Stage.
    from arrival_patch import routing_runtime_version
    routing_runtime_version(module)
    from transit_budget import candidate_percent,configure_candidate_percent
    existing_owner=module.GetType('CIM2ArrivalMargin')
    has_range=existing_owner is not None and any(str(m.Name)=='RoutingCandidatePercent' for m in existing_owner.Methods)
    saved_range=candidate_percent(module) if has_range else None
    from Mono.Cecil import MethodAttributes, MethodDefinition, ParameterDefinition, ParameterAttributes
    from Mono.Cecil.Cil import Instruction, OpCodes, VariableDefinition
    from System import Int32, Int64
    from cim2_modifier import MAX_LINES_HELPER_NAME, TRANSIT_SERVICE_HELPER_NAME, TRANSIT_CANDIDATE_HELPER_NAME
    static_private = MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig
    # Optional native PathFindAction guard.  The game has no exposed
    # max-lines setting, so this is an explicit opt-in patch.  It
    # counts consecutive transport group changes in the selected
    # SegmentItem chain, matching the line-group count used when the
    # native result array is reconstructed.
    def find_module_type(type_name):
        pending_types = list(module.Types)
        while pending_types:
            candidate = pending_types.pop()
            if str(candidate.Name) == type_name:
                return candidate
            pending_types.extend(list(candidate.NestedTypes))
        return None

    segment_type = find_module_type("Segment")
    path_action = find_module_type("PathFindAction")
    if segment_type is None or path_action is None:
        raise RuntimeError("程序集内未找到 Segment 或 PathFindAction")
    path_next = next((f for f in segment_type.Fields if str(f.Name) == "m_tempPathNext"), None)
    group_object = next((f for f in segment_type.Fields if str(f.Name) == "m_groupObject"), None)
    if path_next is None or group_object is None:
        raise RuntimeError("Segment 缺少 m_tempPathNext/m_groupObject")
    max_helper = next((m for m in path_action.Methods if str(m.Name) == MAX_LINES_HELPER_NAME), None)
    if max_helper is None:
        max_helper = MethodDefinition(MAX_LINES_HELPER_NAME, static_private, module.TypeSystem.Boolean)
        path_action.Methods.Add(max_helper)
    else:
        max_helper.Attributes = static_private
        max_helper.ReturnType = module.TypeSystem.Boolean
        max_helper.Parameters.Clear()
        max_helper.Body.Instructions.Clear()
        max_helper.Body.Variables.Clear()
        max_helper.Body.ExceptionHandlers.Clear()
    max_helper.Parameters.Add(ParameterDefinition("candidate", getattr(ParameterAttributes, "None"), segment_type))
    max_helper.Parameters.Add(ParameterDefinition("maxLines", getattr(ParameterAttributes, "None"), module.TypeSystem.Int32))
    max_helper.Body.InitLocals = True
    current_var = VariableDefinition(segment_type)
    count_var = VariableDefinition(module.TypeSystem.Int32)
    previous_group_var = VariableDefinition(group_object.FieldType)
    max_helper.Body.Variables.Add(current_var)
    max_helper.Body.Variables.Add(count_var)
    max_helper.Body.Variables.Add(previous_group_var)
    mil = max_helper.Body.GetILProcessor()
    enabled = Instruction.Create(OpCodes.Nop)
    loop = Instruction.Create(OpCodes.Nop)
    no_group = Instruction.Create(OpCodes.Nop)
    same_group = Instruction.Create(OpCodes.Nop)
    done = Instruction.Create(OpCodes.Nop)
    fail = Instruction.Create(OpCodes.Nop)
    mil.Append(Instruction.Create(OpCodes.Ldarg_1))
    mil.Append(Instruction.Create(OpCodes.Ldc_I4_0))
    mil.Append(Instruction.Create(OpCodes.Cgt_Un))
    mil.Append(Instruction.Create(OpCodes.Brtrue, enabled))
    mil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); mil.Append(Instruction.Create(OpCodes.Ret))
    mil.Append(enabled)
    mil.Append(Instruction.Create(OpCodes.Ldarg_0)); mil.Append(Instruction.Create(OpCodes.Brfalse, fail))
    mil.Append(Instruction.Create(OpCodes.Ldarg_0)); mil.Append(Instruction.Create(OpCodes.Stloc, current_var))
    mil.Append(Instruction.Create(OpCodes.Ldc_I4_0)); mil.Append(Instruction.Create(OpCodes.Stloc, count_var))
    mil.Append(Instruction.Create(OpCodes.Ldnull)); mil.Append(Instruction.Create(OpCodes.Stloc, previous_group_var))
    mil.Append(loop)
    mil.Append(Instruction.Create(OpCodes.Ldloc, current_var)); mil.Append(Instruction.Create(OpCodes.Ldfld, group_object))
    mil.Append(Instruction.Create(OpCodes.Dup)); mil.Append(Instruction.Create(OpCodes.Brfalse, no_group))
    mil.Append(Instruction.Create(OpCodes.Ldloc, previous_group_var)); mil.Append(Instruction.Create(OpCodes.Ceq)); mil.Append(Instruction.Create(OpCodes.Brtrue, same_group))
    mil.Append(Instruction.Create(OpCodes.Ldloc, count_var)); mil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); mil.Append(Instruction.Create(OpCodes.Add)); mil.Append(Instruction.Create(OpCodes.Stloc, count_var))
    mil.Append(Instruction.Create(OpCodes.Ldloc, count_var)); mil.Append(Instruction.Create(OpCodes.Ldarg_1)); mil.Append(Instruction.Create(OpCodes.Bgt, fail))
    mil.Append(Instruction.Create(OpCodes.Ldloc, current_var)); mil.Append(Instruction.Create(OpCodes.Ldfld, group_object)); mil.Append(Instruction.Create(OpCodes.Stloc, previous_group_var))
    mil.Append(Instruction.Create(OpCodes.Br, same_group))
    mil.Append(no_group)
    mil.Append(Instruction.Create(OpCodes.Pop))
    mil.Append(same_group)
    mil.Append(Instruction.Create(OpCodes.Ldloc, current_var)); mil.Append(Instruction.Create(OpCodes.Ldfld, path_next)); mil.Append(Instruction.Create(OpCodes.Stloc, current_var))
    mil.Append(Instruction.Create(OpCodes.Ldloc, current_var)); mil.Append(Instruction.Create(OpCodes.Brtrue, loop))
    mil.Append(done); mil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); mil.Append(Instruction.Create(OpCodes.Ret))
    mil.Append(fail); mil.Append(Instruction.Create(OpCodes.Ldc_I4_0)); mil.Append(Instruction.Create(OpCodes.Ret))

    # The line-count guard is a shared correctness fix, independent of optimization.
    from simulation_path_liveness import repair_max_lines
    repair_max_lines(module, path_action, segment_type)

    # Optional timetable-aware operating-hours guard.  This is kept
    # separate from max_lines: it reads every active day's timetable
    # row, finds the nearest departures around the planning time, and
    # rejects only a candidate that falls in a real long gap.
    line_type = next((t for t in module.Types if str(t.Name) == "LineData"), None)
    if line_type is None:
        raise RuntimeError("程序集内未找到 LineData")
    timetable_type = next((t for t in line_type.NestedTypes if str(t.Name) == "TimeTable"), None)
    row_type = next((t for t in line_type.NestedTypes if str(t.Name) == "TimeTableRow"), None)
    if timetable_type is None or row_type is None:
        raise RuntimeError("LineData 的 TimeTable/TimeTableRow 类型不完整")
    line_tables = next((f for f in line_type.Fields if str(f.Name) == "m_timeTables"), None)
    timetable_days = next((f for f in timetable_type.Fields if str(f.Name) == "m_activeDays"), None)
    timetable_rows = next((f for f in timetable_type.Fields if str(f.Name) == "m_rows"), None)
    row_departure = next((f for f in row_type.Fields if str(f.Name) == "m_departure"), None)
    base_type = line_type.BaseType.Resolve() if line_type.BaseType is not None else None
    game_state_field = next((f for f in (base_type.Fields if base_type else []) if str(f.Name) == "m_gameState"), None)
    game_state_type = game_state_field.FieldType.Resolve() if game_state_field is not None else None
    simulation_field = next((f for f in (game_state_type.Fields if game_state_type else []) if str(f.Name) == "m_simulationTime"), None)
    if not all((line_tables, timetable_days, timetable_rows, row_departure,
                game_state_field, simulation_field)):
        raise RuntimeError("LineData 班表或 GameState 时间字段无法唯一定位")

    ticks_ref = None
    day_of_week_ref = None
    def all_types(types):
        for candidate in types:
            yield candidate
            yield from all_types(candidate.NestedTypes)
    for candidate in all_types(module.Types):
        for candidate_method in candidate.Methods:
            if not candidate_method.HasBody:
                continue
            for candidate_ins in candidate_method.Body.Instructions:
                operand_name = getattr(candidate_ins.Operand, "Name", "")
                if str(candidate_ins.OpCode) == "call" and operand_name == "get_Ticks" and ticks_ref is None:
                    ticks_ref = candidate_ins.Operand
                if str(candidate_ins.OpCode) == "call" and operand_name == "get_DayOfWeek" and day_of_week_ref is None:
                    day_of_week_ref = candidate_ins.Operand
    if ticks_ref is None or day_of_week_ref is None:
        raise RuntimeError("无法定位 DateTime.get_Ticks/get_DayOfWeek")

    service_helper = next((m for m in line_type.Methods if str(m.Name) == TRANSIT_SERVICE_HELPER_NAME), None)
    if service_helper is None:
        service_helper = MethodDefinition(TRANSIT_SERVICE_HELPER_NAME, static_private, module.TypeSystem.Boolean)
        line_type.Methods.Add(service_helper)
    else:
        service_helper.Attributes = static_private
        service_helper.ReturnType = module.TypeSystem.Boolean
        service_helper.Parameters.Clear()
        service_helper.Body.Instructions.Clear()
        service_helper.Body.Variables.Clear()
        service_helper.Body.ExceptionHandlers.Clear()
    for pname, ptype in (("line", line_type), ("currentTicks", module.TypeSystem.Int64),
                         ("dayIndex", module.TypeSystem.Int32), ("gapMinutes", module.TypeSystem.Int32),
                         ("bufferMinutes", module.TypeSystem.Int32)):
        service_helper.Parameters.Add(ParameterDefinition(pname, getattr(ParameterAttributes, "None"), ptype))
    service_helper.Body.InitLocals = True
    sil = service_helper.Body.GetILProcessor()
    v_tables = VariableDefinition(line_tables.FieldType)
    v_ti = VariableDefinition(module.TypeSystem.Int32)
    v_rows = VariableDefinition(timetable_rows.FieldType)
    v_ri = VariableDefinition(module.TypeSystem.Int32)
    v_dep = VariableDefinition(module.TypeSystem.Int64)
    v_now = VariableDefinition(module.TypeSystem.Int64)
    v_first = VariableDefinition(module.TypeSystem.Int64)
    v_last = VariableDefinition(module.TypeSystem.Int64)
    v_prev = VariableDefinition(module.TypeSystem.Int64)
    v_next = VariableDefinition(module.TypeSystem.Int64)
    for variable in (v_tables, v_ti, v_rows, v_ri, v_dep, v_now, v_first, v_last, v_prev, v_next):
        service_helper.Body.Variables.Add(variable)
    ret_false = Instruction.Create(OpCodes.Nop)
    have_tables = Instruction.Create(OpCodes.Nop)
    table_loop = Instruction.Create(OpCodes.Nop)
    row_loop = Instruction.Create(OpCodes.Nop)
    row_ready = Instruction.Create(OpCodes.Nop)
    skip_table = Instruction.Create(OpCodes.Nop)
    skip_row = Instruction.Create(OpCodes.Nop)
    dep_positive = Instruction.Create(OpCodes.Nop)
    dep_ready = Instruction.Create(OpCodes.Nop)
    no_first = Instruction.Create(OpCodes.Nop)
    first_done = Instruction.Create(OpCodes.Nop)
    no_last = Instruction.Create(OpCodes.Nop)
    last_done = Instruction.Create(OpCodes.Nop)
    no_prev = Instruction.Create(OpCodes.Nop)
    prev_done = Instruction.Create(OpCodes.Nop)
    no_next = Instruction.Create(OpCodes.Nop)
    next_done = Instruction.Create(OpCodes.Nop)
    after_scan = Instruction.Create(OpCodes.Nop)
    within_start = Instruction.Create(OpCodes.Nop)
    gap_ok = Instruction.Create(OpCodes.Nop)
    day_seconds = Int64(864000000000)
    ticks_per_second = Int64(10000000)
    sil.Append(Instruction.Create(OpCodes.Ldarg_0)); sil.Append(Instruction.Create(OpCodes.Brfalse, ret_false))
    sil.Append(Instruction.Create(OpCodes.Ldarg_1)); sil.Append(Instruction.Create(OpCodes.Ldc_I8, day_seconds)); sil.Append(Instruction.Create(OpCodes.Rem)); sil.Append(Instruction.Create(OpCodes.Stloc, v_now))
    sil.Append(Instruction.Create(OpCodes.Ldc_I8, day_seconds)); sil.Append(Instruction.Create(OpCodes.Stloc, v_first))
    sil.Append(Instruction.Create(OpCodes.Ldc_I8, Int64(-1))); sil.Append(Instruction.Create(OpCodes.Stloc, v_last))
    sil.Append(Instruction.Create(OpCodes.Ldc_I8, Int64(-1))); sil.Append(Instruction.Create(OpCodes.Stloc, v_prev))
    sil.Append(Instruction.Create(OpCodes.Ldc_I8, day_seconds)); sil.Append(Instruction.Create(OpCodes.Stloc, v_next))
    sil.Append(Instruction.Create(OpCodes.Ldarg_0)); sil.Append(Instruction.Create(OpCodes.Ldfld, line_tables)); sil.Append(Instruction.Create(OpCodes.Stloc, v_tables))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_tables)); sil.Append(Instruction.Create(OpCodes.Brtrue, have_tables)); sil.Append(Instruction.Create(OpCodes.Br, ret_false))
    sil.Append(have_tables); sil.Append(Instruction.Create(OpCodes.Ldc_I4_0)); sil.Append(Instruction.Create(OpCodes.Stloc, v_ti)); sil.Append(Instruction.Create(OpCodes.Br, table_loop))
    sil.Append(table_loop)
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_ti)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_tables)); sil.Append(Instruction.Create(OpCodes.Ldlen)); sil.Append(Instruction.Create(OpCodes.Conv_I4)); sil.Append(Instruction.Create(OpCodes.Bge, after_scan))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_tables)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_ti)); sil.Append(Instruction.Create(OpCodes.Ldelem_Ref)); sil.Append(Instruction.Create(OpCodes.Brfalse, skip_table))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_tables)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_ti)); sil.Append(Instruction.Create(OpCodes.Ldelem_Ref)); sil.Append(Instruction.Create(OpCodes.Ldfld, timetable_days))
    sil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); sil.Append(Instruction.Create(OpCodes.Ldarg_2)); sil.Append(Instruction.Create(OpCodes.Shl)); sil.Append(Instruction.Create(OpCodes.And)); sil.Append(Instruction.Create(OpCodes.Brfalse, skip_table))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_tables)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_ti)); sil.Append(Instruction.Create(OpCodes.Ldelem_Ref)); sil.Append(Instruction.Create(OpCodes.Ldfld, timetable_rows)); sil.Append(Instruction.Create(OpCodes.Stloc, v_rows))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_rows)); sil.Append(Instruction.Create(OpCodes.Brfalse, skip_table)); sil.Append(Instruction.Create(OpCodes.Ldc_I4_0)); sil.Append(Instruction.Create(OpCodes.Stloc, v_ri)); sil.Append(Instruction.Create(OpCodes.Br, row_loop))
    sil.Append(row_loop); sil.Append(Instruction.Create(OpCodes.Ldloc, v_ri)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_rows)); sil.Append(Instruction.Create(OpCodes.Ldlen)); sil.Append(Instruction.Create(OpCodes.Conv_I4)); sil.Append(Instruction.Create(OpCodes.Bge, skip_table))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_rows)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_ri)); sil.Append(Instruction.Create(OpCodes.Ldelema, row_type)); sil.Append(Instruction.Create(OpCodes.Ldfld, row_departure)); sil.Append(Instruction.Create(OpCodes.Ldc_I8, day_seconds)); sil.Append(Instruction.Create(OpCodes.Rem)); sil.Append(Instruction.Create(OpCodes.Stloc, v_dep))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Ldc_I8, Int64(0))); sil.Append(Instruction.Create(OpCodes.Bge, dep_positive)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Ldc_I8, day_seconds)); sil.Append(Instruction.Create(OpCodes.Add)); sil.Append(Instruction.Create(OpCodes.Stloc, v_dep)); sil.Append(dep_positive)
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_first)); sil.Append(Instruction.Create(OpCodes.Bge, first_done)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Stloc, v_first)); sil.Append(first_done)
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_last)); sil.Append(Instruction.Create(OpCodes.Ble, last_done)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Stloc, v_last)); sil.Append(last_done)
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_now)); sil.Append(Instruction.Create(OpCodes.Bgt, no_prev)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_prev)); sil.Append(Instruction.Create(OpCodes.Ble, no_prev)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Stloc, v_prev)); sil.Append(no_prev)
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_now)); sil.Append(Instruction.Create(OpCodes.Ble, no_next)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_next)); sil.Append(Instruction.Create(OpCodes.Bge, no_next)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_dep)); sil.Append(Instruction.Create(OpCodes.Stloc, v_next)); sil.Append(no_next)
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_ri)); sil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); sil.Append(Instruction.Create(OpCodes.Add)); sil.Append(Instruction.Create(OpCodes.Stloc, v_ri)); sil.Append(Instruction.Create(OpCodes.Br, row_loop))
    sil.Append(skip_table); sil.Append(Instruction.Create(OpCodes.Ldloc, v_ti)); sil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); sil.Append(Instruction.Create(OpCodes.Add)); sil.Append(Instruction.Create(OpCodes.Stloc, v_ti)); sil.Append(Instruction.Create(OpCodes.Br, table_loop))
    sil.Append(after_scan); sil.Append(Instruction.Create(OpCodes.Ldloc, v_last)); sil.Append(Instruction.Create(OpCodes.Ldc_I8, Int64(0))); sil.Append(Instruction.Create(OpCodes.Blt, ret_false))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_now)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_first)); sil.Append(Instruction.Create(OpCodes.Ldarg, service_helper.Parameters[4])); sil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(60))); sil.Append(Instruction.Create(OpCodes.Mul)); sil.Append(Instruction.Create(OpCodes.Ldc_I8, ticks_per_second)); sil.Append(Instruction.Create(OpCodes.Mul)); sil.Append(Instruction.Create(OpCodes.Conv_I8)); sil.Append(Instruction.Create(OpCodes.Sub)); sil.Append(Instruction.Create(OpCodes.Blt, ret_false))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_now)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_last)); sil.Append(Instruction.Create(OpCodes.Bge, ret_false))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_prev)); sil.Append(Instruction.Create(OpCodes.Ldc_I8, Int64(0))); sil.Append(Instruction.Create(OpCodes.Blt, gap_ok))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_next)); sil.Append(Instruction.Create(OpCodes.Ldc_I8, day_seconds)); sil.Append(Instruction.Create(OpCodes.Bge, gap_ok))
    sil.Append(Instruction.Create(OpCodes.Ldloc, v_next)); sil.Append(Instruction.Create(OpCodes.Ldloc, v_prev)); sil.Append(Instruction.Create(OpCodes.Sub)); sil.Append(Instruction.Create(OpCodes.Ldarg_3)); sil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(60))); sil.Append(Instruction.Create(OpCodes.Mul)); sil.Append(Instruction.Create(OpCodes.Ldc_I8, ticks_per_second)); sil.Append(Instruction.Create(OpCodes.Mul)); sil.Append(Instruction.Create(OpCodes.Conv_I8)); sil.Append(Instruction.Create(OpCodes.Ble, gap_ok)); sil.Append(Instruction.Create(OpCodes.Br, ret_false))
    sil.Append(gap_ok); sil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); sil.Append(Instruction.Create(OpCodes.Ret)); sil.Append(ret_false); sil.Append(Instruction.Create(OpCodes.Ldc_I4_0)); sil.Append(Instruction.Create(OpCodes.Ret))

    service_candidate = next((m for m in path_action.Methods if str(m.Name) == TRANSIT_CANDIDATE_HELPER_NAME), None)
    if service_candidate is None:
        service_candidate = MethodDefinition(TRANSIT_CANDIDATE_HELPER_NAME, static_private, module.TypeSystem.Boolean)
        path_action.Methods.Add(service_candidate)
    else:
        service_candidate.Attributes = static_private; service_candidate.ReturnType = module.TypeSystem.Boolean
        service_candidate.Parameters.Clear(); service_candidate.Body.Instructions.Clear(); service_candidate.Body.Variables.Clear(); service_candidate.Body.ExceptionHandlers.Clear()
    transport_type = next((t for t in all_types(module.Types) if str(t.Name) == "TransportPathSegment"), None)
    transport_line = next((f for f in transport_type.Fields if str(f.Name) == "m_line"), None) if transport_type else None
    if transport_type is None or transport_line is None:
        raise RuntimeError("TransportPathSegment.m_line 无法定位")
    for pname, ptype in (("candidate", segment_type), ("enabled", module.TypeSystem.Int32),
                         ("gapMinutes", module.TypeSystem.Int32), ("bufferMinutes", module.TypeSystem.Int32)):
        service_candidate.Parameters.Add(ParameterDefinition(pname, getattr(ParameterAttributes, "None"), ptype))
    service_candidate.Body.InitLocals = True
    cil = service_candidate.Body.GetILProcessor()
    cv = VariableDefinition(segment_type); tv = VariableDefinition(transport_type); lv = VariableDefinition(line_type)
    service_candidate.Body.Variables.Add(cv); service_candidate.Body.Variables.Add(tv); service_candidate.Body.Variables.Add(lv)
    c_loop = Instruction.Create(OpCodes.Nop); c_skip = Instruction.Create(OpCodes.Nop); c_done = Instruction.Create(OpCodes.Nop); c_false = Instruction.Create(OpCodes.Nop)
    cil.Append(Instruction.Create(OpCodes.Ldarg_0)); cil.Append(Instruction.Create(OpCodes.Stloc, cv)); cil.Append(c_loop)
    cil.Append(Instruction.Create(OpCodes.Ldloc, cv)); cil.Append(Instruction.Create(OpCodes.Brfalse, c_done))
    cil.Append(Instruction.Create(OpCodes.Ldloc, cv)); cil.Append(Instruction.Create(OpCodes.Isinst, transport_type)); cil.Append(Instruction.Create(OpCodes.Stloc, tv)); cil.Append(Instruction.Create(OpCodes.Ldloc, tv)); cil.Append(Instruction.Create(OpCodes.Brfalse, c_skip))
    cil.Append(Instruction.Create(OpCodes.Ldloc, tv)); cil.Append(Instruction.Create(OpCodes.Ldfld, transport_line)); cil.Append(Instruction.Create(OpCodes.Stloc, lv)); cil.Append(Instruction.Create(OpCodes.Ldloc, lv)); cil.Append(Instruction.Create(OpCodes.Brfalse, c_skip))
    cil.Append(Instruction.Create(OpCodes.Ldarg_1)); cil.Append(Instruction.Create(OpCodes.Brfalse, c_skip))
    cil.Append(Instruction.Create(OpCodes.Ldloc, lv))
    cil.Append(Instruction.Create(OpCodes.Ldloc, lv)); cil.Append(Instruction.Create(OpCodes.Ldfld, game_state_field)); cil.Append(Instruction.Create(OpCodes.Ldflda, simulation_field)); cil.Append(Instruction.Create(OpCodes.Call, ticks_ref))
    cil.Append(Instruction.Create(OpCodes.Ldloc, lv)); cil.Append(Instruction.Create(OpCodes.Ldfld, game_state_field)); cil.Append(Instruction.Create(OpCodes.Ldflda, simulation_field)); cil.Append(Instruction.Create(OpCodes.Call, day_of_week_ref)); cil.Append(Instruction.Create(OpCodes.Conv_I4)); cil.Append(Instruction.Create(OpCodes.Ldc_I4_6)); cil.Append(Instruction.Create(OpCodes.Add)); cil.Append(Instruction.Create(OpCodes.Ldc_I4_7)); cil.Append(Instruction.Create(OpCodes.Rem))
    cil.Append(Instruction.Create(OpCodes.Ldarg_2)); cil.Append(Instruction.Create(OpCodes.Ldarg_3)); cil.Append(Instruction.Create(OpCodes.Call, module.ImportReference(service_helper))); cil.Append(Instruction.Create(OpCodes.Brfalse, c_false))
    cil.Append(c_skip); cil.Append(Instruction.Create(OpCodes.Ldloc, cv)); cil.Append(Instruction.Create(OpCodes.Ldfld, path_next)); cil.Append(Instruction.Create(OpCodes.Stloc, cv)); cil.Append(Instruction.Create(OpCodes.Br, c_loop))
    cil.Append(c_done); cil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); cil.Append(Instruction.Create(OpCodes.Ret)); cil.Append(c_false); cil.Append(Instruction.Create(OpCodes.Ldc_I4_0)); cil.Append(Instruction.Create(OpCodes.Ret))

    execute = next((m for m in path_action.Methods if str(m.Name) == "Execute" and m.HasBody), None)
    if execute is None:
        raise RuntimeError("PathFindAction.Execute 无法读取")
    max_ref = module.ImportReference(max_helper)
    service_ref = module.ImportReference(service_candidate)
    stores = []
    following = list(execute.Body.Instructions)
    for idx, ins in enumerate(following):
        if str(ins.OpCode) not in ("stloc", "stloc.s") or str(ins.Operand) != "V_9":
            continue
        if idx + 1 >= len(following):
            continue
        branch = following[idx + 1]
        target = getattr(branch.Operand, "Offset", None)
        target_ins = branch.Operand if target is not None else None
        if (str(branch.OpCode) in ("br", "br.s") and target_ins is not None
                and str(target_ins.OpCode) in ("ldloc", "ldloc.s")
                and str(target_ins.Operand) == "V_9"):
            stores.append(ins)
    if len(stores) != 1:
        raise RuntimeError(f"未能唯一定位 PathFindAction 最优候选写入点，匹配数={len(stores)}")
    store = stores[0]
    idx = following.index(store)
    existing_calls = [ins for ins in following if str(ins.OpCode) == "call" and getattr(ins.Operand, "Name", "") == MAX_LINES_HELPER_NAME]
    existing_service_calls = [ins for ins in following if str(ins.OpCode) == "call" and getattr(ins.Operand, "Name", "") in (TRANSIT_CANDIDATE_HELPER_NAME, TRANSIT_CANDIDATE_HELPER_NAME + "Segment")]
    prior = following[idx - 1] if idx else None
    if prior is None or str(prior.OpCode) not in ("ldloc", "ldloc.s") or str(prior.Operand) != "V_10":
        raise RuntimeError("PathFindAction 候选局部变量结构不符")
    skip = following[idx + 1].Operand
    if skip is None:
        raise RuntimeError("PathFindAction 候选跳转目标为空")
    ilp = execute.Body.GetILProcessor()
    if not existing_calls:
        # Put the guard before the original candidate load.  If the
        # candidate is rejected, the branch skips the load/store as
        # well, keeping the evaluation stack empty at the loop target.
        ilp.InsertBefore(prior, Instruction.Create(OpCodes.Ldloc, prior.Operand))
        ilp.InsertBefore(prior, Instruction.Create(OpCodes.Ldc_I4, Int32(max_lines)))
        ilp.InsertBefore(prior, Instruction.Create(OpCodes.Call, max_ref))
        # Reject this candidate and return to the candidate-queue
        # loop, whose existing branch target is the following
        # ``ldloc.1`` instruction.
        ilp.InsertBefore(prior, Instruction.Create(OpCodes.Brfalse, skip))
    else:
        # Existing guarded copies have the literal immediately before
        # the helper call; update it without adding another branch.
        call = existing_calls[0]
        current = call.Previous
        if current is None or str(current.OpCode) not in ("ldc.i4", "ldc.i4.s"):
            raise RuntimeError("已有 max_lines 补丁的参数结构不符")
        current.OpCode = OpCodes.Ldc_I4
        current.Operand = Int32(max_lines)
    # The service helper has an explicit enable flag so a disabled
    # option leaves the same native helper in place without changing
    # path behavior.  It is inserted at the same candidate gate.
    if not existing_service_calls:
        ilp.InsertBefore(prior, Instruction.Create(OpCodes.Ldloc, prior.Operand))
        ilp.InsertBefore(prior, Instruction.Create(OpCodes.Ldc_I4, Int32(1 if transit_service_enabled else 0)))
        ilp.InsertBefore(prior, Instruction.Create(OpCodes.Ldc_I4, Int32(transit_service_gap_minutes)))
        ilp.InsertBefore(prior, Instruction.Create(OpCodes.Ldc_I4, Int32(transit_first_departure_buffer_minutes)))
        ilp.InsertBefore(prior, Instruction.Create(OpCodes.Call, service_ref))
        ilp.InsertBefore(prior, Instruction.Create(OpCodes.Brfalse, skip))
    else:
        call = existing_service_calls[0]
        prev = call.Previous
        if prev is None or str(prev.OpCode) not in ("ldc.i4", "ldc.i4.s"):
            raise RuntimeError("已有公交运营时间补丁的参数结构不符")
        prev.Operand = Int32(transit_first_departure_buffer_minutes)
        gap_ins = prev.Previous
        enabled_ins = gap_ins.Previous if gap_ins is not None else None
        if (gap_ins is None or enabled_ins is None
                or str(gap_ins.OpCode) not in ("ldc.i4", "ldc.i4.s")
                or str(enabled_ins.OpCode) not in ("ldc.i4", "ldc.i4.s")):
            raise RuntimeError("已有公交运营时间补丁的参数顺序不符")
        gap_ins.Operand = Int32(transit_service_gap_minutes)
        enabled_ins.Operand = Int32(1 if transit_service_enabled else 0)
    from transit_patch import revise_transit
    revise_transit(module, TRANSIT_SERVICE_HELPER_NAME,
                   TRANSIT_CANDIDATE_HELPER_NAME, MAX_LINES_HELPER_NAME)
    # The owner was verified before the first native edit above.
    from arrival_patch import _install_arrival_margin, _upgrade_retired_stage_peer
    _install_arrival_margin(module, transit_service_enabled, transit_service_gap_minutes,
                           transit_first_departure_buffer_minutes, max_lines, refresh=False)
    owner=module.GetType('CIM2ArrivalMargin')
    if any(str(m.Name)=='RoutingCandidatePercent' for m in owner.Methods):
        configure_candidate_percent(module,saved_range)
    _upgrade_retired_stage_peer(module)
