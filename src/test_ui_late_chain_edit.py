"""Late chain edits across real FileWorker callbacks; service files are synthetic."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')

from pathlib import Path
import threading
import unittest
from unittest.mock import patch

from PySide6.QtCore import QPoint, Qt, QCoreApplication, QEvent, QEventLoop, QTimer
from PySide6.QtGui import QColor
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QLineEdit, QWidget
from shiboken6 import isValid

from application.editor_session import EditorSession
from application.file_worker import FileWorker
from application.settings_schema import SaveScope
from test_qt_session_flows import APP, ControlledService, snapshot
from ui import tokens
from ui.window import ModifierWindow


class LateChainEditTests(unittest.TestCase):
    def setUp(self):
        self.service = ControlledService()
        self.worker = FileWorker(self.service)
        self.stopped = False
        self.worker.stopped.connect(lambda: setattr(self, 'stopped', True))
        self.window = ModifierWindow(self.worker)
        self.window.setGeometry(0, 0, 780, 760)
        self.session = EditorSession(snapshot())
        self.session.set_daily_included(True)
        self.window.set_session(self.session)
        self.window.activate_page('daily')
        self.daily = self.window._pages['daily']
        self.daily.groups.setCurrentIndex(2)
        self.window.show()
        APP.processEvents()

    def wait_for(self, condition, timeout=3000):
        if condition():
            return
        loop = QEventLoop()
        poll, expiry = QTimer(), QTimer()
        poll.setInterval(5)
        expiry.setSingleShot(True)
        def check():
            if condition():
                loop.quit()
        poll.timeout.connect(check)
        expiry.timeout.connect(loop.quit)
        poll.start()
        expiry.start(timeout)
        loop.exec()
        poll.stop()
        expiry.stop()
        self.assertTrue(condition(), 'Real Qt callback did not reach its expected state')

    def tearDown(self):
        if QWidget.mouseGrabber() is not None:
            QWidget.mouseGrabber().releaseMouse()
        self.service.release.set()
        self.worker.shutdown_when_idle()
        self.wait_for(lambda: self.stopped)
        self.window.set_session(None)
        self.window.close()
        self.window.deleteLater()
        self.worker.deleteLater()
        APP.processEvents()
        # There is no outer QApplication.exec() in this test process to drain
        # deferred destruction before the next window/worker lifecycle begins.
        QCoreApplication.sendPostedEvents(None, QEvent.Type.DeferredDelete)
        self.assertFalse(isValid(self.window))
        self.assertFalse(isValid(self.worker))

    def block_save(self):
        self.session.set_value('transit.group_penalty', '204800')
        self.window.refresh_state()
        self.assertTrue(self.window.save_button.isEnabled())
        self.service.blocked_kind = 'save'
        self.service.entered.clear()
        self.service.release.clear()
        with patch('ui.operation_dialogs.confirm_save', return_value=True):
            self.assertTrue(self.window.request_save(SaveScope.ALL_CHANGES))
        self.wait_for(self.service.entered.is_set)
        self.assertTrue(self.worker.busy)
        self.assertTrue(self.daily.chart.editable())

    def finish_save(self):
        self.service.release.set()
        self.wait_for(lambda: self.session.snapshot.identity.dll_sha256 == 'c' * 64
                      and not self.worker.busy and not self.window._busy)
        self.assertIs(self.window.session, self.session)
        call = next(call for call in self.service.calls if call[0] == 'save')
        self.assertEqual(call[1][1].dirty_keys, frozenset({'transit.group_penalty'}))
        self.assertEqual(call[1][2], SaveScope.ALL_CHANGES)
        self.assertNotEqual(call[2], threading.get_ident())
        self.assertEqual(self.session.snapshot.values['transit.group_penalty'], 204800)

    def inline_editor(self):
        model, table = self.daily.chain_model, self.daily.table
        index = model.index(model.templates.index('21'), 1)
        self.daily.scroll.ensureWidgetVisible(table)
        table.scrollTo(index)
        table.setCurrentIndex(index)
        table.edit(index)
        APP.processEvents()
        editors = [editor for editor in table.findChildren(QLineEdit) if editor.isVisible()]
        self.assertEqual(len(editors), 1)
        editor = editors[0]
        editor.setFocus()
        editor.selectAll()
        return editor

    def begin_drag(self):
        chart = self.daily.chart
        chart.select_key('21')
        self.daily.scroll.ensureWidgetVisible(chart)
        APP.processEvents()
        before = self.daily.chain_model.row_values()
        rail = chart.slider_rect()
        start = QPoint(round(rail.left() + rail.width() * .64), round(rail.center().y()))
        target = QPoint(round(rail.left() + rail.width() * .40), start.y())
        global_point = chart.mapToGlobal(start)
        self.assertIs(APP.widgetAt(global_point), chart)
        QTest.mousePress(self.window.windowHandle(), Qt.MouseButton.LeftButton,
                         pos=chart.mapTo(self.window, start))
        QTest.mouseMove(self.window.windowHandle(), chart.mapTo(self.window, target), 5)
        APP.processEvents()
        preview = chart.distribution()
        self.assertNotEqual(preview, before)
        self.assertTrue(3990 <= preview['21'] <= 4010)
        self.assertEqual(self.daily.chain_model.row_values(), before)
        return before, preview, target

    def release_drag(self, target):
        QTest.mouseRelease(self.window.windowHandle(), Qt.MouseButton.LeftButton,
                           pos=self.daily.chart.mapTo(self.window, target))
        APP.processEvents()

    def assert_equally_reduced_selected_share(self, before, after, target):
        self.assertEqual(after['21'], target)
        self.assertEqual(sum(after.values()), 10000)
        gains = [after[key] - value for key, value in before.items() if key != '21']
        self.assertTrue(all(gain >= 0 for gain in gains))
        self.assertLessEqual(max(gains) - min(gains), 1)
        self.assertEqual(sum(gains), before['21'] - target)

    def test_save_callback_preserves_live_inline_editor_and_original_baseline(self):
        self.block_save()
        before = self.daily.chain_model.row_values()
        editor = self.inline_editor()
        QTest.keyClicks(editor, '10')
        self.assertEqual(self.session.raw_value('chains.mon_thu.BlueCollar.21'), '10')
        self.assertEqual(editor._chain_baseline, before)
        self.finish_save()
        self.assertTrue(isValid(editor) and editor.isVisible())
        self.assertIs(self.daily.probability_delegate.current_editor, editor)
        self.assertEqual(editor.text(), '10')
        self.assertEqual(editor._chain_baseline, before)
        self.assertEqual(self.session.snapshot.values['chains.mon_thu.BlueCollar.21'], 6400)
        QTest.keyClick(editor, Qt.Key.Key_End)
        QTest.keyClicks(editor, '.50')
        QTest.keyClick(editor, Qt.Key.Key_Return)
        APP.processEvents()
        self.assert_equally_reduced_selected_share(before, self.daily.chain_model.row_values(), 1050)
        self.assertTrue(any(key.startswith('chains.') for key in self.session.active_dirty_keys))

    def test_save_callback_keeps_pending_chart_drag_until_real_release(self):
        self.block_save()
        committed = []
        self.daily.chart.distributionEdited.connect(committed.append)
        before, preview, target = self.begin_drag()
        self.assertEqual(committed, [])
        self.finish_save()
        self.assertEqual(self.daily.chart.distribution(), preview)
        self.assertEqual(self.daily.chain_model.row_values(), before)
        self.assertEqual(committed, [])
        self.release_drag(target)
        self.assertEqual(committed, [preview])
        self.assertEqual(self.daily.chain_model.row_values(), preview)
        self.assert_equally_reduced_selected_share(before, preview, preview['21'])
        self.assertEqual(self.session.snapshot.values['chains.mon_thu.BlueCollar.21'], 6400)

    def test_actual_inspect_and_restore_locks_cancel_pending_chart_drag(self):
        for kind in ('inspect', 'restore'):
            with self.subTest(kind=kind):
                self.session = EditorSession(snapshot())
                self.session.set_daily_included(True)
                self.window.set_session(self.session)
                self.window.set_backup(self.service.backup)
                self.daily.groups.setCurrentIndex(2)
                committed = []
                self.daily.chart.distributionEdited.connect(committed.append)
                before, preview, target = self.begin_drag()
                self.service.blocked_kind = kind
                self.service.entered.clear()
                self.service.release.clear()
                if kind == 'inspect':
                    self.assertTrue(self.window.request_file(Path('B.dll')))
                else:
                    with patch('ui.operation_dialogs.confirm_restore', return_value=True):
                        self.assertTrue(self.window.request_restore())
                self.wait_for(self.service.entered.is_set)
                self.assertFalse(self.daily.chart.editable())
                self.assertEqual(self.daily.chart.distribution(), before)
                self.release_drag(target)
                self.assertEqual(committed, [])
                self.assertEqual(self.daily.chain_model.row_values(), before)
                self.assertFalse(self.session.active_dirty_keys)
                self.service.release.set()
                original = self.session
                self.wait_for(lambda: self.window.session is not original
                              and not self.worker.busy and not self.window._busy)
                self.daily.chart.distributionEdited.disconnect(committed.append)

    def table_color(self, index):
        self.daily.scroll.ensureWidgetVisible(self.daily.table)
        self.daily.table.scrollTo(index)
        APP.processEvents()
        rect = self.daily.table.visualRect(index)
        point = QPoint(rect.left() + 4, rect.center().y())
        image = self.daily.table.viewport().grab().toImage()
        return image.pixelColor(round(point.x() * image.devicePixelRatio()),
                                round(point.y() * image.devicePixelRatio())).name()

    def test_readonly_refresh_preserves_table_selection_focus_colors_and_edit_guards(self):
        table, model = self.daily.table, self.daily.chain_model
        index = model.index(1, 1)
        self.daily.scroll.ensureWidgetVisible(table)
        table.scrollTo(index)
        self.window.activateWindow()
        APP.processEvents()
        QTest.mouseClick(table.viewport(), Qt.MouseButton.LeftButton,
                         pos=table.visualRect(index).center())
        self.assertEqual(table.currentIndex(), index)
        self.assertIs(APP.focusWidget(), table)
        def assert_selected_color(cell, color):
            actual, expected = QColor(self.table_color(cell)), QColor(color)
            # Native focus painting adds a small gradient over the QSS color.
            self.assertLessEqual(max(abs(actual.red() - expected.red()),
                                     abs(actual.green() - expected.green()),
                                     abs(actual.blue() - expected.blue())), 8)
        assert_selected_color(index, tokens.SELECTED)
        self.assertEqual(self.table_color(model.index(0, 1)), tokens.SURFACE.lower())
        for _ in range(3):
            self.daily.set_editing_locked(True)
            self.assertTrue(table.property('readOnlyMode'))
            self.assertTrue(table.isEnabled())
            self.assertEqual(table.currentIndex(), index)
            self.assertIs(APP.focusWidget(), table)
            assert_selected_color(index, '#e7e5ed')
            self.assertEqual(self.table_color(model.index(0, 1)), tokens.BACKGROUND.lower())
            self.assertFalse(model.flags(index) & Qt.ItemFlag.ItemIsEditable)
            self.assertFalse(model.setData(index, '7.77'))
            other = model.index(2, 1)
            QTest.mouseClick(table.viewport(), Qt.MouseButton.LeftButton,
                             pos=table.visualRect(other).center())
            self.assertEqual(table.currentIndex(), other)
            assert_selected_color(other, '#e7e5ed')
            self.daily.set_editing_locked(False)
            self.assertFalse(table.property('readOnlyMode'))
            self.assertEqual(table.currentIndex(), other)
            self.assertIs(APP.focusWidget(), table)
            assert_selected_color(other, tokens.SELECTED)
            self.assertEqual(self.table_color(model.index(0, 1)), tokens.SURFACE.lower())
            self.assertTrue(model.flags(other) & Qt.ItemFlag.ItemIsEditable)
            table.setCurrentIndex(index)
        self.assertEqual(self.session.raw_values, {})

    def test_clear_and_replace_sessions_after_chart_commit_keeps_table_browsable(self):
        for _ in range(4):
            before, preview, target = self.begin_drag()
            self.release_drag(target)
            self.assertEqual(self.daily.chain_model.row_values(), preview)
            self.assertTrue(any(key.startswith('chains.') for key in self.session.active_dirty_keys))
            self.window.set_session(None)
            APP.processEvents()
            self.assertIsNone(self.daily.chain_model.row_values())
            self.assertTrue(self.daily.table.property('readOnlyMode'))
            self.assertTrue(self.daily.table.isEnabled())
            self.assertFalse(self.daily.chart.editable())
            self.assertFalse(self.daily.table.findChildren(QLineEdit))
            self.session = EditorSession(snapshot())
            self.session.set_daily_included(True)
            self.window.set_session(self.session)
            APP.processEvents()
            self.assertEqual(self.daily.chain_model.row_values(), before)
            self.assertFalse(self.daily.table.property('readOnlyMode'))
            self.assertTrue(self.daily.chart.editable())
            self.assertFalse(self.session.raw_values)


if __name__ == '__main__':
    unittest.main(verbosity=2)
