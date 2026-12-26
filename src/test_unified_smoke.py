"""Real file-service smoke used unchanged by the frozen product self-check."""
from pathlib import Path
import json
import shutil
from unittest.mock import patch

import cli_smoke
from file_storage import sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256

root = Path(__file__).resolve().parents[1]
out = root / 'jobs/test_workspace/unified-smoke'
out.mkdir(parents=True, exist_ok=True)
source = out / 'Source.dll'
shutil.copy2(root / 'data/test_Assembly-CSharp.dll', source)
source.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
before = source.read_bytes()
# A prior run leaves this target's sidecar behind. The new pristine source
# deliberately has none; resetting its destination must reset the whole pair.
(out / 'AllFeatures.dll.cim2mod.json').write_text(json.dumps({
    'base_sha256': EXPECTED_ASSEMBLY_SHA256, 'modified_sha256': '0' * 64}), encoding='utf-8')
with patch.object(cli_smoke, 'BACKUP_ROOT', out / 'backups'):
    try:
        cli_smoke._unified_smoke_test(source, b'not the original game')
    except ValueError as error:
        assert 'original DLL' in str(error)
    else:
        raise AssertionError('An unverified baseline was used for the engine switch')
    result = cli_smoke._unified_smoke_test(source)
assert source.read_bytes() == before, 'self-check modified its source DLL'
target = Path(result['path'])
assert target.parent == out and result['sha256'] == sha256(target)
values = result['verified_settings']
assert all(values[key] is True for key in (
    'simulation.enabled',
    'fixes.ui_mesh_capacity', 'fixes.object_display', 'fixes.pov_camera', 'fixes.stage_transit', 'fixes.map_recovery',
    'fixes.multiplayer_sync', 'hidpi.enabled', 'autosave.quicksave_enabled', 'autosave.daily_enabled'))
assert values['autosave.interval_minutes'] == 1
assert values['autosave.city_name'] == '联合验证市'
meta = json.loads(target.with_suffix('.dll.cim2mod.json').read_text(encoding='utf-8'))
assert meta['modified_sha256'] == result['sha256']
# Read executable state independently of both the selected draft and sidecar.
from assembly_editor import AssemblyEditor
editor = AssemblyEditor(target)
try:
    assert editor.pov_camera_settings() is True
    assert editor.hidpi_settings() == {'enabled': True}
finally:
    editor.close()
assert not any(name == 'ui' or name.startswith(('ui.', 'PySide6', 'tkinter'))
               for name in __import__('sys').modules), 'CLI smoke loaded desktop modules'
print('PASS unified product smoke: real service save/readback, HiDPI, autosave and source isolation')
