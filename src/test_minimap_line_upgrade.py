"""Old enabled object repair upgrades through the existing save-all flow."""
from pathlib import Path
import json
import os
import tempfile
import unittest

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope, validate_draft
from file_storage import sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256

ROOT = Path(__file__).resolve().parents[1]
KEY = 'fixes.object_display'
FLAG = KEY + '_requires_upgrade'


class UpgradeTests(unittest.TestCase):
    def test_upgrade_scopes_and_disable(self):
        snapshot = EditorSnapshot(FileIdentity(Path('old.dll'), '0' * 64, None),
                                  {KEY: True, FLAG: True}, {}, 'fixture')
        for scope in SaveScope:
            changes = validate_draft(snapshot, {}, False, scope)
            self.assertEqual(changes.dirty_keys, frozenset({KEY}) if scope == SaveScope.ALL_CHANGES else frozenset())
        changes = validate_draft(snapshot, {KEY: False}, False, SaveScope.ALL_CHANGES)
        self.assertEqual(changes.dirty_keys, frozenset({KEY}))
        self.assertIs(changes.values[KEY], False)

    def test_actual_save_button_offers_unchanged_upgrade(self):
        from qt_test_support import synthetic_session
        from ui.app import create_application
        from ui.window import ModifierWindow
        application = create_application(['minimap-upgrade'])
        original = synthetic_session().snapshot
        values = dict(original.values, **{KEY: True, FLAG: True})
        window = ModifierWindow(None)
        try:
            window.set_session(EditorSession(EditorSnapshot(original.identity, values, original.metadata, original.compatibility)))
            self.assertTrue(window.save_button.isEnabled())
            values[FLAG] = False
            window.set_session(EditorSession(EditorSnapshot(original.identity, values, original.metadata, original.compatibility)))
            self.assertFalse(window.save_button.isEnabled())
        finally:
            window.close(); window.deleteLater(); application.processEvents()

    def test_actual_legacy_dll_upgrade_preserves_other_values_and_metadata(self):
        from test_minimap_line_patch import fresh, install_legacy_map
        out = ROOT / 'jobs/minimap-display-20261104/upgrade'
        out.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=out) as temporary:
            folder = Path(temporary); target = folder / 'Assembly-CSharp.dll'
            assembly = fresh()
            try:
                install_legacy_map(assembly.MainModule, 1)
                assembly.Write(str(target))
            finally:
                assembly.Dispose()
            before_hash = sha256(target)
            future = {'nested': {'preserve': [37, 'unknown']}}
            target.with_suffix('.dll.cim2mod.json').write_text(json.dumps({
                'base_sha256': EXPECTED_ASSEMBLY_SHA256, 'modified_sha256': before_hash,
                'plan_schedule': {'enabled': False}, 'future_minimap': future}), encoding='utf-8')
            service = EditorService(folder / 'backups')
            before = service.inspect(target)
            self.assertIs(before.values[KEY], True)
            self.assertIs(before.values[FLAG], True)
            session = EditorSession(before)
            self.assertFalse(session.active_dirty_keys)
            changes = session.validate(SaveScope.ALL_CHANGES)
            self.assertEqual(changes.dirty_keys, frozenset({KEY}))
            saved = service.save(before, changes, SaveScope.ALL_CHANGES)
            self.assertTrue(saved.changed)
            self.assertEqual(saved.snapshot.values, dict(before.values, **{FLAG: False}))
            self.assertEqual(saved.snapshot.metadata['future_minimap'], future)
            self.assertEqual(sha256(saved.backup.backup_path), before_hash)
            self.assertFalse(EditorSession(saved.snapshot).validate(SaveScope.ALL_CHANGES).dirty_keys)
            (out / 'result.json').write_text(json.dumps({'passed': True, 'original_sha256': before_hash,
                'upgraded_sha256': sha256(target), 'only_changed_value': FLAG,
                'backup_preserved': True, 'unknown_metadata_preserved': True}, indent=2), encoding='utf-8')


if __name__ == '__main__':
    unittest.main()
