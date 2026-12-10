"""Run actual order helper against native NGUI lifetime behavior and CLR2 refs."""
from pathlib import Path
import os
import subprocess

root = Path(__file__).resolve().parents[1]
out = root / 'jobs/test_workspace/hidpi-order'
out.mkdir(parents=True, exist_ok=True)
csc = Path(os.environ.get('WINDIR', 'C:/Windows')) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
exe = out / 'order-lifetime-tests.exe'
subprocess.run([str(csc), '/nologo', '/out:' + str(exe),
                str(root / 'src/hidpi_order_harness.cs'),
                str(root / 'src/runtime/HiDpiOrder.cs')], check=True)
subprocess.run([str(exe)], check=True, timeout=30)

managed = Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
identity_source = root / 'src/runtime/HiDpiFontLabelIdentity.cs'
subprocess.run([str(csc), '/nologo', '/noconfig', '/nostdlib+', '/target:library',
                '/platform:x86', '/optimize+', '/out:' + str(out / 'HiDpiOrder.Native.dll'),
                *['/reference:' + str(managed / (name + '.dll'))
                  for name in ('mscorlib', 'System', 'UnityEngine')],
                '/reference:' + str(root / 'data/test_Assembly-CSharp.dll'), str(identity_source),
                *[str(root / 'src/runtime' / name) for name in
                  ('HiDpiMonitor.cs', 'HiDpiRuntime.cs','HiDpiPacing.cs','HiDpiWindow.cs', 'HiDpiSettings.cs','HiDpiViewport.cs', 'HiDpiFont.cs','HiDpiMemory.cs', 'HiDpiInk.cs','HiDpiSpacing.cs','HiDpiTextLayout.cs','HiDpiLabelBounds.cs','HiDpiLineTitle.cs',
                   'HiDpiGlyph.cs','HiDpiDirectWrite.cs','HiDpiDraw.cs', 'HiDpiOrder.cs', 'HiDpiHud.cs')]], check=True)
print('PASS original Unity 4.3 / CLR2 order compilation')
