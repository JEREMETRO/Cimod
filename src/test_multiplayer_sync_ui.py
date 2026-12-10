"""Qt multiplayer checkbox, scoped drafts and the shared asynchronous save flow.

The file service is controlled here; actual DLL writes are covered by the
independent multiplayer editor and combined-patch scripts.
"""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from copy import deepcopy
import time
import unittest
from unittest.mock import patch

from PySide6.QtCore import Qt
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QCheckBox, QLabel, QPushButton
from application.editor_service import OperationError
from application.editor_session import EditorSession
from application.file_worker import FileWorker
from application.settings_schema import EditorSnapshot, SaveScope
from test_qt_session_flows import APP, ControlledService, snapshot
from ui.window import ModifierWindow


def multiplayer_snapshot():
    result = snapshot()
    result.values.update({'fixes.multiplayer_sync': False, 'fixes.stage_transit': False,
                          'autosave.quicksave_enabled': False, 'autosave.daily_enabled': False,
                          'autosave.auto_city': True, 'autosave.interval_minutes': 10,
                          'autosave.city_name': '', 'autosave.daily_directory': ''})
    return result


class MultiplayerQtTests(unittest.TestCase):
    def setUp(self):
        self.service = ControlledService()
        self.worker = FileWorker(self.service)
        self.stopped = False
        self.worker.stopped.connect(lambda: setattr(self, 'stopped', True))
        self.window = ModifierWindow(self.worker)
        self.window.set_session(EditorSession(multiplayer_snapshot()))
        self.window.activate_page('repairs')
        self.window.show()
        self.errors = []
        self.error_patch = patch.object(self.window, 'show_operation_error', side_effect=self.errors.append)
        self.error_patch.start()
        APP.processEvents()

    def wait(self, condition):
        deadline = time.monotonic() + 5
        while not condition() and time.monotonic() < deadline:
            QTest.qWait(10)
        self.assertTrue(condition(), 'Qt operation did not finish')

    def tearDown(self):
        self.service.release.set()
        self.worker.shutdown_when_idle()
        self.wait(lambda: self.stopped)
        self.window.set_session(None)
        self.window.close()
        self.window.deleteLater()
        self.worker.deleteLater()
        self.error_patch.stop()
        APP.processEvents()

    @property
    def checkbox(self):
        result = self.window._pages['repairs'].findChild(QCheckBox, 'fixes.multiplayer_sync')
        self.assertIsNotNone(result, 'Qt repair page has no multiplayer checkbox')
        return result

    def test_default_off_and_checkbox_edits_shared_draft_without_local_save(self):
        self.assertFalse(self.checkbox.isChecked())
        self.assertTrue(self.checkbox.isEnabled())
        self.assertEqual(self.checkbox.text(), '多人线路同步修复')
        self.assertEqual(self.checkbox.accessibleName(), self.checkbox.text())
        self.checkbox.setChecked(True)
        self.assertTrue(self.window.session.current_value('fixes.multiplayer_sync'))
        self.assertFalse(self.window.session.snapshot.values['fixes.multiplayer_sync'])
        self.window.activate_page('transit')
        self.window.activate_page('repairs')
        self.assertTrue(self.checkbox.isChecked())
        page = self.window._pages['repairs']
        self.assertFalse(any('保存' in button.text() for button in page.findChildren(QPushButton)))
        self.assertFalse(any('文件中：' in label.text() or '待保存：' in label.text()
                             for label in page.findChildren(QLabel)))

    def test_unknown_actual_state_disables_control_and_rejects_a_draft(self):
        source = multiplayer_snapshot()
        source.values['fixes.multiplayer_sync'] = None
        self.window.set_session(EditorSession(source))
        self.assertFalse(self.checkbox.isEnabled())
        self.window.session.set_value('fixes.multiplayer_sync', True)
        issues = self.window.session.validate(SaveScope.MULTIPLAYER_FIX)
        self.assertIsInstance(issues, tuple)
        self.assertTrue(any(issue.key == 'fixes.multiplayer_sync' for issue in issues))

    def test_exact_scope_ignores_invalid_other_drafts_and_accept_preserves_them(self):
        session = self.window.session
        self.checkbox.setChecked(True)
        for key, value in {'fixes.ui_mesh_capacity': True, 'fixes.stage_transit': True,
                           'fixes.map_recovery': True, 'transit.group_penalty': 'invalid',
                           'autosave.quicksave_enabled': True, 'autosave.interval_minutes': '19',
                           'daily.morning_minutes': '08:17'}.items():
            session.set_value(key, value)
        session.set_daily_included(False)
        raw = session.raw_values
        changes = session.validate(SaveScope.MULTIPLAYER_FIX)
        self.assertEqual(changes.dirty_keys, frozenset({'fixes.multiplayer_sync'}))
        values = deepcopy(session.snapshot.values)
        values['fixes.multiplayer_sync'] = True
        saved = EditorSnapshot(session.snapshot.identity, values, session.snapshot.metadata, 'synthetic')
        session.accept_saved(saved, SaveScope.MULTIPLAYER_FIX)
        self.assertEqual(session.raw_values, {key: value for key, value in raw.items()
                                              if key != 'fixes.multiplayer_sync'})
        self.assertIn('daily.morning_minutes', session.held_dirty_keys)

    def test_save_all_uses_one_worker_request_and_cancel_failure_keep_drafts(self):
        self.checkbox.setChecked(True)
        session = self.window.session
        session.set_value('transit.group_penalty', '204800')
        session.set_value('autosave.quicksave_enabled', True)
        session.set_value('autosave.interval_minutes', '19')
        session.set_value('daily.morning_minutes', '08:17')
        session.set_daily_included(False)
        before = session.raw_values
        with patch('ui.operation_dialogs.confirm_save', return_value=False):
            self.assertFalse(self.window.request_save(SaveScope.ALL_CHANGES))
        self.assertEqual(session.raw_values, before)
        self.assertFalse(any(call[0] == 'save' for call in self.service.calls))
        with patch('ui.operation_dialogs.confirm_save', return_value=True):
            QTest.mouseClick(self.window.save_button, Qt.MouseButton.LeftButton)
            self.wait(lambda: not self.window._busy and
                      self.window.session.snapshot.values['fixes.multiplayer_sync'])
        saves = [call for call in self.service.calls if call[0] == 'save']
        self.assertEqual(len(saves), 1)
        self.assertEqual(saves[0][1][2], SaveScope.ALL_CHANGES)
        self.assertTrue({'fixes.multiplayer_sync', 'autosave.quicksave_enabled',
                         'autosave.interval_minutes', 'transit.group_penalty'} <= saves[0][1][1].dirty_keys)
        self.assertEqual(session.raw_values, {'daily.morning_minutes': '08:17'})
        self.assertFalse(self.errors)
        self.checkbox.setChecked(False)
        self.service.save_error = OperationError('save_failed', 'controlled multiplayer failure', 'unchanged')
        with patch('ui.operation_dialogs.confirm_save', return_value=True):
            self.assertTrue(self.window.request_save())
            self.wait(lambda: not self.window._busy and bool(self.errors))
        self.assertTrue(session.snapshot.values['fixes.multiplayer_sync'])
        self.assertFalse(session.current_value('fixes.multiplayer_sync'))
        self.assertIn('daily.morning_minutes', session.held_dirty_keys)


if __name__ == '__main__':
    unittest.main(verbosity=2)
