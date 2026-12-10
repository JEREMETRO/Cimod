"""Record exact original and installed CLR/IL contracts from the trusted baseline."""
from pathlib import Path
import sys
root=Path(__file__).resolve().parents[1];sys.path.insert(0,str(root/'src'))
import clr
clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from hidpi_patch import _snapshot,_install
a=AssemblyDefinition.ReadAssembly(str(root/'data/test_Assembly-CSharp.dll'))
try:
    native=_snapshot(a.MainModule)
    _install(a.MainModule)
    patched=_snapshot(a.MainModule)
    (root/'src/hidpi_hook_signatures.py').write_text('"""Generated native and patched NGUI contracts; review with runtime sources."""\nNATIVE = '+repr(native)+'\nPATCHED = '+repr(patched)+'\n',encoding='utf-8',newline='\n')
finally:a.Dispose()
print('HiDPI original/installed method and helper contracts generated')
