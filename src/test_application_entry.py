"""Desktop dispatch and the thin root launcher, without starting a GUI."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[1]


class ApplicationEntryTests(unittest.TestCase):
    def dispatch(self, use_root_launcher, measurement_mode=False):
        # Separate processes prevent fabricated modules from reaching other tests.
        code = r'''
import json, runpy, sys, types, time
from pathlib import Path

root = Path(sys.argv[1])
use_root_launcher = sys.argv[2] == "root"
measurement_mode = sys.argv[3] == "measure"
sys.argv = [str(root / "CIM2_Modifier.py"), "-platform", "offscreen"]
if measurement_mode:
    sys.argv += ["--ui-measurement-config", str(root / "jobs/measurement-fixture.json")]
expected_argv = list(sys.argv)
calls = []
run_times = []
package = types.ModuleType("ui")
package.__path__ = []
app = types.ModuleType("ui.app")
def run(argv):
    run_times.append(time.perf_counter_ns())
    calls.append(list(argv))
    return 17
app.run = run
sys.modules["ui"] = package
sys.modules["ui.app"] = app
legacy = types.ModuleType("legacy_tk_ui")
class ModifierApp:
    def __init__(self):
        raise AssertionError("Desktop entry still selects Tk")
legacy.ModifierApp = ModifierApp
sys.modules["legacy_tk_ui"] = legacy
before_launcher_ns = time.perf_counter_ns()
try:
    if use_root_launcher:
        runpy.run_path(str(root / "CIM2_Modifier.py"), run_name="__main__")
    else:
        import cim2_modifier
        cim2_modifier.main()
except SystemExit as exc:
    outcome = {"exit_code": exc.code}
except Exception as exc:
    outcome = {"error": f"{type(exc).__name__}: {exc}"}
else:
    outcome = {"exit_code": None}
outcome.update(calls=calls, expected_argv=expected_argv,
               before_launcher_ns=before_launcher_ns, run_times=run_times,
               process_entry_ns=getattr(sys, "_modifier_process_entry_ns", None),
               qt_loaded=any(name.startswith("PySide6") for name in sys.modules),
               tk_loaded="tkinter" in sys.modules)
print(json.dumps(outcome))
'''
        result = subprocess.run(
            [sys.executable, "-c", code, str(ROOT),
             "root" if use_root_launcher else "facade",
             "measure" if measurement_mode else "normal"],
            env={**os.environ, "PYTHONPATH": str(ROOT / "src"),
                 "PYTHONDONTWRITEBYTECODE": "1"},
            capture_output=True, text=True, timeout=20,
        )
        self.assertEqual(result.returncode, 0, result.stderr)
        outcome = json.loads(result.stdout)
        self.assertNotIn("error", outcome, outcome)
        self.assertEqual(outcome["calls"], [outcome["expected_argv"]])
        self.assertEqual(outcome["exit_code"], 17)
        self.assertFalse(outcome["qt_loaded"])
        self.assertFalse(outcome["tk_loaded"])
        if not measurement_mode:
            self.assertIsNone(outcome["process_entry_ns"])
        return outcome

    def test_facade_dispatches_desktop_and_propagates_status(self):
        self.dispatch(use_root_launcher=False)

    def test_root_launcher_propagates_desktop_status(self):
        self.dispatch(use_root_launcher=True)

    def test_measurement_records_root_entry_before_desktop_dispatch(self):
        outcome = self.dispatch(use_root_launcher=True, measurement_mode=True)
        entry = outcome["process_entry_ns"]
        self.assertIs(type(entry), int)
        self.assertGreaterEqual(entry, outcome["before_launcher_ns"])
        self.assertLessEqual(entry, outcome["run_times"][0])

    def unified_protocol(self, *, reject_hidpi_readback=False):
        # Keep this protocol check cheap: real draft parsing and file-copy logic,
        # with the expensive DLL service replaced at its existing boundary.
        import cli_smoke
        import application.editor_service as service_module
        from application.settings_schema import EditorSnapshot, FileIdentity
        class ProtocolService:
            def __init__(self, backup_root):
                pass

            def inspect(self, target):
                return EditorSnapshot(FileIdentity(target, cli_smoke.sha256(target), None),
                    {'hidpi.enabled': False, 'fixes.ui_mesh_capacity': False, 'fixes.object_display': False,
                     'fixes.pov_camera': False, 'fixes.bus_timetable': False,
                     'fixes.stage_transit': False, 'fixes.map_recovery': False,
                     'fixes.multiplayer_sync': False}, {}, 'protocol-fixture')

            def save(self, snapshot, changes, scope):
                values = dict(changes.values)
                if reject_hidpi_readback:
                    values['hidpi.enabled'] = False
                return SimpleNamespace(snapshot=EditorSnapshot(snapshot.identity, values, {}, 'protocol-fixture'))

        (ROOT / 'jobs').mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(dir=ROOT / 'jobs') as temporary:
            source = Path(temporary) / 'GameRuntime.dll'
            source.write_bytes(b'disposable protocol fixture')
            before = source.read_bytes()
            with patch.object(service_module, 'EditorService', ProtocolService):
                result = cli_smoke._unified_smoke_test(source)
            self.assertEqual(source.read_bytes(), before)
            self.assertEqual(Path(result['path']), source.with_name('AllFeatures.dll'))
            self.assertEqual(result['sha256'], cli_smoke.sha256(Path(result['path'])))
        return result

    def test_unified_smoke_includes_hidpi_without_loading_desktop(self):
        result = self.unified_protocol()
        self.assertIs(result['verified_settings'].get('hidpi.enabled'), True)
        self.assertFalse(any(name == 'ui' or name.startswith(('ui.', 'PySide6', 'tkinter'))
                             for name in sys.modules))

    def test_unified_smoke_rejects_disabled_hidpi_readback(self):
        with self.assertRaisesRegex(RuntimeError, r'readback differs: hidpi\.enabled'):
            self.unified_protocol(reject_hidpi_readback=True)


if __name__ == "__main__":
    unittest.main()
