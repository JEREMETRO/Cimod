"""Actual DLL service migration of reviewed map and multiplayer predecessors."""
import gc
import json
from pathlib import Path
import shutil
import tempfile
from unittest.mock import patch

from app_paths import JOBS_ROOT, RESOURCE_ROOT
from assembly_editor import AssemblyEditor, EXPECTED_ASSEMBLY_SHA256, sha256
from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import SaveScope
import clr
clr.AddReference(str(RESOURCE_ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
import map_recovery_patch as maps
import multiplayer_sync_patch as multiplayer


base = JOBS_ROOT / 'test_workspace/repair-upgrade-save'
base.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory(dir=base) as temporary:
    root = Path(temporary)
    target = root / 'Assembly-CSharp.dll'
    shutil.copy2(RESOURCE_ROOT / 'data/test_Assembly-CSharp.dll', target)
    assembly = AssemblyDefinition.ReadAssembly(str(target))
    try:
        with patch.object(maps, 'BLOB', maps.LEGACY_BLOBS['f68472d']):
            maps.configure_map_recovery(assembly.MainModule, True)
        with patch.object(multiplayer, '_template', side_effect=multiplayer._legacy_template):
            multiplayer.set_enabled(assembly.MainModule, True)
        legacy = root / 'legacy.dll'
        assembly.Write(str(legacy))
    finally:
        assembly.Dispose()
    shutil.copy2(legacy, target)
    sidecar = target.with_suffix('.dll.cim2mod.json')
    future = {'keep': ['unrelated', 29]}
    sidecar.write_text(json.dumps(dict(base_sha256=EXPECTED_ASSEMBLY_SHA256,
        modified_sha256=sha256(target), plan_schedule={'enabled': False}, future=future)), encoding='utf-8')
    editor = AssemblyEditor(target)
    try:
        editor.patch_autosave(quicksave_enabled=True, interval_minutes=17,
                              daily_enabled=True, city_name='升级测试市', daily_directory=str(root))
    finally:
        editor.close()
    service = EditorService(root / 'backups')
    old = service.inspect(target)
    for name in ('map_recovery', 'multiplayer_sync'):
        assert old.values['fixes.' + name] is True
        assert old.values['fixes.' + name + '_requires_upgrade'] is True
    session = EditorSession(old)
    session.set_value('fixes.ui_mesh_capacity', True)
    scoped = service.save(old, session.validate(SaveScope.UI_FIX), SaveScope.UI_FIX)
    for name in ('map_recovery', 'multiplayer_sync'):
        assert scoped.snapshot.values['fixes.' + name + '_requires_upgrade'] is True, 'scoped save upgraded another component'
    session = EditorSession(scoped.snapshot)
    session.set_value('transit.group_penalty', 'invalid held out of repair scope')
    assert not session.validate(SaveScope.MAP_FIX).dirty_keys
    session = EditorSession(scoped.snapshot)
    changes = session.validate(SaveScope.ALL_CHANGES)
    assert changes.dirty_keys == frozenset({'fixes.map_recovery', 'fixes.multiplayer_sync'})
    result = service.save(scoped.snapshot, changes, SaveScope.ALL_CHANGES)
    assert result.changed
    for key, value in scoped.snapshot.values.items():
        expected = False if key.endswith('_requires_upgrade') else value
        assert result.snapshot.values[key] == expected, key
    assert result.snapshot.metadata['future'] == future
    assert not EditorSession(result.snapshot).validate(SaveScope.ALL_CHANGES).dirty_keys
    assert service.find_backup(result.snapshot.identity) is not None
    gc.collect()
print('PASS actual DLL: save-all migrates both reviewed repairs, scoped save preserves legacy, autosave and unknown metadata retained')
