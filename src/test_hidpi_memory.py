"""Exercise scene metadata ownership with real cache declarations, without Unity."""
from pathlib import Path
import os
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'jobs/test_workspace/hidpi-memory'
OUT.mkdir(parents=True, exist_ok=True)
CSC = Path(os.environ.get('WINDIR', 'C:/Windows')) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'


def metadata_declarations():
    """Use production metadata types/tables rather than replicas in the harness."""
    def extract(filename, declaration, table=None):
        text = (ROOT / 'src/runtime' / filename).read_text(encoding='utf-8-sig')
        start = text.index(declaration)
        opening = text.index('{', start)
        depth = 1
        end = opening + 1
        while depth:
            depth += (text[end] == '{') - (text[end] == '}')
            end += 1
        result = [text[start:end]]
        if table is not None:
            result.append(next(line.strip() for line in text.splitlines() if ' ' + table + '=' in line))
        return result

    declarations = []
    for filename, declaration, table in (
        ('HiDpiTextLayout.cs', 'internal struct FontLayoutMetric', None),
        ('HiDpiSpacing.cs', 'internal sealed class FontNaturalCache', 'HiDpiNaturalFonts'),
        ('HiDpiInk.cs', 'internal sealed class FontInkUse', 'HiDpiFontInk'),
        ('HiDpiFont.cs', 'internal sealed class FontScaleUse', 'HiDpiFontScales'),
    ):
        declarations.extend(extract(filename, declaration, table))
    return ('using System.Collections; using System.Collections.Generic; using UnityEngine;\n'
            'public static partial class CIM2HiDpiV1 {\n' + '\n'.join(declarations) + '\n}\n')


metadata = OUT / 'production-metadata.cs'
metadata.write_text(metadata_declarations(), encoding='utf-8')
sources = [ROOT / 'src/hidpi_memory_harness.cs', metadata]
runtime = ROOT / 'src/runtime/HiDpiMemory.cs'
clocked = OUT / 'memory-clocked.cs'
if '--baseline' in sys.argv or not runtime.is_file():
    clocked.write_text('public static partial class CIM2HiDpiV1 {'
                       'internal static void FontMemoryTick() {}'
                       'internal static void FontMemoryClear() {} }', encoding='utf-8')
else:
    text = runtime.read_text(encoding='utf-8-sig')
    assert text.count('Environment.TickCount') == 1, 'Clock boundary changed: review deterministic fixture'
    # Only the clock is replaced; no production cleanup branch is altered.
    clocked.write_text(text.replace('Environment.TickCount', 'MemoryClock.TickCount'), encoding='utf-8')
sources.append(clocked)
for suffix, references in [('framework', None), ('clr2', Path(
        'D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed'))]:
    exe = OUT / ('hidpi-memory-' + suffix + '.exe')
    options = [] if references is None else [
        '/noconfig', '/nostdlib+', '/platform:x86',
        *['/reference:' + str(references / (name + '.dll')) for name in ('mscorlib', 'System')],
    ]
    subprocess.run([str(CSC), '/nologo', *options, '/out:' + str(exe), *map(str, sources)], check=True)
    subprocess.run([str(exe)], check=True, timeout=30)
    print('PASS metadata cleanup ' + suffix)
