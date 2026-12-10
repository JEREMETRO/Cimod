"""High-DPI adaptation exposes one shared boolean draft and no scale input."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from pathlib import Path
import unittest
from PySide6.QtWidgets import QApplication, QCheckBox, QComboBox, QLineEdit, QLabel
from application.editor_session import EditorSession
from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope, FIELDS, parse_value
from ui.repairs_page import RepairsPage
from ui import copy

APP = QApplication.instance() or QApplication([])


class HiDpiUiTests(unittest.TestCase):
    def session(self, enabled=False):
        return EditorSession(EditorSnapshot(FileIdentity(Path('synthetic.dll'), 'a' * 64, None),
            {'hidpi.enabled': enabled, 'fixes.map_recovery': False},
            {'hidpi': {'future': {'keep': 1}}}, 'synthetic'))

    def test_single_checkbox_edits_draft_and_saves_only_in_all_changes(self):
        session = self.session()
        page = RepairsPage(session)
        self.addCleanup(page.deleteLater)
        self.addCleanup(page.close)
        checkbox = page.findChild(QCheckBox, 'hidpi.enabled')
        self.assertEqual(checkbox.text(), '高分屏适配')
        self.assertEqual(checkbox.accessibleName(), checkbox.text())
        self.assertTrue(checkbox.isEnabled())
        self.assertFalse(checkbox.isChecked())
        self.assertEqual(checkbox.toolTip(), '')
        self.assertEqual(checkbox.parentWidget().findChildren(QLabel), [])
        self.assertEqual(checkbox.parentWidget().findChildren(QLineEdit), [])
        self.assertEqual(checkbox.parentWidget().findChildren(QComboBox), [])
        checkbox.setChecked(True)
        changes = session.validate(SaveScope.ALL_CHANGES)
        self.assertEqual(changes.dirty_keys, frozenset({'hidpi.enabled'}))
        self.assertIs(changes.values['hidpi.enabled'], True)
        self.assertFalse(session.snapshot.values['hidpi.enabled'])
        for scope in SaveScope:
            if scope != SaveScope.ALL_CHANGES:
                self.assertFalse(session.validate(scope).dirty_keys)
        self.assertEqual(session.snapshot.metadata['hidpi'], {'future': {'keep': 1}})

    def test_unknown_actual_state_cannot_be_changed(self):
        session = self.session(None)
        page = RepairsPage(session)
        self.addCleanup(page.deleteLater)
        self.addCleanup(page.close)
        checkbox = page.editors['hidpi.enabled']
        self.assertFalse(checkbox.isEnabled())
        self.assertEqual(checkbox.toolTip(), copy.UNKNOWN_FIX)
        session.set_value('hidpi.enabled', True)
        self.assertEqual(session.validate(SaveScope.ALL_CHANGES)[0].key, 'hidpi.enabled')

    def test_first_preview_upgrade_enables_unified_save_without_toggle(self):
        from ui.window import ModifierWindow
        snapshot=self.session(True).snapshot
        snapshot.values['hidpi.requires_upgrade']=True
        window=ModifierWindow(None)
        try:
            window.session=EditorSession(snapshot)
            window._identity_valid=True
            window.path_label.set_path(str(snapshot.identity.path))
            window.refresh_state()
            self.assertTrue(window.save_button.isEnabled())
        finally:
            window.session=None
            window.close()
            window.deleteLater()

    def test_field_is_strict_boolean_and_no_public_scale_setting_exists(self):
        self.assertEqual({key for key in FIELDS if key.startswith('hidpi.')}, {'hidpi.enabled'})
        for value in (None, 'true', '1', 1, 0, 175):
            with self.subTest(value=value), self.assertRaises(ValueError):
                parse_value('hidpi.enabled', value)
        self.assertIs(parse_value('hidpi.enabled', True), True)
        self.assertIs(parse_value('hidpi.enabled', False), False)


if __name__ == '__main__':
    unittest.main(verbosity=2)
