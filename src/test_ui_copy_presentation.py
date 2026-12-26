"""Descriptions stay on-demand; editable advanced groups preserve their controls."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from pathlib import Path
import unittest
from unittest.mock import patch
from PySide6.QtCore import Qt
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QLabel, QPushButton, QWidget
from ui.app import create_application
from ui.controls import CollapsibleSection
from ui.preferences_page import PreferencesPage
from ui.transit_page import TransitPage
from ui.daily_page import DailyPage
from ui.repairs_page import RepairsPage
from ui.operation_dialogs import TextDialog, show_operation_error
from application.editor_service import OperationError

APP = create_application(['copy-presentation-check'])
from test_qt_settings_pages import full_synthetic_session


class MinimalCopyPresentationTests(unittest.TestCase):
    def setUp(self):
        self.session = full_synthetic_session()
        self.widgets = []

    def page(self, cls):
        widget = cls(self.session)
        self.widgets.append(widget)
        return widget

    def tearDown(self):
        for widget in self.widgets:
            widget.close()
            widget.deleteLater()
        APP.processEvents()

    def test_pages_show_only_approved_repair_descriptions(self):
        for cls in (PreferencesPage, TransitPage, DailyPage, RepairsPage):
            with self.subTest(page=cls.__name__):
                page = self.page(cls)
                paragraphs = [item.text() for item in page.findChildren(QLabel)
                              if item.objectName() == 'helpText' and not item.text().endswith('\n0～100')]
                self.assertEqual(paragraphs, [
                    '修正界面绘制缓冲区长度不一致的问题。',
                    '缓存创意工坊地图，载入前检查地图文件。',
                    '同步线路和车站操作，检测到失步时暂停游戏。联机双方需使用相同的 DLL 并开启此项。',
                    '分批绘制线路、车辆和站点标记，修复大量对象同时显示时的缺失问题。',
                    '开启后，可点击车辆或市民详情页的摄像机按钮进入第一人称视角。',
                ] if cls is RepairsPage else [])

    def test_click_to_expand_groups_contain_actual_editors(self):
        for cls in (TransitPage, DailyPage, RepairsPage):
            with self.subTest(page=cls.__name__):
                page = self.page(cls)
                for section in page.findChildren(CollapsibleSection):
                    self.assertTrue(any(section.isAncestorOf(editor) for editor in page.editors.values()),
                                    section.toggle.text())

    def test_special_parameter_help_is_a_short_hover_on_input_and_label(self):
        page = self.page(TransitPage)
        for key in ('transit.max_lines', 'transit.service_enabled', 'transit.service_gap_minutes',
                    'transit.first_buffer_minutes'):
            editor = page.editors[key]
            self.assertTrue(editor.toolTip(), key)
            self.assertLessEqual(len(editor.toolTip()), 40)
            if key != 'transit.service_enabled':
                self.assertTrue(any(item.toolTip() == editor.toolTip() for item in page.findChildren(QLabel)), key)
        for item in page.findChildren(QWidget):
            for phrase in ('不等于', '不是', '不保证', '不改变', '不表示', '不只', '并非'):
                self.assertNotIn(phrase, item.toolTip())
        self.assertFalse(page.editors['transit.search_strength'].toolTip())

    def test_chain_statistics_are_available_by_hover(self):
        page = self.page(DailyPage)
        self.assertEqual(page.total.toolTip(), page.chain_model.metrics_text())
        self.assertFalse(any(item.toggle.text() == '组合统计' for item in page.findChildren(CollapsibleSection)))

    def test_error_details_hover_and_copy_preserve_the_actual_diagnostic(self):
        parent = QWidget()
        self.widgets.append(parent)
        error = OperationError('controlled', 'controlled actual diagnostic', 'unknown', diagnostic_id='copy-policy-test')
        observed = []
        def inspect(dialog):
            observed.append(True)
            dialog.show()
            APP.processEvents()
            self.assertEqual(dialog.findChildren(CollapsibleSection), [])
            button = next(item for item in dialog.findChildren(QPushButton) if item.text() == '复制错误详情')
            self.assertIn(error.message, button.toolTip())
            self.assertIn(error.diagnostic_id, button.toolTip())
            QTest.mouseClick(button, Qt.MouseButton.LeftButton)
            QTest.qWait(30)
            self.assertIn(error.message, APP.clipboard().text())
            self.assertIn(error.diagnostic_id, APP.clipboard().text())
            dialog.hide()
            return 0
        with patch.object(TextDialog, 'exec', new=inspect):
            show_operation_error(parent, error, Path('synthetic.dll'))
        self.assertTrue(observed)


if __name__ == '__main__':
    unittest.main(verbosity=2)
