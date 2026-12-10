"""Draw actual supported source-font glyphs inside their original outer boxes."""
from pathlib import Path
import os,subprocess,hashlib
root=Path(__file__).resolve().parents[1]
managed=Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
fixture=root/'data/fixtures/hidpi-original-fonts'
for name,digest in {'ui-font.bin': '8003241d3d9e366df993420dfe60f68b3f3c14f70e92c6fede8d3eca32ab8c68', 'hud-font.bin': 'fb2a2d84684907720724394716bed7420acc585c222f0c7fe95f585df740971e', 'ui.rgba': '6557d603dc014e57a3ab41fac9affba403198db14ce7fbfd1d3ae6247674949e', 'hud.rgba': '11810a6cf6fbbd5cdc39641b6bf35d52a2328280d40969abe398638d434202b8'}.items():
    assert hashlib.sha256((fixture/name).read_bytes()).hexdigest()==digest, 'Original font fixture identity changed: '+name
out=root/'jobs/test_workspace/hidpi-original-bounds';out.mkdir(parents=True,exist_ok=True)
csc=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'
sources=['HiDpiFont.cs','HiDpiFontLabelIdentity.cs','HiDpiMemory.cs','HiDpiInk.cs','HiDpiSpacing.cs','HiDpiTextLayout.cs','HiDpiLabelBounds.cs','HiDpiLineTitle.cs','HiDpiGlyph.cs','HiDpiDirectWrite.cs','HiDpiDraw.cs','HiDpiOrder.cs','HiDpiHud.cs']
exe=out/'bounds-tests.exe'
font_asset=root/'src/runtime/fonts/IBMPlexSans-Regular.ttf'
font_resource=f'/resource:{font_asset},CIM2.HiDPI.Font.IBMPlexSans-Regular.ttf,private'
subprocess.run([str(csc),'/nologo','/platform:x86','/out:'+str(exe),font_resource,*['/reference:'+str(root/'data/test_Assembly-CSharp.dll' if name=='Assembly-CSharp' else managed/(name+'.dll'))for name in ['UnityEngine','Assembly-CSharp']],*[str(root/'src/runtime'/name)for name in sources],str(root/'src/hidpi_original_bounds_harness.cs')],check=True)
subprocess.run([str(exe),str(managed),str(fixture)],check=True,timeout=90)
