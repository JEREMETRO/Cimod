"""Verified, reversible native autosave hooks; settings live in literal getters."""
import base64,hashlib,json
from managed_inspection import read_proof
from pathlib import Path
HELPER='CIM2AutosaveV1'
BEGIN='CIM2_AUTOSAVE_BEGIN';END='CIM2_AUTOSAVE_END'
TARGETS=(('CameraController','HandleKeyEvents'),('GameState','LoadFromFile'),('GameState','OnShutdownThreads'),('SaveGameAction','ApplyAction'),('GameState','OnStartSave'))
GETTERS={'QuickEnabled':'quicksave_enabled','IntervalMinutes':'interval_minutes','DailyEnabled':'daily_enabled','CityName':'city_name','DailyDirectory':'daily_directory'}

def walk(types):
 for t in types:
  yield t
  yield from walk(t.NestedTypes)

@read_proof
def _prime(module):
 # Cecil learns value-type flags while lazily reading other method bodies.
 # Materialize all bodies before freezing or comparing CLR type descriptors.
 for t in walk(module.Types):
  for m in t.Methods:
   if m.HasBody:
    m.Body.Instructions.Count;m.Body.Variables.Count

def _targets(module):
 types={str(t.FullName):t for t in walk(module.Types)}
 result=[]
 for owner,name in TARGETS:
  found=[m for m in types[owner].Methods if str(m.Name)==name]
  if len(found)!=1:raise RuntimeError('Ambiguous autosave native target')
  result.append(found[0])
 return result

def _template():
 from autosave_runtime_blob import BLOB,SOURCE_SHA256
 for name,digest in SOURCE_SHA256.items():
  source=Path(__file__).parent/'runtime'/name
  if source.is_file() and hashlib.sha256(source.read_bytes()).hexdigest()!=digest:raise RuntimeError('Autosave template source hash is stale: '+name)
 from System import Array,Byte
 from System.IO import MemoryStream
 from Mono.Cecil import AssemblyDefinition
 stream=MemoryStream(Array[Byte](base64.b64decode(BLOB)))
 return AssemblyDefinition.ReadAssembly(stream),stream

def _blocks(method):
 if not method.HasBody:raise RuntimeError('Missing autosave native body')
 items=list(method.Body.Instructions);result=[];start=None
 for i,ins in enumerate(items):
  if str(ins.Operand)==BEGIN:
   if start is not None:raise RuntimeError('Nested autosave marker')
   start=i
  if str(ins.Operand)==END:
   if start is None or i+1>=len(items):raise RuntimeError('Orphan autosave marker')
   block=items[start:i+2]
   if str(block[0].OpCode)!='ldstr' or str(block[1].OpCode)!='pop' or str(block[-2].OpCode)!='ldstr' or str(block[-1].OpCode)!='pop':raise RuntimeError('Invalid autosave marker')
   result.append(block);start=None
 if start is not None:raise RuntimeError('Incomplete autosave marker')
 return result

def _multiplayer_shutdown(method):
 if str(method.DeclaringType.FullName)!='GameState' or str(method.Name)!='OnShutdownThreads':return []
 module=method.Module
 marked=any(str(i.Operand).startswith(('CIM2_MULTIPLAYER_BEGIN:','CIM2_MULTIPLAYER_END:')) for i in method.Body.Instructions)
 if not marked and not any(str(t.FullName).startswith('CIM2MultiplayerSync') for t in module.Types):return []
 # The multiplayer inspector validates the autosave template without calling
 # read_autosave, so the two independent guards cannot recurse into each other.
 from multiplayer_sync_patch import inspect as inspect_multiplayer,_blocks as multiplayer_blocks
 if not inspect_multiplayer(module)['enabled']:raise RuntimeError('Unverified multiplayer shutdown hook')
 blocks=multiplayer_blocks(method)
 if len(blocks)!=1 or str(blocks[0][0].Operand)!='CIM2_MULTIPLAYER_BEGIN:BeginShutdown:0':raise RuntimeError('Unknown multiplayer shutdown hook')
 return blocks


def _view(method,native=False,foreign=None):
 items=list(method.Body.Instructions);mapping={};overrides={}
 if native:
  shared=foreign.get(str(method.FullName),[]) if foreign is not None else _multiplayer_shutdown(method)
  for b in _blocks(method)+shared:
   dest=b[-1].Next
   if str(method.DeclaringType.FullName)=='CameraController':
    if dest is None or str(dest.OpCode)!='ret':raise RuntimeError('Invalid camera autosave tail')
   for i in b:mapping[i]=dest
   items=[i for i in items if i not in b]
  # Adjacent independent entry blocks can initially map to one another.
  # All branch/EH descriptors must ultimately point into the retained body.
  for source in mapping:
   dest=mapping[source]
   while dest in mapping:dest=mapping[dest]
   mapping[source]=dest
  for i in items:
   if str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName',''))==HELPER and str(getattr(i.Operand,'Name',''))=='Save':
    overrides[i]=('call',next(m for t in method.Module.Types if str(t.FullName)=='GameState' for m in t.Methods if str(m.Name)=='SaveToFile'))
 return items,mapping,overrides

def fingerprint(method,native=False,foreign=None):
 from System import Array
 from Mono.Cecil.Cil import Instruction
 items,mapping,overrides=_view(method,native,foreign)
 def value(o):
  if hasattr(o,'OpCode'):
   o=mapping.get(o,o)
   if o not in items:raise RuntimeError('Autosave branch escapes native body')
   return ['target',items.index(o)]
  if isinstance(o,Array[Instruction]):return [value(x) for x in o]
  return _operand_ref(o)
 rows=[]
 for i in items:
  op,operand=overrides.get(i,(str(i.OpCode),i.Operand))
  if str(i.OpCode.OperandType)=='ShortInlineBrTarget':op=op[:-2]
  rows.append([op,value(operand)])
 return hashlib.sha256(json.dumps(rows,ensure_ascii=True).encode()).hexdigest()

def method_shape(method,native=False,foreign=None):
 items,mapping,_=_view(method,native,foreign)
 def at(i):return None if i is None else items.index(mapping.get(i,i))
 b=method.Body
 return (int(method.Attributes),int(method.ImplAttributes),bool(method.HasThis),bool(method.ExplicitThis),str(method.CallingConvention),_type_ref(method.ReturnType),tuple((str(p.Name),int(p.Attributes),_type_ref(p.ParameterType),str(p.Constant) if p.HasConstant else None) for p in method.Parameters),bool(method.HasGenericParameters),bool(b.InitLocals),tuple(_type_ref(v.VariableType) for v in b.Variables),tuple((str(e.HandlerType),at(e.TryStart),at(e.TryEnd),at(e.HandlerStart),at(e.HandlerEnd),at(e.FilterStart),_type_ref(e.CatchType)) for e in b.ExceptionHandlers),bool(method.HasCustomAttributes),bool(method.HasSecurityDeclarations),bool(method.HasOverrides),bool(method.HasPInvokeInfo),bool(method.MethodReturnType.HasCustomAttributes),bool(method.MethodReturnType.HasMarshalInfo),tuple((bool(p.HasCustomAttributes),bool(p.HasMarshalInfo)) for p in method.Parameters))

def _type_ref(t):
 if t is None:return None
 from Mono.Cecil import TypeSpecification,GenericInstanceType,AssemblyNameReference,ModuleDefinition
 scope=t.Scope
 own=scope is not None and str(scope.MetadataScopeType)=='ModuleDefinition'
 scope_name='self' if own else str(scope)
 element=_type_ref(t.ElementType) if isinstance(t,TypeSpecification) else None
 arguments=tuple(_type_ref(x) for x in t.GenericArguments) if isinstance(t,GenericInstanceType) else ()
 return (str(t.FullName),scope_name,bool(t.IsValueType),str(t.MetadataType),element,arguments)

def _operand_ref(o):
 from Mono.Cecil import TypeReference,MethodReference,FieldReference
 if isinstance(o,TypeReference):return ('type',_type_ref(o))
 if isinstance(o,MethodReference):return ('method',str(o.FullName),_type_ref(o.DeclaringType),_type_ref(o.ReturnType),tuple(_type_ref(p.ParameterType) for p in o.Parameters),bool(o.HasThis),bool(o.ExplicitThis),str(o.CallingConvention))
 if isinstance(o,FieldReference):return ('field',str(o.FullName),_type_ref(o.DeclaringType),_type_ref(o.FieldType))
 return str(o)

def type_header(t):
 return (str(t.FullName),int(t.Attributes),_type_ref(t.BaseType),int(t.PackingSize),int(t.ClassSize),tuple((str(g.Name),int(g.Attributes),tuple(_type_ref(c.ConstraintType) for c in g.Constraints)) for g in t.GenericParameters),tuple(_type_ref(i.InterfaceType) for i in t.Interfaces),bool(t.HasCustomAttributes),bool(t.HasSecurityDeclarations))

def field_shape(f):
 return (int(f.Attributes),_type_ref(f.FieldType),bool(f.HasConstant),str(f.Constant) if f.HasConstant else None,bool(f.HasCustomAttributes),bool(f.HasMarshalInfo),int(f.Offset),bytes(f.InitialValue).hex())

def type_shape(t):
 return (str(t.FullName),int(t.Attributes),_type_ref(t.BaseType),int(t.PackingSize),int(t.ClassSize),bool(t.HasGenericParameters),bool(t.HasInterfaces),bool(t.HasCustomAttributes),bool(t.HasSecurityDeclarations),bool(t.HasProperties),bool(t.HasEvents),tuple((str(f.Name),int(f.Attributes),_type_ref(f.FieldType),bool(f.HasConstant),str(f.Constant) if f.HasConstant else None,bool(f.HasCustomAttributes),bool(f.HasMarshalInfo),int(f.Offset),bytes(f.InitialValue).hex()) for f in t.Fields))

def _helper_snapshot(helper):
 if any(not m.HasBody for t in walk([helper]) for m in t.Methods):raise RuntimeError('Missing autosave helper body')
 return ({str(t.FullName):type_shape(t) for t in walk([helper])}, {str(m.FullName):(method_shape(m),None if str(m.Name) in GETTERS else fingerprint(m),tuple((_type_ref(i.Operand) if hasattr(i.Operand,'MetadataType') else (_type_ref(i.Operand.DeclaringType) if hasattr(i.Operand,'DeclaringType') else None)) for i in m.Body.Instructions) if str(m.Name) not in GETTERS else None) for t in walk([helper]) for m in t.Methods})

def _validate_hooks(module,present,foreign=None):
 methods=_targets(module);helper=next((t for t in module.Types if str(t.FullName)==HELPER),None)
 own={str(m.Name):m for m in helper.Methods} if helper is not None else {}
 expected_calls=[];allowed_markers=set()
 for method in methods:
  name=str(method.Name);blocks=_blocks(method)
  if len(blocks)!=(int(present) if name!='OnStartSave' else 0):raise RuntimeError('Incomplete autosave hooks')
  if not present:continue
  if name=='OnStartSave':
   calls=[i for i in method.Body.Instructions if str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName',''))==HELPER]
   if len(calls)!=1 or str(calls[0].OpCode)!='call' or _operand_ref(calls[0].Operand)!=_operand_ref(own['Save']) or calls[0].Operand.HasThis:raise RuntimeError('Invalid autosave save bridge')
   expected_calls+=calls;continue
  b=blocks[0];allowed_markers.update((b[0],b[-2]));payload=b[2:-2];ops=[str(i.OpCode) for i in payload]
  target={'HandleKeyEvents':'Tick','LoadFromFile':'Reset','OnShutdownThreads':'Shutdown','ApplyAction':'Admit'}[name]
  expected={'HandleKeyEvents':['ldarg.0','ldfld','call'],'LoadFromFile':['call'],'OnShutdownThreads':['ldarg.0','call'],'ApplyAction':['ldarg.0','ldarg.1','call','brtrue','ret']}[name]
  if ops!=expected:raise RuntimeError('Invalid autosave hook payload')
  call=next(i for i in payload if str(i.OpCode)=='call')
  if _operand_ref(call.Operand)!=_operand_ref(own[target]) or call.Operand.HasThis:raise RuntimeError('Invalid autosave hook destination')
  expected_calls.append(call)
  if name=='HandleKeyEvents':
   if b[-1].Next!=method.Body.Instructions[method.Body.Instructions.Count-1] or str(method.Body.Instructions[method.Body.Instructions.Count-1].OpCode)!='ret' or _operand_ref(payload[1].Operand)!=_operand_ref(next(f for t in module.Types if str(t.FullName)=='CameraController' for f in t.Fields if str(f.Name)=='m_gameState')):raise RuntimeError('Invalid autosave camera tail')
  else:
   shared=foreign.get(str(method.FullName),[]) if foreign is not None else _multiplayer_shutdown(method)
   anchor=shared[0][-1].Next if shared else method.Body.Instructions[0]
   if b[0]!=anchor:raise RuntimeError('Autosave entry hook moved')
  if name=='ApplyAction' and payload[3].Operand!=b[-2]:raise RuntimeError('Invalid autosave admit branch')
  from System import Array
  from Mono.Cecil.Cil import Instruction
  for i in method.Body.Instructions:
   if i in b:continue
   destinations=([i.Operand] if hasattr(i.Operand,'OpCode') else list(i.Operand) if isinstance(i.Operand,Array[Instruction]) else [])
   if any(d in b and not (name=='HandleKeyEvents' and d==b[0]) for d in destinations):raise RuntimeError('Native branch enters autosave hook payload')
 # No other caller, field, signature or local may acquire references to this helper.
 allowed=set(expected_calls)
 from managed_inspection import candidate_methods
 candidates=set(candidate_methods(module,HELPER,BEGIN,END))
 for t in walk(module.Types):
  if str(t.FullName).startswith(HELPER):continue
  def contains(value):return HELPER in str(getattr(value,'FullName',value))
  if contains(t.BaseType) or any(contains(f.FieldType) for f in t.Fields):raise RuntimeError('Unknown autosave metadata reference')
  for m in t.Methods:
   if m not in candidates:continue
   if contains(m.ReturnType) or any(contains(p.ParameterType) for p in m.Parameters):raise RuntimeError('Unknown autosave signature reference')
   if not m.HasBody:continue
   if any(contains(e.CatchType) for e in m.Body.ExceptionHandlers):raise RuntimeError('Unknown autosave exception reference')
   if any(contains(v.VariableType) for v in m.Body.Variables):raise RuntimeError('Unknown autosave local reference')
   for i in m.Body.Instructions:
    if str(i.Operand) in (BEGIN,END) and i not in allowed_markers:raise RuntimeError('Unknown autosave marker')
    if contains(i.Operand) and i not in allowed:raise RuntimeError('Unknown autosave helper caller/reference')
 return methods

def _reviewed_helper_snapshots():
 from autosave_hook_signatures import HELPER_SNAPSHOT
 from autosave_legacy_v1 import HELPER_SNAPSHOT as LEGACY_SNAPSHOT
 from autosave_legacy_midnight import HELPER_SNAPSHOT as MIDNIGHT_SNAPSHOT
 from autosave_legacy_2359 import HELPER_SNAPSHOT as BEFORE_MULTIPLAYER_SNAPSHOT
 return HELPER_SNAPSHOT,LEGACY_SNAPSHOT,MIDNIGHT_SNAPSHOT,BEFORE_MULTIPLAYER_SNAPSHOT

@read_proof
def read_autosave(module):
 from autosave_editor import DEFAULT_SETTINGS,normalize_settings
 _prime(module)
 from autosave_hook_signatures import NATIVE,NATIVE_SHAPE,HELPER_SNAPSHOT,ACCESS_FIELDS,ACCESS_METHODS,NATIVE_TYPES
 helpers=[t for t in walk(module.Types) if str(t.FullName).startswith(HELPER)]
 roots=[t for t in helpers if str(t.FullName)==HELPER]
 if len(roots)>1 or (helpers and not roots):raise RuntimeError('Unknown autosave helper types')
 present=bool(roots)
 if present and set(str(t.FullName) for t in helpers)!=set(HELPER_SNAPSHOT[0]):raise RuntimeError('Unknown autosave sibling helper')
 shutdown=next(m for m in _targets(module) if str(m.Name)=='OnShutdownThreads')
 # Reuse only within this read-only inspection; the next call validates again.
 foreign={str(shutdown.FullName):_multiplayer_shutdown(shutdown)}
 methods=_validate_hooks(module,present,foreign)
 for m in methods:
  if fingerprint(m,True,foreign)!=NATIVE[str(m.FullName)] or method_shape(m,True,foreign)!=NATIVE_SHAPE[str(m.FullName)]:raise RuntimeError('Unknown autosave native IL/metadata: '+str(m.FullName))
 types={str(t.FullName):t for t in walk(module.Types)}
 for key,expected in NATIVE_TYPES.items():
  found=[t for t in walk(module.Types) if str(t.FullName)==key]
  if len(found)!=1 or type_header(found[0])!=expected:raise RuntimeError('Unknown autosave native type header: '+key)
 for key,expected in ACCESS_FIELDS.items():
  owner,name=key.split('::');f=next((f for f in types[owner].Fields if str(f.Name)==name),None)
  if f is None or field_shape(f)!=expected:raise RuntimeError('Unknown autosave native field: '+key)
 for key,expected in ACCESS_METHODS.items():
  m=next((m for t in types.values() for m in t.Methods if str(m.FullName)==key),None)
  if m is None or (fingerprint(m),method_shape(m))!=expected:raise RuntimeError('Unknown autosave native method: '+key)
 # Refuse locally stale generated templates even on an uninstalled DLL.
 template,stream=_template();template.Dispose();stream.Dispose()
 if not present:
  if any(HELPER in str(t.FullName) for t in module.GetTypeReferences()):raise RuntimeError('Residual autosave references')
  return dict(DEFAULT_SETTINGS)
 helper=roots[0]
 for t in walk([helper]):
  if len({str(m.FullName) for m in t.Methods})!=t.Methods.Count or len({str(f.Name) for f in t.Fields})!=t.Fields.Count:raise RuntimeError('Duplicate autosave helper definitions')
 if len(helpers)!=len(HELPER_SNAPSHOT[0]):raise RuntimeError('Duplicate autosave helper types')
 if _helper_snapshot(helper) not in _reviewed_helper_snapshots():raise RuntimeError('Autosave helper IL/metadata differs from reviewed template')
 settings={}
 for name,key in GETTERS.items():
  m=next(m for m in helper.Methods if str(m.Name)==name);ins=list(m.Body.Instructions)
  if len(ins)!=2 or str(ins[1].OpCode)!='ret':raise RuntimeError('Invalid autosave literal getter')
  op=str(ins[0].OpCode);value=ins[0].Operand
  if key in ('quicksave_enabled','daily_enabled'):
   if op not in ('ldc.i4.0','ldc.i4.1'):raise RuntimeError('Invalid autosave boolean getter')
   value=op=='ldc.i4.1'
  elif key=='interval_minutes':
   if op!='ldc.i4':raise RuntimeError('Invalid autosave interval getter')
   value=int(value)
  elif op!='ldstr':raise RuntimeError('Invalid autosave text getter')
  settings[key]=value
 normalized=normalize_settings(settings)
 if normalized!=settings:raise RuntimeError('Noncanonical autosave settings')
 return settings

def needs_upgrade(module):
 """Strictly validate first; unknown helper variants never become upgrades."""
 read_autosave(module)
 helper=next((t for t in module.Types if str(t.FullName)==HELPER),None)
 if helper is None:return False
 from autosave_hook_signatures import HELPER_SNAPSHOT
 return _helper_snapshot(helper)!=HELPER_SNAPSHOT

def _install(module):
 from runtime_import import merge_helper
 from Mono.Cecil.Cil import Instruction as I,OpCodes as O
 # Capture the verified insertion point before introducing a partially
 # installed autosave helper that the independent multiplayer guard must reject.
 shutdown=next(m for m in _targets(module) if str(m.Name)=='OnShutdownThreads')
 foreign=_multiplayer_shutdown(shutdown)
 shutdown_anchor=foreign[0][-1].Next if foreign else shutdown.Body.Instructions[0]
 template,stream=_template()
 try:helper=merge_helper(module,template,HELPER)
 finally:template.Dispose();stream.Dispose()
 if any(str(f.Name).startswith('CIM2_Access_') for f in helper.Fields):raise RuntimeError('Autosave unexpectedly changes native visibility')
 own={str(m.Name):m for m in helper.Methods};methods=_targets(module)
 for m in methods:
  il=m.Body.GetILProcessor();name=str(m.Name)
  if name=='OnStartSave':
   call=next(i for i in m.Body.Instructions if str(getattr(i.Operand,'FullName',''))=='System.String GameState::SaveToFile(System.String)');call.Operand=own['Save'];continue
  prefix=[I.Create(O.Ldstr,BEGIN),I.Create(O.Pop)]
  if name=='HandleKeyEvents':
   field=next(f for t in module.Types if str(t.FullName)=='CameraController' for f in t.Fields if str(f.Name)=='m_gameState')
   payload=[I.Create(O.Ldarg_0),I.Create(O.Ldfld,field),I.Create(O.Call,own['Tick'])]
  elif name=='LoadFromFile':payload=[I.Create(O.Call,own['Reset'])]
  elif name=='OnShutdownThreads':payload=[I.Create(O.Ldarg_0),I.Create(O.Call,own['Shutdown'])]
  else:payload=[I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Call,own['Admit'])]
  end=[I.Create(O.Ldstr,END),I.Create(O.Pop)]
  if name=='ApplyAction':payload += [I.Create(O.Brtrue,end[0]),I.Create(O.Ret)]
  block=prefix+payload+end
  anchor=m.Body.Instructions[m.Body.Instructions.Count-1] if name=='HandleKeyEvents' else m.Body.Instructions[0]
  if name=='OnShutdownThreads':anchor=shutdown_anchor
  if name=='HandleKeyEvents':
   # Keep the original branch target identity, so every branch reaches Tick.
   anchor.OpCode=block[0].OpCode;anchor.Operand=block[0].Operand;prev=anchor
   for ins in block[1:]+[I.Create(O.Ret)]:il.InsertAfter(prev,ins);prev=ins
  else:
   for ins in block:il.InsertBefore(anchor,ins)
  m.Body.MaxStackSize=max(m.Body.MaxStackSize,2)
 return helper

def configure_autosave(module,settings):
 from autosave_editor import normalize_settings
 from Mono.Cecil.Cil import Instruction as I,OpCodes as O
 from System import Int32
 normalized=normalize_settings(settings)
 if set(settings)!=set(normalized):raise ValueError('Autosave settings must contain exactly five keys')
 current=read_autosave(module)
 helper=next((t for t in module.Types if str(t.FullName)==HELPER),None)
 from autosave_hook_signatures import HELPER_SNAPSHOT
 legacy=helper is not None and _helper_snapshot(helper)!=HELPER_SNAPSHOT
 if helper is not None and current==normalized and not legacy:return False
 if legacy:remove_autosave(module);helper=None
 if helper is None:helper=_install(module)
 for m in helper.Methods:
  key=GETTERS.get(str(m.Name))
  if key is None:continue
  value=normalized[key];m.Body.Instructions.Clear()
  if type(value) is bool:ins=I.Create(O.Ldc_I4_1 if value else O.Ldc_I4_0)
  elif type(value) is int:ins=I.Create(O.Ldc_I4,Int32(value))
  else:ins=I.Create(O.Ldstr,value)
  m.Body.Instructions.Add(ins);m.Body.Instructions.Add(I.Create(O.Ret))
 if read_autosave(module)!=normalized:raise RuntimeError('Autosave installation failed verification')
 return True

def remove_autosave(module):
 read_autosave(module)
 helper=next((t for t in module.Types if str(t.FullName)==HELPER),None)
 if helper is None:return False
 for m in _targets(module):
  il=m.Body.GetILProcessor()
  if str(m.Name)=='OnStartSave':
   native=next(x for t in module.Types if str(t.FullName)=='GameState' for x in t.Methods if str(x.Name)=='SaveToFile')
   next(i for i in m.Body.Instructions if str(getattr(getattr(i.Operand,'DeclaringType',None),'FullName',''))==HELPER).Operand=native
  for b in _blocks(m):
   dest=b[-1].Next
   if str(m.Name)=='HandleKeyEvents':
    for i in m.Body.Instructions:
     if i.Operand==b[0]:i.Operand=dest
   for i in b:il.Remove(i)
 module.Types.Remove(helper)
 read_autosave(module)
 return True

