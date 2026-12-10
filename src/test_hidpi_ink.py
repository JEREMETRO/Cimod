"""Pure original-atlas ink geometry plus original Unity 4.3 / CLR2 build."""
from pathlib import Path
import os
import subprocess

root = Path(__file__).resolve().parents[1]
managed = Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
out = root / 'jobs/test_workspace/hidpi-ink'
out.mkdir(parents=True, exist_ok=True)
csc = Path(os.environ.get('WINDIR', 'C:/Windows')) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
sources = [root / 'src/runtime/HiDpiInk.cs', root / 'src/hidpi_ink_harness.cs']
references = ['/reference:' + str(managed / (name + '.dll')) for name in ('UnityEngine', 'Assembly-CSharp')]
exe = out / 'hidpi-ink-tests.exe'
subprocess.run([str(csc), '/nologo', '/platform:x86', '/optimize+', '/out:' + str(exe), *references, *map(str, sources)], check=True)
subprocess.run([str(exe), str(managed)], check=True, timeout=30)
subprocess.run([str(csc), '/nologo', '/noconfig', '/nostdlib+', '/target:library', '/platform:x86', '/optimize+',
                '/out:' + str(out / 'HiDpiInk.Native.dll'),
                *['/reference:' + str(managed / (name + '.dll')) for name in ('mscorlib', 'System')],
                *references, *map(str, sources)], check=True)
print('PASS original Unity 4.3 / CLR2 ink compilation')
