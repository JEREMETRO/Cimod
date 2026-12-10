"""Real isolated DLL persistence, combined saves and failed commit recovery."""
import json
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch
from assembly_editor import AssemblyEditor
from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import SaveScope
from model_settings import EXPECTED_ASSEMBLY_SHA256
import file_storage

ROOT = Path(__file__).resolve().parents[1]


class HiDpiEditorTests(unittest.TestCase):
    def setUp(self):
        folder = ROOT / 'jobs/test_workspace/hidpi-editor'
        folder.mkdir(parents=True, exist_ok=True)
        self.temporary = tempfile.TemporaryDirectory(dir=folder)
        self.addCleanup(self.temporary.cleanup)
        self.folder = Path(self.temporary.name)
        self.target = self.folder / 'Assembly-CSharp.dll'
        shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', self.target)
        self.sidecar = self.target.with_suffix('.dll.cim2mod.json')

    def pair(self):
        return self.target.read_bytes(), self.sidecar.read_bytes() if self.sidecar.exists() else None

    def editor(self):
        editor = AssemblyEditor(self.target)
        self.addCleanup(editor.close)
        return editor

    def test_roundtrip_noop_metadata_and_stale_sidecar(self):
        editor = self.editor()
        self.assertEqual(editor.hidpi_settings(), {'enabled': False})
        before = self.pair()
        editor.apply_hidpi_settings({'enabled': False})
        self.assertEqual(self.pair(), before)
        editor.sidecar_meta.update(unknown={'keep': [1, 2]}, hidpi={'future': {'keep': True}},
                                   plan_schedule={'enabled': False, 'private': 23})
        editor.apply_hidpi_settings({'enabled': True})
        self.assertEqual(editor.hidpi_settings(), {'enabled': True})
        before = self.pair()
        editor.apply_hidpi_settings({'enabled': True})
        self.assertEqual(self.pair(), before)
        editor.close()
        meta = json.loads(self.sidecar.read_text(encoding='utf-8'))
        meta['hidpi']['enabled'] = False
        self.sidecar.write_text(json.dumps(meta), encoding='utf-8')
        reopened = self.editor()
        self.assertEqual(reopened.hidpi_settings(), {'enabled': True})
        reopened.apply_hidpi_settings({'enabled': False})
        self.assertEqual(reopened.hidpi_settings(), {'enabled': False})
        final = json.loads(self.sidecar.read_text(encoding='utf-8'))
        self.assertEqual(final['hidpi'], {'future': {'keep': True}, 'enabled': False, 'schema_version': 1})
        self.assertEqual(final['unknown'], {'keep': [1, 2]})
        self.assertEqual(final['plan_schedule'], {'enabled': False, 'private': 23})

    def test_invalid_public_settings_leave_pair_unchanged(self):
        editor = self.editor()
        before = self.pair()
        for settings in (None, {}, {'enabled': 1}, {'enabled': 'true'},
                         {'enabled': True, 'scale_percent': 175}):
            with self.subTest(settings=settings), self.assertRaises(ValueError):
                editor.apply_hidpi_settings(settings)
            self.assertEqual(self.pair(), before)

    def test_failed_metadata_commit_restores_pair_and_reusable_editor(self):
        editor = self.editor()
        editor.apply_hidpi_settings({'enabled': True})
        before = self.pair()
        replace = file_storage.os.replace
        def fail_metadata(source, destination):
            if str(source).endswith('.cim2mod.hidpi.tmp.cim2mod.json'):
                raise OSError('controlled high-DPI metadata commit failure')
            return replace(source, destination)
        with patch.object(file_storage.os, 'replace', side_effect=fail_metadata):
            with self.assertRaises(OSError):
                editor.apply_hidpi_settings({'enabled': False})
        self.assertEqual(self.pair(), before)
        self.assertEqual(editor.hidpi_settings(), {'enabled': True})
        self.assertTrue(editor._method_tokens)
        self.assertFalse(list(self.folder.glob('*.tmp*')))

    def test_unified_service_save_preserves_component_and_unknown_metadata(self):
        self.sidecar.write_text(json.dumps({'base_sha256': EXPECTED_ASSEMBLY_SHA256,
            'modified_sha256': file_storage.sha256(self.target), 'unknown': {'keep': 1},
            'plan_schedule': {'enabled': False, 'hidden': [3]},
            'hidpi': {'future': {'keep': 2}}}), encoding='utf-8')
        service = EditorService(self.folder / 'backups')
        snapshot = service.inspect(self.target)
        self.assertIs(snapshot.values['hidpi.enabled'], False)
        session = EditorSession(snapshot)
        session.set_value('hidpi.enabled', True)
        session.set_value('transit.group_penalty', '204800')
        result = service.save(snapshot, session.validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES)
        self.assertTrue(result.changed)
        self.assertIs(result.snapshot.values['hidpi.enabled'], True)
        self.assertEqual(result.snapshot.values['transit.group_penalty'], 204800)
        self.assertEqual(result.snapshot.metadata['unknown'], {'keep': 1})
        self.assertEqual(result.snapshot.metadata['hidpi']['future'], {'keep': 2})
        self.assertEqual(result.snapshot.metadata['plan_schedule']['hidden'], [3])
        session.accept_saved(result.snapshot, SaveScope.ALL_CHANGES)
        session.set_value('transit.group_penalty', '307200')
        result = service.save(result.snapshot, session.validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES)
        self.assertIs(result.snapshot.values['hidpi.enabled'], True)
        self.assertEqual(result.snapshot.metadata['hidpi']['future'], {'keep': 2})
        session.accept_saved(result.snapshot, SaveScope.ALL_CHANGES)
        session.set_value('hidpi.enabled', False)
        restored = service.restore(result.snapshot, result.backup)
        self.assertIs(restored.snapshot.values['hidpi.enabled'], False)
        self.assertEqual(restored.snapshot.identity.dll_sha256, EXPECTED_ASSEMBLY_SHA256)


if __name__ == '__main__':
    unittest.main(verbosity=2)
