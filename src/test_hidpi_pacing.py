"""Pacing policy/lifecycle plus original Unity4.3 CLR2 API compatibility."""
from pathlib import Path
import os
import subprocess

root=Path(__file__).resolve().parents[1]
out=root/'jobs/test_workspace/hidpi-pacing';out.mkdir(parents=True,exist_ok=True)
csc=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'
helper=root/'src/runtime/HiDpiPacing.cs'
exe=out/'pacing-checks.exe'
subprocess.run([str(csc),'/nologo','/out:'+str(exe),str(helper),str(root/'src/hidpi_pacing_harness.cs')],check=True)
subprocess.run([str(exe)],check=True,timeout=30)
managed=Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
stub=out/'active.cs';stub.write_text('public static partial class CIM2HiDpiV1 { internal static bool HiDpiActive(){return true;} internal static int FramePacingRefreshRate(){return 0;} }')
subprocess.run([str(csc),'/nologo','/noconfig','/nostdlib+','/target:library','/out:'+str(out/'Pacing.Native.dll'),
                *['/reference:'+str(managed/(n+'.dll')) for n in ('mscorlib','System','UnityEngine')],str(helper),str(stub)],check=True)
print('PASS original Unity4.3/CLR2 pacing compile')
