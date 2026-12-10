"""Execute genuine original/patched OnFill with the original Unity managed math."""
from pathlib import Path
import hashlib
import json
import os
import shutil
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'jobs/minimap-display-20261104/regression'
UNITY = (Path(os.environ['CIM2_MANAGED_ROOT']) / 'UnityEngine.dll'
         if os.environ.get('CIM2_MANAGED_ROOT') else ROOT / 'data/UnityEngine.dll')
if not UNITY.is_file():
    UNITY = ROOT / 'jobs/hidpi-20261026/game/CIM2_Data/Managed/UnityEngine.dll'
if not UNITY.is_file():
    raise FileNotFoundError('Set CIM2_MANAGED_ROOT to a local game Managed directory containing UnityEngine.dll')
sys.path.insert(0, str(ROOT / 'src'))
import clr
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from object_display_patch import set_enabled


def run_case(name, patched, small_only=False):
    directory = OUT / name
    directory.mkdir(parents=True, exist_ok=True)
    target = directory / 'Assembly-CSharp.dll'
    assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
    try:
        if patched:
            set_enabled(assembly.MainModule, True)
        assembly.Write(str(target))
    finally:
        assembly.Dispose()
    shutil.copyfile(UNITY, directory / 'UnityEngine.dll')
    exe = directory / 'harness.exe'
    build = subprocess.run([
        'C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe', '/nologo', '/target:exe',
        '/out:' + str(exe), '/r:' + str(target), '/r:' + str(directory / 'UnityEngine.dll'),
        str(ROOT / 'src/minimap_line_harness.cs')], capture_output=True)
    assert build.returncode == 0, build.stdout + build.stderr
    command = [str(exe), str(directory / 'small.bin')]
    if small_only:
        command.append('--small')
    result = subprocess.run(command, capture_output=True)
    log = (result.stdout + result.stderr).decode('utf-8', errors='replace')
    (OUT / (name + '.log')).write_text(log, encoding='utf-8')
    print(result.stdout.decode('ascii', errors='replace').strip())
    return directory, result


if __name__ == '__main__':
    OUT.mkdir(parents=True, exist_ok=True)
    if '--original' in sys.argv:
        _, result = run_case('original-red', False)
        # Deliberately RED against the real original method, not a Python model.
        assert result.returncode == 0, result.stderr.decode('utf-8', errors='replace')
    else:
        original, result = run_case('original-small', False, True)
        assert result.returncode == 0, result.stderr
        fixed, result = run_case('fixed', True)
        assert result.returncode == 0, result.stderr
        assert (original / 'small.bin').read_bytes() == (fixed / 'small.bin').read_bytes(), 'small geometry changed'
        report = {
            'method': 'actual original/patched MapLinesWidget.OnFill via CLR reflection',
            'unity_math': 'original UnityEngine.dll, no substituted math/Unity contracts',
            'original_dll_sha256': hashlib.sha256((ROOT / 'data/test_Assembly-CSharp.dll').read_bytes()).hexdigest(),
            'unity_dll_sha256': hashlib.sha256(UNITY.read_bytes()).hexdigest(),
            'patch_source_sha256': hashlib.sha256((ROOT / 'src/object_display_patch.py').read_bytes()).hexdigest(),
            'fixed_dll_sha256': hashlib.sha256((fixed / 'Assembly-CSharp.dll').read_bytes()).hexdigest(),
            'harness_sha256': hashlib.sha256((ROOT / 'src/minimap_line_harness.cs').read_bytes()).hexdigest(),
            'small_geometry_identical': True,
            'pressure_vertices': [60000, 60004, 70000, 140004],
            'gpu_or_native_game_acceptance': False,
        }
        (OUT / 'runtime-results.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
        print('Minimap real OnFill: full pressure streams, filters and exact original small geometry passed')
