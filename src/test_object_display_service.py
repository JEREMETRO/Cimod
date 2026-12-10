"""Object-display draft, real Qt card, and isolated DLL transaction coverage."""
from copy import deepcopy
import json
import os
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')

from application.editor_service import EditorService, OperationError
from application.editor_session import EditorSession
from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope, ValidatedChanges, validate_draft
from assembly_editor import AssemblyEditor
from file_storage import sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256

ROOT = Path(__file__).resolve().parents[1]
KEY = 'fixes.object_display'


class ObjectDisplayDraftTests(unittest.TestCase):
    def snapshot(self):
        return EditorSnapshot(FileIdentity(Path('draft.dll'), '0' * 64, None),
                              {KEY: False}, {'future': {'keep': [17]}}, 'fixture')

    def test_save_all_accepts_independent_boolean(self):
        result = validate_draft(self.snapshot(), {KEY: True}, False, SaveScope.ALL_CHANGES)
        self.assertIsInstance(result, ValidatedChanges)
        self.assertEqual(result.dirty_keys, frozenset({KEY}))
        self.assertIs(result.values[KEY], True)
        self.assertFalse(result.include_daily_plan)

    def test_other_scopes_hold_object_display_draft(self):
        session = EditorSession(self.snapshot())
        session.set_value(KEY, True)
        for scope in SaveScope:
            if scope != SaveScope.ALL_CHANGES:
                with self.subTest(scope=scope):
                    self.assertFalse(session.validate(scope).dirty_keys)
        self.assertEqual(session.active_dirty_keys, frozenset({KEY}))

    def test_card_uses_approved_title_and_description(self):
        from PySide6.QtWidgets import QLabel
        from qt_test_support import synthetic_session
        from ui.app import create_application
        from ui.repairs_page import RepairsPage
        application = create_application(['object-display-card-test'])
        session = synthetic_session()
        self.assertIs(session.snapshot.values[KEY], False)
        page = RepairsPage(session)
        try:
            checkbox = page.editors[KEY]
            self.assertEqual(checkbox.text(), '对象显示修复')
            self.assertTrue(checkbox.isEnabled())
            self.assertEqual([item.text() for item in checkbox.parentWidget().findChildren(QLabel)],
                             ['分批绘制线路、车辆和站点标记，修复大量对象同时显示时的缺失问题。'])
            checkbox.setChecked(True)
            self.assertIn(KEY, session.validate(SaveScope.ALL_CHANGES).dirty_keys)
        finally:
            page.close()
            page.deleteLater()
            application.processEvents()


class ObjectDisplayServiceTests(unittest.TestCase):
    def setUp(self):
        base = ROOT / 'jobs/test_workspace/object-display-service'
        base.mkdir(parents=True, exist_ok=True)
        temporary = tempfile.TemporaryDirectory(dir=base)
        self.addCleanup(temporary.cleanup)
        self.folder = Path(temporary.name)
        self.target = self.folder / 'Assembly-CSharp.dll'
        self.sidecar = self.target.with_suffix('.dll.cim2mod.json')
        shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', self.target)
        self.future = {'nested': {'keep': [1, 'unknown']}}
        self.sidecar.write_text(json.dumps({
            'base_sha256': EXPECTED_ASSEMBLY_SHA256,
            'modified_sha256': sha256(self.target),
            'plan_schedule': {'enabled': False},
            'object_display': {'enabled': True},
            'future_object_display_test': self.future,
        }), encoding='utf-8')
        self.service = EditorService(self.folder / 'backups')

    def test_real_state_independent_save_and_existing_component_preservation(self):
        before = self.service.inspect(self.target)
        self.assertIs(before.values[KEY], False, 'Metadata must not invent actual activation')
        session = EditorSession(before)
        session.set_value(KEY, True)
        for key in ('fixes.ui_mesh_capacity', 'fixes.map_recovery', 'fixes.multiplayer_sync'):
            session.set_value(key, True)
        enabled = self.service.save(before, session.validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES)
        self.assertTrue(enabled.changed)
        self.assertIs(enabled.snapshot.values[KEY], True)
        self.assertEqual(enabled.snapshot.metadata['future_object_display_test'], self.future)
        self.assertIsNotNone(enabled.backup)
        clean = self.service.save(enabled.snapshot, EditorSession(enabled.snapshot).validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES)
        self.assertFalse(clean.changed)
        self.assertEqual(clean.snapshot.identity, enabled.snapshot.identity)

        # A non-dirty component must not even enter its mutation path.
        session = EditorSession(enabled.snapshot)
        session.set_value('transit.group_penalty', '204800')
        with patch.object(AssemblyEditor, 'patch_object_display', side_effect=AssertionError('Object display was not dirty')):
            parameters = self.service.save(enabled.snapshot, session.validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES)
        self.assertIs(parameters.snapshot.values[KEY], True)
        self.assertEqual(parameters.snapshot.values['transit.group_penalty'], 204800)

        session = EditorSession(parameters.snapshot)
        session.set_value(KEY, False)
        session.set_value('fixes.ui_mesh_capacity', False)
        scoped = self.service.save(parameters.snapshot, session.validate(SaveScope.UI_FIX), SaveScope.UI_FIX)
        self.assertIs(scoped.snapshot.values[KEY], True)
        session.accept_saved(scoped.snapshot, SaveScope.UI_FIX)
        self.assertIn(KEY, session.active_dirty_keys)
        disabled = self.service.save(scoped.snapshot, session.validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES)
        expected = deepcopy(scoped.snapshot.values)
        expected[KEY] = False
        self.assertEqual(disabled.snapshot.values, expected)
        self.assertEqual(disabled.snapshot.metadata['future_object_display_test'], self.future)

    def test_real_postcommit_readback_failure_restores_pair(self):
        before = self.service.inspect(self.target)
        original_pair = self.target.read_bytes(), self.sidecar.read_bytes()
        session = EditorSession(before)
        session.set_value(KEY, True)
        inspect = self.service.inspect

        def fail_selected_readback(path):
            if Path(path).resolve() == self.target.resolve():
                raise RuntimeError('controlled object-display readback failure')
            return inspect(path)

        with patch.object(self.service, 'inspect', side_effect=fail_selected_readback):
            with self.assertRaises(OperationError) as caught:
                self.service.save(before, session.validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES)
        self.assertEqual(caught.exception.code, 'readback_failed')
        self.assertEqual(caught.exception.file_state, 'rolled_back')
        self.assertEqual((self.target.read_bytes(), self.sidecar.read_bytes()), original_pair)


if __name__ == '__main__':
    unittest.main()
