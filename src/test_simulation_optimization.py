"""Real DLL install/reversal, shape rejection and actual CLR precision checks."""
from pathlib import Path
import ast
import hashlib
import json
import subprocess
import os
import clr

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'jobs/scale-integration-20261028/simulation/test';OUT.mkdir(parents=True,exist_ok=True)
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import OpCodes
from transit_install import install_transit_guards
from simulation_optimization_blob import SOURCE_SHA256
import simulation_optimization as component

for name,digest in SOURCE_SHA256.items():
    assert hashlib.sha256((ROOT/'src/runtime'/name).read_bytes()).hexdigest()==digest,'rebuild simulation runtime after source changes'

def function_source(path,name):
    source=path.read_text(encoding='utf-8');tree=ast.parse(source)
    node=next(n for n in tree.body if isinstance(n,ast.FunctionDef) and n.name==name)
    return ast.dump(node,include_attributes=False)

assert function_source(ROOT/'src/simulation_optimization_core.py','optimize')==function_source(ROOT/'tools/experiments/scale_20261026/path_gc_20261027/path_core_common.py','optimize'),'accepted integer optimization recipe changed'

def state(module):
    return dict(types={str(t.FullName):int(t.Attributes) for t in component.walk(module.Types)},
                fields={str(f.FullName):component._field_shape(f) for t in component.walk(module.Types) for f in t.Fields},
                methods={str(m.FullName):component.method_digest(m) for t in component.walk(module.Types) for m in t.Methods},
                references=[str(r.FullName) for r in module.AssemblyReferences])

def read(path):return AssemblyDefinition.ReadAssembly(str(path))

def baseline(enabled,gap=180,buffer=45):
    assembly=read(ROOT/'data/test_Assembly-CSharp.dll')
    install_transit_guards(assembly.MainModule,2,enabled,gap,buffer)
    return assembly

assembly=baseline(True)
try:
    module=assembly.MainModule
    # Coexist with two existing runtime patches before adding shared teardown hooks.
    from stage_transit_patch import install_stage_transit,inspect_stage_transit
    from autosave_patch import configure_autosave,read_autosave
    from autosave_editor import DEFAULT_SETTINGS
    install_stage_transit(module);configure_autosave(module,dict(DEFAULT_SETTINGS,quicksave_enabled=True))
    before=state(module)
    assert not component.inspect(module)
    assert component.install(module)
    assert component.inspect(module)
    assert not component.install(module)
    assert [str(r.FullName) for r in module.AssemblyReferences]==before['references'],'runtime added an external dependency'
    target=OUT/'Assembly-CSharp.dll';assembly.Write(str(target))
    serialized=read(target)
    try:
        assert component.inspect(serialized.MainModule)
        assert component.remove(serialized.MainModule)
        assert not component.remove(serialized.MainModule)
        restored=OUT/'restored.dll';serialized.Write(str(restored))
    finally:serialized.Dispose()
    restored_assembly=read(restored)
    try:
        assert state(restored_assembly.MainModule)==before,'selective removal changed original/unrelated CLR methods, fields, types or references'
        assert inspect_stage_transit(restored_assembly.MainModule)
        assert read_autosave(restored_assembly.MainModule)['quicksave_enabled']
    finally:restored_assembly.Dispose()
finally:assembly.Dispose()
print('Install/idempotence/serialized inspection/selective full-module reversal and stage/autosave coexistence passed',flush=True)

for fault in ('kernel','thread-static','proof-attributes','partial-helper','unknown-caller'):
    assembly=read(target)
    try:
        ts=component._types(assembly.MainModule)
        if fault=='kernel':
            method=component._method(ts['PathManager/PathFindAction'],'CIM2_ExecuteArrivalSearchP0');method.Body.InitLocals=not method.Body.InitLocals
        elif fault=='thread-static':
            next(f for f in ts[component.HELPERS[0]].Fields if str(f.Name)=='localWorker').CustomAttributes.Clear()
        elif fault=='proof-attributes':next(f for f in ts[component.HELPERS[0]].Fields if str(f.Name)==component.PROOF).IsPublic=True
        elif fault=='partial-helper':assembly.MainModule.Types.Remove(ts[component.HELPERS[2]])
        elif fault=='unknown-caller':
            from Mono.Cecil.Cil import Instruction
            method=component._method(ts['PathManager'],'WaitUntilReady');method.Body.Instructions.Insert(0,Instruction.Create(OpCodes.Call,component._method(ts[component.HELPERS[0]],'StopAll')))
        try:component.inspect(assembly.MainModule)
        except RuntimeError:pass
        else:raise AssertionError('corruption accepted: '+fault)
    finally:assembly.Dispose()
print('Altered kernel/ThreadStatic/proof/partial helper/unknown caller rejected',flush=True)

for enabled,gap,buffer in ((False,90,25),(True,240,60)):
    assembly=baseline(enabled,gap,buffer)
    try:
        module=assembly.MainModule;path=OUT/('enabled.dll' if enabled else 'disabled.dll')
        original=component.method_digest(component._method(component._types(module)['PathManager'],'AddAction'))
        component.install(module);assembly.Write(str(path));assert component.inspect(module)
        component.remove(module)
        assert component.method_digest(component._method(component._types(module)['PathManager'],'AddAction'))==original,'original service enable/gap/buffer operands changed'
        install_transit_guards(module,2,not enabled,180,45)
        component.install(module);assert component.inspect(module);component.remove(module)
    finally:assembly.Dispose()
print('Service enabled/disabled, original parameters and deopt/reinstall/reopt compatibility passed',flush=True)

managed=Path(os.environ.get('CIM2_TEST_MANAGED',r'D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed'))
assert (managed/'UnityEngine.dll').exists(),'set CIM2_TEST_MANAGED to original Managed dependencies'
for platform in ('x86','x64'):
    exe=OUT/('SimulationHarness-'+platform+'.exe')
    subprocess.run(['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe','/nologo','/target:exe','/platform:'+platform,'/out:'+str(exe),str(ROOT/'src/simulation_optimization_harness.cs')],check=True)
    subprocess.run([str(exe),str(target),str(managed)],check=True,timeout=45)
result=dict(ok=True,source_sha256=SOURCE_SHA256,optimized_dll_sha256=hashlib.sha256(target.read_bytes()).hexdigest(),scope='Cecil full normalized reversal and desktop CLR harness; no native game launch')
(OUT/'result.json').write_text(json.dumps(result,indent=2),encoding='utf-8')
print('Simulation optimization regression passed',flush=True)
