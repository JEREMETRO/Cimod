"""Windows integration checks for the portable, external diagnostic collector."""
import json
import base64
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from datetime import datetime, timedelta

ROOT = Path(__file__).resolve().parents[1]
SCRIPT = ROOT / 'tools' / 'diagnostics' / 'Collect-Cim2Diagnostics.ps1'
TEMP_ROOT = ROOT / 'jobs' / 'surface-collector-tests'
TEMP_ROOT.mkdir(parents=True, exist_ok=True)


@unittest.skipUnless(os.name == 'nt', 'Windows native collection')
class CollectorTests(unittest.TestCase):
    def test_native_struct_layout_and_battery_call(self):
        helper = str(SCRIPT.with_name('SurfaceMetrics.cs')).replace("'", "''")
        command = f"""Add-Type -Path '{helper}'
$outer = [Cim2Diagnostics.NativeSampler]
$battery = $outer.GetNestedType('BatteryState', [Reflection.BindingFlags]::NonPublic)
$value = $outer.GetNestedType('CounterValue', [Reflection.BindingFlags]::NonPublic)
$item = $outer.GetNestedType('CounterItem', [Reflection.BindingFlags]::NonPublic)
@{{ battery_size = [Runtime.InteropServices.Marshal]::SizeOf([Activator]::CreateInstance($battery)); capacity_offset = [Runtime.InteropServices.Marshal]::OffsetOf($battery, 'MaxCapacity').ToInt32(); counter_size = [Runtime.InteropServices.Marshal]::SizeOf([Activator]::CreateInstance($value)); item_size = [Runtime.InteropServices.Marshal]::SizeOf([Activator]::CreateInstance($item)); power = [Cim2Diagnostics.NativeSampler]::Battery() }} | ConvertTo-Json -Compress
"""
        result = subprocess.run(['powershell.exe', '-NoProfile', '-EncodedCommand',
                                 base64.b64encode(command.encode('utf-16-le')).decode()],
                                capture_output=True, timeout=30)
        self.assertEqual(result.returncode, 0, result.stderr.decode(errors='replace'))
        data = json.loads(result.stdout)
        self.assertEqual(data['battery_size'], 32)
        self.assertEqual(data['capacity_offset'], 8)
        self.assertEqual(data['counter_size'], 16)
        self.assertEqual(data['item_size'], 24)
        self.assertEqual(data['power']['battery_state_status'], 0)

    def run_collector(self, directory, *args):
        self.assertTrue(SCRIPT.is_file(), 'portable collector entry point must exist')
        return subprocess.run([
            'powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass',
            '-File', str(SCRIPT), '-OutputRoot', str(directory), *map(str, args),
        ], capture_output=True, timeout=100)

    def test_real_capture_with_unicode_path_and_process_exit(self):
        with tempfile.TemporaryDirectory(prefix='surface-采集-', dir=TEMP_ROOT) as tmp:
            target = subprocess.Popen(['powershell.exe', '-NoProfile', '-Command', 'Start-Sleep -Seconds 5'])
            try:
                result = self.run_collector(tmp, '-DurationSeconds', 8, '-TargetProcessId', target.pid,
                                            '-SkipInventory', '-NoZip', '-Label', '同分辨率_开启')
                self.assertEqual(result.returncode, 0, result.stderr.decode(errors='replace'))
            finally:
                target.wait(timeout=15)
            run = next(Path(tmp).glob('CIM2-*'))
            samples = [json.loads(s) for s in (run / 'samples.jsonl').read_text(encoding='utf-8-sig').splitlines()]
            self.assertGreaterEqual(len(samples), 5)
            self.assertTrue(any(s['game']['pid'] == target.pid for s in samples))
            self.assertTrue(any(s['game']['state'] == 'exited' for s in samples))
            self.assertTrue(all(s['memory']['commit_limit_bytes'] > 0 for s in samples))
            self.assertTrue(all(s['memory']['commit_total_bytes'] <= s['memory']['commit_limit_bytes'] for s in samples))
            elapsed = [s['elapsed_seconds'] for s in samples]
            self.assertEqual(elapsed, sorted(elapsed))
            self.assertIsNone(samples[0]['game']['cpu_percent_machine'])
            self.assertTrue(all(s['utc'].endswith('Z') for s in samples))
            self.assertTrue(samples[0]['counters']['warmup'])
            self.assertFalse(samples[-1]['counters']['warmup'])
            summary = json.loads((run / 'summary.json').read_text(encoding='utf-8-sig'))
            self.assertEqual(summary['conclusion'], 'requires_comparison_and_hardware_sensors')
            self.assertEqual(summary['label'], '同分辨率_开启')
            self.assertFalse(summary['hardware_effective_clocks_available'])
            self.assertTrue((run / 'SHA256.csv').exists())
            self.assertTrue((run / 'events.json').exists())
            self.assertGreater(summary['sample_count'], 0)

    def test_sensor_csv_snapshot_preserves_bytes(self):
        with tempfile.TemporaryDirectory(dir=TEMP_ROOT) as tmp:
            sensor = Path(tmp) / '硬件传感器.csv'
            payload = 'Date,Time,Core Effective Clock\r\n2026-11-13,12:00:00,900\r\n'.encode('utf-8-sig')
            sensor.write_bytes(payload)
            result = self.run_collector(tmp, '-DurationSeconds', 1, '-SkipInventory', '-NoZip', '-SensorLog', sensor)
            self.assertEqual(result.returncode, 0, result.stderr.decode(errors='replace'))
            run = next(Path(tmp).glob('CIM2-*'))
            self.assertEqual((run / 'hardware-sensors.csv').read_bytes(), payload)
            self.assertEqual(sensor.read_bytes(), payload)
            summary = json.loads((run / 'summary.json').read_text(encoding='utf-8-sig'))
            self.assertTrue(summary['hardware_sensor_csv_imported'])

    def test_missing_game_is_recorded_and_zip_contains_complete_evidence(self):
        import zipfile
        with tempfile.TemporaryDirectory(dir=TEMP_ROOT) as tmp:
            result = self.run_collector(tmp, '-DurationSeconds', 2, '-ProcessName', 'NoSuchCim2DiagnosticTarget', '-SkipInventory')
            self.assertEqual(result.returncode, 0, result.stderr.decode(errors='replace'))
            archive = next(Path(tmp).glob('*.zip'))
            with zipfile.ZipFile(archive) as z:
                self.assertTrue(any(n.endswith('/summary.json') for n in z.namelist()))
                self.assertTrue(any(n.endswith('/SHA256.csv') for n in z.namelist()))
            run = next(p for p in Path(tmp).glob('CIM2-*') if p.is_dir())
            first = json.loads((run / 'samples.jsonl').read_text(encoding='utf-8-sig').splitlines()[0])
            self.assertEqual(first['game']['state'], 'waiting')

    def test_invalid_duration_rejected_before_creating_capture(self):
        with tempfile.TemporaryDirectory(dir=TEMP_ROOT) as tmp:
            result = self.run_collector(tmp, '-DurationSeconds', -1, '-SkipInventory')
            self.assertNotEqual(result.returncode, 0)
            self.assertEqual(list(Path(tmp).iterdir()), [])

    def test_complete_mode_rejects_missing_hardware_before_game_run(self):
        with tempfile.TemporaryDirectory(dir=TEMP_ROOT) as tmp:
            result = self.run_collector(tmp, '-DurationSeconds', 1, '-SkipInventory', '-NoZip',
                                        '-RequireHardwareSensors', '-SensorLog', Path(tmp) / 'missing.csv')
            self.assertEqual(result.returncode, 3, result.stderr.decode(errors='replace'))
            run = next(Path(tmp).glob('CIM2-*'))
            summary = json.loads((run / 'summary.json').read_text(encoding='utf-8-sig'))
            self.assertEqual(summary['sample_count'], 0)
            self.assertEqual(summary['stop_reason'], 'hardware_preflight_failed')
            self.assertTrue((run / 'preflight.json').exists())

    def test_v2_expanded_capture_schema(self):
        with tempfile.TemporaryDirectory(dir=TEMP_ROOT) as tmp:
            result = self.run_collector(tmp, '-DurationSeconds', 2, '-SkipInventory', '-NoZip')
            self.assertEqual(result.returncode, 0, result.stderr.decode(errors='replace'))
            run = next(Path(tmp).glob('CIM2-*'))
            first = json.loads((run / 'samples.jsonl').read_text(encoding='utf-8-sig').splitlines()[0])
            self.assertIn('hardware', first)
            self.assertIn('coverage', first['hardware'])
            self.assertTrue((run / 'system-activity.jsonl').exists())
            self.assertTrue((run / 'trace-status.json').exists())
            availability = json.loads((run / 'counter-availability.json').read_text(encoding='utf-8-sig'))
            self.assertIn('processor_limit_percent', availability)
            self.assertIn('thermal_throttle_reasons', availability)

    def test_complete_mode_accepts_fresh_coverage_and_rejects_stale_rows(self):
        with tempfile.TemporaryDirectory(dir=TEMP_ROOT) as tmp:
            sensor = Path(tmp) / 'hardware.csv'
            header = 'Date,Time,Core Effective Clocks [MHz],CPU Package Power [W],CPU Package [°C]\n'
            now = datetime.now()
            sensor.write_text(header + now.strftime('%d.%m.%Y,%H:%M:%S') + ',1900,18,70\n', encoding='utf-8-sig')
            result = self.run_collector(tmp, '-DurationSeconds', 1, '-SkipInventory', '-NoZip',
                                        '-RequireHardwareSensors', '-SensorLog', sensor)
            self.assertEqual(result.returncode, 0, result.stderr.decode(errors='replace'))
            run = next(Path(tmp).glob('CIM2-*'))
            summary = json.loads((run / 'summary.json').read_text(encoding='utf-8-sig'))
            self.assertTrue(summary['hardware_effective_clocks_available'])
            self.assertGreater(summary['hardware_fresh_samples'], 0)
            sensor.write_text(header + (now-timedelta(hours=1)).strftime('%d.%m.%Y,%H:%M:%S') + ',1900,18,70\n', encoding='utf-8-sig')
            result = self.run_collector(tmp, '-DurationSeconds', 1, '-SkipInventory', '-NoZip',
                                        '-RequireHardwareSensors', '-SensorLog', sensor)
            self.assertEqual(result.returncode, 3, result.stderr.decode(errors='replace'))


if __name__ == '__main__':
    unittest.main()
