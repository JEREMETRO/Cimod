"""Frozen migration regression. Operate only on a test copy."""
import json
import shutil
from pathlib import Path
from application.editor_service import EditorService, OperationError, _sidecar
from application.settings_schema import FIELDS
from model_settings import EXPECTED_ASSEMBLY_SHA256
from file_storage import sha256


def test_repair(source):
    from ui.copy import APP_TITLE
    assert APP_TITLE == 'Cimod 0.2.9.2'
    assert FIELDS['fixes.bus_timetable'].label == '启用可自定义间隔、支持上下行的时刻表'
    assert 'test_workspace' in source.parts and source.name=='Assembly-CSharp.dll'
    root=source.parent
    config=_sidecar(source)
    pristine=root/'original.dll'
    assert sha256(pristine)==EXPECTED_ASSEMBLY_SHA256
    before=sha256(source),sha256(config)
    settings=json.loads(config.read_text(encoding='utf-8'))['editor_settings']
    service=EditorService(root/'backups')
    try:
        service.inspect(source)
    except OperationError as error:
        assert error.code=='inspect_failed'
    else:
        raise AssertionError('Expected incompatible routing fixture')
    for actual,code in [(None,'need_original'),(source,'repair_failed')]:
        try:
            service.repair(source,actual)
        except OperationError as e:
            assert e.code==code, e.message
        else:
            raise AssertionError('Unsafe restore')
        assert before==(sha256(source),sha256(config))
    service.backup_root.mkdir(exist_ok=True)
    shutil.copyfile(pristine,service.backup_root/f'{source.name}.{EXPECTED_ASSEMBLY_SHA256[:16]}.bak')
    result=service.repair(source)
    assert before==(sha256(result.backup.backup_path),sha256(result.backup.sidecar_backup_path))
    assert before[0]!=sha256(source)
    values=result.snapshot.values
    assert values['transit.candidate_percent']==12
    for k in FIELDS:
        if k!='simulation.x64_enabled':
            assert values[k]==settings[k],k
    for k in ('simulation.enabled','fixes.stage_transit','fixes.bus_timetable'):
        assert values[k] is True
    assert json.loads(config.read_text(encoding='utf-8'))['modified_sha256']==sha256(source)
    return dict(ok=True,original=before,sha256=sha256(source),config=sha256(config),settings=len(FIELDS)-1)

