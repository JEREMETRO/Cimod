from pathlib import Path
import os,subprocess
root=Path(__file__).resolve().parents[1]
out=root/'jobs/test_workspace/hidpi-spacing';out.mkdir(parents=True,exist_ok=True)
csc=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'
exe=out/'spacing-tests.exe'
sources=[root/'src/runtime/HiDpiSpacing.cs',root/'src/runtime/HiDpiTextLayout.cs',root/'src/hidpi_spacing_harness.cs']
subprocess.run([str(csc),'/nologo','/out:'+str(exe),*map(str,sources)],check=True)
subprocess.run([str(exe)],check=True,timeout=30)
