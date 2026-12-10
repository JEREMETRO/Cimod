"""Real Qt settings behavior; fixtures are synthetic, never game evidence."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from pathlib import Path
from copy import deepcopy
import unittest
from PySide6.QtCore import Qt
from PySide6.QtWidgets import QApplication, QCheckBox, QComboBox, QDialogButtonBox, QLineEdit, QTabWidget, QTableView
from PySide6.QtTest import QSignalSpy, QTest
from application.default_profile import DEFAULT_GROUPS
from application.editor_session import EditorSession
from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope, ValidationIssue, ValidatedChanges
from model_settings import ACTIVITY_PROBABILITY_DEFAULTS, CHAIN_RECOMMENDED_BP, GROUPS, PLAN_DEFAULTS
from ui.preferences_page import PreferencesPage
from ui.transit_page import TransitPage
from ui.daily_page import DailyPage
from ui.chain_model import ChainTableModel
from ui.controls import CollapsibleSection
from ui.tokens import ERROR, STYLESHEET

APP = QApplication.instance() or QApplication([])


def full_synthetic_session():
    values = {f'weights.{field}.{group}': 30 + index for index, group in enumerate(GROUPS)
              for field in ('TimeImportance', 'MoneyImportance', 'QualityImportance', 'CarProbability')}
    values.update({
        'transit.max_lines_enabled': False, 'transit.max_lines': 2,
        'transit.group_penalty': 102400, 'transit.time_multiplier': 7,
        'transit.service_enabled': False, 'transit.service_gap_minutes': 180,
        'transit.first_buffer_minutes': 60, 'transit.search_strength': 256,
        'transit.candidate_percent': 10,
        'daily.enabled': True, 'daily.chain_mode': 'template',
        'fixes.ui_mesh_capacity': False, 'fixes.map_recovery': False,
        'fixes.stage_transit': False, 'fixes.multiplayer_sync': False,
    })
    values.update({f'daily.{key}': value for key, value in PLAN_DEFAULTS.items()})
    values.update({f'daily.{key}': value for key, value in ACTIVITY_PROBABILITY_DEFAULTS.items()})
    values['daily.second_leisure_roll'] = 1
    values['daily.evening_supplement_percent'] = 35
    values.update({f'chains.{day}.{group}.{template}': value
                   for day, groups in CHAIN_RECOMMENDED_BP.items()
                   for group, row in groups.items() for template, value in row.items()})
    return EditorSession(EditorSnapshot(FileIdentity(Path('synthetic.dll'), 'a' * 64, None),
                                        values, {'unknown': {'keep': [1]}}, 'synthetic'))


class QtSettingsPagesTests(unittest.TestCase):
    def setUp(self):
        self.session = full_synthetic_session()
        self.pages = []

    def show_page(self, cls):
        page = cls(self.session)
        self.pages.append(page)
        page.resize(700, 520)
        page.show()
        APP.processEvents()
        return page

    def tearDown(self):
        for page in self.pages:
            page.close()
            page.deleteLater()
        APP.processEvents()

    def test_all_24_preferences_read_and_edit_exact_group(self):
        page = self.show_page(PreferencesPage)
        expected = {f'weights.{field}.{group}': str(30 + index) for index, group in enumerate(GROUPS)
                    for field in ('TimeImportance', 'MoneyImportance', 'QualityImportance', 'CarProbability')}
        actual = {edit.objectName(): edit.text() for edit in page.findChildren(QLineEdit)}
        self.assertEqual(actual, expected)
        edit = page.findChild(QLineEdit, 'weights.TimeImportance.Student')
        edit.setFocus()
        edit.selectAll()
        QTest.keyClicks(edit, '47')
        self.assertEqual(self.session.current_value('weights.TimeImportance.Student'), 47)
        self.assertEqual(self.session.active_dirty_keys, frozenset({'weights.TimeImportance.Student'}))

    def test_preferences_defaults_clear_rendered_invalid_border(self):
        self.session.set_value('transit.group_penalty', 'unfinished-transit')
        page = self.show_page(PreferencesPage)
        page.setStyleSheet(STYLESHEET)
        key = 'weights.TimeImportance.Tourist'
        edit = page.editors[key]
        page.scroll.ensureWidgetVisible(edit)
        APP.processEvents()

        def rendered_border_color():
            image = edit.grab().toImage()
            return image.pixelColor(image.width() // 2, 0).name()

        normal_border = rendered_border_color()
        self.assertNotEqual(normal_border, ERROR.lower())
        edit.setFocus()
        edit.selectAll()
        QTest.keyClicks(edit, '1o')
        APP.processEvents()
        self.assertEqual(self.session.raw_value(key), '1o')
        self.assertTrue(edit.property('invalid'))
        self.assertTrue(page.error_label.isVisible())
        self.assertEqual(rendered_border_color(), ERROR.lower())

        edited = QSignalSpy(page.fieldEdited)
        page.scroll.ensureWidgetVisible(page.defaults_button)
        QTest.mouseClick(page.defaults_button, Qt.MouseButton.LeftButton)
        APP.processEvents()
        self.assertEqual(edit.text(), '7')
        self.assertEqual(self.session.raw_value(key), '7')
        self.assertFalse(edit.property('invalid'))
        self.assertFalse(page.error_label.isVisible())
        self.assertEqual(self.session.raw_value('transit.group_penalty'), 'unfinished-transit')
        self.assertEqual(edited.count(), 1)
        self.assertEqual(rendered_border_color(), normal_border,
                         'Loading valid defaults must clear the actual rendered error border')

    def test_transit_fields_and_dependency_controls(self):
        page = self.show_page(TransitPage)
        expected = {'transit.max_lines': '2', 'transit.group_penalty': '102400',
                    'transit.time_multiplier': '7', 'transit.service_gap_minutes': '180',
                    'transit.first_buffer_minutes': '60', 'transit.search_strength': '256',
                    'transit.candidate_percent': '10'}
        self.assertEqual({edit.objectName(): edit.text() for edit in page.findChildren(QLineEdit)}, expected)
        for key in ('transit.max_lines', 'transit.service_gap_minutes', 'transit.first_buffer_minutes',
                    'transit.search_strength'):
            self.assertFalse(page.findChild(QLineEdit, key).isEnabled(), key)
        service = page.findChild(QCheckBox, 'transit.service_enabled')
        service.setChecked(True)
        for key in ('transit.service_gap_minutes', 'transit.first_buffer_minutes', 'transit.search_strength'):
            self.assertTrue(page.findChild(QLineEdit, key).isEnabled(), key)
        self.assertFalse(page.findChild(QLineEdit, 'transit.max_lines').isEnabled())
        page.findChild(QCheckBox, 'transit.max_lines_enabled').setChecked(True)
        self.assertTrue(page.findChild(QLineEdit, 'transit.max_lines').isEnabled())

    def test_candidate_range_requires_both_features_and_keeps_draft(self):
        page=self.show_page(TransitPage)
        field=page.findChild(QLineEdit,'transit.candidate_percent')
        self.assertEqual(field.text(),'10')
        self.assertFalse(field.isEnabled())
        page.findChild(QCheckBox,'transit.service_enabled').setChecked(True)
        self.assertFalse(field.isEnabled())
        page.findChild(QCheckBox,'fixes.stage_transit').setChecked(True)
        self.assertTrue(field.isEnabled())
        field.setFocus();field.selectAll();QTest.keyClicks(field,'7')
        page.findChild(QCheckBox,'transit.service_enabled').setChecked(False)
        self.assertFalse(field.isEnabled())
        self.assertEqual(field.text(),'7')
        self.assertEqual(self.session.raw_value('transit.candidate_percent'),'7')
        page.findChild(QCheckBox,'transit.service_enabled').setChecked(True)
        self.assertTrue(field.isEnabled())
        self.assertEqual(field.text(),'7')

    def test_daily_groups_hidden_compatibility_and_second_roll(self):
        page = self.show_page(DailyPage)
        groups = page.findChild(QTabWidget, 'dailyGroups')
        self.assertEqual([groups.tabText(i) for i in range(groups.count())], ['时间安排', '活动生成', '活动组合'])
        self.assertIsNone(page.findChild(QLineEdit, 'daily.evening_supplement_percent'))
        self.assertIsNotNone(page.findChild(QLineEdit, 'daily.second_leisure_roll'))
        self.assertEqual(page.findChild(QLineEdit, 'daily.second_leisure_roll').text(), '1')
        self.assertEqual(self.session.snapshot.values['daily.evening_supplement_percent'], 35)
        self.assertFalse(self.session.active_dirty_keys)
        self.assertTrue(all(not widget.objectName().startswith('ruleset.') for widget in page.findChildren(QLineEdit)))

    def test_daily_modes_switch_editability_and_retain_drafts(self):
        self.session.set_daily_included(True)
        self.session.set_value('daily.weekday_work', '6')
        self.session.set_value('chains.friday.Student.0', '1.50')
        page = self.show_page(DailyPage)
        mode = page.findChild(QComboBox, 'daily.chain_mode')
        self.assertFalse(page.groups.isAncestorOf(mode))
        self.assertTrue(mode.isVisible())
        self.assertTrue(mode.isEnabled())
        generation_keys = ('daily.weekday_work', 'daily.weekend_work', 'daily.leisure_branch_1',
                           'daily.leisure_branch_2', 'daily.leisure_branch_3', 'daily.second_leisure_roll')
        self.assertFalse(page.groups.widget(1).isEnabled())
        for key in generation_keys:
            self.assertFalse(page.editors[key].isEnabled(), key)
        self.assertTrue(page.findChild(QTableView, 'chainTable').isEnabled())
        self.assertTrue(page.load_preset_button.isEnabled())
        self.assertTrue(page.chart.editable())
        mode.setCurrentIndex(mode.findData('original'))
        self.assertTrue(page.groups.widget(1).isEnabled())
        for key in generation_keys:
            self.assertTrue(page.editors[key].isEnabled(), key)
        table = page.findChild(QTableView, 'chainTable')
        self.assertTrue(table.isEnabled())
        self.assertFalse(table.model().flags(table.model().index(0, 1)) & Qt.ItemFlag.ItemIsEditable)
        self.assertFalse(page.chart.editable())
        self.assertFalse(page.load_preset_button.isEnabled())
        before = self.session.raw_values
        self.assertFalse(table.model().setData(table.model().index(0, 1), '80'))
        page.load_preset_button.click()
        self.assertEqual(self.session.raw_values, before)
        self.assertEqual(self.session.raw_value('daily.weekday_work'), '6')
        self.assertEqual(self.session.raw_value('chains.friday.Student.0'), '1.50')
        mode.setCurrentIndex(mode.findData('template'))
        self.assertEqual(self.session.raw_value('daily.weekday_work'), '6')
        self.assertEqual(self.session.raw_value('chains.friday.Student.0'), '1.50')

    def test_daily_disable_after_confirmation_holds_and_reactivates_input(self):
        self.session.set_daily_included(True)
        self.session.set_value('daily.morning_minutes', '08:00')
        page = self.show_page(DailyPage)
        # Caller resolved keep/discard/cancel; this API applies the confirmed choice.
        page.set_daily_included(False)
        self.assertEqual(self.session.held_dirty_keys, frozenset({'daily.morning_minutes'}))
        self.assertFalse(page.findChild(QLineEdit, 'daily.morning_minutes').isEnabled())
        page.set_daily_included(True)
        self.assertEqual(page.findChild(QLineEdit, 'daily.morning_minutes').text(), '08:00')
        self.assertEqual(self.session.active_dirty_keys, frozenset({'daily.morning_minutes'}))

    def test_chain_model_uses_exact_basis_points_and_preserves_24_groups(self):
        self.session.set_daily_included(True)
        model = ChainTableModel(self.session)
        model.set_group('friday', 'Student')
        self.assertEqual(model.rowCount(), 10)
        self.assertEqual(model.data(model.index(0, 1), Qt.ItemDataRole.DisplayRole), '2.00')
        self.assertTrue(model.setData(model.index(0, 1), '1.50', Qt.ItemDataRole.EditRole))
        self.assertEqual(self.session.current_value('chains.friday.Student.0'), 150)
        self.assertEqual(sum(model.row_values().values()), 10000)
        self.assertIsInstance(self.session.validate(SaveScope.ALL_CHANGES), ValidatedChanges)
        for day in ('mon_thu', 'friday', 'saturday', 'sunday'):
            for group in GROUPS:
                model.set_group(day, group)
                self.assertLessEqual(model.rowCount(), 10)
        model.set_group('friday', 'Student')
        self.assertEqual(model.data(model.index(0, 1), Qt.ItemDataRole.DisplayRole), '1.50')

    def test_schema_still_rejects_an_unbalanced_raw_chain_draft(self):
        self.session.set_daily_included(True)
        self.session.set_value('chains.friday.Student.0', '1.50')
        issues = self.session.validate(SaveScope.ALL_CHANGES)
        self.assertIsInstance(issues, tuple)
        self.assertIn('周五', issues[0].message)
        self.assertIn('学生', issues[0].message)
        self.assertIn('99.50%', issues[0].message)

    def test_chain_invalid_text_is_retained_and_no_persistent_cell_editors(self):
        self.session.set_daily_included(True)
        page = self.show_page(DailyPage)
        table = page.findChild(QTableView, 'chainTable')
        model = table.model()
        model.set_group('friday', 'Student')
        self.assertTrue(model.setData(model.index(0, 1), 'unfinished', Qt.ItemDataRole.EditRole))
        self.assertEqual(self.session.raw_value('chains.friday.Student.0'), 'unfinished')
        self.assertEqual(model.data(model.index(0, 1), Qt.ItemDataRole.DisplayRole), 'unfinished')
        self.assertEqual(len(table.findChildren(QLineEdit)), 0)

    def test_focus_issue_opens_advanced_section_and_focuses_input(self):
        self.session.set_daily_included(True)
        self.session.set_value('daily.chain_mode', 'original')
        page = self.show_page(DailyPage)
        self.assertTrue(page.focus_issue(ValidationIssue('daily.second_leisure_roll', '请输入0～10的整数。')))
        APP.processEvents()
        edit = page.findChild(QLineEdit, 'daily.second_leisure_roll')
        self.assertTrue(edit.isVisible())
        self.assertEqual(APP.focusWidget(), edit)

    def test_all_four_default_buttons_only_replace_their_profile_group(self):
        for group, page_class in (('preferences', PreferencesPage), ('transit', TransitPage),
                                  ('timing', DailyPage), ('chains', DailyPage)):
            with self.subTest(group=group):
                self.session = full_synthetic_session()
                self.session.set_daily_included(True)
                for key, raw in (('weights.TimeImportance.Student', 'unfinished-weight'),
                                 ('transit.group_penalty', 'unfinished-transit'),
                                 ('daily.morning_minutes', '07:'),
                                 ('chains.friday.Student.0', 'unfinished-chain'),
                                 ('daily.second_leisure_roll', '8')):
                    self.session.set_value(key, raw)
                before = self.session.raw_values
                snapshot = self.session.snapshot
                snapshot_values = deepcopy(snapshot.values)
                metadata = deepcopy(snapshot.metadata)
                page = self.show_page(page_class)
                if isinstance(page, DailyPage):
                    page.groups.setCurrentIndex(2 if group == 'chains' else 0)
                for section in page.findChildren(CollapsibleSection):
                    section.set_expanded(True)
                button = page._default_buttons[group]
                page.scroll.ensureWidgetVisible(button)
                APP.processEvents()
                QTest.mouseClick(button, Qt.MouseButton.LeftButton)
                for key, value in DEFAULT_GROUPS[group].items():
                    self.assertEqual(self.session.current_value(key), value, key)
                self.assertEqual({key: raw for key, raw in self.session.raw_values.items()
                                  if key not in DEFAULT_GROUPS[group]},
                                 {key: raw for key, raw in before.items()
                                  if key not in DEFAULT_GROUPS[group]})
                self.assertEqual(self.session.snapshot.identity, snapshot.identity)
                self.assertEqual(self.session.snapshot.values, snapshot_values)
                self.assertEqual(self.session.snapshot.metadata, metadata)

    def test_all_eight_time_buttons_keep_invalid_raw_until_confirmed(self):
        self.session.set_daily_included(True)
        page = self.show_page(DailyPage)
        keys = ('daily.morning_minutes', 'daily.leisure_minutes', 'daily.evening_minutes',
                'daily.morning_dispersion_minutes', 'daily.leisure_dispersion_minutes',
                'daily.evening_dispersion_minutes', 'daily.new_citizen_cutoff_minutes',
                'daily.pregen_end_minutes')
        self.assertEqual(set(page.time_buttons), set(keys))
        for section in page.findChildren(CollapsibleSection):
            section.set_expanded(True)
        for key in keys:
            with self.subTest(key=key):
                self.session.set_value(key, 'unfinished')
                page.load_session(self.session)
                before = self.session.raw_values
                snapshot_values = deepcopy(self.session.snapshot.values)
                button = page.time_buttons[key]
                page.scroll.ensureWidgetVisible(button)
                APP.processEvents()
                QTest.mouseClick(button, Qt.MouseButton.LeftButton)
                APP.processEvents()
                popup = page._time_popup
                self.assertIsNotNone(popup)
                self.assertEqual(popup.value(), snapshot_values[key])
                popup.dial.setValue(482)
                self.assertEqual(self.session.raw_values, before)
                QTest.mouseClick(popup.buttons.button(QDialogButtonBox.StandardButton.Cancel),
                                 Qt.MouseButton.LeftButton)
                self.assertEqual(page.editors[key].text(), 'unfinished')
                self.assertEqual(self.session.raw_values, before)
                QTest.mouseClick(button, Qt.MouseButton.LeftButton)
                APP.processEvents()
                popup = page._time_popup
                popup.dial.setValue(482)
                QTest.mouseClick(popup.buttons.button(QDialogButtonBox.StandardButton.Ok),
                                 Qt.MouseButton.LeftButton)
                expected = '482' if 'dispersion' in key else '08:02'
                self.assertEqual(self.session.raw_value(key), expected)
                self.assertEqual(page.editors[key].text(), expected)
                self.assertEqual({path: raw for path, raw in self.session.raw_values.items() if path != key},
                                 {path: raw for path, raw in before.items() if path != key})
                self.assertEqual(self.session.snapshot.values, snapshot_values)


if __name__ == '__main__':
    unittest.main(verbosity=2)
