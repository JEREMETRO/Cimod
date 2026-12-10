"""Upgrade the tracked legacy Stage runtime while keeping autosave and multiplayer."""
from multiplayer_combined_harness import root,read,sync,autosave,stage,settings,hashes
from unittest.mock import patch
import stage_legacy_reader as legacy
import json
out=root/'jobs/multiplayer-combined-legacy';out.mkdir(parents=True,exist_ok=True)
before=hashes();a=read()
try:
    natives={str(m.FullName):sync.method_signature(m) for m in sync._targets(a.MainModule).values()}
    # Recreate the exact older helper with its original hook set and reader.
    with (patch.object(stage, '_template', legacy._template),
          patch.object(stage, '_targets', legacy._targets),
          patch.object(stage, 'inspect_stage_transit', legacy.inspect_stage_transit)):
        stage.install_stage_transit(a.MainModule)
    assert stage._legacy(a.MainModule) and legacy.inspect_stage_transit(a.MainModule)
    autosave.configure_autosave(a.MainModule,settings);sync.set_enabled(a.MainModule,True)
    assert sync.inspect(a.MainModule)['enabled'] and stage.inspect_stage_transit(a.MainModule)
    assert autosave.read_autosave(a.MainModule)==settings
    source=out/'legacy-combined.dll';a.Write(str(source))
finally:a.Dispose()
a=read(source)
try:
    assert stage._legacy(a.MainModule)
    assert stage.install_stage_transit(a.MainModule),'legacy helper should upgrade to independent Stage'
    assert not stage._legacy(a.MainModule)
    assert sync.inspect(a.MainModule)['enabled'] and autosave.read_autosave(a.MainModule)==settings
    assert stage.inspect_stage_transit(a.MainModule)
    upgraded=out/'upgraded.dll';a.Write(str(upgraded))
finally:a.Dispose()
a=read(upgraded)
try:
    stage.remove_stage_transit(a.MainModule)
    assert sync.inspect(a.MainModule)['enabled'] and autosave.read_autosave(a.MainModule)==settings
    stage.install_stage_transit(a.MainModule)
    sync.set_enabled(a.MainModule,False)
    assert stage.inspect_stage_transit(a.MainModule) and autosave.read_autosave(a.MainModule)==settings
    sync.set_enabled(a.MainModule,True)
    autosave.remove_autosave(a.MainModule);stage.remove_stage_transit(a.MainModule);sync.set_enabled(a.MainModule,False)
    assert {str(m.FullName):sync.method_signature(m) for m in sync._targets(a.MainModule).values()}==natives
    assert not any(str(t.FullName).startswith(('CIM2MultiplayerSync','CIM2AutosaveV1','CIM2StageTransit')) for t in a.MainModule.Types)
finally:a.Dispose()
assert hashes()==before,'combined source changed during legacy validation'
(out/'source-hashes.json').write_text(json.dumps(before,indent=2),encoding='utf-8')
print('PASS tracked legacy Stage + autosave + multiplayer upgrade, independent toggles and native restoration')
