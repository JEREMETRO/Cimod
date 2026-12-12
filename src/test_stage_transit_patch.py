"""Actual game DLL hook shape, selective removal and independent service saves."""
from pathlib import Path
import clr
root=Path(__file__).resolve().parents[1]
clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
import stage_transit_patch as stage
from walk_timing_patch import install_walk_timing
def read():return AssemblyDefinition.ReadAssembly(str(root/'data/test_Assembly-CSharp.dll'))
a=read()
try:
    # Stage shares this helper with Arrival. Removing Stage must preserve the
    # existing walking hooks and restore the methods owned by Stage itself.
    install_walk_timing(a.MainModule)
    references={str(reference.FullName) for reference in a.MainModule.AssemblyReferences}
    before={str(m.FullName):stage.fingerprint(m) for t in stage.walk(a.MainModule.Types) for m in t.Methods if m.HasBody}
    assert not stage.inspect_stage_transit(a.MainModule)
    assert stage.install_stage_transit(a.MainModule)
    assert {str(reference.FullName) for reference in a.MainModule.AssemblyReferences}==references
    assert stage.inspect_stage_transit(a.MainModule)
    assert not stage.install_stage_transit(a.MainModule)
    out=root/'jobs/test_workspace/stage';out.mkdir(parents=True,exist_ok=True)
    target=out/'Assembly-CSharp.dll';a.Write(str(target))
    b=AssemblyDefinition.ReadAssembly(str(target))
    try:
        assert stage.inspect_stage_transit(b.MainModule)
        assert stage.remove_stage_transit(b.MainModule)
    finally:b.Dispose()
    assert stage.remove_stage_transit(a.MainModule)
    after={str(m.FullName):stage.fingerprint(m) for t in stage.walk(a.MainModule.Types) for m in t.Methods if m.HasBody}
    assert before==after,'selective removal changed original/unrelated methods'
finally:a.Dispose()
print('Stage install, inspection, idempotence, serialization and selective reversal passed')

# Verified instruction text alone is insufficient to reject invalid CLR shape.
from Mono.Cecil.Cil import OpCodes
for fault in ('has-this','local-type','init-locals','wait-branch','native-has-this','native-local-type','native-private-setter','setter-has-this','setter-body'):
    corrupt=AssemblyDefinition.ReadAssembly(str(target))
    try:
        helper=next(t for t in corrupt.MainModule.Types if str(t.Name)==stage.HELPER)
        choose=next(m for m in helper.Methods if str(m.Name)=='Choose')
        if fault=='has-this':choose.HasThis=True
        elif fault=='local-type':choose.Body.Variables[0].VariableType=corrupt.MainModule.TypeSystem.Int64
        elif fault=='init-locals':choose.Body.InitLocals=False
        elif fault=='wait-branch':
            walk=next(m for t in corrupt.MainModule.Types if str(t.Name)=='CitizenData' for m in t.Methods if str(m.Name)=='TickWalkTransport')
            branch=stage._blocks(walk)[0][4]
            branch.Operand=next(i for i in walk.Body.Instructions if i.OpCode==OpCodes.Ret)
        elif fault in ('native-private-setter','setter-has-this','setter-body'):
            from Mono.Cecil import MethodAttributes
            setter=next(m for t in corrupt.MainModule.Types if str(t.Name)=='CitizenData' for m in t.Methods if str(m.Name)=='SetCurrentStop')
            if fault=='native-private-setter':setter.Attributes=MethodAttributes(129)
            elif fault=='setter-has-this':setter.HasThis=False
            else:setter.Body.Instructions[0].OpCode=OpCodes.Nop;setter.Body.Instructions[0].Operand=None
        else:
            native=next(m for t in corrupt.MainModule.Types if str(t.Name)=='CitizenData' for m in t.Methods if str(m.Name)=='TickWalkTransport')
            if fault=='native-has-this':native.HasThis=False
            else:native.Body.Variables[0].VariableType=corrupt.MainModule.TypeSystem.Int64
        try:stage.inspect_stage_transit(corrupt.MainModule)
        except RuntimeError:pass
        else:raise AssertionError('corrupt CLR/hook shape accepted: '+fault)
    finally:corrupt.Dispose()
print('invalid calling convention, locals, initialization and wait branch rejected')

import shutil,gc
from cim2_modifier import AssemblyEditor
target=out/'editor.dll'
shutil.copy2(root/'data/test_Assembly-CSharp.dll',target)
target.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
original=AssemblyEditor(target);penalty=original.group_penalty();original.pe=None;gc.collect()
AssemblyEditor(target).patch_game_fixes(False,True)
assert AssemblyEditor(target).game_fix_settings()==dict(ui_mesh_capacity=False,stage_transit=True,multiplayer_sync=False)
for enabled,gap,buffer in [(True,180,45),(True,90,25),(False,90,25),(True,180,45)]:
    AssemblyEditor(target).patch_transit_options(transit_service_enabled=enabled,transit_service_gap_minutes=gap,
        transit_first_departure_buffer_minutes=buffer,max_lines=2)
    current=AssemblyEditor(target)
    assert current.game_fix_settings()['stage_transit'] and current.group_penalty()==penalty
    current.pe=None;gc.collect()
    print('Stage retained across independent service save:',enabled,gap,buffer,flush=True)
AssemblyEditor(target).patch_game_fixes(True) # Old caller must retain Stage.
assert AssemblyEditor(target).game_fix_settings()==dict(ui_mesh_capacity=True,stage_transit=True,multiplayer_sync=False)
AssemblyEditor(target).patch_daily_plan_schedule(transit_service_enabled=True,max_lines=2)
assert AssemblyEditor(target).game_fix_settings()['stage_transit']
AssemblyEditor(target).patch_game_fixes(True,False)
current=AssemblyEditor(target)
assert current.game_fix_settings()==dict(ui_mesh_capacity=True,stage_transit=False,multiplayer_sync=False)
assert current.schedule_settings()['transit_service_enabled'] and current.group_penalty()==penalty
current.pe=None;gc.collect()
print('four switch combinations, repeated Arrival recreation, selective disable, penalty and daily saves passed')
