"""User-requested integrated editing interactions; synthetic session unless specified."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
import unittest
from unittest.mock import patch
from PySide6.QtCore import Qt, QPoint
from PySide6.QtGui import QPalette
from PySide6.QtWidgets import QApplication, QPushButton, QLineEdit, QCheckBox, QStyle, QStyleOptionButton
from PySide6.QtTest import QTest
from test_qt_settings_pages import full_synthetic_session
from ui.window import ModifierWindow
from application.default_profile import DEFAULT_GROUPS
from ui import tokens
from ui.chain_chart import redistribute

APP = QApplication.instance() or QApplication([])
APP.setStyleSheet(tokens.STYLESHEET)


class RedesignTests(unittest.TestCase):
    def setUp(self):
        self.session = full_synthetic_session()
        self.session.set_daily_included(True)
        self.window = ModifierWindow(None)
        self.window.set_session(self.session)
        self.window.resize(1100, 760)
        self.window.show()
        APP.processEvents()

    def tearDown(self):
        self.window.close()
        self.window.deleteLater()
        APP.processEvents()

    def page(self, key):
        self.window.activate_page(key)
        APP.processEvents()
        return self.window._pages[key]

    def test_only_global_save_and_title_checkboxes(self):
        for name in ('transit', 'repairs', 'daily'):
            self.page(name)
        self.assertFalse([b for b in self.window.findChildren(QPushButton) if b.text() == '保存此项'])
        repairs = self.page('repairs')
        self.assertEqual(repairs.editors['fixes.ui_mesh_capacity'].text(), '界面绘制修复')
        self.assertEqual(repairs.editors['fixes.map_recovery'].text(), '地图缓存与加载保护')

    def test_path_can_be_typed_and_mismatch_blocks_save(self):
        self.assertIsInstance(self.window.path_label, QLineEdit)
        self.session.set_value('transit.group_penalty', '500')
        self.window.path_label.setText('another.dll')
        self.window.refresh_state()
        self.assertFalse(self.window.save_button.isEnabled())
        with patch.object(self.window, 'request_file') as read:
            QTest.keyClick(self.window.path_label, Qt.Key.Key_Return)
            self.assertEqual(str(read.call_args.args[0]), 'another.dll')

    def test_generation_is_disabled_but_mode_remains_available(self):
        daily = self.page('daily')
        self.assertFalse(daily.groups.widget(1).isEnabled())
        self.assertTrue(daily.editors['daily.chain_mode'].isEnabled())
        daily.editors['daily.chain_mode'].setCurrentIndex(0)
        self.assertTrue(daily.groups.widget(1).isEnabled())
        self.assertFalse(daily.chart.editable())

    def test_raw_values_survive_all_navigation(self):
        daily = self.page('daily')
        edit = daily.editors['daily.morning_minutes']
        edit.setFocus()
        edit.selectAll()
        QTest.keyClicks(edit, '07:')
        self.page('transit')
        self.page('preferences')
        self.page('daily')
        self.assertEqual(edit.text(), '07:')
        self.assertEqual(self.session.raw_value('daily.morning_minutes'), '07:')

    def test_defaults_are_scoped_and_never_write(self):
        self.session.set_value('daily.morning_minutes', '08:')
        self.session.set_value('transit.time_multiplier', '19')
        page = self.page('preferences')
        page.defaults_button.click()
        for key, value in DEFAULT_GROUPS['preferences'].items():
            self.assertEqual(self.session.current_value(key), value)
        self.assertEqual(self.session.raw_value('daily.morning_minutes'), '08:')
        self.assertEqual(self.session.raw_value('transit.time_multiplier'), '19')
        self.assertEqual(self.session.snapshot.values['transit.time_multiplier'], 7)
        daily = self.page('daily')
        daily.timing_defaults_button.click()
        self.assertEqual(self.session.current_value('daily.morning_minutes'), 420)
        self.assertEqual(self.session.raw_value('transit.time_multiplier'), '19')

    def test_numeric_combination_edit_equally_rebalances_and_keeps_sum(self):
        daily = self.page('daily')
        model = daily.chain_model
        before = model.row_values()
        idx = model.index(0, 1)
        self.assertTrue(model.setData(idx, '1'))
        after = model.row_values()
        self.assertEqual(sum(after.values()), 10000)
        self.assertEqual(after['0'], 100)
        gains = [after[k] - before[k] for k in before if k != '0']
        self.assertLessEqual(max(gains) - min(gains), 1)
        self.assertTrue(model.setData(idx, 'bad'))
        self.assertEqual(self.session.raw_value(model.key_for_row(0)), 'bad')
        self.assertFalse(daily.chart.editable())

    def test_time_popup_commits_only_on_accept(self):
        daily = self.page('daily')
        key = 'daily.morning_minutes'
        before = self.session.raw_value(key)
        daily.time_buttons[key].click()
        APP.processEvents()
        popup = daily._time_popup
        popup.dial.setValue(481)
        popup.reject()
        self.assertEqual(self.session.raw_value(key), before)
        daily.time_buttons[key].click()
        daily._time_popup.dial.setValue(482)
        daily._time_popup.accept()
        self.assertEqual(self.session.raw_value(key), '08:02')
        self.assertEqual(daily.editors[key].text(), '08:02')

    def inline_editor(self, page):
        page.groups.setCurrentIndex(2)
        index = page.chain_model.index(0, 1)
        page.scroll.ensureWidgetVisible(page.table)
        page.table.setCurrentIndex(index)
        page.table.edit(index)
        APP.processEvents()
        editor = page.probability_delegate.current_editor
        editor.selectAll()
        return editor

    def test_inline_typing_enables_save_before_leaving_and_commits_once(self):
        page = self.page('daily')
        before = page.chain_model.row_values()
        editor = self.inline_editor(page)
        QTest.keyClicks(editor, '10')
        self.assertTrue(self.window.save_button.isEnabled())
        QTest.keyClick(editor, Qt.Key.Key_Return)
        APP.processEvents()
        self.assertEqual(page.chain_model.row_values(), redistribute(before, '0', 1000))

    def test_inline_escape_restores_original_raw_and_other_shares(self):
        page = self.page('daily')
        before = page.chain_model.row_values()
        editor = self.inline_editor(page)
        QTest.keyClicks(editor, 'bad')
        QTest.keyClick(editor, Qt.Key.Key_Escape)
        APP.processEvents()
        self.assertEqual(page.chain_model.row_values(), before)
        self.assertFalse(self.session.active_dirty_keys)

    def test_group_switch_keeps_invalid_inline_raw_in_original_group(self):
        page = self.page('daily')
        key = page.chain_model.key_for_row(0)
        editor = self.inline_editor(page)
        QTest.keyClicks(editor, 'bad')
        page.day.setCurrentIndex(page.day.findData('friday'))
        APP.processEvents()
        self.assertEqual(self.session.raw_value(key), 'bad')
        self.assertEqual(page.chain_model.data(page.chain_model.index(0, 1)), '2.00')

    def test_locked_popup_and_chart_cannot_commit_late(self):
        page = self.page('daily')
        key = 'daily.morning_minutes'
        page.time_buttons[key].click()
        popup = page._time_popup
        popup.dial.setValue(700)
        page.set_editing_locked(True)
        popup.accept()
        self.assertEqual(self.session.current_value(key), 450)
        self.assertFalse(page.chart.editable())

    def test_selected_input_uses_white_text_on_purple(self):
        edit = self.window.path_label
        edit.setFocus()
        edit.selectAll()
        APP.processEvents()
        self.assertEqual(edit.palette().color(QPalette.ColorRole.Highlight).name(), tokens.ACCENT.lower())
        self.assertEqual(edit.palette().color(QPalette.ColorRole.HighlightedText).name(), '#ffffff')

    def test_checked_indicator_has_white_mark_on_purple(self):
        checkbox = self.page('daily').included
        option = QStyleOptionButton()
        option.initFrom(checkbox)
        rect = checkbox.style().subElementRect(QStyle.SubElement.SE_CheckBoxIndicator, option, checkbox)
        image = checkbox.grab(rect).toImage()
        colors = [image.pixelColor(x, y).name() for x in range(image.width()) for y in range(image.height())]
        self.assertIn(tokens.ACCENT.lower(), colors)
        self.assertIn('#ffffff', colors)

    def test_same_session_save_refresh_preserves_inline_baseline(self):
        page = self.page('daily')
        before = page.chain_model.row_values()
        editor = self.inline_editor(page)
        QTest.keyClicks(editor, '10')
        page.set_editing_locked(False)
        page.load_session(self.session)
        APP.processEvents()
        from shiboken6 import isValid
        self.assertTrue(isValid(editor) and editor.isVisible())
        QTest.keyClick(editor, Qt.Key.Key_Return)
        APP.processEvents()
        self.assertEqual(page.chain_model.row_values(), redistribute(before, '0', 1000))

    def test_same_session_save_refresh_preserves_pending_drag(self):
        page = self.page('daily')
        page.groups.setCurrentIndex(2)
        chart = page.chart
        page.scroll.ensureWidgetVisible(chart)
        APP.processEvents()
        rail = chart.slider_rect()
        target = QPoint(round(rail.center().x()), round(rail.center().y()))
        QTest.mousePress(chart, Qt.MouseButton.LeftButton, pos=target)
        preview = chart.distribution()
        self.assertGreater(preview['0'], 4000)
        page.set_editing_locked(False)
        page.load_session(self.session)
        QTest.mouseRelease(chart, Qt.MouseButton.LeftButton, pos=target)
        self.assertEqual(page.chain_model.row_values(), preview)
        self.assertEqual(sum(page.chain_model.row_values().values()), 10000)


if __name__ == '__main__':
    unittest.main()
