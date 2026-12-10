"""Non-destructive structural and CLR test for the v1-based schedule patch."""
from pathlib import Path
import json
import math
import shutil
import clr
from System import Boolean, Enum, Int32, Int64, UInt64
from System.Reflection import Assembly, BindingFlags
from System.Runtime.CompilerServices import RuntimeHelpers
from System.Runtime.Serialization import FormatterServices

from cim2_modifier import (AssemblyEditor, CHAIN_BUILDER_HELPER_NAME,
                           CHAIN_DAY_TYPES, CHAIN_PACK_HELPER_NAME,
                           CHAIN_RECOMMENDED_BP, CHAIN_SELECTOR_HELPER_NAME,
                           CHAIN_TEMPLATE_IDS, CHAIN_TEMPLATES,
                           EXPECTED_ASSEMBLY_SHA256, GROUPS, PLAN_PATCH_VERSION,
                           PLAN_SENTINEL_FLOOR, PREPARE_HELPER_NAME,
                           chain_row_metrics, pack_daily_plan,
                           select_chain_template_id, sha256,
                           validate_chain_probabilities)

ROOT = Path(__file__).resolve().parents[1]
target = ROOT / "jobs" / "test_workspace" / "Managed" / "PreGenerateSmoke.dll"
target.parent.mkdir(parents=True, exist_ok=True)
shutil.copy2(ROOT / "data" / "test_Assembly-CSharp.dll", target)
print("copied", flush=True)
target.with_suffix(target.suffix + ".cim2mod.json").unlink(missing_ok=True)
assert sha256(target) == EXPECTED_ASSEMBLY_SHA256

editor = AssemblyEditor(target)
print("opened", flush=True)
editor.patch_daily_plan_schedule()
print("patched", flush=True)
assert sha256(target) != EXPECTED_ASSEMBLY_SHA256
sidecar = target.with_suffix(target.suffix + ".cim2mod.json")
meta = json.loads(sidecar.read_text(encoding="utf-8"))
assert meta["plan_schedule"]["patch_version"] == PLAN_PATCH_VERSION
assert meta["plan_schedule"]["activity_probabilities"] == {
    "weekday_work": 9, "weekend_work": 2,
    "leisure_branch_1": 9, "leisure_branch_2": 7,
    "leisure_branch_3": 5, "second_leisure_roll": 2,
}
assert meta["plan_schedule"]["leisure_minutes"] == 720
assert meta["plan_schedule"]["morning_dispersion_minutes"] == 105
assert meta["plan_schedule"]["leisure_dispersion_minutes"] == 182
assert meta["plan_schedule"]["evening_dispersion_minutes"] == 105
assert meta["plan_schedule"]["evening_supplement_percent"] == 0
assert meta["plan_schedule"]["plan_chain_model"]["enabled"] is False
assert meta["plan_schedule"]["plan_chain_model"]["day_types"] == CHAIN_RECOMMENDED_BP
assert meta["modified_sha256"] == sha256(target)

import dnfile
from dncil.cil.body.reader import read_method_body_from_bytes
pe = dnfile.dnPE(str(target))
citizen = next(t for t in pe.net.mdtables.TypeDef if str(t.TypeName) == "CitizenData")
methods = {str(m.row.Name) for m in citizen.MethodList}
assert PREPARE_HELPER_NAME in methods
assert CHAIN_SELECTOR_HELPER_NAME in methods
assert CHAIN_PACK_HELPER_NAME in methods
assert CHAIN_BUILDER_HELPER_NAME in methods
assert "CIM2_AdjustPlanDelay" not in methods
tick = next(m.row for m in citizen.MethodList if str(m.row.Name) == "TickInit")
body = read_method_body_from_bytes(pe.get_data(tick.Rva, 300000))
tick_instructions = list(body.instructions)
values = [int(ins.operand) for ins in body.instructions
          if ins.mnemonic == "ldc.i4" and str(ins.operand).lstrip("-").isdigit()]
assert 27000 in values
assert 61200 in values
# The default activity controls are the original v1.6.3 values.  The
# sidecar is the authoritative record because short ldc.i4.* opcodes have no
# operand in dncil's representation.
# The injected timer store must use the valid IL order: object, value.
# This catches the Unity failure that otherwise appears only as an Invalid IL
# message during CitizenData.SimulationTick.
helper_call = next(i for i in range(len(tick_instructions) - 4)
                   if tick_instructions[i].mnemonic == "call"
                   and tick_instructions[i + 1].mnemonic in ("stloc", "stloc.s"))
assert tick_instructions[helper_call + 1].mnemonic in ("stloc", "stloc.s")
timer_store = next(i for i in range(helper_call + 2, helper_call + 20)
                   if tick_instructions[i].mnemonic == "stfld")
assert tick_instructions[timer_store - 2].mnemonic == "ldarg.0"
assert tick_instructions[timer_store - 1].mnemonic in ("ldloc", "ldloc.s")
# The 4-argument constructor is resolved through Cecil below; this dnfile
# pass establishes that the dedicated high-timer marker was emitted.
assert PLAN_SENTINEL_FLOOR in [int(ins.operand) for m in citizen.MethodList
                               for ins in read_method_body_from_bytes(pe.get_data(m.row.Rva, 300000)).instructions
                               if ins.mnemonic == "ldc.i4" and str(ins.operand).lstrip("-").isdigit()]
pe = None

template_target = target.with_name("TemplateChainSmoke.dll")
shutil.copy2(ROOT / "data" / "test_Assembly-CSharp.dll", template_target)
template_target.with_suffix(template_target.suffix + ".cim2mod.json").unlink(missing_ok=True)
template_editor = AssemblyEditor(template_target)
template_editor.patch_daily_plan_schedule(chain_mode="template", chain_probabilities=CHAIN_RECOMMENDED_BP)
template_editor.pe = None
template_meta = json.loads(template_target.with_suffix(template_target.suffix + ".cim2mod.json").read_text(encoding="utf-8"))
assert template_meta["plan_schedule"]["plan_chain_model"]["enabled"] is True
assert AssemblyEditor(template_target).schedule_settings()["chain_mode"] == "template"

unity = Path(r"D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed\UnityEngine.dll")
if unity.exists():
    Assembly.LoadFrom(str(unity))
runtime = Assembly.LoadFrom(str(template_target))
runtime_type = runtime.GetType("CitizenData")
helper = runtime_type.GetMethod(PREPARE_HELPER_NAME, BindingFlags.NonPublic | BindingFlags.Static)
tick_method = runtime_type.GetMethod("TickInit", BindingFlags.NonPublic | BindingFlags.Instance)
selector = runtime_type.GetMethod(CHAIN_SELECTOR_HELPER_NAME, BindingFlags.NonPublic | BindingFlags.Static)
packer = runtime_type.GetMethod(CHAIN_PACK_HELPER_NAME, BindingFlags.NonPublic | BindingFlags.Static)
builder = runtime_type.GetMethod(CHAIN_BUILDER_HELPER_NAME, BindingFlags.NonPublic | BindingFlags.Instance)
for method in (helper, selector, packer, builder, tick_method):
    RuntimeHelpers.PrepareMethod(method.MethodHandle)
    print(f"jit {method.Name}", flush=True)

def adjusted(timer, plan, seconds, citizen_id):
    return int(helper.Invoke(None, [Int32(timer), Int32(plan), Int64(seconds * 10_000_000), Int32(citizen_id)]))

assert adjusted(100, 1, 0, 1) == 100
assert adjusted(0, 0, 10 * 3600, 1) == 0
assert adjusted(50, 0, 10 * 3600, 1) == 50
assert adjusted(100, 0, 10 * 3600, 1) == 100
assert adjusted(100, 0, 6 * 3600, 1) in (0, 100)
assert adjusted(2_147_483_647, 0, 2 * 3600, 1) == 2_147_483_647
assert adjusted(2_147_483_000, 0, 2 * 3600, 1) == 2_147_483_000
assert adjusted(2_147_483_647, 0, 6 * 3600, 1) == 0
assert adjusted(2_147_483_647, 0, 10 * 3600, 1) == 2_147_483_647
day_values = {"mon_thu": 1, "friday": 5, "saturday": 6, "sunday": 0}
selection_count = 0
for day_name in CHAIN_DAY_TYPES:
    for group_index, group in enumerate(GROUPS):
        row = CHAIN_RECOMMENDED_BP[day_name][group]
        for roll in range(10000):
            for has_work in (False, True):
                expected = select_chain_template_id(row, roll, has_work)
                actual = int(selector.Invoke(None, [Int32(group_index), Int32(day_values[day_name]),
                                                    Int32(roll), Boolean(has_work)]))
                assert actual == expected, (day_name, group, roll, has_work, actual, expected)
                selection_count += 1
for template_id in range(len(CHAIN_TEMPLATES)):
    for next_day in range(7):
        actual = int(packer.Invoke(None, [Int32(template_id), Int32(next_day)]))
        assert actual == pack_daily_plan(template_id, next_day)
print(f"template selector exact cases: {selection_count}; pack cases: {len(CHAIN_TEMPLATES) * 7}")

instance_flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
game_state_type = runtime.GetType("GameState")
building_type = runtime.GetType("BuildingData")
citizen = FormatterServices.GetUninitializedObject(runtime_type)
game_state = FormatterServices.GetUninitializedObject(game_state_type)
home = FormatterServices.GetUninitializedObject(building_type)
work = FormatterServices.GetUninitializedObject(building_type)
runtime_type.GetField("m_gameState", instance_flags).SetValue(citizen, game_state)
runtime_type.GetField("m_home", instance_flags).SetValue(citizen, home)
runtime_type.GetField("m_workPlace", instance_flags).SetValue(citizen, work)
social_type = runtime_type.GetNestedType("SocialGroup", BindingFlags.NonPublic | BindingFlags.Public)
runtime_type.GetField("m_socialGroup", instance_flags).SetValue(citizen, Enum.ToObject(social_type, Int32(0)))
game_state_type.GetField("m_frameTimeSpan", instance_flags).SetValue(game_state, Int32(300000))
builder_args = [UInt64(1), Int32(1), Int32(0), Boolean(False)]
assert bool(builder.Invoke(citizen, builder_args))
assert int(runtime_type.GetField("m_dailyPlan", instance_flags).GetValue(citizen)) != 0
assert int(runtime_type.GetField("m_timer", instance_flags).GetValue(citizen)) >= 10

no_home = FormatterServices.GetUninitializedObject(runtime_type)
runtime_type.GetField("m_gameState", instance_flags).SetValue(no_home, game_state)
assert not bool(builder.Invoke(no_home, [UInt64(1), Int32(1), Int32(0), Boolean(False)]))

no_work = FormatterServices.GetUninitializedObject(runtime_type)
runtime_type.GetField("m_gameState", instance_flags).SetValue(no_work, game_state)
runtime_type.GetField("m_home", instance_flags).SetValue(no_work, home)
runtime_type.GetField("m_socialGroup", instance_flags).SetValue(no_work, Enum.ToObject(social_type, Int32(0)))
assert bool(builder.Invoke(no_work, [UInt64(1), Int32(1), Int32(0), Boolean(False)]))
first_code = int(runtime_type.GetField("m_dailyPlan", instance_flags).GetValue(no_work)) & 7
assert first_code in (3, 7)
print("v1 baseline schedule patch: helper and anchor checks passed")
print("old delay helper: rejected")
print(f"test copy: {target}")
print("Steam game directory was not written.")

# Combined-save regression: schedule rewriting must preserve edits made to
# resident weights and transfer penalty earlier in the same save operation.
combined = target.with_name("CombinedEdits.dll")
shutil.copy2(ROOT / "data" / "test_Assembly-CSharp.dll", combined)
combined.with_suffix(combined.suffix + ".cim2mod.json").unlink(missing_ok=True)
combined_editor = AssemblyEditor(combined)
combined_values = combined_editor.citizen_defaults()
combined_values["TimeImportance"][0] = 9
combined_editor.patch_citizen_weights(combined_values)
combined_editor.patch_group_penalty(819200)
combined_editor.patch_daily_plan_schedule()
combined_editor.pe = None
combined_check = AssemblyEditor(combined)
assert combined_check.citizen_values()["TimeImportance"][0] == 9
assert combined_check.group_penalty() == 819200
combined_meta = json.loads(combined.with_suffix(combined.suffix + ".cim2mod.json").read_text(encoding="utf-8"))
assert combined_meta["plan_schedule"]["patch_version"] == PLAN_PATCH_VERSION
combined_check.pe = None
print("combined resident/penalty/schedule save: preserved")

# A custom set must survive a second open/save (the former implementation
# could only update the one hard-coded workday literal).
custom = target.with_name("CustomActivityProbabilities.dll")
shutil.copy2(ROOT / "data" / "test_Assembly-CSharp.dll", custom)
custom.with_suffix(custom.suffix + ".cim2mod.json").unlink(missing_ok=True)
custom_editor = AssemblyEditor(custom)
custom_editor.patch_daily_plan_schedule(activity_probabilities={
    "weekday_work": 10, "weekend_work": 4,
    "leisure_branch_1": 8, "leisure_branch_2": 6,
    "leisure_branch_3": 3, "second_leisure_roll": 1,
})
custom_editor.pe = None
custom_check = AssemblyEditor(custom)
assert custom_check.schedule_settings()["activity_probabilities"] == {
    "weekday_work": 10, "weekend_work": 4,
    "leisure_branch_1": 8, "leisure_branch_2": 6,
    "leisure_branch_3": 3, "second_leisure_roll": 1,
}
custom_check.patch_daily_plan_schedule()
custom_check.pe = None
assert AssemblyEditor(custom).schedule_settings()["activity_probabilities"] == {
    "weekday_work": 9, "weekend_work": 2,
    "leisure_branch_1": 9, "leisure_branch_2": 7,
    "leisure_branch_3": 5, "second_leisure_roll": 2,
}
print("custom activity controls and upgrade: preserved")

# Three target dispersions share the same unit (estimated standard deviation
# in minutes), but must be written back through their two native algorithms.
timing = target.with_name("TimingControls.dll")
shutil.copy2(ROOT / "data" / "test_Assembly-CSharp.dll", timing)
timing.with_suffix(timing.suffix + ".cim2mod.json").unlink(missing_ok=True)
timing_editor = AssemblyEditor(timing)
timing_editor.patch_daily_plan_schedule(
    leisure_minutes=11 * 60 + 15,
    morning_dispersion_minutes=60,
    leisure_dispersion_minutes=240,
    evening_dispersion_minutes=30,
    evening_supplement_percent=35,
)
timing_meta = json.loads(timing.with_suffix(timing.suffix + ".cim2mod.json").read_text(encoding="utf-8"))["plan_schedule"]
assert timing_meta["patch_version"] == PLAN_PATCH_VERSION
assert timing_meta["leisure_minutes"] == 675
assert timing_meta["morning_dispersion_minutes"] == 60
assert timing_meta["leisure_dispersion_minutes"] == 240
assert timing_meta["evening_dispersion_minutes"] == 30
assert timing_meta["evening_supplement_percent"] == 35

from Mono.Cecil import AssemblyDefinition
timing_assembly = AssemblyDefinition.ReadAssembly(str(timing))
timing_citizen = next(t for t in timing_assembly.MainModule.Types if str(t.Name) == "CitizenData")
timing_tick = next(m for m in timing_citizen.Methods if str(m.Name) == "TickInit")
timing_items = list(timing_tick.Body.Instructions)

def literal_value(ins):
    if ins.Operand is not None:
        return int(ins.Operand)
    name = str(ins.OpCode)
    if name.startswith("ldc.i4."):
        suffix = name.rsplit(".", 1)[-1]
        return -1 if suffix == "m1" else int(suffix)
    raise AssertionError(f"not an integer literal: {ins.OpCode}")

def random_pairs_after(anchor_seconds, count):
    start = next(i for i, ins in enumerate(timing_items)
                 if str(ins.OpCode).startswith("ldc.i4") and literal_value(ins) == anchor_seconds)
    pairs = []
    for ins in timing_items[start + 1:start + 32]:
        if (str(ins.OpCode) in ("call", "callvirt") and getattr(ins.Operand, "Name", "") == "Random"
                and "Int32,System.Int32" in str(ins.Operand)):
            index = timing_items.index(ins)
            pairs.append((literal_value(timing_items[index - 2]), literal_value(timing_items[index - 1])))
            if len(pairs) == count:
                return pairs
    raise AssertionError("jitter calls not found")

morning_width = round((60 * 60 * 3 * math.sqrt(3)) ** (1 / 3))
evening_width = round((30 * 60 * 3 * math.sqrt(3)) ** (1 / 3))
leisure_width = round(math.sqrt(240 * 60 * 3 / 2))
assert random_pairs_after(27_000, 3) == [(-morning_width, morning_width)] * 3
assert random_pairs_after(675 * 60, 2) == [(-leisure_width, leisure_width), (-leisure_width * 2, leisure_width * 2)]
assert random_pairs_after(61_200, 3) == [(-evening_width, evening_width)] * 3
timing_assembly.Dispose()
print("unified timing dispersion: written through native jitter formulas")

old = ROOT / "archive/history/original-layout/legacy-project/archive" / "audited_v3_release_20260901_203000" / "cim2_modifier.py"
old_dll = ROOT / "archive/history/original-layout/legacy-project/archive" / "schedule_logic_fix_tests_20260901_001500" / "PlanScheduleSmoke.dll"
old_sidecar = old_dll.with_suffix(old_dll.suffix + ".cim2mod.json")
if old_dll.exists() and old_sidecar.exists():
    legacy = target.with_name("OldDelayRejected.dll")
    shutil.copy2(old_dll, legacy)
    shutil.copy2(old_sidecar, legacy.with_suffix(legacy.suffix + ".cim2mod.json"))
    try:
        AssemblyEditor(legacy)
    except ValueError:
        pass
    else:
        raise AssertionError("旧 delay 程序集被错误接受")
    print("legacy delay assembly: rejected")
    # A stale legacy sidecar beside an otherwise raw DLL is also unsafe.
    stale = target.with_name("RawDllWithLegacySidecar.dll")
    shutil.copy2(ROOT / "data" / "test_Assembly-CSharp.dll", stale)
    shutil.copy2(old_sidecar, stale.with_suffix(stale.suffix + ".cim2mod.json"))
    try:
        AssemblyEditor(stale)
    except ValueError:
        pass
    else:
        raise AssertionError("残留旧 delay sidecar 被错误接受")
    print("raw DLL with legacy sidecar: rejected")
