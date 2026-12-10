"""Regression checks for native checked-toolbutton paint and read-only navigation."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
import unittest
from PySide6.QtCore import Qt
from PySide6.QtTest import QTest
from ui.app import create_application
from ui.controls import CollapsibleSection
from ui.daily_page import DailyPage
from ui import tokens
from application.settings_schema import FIELDS

APP = create_application(['ui-interaction-check'])
from test_qt_settings_pages import full_synthetic_session


class UiReviewInteractionTests(unittest.TestCase):
    def setUp(self):
        self.widgets = []

    def show(self, widget):
        self.widgets.append(widget)
        widget.resize(700, 600)
        widget.show()
        APP.processEvents()
        return widget

    def tearDown(self):
        for widget in self.widgets:
            widget.close()
            widget.deleteLater()
        APP.processEvents()

    def test_expanded_section_paints_approved_light_background(self):
        section = self.show(CollapsibleSection())
        section.set_expanded(True)
        APP.processEvents()
        button = section.toggle
        image = button.grab().toImage()
        self.assertEqual(image.pixelColor(image.width() - 8, image.height() // 2).name(), tokens.SELECTED.lower())

    def assert_tabs_clickable(self, page):
        bar = page.groups.tabBar()
        for index in (1, 2, 0):
            QTest.mouseClick(bar, Qt.MouseButton.LeftButton, pos=bar.tabRect(index).center())
            APP.processEvents()
            self.assertEqual(page.groups.currentIndex(), index)

    def test_all_daily_tabs_can_be_browsed_without_a_file(self):
        page = self.show(DailyPage())
        self.assert_tabs_clickable(page)
        self.assertFalse(page.included.isEnabled())
        self.assertTrue(all(not editor.isEnabled() for editor in page.editors.values()))
        self.assertFalse(page.load_preset_button.isEnabled())
        self.assertFalse(page.chain_model.flags(page.chain_model.index(0, 1)) & Qt.ItemFlag.ItemIsEditable)

    def test_browsing_excluded_daily_pages_never_changes_drafts(self):
        session = full_synthetic_session()
        session.set_value('daily.morning_minutes', '08:45')
        before = {key: session.raw_value(key) for key in session.snapshot.values if key in FIELDS}
        dirty = session.active_dirty_keys, session.held_dirty_keys
        page = self.show(DailyPage(session))
        self.assert_tabs_clickable(page)
        self.assertFalse(page.editors['daily.morning_minutes'].isEnabled())
        self.assertEqual((session.active_dirty_keys, session.held_dirty_keys), dirty)
        self.assertEqual({key: session.raw_value(key) for key in before}, before)

    def test_day_and_resident_selectors_browse_existing_combinations_without_editing(self):
        session = full_synthetic_session()
        page = self.show(DailyPage(session))
        page.groups.setCurrentIndex(2)
        before = {key: session.raw_value(key) for key in session.snapshot.values if key in FIELDS}
        self.assertTrue(page.day.isEnabled())
        self.assertTrue(page.group.isEnabled())
        for selector, key in ((page.day, 'friday'), (page.group, 'Student')):
            selector.showPopup()
            index = selector.model().index(selector.findData(key), 0)
            QTest.mouseClick(selector.view().viewport(), Qt.MouseButton.LeftButton,
                             pos=selector.view().visualRect(index).center())
            APP.processEvents()
            self.assertEqual(selector.currentData(), key)
        self.assertEqual(page.chain_model.rowCount(), 10)
        self.assertEqual(page.chain_model.data(page.chain_model.index(0, 1)), '2.00')
        self.assertFalse(page.chain_model.flags(page.chain_model.index(0, 1)) & Qt.ItemFlag.ItemIsEditable)
        self.assertFalse(page.chain_model.setData(page.chain_model.index(0, 1), '8.50'))
        self.assertEqual({key: session.raw_value(key) for key in before}, before)

    def test_original_mode_allows_browsing_but_not_template_writes(self):
        session = full_synthetic_session()
        session.set_daily_included(True)
        session.set_value('daily.chain_mode', 'original')
        page = self.show(DailyPage(session))
        self.assert_tabs_clickable(page)
        self.assertTrue(page.day.isEnabled())
        self.assertTrue(page.group.isEnabled())
        self.assertTrue(page.table.isEnabled())
        index = page.chain_model.index(0, 1)
        self.assertFalse(page.chain_model.flags(index) & Qt.ItemFlag.ItemIsEditable)
        self.assertFalse(page.chain_model.setData(index, '8.50'))

    def test_included_template_remains_editable_and_file_lock_still_blocks_writes(self):
        session = full_synthetic_session()
        session.set_daily_included(True)
        page = self.show(DailyPage(session))
        index = page.chain_model.index(0, 1)
        self.assertTrue(page.chain_model.setData(index, '2.50'))
        page.set_editing_locked(True)
        self.assert_tabs_clickable(page)
        self.assertFalse(page.day.isEnabled())
        self.assertFalse(page.group.isEnabled())
        self.assertFalse(page.chain_model.setData(index, '9.00'))
        self.assertTrue(page.editors['daily.morning_minutes'].isReadOnly())
        self.assertEqual(session.raw_value(page.chain_model.key_for_row(0)), '2.50')


if __name__ == '__main__':
    unittest.main(verbosity=2)
