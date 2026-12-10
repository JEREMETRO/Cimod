"""Real staged autosave writes through the same service used by Save All."""
import json
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch
from application.editor_service import EditorService, OperationError
from application.editor_session import EditorSession
from application.settings_schema import SaveScope
from assembly_editor import AssemblyEditor

ROOT = Path(__file__).resolve().parents[1]

class AutosaveFileTests(unittest.TestCase):
    def setUp(self):
        root = ROOT / 'jobs/test_workspace/ui-autosave'
        root.mkdir(parents=True, exist_ok=True)
        self.folder = tempfile.TemporaryDirectory(dir=root)
        self.addCleanup(self.folder.cleanup)
        self.target = Path(self.folder.name) / 'Assembly-CSharp.dll'
        shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', self.target)
        self.service = EditorService(Path(self.folder.name) / 'backups')

    def save(self, draft):
        changes = draft.validate(SaveScope.ALL_CHANGES)
        self.assertFalse(isinstance(changes, tuple), changes)
        result = self.service.save(draft.snapshot, changes, SaveScope.ALL_CHANGES)
        draft.accept_saved(result.snapshot, SaveScope.ALL_CHANGES)
        return result

    def test_actual_save_all_autosave_stage_transit_and_independent_followup(self):
        draft = EditorSession(self.service.inspect(self.target))
        self.assertEqual(draft.snapshot.values['autosave.city_name'], '')
        for key, value in {'autosave.quicksave_enabled': True,
                           'autosave.interval_minutes': '19',
                           'autosave.daily_enabled': True,
                           'autosave.auto_city': False,
                           'autosave.city_name': '秋山市',
                           'autosave.daily_directory': str(Path(self.folder.name) / '中文 存档'),
                           'fixes.stage_transit': True,
                           'transit.service_enabled': True,
                           'transit.search_strength': '256'}.items():
            draft.set_value(key, value)
        saved = self.save(draft)
        self.assertTrue(saved.changed)
        self.assertFalse(draft.active_dirty_keys)
        editor = AssemblyEditor(self.target)
        try:
            self.assertEqual(editor.autosave_settings()['interval_minutes'], 19)
            self.assertTrue(editor.autosave_settings()['daily_enabled'])
            self.assertTrue(editor.game_fix_settings()['stage_transit'])
            self.assertTrue(editor.schedule_settings()['transit_service_enabled'])
        finally:
            editor.close()
        # A later unrelated save keeps the executable autosave getters intact.
        draft.set_value('transit.group_penalty', '204800')
        unrelated = draft.validate(SaveScope.ALL_CHANGES)
        self.assertEqual(unrelated.dirty_keys, frozenset({'transit.group_penalty'}))
        self.save(draft)
        self.assertEqual(draft.snapshot.values['autosave.city_name'], '秋山市')
        self.assertEqual(draft.snapshot.values['autosave.interval_minutes'], 19)
        self.assertTrue(draft.snapshot.values['autosave.daily_enabled'])
        draft.set_value('autosave.auto_city', True)
        self.save(draft)
        self.assertEqual(draft.snapshot.values['autosave.city_name'], '')
        self.assertTrue(draft.snapshot.values['autosave.daily_enabled'])
        draft.set_value('autosave.quicksave_enabled', False)
        draft.set_value('autosave.daily_enabled', False)
        draft.set_value('fixes.stage_transit', False)
        self.save(draft)
        self.assertEqual(draft.snapshot.values['autosave.interval_minutes'], 19)
        self.assertFalse(draft.snapshot.values['fixes.stage_transit'])
        self.assertTrue(draft.snapshot.values['transit.service_enabled'])

    def test_autosave_backend_failure_keeps_original_pair_and_drafts(self):
        snapshot = self.service.inspect(self.target)
        draft = EditorSession(snapshot)
        draft.set_value('autosave.quicksave_enabled', True)
        draft.set_value('transit.group_penalty', '204800')
        before = self.target.read_bytes()
        with patch.object(AssemblyEditor, 'patch_autosave', side_effect=RuntimeError('injected autosave failure')):
            with self.assertRaises(OperationError) as caught:
                self.save(draft)
        self.assertEqual(caught.exception.file_state, 'unchanged')
        self.assertEqual(self.target.read_bytes(), before)
        self.assertFalse(self.target.with_suffix('.dll.cim2mod.json').exists())
        self.assertTrue(draft.current_value('autosave.quicksave_enabled'))
        self.assertIn('autosave.quicksave_enabled', draft.active_dirty_keys)
        self.assertIn('transit.group_penalty', draft.active_dirty_keys)

    def test_legacy_preview_upgrades_on_save_all_and_preserves_exact_repair_scope(self):
        import clr
        from file_storage import sha256
        from model_settings import EXPECTED_ASSEMBLY_SHA256
        from test_autosave_name_upgrade import install_legacy, SETTINGS
        from Mono.Cecil import AssemblyDefinition
        legacy = self.target.with_name('legacy.dll')
        assembly = AssemblyDefinition.ReadAssembly(str(self.target))
        try:
            install_legacy(assembly.MainModule)
            assembly.Write(str(legacy))
        finally:
            assembly.Dispose()
        shutil.copy2(legacy, self.target)
        self.target.with_suffix('.dll.cim2mod.json').write_text(json.dumps({
            'base_sha256': EXPECTED_ASSEMBLY_SHA256, 'modified_sha256': sha256(self.target),
            'private': {'keep': 9}}), encoding='utf-8')
        draft = EditorSession(self.service.inspect(self.target))
        self.assertTrue(draft.snapshot.values['autosave.requires_upgrade'])
        # Exact repair scope changes the selected repair alone.
        draft.set_value('fixes.map_recovery', True)
        changes = draft.validate(SaveScope.MAP_FIX)
        result = self.service.save(draft.snapshot, changes, SaveScope.MAP_FIX)
        self.assertTrue(result.snapshot.values['autosave.requires_upgrade'])
        draft.accept_saved(result.snapshot, SaveScope.MAP_FIX)
        # Save All upgrades the known preview runtime even if its settings match.
        self.assertFalse(draft.active_dirty_keys)
        self.save(draft)
        self.assertFalse(draft.snapshot.values['autosave.requires_upgrade'])
        self.assertTrue(draft.snapshot.values['fixes.map_recovery'])
        editor = AssemblyEditor(self.target)
        try:
            self.assertEqual(editor.autosave_settings(), SETTINGS)
            self.assertEqual(editor.sidecar_meta['private'], {'keep': 9})
        finally:
            editor.close()

if __name__ == '__main__':
    unittest.main(defaultTest='AutosaveFileTests.test_actual_save_all_autosave_stage_transit_and_independent_followup', verbosity=2)
