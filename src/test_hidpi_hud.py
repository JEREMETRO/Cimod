"""HUD composite contracts including late-panel texture/mesh generation safety.

Real Unity/CLR compilation and native rendering are checked separately.
"""
from pathlib import Path
import os
import subprocess

root=Path(__file__).resolve().parents[1]
out=root/'jobs/test_workspace/hidpi-hud'
out.mkdir(parents=True,exist_ok=True)
csc=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'
exe=out/'hud-atlas-tests.exe'
identity_source=root/'src/runtime/HiDpiFontLabelIdentity.cs'
subprocess.run([str(csc),'/nologo','/out:'+str(exe),
                str(root/'src/hidpi_hud_harness.cs'),str(root/'src/runtime/HiDpiHud.cs'),str(identity_source)],check=True)
subprocess.run([str(exe)],check=True,timeout=30)
