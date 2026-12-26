"""Version guarded assembly editor, mechanically extracted from the Tk entry."""
from __future__ import annotations

import gc
import json
import math
import os
import struct
from pathlib import Path
from model_settings import *
from file_storage import sha256, _commit_assembly_pair, drop_retired_schedule_setting
from transit_budget import (configure_search_strength, validate_search_strength,
                            configure_candidate_percent, validate_candidate_percent, CANDIDATE_PERCENT_DEFAULT)

def patch_i32(data: bytearray, offset: int, value: int) -> None:
    data[offset:offset + 4] = struct.pack("<i", int(value))


class AssemblyEditor:
    """Version-guarded editor for the v1.6.3 IL constants.

    The exact method/operand map is generated from dnfile at runtime.  This
    module intentionally refuses to patch an unknown assembly hash.
    """

    # Per-editor modules allow both signed installers in the same UI process.
    # Direct users of this editor keep the walking runtime by default.
    import arrival_patch as arrival
    import stage_transit_patch as stage
    import multiplayer_sync_patch as multiplayer
    import transit_install as transit
    import autosave_editor as autosave
    walking = True

    def _write_candidate_percent(self, module, percent):
        return configure_candidate_percent(module, percent)

    def _write_transit_runtime(self, module, maximum, enabled, gap, buffer, strength, percent):
        # A direct edit can encounter the outer simulation or loading layer.
        # Its reversible backups reference methods that the installer replaces.
        # EditorService has already removed these layers on its private copy.
        restore = None
        if self.walking:
            from simulation_optimization import (OWNERS, WALK_ONLY, remove,
                                                 install, install_walk_preparation)
            if any(module.GetType(name) is not None for name in OWNERS):
                restore = install_walk_preparation if module.GetType(WALK_ONLY) is not None else install
                if not remove(module):
                    raise RuntimeError('无法验证已安装的模拟组件。')
        self.transit.install_transit_guards(module, maximum, enabled, gap, buffer)
        configure_search_strength(module, strength)
        result = self._write_candidate_percent(module, percent)
        if restore is not None and not restore(module):
            raise RuntimeError('无法恢复已安装的模拟组件。')
        return result

    def close(self) -> None:
        """Release the parser before a file operation completes."""
        parser = getattr(self, 'pe', None)
        self.pe = None
        if parser is not None:
            parser.close()
        gc.collect()

    def __init__(self, path: Path):
        self.path = path
        self.data = bytearray(path.read_bytes())
        self.original_sha256 = sha256(path)
        try:
            import dnfile
            from dncil.cil.body.reader import read_method_body_from_bytes
        except ImportError as exc:
            raise RuntimeError("修改程序集需要 dnfile 和 dncil：py -m pip install dnfile dncil") from exc
        self.dnfile = dnfile
        self.read_method_body = read_method_body_from_bytes
        self.pe = dnfile.dnPE(data=bytes(self.data))
        self._field_tokens: dict[str, int] = {}
        self._method_tokens: dict[tuple[str, str], int] = {}
        self._build_maps()
        sidecar = path.with_suffix(path.suffix + ".cim2mod.json")
        sidecar_trusted = False
        sidecar_meta = {}
        if sidecar.exists():
            try:
                sidecar_meta = json.loads(sidecar.read_text(encoding="utf-8"))
                sidecar_trusted = (sidecar_meta.get("base_sha256") == EXPECTED_ASSEMBLY_SHA256
                                   and sidecar_meta.get("modified_sha256") == self.original_sha256)
            except (OSError, ValueError) as exc:
                self.pe = None
                raise ValueError("程序集旁存在无法验证的 sidecar，拒绝修改") from exc
            if not sidecar_trusted:
                self.pe = None
                raise ValueError("程序集旁存在与当前 DLL 不匹配的 sidecar，拒绝修改")
        drop_retired_schedule_setting(sidecar_meta)
        self.sidecar_meta = sidecar_meta
        if self.original_sha256 == EXPECTED_ASSEMBLY_SHA256:
            self.trust_kind = "original"
        elif sidecar_trusted and self._trusted_schedule_sidecar(sidecar_meta):
            self.trust_kind = "sidecar"
        else:
            self.pe = None
            raise ValueError("程序集必须是未经旧 delay 补丁的 v1.6.3 原始文件或本程序生成的可信副本。\nSHA-256: " + self.original_sha256)

    def _trusted_schedule_sidecar(self, meta: dict) -> bool:
        schedule = meta.get("plan_schedule") or {}
        # v1 emitted an invalid `stfld` stack order and must never be reused.
        # Corrected v2/v3 schedule copies can be upgraded to v4; v4 stores all
        # six activity controls in a single explicit map.
        if schedule.get("legacy_delay") or (schedule.get("enabled") and schedule.get("patch_version") not in (2, 3, 4, 5, 6, 7, 8, 9, 10, 11, PLAN_PATCH_VERSION)):
            return False
        if schedule.get("enabled"):
            values = schedule.get("activity_probabilities")
            if values is not None and (set(values) != set(ACTIVITY_PROBABILITY_DEFAULTS)
                                        or any(not isinstance(v, int) or not 0 <= v <= 10 for v in values.values())):
                return False
            try:
                multiplier = int(schedule.get("transit_time_multiplier", TRANSIT_TIME_MULTIPLIER_DEFAULT))
                max_lines = int(schedule.get("max_lines", 0))
                service_gap = int(schedule.get("transit_service_gap_minutes", TRANSIT_SERVICE_GAP_DEFAULT))
                service_buffer = int(schedule.get("transit_first_departure_buffer_minutes", TRANSIT_FIRST_DEPARTURE_BUFFER_DEFAULT))
            except (TypeError, ValueError):
                return False
            if (not 0 <= multiplier <= 1000 or not 0 <= max_lines <= 100
                    or not 1 <= service_gap <= 1440
                    or not 0 <= service_buffer <= 1440):
                return False
        chain_model = schedule.get("plan_chain_model")
        if schedule.get("patch_version") in (7, 8, 9, 10, 11, PLAN_PATCH_VERSION) and chain_model is None:
            return False
        if chain_model is not None:
            try:
                if (schedule.get("patch_version") not in (7, 8, 9, 10, 11, PLAN_PATCH_VERSION)
                        or chain_model.get("schema_version") != 1
                        or chain_model.get("probability_unit") != "basis_points"
                        or not isinstance(chain_model.get("enabled"), bool)):
                    return False
                validate_chain_probabilities(chain_model.get("day_types") or {})
            except (AttributeError, TypeError, ValueError):
                return False
        for typedef in self.pe.net.mdtables.TypeDef:
            if str(typedef.TypeName) == "CitizenData":
                names = {str(mr.row.Name) for mr in typedef.MethodList}
                return "CIM2_AdjustPlanDelay" not in names
        return False

    def _build_maps(self):
        for t in self.pe.net.mdtables.TypeDef:
            name = str(t.TypeName)
            for fr in t.FieldList:
                self._field_tokens[str(fr.row.Name)] = 0x04000000 + fr.row_index
            for mr in t.MethodList:
                self._method_tokens[(name, str(mr.row.Name))] = 0x06000000 + mr.row_index

    def _method(self, typename: str, method_name: str):
        token = self._method_tokens[(typename, method_name)]
        row = None
        for typedef in self.pe.net.mdtables.TypeDef:
            if str(typedef.TypeName) != typename:
                continue
            for method_ref in typedef.MethodList:
                if method_ref.row_index == (token & 0x00FFFFFF):
                    row = method_ref.row
                    break
        if row is None:
            raise RuntimeError(f"未找到方法 {typename}.{method_name}")
        return token, row

    def citizen_defaults(self) -> dict[str, list[int]]:
        """Return the verified v1.6.3 defaults without executing Unity."""
        return {
            "TimeImportance": [5, 7, 3, 10, 2, 1],
            "MoneyImportance": [5, 3, 10, 1, 4, 2],
            "QualityImportance": [3, 6, 2, 10, 7, 9],
            "CarProbability": [40, 50, 20, 60, 30, 10],
        }

    def citizen_values(self) -> dict[str, list[int]]:
        offsets = self._weight_blob_offsets()
        values = {}
        for name, offset in offsets.items():
            values[name] = [struct.unpack_from("<i", self.data, offset + i * 4)[0]
                            for i in range(len(GROUPS))]
        return values

    def schedule_settings(self) -> dict:
        """Return persisted schedule settings, filling legacy v2/v3 gaps."""
        schedule = dict(self.sidecar_meta.get("plan_schedule") or {})
        # A trusted older sidecar may omit transit fields which are already
        # installed. Missing keys inherit the source DLL, not fresh defaults.
        from transit_install import TRANSIT_SERVICE_KEYS, installed_transit_settings
        native_keys = {*TRANSIT_SERVICE_KEYS, 'max_lines', 'transit_search_strength', 'transit_time_multiplier'}
        if self.trust_kind == 'sidecar' and native_keys.difference(schedule):
            from autosave_editor import _read_runtime
            for key, value in _read_runtime(self, installed_transit_settings).items():
                schedule.setdefault(key, value)
            if 'transit_time_multiplier' not in schedule:
                schedule['transit_time_multiplier'] = self.transit_time_multiplier()
        result = {"enabled": bool(schedule.get("enabled")), **PLAN_DEFAULTS,
                  "transit_time_multiplier": TRANSIT_TIME_MULTIPLIER_DEFAULT,
                  "max_lines": 0,
                  "transit_service_enabled": False,
                  "transit_service_gap_minutes": TRANSIT_SERVICE_GAP_DEFAULT,
                  "transit_first_departure_buffer_minutes": TRANSIT_FIRST_DEPARTURE_BUFFER_DEFAULT}
        result.update({key: schedule[key] for key in PLAN_DEFAULTS if key in schedule})
        # Migrate v5's non-comparable percentage controls for display only.
        for old_key, new_key in (("morning_concentration_percent", "morning_dispersion_minutes"),
                                 ("evening_concentration_percent", "evening_dispersion_minutes")):
            if new_key not in schedule and old_key in schedule:
                width = max(1, round(32 * int(schedule[old_key]) / 100))
                result[new_key] = max(1, round(width ** 3 / (3 * math.sqrt(3) * 60)))
        if "leisure_dispersion_minutes" not in schedule and "leisure_concentration_percent" in schedule:
            first = max(1, round(128 * int(schedule["leisure_concentration_percent"]) / 100))
            second = max(1, round(256 * int(schedule["leisure_concentration_percent"]) / 100))
            result["leisure_dispersion_minutes"] = max(1, round(first * second / (3 * 60)))
        probabilities = dict(ACTIVITY_PROBABILITY_DEFAULTS)
        probabilities.update(schedule.get("activity_probabilities") or {})
        # v2/v3 called this one-off experiment a workday probability.  Read it
        # for display, but never write it back as a special field in v4.
        if "workday_plan_probability" in schedule and "activity_probabilities" not in schedule:
            probabilities["weekday_work"] = int(schedule["workday_plan_probability"])
        result["activity_probabilities"] = probabilities
        result["transit_time_multiplier"] = int(schedule.get(
            "transit_time_multiplier", TRANSIT_TIME_MULTIPLIER_DEFAULT))
        result["max_lines"] = int(schedule.get("max_lines", 0))
        result["max_lines_enabled"] = bool(schedule.get("max_lines_enabled", bool(result["max_lines"])))
        result["transit_service_enabled"] = bool(schedule.get("transit_service_enabled", False))
        result["transit_service_gap_minutes"] = int(schedule.get("transit_service_gap_minutes", TRANSIT_SERVICE_GAP_DEFAULT))
        result["transit_first_departure_buffer_minutes"] = int(schedule.get("transit_first_departure_buffer_minutes", TRANSIT_FIRST_DEPARTURE_BUFFER_DEFAULT))
        if not 1 <= result["transit_service_gap_minutes"] <= 1440:
            raise ValueError("sidecar 中的公交运营空档阈值无效")
        if not 0 <= result["transit_first_departure_buffer_minutes"] <= 1440:
            raise ValueError("sidecar 中的首班缓冲无效")
        result["transit_search_strength"] = validate_search_strength(schedule.get("transit_search_strength", 256))
        result['transit_candidate_percent'] = self.transit_candidate_percent()
        model = schedule.get("plan_chain_model") or {}
        result["chain_mode"] = "template" if model.get("enabled") else "original"
        try:
            result["chain_probabilities"] = validate_chain_probabilities(model.get("day_types") or {})
        except (TypeError, ValueError):
            result["chain_probabilities"] = validate_chain_probabilities(CHAIN_RECOMMENDED_BP)
        return result

    def transit_candidate_percent(self) -> int:
        key=('CIM2ArrivalMargin','RoutingCandidatePercent')
        if key not in self._method_tokens:
            return 20 if ('CIM2ArrivalMargin','RoutingOptimizationEnabled') in self._method_tokens else CANDIDATE_PERCENT_DEFAULT
        _,row=self._method(*key)
        ins=self.read_method_body(self.pe.get_data(row.Rva,128)).instructions
        if len(ins)!=2 or ins[1].mnemonic!='ret':raise RuntimeError('随机候选范围 getter 结构无效')
        code=ins[0].mnemonic
        if code in ('ldc.i4','ldc.i4.s'):value=int(ins[0].operand)
        elif code in tuple('ldc.i4.'+str(i) for i in range(9)):value=int(code[-1])
        else:raise RuntimeError('随机候选范围常量无效')
        return validate_candidate_percent(value)

    def _weight_blob_offsets(self) -> dict[str, int]:
        names = {"TimeImportance": "$$field-6", "MoneyImportance": "$$field-7",
                 "QualityImportance": "$$field-8", "CarProbability": "$$field-9"}
        by_name = {str(fr.Field.row.Name): fr.Rva for fr in self.pe.net.mdtables.FieldRva}
        if all(v in by_name for v in names.values()):
            return {k: self.pe.get_offset_from_rva(by_name[v]) for k, v in names.items()}
        indices = {"TimeImportance": 5259, "MoneyImportance": 5260,
                   "QualityImportance": 5261, "CarProbability": 5262}
        by_index = {fr.Field.row_index: fr.Rva for fr in self.pe.net.mdtables.FieldRva}
        if not all(v in by_index for v in indices.values()):
            raise RuntimeError("未能定位 CitizenData 静态权重 blob")
        return {k: self.pe.get_offset_from_rva(by_index[v]) for k, v in indices.items()}

    def patch_citizen_weights(self, values: dict[str, list[int]]) -> None:
        """Write citizen weights into the verified v1.6.3 FieldRva data blobs."""
        for key, expected in self.citizen_defaults().items():
            got = values.get(key)
            if got is None or len(got) != len(GROUPS):
                raise ValueError(f"{key} 必须包含 {len(GROUPS)} 个群体值")
            if any(not isinstance(v, int) or v < 0 or v > 100 for v in got):
                raise ValueError(f"{key} 存在超出 0..100 的值")
        # FieldRva entries are stable in the verified v1.6.3 build.  The
        # cctor's four ldtoken operands map in this order to the arrays below.
        for name, offset in self._weight_blob_offsets().items():
            for i, value in enumerate(values[name]):
                self.data[offset + i * 4:offset + i * 4 + 4] = struct.pack("<i", value)

    def _native_tick_idle_instructions(self):
        """Map verified native offsets past explicitly marked injected blocks."""
        _, row = self._method("CitizenData", "TickIdle")
        body = self.read_method_body(self.pe.get_data(row.Rva, 200000))
        result, removed, skipping, end_pop = {}, 0, False, False
        for ins in body.instructions:
            marker = None
            if ins.mnemonic == "ldstr":
                token = int(getattr(ins.operand, "value", ins.operand))
                marker = self.pe.net.user_strings.get(token & 0xFFFFFF).value
            if marker == "CIM2_ASYNC_BEGIN":
                if skipping:
                    raise RuntimeError("嵌套异步标记无效")
                skipping = True
            if skipping:
                removed += ins.size
                if end_pop:
                    if ins.mnemonic != "pop":
                        raise RuntimeError("异步标记未正确结束")
                    skipping, end_pop = False, False
                elif marker == "CIM2_ASYNC_END":
                    end_pop = True
                continue
            result[int(ins.offset) - removed] = ins
        if skipping:
            raise RuntimeError("异步标记未闭合")
        return row, result

    def patch_group_penalty(self, value: int) -> None:
        if not 0 <= value <= 10_000_000:
            raise ValueError("换乘惩罚必须在 0..10000000 之间")
        # Only +0x021A constructs the public-transport PathFindAction.  Older
        # releases accidentally patched the car/walk constructor arguments
        # and the unrelated transport fixed overhead as well; restore those
        # operands while upgrading a trusted older output.
        row, instructions = self._native_tick_idle_instructions()
        matches = []
        repair_offsets = (*NON_TRANSIT_GROUP_PENALTY_IL_OFFSETS,
                          TRANSIT_FIXED_OVERHEAD_IL_OFFSET)
        for il_offset in (*GROUP_PENALTY_IL_OFFSETS, *repair_offsets):
            ins = instructions.get(il_offset)
            if ins is None or ins.mnemonic != "ldc.i4":
                raise RuntimeError(f"未能定位换乘参数相关指令：IL+0x{il_offset:04X}")
            matches.append((int(ins.offset) + 1,
                            value if il_offset in GROUP_PENALTY_IL_OFFSETS else 102400))
        # dncil method offsets are relative to the method body RVA.  The
        # compact-header case used by this assembly starts at RVA+1.
        for match, replacement in matches:
            file_offset = self.pe.get_offset_from_rva(row.Rva) + match
            patch_i32(self.data, file_offset, replacement)

    def transit_time_multiplier(self) -> int:
        """Read the uniquely-contextualized public-transport time multiplier."""
        _, row = self._method("CitizenData", "TickIdle")
        body = self.read_method_body(self.pe.get_data(row.Rva, 200000))
        items = list(body.instructions)
        matches = []
        for index in range(len(items) - 4):
            current = items[index]
            name = str(current.opcode)
            try:
                value = int(current.operand) if current.operand is not None else None
            except (TypeError, ValueError):
                value = None
            if value is None and name.startswith("ldc.i4."):
                suffix = name.rsplit(".", 1)[-1]
                if suffix == "m1":
                    value = -1
                elif suffix.isdigit():
                    value = int(suffix)
            if value is None:
                continue
            before = str(items[index - 1].opcode) if index else ""
            after = items[index + 1:index + 4]
            if (before in ("ldloc", "ldloc.s", "ldloc.0", "ldloc.1", "ldloc.2", "ldloc.3")
                    and len(after) == 3 and str(after[0].opcode) == "conv.i8"
                    and str(after[1].opcode) == "mul"
                    and str(after[2].opcode) in ("stloc", "stloc.s")):
                matches.append(value)
        if len(matches) != 1:
            raise RuntimeError(f"未能唯一读取公交方案时间乘数，匹配数={len(matches)}")
        return matches[0]

    @staticmethod
    def _patch_tickidle_transit_multiplier(assembly, value: int) -> None:
        """Patch only the length-to-time multiplier in CitizenData.TickIdle.

        The surrounding IL is stable in v1.6.3: ``ldloc; integer; conv.i8;
        mul; stloc``.  Requiring the complete pattern prevents accidental
        edits to unrelated integer literals and supports repeated saves.
        """
        from Mono.Cecil.Cil import OpCodes
        from System import Int32
        citizen = next((t for t in assembly.MainModule.Types
                        if str(t.Name) == "CitizenData"), None)
        tick = next((m for m in citizen.Methods
                     if str(m.Name) == "TickIdle" and m.HasBody), None) if citizen else None
        if tick is None:
            raise RuntimeError("程序集内未找到 CitizenData.TickIdle")
        instructions = list(tick.Body.Instructions)

        def literal(ins):
            name = str(ins.OpCode)
            if name == "ldc.i4.m1":
                return -1
            if name.startswith("ldc.i4.") and name.rsplit(".", 1)[-1].isdigit():
                return int(name.rsplit(".", 1)[-1])
            try:
                return int(ins.Operand) if ins.Operand is not None else None
            except (TypeError, ValueError):
                return None

        matches = []
        for index in range(len(instructions) - 4):
            current = instructions[index]
            if literal(current) is None:
                continue
            before = instructions[index - 1] if index else None
            after = instructions[index + 1:index + 4]
            if (before is not None and str(before.OpCode) in ("ldloc", "ldloc.s", "ldloc.0", "ldloc.1", "ldloc.2", "ldloc.3")
                    and len(after) == 3 and str(after[0].OpCode) == "conv.i8"
                    and str(after[1].OpCode) == "mul"
                    and str(after[2].OpCode) in ("stloc", "stloc.s")):
                matches.append(current)
        if len(matches) != 1:
            raise RuntimeError(f"未能唯一定位公交方案时间乘数，匹配数={len(matches)}")
        matches[0].OpCode = OpCodes.Ldc_I4
        matches[0].Operand = Int32(int(value))

    def patch_transit_time_multiplier(self, value: int) -> None:
        """Patch TickIdle's transit time multiplier in the in-memory DLL."""
        if not 0 <= int(value) <= 1000:
            raise ValueError("公交方案比较乘数必须在 0..1000 之间")
        try:
            import clr
            cecil_path = RESOURCE_ROOT / "data" / "Mono.Cecil" / "lib" / "net40" / "Mono.Cecil.dll"
            clr.AddReference(str(cecil_path))
            from Mono.Cecil import AssemblyDefinition
            from Mono.Cecil.Cil import WriterParameters
        except Exception as exc:
            raise RuntimeError("无法加载 Mono.Cecil，未写入程序集") from exc
        source_path = self.path.with_name(self.path.name + ".cim2mod.source.tmp")
        temp_path = self.path.with_name(self.path.name + ".cim2mod.tmp")
        assembly = None
        try:
            self.pe = None
            gc.collect()
            source_path.write_bytes(self.data)
            assembly = AssemblyDefinition.ReadAssembly(str(source_path))
            self._patch_tickidle_transit_multiplier(assembly, int(value))
            if temp_path.exists():
                temp_path.unlink()
            assembly.Write(str(temp_path), WriterParameters())
            self.data = bytearray(temp_path.read_bytes())
        finally:
            if assembly is not None:
                try:
                    assembly.Dispose()
                except Exception:
                    pass
            source_path.unlink(missing_ok=True)
            temp_path.unlink(missing_ok=True)

    def patch_transit_options(self, transit_time_multiplier=TRANSIT_TIME_MULTIPLIER_DEFAULT,
                              max_lines=0, transit_service_enabled=False,
                              transit_service_gap_minutes=TRANSIT_SERVICE_GAP_DEFAULT,
                              transit_first_departure_buffer_minutes=TRANSIT_FIRST_DEPARTURE_BUFFER_DEFAULT,
                              transit_search_strength=256, transit_candidate_percent=None):
        """Write native transit controls while preserving existing daily-plan code/settings."""
        values = [int(v) for v in (transit_time_multiplier, max_lines, transit_service_gap_minutes,
                                  transit_first_departure_buffer_minutes)]
        transit_search_strength = validate_search_strength(transit_search_strength)
        if transit_candidate_percent is not None:transit_candidate_percent=validate_candidate_percent(transit_candidate_percent)
        multiplier, maximum, gap, buffer = values
        if not (0 <= multiplier <= 1000 and 0 <= maximum <= 100 and 1 <= gap <= 1440 and 0 <= buffer <= 1440):
            raise ValueError("公交补丁参数超出允许范围")
        import clr
        clr.AddReference(str(RESOURCE_ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from Mono.Cecil import AssemblyDefinition
        source = self.path.with_name(self.path.name + '.cim2mod.source.tmp')
        target = self.path.with_name(self.path.name + '.cim2mod.tmp')
        assembly = None
        try:
            self.pe = None
            gc.collect()
            source.write_bytes(self.data)
            assembly = AssemblyDefinition.ReadAssembly(str(source))
            self._patch_tickidle_transit_multiplier(assembly, multiplier)
            transit_candidate_percent = self._write_transit_runtime(
                assembly.MainModule, maximum, bool(transit_service_enabled), gap, buffer,
                transit_search_strength, transit_candidate_percent)
            assembly.Write(str(target))
        finally:
            if assembly is not None: assembly.Dispose()
            source.unlink(missing_ok=True)
        os.replace(target, self.path)
        schedule = dict(self.sidecar_meta.get('plan_schedule') or {})
        schedule.setdefault('enabled', False)
        # Preserve the original daily-plan schema version; transit has its own
        # version when installed independently on an older daily-plan patch.
        schedule.update(transit_patch_version=PLAN_PATCH_VERSION,
                        transit_time_multiplier=multiplier, max_lines=maximum,
                        max_lines_enabled=bool(maximum), transit_service_enabled=bool(transit_service_enabled),
                        transit_service_gap_minutes=gap, transit_first_departure_buffer_minutes=buffer,
                        transit_search_strength=transit_search_strength,transit_candidate_percent=transit_candidate_percent)
        sidecar = self.path.with_suffix(self.path.suffix + '.cim2mod.json')
        temporary = sidecar.with_name(sidecar.name + '.tmp')
        temporary.write_text(json.dumps(dict(self.sidecar_meta, base_sha256=EXPECTED_ASSEMBLY_SHA256,
                                        modified_sha256=sha256(self.path), plan_schedule=schedule),
                                       ensure_ascii=False, indent=2), encoding='utf-8')
        os.replace(temporary, sidecar)

    def patch_daily_plan_schedule(self, morning_minutes: int = PLAN_DEFAULTS["morning_minutes"],
                                  evening_minutes: int = PLAN_DEFAULTS["evening_minutes"],
                                  new_citizen_cutoff_minutes: int = PLAN_DEFAULTS["new_citizen_cutoff_minutes"],
                                  pregen_end_minutes: int = PLAN_DEFAULTS["pregen_end_minutes"],
                                  activity_probabilities: dict[str, int] | None = None,
                                  leisure_minutes: int = PLAN_DEFAULTS["leisure_minutes"],
                                  morning_dispersion_minutes: int = PLAN_DEFAULTS["morning_dispersion_minutes"],
                                  leisure_dispersion_minutes: int = PLAN_DEFAULTS["leisure_dispersion_minutes"],
                                  evening_dispersion_minutes: int = PLAN_DEFAULTS["evening_dispersion_minutes"],
                                  transit_time_multiplier: int = TRANSIT_TIME_MULTIPLIER_DEFAULT,
                                  max_lines: int = 0,
                                  transit_service_enabled: bool = False,
                                  transit_service_gap_minutes: int = TRANSIT_SERVICE_GAP_DEFAULT,
                                  transit_first_departure_buffer_minutes: int = TRANSIT_FIRST_DEPARTURE_BUFFER_DEFAULT,
                                  chain_mode: str = "original",
                                  chain_probabilities: dict | None = None,
                                  transit_search_strength: int = 256, transit_candidate_percent: int | None = None) -> None:
        """Add or update the pre-generation and optional template-chain helpers."""
        for name, value in (("morning_minutes", morning_minutes),
                            ("leisure_minutes", leisure_minutes),
                            ("evening_minutes", evening_minutes),
                            ("new_citizen_cutoff_minutes", new_citizen_cutoff_minutes),
                            ("pregen_end_minutes", pregen_end_minutes)):
            if not 0 <= int(value) < 24 * 60:
                raise ValueError(f"{name} 必须在 00:00..23:59")
        if pregen_end_minutes > new_citizen_cutoff_minutes:
            raise ValueError("预生成结束时间不能晚于新居民截止时间")
        dispersions = {
            "morning_dispersion_minutes": int(morning_dispersion_minutes),
            "leisure_dispersion_minutes": int(leisure_dispersion_minutes),
            "evening_dispersion_minutes": int(evening_dispersion_minutes),
        }
        if any(not 1 <= value <= 1000 for value in dispersions.values()):
            raise ValueError("计划时间离散度必须在 1..1000 分钟之间")
        transit_time_multiplier = int(transit_time_multiplier)
        if not 0 <= transit_time_multiplier <= 1000:
            raise ValueError("公交方案比较乘数必须在 0..1000 之间")
        max_lines = int(max_lines)
        if not 0 <= max_lines <= 100:
            raise ValueError("公交搜索线路上限必须在 0..100 之间；0 表示不限")
        transit_search_strength = validate_search_strength(transit_search_strength)
        if transit_candidate_percent is not None:transit_candidate_percent=validate_candidate_percent(transit_candidate_percent)
        transit_service_gap_minutes = int(transit_service_gap_minutes)
        transit_first_departure_buffer_minutes = int(transit_first_departure_buffer_minutes)
        if not 1 <= transit_service_gap_minutes <= 1440:
            raise ValueError("公交运营空档阈值必须在 1..1440 分钟之间")
        if not 0 <= transit_first_departure_buffer_minutes <= 1440:
            raise ValueError("首班前缓冲必须在 0..1440 分钟之间")
        probs = dict(ACTIVITY_PROBABILITY_DEFAULTS)
        if activity_probabilities:
            probs.update({str(k): int(v) for k, v in activity_probabilities.items()})
        if set(probs) != set(ACTIVITY_PROBABILITY_DEFAULTS) or any(not 0 <= v <= 10 for v in probs.values()):
            raise ValueError("活动概率阈值必须完整且在 0..10 之间")
        if chain_mode not in ("original", "template"):
            raise ValueError("活动链模式必须是 original 或 template")
        chain_probs = validate_chain_probabilities(chain_probabilities or CHAIN_RECOMMENDED_BP)
        try:
            import clr
            cecil_path = RESOURCE_ROOT / "data" / "Mono.Cecil" / "lib" / "net40" / "Mono.Cecil.dll"
            clr.AddReference(str(cecil_path))
            from Mono.Cecil import (ByReferenceType, MethodAttributes, ParameterDefinition,
                                    ParameterAttributes, MethodDefinition)
            from Mono.Cecil.Cil import Instruction, OpCodes, VariableDefinition
            from System import Int32, Int64
        except Exception as exc:
            raise RuntimeError("无法加载 Mono.Cecil，未写入程序集") from exc

        existing_plan = False
        existing_plan_version = None
        for typedef in self.pe.net.mdtables.TypeDef:
            if str(typedef.TypeName) == "CitizenData":
                names = {str(mr.row.Name) for mr in typedef.MethodList}
                existing_plan = PREPARE_HELPER_NAME in names
                if existing_plan:
                    existing_plan_version = (self.sidecar_meta.get("plan_schedule") or {}).get("patch_version")
                if "CIM2_AdjustPlanDelay" in names:
                    raise ValueError("程序集包含日计划补丁或旧 delay helper，拒绝重复修改")
        if existing_plan and existing_plan_version not in (2, 3, 4, 5, 6, 7, 8, 9, 10, 11, PLAN_PATCH_VERSION):
            raise ValueError("程序集包含未知版本的日计划补丁，拒绝修改")
        assembly = None
        # Earlier versions discarded in-memory weight/penalty edits here by
        # re-reading the untouched file from disk.  Cecil must consume the
        # current editor buffer, while the target itself remains untouched
        # until the final atomic replacement succeeds.
        source_path = self.path.with_name(self.path.name + ".cim2mod.source.tmp")
        temp_path = self.path.with_name(self.path.name + ".cim2mod.tmp")
        try:
            self.pe = None
            gc.collect()
            from Mono.Cecil import AssemblyDefinition
            source_path.write_bytes(self.data)
            assembly = AssemblyDefinition.ReadAssembly(str(source_path))
            module = assembly.MainModule
            citizen = next((t for t in module.Types if str(t.Name) == "CitizenData"), None)
            if citizen is None:
                raise RuntimeError("程序集内未找到 CitizenData")
            tick = next((m for m in citizen.Methods if str(m.Name) == "TickInit"), None)
            if tick is None or not tick.HasBody:
                raise RuntimeError("CitizenData.TickInit 无法读取")

            def as_int(ins):
                try:
                    if ins.Operand is not None:
                        return int(ins.Operand)
                except (TypeError, ValueError):
                    pass
                name = str(ins.OpCode)
                if name.startswith("ldc.i4."):
                    suffix = name.rsplit(".", 1)[-1]
                    if suffix == "m1":
                        return -1
                    if suffix.isdigit():
                        return int(suffix)
                return None

            def is_random(ins):
                return str(ins.OpCode) in ("call", "callvirt") and getattr(ins.Operand, "Name", "") == "Random"

            items = list(tick.Body.Instructions)
            def patch_literal(ins, value):
                # Always use the wide form.  This handles original short
                # opcodes such as ldc.i4.2 as well as values 0..10 without
                # changing the semantic stack shape.
                ins.OpCode = OpCodes.Ldc_I4
                ins.Operand = Int32(int(value))

            # Patch the transport time multiplier in the same Cecil write so
            # weight edits, schedule edits and this setting remain atomic.
            self._patch_tickidle_transit_multiplier(assembly, transit_time_multiplier)

            def random_comparisons(branches):
                found = []
                for i, call in enumerate(items):
                    if not is_random(call) or i + 2 >= len(items):
                        continue
                    branch = str(items[i + 2].OpCode)
                    if branch not in branches:
                        continue
                    literal = items[i + 1]
                    if as_int(literal) is not None:
                        found.append((literal, branch))
                return found

            # The surrounding Random call and branch opcode are the stable
            # identity of each rule; instruction order is not used.
            clt = random_comparisons({"clt"})
            if len(clt) != 2:
                raise RuntimeError("未能唯一定位工作日/周末工作活动概率阈值")
            # Native order is the weekend branch (<2) followed by the
            # weekday branch (<9).  Values may already be customized, so do
            # not identify these instructions by their old literal.
            patch_literal(clt[0][0], probs["weekend_work"])
            patch_literal(clt[1][0], probs["weekday_work"])

            bge = random_comparisons({"bge", "bge.s"})
            if len(bge) != 3:
                raise RuntimeError("未能唯一定位三个休闲活动概率阈值")
            # Native order is leisure branch 1/2/3 (originally 9/7/5).
            for (literal, _), key in zip(bge, ("leisure_branch_1", "leisure_branch_2", "leisure_branch_3")):
                patch_literal(literal, probs[key])

            # This is a branch selector (Random(3) returns 0..2), not a
            # probability comparison.  Keep it configurable but explain the
            # distinction in the UI.
            selector = []
            for i, call in enumerate(items):
                if (is_random(call) and i > 0 and "UInt32" in str(call.Operand)
                        and i + 3 < len(items)
                        and str(items[i + 1].OpCode) in ("stloc", "stloc.s")
                        and str(items[i + 2].OpCode) in ("ldloc", "ldloc.s")
                        and str(items[i + 3].OpCode) == "brtrue"):
                    selector.append(items[i - 1])
            if len(selector) != 1:
                raise RuntimeError("未能唯一定位第二类休闲分支选择器")
            patch_literal(selector[0], int(probs["second_leisure_roll"]) + 1)

            def anchor_patterns(random_count, require_negative_lower):
                """Find anchor + jitter calls without relying on old values."""
                found = []
                for i, anchor in enumerate(items):
                    if as_int(anchor) is None or as_int(anchor) < 1000:
                        continue
                    calls = []
                    for j in range(i + 1, min(i + 32, len(items))):
                        if is_random(items[j]) and "Int32,System.Int32" in str(items[j].Operand):
                            if j < 2:
                                continue
                            low, high = items[j - 2], items[j - 1]
                            if as_int(low) is None or as_int(high) is None:
                                continue
                            calls.append((low, high))
                        if str(items[j].OpCode) in ("stloc", "stloc.s"):
                            if (j > i and str(items[j - 1].OpCode) == "sub"
                                    and len(calls) == random_count
                                    and (not require_negative_lower or all(as_int(low) < 0 for low, _ in calls))):
                                found.append((anchor, calls))
                            break
                return found

            # Work and down anchors both use three symmetric Random(-32,32)
            # calls. Leisure uses two wider symmetric calls around 12:00.
            # The other two-call 00:30 branch starts at zero and is excluded.
            cubic = anchor_patterns(3, require_negative_lower=True)
            leisure = anchor_patterns(2, require_negative_lower=True)
            if len(cubic) != 2 or len(leisure) != 1:
                raise RuntimeError("未能唯一定位工作、休闲、下班的时间锚点与随机扰动")

            def cubic_width_from_dispersion(minutes):
                # SD(seconds) = width^3 / (3*sqrt(3)); invert for a target SD
                # expressed in minutes while retaining the native triple
                # product formula.
                return max(1, round((max(1, minutes) * 60 * 3 * math.sqrt(3)) ** (1 / 3)))

            def leisure_width_from_dispersion(minutes):
                # Keep the native 1:2 width ratio (-128..128, -256..256).
                product = max(1, minutes) * 60 * 3
                return max(1, round(math.sqrt(product / 2)))

            def patch_symmetric_jitter(calls, width):
                for low, high in calls:
                    patch_literal(low, -width); patch_literal(high, width)

            patch_literal(cubic[0][0], morning_minutes * 60)
            patch_symmetric_jitter(cubic[0][1], cubic_width_from_dispersion(dispersions["morning_dispersion_minutes"]))
            patch_literal(leisure[0][0], leisure_minutes * 60)
            # Native leisure jitter is Random(-128,128) * Random(-256,256).
            leisure_widths = (128, 256)
            for (low, high), native_width in zip(leisure[0][1], leisure_widths):
                base = leisure_width_from_dispersion(dispersions["leisure_dispersion_minutes"])
                width = base if native_width == 128 else base * 2
                patch_literal(low, -width); patch_literal(high, width)
            patch_literal(cubic[1][0], evening_minutes * 60)
            patch_symmetric_jitter(cubic[1][1], cubic_width_from_dispersion(dispersions["evening_dispersion_minutes"]))

            fields = {str(f.Name): f for f in citizen.Fields}
            gs = fields.get("m_gameState")
            timer = fields.get("m_timer")
            plan = fields.get("m_dailyPlan")
            cid = fields.get("m_citizenID")
            home = fields.get("m_home")
            workplace = fields.get("m_workPlace")
            social_group = fields.get("m_socialGroup")
            if not all((gs, timer, plan, cid, home, workplace, social_group)):
                raise RuntimeError("CitizenData 缺少日计划补丁所需字段")
            # The four-argument constructor is used for newly created
            # residents.  Mark only these objects with a high, serializable
            # timer value.  Existing residents keep their ordinary timer and
            # therefore cannot be suppressed by the 09:00 cutoff.
            new_ctor = next((m for m in citizen.Methods
                             if str(m.Name) == ".ctor" and len(m.Parameters) == 4 and m.HasBody), None)
            if new_ctor is None:
                raise RuntimeError("CitizenData 新居民构造函数未找到")
            ctor_timer_writes = [ins for ins in new_ctor.Body.Instructions
                                 if str(ins.OpCode) == "stfld" and getattr(ins.Operand, "Name", "") == "m_timer"]
            if len(ctor_timer_writes) != 1:
                raise RuntimeError("无法唯一定位新居民 m_timer 初始化")
            ctor_timer_write = ctor_timer_writes[0]
            ctor_index = list(new_ctor.Body.Instructions).index(ctor_timer_write)
            ctor_previous = list(new_ctor.Body.Instructions)[ctor_index - 1]
            if as_int(ctor_previous) not in (0, PLAN_SENTINEL_FLOOR):
                raise RuntimeError("新居民 m_timer 初始值结构不符")
            ctor_previous.OpCode = OpCodes.Ldc_I4
            ctor_previous.Operand = Int32(PLAN_SENTINEL_FLOOR)
            gs_type = gs.FieldType.Resolve()
            sim = next((f for f in gs_type.Fields if str(f.Name) == "m_simulationTime"), None)
            frame_span = next((f for f in gs_type.Fields if str(f.Name) == "m_frameTimeSpan"), None)
            if sim is None or frame_span is None:
                raise RuntimeError("GameState 的模拟时间字段未找到")
            ticks_ref = next((ins.Operand for ins in items
                              if str(ins.OpCode) == "call" and getattr(ins.Operand, "Name", "") == "get_Ticks"), None)
            if ticks_ref is None:
                raise RuntimeError("DateTime.get_Ticks 未找到")

            random_u32 = next((ins.Operand for ins in items if is_random(ins)
                               and "UInt64&,System.UInt32" in str(ins.Operand)), None)
            random_i32 = next((ins.Operand for ins in items if is_random(ins)
                               and "UInt64&,System.Int32,System.Int32" in str(ins.Operand)), None)
            math_max = next((ins.Operand for ins in items if str(ins.OpCode) == "call"
                             and getattr(ins.Operand, "Name", "") == "Max"
                             and "System.Int32,System.Int32" in str(ins.Operand)), None)
            if not all((random_u32, random_i32, math_max)):
                raise RuntimeError("日计划所需的 Random/Mathf.Max 引用未找到")

            def reset_method(name, attributes, return_type, parameters):
                method = next((m for m in citizen.Methods if str(m.Name) == name), None)
                if method is None:
                    method = MethodDefinition(name, attributes, return_type)
                    citizen.Methods.Add(method)
                else:
                    method.Attributes = attributes
                    method.ReturnType = return_type
                    method.Parameters.Clear()
                    method.Body.Instructions.Clear()
                    method.Body.Variables.Clear()
                    method.Body.ExceptionHandlers.Clear()
                for parameter_name, parameter_type in parameters:
                    method.Parameters.Add(ParameterDefinition(
                        parameter_name, getattr(ParameterAttributes, "None"), parameter_type))
                method.Body.InitLocals = True
                return method

            static_private = MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig
            instance_private = MethodAttributes.Private | MethodAttributes.HideBySig
            helper = reset_method(PREPARE_HELPER_NAME, static_private, module.TypeSystem.Int32,
                                  (("timer", module.TypeSystem.Int32),
                                   ("plan", module.TypeSystem.Int32),
                                   ("ticks", module.TypeSystem.Int64),
                                   ("citizenId", module.TypeSystem.Int32)))
            body = helper.Body
            second = VariableDefinition(module.TypeSystem.Int32); slot = VariableDefinition(module.TypeSystem.Int32)
            pending = VariableDefinition(module.TypeSystem.Int32)
            body.Variables.Add(second); body.Variables.Add(slot); body.Variables.Add(pending)
            il = body.GetILProcessor()
            pregen = Instruction.Create(OpCodes.Nop); normal = Instruction.Create(OpCodes.Nop)
            keep = Instruction.Create(OpCodes.Nop); force = Instruction.Create(OpCodes.Nop)
            pending_new = Instruction.Create(OpCodes.Nop)
            normal_wait = Instruction.Create(OpCodes.Nop)
            # Non-empty plans are never touched.  A high timer is a marker
            # written only by the new-resident constructor above.
            il.Append(Instruction.Create(OpCodes.Ldarg_1)); il.Append(Instruction.Create(OpCodes.Brtrue, keep))
            il.Append(Instruction.Create(OpCodes.Ldarg_0)); il.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(PLAN_SENTINEL_FLOOR))); il.Append(Instruction.Create(OpCodes.Bge, pending_new))
            il.Append(normal); il.Append(Instruction.Create(OpCodes.Ldc_I4_0)); il.Append(Instruction.Create(OpCodes.Stloc, pending))
            il.Append(Instruction.Create(OpCodes.Ldarg_2)); il.Append(Instruction.Create(OpCodes.Ldc_I8, Int64(864000000000))); il.Append(Instruction.Create(OpCodes.Rem))
            il.Append(Instruction.Create(OpCodes.Ldc_I8, Int64(10000000))); il.Append(Instruction.Create(OpCodes.Div)); il.Append(Instruction.Create(OpCodes.Conv_I4)); il.Append(Instruction.Create(OpCodes.Stloc, second))
            il.Append(Instruction.Create(OpCodes.Ldloc, second)); il.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(pregen_end_minutes * 60))); il.Append(Instruction.Create(OpCodes.Blt, pregen))
            il.Append(Instruction.Create(OpCodes.Br, keep))
            il.Append(pending_new); il.Append(Instruction.Create(OpCodes.Ldc_I4_1)); il.Append(Instruction.Create(OpCodes.Stloc, pending))
            il.Append(Instruction.Create(OpCodes.Ldarg_2)); il.Append(Instruction.Create(OpCodes.Ldc_I8, Int64(864000000000))); il.Append(Instruction.Create(OpCodes.Rem))
            il.Append(Instruction.Create(OpCodes.Ldc_I8, Int64(10000000))); il.Append(Instruction.Create(OpCodes.Div)); il.Append(Instruction.Create(OpCodes.Conv_I4)); il.Append(Instruction.Create(OpCodes.Stloc, second))
            il.Append(Instruction.Create(OpCodes.Ldloc, second)); il.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(pregen_end_minutes * 60))); il.Append(Instruction.Create(OpCodes.Blt, pregen))
            il.Append(Instruction.Create(OpCodes.Ldloc, second)); il.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(new_citizen_cutoff_minutes * 60))); il.Append(Instruction.Create(OpCodes.Blt, force))
            il.Append(Instruction.Create(OpCodes.Br, keep))
            il.Append(pregen); il.Append(Instruction.Create(OpCodes.Ldloc, second)); il.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(pregen_end_minutes * 60))); il.Append(Instruction.Create(OpCodes.Bge, keep))
            il.Append(Instruction.Create(OpCodes.Ldarg_3)); il.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(1103515245))); il.Append(Instruction.Create(OpCodes.Mul))
            il.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(12345))); il.Append(Instruction.Create(OpCodes.Add)); il.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(0x7fffffff))); il.Append(Instruction.Create(OpCodes.And))
            il.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(pregen_end_minutes * 60))); il.Append(Instruction.Create(OpCodes.Rem)); il.Append(Instruction.Create(OpCodes.Stloc, slot))
            il.Append(Instruction.Create(OpCodes.Ldloc, second)); il.Append(Instruction.Create(OpCodes.Ldloc, slot)); il.Append(Instruction.Create(OpCodes.Bge, force))
            il.Append(Instruction.Create(OpCodes.Ldloc, pending)); il.Append(Instruction.Create(OpCodes.Brfalse, normal_wait))
            # Keep the serialized marker until the resident's slot is reached.
            il.Append(Instruction.Create(OpCodes.Ldarg_0)); il.Append(Instruction.Create(OpCodes.Ret))
            il.Append(normal_wait)
            il.Append(Instruction.Create(OpCodes.Ldarg_0)); il.Append(Instruction.Create(OpCodes.Ldloc, slot)); il.Append(Instruction.Create(OpCodes.Ldloc, second)); il.Append(Instruction.Create(OpCodes.Sub)); il.Append(Instruction.Create(OpCodes.Bge, keep))
            il.Append(Instruction.Create(OpCodes.Ldloc, slot)); il.Append(Instruction.Create(OpCodes.Ldloc, second)); il.Append(Instruction.Create(OpCodes.Sub)); il.Append(Instruction.Create(OpCodes.Ret))
            il.Append(force); il.Append(Instruction.Create(OpCodes.Ldc_I4_0)); il.Append(Instruction.Create(OpCodes.Ret))
            il.Append(keep); il.Append(Instruction.Create(OpCodes.Ldarg_0)); il.Append(Instruction.Create(OpCodes.Ret))

            selector_method = reset_method(
                CHAIN_SELECTOR_HELPER_NAME, static_private, module.TypeSystem.Int32,
                (("socialGroup", module.TypeSystem.Int32), ("day", module.TypeSystem.Int32),
                 ("roll", module.TypeSystem.Int32), ("hasWork", module.TypeSystem.Boolean)))
            selector_body = selector_method.Body
            day_type = VariableDefinition(module.TypeSystem.Int32)
            row_key = VariableDefinition(module.TypeSystem.Int32)
            selection_roll = VariableDefinition(module.TypeSystem.Int32)
            selector_body.Variables.Add(day_type); selector_body.Variables.Add(row_key)
            selector_body.Variables.Add(selection_roll)
            sil = selector_body.GetILProcessor()
            check_friday = Instruction.Create(OpCodes.Nop)
            check_saturday = Instruction.Create(OpCodes.Nop)
            day_ready = Instruction.Create(OpCodes.Nop)
            sil.Append(Instruction.Create(OpCodes.Ldc_I4_3)); sil.Append(Instruction.Create(OpCodes.Stloc, day_type))
            sil.Append(Instruction.Create(OpCodes.Ldarg_1)); sil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); sil.Append(Instruction.Create(OpCodes.Blt, check_friday))
            sil.Append(Instruction.Create(OpCodes.Ldarg_1)); sil.Append(Instruction.Create(OpCodes.Ldc_I4_4)); sil.Append(Instruction.Create(OpCodes.Bgt, check_friday))
            sil.Append(Instruction.Create(OpCodes.Ldc_I4_0)); sil.Append(Instruction.Create(OpCodes.Stloc, day_type)); sil.Append(Instruction.Create(OpCodes.Br, day_ready))
            sil.Append(check_friday)
            sil.Append(Instruction.Create(OpCodes.Ldarg_1)); sil.Append(Instruction.Create(OpCodes.Ldc_I4_5)); sil.Append(Instruction.Create(OpCodes.Bne_Un, check_saturday))
            sil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); sil.Append(Instruction.Create(OpCodes.Stloc, day_type)); sil.Append(Instruction.Create(OpCodes.Br, day_ready))
            sil.Append(check_saturday)
            sil.Append(Instruction.Create(OpCodes.Ldarg_1)); sil.Append(Instruction.Create(OpCodes.Ldc_I4_6)); sil.Append(Instruction.Create(OpCodes.Bne_Un, day_ready))
            sil.Append(Instruction.Create(OpCodes.Ldc_I4_2)); sil.Append(Instruction.Create(OpCodes.Stloc, day_type))
            sil.Append(day_ready)
            sil.Append(Instruction.Create(OpCodes.Ldloc, day_type)); sil.Append(Instruction.Create(OpCodes.Ldc_I4_6)); sil.Append(Instruction.Create(OpCodes.Mul))
            sil.Append(Instruction.Create(OpCodes.Ldarg_0)); sil.Append(Instruction.Create(OpCodes.Add)); sil.Append(Instruction.Create(OpCodes.Stloc, row_key))

            def emit_id_selection(processor, source_local, names, row):
                cumulative = 0
                for template_name in names:
                    cumulative += row[template_name]
                    next_choice = Instruction.Create(OpCodes.Nop)
                    processor.Append(Instruction.Create(OpCodes.Ldloc, source_local))
                    processor.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(cumulative)))
                    processor.Append(Instruction.Create(OpCodes.Bge, next_choice))
                    processor.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(CHAIN_TEMPLATE_IDS[template_name])))
                    processor.Append(Instruction.Create(OpCodes.Ret))
                    processor.Append(next_choice)
                processor.Append(Instruction.Create(OpCodes.Ldc_I4_0)); processor.Append(Instruction.Create(OpCodes.Ret))

            for day_index, day_name in enumerate(CHAIN_DAY_TYPES):
                for group_index, group in enumerate(GROUPS):
                    next_row = Instruction.Create(OpCodes.Nop)
                    sil.Append(Instruction.Create(OpCodes.Ldloc, row_key))
                    sil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(day_index * len(GROUPS) + group_index)))
                    sil.Append(Instruction.Create(OpCodes.Bne_Un, next_row))
                    row = chain_probs[day_name][group]
                    nonwork_names = tuple(list(CHAIN_TEMPLATES)[:4])
                    nonwork_total = sum(row[name] for name in nonwork_names)
                    all_selection = Instruction.Create(OpCodes.Nop)
                    sil.Append(Instruction.Create(OpCodes.Ldarg_3)); sil.Append(Instruction.Create(OpCodes.Brtrue, all_selection))
                    if nonwork_total:
                        sil.Append(Instruction.Create(OpCodes.Ldarg_2)); sil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(nonwork_total)))
                        sil.Append(Instruction.Create(OpCodes.Mul)); sil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(10000)))
                        sil.Append(Instruction.Create(OpCodes.Div)); sil.Append(Instruction.Create(OpCodes.Stloc, selection_roll))
                        emit_id_selection(sil, selection_roll, nonwork_names, row)
                    else:
                        sil.Append(Instruction.Create(OpCodes.Ldc_I4_0)); sil.Append(Instruction.Create(OpCodes.Ret))
                    sil.Append(all_selection)
                    sil.Append(Instruction.Create(OpCodes.Ldarg_2)); sil.Append(Instruction.Create(OpCodes.Stloc, selection_roll))
                    emit_id_selection(sil, selection_roll, tuple(CHAIN_TEMPLATES), row)
                    sil.Append(next_row)
            sil.Append(Instruction.Create(OpCodes.Ldc_I4_0)); sil.Append(Instruction.Create(OpCodes.Ret))

            pack_method = reset_method(
                CHAIN_PACK_HELPER_NAME, static_private, module.TypeSystem.UInt32,
                (("templateId", module.TypeSystem.Int32), ("nextDay", module.TypeSystem.Int32)))
            pil = pack_method.Body.GetILProcessor()
            for template_name, template_codes in CHAIN_TEMPLATES.items():
                next_template = Instruction.Create(OpCodes.Nop)
                template_id = CHAIN_TEMPLATE_IDS[template_name]
                base = pack_daily_plan(template_id, 0)
                next_day_shift = (len(template_codes) + 1) * 3
                pil.Append(Instruction.Create(OpCodes.Ldarg_0)); pil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(template_id)))
                pil.Append(Instruction.Create(OpCodes.Bne_Un, next_template))
                pil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(base)))
                pil.Append(Instruction.Create(OpCodes.Ldarg_1)); pil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(next_day_shift)))
                pil.Append(Instruction.Create(OpCodes.Shl)); pil.Append(Instruction.Create(OpCodes.Or)); pil.Append(Instruction.Create(OpCodes.Ret))
                pil.Append(next_template)
            pil.Append(Instruction.Create(OpCodes.Ldc_I4_0)); pil.Append(Instruction.Create(OpCodes.Ret))

            builder_method = reset_method(
                CHAIN_BUILDER_HELPER_NAME, instance_private, module.TypeSystem.Boolean,
                (("randomState", ByReferenceType(module.TypeSystem.UInt64)),
                 ("effectiveDay", module.TypeSystem.Int32), ("currentSeconds", module.TypeSystem.Int32),
                 ("futureDay", module.TypeSystem.Boolean)))
            builder_body = builder_method.Body
            roll_local = VariableDefinition(module.TypeSystem.Int32)
            template_local = VariableDefinition(module.TypeSystem.Int32)
            delay_local = VariableDefinition(module.TypeSystem.Int32)
            has_work_local = VariableDefinition(module.TypeSystem.Boolean)
            for local in (roll_local, template_local, delay_local, has_work_local):
                builder_body.Variables.Add(local)
            bil = builder_body.GetILProcessor()
            false_result = Instruction.Create(OpCodes.Ldc_I4_0)
            no_trip = Instruction.Create(OpCodes.Nop)
            work_timer = Instruction.Create(OpCodes.Nop)
            leisure_timer = Instruction.Create(OpCodes.Nop)
            timer_ready = Instruction.Create(OpCodes.Nop)
            regular_day_ready = Instruction.Create(OpCodes.Nop)
            no_trip_day_ready = Instruction.Create(OpCodes.Nop)
            bil.Append(Instruction.Create(OpCodes.Ldc_I4_1 if chain_mode == "template" else OpCodes.Ldc_I4_0))
            bil.Append(Instruction.Create(OpCodes.Brfalse, false_result))
            bil.Append(Instruction.Create(OpCodes.Ldarg_0)); bil.Append(Instruction.Create(OpCodes.Ldfld, home)); bil.Append(Instruction.Create(OpCodes.Brfalse, false_result))
            bil.Append(Instruction.Create(OpCodes.Ldarg, builder_method.Parameters[0])); bil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(10000)))
            bil.Append(Instruction.Create(OpCodes.Call, module.ImportReference(random_u32))); bil.Append(Instruction.Create(OpCodes.Stloc, roll_local))
            bil.Append(Instruction.Create(OpCodes.Ldarg_0)); bil.Append(Instruction.Create(OpCodes.Ldfld, workplace)); bil.Append(Instruction.Create(OpCodes.Ldnull))
            bil.Append(Instruction.Create(OpCodes.Cgt_Un)); bil.Append(Instruction.Create(OpCodes.Stloc, has_work_local))
            bil.Append(Instruction.Create(OpCodes.Ldarg_0)); bil.Append(Instruction.Create(OpCodes.Ldfld, social_group)); bil.Append(Instruction.Create(OpCodes.Conv_I4))
            bil.Append(Instruction.Create(OpCodes.Ldarg, builder_method.Parameters[1])); bil.Append(Instruction.Create(OpCodes.Ldloc, roll_local))
            bil.Append(Instruction.Create(OpCodes.Ldloc, has_work_local)); bil.Append(Instruction.Create(OpCodes.Call, module.ImportReference(selector_method)))
            bil.Append(Instruction.Create(OpCodes.Stloc, template_local))
            bil.Append(Instruction.Create(OpCodes.Ldarg_0)); bil.Append(Instruction.Create(OpCodes.Ldloc, template_local))
            bil.Append(Instruction.Create(OpCodes.Ldarg, builder_method.Parameters[1])); bil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); bil.Append(Instruction.Create(OpCodes.Add))
            bil.Append(Instruction.Create(OpCodes.Ldc_I4_7)); bil.Append(Instruction.Create(OpCodes.Rem))
            bil.Append(Instruction.Create(OpCodes.Call, module.ImportReference(pack_method))); bil.Append(Instruction.Create(OpCodes.Stfld, plan))
            bil.Append(Instruction.Create(OpCodes.Ldloc, template_local)); bil.Append(Instruction.Create(OpCodes.Brfalse, no_trip))
            bil.Append(Instruction.Create(OpCodes.Ldloc, template_local)); bil.Append(Instruction.Create(OpCodes.Ldc_I4_4)); bil.Append(Instruction.Create(OpCodes.Bge, work_timer))
            bil.Append(Instruction.Create(OpCodes.Br, leisure_timer))

            morning_width = cubic_width_from_dispersion(dispersions["morning_dispersion_minutes"])
            leisure_width = leisure_width_from_dispersion(dispersions["leisure_dispersion_minutes"])

            def append_random_call(processor, low, high):
                processor.Append(Instruction.Create(OpCodes.Ldarg, builder_method.Parameters[0]))
                processor.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(low)))
                processor.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(high)))
                processor.Append(Instruction.Create(OpCodes.Call, module.ImportReference(random_i32)))

            bil.Append(work_timer)
            bil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(morning_minutes * 60)))
            append_random_call(bil, -morning_width, morning_width); append_random_call(bil, -morning_width, morning_width)
            bil.Append(Instruction.Create(OpCodes.Mul)); append_random_call(bil, -morning_width, morning_width)
            bil.Append(Instruction.Create(OpCodes.Mul)); bil.Append(Instruction.Create(OpCodes.Add))
            bil.Append(Instruction.Create(OpCodes.Ldarg, builder_method.Parameters[2])); bil.Append(Instruction.Create(OpCodes.Sub)); bil.Append(Instruction.Create(OpCodes.Stloc, delay_local))
            bil.Append(Instruction.Create(OpCodes.Br, regular_day_ready))

            bil.Append(leisure_timer)
            bil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(leisure_minutes * 60)))
            append_random_call(bil, -leisure_width, leisure_width); append_random_call(bil, -leisure_width * 2, leisure_width * 2)
            bil.Append(Instruction.Create(OpCodes.Mul)); bil.Append(Instruction.Create(OpCodes.Add))
            bil.Append(Instruction.Create(OpCodes.Ldarg, builder_method.Parameters[2])); bil.Append(Instruction.Create(OpCodes.Sub)); bil.Append(Instruction.Create(OpCodes.Stloc, delay_local))
            bil.Append(regular_day_ready)
            bil.Append(Instruction.Create(OpCodes.Ldarg, builder_method.Parameters[3])); bil.Append(Instruction.Create(OpCodes.Brfalse, timer_ready))
            bil.Append(Instruction.Create(OpCodes.Ldloc, delay_local)); bil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(86400)))
            bil.Append(Instruction.Create(OpCodes.Add)); bil.Append(Instruction.Create(OpCodes.Stloc, delay_local)); bil.Append(Instruction.Create(OpCodes.Br, timer_ready))

            bil.Append(no_trip)
            bil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(1800)))
            append_random_call(bil, 0, 128); append_random_call(bil, 0, 128)
            bil.Append(Instruction.Create(OpCodes.Mul)); bil.Append(Instruction.Create(OpCodes.Add))
            bil.Append(Instruction.Create(OpCodes.Ldarg, builder_method.Parameters[2])); bil.Append(Instruction.Create(OpCodes.Sub))
            bil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(86400))); bil.Append(Instruction.Create(OpCodes.Add)); bil.Append(Instruction.Create(OpCodes.Stloc, delay_local))
            bil.Append(Instruction.Create(OpCodes.Ldarg, builder_method.Parameters[3])); bil.Append(Instruction.Create(OpCodes.Brfalse, no_trip_day_ready))
            bil.Append(Instruction.Create(OpCodes.Ldloc, delay_local)); bil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(86400)))
            bil.Append(Instruction.Create(OpCodes.Add)); bil.Append(Instruction.Create(OpCodes.Stloc, delay_local))
            bil.Append(no_trip_day_ready); bil.Append(Instruction.Create(OpCodes.Br, timer_ready))

            bil.Append(timer_ready)
            bil.Append(Instruction.Create(OpCodes.Ldarg_0)); bil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(10)))
            bil.Append(Instruction.Create(OpCodes.Ldloc, delay_local)); bil.Append(Instruction.Create(OpCodes.Conv_I8))
            bil.Append(Instruction.Create(OpCodes.Ldc_I4, Int32(10000000))); bil.Append(Instruction.Create(OpCodes.Conv_I8)); bil.Append(Instruction.Create(OpCodes.Mul))
            bil.Append(Instruction.Create(OpCodes.Ldarg_0)); bil.Append(Instruction.Create(OpCodes.Ldfld, gs)); bil.Append(Instruction.Create(OpCodes.Ldfld, frame_span))
            bil.Append(Instruction.Create(OpCodes.Conv_I8)); bil.Append(Instruction.Create(OpCodes.Div)); bil.Append(Instruction.Create(OpCodes.Ldc_I4_6)); bil.Append(Instruction.Create(OpCodes.Shr))
            bil.Append(Instruction.Create(OpCodes.Conv_I4)); bil.Append(Instruction.Create(OpCodes.Call, module.ImportReference(math_max))); bil.Append(Instruction.Create(OpCodes.Stfld, timer))
            bil.Append(Instruction.Create(OpCodes.Ldc_I4_1)); bil.Append(Instruction.Create(OpCodes.Ret))
            bil.Append(false_result); bil.Append(Instruction.Create(OpCodes.Ret))

            helper_ref = module.ImportReference(helper)
            tick_ref = module.ImportReference(timer)
            plan_ref = module.ImportReference(plan)
            gs_ref = module.ImportReference(gs)
            sim_ref = module.ImportReference(sim)
            cid_ref = module.ImportReference(cid)
            ticks_ref = module.ImportReference(ticks_ref)
            il2 = tick.Body.GetILProcessor()
            prepare_calls = [ins for ins in tick.Body.Instructions if str(ins.OpCode) == "call"
                             and getattr(ins.Operand, "Name", "") == PREPARE_HELPER_NAME]
            if len(prepare_calls) > 1:
                raise RuntimeError("TickInit 中预生成 helper 调用重复")
            # Remove the previous injected block, then rebuild it against the
            # original post-decrement gate. Also upgrades trusted v2-v7 DLLs.
            first_timer_store = next((x for x in tick.Body.Instructions
                                      if str(x.OpCode) == "stfld" and getattr(x.Operand, "Name", "") == "m_timer"), None)
            gate_load = next((x for x in tick.Body.Instructions
                              if str(x.OpCode) in ("ldloc", "ldloc.s")
                              and getattr(x.Operand, "Index", -1) == 20
                              and x.Next is not None and as_int(x.Next) == 0
                              and str(x.Next.Next.OpCode) in ("ble", "ble.s")), None)
            if first_timer_store is None or gate_load is None:
                raise RuntimeError("TickInit 原版计时判断结构不符")
            adjusted = prepare_calls[0].Next.Operand if prepare_calls else VariableDefinition(module.TypeSystem.Int32)
            if not prepare_calls:
                tick.Body.Variables.Add(adjusted)
            if prepare_calls:
                cursor = first_timer_store.Next
                while cursor != gate_load:
                    if cursor is None:
                        raise RuntimeError("TickInit 预生成补丁边界不符")
                    following_instruction = cursor.Next
                    il2.Remove(cursor)
                    cursor = following_instruction
            cursor = first_timer_store
            old_timer = tick.Body.Variables[20]
            apply_adjustment = Instruction.Create(OpCodes.Nop)
            block = [Instruction.Create(OpCodes.Ldloc, old_timer),
                     Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, plan_ref),
                     Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, gs_ref),
                     Instruction.Create(OpCodes.Ldflda, sim_ref), Instruction.Create(OpCodes.Call, ticks_ref),
                     Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, cid_ref),
                     Instruction.Create(OpCodes.Call, helper_ref), Instruction.Create(OpCodes.Stloc, adjusted),
                     # An unchanged ordinary timer keeps native old-value
                     # gating and its already-decremented field value.
                         Instruction.Create(OpCodes.Ldloc, adjusted), Instruction.Create(OpCodes.Ldloc, old_timer),
                         Instruction.Create(OpCodes.Bne_Un, apply_adjustment),
                         Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldfld, plan_ref),
                         Instruction.Create(OpCodes.Brtrue, gate_load),
                         Instruction.Create(OpCodes.Ldloc, old_timer),
                     Instruction.Create(OpCodes.Ldc_I4, Int32(PLAN_SENTINEL_FLOOR)),
                     Instruction.Create(OpCodes.Blt, gate_load), apply_adjustment,
                     Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldloc, adjusted),
                     Instruction.Create(OpCodes.Stfld, tick_ref),
                     Instruction.Create(OpCodes.Ldloc, adjusted), Instruction.Create(OpCodes.Stloc, old_timer)]
            for ins in block:
                il2.InsertAfter(cursor, ins); cursor = ins

            builder_calls = [ins for ins in tick.Body.Instructions if str(ins.OpCode) == "call"
                             and getattr(ins.Operand, "Name", "") == CHAIN_BUILDER_HELPER_NAME]
            if len(builder_calls) > 1:
                raise RuntimeError("TickInit 中活动链 helper 调用重复")
            if not builder_calls:
                tick_items = list(tick.Body.Instructions)
                plan_clears = [index for index, ins in enumerate(tick_items)
                               if str(ins.OpCode) == "stfld" and getattr(ins.Operand, "Name", "") == "m_dailyPlan"
                               and index >= 2 and as_int(tick_items[index - 1]) == 0
                               and str(tick_items[index - 2].OpCode) == "ldarg.0"]
                if len(plan_clears) != 1:
                    raise RuntimeError("无法唯一定位原版活动链生成入口")
                clear_index = plan_clears[0]
                insertion_anchor = tick_items[clear_index - 3]
                generation_done = None
                for index in range(clear_index + 1, len(tick_items) - 1):
                    if (str(tick_items[index].OpCode) == "stfld"
                            and getattr(tick_items[index].Operand, "Name", "") == "m_timer"
                            and str(tick_items[index + 1].OpCode) in ("br", "br.s")):
                        generation_done = tick_items[index + 1]
                        break
                if generation_done is None:
                    raise RuntimeError("无法定位原版活动链生成出口")
                if len(tick.Body.Variables) < 7:
                    raise RuntimeError("TickInit 日型局部变量结构不符")
                cursor = insertion_anchor
                builder_ref = module.ImportReference(builder_method)
                builder_block = [Instruction.Create(OpCodes.Ldarg_0), Instruction.Create(OpCodes.Ldarg_2),
                                 Instruction.Create(OpCodes.Ldloc, tick.Body.Variables[3]),
                                 Instruction.Create(OpCodes.Conv_I4),
                                 Instruction.Create(OpCodes.Ldloc, tick.Body.Variables[4]),
                                 Instruction.Create(OpCodes.Ldloc, tick.Body.Variables[6]),
                                 Instruction.Create(OpCodes.Call, builder_ref),
                                 Instruction.Create(OpCodes.Brtrue, generation_done)]
                for ins in builder_block:
                    il2.InsertAfter(cursor, ins); cursor = ins

            transit_candidate_percent = self._write_transit_runtime(
                module, max_lines, transit_service_enabled, transit_service_gap_minutes,
                transit_first_departure_buffer_minutes, transit_search_strength, transit_candidate_percent)
            writer = __import__("Mono.Cecil").Cecil.WriterParameters(); writer.WriteSymbols = False
            if temp_path.exists(): temp_path.unlink()
            assembly.Write(str(temp_path), writer)
        finally:
            if assembly is not None:
                try: assembly.Dispose()
                except Exception: pass
            source_path.unlink(missing_ok=True)
        # dnfile keeps a memory map for the source copy.  Release it before
        # replacing the target, including when callers reuse AssemblyEditor
        # directly rather than going through the GUI's select_assembly path.
        self.pe = None
        gc.collect()
        os.replace(temp_path, self.path)
        sidecar = self.path.with_suffix(self.path.suffix + ".cim2mod.json")
        sidecar_temp = sidecar.with_name(sidecar.name + ".tmp")
        schedule = dict(self.sidecar_meta.get("plan_schedule") or {})
        schedule.pop("workday_plan_probability", None)
        schedule.pop("legacy_delay", None)
        schedule.update({"enabled": True, "patch_version": PLAN_PATCH_VERSION,
                         "morning_minutes": morning_minutes, "evening_minutes": evening_minutes,
                         "leisure_minutes": leisure_minutes,
                         "new_citizen_cutoff_minutes": new_citizen_cutoff_minutes,
                         "pregen_end_minutes": pregen_end_minutes, **dispersions,
                         "transit_time_multiplier": transit_time_multiplier,
                         "max_lines": max_lines,
                         "max_lines_enabled": bool(max_lines),
                         "transit_service_enabled": bool(transit_service_enabled),
                         "transit_service_gap_minutes": transit_service_gap_minutes,
                         "transit_first_departure_buffer_minutes": transit_first_departure_buffer_minutes,
                         "transit_search_strength": transit_search_strength,
                         "transit_candidate_percent": transit_candidate_percent,
                         "activity_probabilities": probs,
                         "plan_chain_model": {"enabled": chain_mode == "template",
                                              "schema_version": 1,
                                              "probability_unit": "basis_points",
                                              "day_types": chain_probs}})
        sidecar_temp.write_text(json.dumps(dict(self.sidecar_meta, base_sha256=EXPECTED_ASSEMBLY_SHA256,
                                            modified_sha256=sha256(self.path), plan_schedule=schedule),
                                           ensure_ascii=False, indent=2), encoding="utf-8")
        os.replace(sidecar_temp, sidecar)

    def game_fix_settings(self) -> dict[str, bool]:
        """Read validated executable patch structure, never the sidecar selection."""
        from autosave_editor import _read_runtime
        from ui_mesh_patch import ui_mesh_capacity_enabled
        routing_optimization_state = self.arrival.routing_optimization_state
        inspect_stage_transit = self.stage.inspect_stage_transit
        stage_has_optimization = self.stage.stage_has_optimization
        inspect_multiplayer_sync = self.multiplayer.inspect

        def read(module):
            stage_enabled = inspect_stage_transit(module)
            routing_enabled = routing_optimization_state(module)
            if routing_enabled is not None and routing_enabled != stage_has_optimization(module):
                raise RuntimeError('算路算法优化状态校验失败。')
            return {'ui_mesh_capacity': ui_mesh_capacity_enabled(module),
                    'stage_transit': stage_enabled,
                    'multiplayer_sync': inspect_multiplayer_sync(module)['enabled']}

        return _read_runtime(self, read)

    def patch_game_fixes(self, ui_mesh_capacity: bool | None, stage_transit: bool | None = None,
                         multiplayer_sync: bool | None = None) -> None:
        """Save selected repairs; None preserves each validated executable state."""
        import clr
        clr.AddReference(str(RESOURCE_ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from System import Array, Byte
        from System.IO import MemoryStream
        from Mono.Cecil import AssemblyDefinition
        from ui_mesh_patch import ui_mesh_capacity_enabled, install_ui_mesh_capacity, remove_ui_mesh_capacity
        inspect_stage_transit = self.stage.inspect_stage_transit
        install_stage_transit = self.stage.install_stage_transit
        remove_stage_transit = self.stage.remove_stage_transit
        inspect_multiplayer_sync = self.multiplayer.inspect
        multiplayer_needs_upgrade = self.multiplayer.needs_upgrade
        set_multiplayer_sync = self.multiplayer.set_enabled
        stream = MemoryStream(Array[Byte](self.data))
        assembly = AssemblyDefinition.ReadAssembly(stream)
        target = self.path.with_name(self.path.name + '.cim2mod.fixes.tmp')
        staged = target.with_suffix(target.suffix + '.cim2mod.json')
        try:
            # Preflight every repair before applying any selected change.
            actual_ui = ui_mesh_capacity_enabled(assembly.MainModule)
            actual_stage = inspect_stage_transit(assembly.MainModule)
            actual_multiplayer = inspect_multiplayer_sync(assembly.MainModule)['enabled']
            selected_ui = actual_ui if ui_mesh_capacity is None else bool(ui_mesh_capacity)
            selected_stage = actual_stage if stage_transit is None else bool(stage_transit)
            selected_multiplayer = actual_multiplayer if multiplayer_sync is None else bool(multiplayer_sync)
            changed = False
            if ui_mesh_capacity is not None:
                changed = (install_ui_mesh_capacity if selected_ui else remove_ui_mesh_capacity)(assembly.MainModule)
            if stage_transit is not None:
                ensure_routing_runtime = self.transit.ensure_routing_runtime
                # Upgrade the shared runtime first so Stage can bind the timetable
                # controls on older installations that predate Arrival preflight.
                changed = ensure_routing_runtime(assembly.MainModule, selected_stage) or changed
                changed = (install_stage_transit if selected_stage else remove_stage_transit)(assembly.MainModule) or changed
                routing_optimization_state = self.arrival.routing_optimization_state
                routing_enabled = routing_optimization_state(assembly.MainModule)
                if bool(routing_enabled) != selected_stage:
                    raise RuntimeError('算路算法优化状态校验失败。')
            if (selected_multiplayer != actual_multiplayer or
                    (multiplayer_sync is not None and selected_multiplayer and
                     multiplayer_needs_upgrade(assembly.MainModule))):
                set_multiplayer_sync(assembly.MainModule, selected_multiplayer)
                if inspect_multiplayer_sync(assembly.MainModule)['enabled'] != selected_multiplayer:
                    raise RuntimeError('多人线路同步修复写入后的状态校验失败')
                changed = True
            if not changed:
                return
            assembly.Write(str(target))
            meta = dict(self.sidecar_meta)
            meta.update(base_sha256=EXPECTED_ASSEMBLY_SHA256, modified_sha256=sha256(target))
            meta.setdefault('plan_schedule', {'enabled': False})
            fixes = dict(meta.get('game_fixes') or {})
            fixes.update(schema_version=1, ui_mesh_capacity=selected_ui, stage_transit=selected_stage,
                         multiplayer_sync=selected_multiplayer)
            meta['game_fixes'] = fixes
            staged.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding='utf-8')
            self.pe = None
            gc.collect()
            _commit_assembly_pair(target, staged, self.path)
            self.data = bytearray(self.path.read_bytes())
            self.sidecar_meta = meta
        finally:
            assembly.Dispose()
            stream.Dispose()
            target.unlink(missing_ok=True)
            staged.unlink(missing_ok=True)

    def repair_upgrade_settings(self) -> dict[str, bool]:
        """Identify strictly recognized installed runtimes that need migration."""
        from autosave_editor import _read_runtime
        multiplayer_needs_upgrade = self.multiplayer.needs_upgrade
        from map_recovery_patch import map_recovery_needs_upgrade
        from object_display_patch import needs_upgrade as object_display_needs_upgrade
        stage_needs_upgrade = self.stage.needs_upgrade
        return _read_runtime(self, lambda module: {
            'multiplayer_sync': multiplayer_needs_upgrade(module),
            'map_recovery': map_recovery_needs_upgrade(module),
            'object_display': object_display_needs_upgrade(module),
            'stage_transit': stage_needs_upgrade(module)})

    def autosave_settings(self) -> dict:
        """Read installed autosave parameters from the executable runtime."""
        return self.autosave.read_autosave(self)

    def hidpi_settings(self) -> dict:
        """Read high-DPI adaptation from the validated executable component."""
        from hidpi_editor import read_hidpi
        return read_hidpi(self)

    def hidpi_component_info(self) -> dict:
        from hidpi_editor import read_hidpi_info
        return read_hidpi_info(self)

    def hidpi_needs_upgrade(self) -> bool:
        return self.hidpi_component_info()['requires_upgrade']

    def bus_timetable_enabled(self) -> bool:
        from bus_timetable_editor import read_bus_timetable
        return read_bus_timetable(self)

    def prepare_bus_timetable_inspection(self) -> bool:
        from bus_timetable_editor import prepare_inspection
        return prepare_inspection(self)

    def patch_bus_timetable(self, enabled: bool) -> bool:
        from bus_timetable_editor import patch_bus_timetable
        return patch_bus_timetable(self, enabled, EXPECTED_ASSEMBLY_SHA256, sha256, _commit_assembly_pair)

    def apply_hidpi_settings(self, settings: dict) -> None:
        from hidpi_editor import apply_hidpi
        apply_hidpi(self, settings, RESOURCE_ROOT, EXPECTED_ASSEMBLY_SHA256,
                    sha256, _commit_assembly_pair)

    def autosave_needs_upgrade(self) -> bool:
        return self.autosave.needs_upgrade(self)

    def patch_autosave(self, *, quicksave_enabled=None, interval_minutes=None,
                       daily_enabled=None, city_name=None, daily_directory=None) -> None:
        self.autosave.patch_autosave(self, RESOURCE_ROOT, EXPECTED_ASSEMBLY_SHA256,
                       sha256, _commit_assembly_pair,
                       quicksave_enabled=quicksave_enabled, interval_minutes=interval_minutes,
                       daily_enabled=daily_enabled, city_name=city_name,
                       daily_directory=daily_directory)

    def map_recovery_settings(self) -> bool:
        """Read the executable map patch, independently of sidecar selections."""
        from map_recovery_editor import read_map_recovery
        return read_map_recovery(self)

    def object_display_settings(self) -> bool:
        from object_display_editor import read_object_display
        return read_object_display(self)

    def patch_object_display(self, enabled: bool) -> None:
        from object_display_editor import patch_object_display
        patch_object_display(self, enabled, RESOURCE_ROOT, EXPECTED_ASSEMBLY_SHA256,
                             sha256, _commit_assembly_pair)

    def pov_camera_settings(self) -> bool:
        from autosave_editor import _read_runtime
        from pov_component import inspect
        return _read_runtime(self, inspect)

    def patch_pov_camera(self, enabled: bool) -> None:
        from pov_component import inspect, set_enabled
        from object_display_editor import patch_boolean_component
        patch_boolean_component(self, enabled, RESOURCE_ROOT, EXPECTED_ASSEMBLY_SHA256,
                                sha256, _commit_assembly_pair, 'pov_camera', inspect, set_enabled)

    def patch_map_recovery(self, enabled: bool) -> None:
        from map_recovery_editor import patch_map_recovery
        patch_map_recovery(self, enabled, RESOURCE_ROOT, EXPECTED_ASSEMBLY_SHA256,
                           sha256, _commit_assembly_pair)

    def group_penalty(self) -> int:
        row, instructions = self._native_tick_idle_instructions()
        il_offset = GROUP_PENALTY_IL_OFFSETS[0]
        ins = instructions.get(il_offset)
        if ins is None or ins.mnemonic != "ldc.i4":
            raise RuntimeError(f"未能读取公交换乘惩罚指令：IL+0x{il_offset:04X}")
        return int(getattr(ins.operand, "value", ins.operand))

    def write(self):
        # dnfile keeps a memory map open on Windows; release it before atomic
        # replacement of the copied DLL.
        self.pe = None
        gc.collect()
        temp = self.path.with_name(self.path.name + ".cim2mod.tmp")
        temp.write_bytes(self.data)
        os.replace(temp, self.path)
        sidecar = self.path.with_suffix(self.path.suffix + ".cim2mod.json")
        sidecar_temp = sidecar.with_name(sidecar.name + ".tmp")
        sidecar_temp.write_text(
            json.dumps({"base_sha256": EXPECTED_ASSEMBLY_SHA256,
                        "modified_sha256": sha256(self.path),
                        "plan_schedule": {"enabled": False,
                                          "pre_generation": "runtime-entrypoint-unverified"}},
                       indent=2), encoding="utf-8")
        os.replace(sidecar_temp, sidecar)
