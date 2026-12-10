"""Deterministic HWiNFO CSV reader tests; no sensor software is started."""
import base64
import csv
import datetime as dt
import io
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / 'tools/diagnostics/HardwareSensors.cs'
OUT = ROOT / 'jobs/test_workspace/surface-hardware-csv'
OUT.mkdir(parents=True, exist_ok=True)
CSC = Path(os.environ.get('WINDIR', 'C:/Windows')) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
HEADER = ['Date', 'Time', 'Core 0 Effective Clock [MHz]', 'CPU Package Power [W]',
          'CPU Package Temperature [°C]', 'Core 0 Effective Clock [MHz]',
          'GPU Power [W]', 'Thermal Throttling [Yes/No]', 'Frame Time [ms]', 'Unknown']


def stamp(offset=0):
    value = dt.datetime.now() + dt.timedelta(seconds=offset)
    return [value.strftime('%d.%m.%Y'), value.strftime('%H:%M:%S.%f')[:-3]]


def row(offset=0, *values):
    return stamp(offset) + list(values or ['2100.5', '14.25', '65.5', '2200', '7.2', 'No', '16.67', 'N/A'])


def table(rows, delimiter=','):
    text = io.StringIO(newline='')
    writer = csv.writer(text, delimiter=delimiter, lineterminator='\r\n')
    writer.writerows(rows)
    return text.getvalue()


def b64(data):
    return base64.b64encode(data).decode('ascii')


@unittest.skipUnless(os.name == 'nt', 'Windows PowerShell / .NET Framework')
class HardwareCsvTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.assert_source = SOURCE.is_file()
        if not cls.assert_source:
            return
        cls.assembly = OUT / 'HardwareSensors.Tests.dll'
        subprocess.run([str(CSC), '/nologo', '/langversion:5', '/target:library',
                        '/out:' + str(cls.assembly), str(SOURCE)], check=True, capture_output=True)

    def evaluate(self, data, body='$reader.Read() | ConvertTo-Json -Depth 12 -Compress'):
        self.assertTrue(self.assert_source, 'Hardware CSV reader must exist before hardware readings can be collected')
        with tempfile.TemporaryDirectory(prefix='csv-传感器-', dir=OUT) as temp:
            path = Path(temp) / 'sensors.csv'
            if data is not None:
                path.write_bytes(data)
            assembly = str(self.assembly).replace("'", "''")
            target = str(path).replace("'", "''")
            script = f"""$ErrorActionPreference='Stop'
[Console]::OutputEncoding=New-Object Text.UTF8Encoding($false)
Add-Type -Path '{assembly}'
$path='{target}'
$reader=New-Object Cim2Diagnostics.HardwareCsvReader($path)
try {{ {body} }} finally {{ $reader.Dispose() }}
"""
            result = subprocess.run(['powershell.exe', '-NoProfile', '-EncodedCommand',
                                     b64(script.encode('utf-16-le'))], capture_output=True, timeout=30)
            self.assertEqual(result.returncode, 0, result.stderr.decode(errors='replace'))
            return json.loads(result.stdout.decode('utf-8-sig'))

    def test_utf8_bom_duplicate_columns_and_coverage(self):
        result = self.evaluate(('\ufeff' + table([HEADER, row()])).encode('utf-8'))
        self.assertTrue(result['available'])
        self.assertFalse(result['stale'])
        self.assertEqual(result['rows_seen'], 1)
        self.assertEqual(result['header'], HEADER)
        self.assertEqual([v['index'] for v in result['readings']], list(range(2, 10)))
        self.assertEqual(result['readings'][0]['value'], 2100.5)
        self.assertEqual(result['readings'][0]['unit'], 'MHz')
        self.assertEqual(result['readings'][3]['value'], 2200)
        self.assertIs(result['readings'][5]['value'], False)
        self.assertIsNone(result['readings'][7]['value'])
        self.assertTrue(all(result['coverage'].values()))

    def test_semicolon_decimal_comma_quotes_and_chinese_booleans(self):
        header = ['日期', '时间', '核心 0 有效频率 [MHz]', 'CPU "封装"功率 [W]',
                  'CPU 封装温度 [°C]', 'GPU 功率 [W]', '热节流 [Yes/No]', '未知,字段']
        data = table([header, stamp() + ['2100,50', '12,25', '66,75', '8,5', '是', '未知']], ';')
        result = self.evaluate(data.encode('utf-8'))
        self.assertTrue(result['available'])
        self.assertEqual(result['header'], header)
        self.assertEqual(result['readings'][1]['raw'], '12,25')
        self.assertEqual(result['readings'][1]['value'], 12.25)
        self.assertIs(result['readings'][4]['value'], True)
        self.assertIsNone(result['readings'][5]['value'])
        for name in ('effective_clock', 'cpu_power', 'gpu_power', 'cpu_temperature', 'limit_flags'):
            self.assertTrue(result['coverage'][name], name)
        self.assertFalse(result['coverage']['frame_time'])

    def test_tab_and_system_ansi_fallback(self):
        result = self.evaluate(table([HEADER, row()], '\t').encode('mbcs'))
        self.assertTrue(result['available'])
        self.assertEqual(result['readings'][0]['value'], 2100.5)
        self.assertTrue(result['coverage']['cpu_temperature'])

    def test_partial_tail_cannot_refresh_stale_data_until_newline(self):
        data = table([HEADER, row(-120)]) + table([row()]).rstrip('\r\n')
        result = self.evaluate(data.encode('utf-8'), '''
$before=$reader.Read()
[IO.File]::AppendAllText($path,"`r`n",(New-Object Text.UTF8Encoding($false)))
$after=$reader.Read()
@{before=$before;after=$after} | ConvertTo-Json -Depth 12 -Compress''')
        self.assertTrue(result['before']['stale'])
        self.assertEqual(result['before']['rows_seen'], 1)
        self.assertFalse(result['after']['stale'])
        self.assertEqual(result['after']['rows_seen'], 2)

    def test_file_modification_time_does_not_make_old_rows_fresh(self):
        data = table([HEADER, row(-120)]).encode('utf-8')
        result = self.evaluate(data, '''
[IO.File]::SetLastWriteTimeUtc($path,[DateTime]::UtcNow)
$a=$reader.Read();$b=$reader.Read()
@{a=$a;b=$b} | ConvertTo-Json -Depth 12 -Compress''')
        self.assertTrue(result['a']['stale'])
        self.assertGreater(result['a']['age_seconds'], 100)
        self.assertEqual(result['b']['rows_seen'], 1)
        self.assertEqual(result['b']['source_timestamp'], result['a']['source_timestamp'])

    def test_invalid_timestamp_row_does_not_refresh_previous_valid_row(self):
        data = table([HEADER, row(-120), ['invalid', 'time'] + ['0'] * 8]).encode('utf-8')
        result = self.evaluate(data)
        self.assertTrue(result['stale'])
        self.assertGreater(result['age_seconds'], 100)
        self.assertEqual(result['readings'][0]['value'], 2100.5)

    def test_truncation_reinitializes_header_and_values(self):
        replacement = table([HEADER, row(0, '1000', '5', '50', '1000', '2', 'No', '20', '-')]).encode('utf-8')
        original = table([HEADER] + [row(-120)] * 30).encode('utf-8')
        result = self.evaluate(original, f'''
$before=$reader.Read()
[IO.File]::WriteAllBytes($path,[Convert]::FromBase64String('{b64(replacement)}'))
$after=$reader.Read()
@{{before=$before;after=$after}} | ConvertTo-Json -Depth 12 -Compress''')
        self.assertTrue(result['before']['stale'])
        self.assertFalse(result['after']['stale'])
        self.assertEqual(result['after']['rows_seen'], 1)
        self.assertEqual(result['after']['readings'][0]['value'], 1000)

    def test_overwrite_then_regrow_is_detected_by_content_anchor(self):
        replacement = table([HEADER, row(0, '1000', '5', '50', '1000', '2', 'No', '20', '-'),
                             row(0, '2000', '10', '60', '2000', '4', 'No', '10', '-')]).encode('utf-8')
        result = self.evaluate(table([HEADER, row(-120)]).encode('utf-8'), f'''
$before=$reader.Read()
[IO.File]::WriteAllBytes($path,[Convert]::FromBase64String('{b64(replacement)}'))
$after=$reader.Read()
@{{before=$before;after=$after}} | ConvertTo-Json -Depth 12 -Compress''')
        self.assertTrue(result['before']['stale'])
        self.assertFalse(result['after']['stale'])
        self.assertEqual(result['after']['rows_seen'], 2)
        self.assertEqual(result['after']['readings'][0]['value'], 2000)

    def test_large_existing_file_starts_at_recent_complete_tail_with_bounded_io(self):
        original = table([HEADER] + [row(-120)] * 25000 + [row()]).encode('utf-8')
        self.assertGreater(len(original), 1048576)
        result = self.evaluate(original)
        self.assertFalse(result['stale'])
        self.assertLessEqual(result['bytes_read'], 1048576 + 65536)
        self.assertEqual(result['readings'][0]['value'], 2100.5)

    def test_tail_start_inside_quoted_record_is_discarded_even_near_file_start(self):
        huge = row(-120)
        huge[-1] = 'x,' + 'a' * 1048676
        result = self.evaluate(table([HEADER, huge, row()]).encode('utf-8'))
        self.assertFalse(result['stale'])
        self.assertEqual(result['readings'][0]['value'], 2100.5)
        self.assertLessEqual(result['bytes_read'], 1048576 + 65536)

    def test_gpu_clock_and_configured_power_limit_do_not_satisfy_cpu_coverage(self):
        header = ['Date', 'Time', 'GPU Effective Clock [MHz]', 'CPU Package Power Limit [W]', 'CPU Temperature [°C]']
        result = self.evaluate(table([header, stamp() + ['1500', '28', '60']]).encode('utf-8'))
        self.assertFalse(result['coverage']['effective_clock'])
        self.assertFalse(result['coverage']['cpu_power'])
        self.assertTrue(result['coverage']['cpu_temperature'])

    def test_real_hwinfo_package_temperature_headers_and_unknown_limit_flag(self):
        for names in [
            ['Core Effective Clocks [MHz]', 'CPU Package Power [W]', 'CPU Package [°C]', 'Thermal Throttling [Yes/No]'],
            ['核心有效时钟 [MHz]', 'CPU封装功率 [W]', 'CPU封装 [°C]', '热节流 [Yes/No]'],
        ]:
            result = self.evaluate(table([['Date', 'Time'] + names, stamp() + ['2100', '12', '65', '未知']]).encode('utf-8'))
            for key in ('effective_clock', 'cpu_power', 'cpu_temperature'):
                self.assertTrue(result['coverage'][key], (names, key))
            self.assertFalse(result['coverage']['limit_flags'])
            self.assertIsNone(result['readings'][3]['value'])

    def test_read_error_does_not_advertise_cached_values_as_currently_available(self):
        result = self.evaluate(table([HEADER, row()]).encode('utf-8'), '''
$before=$reader.Read()
$locked=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None)
try {$after=$reader.Read()} finally {$locked.Dispose()}
@{before=$before;after=$after} | ConvertTo-Json -Depth 12 -Compress''')
        self.assertTrue(result['before']['available'])
        self.assertFalse(result['after']['available'])
        self.assertEqual(result['after']['issue'], 'read_error')

    def test_missing_header_oversize_header_unknown_values_and_future_time(self):
        missing = self.evaluate(None)
        self.assertFalse(missing['available'])
        self.assertEqual(missing['issue'], 'missing_file')
        missing_time = self.evaluate(table([['Date', 'CPU Package Power [W]'], ['13.11.2026', '20']]).encode('utf-8'))
        self.assertFalse(missing_time['available'])
        self.assertEqual(missing_time['issue'], 'missing_date_time_columns')
        oversize = self.evaluate(('Date,Time,' + 'a' * 66000 + '\n').encode('utf-8'))
        self.assertFalse(oversize['available'])
        self.assertEqual(oversize['issue'], 'header_too_large')
        unknown = self.evaluate(table([HEADER, stamp() + ['N/A'] * 8]).encode('utf-8'))
        self.assertFalse(any(unknown['coverage'].values()))
        self.assertTrue(all(v['value'] is None for v in unknown['readings']))
        future = self.evaluate(table([HEADER, row(3600)]).encode('utf-8'))
        self.assertTrue(future['stale'])
        self.assertEqual(future['issue'], 'future_timestamp')


if __name__ == '__main__':
    unittest.main()
