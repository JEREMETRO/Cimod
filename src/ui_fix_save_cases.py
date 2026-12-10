"""Isolated real Qt repair cases; each registered entry owns one bounded flow.

The original repeated state transitions stay together. Splitting resets only
between independent scenarios; setup uses the real editor, never mocked writes.
"""
from pathlib import Path
import gc
import json
import shutil
from unittest.mock import patch

from PySide6.QtWidgets import QCheckBox
import cim2_modifier as mod
import file_storage
from application.settings_schema import SaveScope
from qt_test_support import RealEditorWindow

ROOT = Path(__file__).resolve().parents[1]


def _out(case):
    result = ROOT / 'jobs/test_workspace/ui-fix-save' / case
    result.mkdir(parents=True, exist_ok=True)
    return result


def _pristine(out, name):
    target = out / name
    shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', target)
    target.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
    return target


def file_pair(path):
    sidecar = path.with_suffix('.dll.cim2mod.json')
    return path.read_bytes(), sidecar.read_bytes() if sidecar.exists() else None


def run_toggles(daily):
    out = _out('daily-' + str(daily))
    with RealEditorWindow(out / 'backups') as ui:
        target = out / f'daily-{daily}.dll'
        shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', target)
        target.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
        ui.read(target)
        assert not ui.errors, ui.errors
        assert not ui.session.snapshot.values['fixes.ui_mesh_capacity']
        ui.session.set_daily_included(daily)
        if daily:
            ui.session.set_value('daily.morning_minutes', '07:31')
        for enabled in (True, True, False, False):
            ui.session.set_value('fixes.ui_mesh_capacity', enabled)
            ui.save()
            assert not ui.errors, ui.errors
            assert ui.session.snapshot.values['fixes.ui_mesh_capacity'] == enabled
            editor = mod.AssemblyEditor(target)
            try:
                assert editor.game_fix_settings() == {'ui_mesh_capacity': enabled, 'stage_transit': False,
                                                       'multiplayer_sync': False}
                assert editor.schedule_settings()['enabled'] == daily
            finally:
                editor.close()
            gc.collect()
            assert not list(out.glob('*.cim2mod.work*')), 'staged save was not cleaned'
        print(f'Qt real save: daily={daily}, enable/repeat/disable/repeat passed', flush=True)


def run_restore_and_commit_failure():
    out = _out('restore')
    target = _pristine(out, 'Assembly-CSharp.dll')
    with RealEditorWindow(out / 'backups') as ui:
        ui.read(target)
        assert not ui.errors, ui.errors
        ui.session.set_value('fixes.ui_mesh_capacity', True)
        ui.save()
        ui.restore()
        assert not ui.errors, ui.errors
        assert not ui.session.snapshot.values['fixes.ui_mesh_capacity']
        assert not ui.session.current_value('fixes.ui_mesh_capacity')
        before = file_pair(target)
        assert not ui.save(), 'No-op save should not rewrite restored files'
        assert file_pair(target) == before
        print('Qt restore refreshes actual state; no-op save preserves original pair', flush=True)
        original_replace = file_storage.os.replace
        injected = [False]
        def fail_final_metadata(source, destination):
            if Path(destination) == target.with_suffix('.dll.cim2mod.json') and not injected[0]:
                injected[0] = True
                raise OSError('injected final GUI metadata failure')
            return original_replace(source, destination)
        ui.session.set_value('fixes.ui_mesh_capacity', True)
        with patch.object(file_storage.os, 'replace', side_effect=fail_final_metadata):
            ui.save(SaveScope.UI_FIX)
        assert injected[0] and len(ui.errors) == 1, ui.errors
        ui.errors.clear()
        assert file_pair(target) == before, 'Failed GUI commit changed the selected file pair'
        assert not ui.session.snapshot.values['fixes.ui_mesh_capacity']
        assert not list(out.glob('*.cim2mod.work*')) and not list(out.glob('*.cim2mod.rollback.*'))
        print('Qt final metadata commit failure preserves both selected files', flush=True)


def run_unknown_and_api_failures():
    out = _out('failures')
    target = _pristine(out, 'daily-True.dll')
    # Reproduce the previous daily=True toggle flow's final installed state.
    editor = mod.AssemblyEditor(target)
    try:
        editor.patch_daily_plan_schedule(morning_minutes=7 * 60 + 31)
        editor.patch_game_fixes(True)
        editor.patch_game_fixes(False)
    finally:
        editor.close()
    with RealEditorWindow(out / 'backups') as ui:
        # A trusted hash cannot authorize rewriting an unknown UI method body.
        import clr
        clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from Mono.Cecil import AssemblyDefinition
        from Mono.Cecil.Cil import OpCodes
        source = target
        target = out / 'unknown.dll'
        assembly = AssemblyDefinition.ReadAssembly(str(source))
        try:
            owner = next(t for t in assembly.MainModule.Types if str(t.Name) == 'UIDrawCall')
            method = next(m for m in owner.Methods if str(m.Name) == 'Set')
            method.Body.Instructions[0].OpCode = OpCodes.Nop
            method.Body.Instructions[0].Operand = None
            assembly.Write(str(target))
        finally:
            assembly.Dispose()
        sidecar = target.with_suffix('.dll.cim2mod.json')
        meta = json.loads(source.with_suffix('.dll.cim2mod.json').read_text(encoding='utf-8'))
        meta['modified_sha256'] = mod.sha256(target)
        sidecar.write_text(json.dumps(meta), encoding='utf-8')
        before = file_pair(target)
        ui.window.set_session(None)
        ui.read(target)
        assert len(ui.errors) == 1 and ui.session is None, ui.errors
        ui.window.activate_page('repairs')
        assert all(not widget.isEnabled() for widget in ui.window._pages['repairs'].editors.values())
        assert not ui.window.request_save(SaveScope.UI_FIX)
        assert before == file_pair(target), 'Unknown-structure selection/save changed the DLL'
        assert not list(out.glob('*.cim2mod.work*'))
        print('Qt unknown structure: no writable session and selected files unchanged', flush=True)

    # New API must preserve the selected file pair if metadata staging or commit fails.
    for fault in ('metadata-write', 'metadata-replace'):
        target = out / f'api-{fault}.dll'
        shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', target)
        sidecar = target.with_suffix('.dll.cim2mod.json')
        sidecar.unlink(missing_ok=True)
        before = target.read_bytes()
        original_write, original_replace = Path.write_text, mod.os.replace
        def fail_write(path, *args, **kwargs):
            if path != sidecar and 'cim2mod' in path.name:
                raise OSError('injected metadata staging failure')
            return original_write(path, *args, **kwargs)
        def fail_replace(source, destination):
            if Path(destination) == sidecar:
                raise OSError('injected metadata commit failure')
            return original_replace(source, destination)
        try:
            if fault == 'metadata-write':
                Path.write_text = fail_write
            else:
                mod.os.replace = fail_replace
            try:
                mod.AssemblyEditor(target).patch_game_fixes(True)
            except OSError:
                pass
            else:
                raise AssertionError('metadata fault was not exercised')
        finally:
            Path.write_text, mod.os.replace = original_write, original_replace
        assert target.read_bytes() == before and not sidecar.exists(), 'failed repair changed file pair'
        assert not list(out.glob(target.name + '.cim2mod*')), 'failed repair left staged files'
    print('new API metadata write/replace failures preserve original file pair and clean staging')
