"""Freeze hook fingerprints from the trusted local original fixture."""
from pathlib import Path
import sys,clr
root=Path(__file__).resolve().parents[1];sys.path.insert(0,str(root/'src'))
clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from stage_transit_patch import fingerprint,method_shape,_targets,walk
a=AssemblyDefinition.ReadAssembly(str(root/'data/test_Assembly-CSharp.dll'))
try:
    signatures={str(m.FullName):fingerprint(m,native=True) for m,_ in _targets(a.MainModule)}
    shapes={str(m.FullName):method_shape(m,native=True) for m,_ in _targets(a.MainModule)}
    original_members={str(m.FullName):(fingerprint(m),method_shape(m)) for t in walk(a.MainModule.Types) for m in t.Methods if m.HasBody}
    from stage_transit_patch import _template,HELPER
    from runtime_import import merge_helper
    template,stream=_template()
    try:
        helper=merge_helper(a.MainModule,template,HELPER)
        access=tuple(str(f.Constant) for f in helper.Fields if str(f.Name).startswith('CIM2_Access_'))
        access_native={record.split('|')[1]:original_members[record.split('|')[1]] for record in access if record.startswith('M|')}
    finally:template.Dispose();stream.Dispose()
finally:a.Dispose()
(root/'src/stage_hook_signatures.py').write_text('"""Verified original native targets; branch widths normalized."""\nNATIVE = '+repr(signatures)+'\nNATIVE_SHAPE = '+repr(shapes)+'\nACCESS = '+repr(access)+'\nACCESS_NATIVE = '+repr(access_native)+'\n',encoding='utf-8')
print('verified native stage signatures written')
