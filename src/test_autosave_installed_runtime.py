"""JIT the serialized production helper in the real DLL with declared native seams."""
from pathlib import Path
import subprocess,shutil,json,hashlib,uuid,os,sys
root=Path(__file__).resolve().parents[1]
assert (root/'src/autosave_patch.py').exists(), 'missing actual autosave installer'
mode=os.environ.get('CIM2_INSTALLED_PROBE_MODE')
if mode is None:
    family=Path(os.environ.get('CIM2_INSTALLED_PROBE_FAMILY',root/'jobs/test_workspace/autosave-installed'/uuid.uuid4().hex)).resolve()
    assert family.is_relative_to((root/'jobs').resolve()),'probe outputs must stay inside workspace jobs'
    family.mkdir(parents=True)
    for case in ('single','native-mp','sync-mp'):
        environment=dict(os.environ,CIM2_INSTALLED_PROBE_MODE=case,CIM2_INSTALLED_PROBE_OUTPUT=str(family/case))
        subprocess.run([sys.executable,str(Path(__file__).resolve())],env=environment,check=True,timeout=90)
    raise SystemExit(0)
assert mode in ('single','native-mp','sync-mp')
import clr
clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import Instruction as I,OpCodes as O
from autosave_patch import configure_autosave,read_autosave
from stage_transit_patch import walk,fingerprint
out=Path(os.environ['CIM2_INSTALLED_PROBE_OUTPUT'])
assert out.resolve().is_relative_to((root/'jobs').resolve()),'probe outputs must stay inside workspace jobs'
out.mkdir(parents=True)
profile=out/'profile';(profile/'Saves').mkdir(parents=True)
exe=out/'AutosaveInstalledProbe.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe','/nologo','/platform:x86',
    '/optimize+','/out:'+str(exe),str(root/'src/autosave_installed_probe.cs')],check=True)
game=AssemblyDefinition.ReadAssembly(str(root/'data/test_Assembly-CSharp.dll'))
probe=AssemblyDefinition.ReadAssembly(str(exe))
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
try:
    module=game.MainModule
    settings=dict(quicksave_enabled=True,interval_minutes=1,daily_enabled=True,city_name='秋山市',daily_directory='')
    configure_autosave(module,settings)
    from multiplayer_sync_patch import set_enabled,inspect
    if mode=='sync-mp':set_enabled(module,True)
    production=out/'production.dll';game.Write(str(production))
    assert read_autosave(module)==settings
    assert inspect(module)['enabled']==(mode=='sync-mp')
    before={str(m.FullName):fingerprint(m) for t in walk(module.Types) for m in t.Methods if m.HasBody}
    types={str(t.FullName):t for t in walk(module.Types)}
    nativeprobe=next(t for t in probe.MainModule.Types if str(t.Name)=='AutosaveInstalledProbe')
    refs={str(m.Name):module.ImportReference(m) for m in nativeprobe.Methods if str(m.Name) in ('Enqueue','Write','PersistentPath')}
    seams=[]
    def replace(owner,name,code):
        method=next(m for m in types[owner].Methods if str(m.Name)==name)
        method.Body.Instructions.Clear();method.Body.ExceptionHandlers.Clear();method.Body.Variables.Clear()
        method.Body.InitLocals=False
        for ins in code:method.Body.Instructions.Add(ins)
        seams.append(str(method.FullName))
    replace('ActionManager','AddAction',[I.Create(O.Ldarg_1),I.Create(O.Call,refs['Enqueue']),I.Create(O.Ret)])
    replace('GameState','SaveToFile',[I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Call,refs['Write']),I.Create(O.Ret)])
    # Keep original ApplyAction assignments and the installer admission block;
    # remove just its original CODebug log expression (requires Unity host).
    apply=next(m for m in types['SaveGameAction'].Methods if str(m.Name)=='ApplyAction')
    log=next(i for i in apply.Body.Instructions if str(getattr(i.Operand,'FullName',''))=='System.Void CODebug::Log(LogLevel,System.String)')
    items=list(apply.Body.Instructions);index=items.index(log);start=index-8
    # The native log expression is ldc.i4.0,ldstr,ldarg.0,ldfld,ldfld,ldfld,call,call.
    start=index-7
    block=items[start:index+1];after=log.Next
    assert [str(x.OpCode) for x in block]==['ldc.i4.0','ldstr','ldarg.0','ldfld','ldfld','ldfld','call','call']
    for i in apply.Body.Instructions:
        if i.Operand in block:i.Operand=after
    for i in block:apply.Body.GetILProcessor().Remove(i)
    seams.append(str(apply.FullName))
    helper=types['CIM2AutosaveV1']
    root_overrides=[]
    for method in helper.Methods:
        if not method.HasBody:continue
        for ins in method.Body.Instructions:
            if str(getattr(ins.Operand,'FullName',''))=='System.String UnityEngine.Application::get_persistentDataPath()':
                ins.OpCode=O.Call;ins.Operand=refs['PersistentPath'];root_overrides.append(str(method.FullName))
    after={str(m.FullName):fingerprint(m) for t in walk(module.Types) for m in t.Methods if m.HasBody}
    assert {name for name in before if before[name]!=after[name]}==set(seams+root_overrides)
    serializers={name:value for name,value in before.items()
        if (' SaveGameAction::' in name or ' ActionManager/PlayerAction::' in name or ' DataSerializer::' in name)
        and any('::'+n+'(' in name for n in ('Serialize','Deserialize','AfterDeserialize'))}
    assert serializers and all(after[name]==value for name,value in serializers.items()),'native SaveGameAction serializers changed'
    target=out/'Assembly-CSharp.dll';game.Write(str(target))
finally:game.Dispose();probe.Dispose()
managed=Path(os.environ.get('CIM2_TEST_MANAGED', r'D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed'))
dependencies=('UnityEngine.dll','Assembly-CSharp-firstpass.dll','Assembly-UnityScript-firstpass.dll','SteamworksManaged.dll','Ionic.Zlib.dll')
missing=[name for name in dependencies if not (managed/name).is_file()]
if missing:raise FileNotFoundError('Set CIM2_TEST_MANAGED to the game Managed directory; missing: '+', '.join(missing))
for name in dependencies:
    shutil.copy2(managed/name,out/name)
result=subprocess.run([str(exe),str(out),mode],capture_output=True,timeout=60)
log=(result.stdout+result.stderr).decode('utf-8',errors='replace');(out/'probe.log').write_text(log,encoding='utf-8');print(log,flush=True)
assert result.returncode==0,'installed native probe failed: '+mode
(out/'evidence.json').write_text(json.dumps(dict(mode=mode,production_sha256=digest(production),instrumented_sha256=digest(target),
    seams=seams,root_overrides=root_overrides,native_serializer_fingerprints=serializers,
    rendered_game=False,native_world_serialization=False),indent=2),encoding='utf-8')
