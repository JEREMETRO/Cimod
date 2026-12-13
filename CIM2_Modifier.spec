# PyInstaller build recipe for the Qt Widgets product, not the UI probe.
# Game files are deliberately not bundled; the user selects a test copy/runtime file.
from pathlib import Path
import hashlib
from PyInstaller.utils.hooks import collect_submodules

root = Path(SPECPATH)
cecil_dll = str(root / "data" / "Mono.Cecil" / "lib" / "net40" / "Mono.Cecil.dll")
branding = root / "src" / "ui" / "assets" / "branding"
brand_files = ('modifier-symbol.svg', 'modifier-symbol-16.svg',
               'modifier-symbol-20.svg', 'modifier-symbol-24.svg', 'modifier.ico',
               'checkmark.svg', 'dropdown-chevron.svg')

runtime_namespace = {}
exec((root / 'src/runtime64_contract.py').read_text(encoding='utf-8'), runtime_namespace)
runtime64 = root / 'data/runtime64'
runtime_hash = runtime_namespace['MANIFEST_SHA256']
runtime_data = []
if runtime_hash is not None:
    manifest = runtime64 / 'manifest.json'
    if not manifest.is_file() or hashlib.sha256(manifest.read_bytes()).hexdigest() != runtime_hash:
        raise RuntimeError('请先准备匹配的64位运行文件。')
    runtime_data = [(str(runtime64), 'data/runtime64')]

hiddenimports = collect_submodules("dncil") + collect_submodules("dnfile") + ['clr', 'pythonnet']

a = Analysis(
    [str(root / "CIM2_Modifier.py")],
    pathex=[str(root / "src")],
    binaries=[],
    datas=[(cecil_dll, "data/Mono.Cecil/lib/net40"), (str(root / "VERSION"), ".")]
          + [(str(branding / name), 'src/ui/assets/branding') for name in brand_files] + runtime_data,
    hiddenimports=hiddenimports,
    hookspath=[],
    hooksconfig={},
    runtime_hooks=[],
    excludes=['PySide6.QtNetwork', 'PySide6.QtQml', 'PySide6.QtQuick',
              'PySide6.QtQuickWidgets', 'PySide6.QtWebEngineCore',
              'PySide6.QtWebEngineWidgets', 'PySide6.QtWebEngineQuick',
              'PySide6.QtTest', 'tkinter', '_tkinter'],
    noarchive=False,
)
# Hook analysis collects unused platforms/codecs before resolving their native
# dependencies. Keep the product's Windows raster, SVG and runtime ICO consumers.
# qico is required provisionally; only actual frozen decoding can justify pruning.
allowed_plugins = {
    'pyside6/plugins/platforms/qwindows.dll',
    'pyside6/plugins/styles/qmodernwindowsstyle.dll',
    'pyside6/plugins/imageformats/qsvg.dll',
    'pyside6/plugins/iconengines/qsvgicon.dll',
    'pyside6/plugins/imageformats/qico.dll',
}

def keep_binary(entry):
    destination = entry[0].replace('\\', '/').lower()
    source = entry[1].replace('\\', '/').lower()
    # Analysis classifies native payload DLLs as binaries. They are verified
    # game assets, including the game's Plugins folder, not Qt plugins.
    if destination.startswith('data/runtime64/'):
        return True
    if '/plugins/' in destination and destination not in allowed_plugins:
        return False
    # Removed TUIO was the native Network consumer in the verified stack.
    # The product uses only Core/Gui/Widgets/Svg; audit the real graph at build.
    if destination.rsplit('/', 1)[-1] in {'qt6network.dll', 'opengl32sw.dll'}:
        return False
    # Host Poppler ICU has suffixed exports incompatible with Windows Qt's
    # system ICU API. Preserve Windows system dependencies, never vendor Poppler.
    return '/poppler/' not in source

a.binaries = [entry for entry in a.binaries if keep_binary(entry)]
a.datas = [entry for entry in a.datas
           if '/translations/' not in entry[0].replace('\\', '/').lower()
           or entry[0].replace('\\', '/').lower().endswith('/qtbase_zh_cn.qm')]
pyz = PYZ(a.pure)
exe = EXE(
    pyz,
    a.scripts,
    a.binaries,
    a.datas,
    [],
    name="Cimod",
    debug=False,
    bootloader_ignore_signals=False,
    strip=False,
    upx=False,
    console=False,
    disable_windowed_traceback=False,
    icon=str(branding / 'modifier.ico'),
    manifest='<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0"><assemblyIdentity version="1.0.0.0" processorArchitecture="*" name="CIM2.Modifier" type="win32"/><application xmlns="urn:schemas-microsoft-com:asm.v3"><windowsSettings><dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness><longPathAware xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">true</longPathAware></windowsSettings></application></assembly>',
)
