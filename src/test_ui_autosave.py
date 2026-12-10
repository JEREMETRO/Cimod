"""Autosave drafts and real repair widgets; file transactions run separately."""
import os
from pathlib import Path
import unittest
from unittest.mock import patch
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from PySide6.QtCore import QPoint, Qt
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication, QPushButton
from application.editor_session import EditorSession
from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope, ValidatedChanges, parse_value
from ui.repairs_page import RepairsPage

APP = QApplication.instance() or QApplication([])
DEFAULTS = dict(quicksave_enabled=False, interval_minutes=10, daily_enabled=False,
                city_name='', daily_directory='', auto_city=True)

def session():
    return EditorSession(EditorSnapshot(FileIdentity(Path('synthetic.dll'), 'a'*64, None),
        dict({'fixes.ui_mesh_capacity': False, 'fixes.map_recovery': False, 'fixes.multiplayer_sync': False,
              'transit.group_penalty': 102400},
             **{'autosave.' + k: v for k, v in DEFAULTS.items()}), {}, 'synthetic'))

class AutosaveDraftTests(unittest.TestCase):
    def test_switches_and_parameters_save_without_daily_plan_inclusion(self):
        draft = session()
        draft.set_value('autosave.auto_city', False)
        for key, raw in [('quicksave_enabled', True), ('interval_minutes', '23'),
                         ('daily_enabled', True), ('city_name', '秋山市'),
                         ('daily_directory', r'D:\中文 存档')]:
            draft.set_value('autosave.' + key, raw)
        changes = draft.validate(SaveScope.ALL_CHANGES)
        self.assertIsInstance(changes, ValidatedChanges)
        self.assertEqual(len(changes.dirty_keys), 6)
        self.assertFalse(changes.include_daily_plan)
        self.assertEqual(changes.values['autosave.interval_minutes'], 23)
        self.assertFalse(draft.validate(SaveScope.MAP_FIX).dirty_keys)

    def test_invalid_names_paths_and_bounds_cannot_reach_save(self):
        for key, bad in [('city_name', 'CON'), ('city_name', 'bad/name'),
                         ('city_name', '\n秋山市'), ('daily_directory', 'relative'),
                         ('daily_directory', r'C:\bad?'), ('interval_minutes', '0'),
                         ('interval_minutes', '1441')]:
            draft = session()
            with self.subTest(key=key, bad=bad):
                switch = 'quicksave_enabled' if key == 'interval_minutes' else 'daily_enabled'
                draft.set_value('autosave.' + switch, True)
                if key == 'city_name':
                    draft.set_value('autosave.auto_city', False)
                draft.set_value('autosave.' + key, bad)
                result = draft.validate(SaveScope.ALL_CHANGES)
                self.assertIsInstance(result, tuple)
                self.assertEqual(result[0].key, 'autosave.' + key)
                self.assertEqual(draft.raw_value('autosave.' + key), bad)
        self.assertEqual(parse_value('autosave.city_name', ''), '')
        self.assertEqual(parse_value('autosave.daily_directory', ''), '')

    def test_disabling_installed_daily_holds_invalid_parameter_until_reenabled(self):
        from copy import deepcopy
        snapshot = session().snapshot
        snapshot.values['autosave.daily_enabled'] = True
        snapshot.values['autosave.auto_city'] = False
        snapshot.values['autosave.city_name'] = '秋山市'
        draft = EditorSession(snapshot)
        draft.set_value('autosave.city_name', 'bad/name')
        draft.set_value('autosave.daily_enabled', False)
        changes = draft.validate(SaveScope.ALL_CHANGES)
        self.assertIsInstance(changes, ValidatedChanges)
        self.assertEqual(changes.dirty_keys, frozenset({'autosave.daily_enabled'}))
        self.assertEqual(draft.held_dirty_keys, frozenset({'autosave.city_name'}))
        values = deepcopy(snapshot.values)
        values['autosave.daily_enabled'] = False
        draft.accept_saved(EditorSnapshot(snapshot.identity, values, {}, 'synthetic'), SaveScope.ALL_CHANGES)
        self.assertEqual(draft.raw_value('autosave.city_name'), 'bad/name')
        self.assertFalse(draft.active_dirty_keys)
        draft.set_value('autosave.daily_enabled', True)
        self.assertIsInstance(draft.validate(SaveScope.ALL_CHANGES), tuple)

    def test_auto_mode_clears_saved_override_and_keeps_manual_draft(self):
        snapshot = session().snapshot
        snapshot.values.update({'autosave.daily_enabled': True, 'autosave.auto_city': False,
                                'autosave.city_name': '手动城市'})
        draft = EditorSession(snapshot)
        draft.set_value('autosave.city_name', '新的手动城市')
        draft.set_value('autosave.auto_city', True)
        changes = draft.validate(SaveScope.ALL_CHANGES)
        self.assertIsInstance(changes, ValidatedChanges)
        self.assertEqual(changes.dirty_keys, frozenset({'autosave.auto_city'}))
        self.assertIn('autosave.city_name', draft.held_dirty_keys)
        snapshot.values.update({'autosave.auto_city': True, 'autosave.city_name': ''})
        draft.accept_saved(snapshot, SaveScope.ALL_CHANGES)
        self.assertEqual(draft.raw_value('autosave.city_name'), '新的手动城市')
        draft.set_value('autosave.auto_city', False)
        self.assertEqual(draft.validate(SaveScope.ALL_CHANGES).values['autosave.city_name'], '新的手动城市')

    def test_manual_mode_needs_a_city_name_when_daily_enabled(self):
        draft = session()
        draft.set_value('autosave.daily_enabled', True)
        draft.set_value('autosave.auto_city', False)
        issues = draft.validate(SaveScope.ALL_CHANGES)
        self.assertIsInstance(issues, tuple)
        self.assertEqual(issues[0].key, 'autosave.city_name')

    def test_known_legacy_runtime_can_be_saved_without_changing_parameters(self):
        from ui.window import ModifierWindow
        snapshot = session().snapshot
        snapshot.values['autosave.requires_upgrade'] = True
        draft = EditorSession(snapshot)
        self.assertFalse(draft.active_dirty_keys)
        changes = draft.validate(SaveScope.ALL_CHANGES)
        self.assertEqual(changes.dirty_keys, frozenset({'autosave.daily_enabled'}))
        self.assertFalse(changes.values['autosave.daily_enabled'])
        self.assertFalse(draft.validate(SaveScope.MAP_FIX).dirty_keys)
        window = ModifierWindow(None)
        try:
            window.set_session(draft)
            self.assertTrue(window.save_button.isEnabled())
        finally:
            window.set_session(None)
            window.close()

class AutosaveWidgetTests(unittest.TestCase):
    def setUp(self):
        from application.autosave_context import AutosaveContext
        self.context = AutosaveContext(directory='C:/真实档案/Saves', city_name='秋山市')
        self.context_patch = patch('ui.repairs_page.read_autosave_context', return_value=self.context)
        self.context_patch.start()
        self.addCleanup(self.context_patch.stop)
        self.draft = session()
        self.page = RepairsPage(self.draft)
        self.page.resize(680, 760)
        self.page.show()
        APP.processEvents()
        self.addCleanup(self.page.close)

    def test_initial_profile_defaults_are_displayed_without_persisting_overrides(self):
        self.assertEqual(self.page.editors['autosave.city_name'].text(), '秋山市')
        self.assertEqual(self.page.editors['autosave.daily_directory'].text(), 'C:/真实档案/Saves')
        self.assertEqual(self.page.editors['autosave.daily_directory'].placeholderText(), '')
        self.assertFalse(self.draft.active_dirty_keys)
        for key in DEFAULTS:
            self.assertEqual(self.page.editors['autosave.' + key].toolTip(), '')
        self.assertEqual(self.page.editors['autosave.quicksave_enabled'].text(), '定时快速保存')
        self.assertEqual(self.page.editors['autosave.daily_enabled'].text(), '每日存档')
        self.assertTrue(self.page.editors['autosave.auto_city'].isChecked())
        self.assertFalse(any('保存' in b.text() for b in self.page.findChildren(QPushButton)))

    def test_switches_enable_only_own_fields_and_raw_input_survives_reload(self):
        quick = self.page.editors['autosave.quicksave_enabled']
        daily = self.page.editors['autosave.daily_enabled']
        self.assertFalse(self.page.editors['autosave.interval_minutes'].isEnabled())
        self.assertFalse(self.page.editors['autosave.city_name'].isEnabled())
        quick.setChecked(True)
        self.assertTrue(self.page.editors['autosave.interval_minutes'].isEnabled())
        self.assertFalse(daily.isChecked())
        daily.setChecked(True)
        auto = self.page.editors['autosave.auto_city']
        self.assertTrue(auto.isEnabled())
        self.assertFalse(self.page.editors['autosave.city_name'].isEnabled())
        auto.setChecked(False)
        name = self.page.editors['autosave.city_name']
        self.assertTrue(name.isEnabled())
        name.setFocus()
        name.selectAll()
        QTest.keyClicks(name, 'Custom')
        self.page.load_session(self.draft)
        self.assertEqual(name.text(), 'Custom')
        name.clear()
        name.textEdited.emit('')
        self.page.load_session(self.draft)
        self.assertEqual(name.text(), '')
        daily.setChecked(False)
        self.assertFalse(name.isEnabled())
        self.assertTrue(quick.isChecked())
        self.assertEqual(self.draft.raw_value('autosave.city_name'), '')

    def test_auto_manual_switch_restores_typed_text_across_reload(self):
        self.page.editors['autosave.daily_enabled'].setChecked(True)
        auto = self.page.editors['autosave.auto_city']
        name = self.page.editors['autosave.city_name']
        auto.setChecked(False)
        self.assertEqual(name.text(), '秋山市')
        name.selectAll()
        QTest.keyClicks(name, 'ManualCity')
        auto.setChecked(True)
        self.assertEqual(name.text(), '秋山市')
        self.assertFalse(name.isEnabled())
        self.page.load_session(self.draft)
        self.assertTrue(auto.isChecked())
        auto.setChecked(False)
        self.assertEqual(name.text(), 'ManualCity')
        self.assertTrue(name.isEnabled())

    def test_new_file_session_refreshes_real_profile_preview(self):
        from application.autosave_context import AutosaveContext
        new_context = AutosaveContext(directory='D:/另一个档案/Saves', city_name='望春市')
        with patch('ui.repairs_page.read_autosave_context', return_value=new_context):
            self.page.load_session(session())
        self.assertEqual(self.page.editors['autosave.city_name'].text(), '望春市')
        self.assertEqual(self.page.editors['autosave.daily_directory'].text(), 'D:/另一个档案/Saves')
        manual = session().snapshot
        manual.values.update({'autosave.auto_city': False, 'autosave.city_name': '手动城市'})
        with patch('ui.repairs_page.read_autosave_context', return_value=new_context):
            self.page.load_session(EditorSession(manual))
        self.assertEqual(self.page.editors['autosave.city_name'].text(), '手动城市')

    def test_folder_browse_and_lock_preserve_draft(self):
        self.page.editors['autosave.daily_enabled'].setChecked(True)
        browse = self.page.findChild(QPushButton, 'browse_autosave_directory')
        self.assertTrue(browse.isEnabled())
        with patch('ui.repairs_page.QFileDialog.getExistingDirectory', return_value='D:/用户选择'):
            QTest.mouseClick(browse, Qt.MouseButton.LeftButton)
        self.assertEqual(self.draft.raw_value('autosave.daily_directory'), 'D:/用户选择')
        self.page.set_editing_locked(True)
        self.assertFalse(browse.isEnabled())
        self.assertTrue(self.page.editors['autosave.city_name'].isReadOnly())
        self.page.set_editing_locked(False)
        self.assertTrue(browse.isEnabled())
        with patch('ui.repairs_page.QFileDialog.getExistingDirectory', return_value=''):
            QTest.mouseClick(browse, Qt.MouseButton.LeftButton)
        self.assertEqual(self.draft.raw_value('autosave.daily_directory'), 'D:/用户选择')

if __name__ == '__main__':
    unittest.main()
