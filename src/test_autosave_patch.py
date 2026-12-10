"""Real trusted-DLL installation and integrity regression tests."""
from pathlib import Path
import sys
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'src'))
import clr
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from autosave_patch import read_autosave,configure_autosave,remove_autosave
from autosave_editor import DEFAULT_SETTINGS

def test_roundtrip():
 a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
 try:
  assert read_autosave(a.MainModule)==DEFAULT_SETTINGS
  settings=dict(DEFAULT_SETTINGS,quicksave_enabled=True,interval_minutes=7,daily_enabled=True,city_name='秋山市',daily_directory='D:\\城市 存档')
  assert configure_autosave(a.MainModule,settings)
  assert read_autosave(a.MainModule)==settings
  assert not configure_autosave(a.MainModule,settings)
  assert remove_autosave(a.MainModule)
  assert read_autosave(a.MainModule)==DEFAULT_SETTINGS
 finally:a.Dispose()
def test_unknown_sibling():
 from Mono.Cecil import TypeDefinition,TypeAttributes
 a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
 try:
  configure_autosave(a.MainModule,DEFAULT_SETTINGS)
  a.MainModule.Types.Add(TypeDefinition('', 'CIM2AutosaveV1Unexpected',TypeAttributes.Public,a.MainModule.TypeSystem.Object))
  try:read_autosave(a.MainModule)
  except RuntimeError:return
  raise AssertionError('unknown helper sibling accepted')
 finally:a.Dispose()

def test_external_game_state_scope():
 from Mono.Cecil import TypeReference,AssemblyNameReference
 from System import Version
 a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
 try:
  configure_autosave(a.MainModule,DEFAULT_SETTINGS)
  helper=next(t for t in a.MainModule.Types if str(t.Name)=='CIM2AutosaveV1')
  method=next(m for m in helper.Methods if str(m.Name)=='Tick')
  scope=AssemblyNameReference('UntrustedGame',Version(1,0,0,0))
  method.Parameters[0].ParameterType=TypeReference('','GameState',a.MainModule,scope)
  try:read_autosave(a.MainModule)
  except RuntimeError:return
  raise AssertionError('external same-name GameState scope accepted')
 finally:a.Dispose()

def test_native_type_header():
 a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
 try:
  configure_autosave(a.MainModule,DEFAULT_SETTINGS)
  next(t for t in a.MainModule.Types if str(t.FullName)=='GameState').BaseType=a.MainModule.TypeSystem.Object
  try:read_autosave(a.MainModule)
  except RuntimeError:return
  raise AssertionError('forged native GameState base type accepted')
 finally:a.Dispose()

def test_serialization_and_integrity():
 import json,hashlib
 from Mono.Cecil import MethodDefinition,MethodAttributes,TypeReference,AssemblyNameReference,MethodReference,ParameterDefinition
 from Mono.Cecil.Cil import Instruction as I,OpCodes as O
 from System import Int32,Version
 from autosave_patch import _targets,_prime,fingerprint,method_shape,walk,HELPER,GETTERS,BEGIN
 from stage_transit_patch import fingerprint as body_fingerprint,method_shape as body_shape
 from autosave_runtime_blob import SOURCE_SHA256
 out=ROOT/'jobs/test_workspace/autosave-patch';out.mkdir(parents=True,exist_ok=True)
 source=ROOT/'data/test_Assembly-CSharp.dll'
 a=AssemblyDefinition.ReadAssembly(str(source))
 def snapshot(module):
  _prime(module)
  return {str(m.FullName):(body_fingerprint(m),body_shape(m)) for t in walk(module.Types) for m in t.Methods if m.HasBody and not str(t.FullName).startswith(HELPER)}
 try:
  before=snapshot(a.MainModule)
  target_names={str(m.FullName) for m in _targets(a.MainModule)}
  cfg=dict(DEFAULT_SETTINGS,quicksave_enabled=True,daily_enabled=True,interval_minutes=13,city_name='秋山市',daily_directory='D:\\中文 存档')
  configure_autosave(a.MainModule,cfg)
  installed=snapshot(a.MainModule)
  assert {k:v for k,v in before.items() if k not in target_names}=={k:v for k,v in installed.items() if k not in target_names},'non-own native IL or metadata changed'
  patched=out/'installed.dll';a.Write(str(patched))
 finally:a.Dispose()
 a=AssemblyDefinition.ReadAssembly(str(patched))
 try:
  assert read_autosave(a.MainModule)==cfg
  assert not configure_autosave(a.MainModule,cfg)
  disabled=dict(cfg,quicksave_enabled=False,daily_enabled=False)
  assert configure_autosave(a.MainModule,disabled)
  assert read_autosave(a.MainModule)==disabled
  assert any(str(t.FullName)==HELPER for t in a.MainModule.Types),'disabled settings removed'
  assert remove_autosave(a.MainModule)
  assert not remove_autosave(a.MainModule)
  assert snapshot(a.MainModule)==before,'uninstall did not restore exact native IL and CLR shape'
  clean=out/'removed.dll';a.Write(str(clean))
 finally:a.Dispose()
 a=AssemblyDefinition.ReadAssembly(str(clean))
 try:assert snapshot(a.MainModule)==before;assert read_autosave(a.MainModule)==DEFAULT_SETTINGS
 finally:a.Dispose()
 rejected=[]
 def reject(label,mutation):
  a=AssemblyDefinition.ReadAssembly(str(patched))
  try:
   module=a.MainModule;helper=next(t for t in module.Types if str(t.FullName)==HELPER)
   mutation(module,helper)
   for action in (lambda:read_autosave(module),):
    try:action()
    except (RuntimeError,ValueError):pass
    else:raise AssertionError('accepted corrupt '+label)
   rejected.append(label)
  finally:a.Dispose()
 def getter_bool(module,h):
  m=next(m for m in h.Methods if str(m.Name)=='QuickEnabled');m.Body.Instructions[0].OpCode=O.Ldc_I4_2
 reject('boolean out of range',getter_bool)
 def getter_text(module,h):
  m=next(m for m in h.Methods if str(m.Name)=='CityName');m.Body.Instructions[0].OpCode=O.Ldnull;m.Body.Instructions[0].Operand=None
 reject('text getter nonliteral',getter_text)
 def getter_int(module,h):
  m=next(m for m in h.Methods if str(m.Name)=='IntervalMinutes');m.Body.Instructions[0].Operand=Int32(0)
 reject('interval out of range',getter_int)
 def helper_body(module,h):
  m=next(m for m in h.Methods if str(m.Name)=='Shutdown');m.Body.Instructions[0].OpCode=O.Nop;m.Body.Instructions[0].Operand=None
 reject('helper body changed',helper_body)
 def helper_metadata(module,h):
  m=next(m for m in h.Methods if str(m.Name)=='Reset');m.Attributes=m.Attributes|MethodAttributes.Virtual
 reject('helper CLR attributes',helper_metadata)
 def extra_caller(module,h):
  t=next(t for t in module.Types if str(t.FullName)=='GameState')
  m=MethodDefinition('UnreviewedAutosaveCaller',MethodAttributes.Public|MethodAttributes.Static,module.TypeSystem.Void)
  t.Methods.Add(m);m.Body.Instructions.Add(I.Create(O.Call,next(m for m in h.Methods if str(m.Name)=='Reset')));m.Body.Instructions.Add(I.Create(O.Ret))
 reject('unknown helper caller',extra_caller)
 def native_branch(module,h):
  camera=_targets(module)[0];b=next(i for i in camera.Body.Instructions if str(i.Operand)==BEGIN)
  edge=next(i for i in camera.Body.Instructions if i.Operand==b)
  edge.Operand=b.Next.Next
 reject('native branch enters hook middle',native_branch)
 def native_attr(module,h):
  method=_targets(module)[1];method.Attributes=method.Attributes|MethodAttributes.Static
 reject('native hook CLR metadata',native_attr)
 def private_field(module,h):
  from Mono.Cecil import FieldAttributes
  f=next(f for t in module.Types if str(t.FullName)=='GameState' for f in t.Fields if str(f.Name)=='m_originalMapName')
  f.Attributes=(f.Attributes & ~FieldAttributes.FieldAccessMask)|FieldAttributes.Public
 reject('private reflected map field visibility',private_field)
 def hook_scope(module,h):
  camera=_targets(module)[0];call=next(i for i in camera.Body.Instructions if str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName',''))==HELPER)
  fake=TypeReference('',HELPER,module,AssemblyNameReference('ForgedGame',Version(1,0,0,0)))
  forged=MethodReference('Tick',module.TypeSystem.Void,fake)
  forged.Parameters.Add(ParameterDefinition(next(t for t in module.Types if str(t.Name)=='GameState')))
  call.Operand=forged
 reject('external same-name hook helper',hook_scope)
 def native_operand_scope(module,h):
  native=next(m for t in module.Types if str(t.FullName)=='GameState' for m in t.Methods if str(m.Name)=='SaveToFile')
  call=next(i for i in native.Body.Instructions if str(getattr(i.Operand,'Name',''))=='WriteFile')
  old=call.Operand
  fake=MethodReference(old.Name,TypeReference('','CloudStream',module,AssemblyNameReference('ForgedGame',Version(1,0,0,0))),old.DeclaringType)
  fake.HasThis=old.HasThis
  for p in old.Parameters:fake.Parameters.Add(ParameterDefinition(p.ParameterType))
  call.Operand=fake
 reject('native operand return type scope',native_operand_scope)
 def duplicate_method(module,h):
  old=next(m for m in h.Methods if str(m.Name)=='Reset')
  duplicate=MethodDefinition(old.Name,old.Attributes,old.ReturnType);h.Methods.Add(duplicate);duplicate.Body.Instructions.Add(I.Create(O.Ret))
 reject('duplicate helper signature',duplicate_method)
 def native_base(module,h):
  next(t for t in module.Types if str(t.FullName)=='GameState').BaseType=module.TypeSystem.Object
 reject('native type base changed',native_base)
 def native_layout(module,h):
  from Mono.Cecil import TypeAttributes
  t=next(t for t in module.Types if str(t.FullName)=='GameState');t.Attributes=t.Attributes|TypeAttributes.ExplicitLayout
 reject('native type CLR layout changed',native_layout)
 for name,digest in SOURCE_SHA256.items():assert hashlib.sha256((ROOT/'src/runtime'/name).read_bytes()).hexdigest()==digest
 (out/'evidence.json').write_text(json.dumps(dict(source_sha256=hashlib.sha256(source.read_bytes()).hexdigest(),installed_sha256=hashlib.sha256(patched.read_bytes()).hexdigest(),removed_sha256=hashlib.sha256(clean.read_bytes()).hexdigest(),source_hashes=SOURCE_SHA256,native_methods_preserved=len(before),corruptions_rejected=rejected),indent=2),encoding='utf-8')
 print('serialization, exact native preservation and',len(rejected),'integrity mutations passed')

if __name__=='__main__':
 test_native_type_header()
 test_unknown_sibling()
 test_external_game_state_scope()
 test_roundtrip()
 test_serialization_and_integrity()
 print('autosave patch tests passed')
