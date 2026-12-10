"""Non-destructive smoke test for the optional native max-lines patch."""
from pathlib import Path
import json, shutil, sys
import clr
from System import Int32
from System.Reflection import Assembly, BindingFlags
from System.Runtime.CompilerServices import RuntimeHelpers

ROOT = Path(__file__).resolve().parents[1]
target = ROOT / "jobs" / "test_workspace" / "Managed" / "MaxLinesSmoke.dll"
target.parent.mkdir(parents=True, exist_ok=True)
shutil.copy2(ROOT / "data" / "test_Assembly-CSharp.dll", target)
target.with_suffix(target.suffix + ".cim2mod.json").unlink(missing_ok=True)
from cim2_modifier import AssemblyEditor, MAX_LINES_HELPER_NAME, sha256

editor = AssemblyEditor(target)
editor.patch_daily_plan_schedule(max_lines=2, transit_time_multiplier=5)
meta = json.loads(target.with_suffix(target.suffix + ".cim2mod.json").read_text(encoding="utf-8"))
assert meta["plan_schedule"]["max_lines"] == 2
assert meta["plan_schedule"]["max_lines_enabled"] is True
assert meta["plan_schedule"]["transit_time_multiplier"] == 5
assert AssemblyEditor(target).transit_time_multiplier() == 5

unity = Path(r"D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed\UnityEngine.dll")
if unity.exists():
    Assembly.LoadFrom(str(unity))
runtime = Assembly.LoadFrom(str(target))
path_type = (runtime.GetType("PathManager+PathFindAction") or
             runtime.GetType("PathManager/PathFindAction") or
             runtime.GetType("PathManager.PathFindAction"))
helper = path_type.GetMethod(MAX_LINES_HELPER_NAME, BindingFlags.NonPublic | BindingFlags.Static)
execute = path_type.GetMethod("Execute", BindingFlags.NonPublic | BindingFlags.Instance)
assert helper is not None and execute is not None
RuntimeHelpers.PrepareMethod(helper.MethodHandle)
RuntimeHelpers.PrepareMethod(execute.MethodHandle)
assert bool(helper.Invoke(None, [None, Int32(2)])) is False
assert bool(helper.Invoke(None, [None, Int32(0)])) is True
print("max_lines native helper JIT: passed")
print("max_lines sidecar: enabled=2")
print("test copy:", target)
