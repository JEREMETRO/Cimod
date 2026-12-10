"""Non-destructive smoke/JIT test for timetable-aware service filtering."""
from pathlib import Path
import json, shutil, sys
FIXED = True
import clr
from System import Int32, Int64, Array, Activator
from System.Reflection import Assembly, BindingFlags
from System.Runtime.CompilerServices import RuntimeHelpers
from System.Runtime.Serialization import FormatterServices
from cim2_modifier import (AssemblyEditor, TRANSIT_SERVICE_HELPER_NAME,
                           TRANSIT_CANDIDATE_HELPER_NAME, is_service_window,
                           sha256, EXPECTED_ASSEMBLY_SHA256)

ROOT = Path(__file__).resolve().parents[1]
target = ROOT / "jobs" / "test_workspace" / "TransitAudit" / "TransitAudit.dll"
target.parent.mkdir(parents=True, exist_ok=True)
shutil.copy2(ROOT / "data" / "test_Assembly-CSharp.dll", target)
target.with_suffix(target.suffix + ".cim2mod.json").unlink(missing_ok=True)
assert sha256(target) == EXPECTED_ASSEMBLY_SHA256
editor = AssemblyEditor(target)
editor.patch_daily_plan_schedule(transit_service_enabled=True,
                                  transit_service_gap_minutes=180,
                                  transit_first_departure_buffer_minutes=60)
# A second save must update the existing single-node guard without duplication.
AssemblyEditor(target).patch_daily_plan_schedule(transit_service_enabled=True,
                                                transit_service_gap_minutes=180,
                                                transit_first_departure_buffer_minutes=60)
meta = json.loads(target.with_suffix(target.suffix + ".cim2mod.json").read_text(encoding="utf-8"))
schedule = meta["plan_schedule"]
assert schedule["transit_service_enabled"] is True
assert schedule["transit_service_gap_minutes"] == 180
assert schedule["transit_first_departure_buffer_minutes"] == 60

unity = Path(r"D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed\UnityEngine.dll")
if unity.exists():
    Assembly.LoadFrom(str(unity))
runtime = Assembly.LoadFrom(str(target))
line_type = runtime.GetType("LineData")
path_type = runtime.GetType("PathManager+PathFindAction")
flags = BindingFlags.NonPublic | BindingFlags.Static
service = line_type.GetMethod(TRANSIT_SERVICE_HELPER_NAME, flags)
candidate = path_type.GetMethod(TRANSIT_CANDIDATE_HELPER_NAME, flags)
execute = path_type.GetMethod("Execute", BindingFlags.NonPublic | BindingFlags.Instance)
assert service is not None and candidate is not None and execute is not None
RuntimeHelpers.PrepareMethod(service.MethodHandle)
RuntimeHelpers.PrepareMethod(candidate.MethodHandle)
RuntimeHelpers.PrepareMethod(execute.MethodHandle)
assert bool(service.Invoke(None, [None, Int64(0), Int32(0), Int32(180), Int32(60)])) is False
assert bool(candidate.Invoke(None, [None, Int32(0), Int32(180), Int32(60)])) is True
assert bool(candidate.Invoke(None, [None, Int32(1), Int32(180), Int32(60)])) is True


instance_flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
segment_type = runtime.GetType("PathManager+Segment")
segment = FormatterServices.GetUninitializedObject(segment_type)
try:
 assert bool(candidate.Invoke(None,[segment,Int32(1),Int32(180),Int32(60)]))
except Exception as e:
 raise

from System import DateTime
line = FormatterServices.GetUninitializedObject(line_type)
gs_type = runtime.GetType("GameState")
gs = FormatterServices.GetUninitializedObject(gs_type)
gs_type.GetField("m_simulationTime",instance_flags).SetValue(gs,DateTime(2026,9,21,12,0,0))
line_type.BaseType.GetField("m_gameState",instance_flags).SetValue(line,gs)
transport_type = runtime.GetType("TransportPathSegment")
transport = FormatterServices.GetUninitializedObject(transport_type)
transport_type.GetField("m_line",instance_flags).SetValue(transport,line)
try:
 assert not bool(candidate.Invoke(None,[transport,Int32(1),Int32(180),Int32(60)]))
except Exception as e:
 print("TRANSPORT_CANDIDATE_ERROR",e)
 if FIXED: raise

# Exercise the non-null timetable path with a synthetic LineData object.  The
# table has 06:00, 09:00 and 13:01 departures on Monday; 10:00 is in the
# >3-hour gap while 14:00 is operating again.
instance_flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
line = FormatterServices.GetUninitializedObject(line_type)
tt_type = line_type.GetNestedType("TimeTable", instance_flags)
row_type = line_type.GetNestedType("TimeTableRow", instance_flags)
tt = FormatterServices.GetUninitializedObject(tt_type)
rows = Array.CreateInstance(row_type, 4)
for ix, minutes in enumerate((360, 540, 781, 960)):
    row = FormatterServices.GetUninitializedObject(row_type)
    row_type.GetField("m_departure", instance_flags).SetValue(row, Int64(minutes * 60 * 10_000_000))
    rows.SetValue(row, ix)
tt_type.GetField("m_activeDays", instance_flags).SetValue(tt, Int32(1))
tt_type.GetField("m_rows", instance_flags).SetValue(tt, rows)
tables = Array.CreateInstance(tt_type, 1); tables.SetValue(tt, 0)
line_type.GetField("m_timeTables", instance_flags).SetValue(line, tables)
day_ticks = 864000000000
assert bool(service.Invoke(None, [line, Int64(10 * 3600 * 10_000_000), Int32(0), Int32(180), Int32(60)])) is False
assert bool(service.Invoke(None, [line, Int64(14 * 3600 * 10_000_000), Int32(0), Int32(180), Int32(60)])) is True


print("SERVICE_NORMAL_ROWS_PASS")

if True:
 segment_type.GetField("m_tempPathNext",instance_flags).SetValue(segment,segment)
 assert bool(candidate.Invoke(None,[segment,Int32(1),Int32(180),Int32(60)]))
 from cim2_modifier import MAX_LINES_HELPER_NAME
 maximum=path_type.GetMethod(MAX_LINES_HELPER_NAME,flags)
 assert bool(maximum.Invoke(None,[segment,Int32(2)]))
 print("SELF_LOOP_TERMINATES",flush=True)

if FIXED:
 single=path_type.GetMethod(TRANSIT_CANDIDATE_HELPER_NAME+"Segment",flags)
 RuntimeHelpers.PrepareMethod(single.MethodHandle)
 assert bool(single.Invoke(None,[transport,Int32(1),Int32(180),Int32(60)])) # v9 defers arrival-dependent rejection until cleanup
 assert bool(single.Invoke(None,[transport,Int32(0),Int32(180),Int32(60)]))
 segment_type.GetField("m_tempPathNext",instance_flags).SetValue(segment,transport)
 assert bool(single.Invoke(None,[segment,Int32(1),Int32(180),Int32(60)]))
 assert not bool(candidate.Invoke(None,[segment,Int32(1),Int32(180),Int32(60)]))
 print("SINGLE_SEGMENT_AND_CANDIDATE_ASSERTIONS_PASS")
