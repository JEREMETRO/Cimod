"""Real repair cards and confirmations. File transactions are tested separately."""
import os
from pathlib import Path
ROOT = Path(__file__).resolve().parents[1]
os.environ['QT_QPA_PLATFORM'] = 'offscreen'
os.environ['TEMP'] = str(ROOT / 'jobs/ui-probe/temp')
os.environ['TMP'] = os.environ['TEMP']
os.environ['PYTHONDONTWRITEBYTECODE'] = '1'
import unittest
from PySide6.QtCore import QTimer, Qt
from PySide6.QtWidgets import QApplication, QCheckBox, QDialogButtonBox, QLabel, QPushButton
from PySide6.QtTest import QTest
from application.editor_session import EditorSession
from application.editor_service import BackupRef
from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope
from ui.repairs_page import RepairsPage
from ui.operation_dialogs import confirm_save, confirm_restore, resolve_unsaved
from ui import copy

APP = QApplication.instance() or QApplication([])


def synthetic_session():
    return EditorSession(EditorSnapshot(FileIdentity(Path('D:/中文 游戏/Assembly-CSharp.dll'), 'a' * 64, None),
        {'transit.group_penalty': 102400, 'fixes.ui_mesh_capacity': False, 'fixes.map_recovery': False,
         'fixes.stage_transit': False, 'fixes.multiplayer_sync': False,
         'hidpi.enabled': False,
         'daily.enabled': True, 'daily.morning_minutes': 450}, {}, 'synthetic'))


class QtRepairFlowTests(unittest.TestCase):
    def setUp(self):
        self.session = synthetic_session()
        self.page = RepairsPage(self.session)
        self.page.resize(680, 520)
        self.page.show()
        APP.processEvents()

    def tearDown(self):
        self.page.close()
        self.page.deleteLater()
        APP.processEvents()

    def respond_to_modal(self, role):
        texts = []
        errors = []
        def respond():
            try:
                modal = APP.activeModalWidget()
                if modal is None:
                    raise AssertionError('Expected a real active modal dialog')
                texts.extend(label.text() for label in modal.findChildren(QLabel))
                box = modal.findChild(QDialogButtonBox)
                if box is None or box.button(role) is None:
                    raise AssertionError('Expected accessible confirmation buttons')
                QTest.mouseClick(box.button(role), Qt.MouseButton.LeftButton)
            except BaseException as exc:
                errors.append(exc)
                modal = APP.activeModalWidget()
                if modal is not None:
                    modal.reject()
        QTimer.singleShot(0, respond)
        return texts, errors

    def test_checkboxes_edit_shared_draft_and_keep_unrelated_drafts(self):
        self.session.set_value('transit.group_penalty', '204800')
        self.session.set_daily_included(True)
        self.session.set_value('daily.morning_minutes', '08:00')
        self.session.set_daily_included(False)
        self.page.load_session(self.session)
        events = []
        self.page.fieldEdited.connect(lambda key, raw: events.append((key, raw)))
        for key, scope in (
            ('fixes.map_recovery', 'map_fix'),
            ('fixes.ui_mesh_capacity', 'ui_fix'),
        ):
            self.page.findChild(QCheckBox, key).setChecked(True)
            self.assertEqual(events[-1], (key, True))
            self.assertEqual(self.session.validate(SaveScope(scope)).dirty_keys, frozenset({key}))
            self.assertFalse(self.session.snapshot.values[key])
        self.assertEqual([b.objectName() for b in self.page.findChildren(QPushButton)], ['open_sync_diagnostics', 'browse_autosave_directory'])
        self.assertIn('transit.group_penalty', self.session.active_dirty_keys)
        self.assertIn('daily.morning_minutes', self.session.held_dirty_keys)

    def test_checkbox_titles_show_draft_without_local_status_or_save_rows(self):
        for name, content in copy.FIXES.items():
            checkbox = self.page.findChild(QCheckBox, 'fixes.' + name)
            self.assertEqual(checkbox.text(), content['title'])
            self.assertEqual(checkbox.accessibleName(), content['title'])
            self.assertFalse(checkbox.isChecked())
        checkbox = self.page.findChild(QCheckBox, 'fixes.map_recovery')
        checkbox.setChecked(True)
        self.assertTrue(checkbox.isChecked())
        self.assertTrue(self.session.current_value('fixes.map_recovery'))
        self.assertFalse(self.session.snapshot.values['fixes.map_recovery'])
        self.assertEqual([b.objectName() for b in self.page.findChildren(QPushButton)], ['open_sync_diagnostics', 'browse_autosave_directory'])
        self.assertFalse(any(label.objectName().startswith('state_') or
                             '文件中：' in label.text() or '待保存：' in label.text()
                             for label in self.page.findChildren(QLabel)))

    def test_unknown_repair_is_disabled_with_unknown_tooltip(self):
        snapshot = self.session.snapshot
        snapshot.values['fixes.map_recovery'] = None
        self.page.load_session(EditorSession(snapshot))
        checkbox = self.page.findChild(QCheckBox, 'fixes.map_recovery')
        self.assertFalse(checkbox.isEnabled())
        self.assertEqual(checkbox.toolTip(), copy.UNKNOWN_FIX)
        self.assertEqual([b.objectName() for b in self.page.findChildren(QPushButton)], ['open_sync_diagnostics', 'browse_autosave_directory'])
        self.assertIsNone(self.page.findChild(QLabel, 'state_map_recovery'))

    def test_no_unapproved_repair_switches(self):
        names = {box.objectName() for box in self.page.findChildren(QCheckBox)}
        self.assertEqual(names, {'fixes.map_recovery', 'fixes.ui_mesh_capacity', 'fixes.multiplayer_sync', 'fixes.object_display',
                                 'hidpi.enabled', 'fixes.pov_camera', 'simulation.enabled', 'simulation.x64_enabled',
                                 'autosave.quicksave_enabled', 'autosave.daily_enabled',
                                 'autosave.auto_city'})

    def test_single_save_confirmation_full_path_exact_scope_and_backup_root(self):
        self.session.set_value('transit.group_penalty', '204800')
        self.session.set_value('fixes.map_recovery', True)
        changes = self.session.validate(SaveScope.MAP_FIX)
        backup_root = Path('D:/中文 备份/backup')
        texts, errors = self.respond_to_modal(QDialogButtonBox.StandardButton.Cancel)
        result = confirm_save(self.page, self.session.snapshot, changes, SaveScope.MAP_FIX, backup_root)
        self.assertFalse(errors, errors)
        self.assertFalse(result)
        text = '\n'.join(texts)
        self.assertIn(str(self.session.snapshot.identity.path), text)
        self.assertIn(str(backup_root), text)
        self.assertIn('地图', text)
        self.assertNotIn('换乘代价', text)
        self.assertIn('退出游戏', text)

    def test_confirmation_accept_returns_true_without_applying_saved_state(self):
        self.session.set_value('fixes.ui_mesh_capacity', True)
        changes = self.session.validate(SaveScope.UI_FIX)
        _, errors = self.respond_to_modal(QDialogButtonBox.StandardButton.Save)
        self.assertTrue(confirm_save(self.page, self.session.snapshot, changes, SaveScope.UI_FIX, Path('backup')))
        self.assertFalse(errors, errors)
        self.assertFalse(self.session.snapshot.values['fixes.ui_mesh_capacity'])
        self.assertIn('fixes.ui_mesh_capacity', self.session.active_dirty_keys)

    def test_restore_explains_whole_file_and_unknown_backup_time(self):
        backup = BackupRef(self.session.snapshot.identity.path, Path('D:/备份/游戏.dll'), None, None, 'a' * 64)
        texts, errors = self.respond_to_modal(QDialogButtonBox.StandardButton.Cancel)
        self.assertFalse(confirm_restore(self.page, self.session.snapshot, backup))
        self.assertFalse(errors, errors)
        text = '\n'.join(texts)
        self.assertIn('整个', text)
        self.assertIn('对应设置', text)
        self.assertIn(str(backup.backup_path), text)
        self.assertIn('未知', text)

    def test_unsaved_resolution_includes_held_daily_and_supports_cancel_discard_save(self):
        self.session.set_daily_included(True)
        self.session.set_value('daily.morning_minutes', '08:00')
        self.session.set_daily_included(False)
        self.assertFalse(self.session.active_dirty_keys)
        for role, expected in (
            (QDialogButtonBox.StandardButton.Cancel, 'cancel'),
            (QDialogButtonBox.StandardButton.Discard, 'discard'),
            (QDialogButtonBox.StandardButton.Save, 'save'),
        ):
            with self.subTest(expected=expected):
                texts, errors = self.respond_to_modal(role)
                self.assertEqual(resolve_unsaved(self.page, self.session), expected)
                self.assertFalse(errors, errors)
                self.assertIn('暂', '\n'.join(texts))
                self.assertIn('daily.morning_minutes', self.session.held_dirty_keys)


if __name__ == '__main__':
    unittest.main(verbosity=2)
