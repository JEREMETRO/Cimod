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
    return dict(ok=True,sha256=records,font_upgrade=upgraded)
