"""Compact native dialogs fit short content and keep long confirmations usable."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from pathlib import Path
import unittest
from unittest.mock import patch
from PySide6.QtCore import QPoint, Qt
from PySide6.QtWidgets import QDialog, QDialogButtonBox, QLabel, QScrollArea, QWidget
from PySide6.QtTest import QTest
from ui.app import create_application
from ui.operation_dialogs import TextDialog, resolve_unsaved, show_about

APP = create_application(['dialog-sizing'])
from test_qt_settings_pages import full_synthetic_session


class DialogSizingTests(unittest.TestCase):
    def setUp(self):
        self.parent = QWidget()
        self.parent.setGeometry(40, 40, 640, 480)
        self.parent.show()
        self.dialogs = []
        APP.processEvents()

    def tearDown(self):
        for dialog in self.dialogs:
            dialog.close()
            dialog.deleteLater()
        self.parent.close()
        self.parent.deleteLater()
        APP.processEvents()

    def show_dialog(self, lines, buttons=QDialogButtonBox.StandardButton.Close):
        dialog = TextDialog(self.parent, '处理未保存更改', lines, buttons)
        self.dialogs.append(dialog)
        dialog.show()
        APP.processEvents()
        return dialog

    def assert_buttons_visible(self, dialog):
        for button in dialog.buttons.buttons():
            rect = button.rect().translated(button.mapTo(dialog, QPoint()))
            self.assertTrue(dialog.rect().contains(rect), (dialog.size(), rect))
            self.assertFalse(button.visibleRegion().isEmpty())

    def test_short_notice_has_no_large_empty_area(self):
        dialog = self.show_dialog(['1项未保存更改。'],
            QDialogButtonBox.StandardButton.Save | QDialogButtonBox.StandardButton.Discard |
            QDialogButtonBox.StandardButton.Cancel)
        self.assertLessEqual(dialog.width(), 480)
        self.assertLessEqual(dialog.height(), 220)
        self.assert_buttons_visible(dialog)
        self.assertEqual(dialog.findChild(QScrollArea).verticalScrollBar().maximum(), 0)

    def test_about_uses_name_then_version_and_description_in_a_compact_layout(self):
        observed = []
        def inspect(dialog):
            self.dialogs.append(dialog)
            dialog.show()
            APP.processEvents()
            observed.append(dialog)
            self.assertLessEqual(dialog.width(), 440)
            self.assertLessEqual(dialog.height(), 240)
            texts = [item.text() for item in dialog.findChildren(QLabel)]
            self.assertIn('Cimod', texts)
            self.assertTrue(any(text.startswith('应用版本：') for text in texts))
            self.assertIn('Cities in Motion 2 参数与修复工具', texts)
            self.assert_buttons_visible(dialog)
            QTest.mouseClick(dialog.buttons.button(QDialogButtonBox.StandardButton.Close), Qt.MouseButton.LeftButton)
            return QDialog.DialogCode.Rejected
        with patch.object(TextDialog, 'exec', new=inspect):
            show_about(self.parent)
        self.assertEqual(len(observed), 1)

    def test_unsaved_with_held_drafts_is_compact_and_cancel_keeps_raw_input(self):
        session = full_synthetic_session()
        session.set_value('transit.group_penalty', '204800')
        session.set_value('daily.morning_minutes', '07:')
        before = session.raw_values
        def inspect(dialog):
            self.dialogs.append(dialog)
            dialog.show()
            APP.processEvents()
            self.assertLessEqual(dialog.height(), 260)
            self.assert_buttons_visible(dialog)
            QTest.mouseClick(dialog.buttons.button(QDialogButtonBox.StandardButton.Cancel), Qt.MouseButton.LeftButton)
            return dialog.result()
        with patch.object(TextDialog, 'exec', new=inspect):
            self.assertEqual(resolve_unsaved(self.parent, session), 'cancel')
        self.assertEqual(session.raw_values, before)

    def test_long_confirmation_scrolls_and_keeps_actions_inside_parent(self):
        path = 'D:/中文 游戏/' + '很长的文件目录/' * 18 + 'Assembly-CSharp.dll'
        lines = [path] + [f'设置 {i}：{i}' for i in range(80)]
        dialog = self.show_dialog(lines, QDialogButtonBox.StandardButton.Save | QDialogButtonBox.StandardButton.Cancel)
        self.assertLessEqual(dialog.height(), self.parent.height() - 24)
        self.assertLessEqual(dialog.width(), self.parent.width() - 24)
        self.assert_buttons_visible(dialog)
        self.assertIn(path, [item.text() for item in dialog.findChildren(QLabel)])
        scroll = dialog.findChild(QScrollArea)
        self.assertGreater(scroll.verticalScrollBar().maximum(), 0)
        last = next(item for item in dialog.findChildren(QLabel) if item.text() == lines[-1])
        scroll.ensureWidgetVisible(last)
        APP.processEvents()
        rect = last.rect().translated(last.mapTo(scroll.viewport(), QPoint()))
        self.assertTrue(scroll.viewport().rect().intersects(rect))

    def test_height_tracks_content_instead_of_using_one_default(self):
        short = self.show_dialog(['1项未保存更改。'])
        short_height = short.height()
        short.hide()
        long = self.show_dialog(['1项未保存更改。'] * 8)
        self.assertGreater(long.height(), short_height + 40)
        self.assert_buttons_visible(long)

    def test_dialog_remains_on_screen_when_parent_is_mostly_offscreen(self):
        available = self.parent.screen().availableGeometry()
        self.parent.move(available.right() - 120, available.bottom() - 80)
        APP.processEvents()
        dialog = self.show_dialog(['1项未保存更改。'])
        self.assertTrue(available.contains(dialog.frameGeometry()), (available, dialog.frameGeometry()))
        self.assert_buttons_visible(dialog)


if __name__ == '__main__':
    unittest.main(verbosity=2)
