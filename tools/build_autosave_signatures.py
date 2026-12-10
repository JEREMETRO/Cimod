"""Generate autosave integrity contracts only from the trusted original DLL."""
from pathlib import Path
import hashlib,sys,clr
root=Path(__file__).resolve().parents[1];sys.path.insert(0,str(root/'src'))
clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition,FieldReference,MethodReference
from autosave_patch import _targets,fingerprint,method_shape,_template,HELPER,_helper_snapshot,_type_ref,walk,_prime,field_shape,type_header
from runtime_import import merge_helper
source=root/'data/test_Assembly-CSharp.dll'
assert hashlib.sha256(source.read_bytes()).hexdigest().upper()=='2BD1CA1353C228FBBCC04DF2355D9CBC545F29DDD06EC1C10A6DD62D7BFDA4D2'
a=AssemblyDefinition.ReadAssembly(str(source))
try:
 module=a.MainModule;_prime(module);types={str(t.FullName):t for t in walk(module.Types)}
 native={str(m.FullName):fingerprint(m) for m in _targets(module)}
 shapes={str(m.FullName):method_shape(m) for m in _targets(module)}
 template,stream=_template()
 try:helper=merge_helper(module,template,HELPER)
 finally:template.Dispose();stream.Dispose()
 assert not any(str(f.Name).startswith('CIM2_Access_') for f in helper.Fields)
 snapshot=_helper_snapshot(helper);fields={};methods={};owners={str(m.DeclaringType.FullName) for m in _targets(module)}
 for t in walk([helper]):
  for m in t.Methods:
   for i in m.Body.Instructions:
    o=i.Operand
    if not isinstance(o,(FieldReference,MethodReference)):continue
    owner=types.get(str(o.DeclaringType.FullName))
    if owner is None:continue
    owners.add(str(owner.FullName))
    candidates=([o.FieldType] if isinstance(o,FieldReference) else [o.ReturnType]+[p.ParameterType for p in o.Parameters])
    owners.update(str(t.FullName) for t in candidates if str(t.FullName) in types)
    if isinstance(o,FieldReference):
     f=next(f for f in owner.Fields if str(f.Name)==str(o.Name));fields[str(owner.FullName)+'::'+str(f.Name)]=field_shape(f)
    else:
     target=next(m for m in owner.Methods if str(m.FullName)==str(o.FullName))
     if str(target.FullName) not in native:methods[str(target.FullName)]=(fingerprint(target),method_shape(target))
 field=next(f for f in types['GameState'].Fields if str(f.Name)=='m_originalMapName')
 fields['GameState::m_originalMapName']=field_shape(field)
 field=next(f for f in types['CameraController'].Fields if str(f.Name)=='m_gameState')
 fields['CameraController::m_gameState']=field_shape(field)
 headers={name:type_header(types[name]) for name in sorted(owners)}
finally:a.Dispose()
(root/'src/autosave_hook_signatures.py').write_text('"""Generated from trusted original native IL and reviewed merged template."""\nNATIVE = '+repr(native)+'\nNATIVE_SHAPE = '+repr(shapes)+'\nHELPER_SNAPSHOT = '+repr(snapshot)+'\nACCESS_FIELDS = '+repr(fields)+'\nACCESS_METHODS = '+repr(methods)+'\nNATIVE_TYPES = '+repr(headers)+'\n',encoding='utf-8',newline='\n')
print('autosave trusted hook signatures generated')
