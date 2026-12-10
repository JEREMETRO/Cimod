"""Probe contracts; each Qt/CLR invocation gets its own process."""
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
PROBE = ROOT / 'tools' / 'probe_qt_stack.py'


class QtStackTests(unittest.TestCase):
    def run_probe(self, *args, isolated=False):
        with tempfile.TemporaryDirectory(dir=ROOT / 'jobs' / 'ui-probe') as folder:
            report = Path(folder) / 'report.json'
            command = [sys.executable] + (['-S'] if isolated else [])
            command += [str(PROBE), '--report', str(report), *map(str, args)]
            result = subprocess.run(command, capture_output=True, text=True,
                                    encoding='utf-8', timeout=90,
                                    env={**os.environ, 'PYTHONDONTWRITEBYTECODE': '1',
                                         'TEMP': folder, 'TMP': folder})
            self.assertTrue(report.exists(), result.stdout + result.stderr)
            return result, json.loads(report.read_text(encoding='utf-8'))

    def test_gui_first_paint_and_no_eager_clr(self):
        result, report = self.run_probe()
        self.assertEqual(result.returncode, 0, report)
        self.assertEqual(report['gui']['status'], 'passed')
        self.assertTrue(report['gui']['qt_version'])
        self.assertTrue(report['gui']['svg_rendered'])
        self.assertGreater(report['events']['first_frame_ns'], report['events']['paint_finished_ns'])
        self.assertFalse(report['gui']['clr_loaded_at_first_frame'])
        self.assertEqual(report['gui']['dpi_awareness']['per_monitor_v2'], True)
        self.assertEqual(report['backend']['status'], 'not_run')
        self.assertEqual(report['python']['bits'], 64)
        event = json.loads(result.stdout.strip().splitlines()[-1])
        self.assertIn('process_entry_ns', event)
        self.assertIn('imports_finished_ns', event)
        self.assertLess(event['process_entry_ns'], event['imports_finished_ns'])
        self.assertLess(event['imports_finished_ns'], event['timestamp_ns'])

    def test_background_cecil_disposes_and_does_not_touch_fixture(self):
        fixture = ROOT / 'data' / 'test_Assembly-CSharp.dll'
        if not fixture.exists():
            self.skipTest('legal local assembly fixture missing; backend not verified')
        digest = hashlib.sha256(fixture.read_bytes()).hexdigest()
        self.assertEqual(digest, '2bd1ca1353c228fbbcc04df2355d9cbc545f29ddd06ec1c10a6dd62d7bfda4d2')
        result, report = self.run_probe('--assembly', fixture)
        self.assertEqual(result.returncode, 0, report)
        self.assertEqual(report['backend']['status'], 'passed')
        self.assertTrue(report['backend']['rename_after_dispose'])
        self.assertTrue(report['backend']['clr_version'])
        self.assertTrue(report['backend']['pythonnet_version'])
        self.assertNotEqual(report['backend']['thread_id'], report['gui']['thread_id'])
        self.assertEqual(hashlib.sha256(fixture.read_bytes()).hexdigest(), digest)

    def test_missing_fixture_cannot_pass(self):
        result, report = self.run_probe('--assembly', ROOT / 'data' / 'missing-probe.dll')
        self.assertEqual(result.returncode, 1)
        self.assertEqual(report['status'], 'failed')
        self.assertEqual(report['backend']['status'], 'missing_fixture')

    def test_missing_dependency_records_failure(self):
        result, report = self.run_probe(isolated=True)
        self.assertEqual(result.returncode, 1)
        self.assertEqual(report['gui']['status'], 'missing_dependency')
        self.assertIn('PySide6', report['gui']['error'])

    def test_backend_only_does_not_import_qt(self):
        result, report = self.run_probe('--backend-only', '--assembly', ROOT / 'data' / 'test_Assembly-CSharp.dll')
        self.assertEqual(result.returncode, 0, report)
        self.assertEqual(report['gui']['status'], 'not_run')
        self.assertEqual(report['modules'], [])
        self.assertEqual(report['backend']['status'], 'passed')

    def test_frozen_probe_coexistence_and_minimal_package(self):
        executable = ROOT / 'build/ui-probe/package/modifier-ui-probe.exe'
        if not executable.exists():
            self.skipTest('freeze not built; source results cannot verify frozen coexistence')
        from PyInstaller.archive.readers import CArchiveReader
        names = [name.replace('\\', '/') for name in CArchiveReader(str(executable)).toc]
        extensions = {Path(name).stem for name in names if name.startswith('PySide6/Qt') and name.endswith('.pyd')}
        self.assertEqual(extensions, {'QtCore', 'QtGui', 'QtWidgets', 'QtSvg'})
        native_qt = {Path(name).name for name in names
                     if name.startswith('PySide6/Qt6') and name.endswith('.dll')}
        self.assertEqual(native_qt, {'Qt6Core.dll', 'Qt6Gui.dll', 'Qt6Widgets.dll', 'Qt6Svg.dll'})
        plugins = {name for name in names if name.startswith('PySide6/plugins/')}
        self.assertEqual(plugins, {'PySide6/plugins/platforms/qwindows.dll',
                                  'PySide6/plugins/styles/qmodernwindowsstyle.dll',
                                  'PySide6/plugins/imageformats/qsvg.dll',
                                  'PySide6/plugins/iconengines/qsvgicon.dll'})
        self.assertFalse(any('Assembly-CSharp' in name for name in names))
        with tempfile.TemporaryDirectory(dir=ROOT / 'jobs/ui-probe') as folder:
            report = Path(folder) / 'report.json'
            result = subprocess.run([str(executable), '--assembly', str(ROOT / 'data/test_Assembly-CSharp.dll'),
                                     '--report', str(report)], capture_output=True, timeout=90,
                                    env={**os.environ, 'PYTHONDONTWRITEBYTECODE': '1',
                                         'TEMP': folder, 'TMP': folder})
            self.assertTrue(report.exists(), result.stderr)
            data = json.loads(report.read_text(encoding='utf-8'))
            self.assertEqual(result.returncode, 0, data)
            self.assertTrue(data['frozen'])
            self.assertEqual(data['backend']['status'], 'passed')
            self.assertTrue(data['gui']['dpi_awareness']['per_monitor_v2'])

    def test_measurement_rejects_shell_strings_and_unverified_cold(self):
        for argv in [ ['--command-json', '"echo bad"', '--mode', 'warm'],
                      ['--command-json', '["missing.exe"]', '--mode', 'cold'] ]:
            with tempfile.TemporaryDirectory(dir=ROOT / 'jobs' / 'ui-probe') as folder:
                report = Path(folder) / 'measurement.json'
                result = subprocess.run([sys.executable, str(ROOT / 'tools' / 'measure_ui.py'),
                                         *argv, '--runs', '1', '--output', str(report)],
                                        capture_output=True, timeout=20)
                self.assertTrue(report.exists(), result.stderr)
                data = json.loads(report.read_text(encoding='utf-8'))
                self.assertEqual(result.returncode, 1)
                self.assertEqual(data['status'], 'not_run')
                self.assertFalse(data['samples'])

    def simulate_idle(self, case='complete'):
        spec = importlib.util.spec_from_file_location('meter_under_test', ROOT / 'tools/measure_ui.py')
        meter = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(meter)
        clock = [0]

        def sleep(seconds):
            clock[0] += round(seconds * 1e9)

        def collect(pid):
            clock[0] += 50_000_000
            if case == 'child_read_failure' and pid == 456:
                raise OSError('controlled child PrivateUsage read failure')
            return {'pid': pid, 'private_usage_bytes': 1024, 'handles': 3}

        class Child:
            pid = 123
            returncode = None
            def poll(self):
                return self.returncode
            def wait(self, timeout):
                self.returncode = 0
                return 0

        def launch(argv, **kwargs):
            Path(kwargs['env']['MODIFIER_UI_EVENT_FILE']).write_text(
                json.dumps({'event': 'first_frame', 'timestamp_ns': 0, 'pid': 123,
                            'frozen': False, 'clr_loaded': False}) + '\n', encoding='utf-8')
            return Child()

        with tempfile.TemporaryDirectory(dir=ROOT / 'jobs/ui-probe') as folder:
            tree = {'complete': [123], 'child_read_failure': [123,456],
                    'missing_ui': [456], 'empty_tree': []}[case]
            with patch.object(meter.time, 'perf_counter_ns', side_effect=lambda: clock[0]), \
                 patch.object(meter.time, 'sleep', side_effect=sleep), \
                 patch.object(meter.subprocess, 'Popen', side_effect=launch), \
                 patch.object(meter.subprocess, 'run'), \
                 patch.object(meter, 'process_tree', return_value=tree), \
                 patch.object(meter, 'private_usage', side_effect=collect):
                result = meter.sample_run(['synthetic-ui'], Path(folder), 'idle', 120)
        return result

    def test_idle_keeps_sixty_samples_with_fifty_ms_collection_overhead(self):
        """An extra sleep after collection must not drift outside the 60s window."""
        result = self.simulate_idle()
        self.assertEqual(result['status'], 'measured', result.get('error'))
        self.assertEqual(len(result['idle_samples']), 60)
        self.assertEqual([row['timestamp_ns'] for row in result['idle_samples']],
                         [second * 1_000_000_000 for second in range(30, 90)])

    def test_partial_memory_tree_cannot_be_measured(self):
        for case in ['child_read_failure', 'missing_ui', 'empty_tree']:
            with self.subTest(case=case):
                result = self.simulate_idle(case)
                self.assertEqual(result['status'], 'failed')
                self.assertTrue(result['raw_samples'])
                self.assertTrue(all(row['private_usage_bytes'] is None for row in result['raw_samples']))
                self.assertTrue(all(row['errors'] for row in result['raw_samples']))

    def test_budget_mode_refuses_unimplemented_acceptance(self):
        spec = importlib.util.spec_from_file_location('meter_budget_test', ROOT / 'tools/measure_ui.py')
        meter = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(meter)
        with tempfile.TemporaryDirectory(dir=ROOT / 'jobs/ui-probe') as folder:
            budget = Path(folder) / 'budget.json'
            report = Path(folder) / 'result.json'
            budget.write_text(json.dumps({'status':'fixed','metrics':[]}), encoding='utf-8')
            argv = ['measure_ui.py','--command-json','["synthetic-ui"]','--mode','warm',
                    '--runs','1','--budget',str(budget),'--output',str(report)]
            with patch.object(meter.sys, 'argv', argv), \
                 patch.object(meter, 'sample_run', return_value={'status':'measured','first_frame_ms':1}):
                code = meter.main()
            data = json.loads(report.read_text(encoding='utf-8'))
        self.assertEqual(code, 1)
        self.assertEqual(data['status'], 'not_run')
        self.assertEqual(data['samples'], [])
        self.assertEqual(data['code'], 'budget_acceptance_not_implemented')


if __name__ == '__main__':
    (ROOT / 'jobs' / 'ui-probe').mkdir(parents=True, exist_ok=True)
    unittest.main(verbosity=2)
