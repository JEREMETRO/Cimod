"""All installation orders and selective reversal for independent game components."""
from pathlib import Path
import argparse
import hashlib
import importlib
import itertools
import json
import os
import sys
from time import monotonic

sys.dont_write_bytecode=True
root=Path(__file__).resolve().parents[1]
parser=argparse.ArgumentParser()
parser.add_argument('--case-index',type=int,choices=range(6),default=0)
args=parser.parse_args()
peer=Path(os.environ.get('CIM2_COMBINED_PEER_SRC',str(root/'src'))).resolve()
# Always exercise this worktree's synchronization code; peer components can be
# read from an explicitly selected source snapshot during integration only.
import multiplayer_sync_patch as sync
sys.path.insert(0,str(peer))
import autosave_patch as autosave
import autosave_editor
import stage_transit_patch as stage
import clr
clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import OpCodes

out=root/'jobs/multiplayer-combined';out.mkdir(parents=True,exist_ok=True)
settings=dict(autosave_editor.DEFAULT_SETTINGS,quicksave_enabled=True,interval_minutes=7)
sha=lambda p:hashlib.sha256(p.read_bytes()).hexdigest()
dependency_names=('autosave_patch.py','autosave_editor.py','autosave_runtime_blob.py','autosave_hook_signatures.py','autosave_legacy_v1.py','stage_transit_patch.py','stage_hook_signatures.py','stage_runtime_blob.py','stage_legacy_reader.py','stage_legacy_blob.py','runtime_import.py')
dependencies={str(peer/name):sha(peer/name) for name in dependency_names if (peer/name).is_file()}
(out/'peer-source-hashes.json').write_text(json.dumps(dependencies,indent=2,ensure_ascii=False),encoding='utf-8')

def read(path=None):return AssemblyDefinition.ReadAssembly(str(path or root/'data/test_Assembly-CSharp.dll'))
def change(module,name,enabled):
    if name=='sync':sync.set_enabled(module,enabled)
    elif name=='auto':autosave.configure_autosave(module,settings) if enabled else autosave.remove_autosave(module)
    else:stage.install_stage_transit(module) if enabled else stage.remove_stage_transit(module)
def check(module,enabled):
    assert sync.inspect(module)['enabled']==('sync' in enabled)
    assert stage.inspect_stage_transit(module)==('stage' in enabled)
    assert autosave.read_autosave(module)==(settings if 'auto' in enabled else autosave_editor.DEFAULT_SETTINGS)
    shutdown=sync._targets(module)['BeginShutdown']
    calls=[str(getattr(i.Operand,'FullName','')) for i in shutdown.Body.Instructions if str(i.OpCode)=='call']
    if 'sync' in enabled and 'auto' in enabled:
        assert calls.index('System.Void CIM2MultiplayerSync::BeginShutdown(System.Object)')<calls.index('System.Void CIM2AutosaveV1::Shutdown(GameState)'), 'multiplayer closure must latch before autosave teardown can wait'
def native_state(module):
    targets={str(m.FullName):m for m in sync._targets(module).values()}
    targets.update((str(m.FullName),m) for m in autosave._targets(module))
    targets.update((str(m.FullName),m) for m,_ in stage._targets(module))
    # The remaining imported game accesses must also retain their visibility.
    metadata={str(t.FullName):(int(t.Attributes),tuple((str(f.FullName),int(f.Attributes)) for f in t.Fields),tuple((str(m.FullName),int(m.Attributes)) for m in t.Methods)) for t in sync.walk(module.Types)}
    return ({n:sync.method_signature(m) for n,m in targets.items()},metadata)

orders=list(itertools.permutations(('sync','auto','stage')))
for index,order in enumerate(orders):
    if args.case_index is not None and index!=args.case_index:continue
    a=read()
    started=monotonic()
    try:
        before=native_state(a.MainModule);enabled=set()
        check(a.MainModule,enabled)
        for component in order:
            try:change(a.MainModule,component,True)
            except RuntimeError as exc:raise AssertionError('install order '+str(order)+' rejected '+component+': '+str(exc)) from exc
            enabled.add(component)
            print('combined installed',index,component,round(monotonic()-started,1),'seconds',flush=True)
        check(a.MainModule,enabled)
        path=out/('order-'+str(index)+'.dll');a.Write(str(path))
    finally:a.Dispose()
    a=read(path)
    try:
        check(a.MainModule,enabled)
        # Every first component occurs in two of the six permutations. This
        # covers independent off/on for all three features without repeating
        # every full cross-inspection three times in each bounded CLR process.
        for component in order[:1]:
            change(a.MainModule,component,False);enabled.remove(component);check(a.MainModule,enabled)
            change(a.MainModule,component,True);enabled.add(component);check(a.MainModule,enabled)
        for component in reversed(order):
            change(a.MainModule,component,False);enabled.remove(component)
        check(a.MainModule,enabled)
        assert native_state(a.MainModule)==before,'selective removal changed native IL, attributes or metadata'
    finally:a.Dispose()
    print('PASS combined install/serialize/selective off/on/reverse restoration',index,order,round(monotonic()-started,1),'seconds',flush=True)
assert {p:sha(Path(p)) for p in dependencies}==dependencies,'peer source changed while combined validation ran'
