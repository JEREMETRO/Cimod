"""Real Qt map flows isolated at independent scenario boundaries.

Every assertion from test_map_recovery_ui stays in one registered case, with
same-file cancel/save/restore/rollback transitions intact within that case.
"""
from pathlib import Path
import json
import shutil
import uuid
from unittest.mock import patch

import cim2_modifier as mod
import file_storage
from application.settings_schema import SaveScope
from qt_test_support import RealEditorWindow

ROOT = Path(__file__).resolve().parents[1]
import clr
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from map_recovery_patch import _fingerprint, _targets


def _prepare(case, *, enabled=False):
    global out, target, sidecar
    out = ROOT / 'jobs/test_workspace/map-gui' / case / uuid.uuid4().hex
    out.mkdir(parents=True)
    target = out / 'Assembly-CSharp.dll'
    shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', target)
    sidecar = target.with_suffix('.dll.cim2mod.json')
    if enabled:
        # Exact persisted precondition at the earlier map-enabled boundary.
        file_storage.backup(target, out / 'backups')
        editor = mod.AssemblyEditor(target)
        try:
            editor.patch_map_recovery(True)
        finally:
            editor.close()


def methods(path):
    assembly = AssemblyDefinition.ReadAssembly(str(path))
    try:
        excluded = {str(method.FullName) for method in _targets(assembly.MainModule)}
        return {str(method.FullName): _fingerprint(method) for owner in assembly.MainModule.Types
                if str(owner.Name) != 'CIM2MapRecoveryV1' for method in owner.Methods
                if method.HasBody and str(method.FullName) not in excluded}
    finally:
        assembly.Dispose()


def inspect(method):
    editor = mod.AssemblyEditor(target)
    try:
        return getattr(editor, method)()
    finally:
        editor.close()


def pair():
    return target.read_bytes(), sidecar.read_bytes() if sidecar.exists() else None


def run_scoped_save_and_drafts():
    _prepare('scoped')
    original = methods(target)
    original_weights = inspect('citizen_values')
    with RealEditorWindow(out / 'backups') as ui:
        ui.window.activate_page('repairs')
        repair = ui.window._pages['repairs']
        assert not repair.editors['fixes.map_recovery'].isEnabled()
        ui.read(target)
        assert not ui.errors, ui.errors
        assert not ui.session.snapshot.values['fixes.map_recovery']
        assert repair.editors['fixes.map_recovery'].isEnabled()
        previous_identity = ui.session.snapshot.identity
        ui.read(out / 'Other.dll')
        assert ui.errors and ui.session.snapshot.identity == previous_identity
        assert ui.window.path_label.full_path == str(target.resolve())
        ui.errors.clear()
        ui.session.set_value('fixes.map_recovery', True)
        ui.session.set_value('transit.group_penalty', '204800')
        ui.session.set_value('daily.morning_minutes', '08:00')
        ui.save(SaveScope.MAP_FIX)
        assert not ui.errors, ui.errors
        assert inspect('map_recovery_settings')
        assert methods(target) == original, 'Map-only save changed unrelated IL'
        assert inspect('citizen_values') == original_weights
        assert ui.session.raw_value('transit.group_penalty') == '204800'
        assert ui.session.raw_value('daily.morning_minutes') == '08:00'
        assert not inspect('schedule_settings')['enabled']
        print('PASS Qt map scoped save, invalid selection identity, unchanged IL/weights and held drafts', flush=True)


def run_actual_state_cancel_and_restore():
    _prepare('state', enabled=True)
    original = methods(ROOT / 'data/test_Assembly-CSharp.dll')
    with RealEditorWindow(out / 'backups') as ui:
        ui.read(target)
        assert ui.session.snapshot.values['fixes.map_recovery']
        meta = json.loads(sidecar.read_text(encoding='utf-8'))
        meta['game_fixes']['map_recovery'] = False
        sidecar.write_text(json.dumps(meta), encoding='utf-8')
        ui.read(target)
        assert ui.session.snapshot.values['fixes.map_recovery'], 'Metadata overrode actual executable state'
        ui.session.set_value('fixes.map_recovery', False)
        before = pair()
        with patch('ui.operation_dialogs.confirm_save', return_value=False):
            assert not ui.window.request_save(SaveScope.MAP_FIX)
        assert pair() == before
        ui.save(SaveScope.MAP_FIX)
        assert not ui.errors and not inspect('map_recovery_settings'), ui.errors
        assert methods(target) == original
        ui.session.set_value('fixes.map_recovery', True)
        ui.save(SaveScope.MAP_FIX)
        ui.restore()
        assert not ui.errors and mod.sha256(target) == mod.EXPECTED_ASSEMBLY_SHA256, ui.errors
        assert not ui.session.snapshot.values['fixes.map_recovery']
        print('PASS Qt map actual state, metadata resistance, cancel, disable/re-enable and pristine restore', flush=True)


def run_restore_readback_failure():
    _prepare('restore')
    with RealEditorWindow(out / 'backups') as ui:
        ui.read(target)
        assert not ui.errors, ui.errors
        ui.session.set_value('fixes.map_recovery', True)
        ui.save(SaveScope.MAP_FIX)
        before = pair()
        original_reader = mod.AssemblyEditor.map_recovery_settings
        def fail_selected_readback(editor):
            if Path(editor.path).resolve() == target.resolve():
                raise RuntimeError('controlled restore readback failure')
            return original_reader(editor)
        with patch.object(mod.AssemblyEditor, 'map_recovery_settings', new=fail_selected_readback):
            ui.restore()
        assert len(ui.errors) == 1 and 'controlled restore readback failure' in str(ui.errors[0]), ui.errors
        assert ui.errors[0].file_state == 'rolled_back'
        ui.errors.clear()
        assert pair() == before, 'Failed restore did not roll back the selected file pair'
        assert ui.session.snapshot.values['fixes.map_recovery']
        ui.restore()
        assert not ui.errors and mod.sha256(target) == mod.EXPECTED_ASSEMBLY_SHA256, ui.errors
        print('PASS Qt map real enable, restore readback failure rollback and successful retry', flush=True)


def run_mixed_save_commit_failure_and_invalid():
    _prepare('mixed')
    with RealEditorWindow(out / 'backups') as ui:
        ui.window.activate_page('repairs')
        repair = ui.window._pages['repairs']
        ui.read(target)
        assert not ui.errors, ui.errors
        # A mixed save and a subsequent map-only disable preserve custom settings/UI repair.
        ui.session.set_value('fixes.map_recovery', True)
        ui.session.set_value('fixes.ui_mesh_capacity', True)
        ui.session.set_value('transit.group_penalty', '204800')
        ui.session.set_value('transit.search_strength', '1024')
        ui.save()
        assert not ui.errors, ui.errors
        assert inspect('map_recovery_settings') and inspect('group_penalty') == 204800
        assert inspect('game_fix_settings')['ui_mesh_capacity']
        schedule = inspect('schedule_settings')
        assert schedule['transit_search_strength'] == 1024
        preserved = methods(target)
        ui.session.set_value('fixes.map_recovery', False)
        ui.save(SaveScope.MAP_FIX)
        assert not ui.errors, ui.errors
        assert methods(target) == preserved and inspect('schedule_settings') == schedule
        assert inspect('game_fix_settings')['ui_mesh_capacity']
        ui.session.set_value('fixes.map_recovery', True)
        before = pair()
        with patch.object(file_storage, 'commit_file_pair', side_effect=OSError('controlled commit failure')):
            ui.save(SaveScope.MAP_FIX)
        assert len(ui.errors) == 1 and 'controlled commit failure' in str(ui.errors[0]), ui.errors
        ui.errors.clear()
        assert pair() == before
        assert not ui.session.snapshot.values['fixes.map_recovery']
        assert ui.session.raw_value('fixes.map_recovery') is True
        # Fresh invalid selection never creates a writable session.
        before_hash = mod.sha256(target)
        sidecar.write_text('{}', encoding='utf-8')
        ui.window.set_session(None)
        ui.read(target)
        assert ui.errors and ui.session is None
        assert not repair.editors['fixes.map_recovery'].isEnabled()
        assert not ui.window.request_save(SaveScope.MAP_FIX)
        assert mod.sha256(target) == before_hash
        assert not [folder for folder in out.iterdir() if folder.is_dir() and '.cim2mod.' in folder.name]
        print('PASS Qt real map: actual state, scoped save, preserved drafts/IL, cancel, transactional restore/rollback and invalid selection')
