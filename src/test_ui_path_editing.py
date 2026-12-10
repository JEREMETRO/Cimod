"""Typed-target handoff uses the inspected identity until replacement succeeds."""
import os
from pathlib import Path
import time
import unittest

ROOT = Path(__file__).resolve().parents[1]
os.environ['QT_QPA_PLATFORM'] = 'offscreen'
os.environ['TEMP'] = str(ROOT / 'jobs/ui-probe/temp')
os.environ['TMP'] = os.environ['TEMP']
os.environ['PYTHONDONTWRITEBYTECODE'] = '1'

from PySide6.QtCore import QTimer, Qt
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QDialogButtonBox, QLabel
from application.editor_session import EditorSession
from application.editor_service import OperationError
from application.settings_schema import SaveScope
import test_qt_session_flows as flows

APP = flows.APP
BUTTON = QDialogButtonBox.StandardButton


class TypedPathFlowTests(unittest.TestCase):
    wait_for = flows.QtSessionFlowTests.wait_for
    tearDown = flows.QtSessionFlowTests.tearDown

    def setUp(self):
        # Reuse the real window/QThread lifecycle, without collecting its suite.
        flows.QtSessionFlowTests.setUp(self)
        self.original = EditorSession(flows.snapshot('A.dll'))
        self.window.set_session(self.original)
        self.window.set_backup(self.service.backup)
        APP.processEvents()

    def type_target(self, text='B.dll'):
        editor = self.window.path_label
        editor.setFocus()
        editor.selectAll()
        QTest.keyClicks(editor, text)
        APP.processEvents()

    def submit_target(self):
        QTest.keyClick(self.window.path_label, Qt.Key.Key_Return)
        APP.processEvents()

    def answer_dialogs(self, *choices):
        """Click real modal buttons and record which path the window showed."""
        remaining, records, errors = list(choices), [], []
        timer = QTimer(self.window)
        timer.setInterval(5)
        self.modal_timers.append(timer)
        deadline = time.monotonic() + 3

        def answer():
            modal = APP.activeModalWidget()
            if time.monotonic() > deadline:
                errors.append(AssertionError('Expected path decision dialog did not appear'))
                timer.stop()
                if modal is not None:
                    modal.reject()
                return
            if modal is None:
                return
            role, title = remaining[0]
            try:
                self.assertEqual(modal.windowTitle(), title)
                box = modal.findChild(QDialogButtonBox)
                self.assertIsNotNone(box)
                button = box.button(role)
                self.assertIsNotNone(button)
                records.append((title, self.window.path_label.full_path,
                                tuple(label.text() for label in modal.findChildren(QLabel))))
                remaining.pop(0)
                if not remaining:
                    timer.stop()
                QTest.mouseClick(button, Qt.MouseButton.LeftButton)
            except BaseException as exc:
                errors.append(exc)
                timer.stop()
                modal.reject()

        timer.timeout.connect(answer)
        timer.start()
        return records, errors

    def make_dirty(self):
        self.original.set_value('fixes.map_recovery', True)
        self.window.refresh_state()

    def assert_original_retained(self):
        self.assertIs(self.window.session, self.original)
        self.assertEqual(self.original.snapshot.identity.path, Path('A.dll'))
        self.assertEqual(self.original.snapshot.identity.dll_sha256, 'a' * 64)
        self.assertEqual(self.window.path_label.full_path, 'A.dll')
        self.assertEqual(self.original.raw_value('fixes.map_recovery'), True)
        self.assertIn('fixes.map_recovery', self.original.active_dirty_keys)

    def test_mismatched_path_disables_actions_and_direct_requests_are_rejected(self):
        self.make_dirty()
        self.assertTrue(self.window.save_button.isEnabled())
        self.assertTrue(self.window.restore_button.isEnabled())
        self.type_target()
        self.assertFalse(self.window.save_button.isEnabled())
        self.assertFalse(self.window.restore_button.isEnabled())
        self.assertFalse(self.window.request_save())
        self.assertFalse(self.window.request_save(SaveScope.MAP_FIX))
        self.assertFalse(self.window.request_restore())
        APP.processEvents()
        self.assertEqual(self.service.calls, [])
        self.assertEqual(self.window.path_label.full_path, 'B.dll')
        self.assertIs(self.window.session, self.original)
        self.type_target('./A.dll')
        self.assertTrue(self.window.save_button.isEnabled())
        self.assertTrue(self.window.restore_button.isEnabled())

    def test_enter_saves_old_identity_before_inspecting_captured_new_target(self):
        self.make_dirty()
        self.service.blocked_kind = 'save'
        self.service.release.clear()
        records, errors = self.answer_dialogs(
            (BUTTON.Save, '处理未保存更改'), (BUTTON.Save, '保存全部更改'))
        self.type_target()
        self.submit_target()
        self.wait_for(self.service.entered.is_set)
        self.assertFalse(errors, errors)
        self.assertEqual([record[1] for record in records], ['A.dll', 'A.dll'])
        save_text = '\n'.join(records[1][2])
        self.assertIn('A.dll', save_text)
        self.assertNotIn('B.dll', save_text)
        self.assertEqual([call[0] for call in self.service.calls], ['save'])
        source, changes, scope = self.service.calls[0][1]
        self.assertEqual(source.identity, self.original.snapshot.identity)
        self.assertEqual(source.identity.path, Path('A.dll'))
        self.assertEqual(changes.dirty_keys, frozenset({'fixes.map_recovery'}))
        self.assertEqual(scope, SaveScope.ALL_CHANGES)
        self.assertIs(self.window.session, self.original)
        self.assertFalse(self.original.snapshot.values['fixes.map_recovery'])
        self.service.release.set()
        self.wait_for(lambda: self.window.session.snapshot.identity.path == Path('B.dll') and not self.worker.busy)
        self.assertEqual([call[0] for call in self.service.calls if call[0] != 'find_backup'],
                         ['save', 'inspect'])
        inspect = next(call for call in self.service.calls if call[0] == 'inspect')
        self.assertEqual(inspect[1], (Path('B.dll'),))
        self.assertTrue(self.original.snapshot.values['fixes.map_recovery'])
        self.assertEqual(self.original.snapshot.identity.path, Path('A.dll'))
        self.assertEqual(self.window.path_label.full_path, 'B.dll')

    def test_cancel_unsaved_decision_restores_old_path_without_any_operation(self):
        self.make_dirty()
        records, errors = self.answer_dialogs((BUTTON.Cancel, '处理未保存更改'))
        self.type_target()
        self.submit_target()
        self.assertFalse(errors, errors)
        self.assertEqual(len(records), 1)
        self.assert_original_retained()
        self.assertEqual(self.service.calls, [])

    def test_cancel_save_confirmation_preserves_old_session_without_inspecting_new_target(self):
        self.make_dirty()
        records, errors = self.answer_dialogs(
            (BUTTON.Save, '处理未保存更改'), (BUTTON.Cancel, '保存全部更改'))
        self.type_target()
        self.submit_target()
        self.assertFalse(errors, errors)
        self.assertEqual(len(records), 2)
        self.assert_original_retained()
        self.assertEqual(self.service.calls, [])

    def test_failed_new_inspection_keeps_old_path_identity_and_draft(self):
        self.make_dirty()
        self.service.failed_paths.add(Path('B.dll'))
        records, errors = self.answer_dialogs(
            (BUTTON.Discard, '处理未保存更改'), (BUTTON.Close, '操作未完成'))
        self.type_target()
        self.submit_target()
        self.wait_for(lambda: len(records) == 2 and not self.worker.busy)
        self.assertFalse(errors, errors)
        self.assert_original_retained()
        self.assertEqual([call[0] for call in self.service.calls], ['inspect'])
        self.assertEqual(self.service.calls[0][1], (Path('B.dll'),))
        self.assertEqual(self.window._error_target, Path('B.dll'))

    def test_failed_old_save_never_inspects_new_target_and_preserves_old_draft(self):
        self.make_dirty()
        self.service.save_error = OperationError('write_failed', 'controlled path handoff failure')
        records, errors = self.answer_dialogs(
            (BUTTON.Save, '处理未保存更改'), (BUTTON.Save, '保存全部更改'),
            (BUTTON.Close, '操作未完成'))
        self.type_target()
        self.submit_target()
        self.wait_for(lambda: len(records) == 3 and not self.worker.busy)
        self.assertFalse(errors, errors)
        self.assert_original_retained()
        self.assertEqual([call[0] for call in self.service.calls], ['save'])
        self.assertEqual(self.service.calls[0][1][0].identity.path, Path('A.dll'))
        self.assertEqual(self.window._error_target, Path('A.dll'))


if __name__ == '__main__':
    unittest.main(verbosity=2)
