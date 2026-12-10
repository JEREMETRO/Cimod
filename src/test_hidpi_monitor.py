"""Run the production monitor math and read-only Win32 probe in x86 CLR."""
from pathlib import Path
import os
import subprocess

root = Path(__file__).resolve().parents[1]
out = root / 'jobs/test_workspace/hidpi-monitor'
out.mkdir(parents=True, exist_ok=True)
csc = Path(os.environ.get('WINDIR', 'C:/Windows')) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
sources = [root / 'src/runtime/HiDpiMonitor.cs', root / 'src/hidpi_monitor_harness.cs']
exe = out / 'hidpi-monitor-tests.exe'
subprocess.run([str(csc), '/nologo', '/platform:x86', '/optimize+', '/out:' + str(exe), *map(str, sources)], check=True)
subprocess.run([str(exe)], check=True, timeout=30)
managed = Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
subprocess.run([str(csc), '/nologo', '/noconfig', '/nostdlib+', '/target:library', '/platform:x86',
                '/reference:' + str(managed / 'mscorlib.dll'), '/reference:' + str(managed / 'System.dll'),
                '/out:' + str(out / 'HiDpiMonitor.Native.dll'), str(sources[0])], check=True)
print('PASS original game .NET 2 managed-reference compilation')
