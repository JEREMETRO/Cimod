from pathlib import Path
import shutil
from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import SaveScope, ValidatedChanges
from file_storage import sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256


def test_classic(source):
    if sha256(source)!=EXPECTED_ASSEMBLY_SHA256 or 'test_workspace' not in source.parts:
        raise ValueError('Expected private test fixture')
    target = source.with_name('Classic.dll')
    if target.exists():
        raise FileExistsError(target)
    shutil.copyfile(source,target)
    service = EditorService(target.parent/'backups')
    snapshot = service.inspect(target)
    assert snapshot.values['transit.candidate_percent']==10
    records = []
    for changes in [{'fixes.stage_transit':True,'fixes.bus_timetable':True,'simulation.enabled':True,
                     'transit.service_enabled':True,'transit.search_strength':'256'},
                    {'fixes.bus_timetable':False,'transit.candidate_percent':'0'}]:
        session = EditorSession(snapshot)
        for key,value in changes.items():
            session.set_value(key,value)
        edits = session.validate(SaveScope.ALL_CHANGES)
        if not isinstance(edits,ValidatedChanges):
            raise ValueError(str(edits))
        snapshot = service.save(snapshot,edits,SaveScope.ALL_CHANGES).snapshot
        for key,value in changes.items():
            assert str(snapshot.values[key])==str(value),key
        assert snapshot.values['simulation.enabled'] and snapshot.values['fixes.stage_transit']
        if not records:
            assert snapshot.values['transit.candidate_percent']==10
        records.append(sha256(target))
        shutil.copyfile(target,target.with_name(records[-1]+'.dll'))
    legacy = source.with_name('Upgrade.dll')
    upgraded = False
    if legacy.exists():
        snapshot = service.inspect(legacy)
        assert snapshot.values['hidpi.enabled'] and snapshot.values['hidpi.requires_upgrade']
        assert snapshot.values['transit.candidate_percent'] == 20
        session = EditorSession(snapshot)
        session.set_value('transit.candidate_percent','10')
        edits = session.validate(SaveScope.ALL_CHANGES)
        assert isinstance(edits,ValidatedChanges) and 'hidpi.enabled' in edits.dirty_keys
        saved = service.save(snapshot,edits,SaveScope.ALL_CHANGES).snapshot
        assert saved.values['hidpi.enabled'] and not saved.values['hidpi.requires_upgrade']
        assert saved.values['transit.candidate_percent']==10 and saved.values['fixes.bus_timetable']
        upgraded = True
    upgrades = {}
    for version in ('292','291'):
        for kind in ('Bus','Both'):
            old = source.with_name(f'{kind}{version}.dll')
            if old.is_file():
                upgrades[old.name] = test_update_only(old,display=kind=='Both')
    for name in ('Ui292.dll','Editor292.dll','Both293.dll','Loop293.dll','Window293.dll'):
        ui = source.with_name(name)
        if ui.is_file():
            upgrades[ui.name] = test_update_only(ui,display=True,display_update=name!='Window293.dll')
    return dict(ok=True,sha256=records,font_upgrade=upgraded,updates=upgrades)


def test_update_only(target, *, display, bus_update=True, display_update=None):
    """Open the real presenter and save an existing patch without changing any setting."""
    import json
    from application.settings_schema import FIELDS
    from ui import copy
    from ui.window import ModifierWindow
    from ui.operation_dialogs import _change_lines
    from PySide6.QtWidgets import QApplication
    app = QApplication.instance() or QApplication([])
    assert 'test_workspace' in target.parts and target.is_file()
    service = EditorService(target.parent/'backups')
    original = sha256(target)
    side = Path(str(target)+'.cim2mod.json')
    original_config = sha256(side)
    snapshot = service.inspect(target)
    values = snapshot.values
    if display_update is None:
        display_update = display
    key = 'fixes.bus_timetable'
    assert values[key] and values[key+'_requires_upgrade'] is bus_update
    assert values['hidpi.enabled'] is display and values['hidpi.requires_upgrade'] is display_update
    session = EditorSession(snapshot)
    assert not session.active_dirty_keys and not session.held_dirty_keys
    edits = session.validate(SaveScope.ALL_CHANGES)
    expected = {key} if bus_update else set()
    if display_update:expected.add('hidpi.enabled')
    assert isinstance(edits,ValidatedChanges) and edits.dirty_keys==expected, repr(edits.dirty_keys)
    assert all('升级（保持启用）' in line for line in _change_lines(edits))
    assert not session.validate(SaveScope.STAGE_FIX).dirty_keys
    # Cancelling or switching the feature off must still respect the user's choice.
    disabled = EditorSession(snapshot)
    disabled.set_value(key,False)
    switched = disabled.validate(SaveScope.ALL_CHANGES)
    assert not switched.values[key] and any('关闭' in line for line in _change_lines(switched))
    window = ModifierWindow(None,backup_root=service.backup_root)
    window.set_session(session)
    window.refresh_state(copy.CLEAN)
    assert window.save_button.isEnabled() and '检测到补丁更新' in window.state_label.text(),window.state_label.text()
    actions = []
    window.saveScopeRequested.connect(actions.append)
    window.save_button.click()
    assert actions == ['all_changes']
    window.set_busy(True)
    assert not window.save_button.isEnabled()
    window.set_busy(False)
    assert (sha256(target),sha256(side))==(original,original_config)
    saved = service.save(snapshot,edits,SaveScope.ALL_CHANGES)
    assert saved.changed and saved.backup and sha256(saved.backup.backup_path)==original
    assert saved.backup.sidecar_backup_path and sha256(saved.backup.sidecar_backup_path)==original_config
    assert original!=sha256(target)
    reread = service.inspect(target)
    for name in FIELDS:
        assert values.get(name)==reread.values.get(name),name
    assert not reread.values[key+'_requires_upgrade'] and not reread.values['hidpi.requires_upgrade']
    window.set_session(EditorSession(reread))
    assert not window.save_button.isEnabled()
    window.deleteLater()
    app.processEvents()
    again = EditorSession(reread).validate(SaveScope.ALL_CHANGES)
    assert not again.dirty_keys
    after = sha256(target),sha256(side)
    assert json.loads(side.read_text(encoding='utf8'))['modified_sha256']==after[0]
    assert not service.save(reread,again,SaveScope.ALL_CHANGES).changed
    assert (sha256(target),sha256(side))==after
    return dict(original=original,original_config=original_config,sha256=after[0],sidecar=after[1],keys=sorted(edits.dirty_keys),
                settings=len(FIELDS),buttons='enabled then disabled',repeat='unchanged')
