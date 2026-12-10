"""Execute the emitted TickInit gate; truncate only the downstream game work.

The gate's real IL, fields and helper are retained. This catches stale-local
branches that helper-only tests miss without needing a live Unity city.
"""
from pathlib import Path
import shutil
import unittest
import clr
from System import Array, Object, Int32, UInt32, UInt64, DateTime
from System.Reflection import Assembly, BindingFlags
from System.Runtime.Serialization import FormatterServices
from cim2_modifier import AssemblyEditor, RESOURCE_ROOT, PLAN_SENTINEL_FLOOR

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / 'jobs' / 'test_workspace' / 'timer_regression'
WORK.mkdir(parents=True, exist_ok=True)
target = WORK / 'Full.dll'
shutil.copy2(ROOT / 'data' / 'test_Assembly-CSharp.dll', target)
target.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
AssemblyEditor(target).patch_daily_plan_schedule()
# Re-save as well: migration must not double-inject the gate.
AssemblyEditor(target).patch_daily_plan_schedule()
clr.AddReference(str(RESOURCE_ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import Instruction, OpCodes
a = AssemblyDefinition.ReadAssembly(str(target))
c = next(t for t in a.MainModule.Types if str(t.Name) == 'CitizenData')
m = next(m for m in c.Methods if str(m.Name) == 'TickInit')
items = list(m.Body.Instructions)
# The original gate's <= 0 branch enters vehicle/plan processing.
entry = next(i.Operand for i in items if str(i.OpCode) in ('ble', 'ble.s'))
end = items.index(entry)
for i in items[end + 1:]:
    m.Body.Instructions.Remove(i)
entry.OpCode = OpCodes.Ldc_I4_1
entry.Operand = None
m.Body.GetILProcessor().Append(Instruction.Create(OpCodes.Ret))
m.Body.ExceptionHandlers.Clear()
probe = WORK / 'Gate.dll'
a.Write(str(probe)); a.Dispose()
unity = Path(r'D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed\UnityEngine.dll')
Assembly.LoadFrom(str(unity))
runtime = Assembly.LoadFile(str(probe))
ct = runtime.GetType('CitizenData'); gt = runtime.GetType('GameState')
flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
gate = ct.GetMethod('TickInit', flags)

def run_gate(timer, plan, hour, minute=0, second=0):
    citizen = FormatterServices.GetUninitializedObject(ct)
    state = FormatterServices.GetUninitializedObject(gt)
    gt.GetField('m_simulationTime', flags).SetValue(state, DateTime(2026, 9, 21, hour, minute, second))
    for name, value in [('m_gameState', state), ('m_timer', Int32(timer)),
                        ('m_dailyPlan', UInt32(plan)), ('m_citizenID', Int32(1))]:
        ct.GetField(name, flags).SetValue(citizen, value)
    proceed = bool(gate.Invoke(citizen, Array[Object]([UInt32(0), UInt64(1)])))
    return proceed, int(ct.GetField('m_timer', flags).GetValue(citizen))

class TimerRegression(unittest.TestCase):
    def test_new_resident_in_morning_is_released_on_this_tick(self):
        self.assertEqual(run_gate(PLAN_SENTINEL_FLOOR, 0, 7), (True, 0))

    def test_expired_timer_waits_for_assigned_slot(self):
        proceed, timer = run_gate(0, 0, 0)
        self.assertFalse(proceed)
        self.assertGreater(timer, 0)

    def test_new_resident_marker_survives_cutoff_and_early_window(self):
        self.assertEqual(run_gate(PLAN_SENTINEL_FLOOR, 0, 9), (False, PLAN_SENTINEL_FLOOR))
        self.assertEqual(run_gate(PLAN_SENTINEL_FLOOR, 0, 0), (False, PLAN_SENTINEL_FLOOR))

    def test_ordinary_countdown_keeps_original_old_value_gate(self):
        for plan in (0, 1):
            self.assertEqual(run_gate(1, plan, 12), (False, 0))
            self.assertEqual(run_gate(0, plan, 12), (True, -1))

    def test_nonempty_plan_is_not_scheduled(self):
        self.assertEqual(run_gate(10, 1, 0), (False, 9))
        self.assertEqual(run_gate(PLAN_SENTINEL_FLOOR, 1, 0), (False, PLAN_SENTINEL_FLOOR - 1))

    def test_slot_and_cutoff_boundaries(self):
        self.assertEqual(run_gate(PLAN_SENTINEL_FLOOR, 0, 3, 56, 29), (False, PLAN_SENTINEL_FLOOR))
        self.assertEqual(run_gate(PLAN_SENTINEL_FLOOR, 0, 3, 56, 30), (True, 0))
        self.assertEqual(run_gate(PLAN_SENTINEL_FLOOR, 0, 8, 59, 59), (True, 0))
        self.assertEqual(run_gate(PLAN_SENTINEL_FLOOR, 0, 23, 59, 59), (False, PLAN_SENTINEL_FLOOR))

if __name__ == '__main__':
    unittest.main()
