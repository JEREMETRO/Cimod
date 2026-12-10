"""Compare actual source against the native iterator with real Unity 4.3 math."""
from pathlib import Path
import os,shutil,subprocess
root=Path(__file__).resolve().parents[1]
out=root/'jobs/test_workspace/hidpi-geometry';out.mkdir(parents=True,exist_ok=True)
managed=Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
shutil.copy2(managed/'UnityEngine.dll',out/'UnityEngine.dll')
shutil.copy2(root/'data/test_Assembly-CSharp.dll',out/'Assembly-CSharp.dll')
exe=out/'geometry-tests.exe'
subprocess.run([str(Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'),
    '/nologo','/optimize+','/out:'+str(exe),'/reference:'+str(out/'UnityEngine.dll'),
    '/reference:'+str(out/'Assembly-CSharp.dll'),str(root/'src/hidpi_geometry_harness.cs'),
    str(root/'src/runtime/HiDpiGeometry.cs')],check=True)
subprocess.run([str(exe)],cwd=out,check=True,timeout=30)
