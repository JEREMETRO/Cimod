"""Exercise independent HWND, async resolution and render-buffer state without a game."""
from pathlib import Path
import os
import subprocess

root = Path(__file__).resolve().parents[1]
out = root / 'jobs/test_workspace/hidpi-window'
out.mkdir(parents=True, exist_ok=True)
csc = Path(os.environ.get('WINDIR', 'C:/Windows')) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
exe = out / 'hidpi-window-tests.exe'
subprocess.run([str(csc), '/nologo', '/define:HIDPI_WINDOW_TEST', '/platform:x86', '/out:' + str(exe),
                str(root / 'src/runtime/HiDpiWindow.cs'), str(root / 'src/hidpi_window_harness.cs')], check=True)
subprocess.run([str(exe)], check=True, timeout=30)
managed = Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
subprocess.run([str(csc), '/nologo', '/noconfig', '/nostdlib+', '/target:library', '/platform:x86',
                *['/reference:' + str(managed / (name + '.dll')) for name in ('mscorlib', 'System', 'UnityEngine')],
                '/reference:' + str(root / 'data/test_Assembly-CSharp.dll'),
                '/out:' + str(out / 'HiDpiWindow.Native.dll'),
                str(root / 'src/runtime/HiDpiWindow.cs'), str(root / 'src/runtime/HiDpiMonitor.cs')], check=True)
print('PASS original CLR2 window helper compilation')
