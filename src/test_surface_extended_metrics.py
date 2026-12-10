"""Native correlation and deterministic trigger contracts (no WPR recording)."""
import base64
import json
import os
from pathlib import Path
import subprocess
import unittest

ROOT = Path(__file__).resolve().parents[1]

@unittest.skipUnless(os.name == 'nt', 'Windows')
class ExtendedTests(unittest.TestCase):
    def test_native_summary_and_incident_gates(self):
        source = ROOT / 'tools/diagnostics'
        command = f"""$ErrorActionPreference='Stop'
Add-Type -Path @('{source / 'SurfaceMetrics.cs'}','{source / 'ExtendedMetrics.cs'}')
$sampler = New-Object Cim2Diagnostics.ExtendedSampler
try {{
 $sample = $sampler.Sample($PID)
 $map = [Cim2Diagnostics.ExtendedSampler]::MemoryMap($PID)
 $wrong = [Cim2Diagnostics.ExtendedSampler]::MemoryMap($PID, '1900-01-01T00:00:00.0000000Z')
 $d = New-Object Cim2Diagnostics.IncidentDetector
 $checks = @()
 $checks += ($null -eq $d.Observe(0,$true,$true,25,80,95,2100))
 foreach($s in 90..93) {{ $checks += ($null -eq $d.Observe($s,$true,$true,25,80,95,2100)) }}
 $checks += ('busy_foreground_low_performance_proxy' -eq $d.Observe(94,$true,$true,25,80,95,2100))
 foreach($s in 100..110) {{ $checks += ($null -eq $d.Observe($s,$true,$true,25,80,95,2100)) }}
 foreach($s in 400..410) {{ $checks += ($null -eq $d.Observe($s,$true,$false,25,80,95,2100)) }}
 $idle = New-Object Cim2Diagnostics.IncidentDetector
 $idle.Observe(0,$true,$true,1,20,10,2100) | Out-Null
 foreach($s in 100..110) {{ $checks += ($null -eq $idle.Observe($s,$true,$true,1,20,10,2100)) }}
 @{{checks=$checks; sample=$sample; memory=$map; wrong_identity=$wrong; availability=$sampler.Availability()}} | ConvertTo-Json -Depth 12 -Compress
}} finally {{ $sampler.Dispose() }}
"""
        result = subprocess.run(['powershell.exe', '-NoProfile', '-EncodedCommand',
                                 base64.b64encode(command.encode('utf-16-le')).decode()], capture_output=True, timeout=40)
        self.assertEqual(result.returncode, 0, result.stderr.decode(errors='replace'))
        data = json.loads(result.stdout)
        self.assertTrue(all(data['checks']))
        self.assertIn('top_processes', data['sample'])
        self.assertIn('game_threads', data['sample'])
        self.assertIn('power_policy', data['sample'])
        # Some restricted hosts deny virtual address queries; retain that as unavailable.
        self.assertTrue('largest_free_region_bytes' in data['memory'] or 'error' in data['memory'])
        self.assertIn('system_gpu_engines', data['availability'])
        self.assertIn(data['wrong_identity'].get('error'), ('process_identity_changed', 'process_query_unavailable'))

if __name__ == '__main__':
    unittest.main()
