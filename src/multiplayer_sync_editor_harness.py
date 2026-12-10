"""Actual DLL multiplayer option, selective reversal and cross-save regressions."""
from pathlib import Path
import gc
import inspect
import json
import shutil
import time
from unittest.mock import patch
import cim2_modifier as mod
import clr

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
import stage_transit_patch as stage


class Fixture:
    """Owned DLL copies shared by the two fixed independent-process tests."""
    def __init__(self, name):
        self.out = ROOT / 'jobs/test_workspace' / name
        self.out.mkdir(parents=True, exist_ok=True)
        self.target = self.out / 'Assembly-CSharp.dll'
        self.sidecar = self.target.with_suffix('.dll.cim2mod.json')
        shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', self.target)
        self.sidecar.unlink(missing_ok=True)

    def editor(self):
        return mod.AssemblyEditor(self.target)

    def prepare_fixes(self):
        self.editor().patch_transit_options(max_lines=2, transit_service_enabled=True)
        self.editor().patch_game_fixes(True, True)
        self.editor().patch_map_recovery(True)
        self.editor().patch_autosave(quicksave_enabled=True, interval_minutes=17,
                                    daily_enabled=True, city_name='测试市', daily_directory=str(self.out))

    def snapshot(self):
        editor = self.editor()
        try:
            return editor.game_fix_settings(), editor.map_recovery_settings(), editor.schedule_settings(), editor.citizen_values(), editor.group_penalty(), editor.autosave_settings()
        finally:
            if editor.pe is not None:
                editor.pe.close()
            editor.pe = None
            gc.collect()

    def fingerprints(self):
        assembly = AssemblyDefinition.ReadAssembly(str(self.target))
        try:
            return {str(method.FullName): stage.fingerprint(method)
                    for owner in stage.walk(assembly.MainModule.Types)
                    for method in owner.Methods if method.HasBody}
        finally:
            assembly.Dispose()


def run_basic():
    started = time.monotonic()
    assert 'multiplayer_sync' in inspect.signature(mod.AssemblyEditor.patch_game_fixes).parameters, 'missing independent multiplayer editor option'
    fixture = Fixture('multiplayer-sync-editor-basic')
    assert fixture.editor().game_fix_settings() == dict(ui_mesh_capacity=False, stage_transit=False, multiplayer_sync=False)
    fixture.prepare_fixes()
    baseline = fixture.snapshot()
    baseline_methods = fixture.fingerprints()
    fixture.editor().patch_game_fixes(None, multiplayer_sync=True)
    active = fixture.snapshot()
    assert active[0] == dict(ui_mesh_capacity=True, stage_transit=True, multiplayer_sync=True)
    assert active[1:] == baseline[1:], 'multiplayer install changed map/service/schedule/weights/penalty'
    print('PASS multiplayer editor: default off, combined installation and unrelated settings', flush=True)
    meta = json.loads(fixture.sidecar.read_text(encoding='utf-8'))
    assert meta['game_fixes']['multiplayer_sync'] is True
    meta['game_fixes']['multiplayer_sync'] = False
    fixture.sidecar.write_text(json.dumps(meta), encoding='utf-8')
    assert fixture.editor().game_fix_settings()['multiplayer_sync'], 'sidecar intent overrode executable state'
    before = fixture.target.read_bytes(), fixture.sidecar.read_bytes()
    fixture.editor().patch_game_fixes(True)  # Legacy caller preserves Stage and multiplayer.
    assert before == (fixture.target.read_bytes(), fixture.sidecar.read_bytes()), 'legacy unchanged save rewrote files'
    fixture.editor().patch_game_fixes(None, multiplayer_sync=False)
    assert fixture.snapshot() == baseline
    assert fixture.fingerprints() == baseline_methods, 'multiplayer removal changed unrelated IL'
    print(f'PASS multiplayer basic: default/actual state, metadata, None and legacy calls, byte no-op and IL reversal ({time.monotonic()-started:.1f}s)', flush=True)


def run_compatibility():
    started = time.monotonic()
    fixture = Fixture('multiplayer-sync-editor-compat')
    fixture.prepare_fixes()
    fixture.editor().patch_game_fixes(None, multiplayer_sync=True)
    fixture.editor().patch_map_recovery(False)
    fixture.editor().patch_map_recovery(True)
    fixture.editor().patch_transit_options(transit_service_enabled=True, max_lines=2)
    assert fixture.editor().game_fix_settings()['multiplayer_sync'], 'independent map/transit save changed multiplayer repair'
    fixture.editor().patch_daily_plan_schedule(transit_service_enabled=True, max_lines=2)
    assert fixture.editor().game_fix_settings()['multiplayer_sync'], 'daily-plan save changed multiplayer repair'
    from application.editor_service import EditorService
    from application.editor_session import EditorSession
    from application.settings_schema import SaveScope
    meta=json.loads(fixture.sidecar.read_text(encoding='utf-8'))
    meta['future']={'keep':[1,2,3]}
    fixture.sidecar.write_text(json.dumps(meta),encoding='utf-8')
    service=EditorService(fixture.out/'backups')
    source=service.inspect(fixture.target)
    session=EditorSession(source)
    for key,value in {'fixes.multiplayer_sync':False, 'fixes.ui_mesh_capacity':False,
                      'fixes.stage_transit':False, 'fixes.map_recovery':False,
                      'transit.group_penalty':'invalid', 'autosave.interval_minutes':'19',
                      'daily.morning_minutes':'08:17'}.items():session.set_value(key,value)
    raw=session.raw_values
    changes=session.validate(SaveScope.MULTIPLAYER_FIX)
    assert changes.dirty_keys==frozenset({'fixes.multiplayer_sync'})
    result=service.save(source,changes,SaveScope.MULTIPLAYER_FIX)
    for key,value in source.values.items():
        assert result.snapshot.values[key]==(False if key=='fixes.multiplayer_sync' else value),key
    assert result.snapshot.metadata['future']=={'keep':[1,2,3]}
    session.accept_saved(result.snapshot,SaveScope.MULTIPLAYER_FIX)
    assert session.raw_values=={key:value for key,value in raw.items() if key!='fixes.multiplayer_sync'}
    assert 'daily.morning_minutes' in session.held_dirty_keys
    before=fixture.target.read_bytes(),fixture.sidecar.read_bytes()
    editor=fixture.editor()
    try:
        with patch('multiplayer_sync_patch.inspect',side_effect=RuntimeError('controlled unknown multiplayer shape')):
            try:editor.patch_game_fixes(False,False,False)
            except RuntimeError:pass
            else:raise AssertionError('Unknown multiplayer shape was accepted')
    finally:editor.close()
    assert before==(fixture.target.read_bytes(),fixture.sidecar.read_bytes()), 'Unknown shape changed file pair'
    print('PASS multiplayer service: exact scope preserves autosave/settings/metadata/drafts; unknown shape refuses before write',flush=True)
    print(f'PASS multiplayer compatibility: map/transit/daily, autosave, exact scope, drafts and unknown shape ({time.monotonic()-started:.1f}s)', flush=True)

