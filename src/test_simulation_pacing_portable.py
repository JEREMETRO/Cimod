"""Compile the standalone pacer without any game/Unity references and exercise it."""
from pathlib import Path
import os
import subprocess
import tempfile
import unittest

ROOT=Path(__file__).resolve().parents[1]

class PortablePacingTests(unittest.TestCase):
    def test_standalone_clock_control(self):
        csc=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
        sources=ROOT/'tools/simulation_pacing'
        self.assertTrue((sources/'SimulationPacing.cs').is_file())
        workspace=ROOT/'jobs/test_workspace/simulation_pacing'
        workspace.mkdir(parents=True,exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='pacing-',dir=workspace) as folder:
            exe=Path(folder)/'PacingChecks.exe'
            build=subprocess.run([str(csc),'/nologo','/utf8output','/target:exe',f'/out:{exe}',str(sources/'SimulationPacing.cs'),str(sources/'PacingChecks.cs')],capture_output=True,text=True,encoding='utf-8',errors='replace')
            self.assertEqual(build.returncode,0,build.stdout+build.stderr)
            result=subprocess.run([str(exe)],capture_output=True,text=True)
            self.assertEqual(result.returncode,0,result.stdout+result.stderr)
            self.assertIn('PASS portable pacing checks=23',result.stdout)

if __name__=='__main__':unittest.main()
