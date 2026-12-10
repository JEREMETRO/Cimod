"""Verify independent, composable bus patch saves with an isolated native DLL."""
import json
import os
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch

from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import SaveScope
from assembly_editor import AssemblyEditor
from file_storage import sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256


ROOT = Path(__file__).resolve().parents[1]
BUS_KEY = 'fixes.bus_timetable'


class BusTimetableEditorTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory(prefix='cim2-bus-editor-')
        self.addCleanup(self.directory.cleanup)
        folder = Path(self.directory.name)
        self.target = folder / 'Assembly-CSharp.dll'
        self.sidecar = self.target.with_suffix('.dll.cim2mod.json')
        shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', self.target)
        self.service = EditorService(folder / 'backups')
        self.sidecar.write_text(json.dumps({
            'base_sha256': EXPECTED_ASSEMBLY_SHA256,
            'modified_sha256': sha256(self.target),
            'bus_timetable': {'enabled': True, 'future': {'keep': 5}},
            'plan_schedule': {'enabled': False, 'future': {'keep': 2}},
            'future': ['untouched'],
        }), encoding='utf-8')

    def save(self, session, scope):
        snapshot = session.snapshot
        changes = session.validate(scope)
        result = self.service.save(snapshot, changes, scope)
        session.accept_saved(result.snapshot, scope)
        return result

    def test_component_save_preserves_draft_metadata_and_other_components(self):
        session = EditorSession(self.service.inspect(self.target))
        self.assertIs(session.snapshot.values[BUS_KEY], False)
        original_penalty = session.snapshot.values['transit.group_penalty']
        wanted_penalty = original_penalty + 1
        session.set_value(BUS_KEY, True)
        session.set_value('transit.group_penalty', str(wanted_penalty))
        with patch('application.native_runtime.NativeRuntimeManager.prepare',
                   side_effect=AssertionError('Independent bus save entered native runtime preparation.')):
            result = self.save(session, SaveScope.BUS_TIMETABLE_FIX)
        self.assertEqual(session.active_dirty_keys, {'transit.group_penalty'})
        self.assertTrue(result.changed)
        self.assertTrue(result.backup.backup_path.is_file())
        self.assertIs(result.snapshot.values[BUS_KEY], True)
        self.assertEqual(result.snapshot.values['transit.group_penalty'], original_penalty)
        self.assertEqual(result.snapshot.metadata['bus_timetable']['future'], {'keep': 5})
        self.assertEqual(result.snapshot.metadata['future'], ['untouched'])

        session.set_value('hidpi.enabled', True)
        session.set_value('fixes.stage_transit', True)
        result = self.save(session, SaveScope.ALL_CHANGES)
        self.assertIs(result.snapshot.values[BUS_KEY], True)
        self.assertIs(result.snapshot.values['hidpi.enabled'], True)
        self.assertIs(result.snapshot.values['fixes.stage_transit'], True)
        self.assertEqual(result.snapshot.values['transit.group_penalty'], wanted_penalty)
        self.assertEqual(result.snapshot.metadata['plan_schedule']['future'], {'keep': 2})

        session.set_value(BUS_KEY, False)
        result = self.save(session, SaveScope.BUS_TIMETABLE_FIX)
        self.assertIs(result.snapshot.values[BUS_KEY], False)
        self.assertIs(result.snapshot.values['hidpi.enabled'], True)
        self.assertIs(result.snapshot.values['fixes.stage_transit'], True)
        self.assertEqual(result.snapshot.values['transit.group_penalty'], wanted_penalty)
        self.assertEqual(result.snapshot.metadata['bus_timetable']['future'], {'keep': 5})

    def test_direct_component_read_uses_dll_and_unchanged_switch_does_not_rewrite(self):
        editor = AssemblyEditor(self.target)
        self.addCleanup(editor.close)
        self.assertIs(editor.bus_timetable_enabled(), False)
        editor.patch_bus_timetable(True)
        self.assertIs(editor.bus_timetable_enabled(), True)
        written = self.target.read_bytes(), self.sidecar.read_bytes()
        editor.patch_bus_timetable(True)
        self.assertEqual((self.target.read_bytes(), self.sidecar.read_bytes()), written)
        self.assertIs(self.service.inspect(self.target).values[BUS_KEY], True)

    def test_footer_menu_emits_independent_scope(self):
        os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
        from PySide6.QtWidgets import QApplication
        from application.settings_schema import EditorSnapshot, FileIdentity
        from ui.window import ModifierWindow

        application = QApplication.instance() or QApplication([])
        snapshot = EditorSnapshot(FileIdentity(self.target, 'fixture', None), {BUS_KEY: False}, {}, 'original')
        session = EditorSession(snapshot)
        window = ModifierWindow(None)
        window.set_session(session)
        window.activate_page('transit')
        page = window._pages['transit']
        scopes = []
        window.saveScopeRequested.connect(scopes.append)
        self.assertTrue(window.save_options.isHidden())
        page.editors[BUS_KEY].click()
        self.assertFalse(window.save_options.isHidden())
        self.assertTrue(window.save_options.isEnabled())
        window.set_busy(True)
        self.assertFalse(window.save_options.isEnabled())
        window.set_busy(False)
        window.save_bus_action.trigger()
        self.assertEqual(scopes, [SaveScope.BUS_TIMETABLE_FIX.value])
        window.set_session(None)
        window.close()
        application.processEvents()


if __name__ == '__main__':
    unittest.main(verbosity=2)
