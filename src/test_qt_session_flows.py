"""Real Qt/window/worker control flow; only costly file use cases use a fake service."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from copy import deepcopy
from pathlib import Path
import threading
import time
import subprocess
import sys
import tempfile
from unittest.mock import patch
import unittest

from PySide6.QtCore import QTimer, QPoint, Qt
from PySide6.QtWidgets import QApplication, QCheckBox, QDialogButtonBox, QLineEdit, QMessageBox, QPushButton
from PySide6.QtTest import QTest
from application.editor_session import EditorSession
from application.editor_service import BackupRef, OperationError, SaveResult
from application.file_worker import FileWorker
from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope
from model_settings import ACTIVITY_PROBABILITY_DEFAULTS, CHAIN_RECOMMENDED_BP, GROUPS, PLAN_DEFAULTS
from ui.app import create_application
from ui.window import ModifierWindow

APP = create_application([])


def snapshot(path='A.dll', digest='a'):
    values = {f'weights.{field}.{group}': 30 + index for index, group in enumerate(GROUPS)
              for field in ('TimeImportance', 'MoneyImportance', 'QualityImportance', 'CarProbability')}
    values.update({
        'transit.group_penalty': 102400, 'transit.max_lines_enabled': False, 'transit.max_lines': 2,
        'transit.time_multiplier': 7, 'transit.service_enabled': False,
        'transit.service_gap_minutes': 180, 'transit.first_buffer_minutes': 60, 'transit.search_strength': 256,
        'daily.enabled': True, 'daily.chain_mode': 'template',
        'fixes.ui_mesh_capacity': False, 'fixes.map_recovery': False,
        'fixes.stage_transit': False, 'fixes.multiplayer_sync': False,
    })
    values.update({f'daily.{key}': value for key, value in PLAN_DEFAULTS.items()})
    values.update({f'daily.{key}': value for key, value in ACTIVITY_PROBABILITY_DEFAULTS.items()})
    values['daily.second_leisure_roll'] = 1
    values['daily.evening_supplement_percent'] = 35
    values.update({f'chains.{day}.{group}.{template}': value for day, groups in CHAIN_RECOMMENDED_BP.items()
                   for group, row in groups.items() for template, value in row.items()})
    return EditorSnapshot(FileIdentity(Path(path), digest * 64, None), values,
                          {'unknown': {'keep': [1]}}, 'synthetic')


class ControlledService:
    """Replace heavy CLR only; FileWorker's actual QThread/signals remain real."""
    def __init__(self):
        self.backup_root = Path('synthetic-backups')
        self.calls = []
        self.entered = threading.Event()
        self.release = threading.Event()
        self.release.set()
        self.failed_paths = set()
        self.save_error = None
        self.backup = BackupRef(Path('A.dll'), Path('backup/A.dll'), None, None, 'a' * 64)
        self.blocked_kind = None

    def _call(self, kind, args):
        self.calls.append((kind, deepcopy(args), threading.get_ident()))
        self.entered.set()
        should_wait = self.blocked_kind is None or kind == self.blocked_kind
        if should_wait and not self.release.wait(5):
            raise RuntimeError('Controlled service gate timed out')

    def inspect(self, path):
        self._call('inspect', (path,))
        if path in self.failed_paths:
            raise OperationError('unsupported_file', 'controlled invalid file')
        return snapshot(str(path), 'b' if Path(path).name == 'B.dll' else 'a')

    def find_backup(self, identity):
        self._call('find_backup', (identity,))
        return self.backup

    def save(self, source, changes, scope):
        self._call('save', (source, changes, scope))
        if self.save_error is not None:
            raise self.save_error
        new_snapshot = EditorSnapshot(FileIdentity(source.identity.path, 'c' * 64, 'd' * 64),
                                      changes.values, source.metadata, 'synthetic')
        return SaveResult(new_snapshot, SaveScope(scope), bool(changes.dirty_keys), self.backup)

    def restore(self, source, backup):
        self._call('restore', (source, backup))
        return SaveResult(snapshot(str(source.identity.path), 'a'), SaveScope.ALL_CHANGES, True, backup)


class QtSessionFlowTests(unittest.TestCase):
    def setUp(self):
        self.service = ControlledService()
        self.worker = FileWorker(self.service)
        self.stopped = False
        self.worker.stopped.connect(lambda: setattr(self, 'stopped', True))
        self.window = ModifierWindow(self.worker)
        self.window.show()
        self.main_thread = threading.get_ident()
        self.modal_timers = []

    def wait_for(self, condition, timeout=3000):
        deadline = time.monotonic() + timeout / 1000
        while not condition() and time.monotonic() < deadline:
            QTest.qWait(10)
        self.assertTrue(condition(), 'Qt condition timed out')

    def tearDown(self):
        for timer in self.modal_timers:
            timer.stop()
        # An early expected RED may release a failing service before the body
        # schedules its error-dialog response. Keep cleanup independent/safe.
        cleanup_timer = QTimer(self.window)
        cleanup_timer.setInterval(5)
        def dismiss_cleanup_modal():
            modal = APP.activeModalWidget()
            if modal is not None:
                modal.reject()
        cleanup_timer.timeout.connect(dismiss_cleanup_modal)
        cleanup_timer.start()
        self.service.release.set()
        if not self.stopped:
            self.worker.shutdown_when_idle()
            self.wait_for(lambda: self.stopped)
        cleanup_timer.stop()
        self.window.set_session(None)
        self.window.close()
        self.window.deleteLater()
        self.worker.deleteLater()
        APP.processEvents()

    def respond(self, role, title=None):
        errors = []
        timer = QTimer(self.window)
        timer.setInterval(5)
        self.modal_timers.append(timer)
        deadline = time.monotonic() + 3
        def choose():
            modal = APP.activeModalWidget()
            if modal is None:
                if time.monotonic() > deadline:
                    errors.append(AssertionError('Expected modal did not appear'))
                    timer.stop()
                return
            box = modal.findChild(QDialogButtonBox)
            # Different scheduled decisions may be for later async error dialogs.
            if box is None or box.button(role) is None or (title is not None and modal.windowTitle() != title):
                if time.monotonic() > deadline:
                    errors.append(AssertionError('Expected confirmation role did not appear'))
                    timer.stop()
                return
            try:
                timer.stop()
                box.button(role).click()
            except BaseException as exc:
                errors.append(exc)
                if modal is not None:
                    modal.reject()
        timer.timeout.connect(choose)
        timer.start()
        return errors

    def test_read_a_edit_then_b_failure_preserves_a_and_draft(self):
        self.window.request_file(Path('A.dll'))
        self.wait_for(lambda: self.window.session is not None and not self.worker.busy)
        self.window.session.set_value('transit.group_penalty', '204800')
        self.service.failed_paths.add(Path('B.dll'))
        self.respond(QDialogButtonBox.StandardButton.Discard)
        self.respond(QDialogButtonBox.StandardButton.Close)
        self.window.request_file(Path('B.dll'))
        self.wait_for(lambda: not self.worker.busy and any(call[0] == 'inspect' and call[1][0] == Path('B.dll') for call in self.service.calls))
        self.assertEqual(self.window.session.snapshot.identity.path, Path('A.dll'))
        self.assertEqual(self.window.session.raw_value('transit.group_penalty'), '204800')
        self.assertEqual(self.window.path_label.full_path, 'A.dll')
        self.assertTrue(all(call[2] != self.main_thread for call in self.service.calls))

    def test_unmatched_old_request_cannot_replace_live_session(self):
        self.window.set_session(EditorSession(snapshot('A.dll')))
        self.worker.completed.emit('old-request-id', snapshot('B.dll', 'b'))
        APP.processEvents()
        self.assertEqual(self.window.session.snapshot.identity.path, Path('A.dll'))

    def test_matching_request_with_stale_generation_cannot_replace_session(self):
        self.service.release.clear()
        self.window.request_file(Path('B.dll'))
        self.wait_for(self.service.entered.is_set)
        self.window.set_session(EditorSession(snapshot('C.dll', 'c')))
        self.service.release.set()
        self.wait_for(lambda: not self.worker.busy)
        self.assertEqual(self.window.session.snapshot.identity.path, Path('C.dll'))

    def test_save_cancel_never_enters_service_or_accepts_snapshot(self):
        session = EditorSession(snapshot())
        session.set_value('fixes.map_recovery', True)
        self.window.set_session(session)
        errors = self.respond(QDialogButtonBox.StandardButton.Cancel)
        self.window.request_save(SaveScope.MAP_FIX)
        self.assertFalse(errors, errors)
        self.assertFalse(any(call[0] == 'save' for call in self.service.calls))
        self.assertFalse(session.snapshot.values['fixes.map_recovery'])
        self.assertIn('fixes.map_recovery', session.active_dirty_keys)

    def test_scoped_save_accepts_only_matching_success_and_keeps_held_input(self):
        session = EditorSession(snapshot())
        session.set_value('transit.group_penalty', '204800')
        session.set_value('fixes.map_recovery', True)
        session.set_daily_included(True)
        session.set_value('daily.morning_minutes', '08:00')
        session.set_daily_included(False)
        self.window.set_session(session)
        errors = self.respond(QDialogButtonBox.StandardButton.Save)
        self.window.request_save(SaveScope.MAP_FIX)
        self.wait_for(lambda: session.snapshot.values['fixes.map_recovery'] is True and not self.worker.busy)
        self.assertFalse(errors, errors)
        save = next(call for call in self.service.calls if call[0] == 'save')
        self.assertEqual(save[1][1].dirty_keys, frozenset({'fixes.map_recovery'}))
        self.assertEqual(save[1][2], SaveScope.MAP_FIX)
        self.assertEqual(session.active_dirty_keys, frozenset({'transit.group_penalty'}))
        self.assertEqual(session.held_dirty_keys, frozenset({'daily.morning_minutes'}))

    def test_save_close_waits_for_service_and_worker_stopped(self):
        session = EditorSession(snapshot())
        session.set_value('fixes.map_recovery', True)
        self.window.set_session(session)
        self.service.release.clear()
        self.respond(QDialogButtonBox.StandardButton.Save)
        self.window.request_save(SaveScope.MAP_FIX)
        self.wait_for(self.service.entered.is_set)
        self.window.close()
        self.assertTrue(self.window.isVisible())
        self.assertFalse(self.stopped)
        self.assertFalse(self.window.findChild(QPushButton, 'saveAllButton').isEnabled())
        self.service.release.set()
        self.wait_for(lambda: self.stopped and not self.window.isVisible())
        self.assertTrue(session.snapshot.values['fixes.map_recovery'])

    def test_restore_success_replaces_entire_session_and_close_waits(self):
        original = EditorSession(snapshot('A.dll', 'c'))
        self.window.set_session(original)
        self.window.set_backup(self.service.backup)
        self.service.release.clear()
        self.respond(QDialogButtonBox.StandardButton.Ok)
        self.window.request_restore()
        self.wait_for(self.service.entered.is_set)
        self.window.close()
        self.assertTrue(self.window.isVisible())
        self.assertFalse(self.stopped)
        self.service.release.set()
        self.wait_for(lambda: self.stopped and not self.window.isVisible())
        self.assertIsNot(self.window.session, original)
        self.assertEqual(self.window.session.snapshot.identity.dll_sha256, 'a' * 64)

    def test_unknown_file_state_keeps_draft_but_refuses_another_save_until_read(self):
        session = EditorSession(snapshot())
        session.set_value('fixes.map_recovery', True)
        self.window.set_session(session)
        self.service.save_error = OperationError('commit_failed', 'controlled unknown', 'unknown', 'known-id', self.service.backup)
        self.respond(QDialogButtonBox.StandardButton.Save)
        self.respond(QDialogButtonBox.StandardButton.Close)
        self.window.request_save(SaveScope.MAP_FIX)
        self.wait_for(lambda: not self.worker.busy and any(call[0] == 'save' for call in self.service.calls))
        self.assertIn('fixes.map_recovery', session.active_dirty_keys)
        self.assertFalse(self.window.findChild(QPushButton, 'saveAllButton').isEnabled())
        previous = len([call for call in self.service.calls if call[0] == 'save'])
        self.window.request_save(SaveScope.MAP_FIX)
        APP.processEvents()
        self.assertEqual(len([call for call in self.service.calls if call[0] == 'save']), previous)

    def test_held_only_close_cancel_preserves_session_and_worker(self):
        session = EditorSession(snapshot())
        session.set_daily_included(True)
        session.set_value('daily.morning_minutes', '08:00')
        session.set_daily_included(False)
        self.window.set_session(session)
        errors = self.respond(QDialogButtonBox.StandardButton.Cancel)
        self.window.close()
        self.assertFalse(errors, errors)
        self.assertTrue(self.window.isVisible())
        self.assertFalse(self.stopped)
        self.assertEqual(session.held_dirty_keys, frozenset({'daily.morning_minutes'}))

    def test_held_only_save_close_returns_to_editing_without_false_save(self):
        session = EditorSession(snapshot())
        session.set_daily_included(True)
        session.set_value('daily.morning_minutes', '08:00')
        session.set_daily_included(False)
        self.window.set_session(session)
        self.respond(QDialogButtonBox.StandardButton.Save)
        self.respond(QDialogButtonBox.StandardButton.Ok)
        self.window.close()
        self.assertTrue(self.window.isVisible())
        self.assertFalse(self.stopped)
        self.assertFalse(any(call[0] == 'save' for call in self.service.calls))
        self.assertEqual(session.held_dirty_keys, frozenset({'daily.morning_minutes'}))

    def test_save_before_close_rechecks_held_drafts_and_cancel_preserves_them(self):
        session = EditorSession(snapshot())
        session.set_value('transit.group_penalty', '204800')
        session.set_daily_included(True)
        session.set_value('daily.morning_minutes', '08:00')
        session.set_daily_included(False)
        self.window.set_session(session)
        self.respond(QDialogButtonBox.StandardButton.Save, '处理未保存更改')
        self.respond(QDialogButtonBox.StandardButton.Save, '保存全部更改')
        self.respond(QDialogButtonBox.StandardButton.Cancel, '仍有暂存草稿')
        self.window.close()
        self.wait_for(lambda: session.snapshot.values['transit.group_penalty'] == 204800 and not self.worker.busy)
        self.assertTrue(self.window.isVisible())
        self.assertFalse(self.stopped)
        self.assertEqual(session.held_dirty_keys, frozenset({'daily.morning_minutes'}))

    def test_close_during_backup_lookup_resumes_after_matching_result(self):
        self.service.blocked_kind = 'find_backup'
        self.service.release.clear()
        self.window.request_file(Path('A.dll'))
        self.wait_for(lambda: self.window.session is not None and self.worker.busy and
                      any(call[0] == 'find_backup' for call in self.service.calls))
        self.window.close()
        self.assertTrue(self.window.isVisible())
        self.service.release.set()
        self.wait_for(lambda: self.stopped and not self.window.isVisible())

    def assert_real_input_frozen(self, editor, raw):
        protected = editor.isReadOnly() or not editor.isEnabled()
        before = dict(self.window.session.raw_values)
        editor.setFocus()
        editor.selectAll()
        QTest.keyClicks(editor, raw)
        self.assertEqual(self.window.session.raw_values, before)
        self.assertTrue(protected, editor.objectName())

    def test_inspect_freezes_existing_and_lazy_page_edits_until_replacement(self):
        original = EditorSession(snapshot())
        original.set_daily_included(True)
        self.window.set_session(original)
        self.service.blocked_kind = 'inspect'
        self.service.release.clear()
        self.window.request_file(Path('B.dll'))
        self.wait_for(self.service.entered.is_set)
        self.window.activate_page('preferences')
        editor = self.window.findChild(QLineEdit, 'weights.TimeImportance.Student')
        self.assert_real_input_frozen(editor, '47')
        self.window.activate_page('daily')
        switch = self.window.findChild(QCheckBox, 'dailyIncluded')
        self.assertFalse(switch.isEnabled())
        QTest.mouseClick(switch, Qt.MouseButton.LeftButton, pos=QPoint(8, switch.height() // 2))
        self.assertTrue(original.daily_included)
        daily_editor = self.window.findChild(QLineEdit, 'daily.morning_minutes')
        self.assert_real_input_frozen(daily_editor, '08:00')
        self.assertTrue(self.window.compact_navigation.isEnabled())
        self.service.release.set()
        self.wait_for(lambda: self.window.session.snapshot.identity.path == Path('B.dll') and not self.worker.busy)
        self.assertFalse(original.raw_values)
        self.assertFalse(self.window.session.raw_values)

    def test_restore_freezes_late_input_and_inclusion_on_lazily_opened_daily_page(self):
        original = EditorSession(snapshot())
        original.set_daily_included(True)
        self.window.set_session(original)
        self.window.set_backup(self.service.backup)
        self.service.blocked_kind = 'restore'
        self.service.release.clear()
        self.respond(QDialogButtonBox.StandardButton.Ok)
        self.window.request_restore()
        self.wait_for(self.service.entered.is_set)
        self.window.activate_page('preferences')
        self.assert_real_input_frozen(self.window.findChild(QLineEdit, 'weights.TimeImportance.Student'), '47')
        self.window.activate_page('daily')
        switch = self.window.findChild(QCheckBox, 'dailyIncluded')
        self.assertFalse(switch.isEnabled())
        QTest.mouseClick(switch, Qt.MouseButton.LeftButton, pos=QPoint(8, switch.height() // 2))
        self.assertTrue(original.daily_included)
        self.assert_real_input_frozen(self.window.findChild(QLineEdit, 'daily.morning_minutes'), '08:00')
        self.service.release.set()
        self.wait_for(lambda: self.window.session is not original and not self.worker.busy)
        self.assertFalse(original.raw_values)
        self.assertFalse(self.window.session.raw_values)

    def test_failed_inspect_unfreezes_old_editors_and_preserves_prior_drafts(self):
        original = EditorSession(snapshot())
        original.set_value('transit.group_penalty', '204800')
        self.window.set_session(original)
        self.service.failed_paths.add(Path('B.dll'))
        self.service.blocked_kind = 'inspect'
        self.service.release.clear()
        self.respond(QDialogButtonBox.StandardButton.Discard)
        self.window.request_file(Path('B.dll'))
        self.wait_for(self.service.entered.is_set)
        self.window.activate_page('preferences')
        editor = self.window.findChild(QLineEdit, 'weights.TimeImportance.Student')
        self.assert_real_input_frozen(editor, '47')
        self.respond(QDialogButtonBox.StandardButton.Close)
        self.service.release.set()
        self.wait_for(lambda: not self.worker.busy)
        self.assertIs(self.window.session, original)
        self.assertEqual(original.raw_value('transit.group_penalty'), '204800')
        self.assertTrue(editor.isEnabled())
        self.assertFalse(editor.isReadOnly())
        editor.setFocus()
        editor.selectAll()
        QTest.keyClicks(editor, '47')
        self.assertEqual(original.current_value('weights.TimeImportance.Student'), 47)

    def test_scoped_save_keeps_editors_live_and_preserves_late_real_control_input(self):
        original = EditorSession(snapshot())
        original.set_value('fixes.map_recovery', True)
        self.window.set_session(original)
        self.service.blocked_kind = 'save'
        self.service.release.clear()
        self.respond(QDialogButtonBox.StandardButton.Save)
        self.window.request_save(SaveScope.MAP_FIX)
        self.wait_for(self.service.entered.is_set)
        self.window.activate_page('preferences')
        editor = self.window.findChild(QLineEdit, 'weights.TimeImportance.Student')
        self.assertTrue(editor.isEnabled())
        self.assertFalse(editor.isReadOnly())
        editor.setFocus()
        editor.selectAll()
        QTest.keyClicks(editor, '47')
        self.assertEqual(original.current_value('weights.TimeImportance.Student'), 47)
        self.service.release.set()
        self.wait_for(lambda: original.snapshot.values['fixes.map_recovery'] is True and not self.worker.busy)
        self.assertEqual(original.raw_value('weights.TimeImportance.Student'), '47')
        self.assertIn('weights.TimeImportance.Student', original.active_dirty_keys)


class QtApplicationLanguageTests(unittest.TestCase):
    def test_missing_frozen_chinese_catalog_is_an_explicit_failure(self):
        from ui.app import install_chinese_translation
        with tempfile.TemporaryDirectory() as directory, \
             patch.object(sys, 'frozen', True, create=True), \
             patch.object(sys, '_MEIPASS', directory, create=True):
            with self.assertRaisesRegex(RuntimeError, 'qtbase_zh_CN.qm'):
                install_chinese_translation(APP)

    def test_standard_qt_buttons_and_edit_menu_use_real_chinese_translation(self):
        buttons = QDialogButtonBox(QDialogButtonBox.StandardButton.Close)
        box = QMessageBox()
        box.setStandardButtons(QMessageBox.StandardButton.Ok)
        editor = QLineEdit('standard menu fixture')
        menu = editor.createStandardContextMenu()
        try:
            self.assertIn('关闭', buttons.button(QDialogButtonBox.StandardButton.Close).text())
            self.assertIn('确定', box.button(QMessageBox.StandardButton.Ok).text())
            self.assertTrue(any('复制' in action.text() for action in menu.actions()))
        finally:
            menu.deleteLater()
            buttons.deleteLater()
            box.deleteLater()
            editor.deleteLater()
            APP.processEvents()


class QtBootstrapTests(unittest.TestCase):
    def startup_failure_case(self, stage):
        import app_paths
        import application.diagnostics as diagnostics
        import application.editor_service as service_module
        import application.file_worker as worker_module
        import ui.app as app_module
        import ui.window as window_module
        real_worker = worker_module.FileWorker
        real_window = window_module.ModifierWindow
        real_close_logging = diagnostics.close_application_logging
        workers, windows, events, stopped_workers = [], [], [], set()
        escaped, exit_code, before_cleanup = None, None, None
        message_timer = QTimer(APP)
        message_timer.setInterval(5)
        def dismiss_failure_message():
            modal = APP.activeModalWidget()
            if isinstance(modal, QMessageBox):
                button = modal.button(QMessageBox.StandardButton.Ok)
                if button is not None:
                    button.click()
        message_timer.timeout.connect(dismiss_failure_message)
        def construct_service(root):
            if stage == 'service':
                raise RuntimeError('controlled service construction failure')
            return ControlledService()
        def construct_worker(service):
            worker = real_worker(service)
            # Keep real thread ownership outside failing v1.run to prevent WER/abort.
            workers.append(worker)
            def stopped():
                events.append('stopped')
                stopped_workers.add(id(worker))
            worker.stopped.connect(stopped)
            return worker
        def construct_window(worker, **kwargs):
            if stage == 'window':
                raise RuntimeError('controlled window construction failure')
            if stage == 'show':
                class FailingShowWindow(real_window):
                    def show(self):
                        raise RuntimeError('controlled show failure')
                window = FailingShowWindow(worker, **kwargs)
            else:
                window = real_window(worker, **kwargs)
            windows.append(window)
            return window
        def close_logging():
            events.append('logs_closed')
            real_close_logging()
        with tempfile.TemporaryDirectory() as directory:
            try:
                with patch.object(app_paths, 'JOBS_ROOT', Path(directory)), \
                     patch.object(app_paths, 'BACKUP_ROOT', Path(directory) / 'backups'), \
                     patch.object(service_module, 'EditorService', side_effect=construct_service), \
                     patch.object(worker_module, 'FileWorker', side_effect=construct_worker), \
                     patch.object(window_module, 'ModifierWindow', side_effect=construct_window), \
                     patch.object(diagnostics, 'close_application_logging', side_effect=close_logging):
                    message_timer.start()
                    try:
                        exit_code = app_module.run(['startup-failure-check'])
                    except Exception as exc:
                        escaped = exc
                    before_cleanup = list(events)
            finally:
                # This safety cleanup is distinct from the production observations above.
                message_timer.stop()
                for worker in workers:
                    if id(worker) not in stopped_workers:
                        worker.shutdown_when_idle()
                deadline = time.monotonic() + 3
                while len(stopped_workers) < len(workers) and time.monotonic() < deadline:
                    QTest.qWait(10)
                cleanup_completed = len(stopped_workers) == len(workers)
                real_close_logging()
                for window in windows:
                    window.set_session(None)
                    window.close()
                    window.deleteLater()
                if cleanup_completed:
                    for worker in workers:
                        worker.deleteLater()
                APP.processEvents()
            self.assertTrue(cleanup_completed, 'Safety cleanup must stop every retained real QThread')
            self.assertIsNone(escaped, f'Bootstrap failure escaped instead of graceful nonzero return: {escaped}')
            self.assertEqual(exit_code, 1)
            self.assertIn('logs_closed', before_cleanup)
            if workers:
                self.assertIn('stopped', before_cleanup)
                self.assertLess(before_cleanup.index('stopped'), before_cleanup.index('logs_closed'))
            path = Path(directory) / 'logs/modifier.log'
            text = path.read_text(encoding='utf-8')
            self.assertIn('controlled', text)
            path.rename(path.with_name('released.log'))

    def test_service_startup_failure_closes_diagnostics_and_returns_failure(self):
        self.startup_failure_case('service')

    def test_window_startup_failure_waits_real_worker_stopped_before_log_close(self):
        self.startup_failure_case('window')

    def test_show_startup_failure_waits_real_worker_stopped_before_log_close(self):
        self.startup_failure_case('show')

    def test_run_records_diagnostics_and_releases_log_after_worker_stops(self):
        code = '''
from pathlib import Path
import logging, tempfile, sys
from PySide6.QtCore import QTimer
from PySide6.QtWidgets import QApplication
import app_paths
from ui.app import create_application, run
with tempfile.TemporaryDirectory() as folder:
    app_paths.JOBS_ROOT = Path(folder)
    app_paths.BACKUP_ROOT = Path(folder) / 'backups'
    app = create_application(['bootstrap-test'])
    def close_window():
        logging.getLogger('ui.bootstrap_check').info('diagnostic marker before close')
        for window in app.topLevelWidgets():
            if window.isVisible(): window.close()
    QTimer.singleShot(50, close_window)
    assert run(['bootstrap-test']) == 0
    path = Path(folder) / 'logs/modifier.log'
    text = path.read_text(encoding='utf-8')
    assert 'diagnostic marker before close' in text
    assert 'File worker stopped' in text
    path.rename(path.with_name('closed.log'))
    assert 'clr' not in sys.modules
print('bootstrap diagnostics and graceful worker/log shutdown passed')
'''
        result = subprocess.run([sys.executable, '-c', code], cwd=Path(__file__).parent,
                                capture_output=True, text=True, encoding='utf-8', timeout=10)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)


class QtMeasurementBootstrapTests(unittest.TestCase):
    """Fresh processes: actual entry/transport/Qt with labelled context fixtures."""
    SETUP = '''
from pathlib import Path
from datetime import datetime, timezone, timedelta
import json, sys, tempfile, hashlib, time, os
from unittest.mock import patch
ROOT = Path.cwd().parent
sys.path.insert(0, str(ROOT))
import app_paths
folder_context = tempfile.TemporaryDirectory(dir=ROOT / 'jobs/ui-probe/temp')
folder = Path(folder_context.name)
app_paths.JOBS_ROOT = folder
app_paths.BACKUP_ROOT = folder / 'backups'
now = datetime.now(timezone.utc)
proof = {'value': 'FUNCTIONAL_FIXTURE_ONLY', 'source': 'controller_evidence',
         'reference': 'test_qt_session_flows.py explicit synthetic context',
         'verified': True, 'observed_at_utc': now.isoformat(),
         'valid_until_utc': (now + timedelta(minutes=5)).isoformat()}
config = {'protocol': 'modifier-product-ui-v1', 'scenario': 'startup',
          'event_file': str(folder / 'events.jsonl'),
          'control_file': str(folder / 'control.jsonl'),
          'artifact': {'kind': 'source', 'path': str(ROOT / 'CIM2_Modifier.py'),
                       'sha256': hashlib.sha256((ROOT / 'CIM2_Modifier.py').read_bytes()).hexdigest(),
                       'source_head': 'b' * 40},
          'controller_context': {'load_condition': dict(proof), 'antivirus': dict(proof)}}
config_path = folder / 'config.json'
config_path.write_text(json.dumps(config), encoding='utf-8')
from PySide6.QtCore import QTimer
from PySide6.QtWidgets import QMessageBox
from ui.app import create_application, run
def capture_functional_trace(label):
    target = os.environ.get('MODIFIER_UI_BOOTSTRAP_TRACE_DIR')
    if not target:
        return
    target = Path(target).resolve()
    if not target.is_relative_to(ROOT / 'jobs'):
        raise ValueError('Functional trace export must stay under ignored jobs')
    target.mkdir(parents=True, exist_ok=True)
    event_path = folder / 'events.jsonl'
    events = [json.loads(line) for line in event_path.read_text(encoding='utf-8').splitlines()] if event_path.exists() else []
    bindings = {name: hashlib.sha256((ROOT / name).read_bytes()).hexdigest()
                for name in ('CIM2_Modifier.py', 'src/ui/app.py', 'src/ui/measurement.py',
                             'src/test_qt_session_flows.py', 'src/application/file_worker.py',
                             'tools/product_ui_probe.py')}
    record = {'qualifier': 'FUNCTIONAL_TRACE_NOT_PRODUCT_PERFORMANCE',
              'label': label, 'source_sha256': bindings, 'events': events,
              'config': config,
              'limits': ['synthetic offscreen display', 'fixture controller security/load assertions',
                         'same-process parent command timer', 'dummy source HEAD',
                         'Qt/app imports already loaded by test before thin-entry call',
                         'no independent PID-tree memory/handles, actual IO, EXE or budget proof']}
    (target / (label + '.json')).write_text(json.dumps(record, ensure_ascii=False, indent=2), encoding='utf-8')
'''

    def child(self, code):
        result = subprocess.run([sys.executable, '-c', self.SETUP + code],
                                cwd=Path(__file__).parent, capture_output=True,
                                text=True, encoding='utf-8', timeout=15)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

    def test_normal_mode_ignores_environment_and_keeps_measurement_unimported(self):
        self.child('''
os.environ['MODIFIER_UI_MEASUREMENT_CONFIG'] = str(config_path)
app = create_application(['ordinary'])
QTimer.singleShot(50, lambda: app._modifier_window.close())
assert run(['ordinary']) == 0
assert 'ui.measurement' not in sys.modules
assert 'tools.product_ui_probe' not in sys.modules
assert not hasattr(app._modifier_window, '_measurement_observer')
assert app._modifier_worker._executor._observer is None
assert not hasattr(sys, '_modifier_process_entry_ns')
folder_context.cleanup()
''')

    def test_explicit_invalid_requests_fail_before_qt_services_and_modal(self):
        self.child('''
import ui.app as app_module
import application.editor_service as services
cases = [['app', '--ui-measurement-config'],
         ['app', '--ui-measurement-config=relative.json'],
         ['app', '--ui-measurement-config', 'relative.json'],
         ['app', '--ui-measurement-config', str(config_path)],
         ['app', '--ui-measurement-config', str(config_path), '--ui-measurement-config', str(config_path)]]
for args in cases:
    with patch.object(app_module, 'create_application', wraps=create_application) as create, \
         patch.object(services, 'EditorService', side_effect=RuntimeError('must not create service')) as service, \
         patch.object(QMessageBox, 'critical', return_value=QMessageBox.StandardButton.Ok) as modal:
        assert run(args) == 1
        assert not create.called, args
        assert not service.called, args
        assert not modal.called, args
assert not (folder / 'logs').exists()
folder_context.cleanup()
''')

    def test_explicit_context_and_unavailable_driver_fail_before_worker(self):
        self.child('''
import application.file_worker as workers
sys._modifier_process_entry_ns = time.perf_counter_ns()
for scenario, context in [('io', config['controller_context']), ('startup', {})]:
    config.update(scenario=scenario, controller_context=context)
    config_path.write_text(json.dumps(config), encoding='utf-8')
    with patch.object(workers, 'FileWorker', side_effect=RuntimeError('must not create worker')) as worker, \
         patch.object(QMessageBox, 'critical', return_value=QMessageBox.StandardButton.Ok) as modal:
        assert run(['app', '--ui-measurement-config', str(config_path)]) == 1
        assert not worker.called
        assert not modal.called
folder_context.cleanup()
''')

    TRACE = '''
import runpy
from tools import product_ui_probe as probe
real_provider = probe.TargetEnvironmentProvider
readers = {name: (lambda name=name: False if name == 'remote_session' else 'FUNCTIONAL_FIXTURE_' + name)
           for name in ('os', 'machine', 'cpu', 'python', 'power_scheme', 'remote_session')}
def fixture_provider(context, **kwargs):
    return real_provider(context, readers=readers, **kwargs)
app = create_application(['functional transport fixture'])
watch = QTimer(app)
watch.setInterval(10)
shutdown_sent = False
def poll_parent_fixture():
    global shutdown_sent
    if (folder / 'events.jsonl').exists() and not shutdown_sent:
        events = [json.loads(line) for line in (folder / 'events.jsonl').read_text(encoding='utf-8').splitlines()]
        if any(row['event'] == 'first_frame' for row in events):
            (folder / 'control.jsonl').write_text(json.dumps({'command': 'shutdown'}) + '\\n', encoding='utf-8')
            shutdown_sent = True
watch.timeout.connect(poll_parent_fixture)
watch.start()
QTimer.singleShot(5000, lambda: getattr(app, '_modifier_window', None) and app._modifier_window.close())
sys.argv = [str(ROOT / 'CIM2_Modifier.py'), '--ui-measurement-config', str(config_path)]
'''

    def test_real_thin_entry_transport_post_paint_and_cooperative_stop(self):
        self.child(self.TRACE + '''
with patch.object(probe, 'TargetEnvironmentProvider', side_effect=fixture_provider), \
     patch.object(QMessageBox, 'critical', side_effect=AssertionError('measurement must be nonmodal')), \
     patch('ui.app.create_application', wraps=create_application) as application_creation:
    try:
        runpy.run_path(str(ROOT / 'CIM2_Modifier.py'), run_name='__main__')
    except SystemExit as exc:
        assert exc.code == 0, exc.code
assert application_creation.call_count == 1
assert '--ui-measurement-config' not in application_creation.call_args.args[0]
watch.stop()
events = [json.loads(line) for line in (folder / 'events.jsonl').read_text(encoding='utf-8').splitlines()]
assert [row['event'] for row in events] == ['first_frame', 'worker_stopped'], events
frame, stopped = events
assert frame['process_entry_ns'] == sys._modifier_process_entry_ns
assert frame['process_entry_ns'] <= frame['imports_finished_ns'] <= frame['paint_finished_ns'] < frame['timestamp_ns']
assert frame['environment']['evidence']['capture_mode'] == 'fixture'
assert frame['environment']['display']['screen']
assert frame['environment']['display']['qpa'] == 'offscreen'
assert frame['environment']['display']['scale_mode'] == 'synthetic'
assert stopped['normal_close_requested'] is True
assert app._modifier_window._measurement_observer.stopped
assert '--ui-measurement-config' not in app.arguments()
log = folder / 'logs/modifier.log'
log.rename(log.with_name('released.log'))
assert 'clr' not in sys.modules
print('FUNCTIONAL_FIXTURE_ONLY: real root marker, ProductTrace transport, Qt paint and cooperative stop; fixture system/context/parent, dummy HEAD; no performance certification')
capture_functional_trace('fixture-transport')
folder_context.cleanup()
''')

    def test_native_provider_transport_keeps_synthetic_context_distinct(self):
        self.child(self.TRACE + '''
try:
    runpy.run_path(str(ROOT / 'CIM2_Modifier.py'), run_name='__main__')
except SystemExit as exc:
    assert exc.code == 0, exc.code
watch.stop()
events = [json.loads(line) for line in (folder / 'events.jsonl').read_text(encoding='utf-8').splitlines()]
assert [row['event'] for row in events] == ['first_frame', 'worker_stopped'], events
env = events[0]['environment']
assert env['evidence']['capture_mode'] == 'native'
assert env['evidence']['system']['os']['source'] == 'windows_registry_build'
assert env['evidence']['system']['machine']['source'] == 'IsWow64Process2'
assert env['evidence']['system']['power_scheme']['source'] == 'PowerGetActiveScheme'
assert env['evidence']['system']['remote_session']['source'] == 'WTSClientProtocolType'
assert env['display']['scale_mode'] == 'synthetic'
assert env['antivirus'] == 'FUNCTIONAL_FIXTURE_ONLY'
assert env['evidence']['controller']['antivirus']['automatic'] is False
print('NATIVE_FACTS_WITH_FIXTURE_CONTEXT_ONLY: ' + json.dumps(env, ensure_ascii=False))
capture_functional_trace('native-facts-fixture-context')
folder_context.cleanup()
''')

    def test_final_worker_trace_failure_returns_nonzero_after_actual_stop(self):
        self.child(self.TRACE + '''
class StopFailureProvider:
    def __init__(self, context, **kwargs):
        self.real = fixture_provider(context, **kwargs)
        self.calls = 0
    def snapshot(self, display):
        self.calls += 1
        if self.calls > 1:
            raise RuntimeError('controlled final worker trace failure')
        return self.real.snapshot(display)
with patch.object(probe, 'TargetEnvironmentProvider', side_effect=StopFailureProvider), \
     patch.object(QMessageBox, 'critical', side_effect=AssertionError('measurement must be nonmodal')):
    try:
        runpy.run_path(str(ROOT / 'CIM2_Modifier.py'), run_name='__main__')
    except SystemExit as exc:
        assert exc.code == 1, exc.code
watch.stop()
assert app._modifier_window._measurement_observer.failed
assert app._modifier_window._measurement_observer.stopped
events = [json.loads(line) for line in (folder / 'events.jsonl').read_text(encoding='utf-8').splitlines()]
assert [row['event'] for row in events] == ['first_frame']
log = folder / 'logs/modifier.log'
assert 'File worker stopped' in log.read_text(encoding='utf-8')
log.rename(log.with_name('released.log'))
capture_functional_trace('final-trace-failure')
folder_context.cleanup()
''')

    def test_runtime_environment_failure_returns_nonzero_and_releases_logs(self):
        self.child(self.TRACE + '''
class BrokenProvider:
    def snapshot(self, display):
        raise RuntimeError('controlled runtime environment failure')
with patch.object(probe, 'TargetEnvironmentProvider', return_value=BrokenProvider()), \
     patch.object(QMessageBox, 'critical', side_effect=AssertionError('measurement must be nonmodal')):
    try:
        runpy.run_path(str(ROOT / 'CIM2_Modifier.py'), run_name='__main__')
    except SystemExit as exc:
        assert exc.code == 1, exc.code
watch.stop()
assert app._modifier_window._measurement_observer.failed
assert app._modifier_window._measurement_observer.stopped
log = folder / 'logs/modifier.log'
log.rename(log.with_name('released.log'))
capture_functional_trace('runtime-environment-failure')
folder_context.cleanup()
''')


if __name__ == '__main__':
    unittest.main(verbosity=2)
