"""Viewport changes synchronize native projection before cached label sampling."""
from pathlib import Path
import os
import subprocess

root = Path(__file__).resolve().parents[1]
out = root / 'jobs/test_workspace/hidpi-viewport'
out.mkdir(parents=True, exist_ok=True)
csc = Path(os.environ.get('WINDIR', 'C:/Windows')) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
exe = out / 'viewport-tests.exe'
subprocess.run([
    str(csc), '/nologo', '/platform:x86', '/out:' + str(exe),
    str(root / 'src/runtime/HiDpiViewport.cs'),
    str(root / 'src/hidpi_viewport_harness.cs'),
], check=True)
subprocess.run([str(exe)], check=True, timeout=30)
