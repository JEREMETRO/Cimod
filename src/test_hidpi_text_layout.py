"""Shared float text geometry, original Unity 4.3 / CLR2 references."""
from pathlib import Path
import os
import subprocess

root = Path(__file__).resolve().parents[1]
managed = Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
out = root / 'jobs/test_workspace/hidpi-text-layout'
out.mkdir(parents=True, exist_ok=True)
csc = Path(os.environ.get('WINDIR', 'C:/Windows')) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
sources = [root / 'src/runtime/HiDpiTextLayout.cs', root / 'src/hidpi_text_layout_harness.cs']
exe = out / 'hidpi-text-layout-tests.exe'
subprocess.run([str(csc), '/nologo', '/platform:x86', '/optimize+',
                '/out:' + str(exe), '/reference:' + str(managed / 'UnityEngine.dll'),
                *map(str, sources)], check=True)
Path(str(exe) + '.config').unlink(missing_ok=True)
subprocess.run([str(exe), str(managed)], check=True, timeout=30)
subprocess.run([str(csc), '/nologo', '/noconfig', '/nostdlib+', '/target:library', '/platform:x86', '/optimize+',
                '/out:' + str(out / 'HiDpiTextLayout.Native.dll'),
                *['/reference:' + str(managed / (name + '.dll')) for name in ('mscorlib', 'System', 'UnityEngine')],
                *map(str, sources)], check=True)
print('PASS original Unity 4.3 / CLR2 text layout compilation')
