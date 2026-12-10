"""Open only the real game diagnostics directory; preserve every editor draft."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from PySide6.QtWidgets import QApplication, QPushButton
from app_paths import JOBS_ROOT
from test_qt_repair_flows import synthetic_session

APP = QApplication.instance() or QApplication([])


class GameDiagnosticsTests(unittest.TestCase):
    def setUp(self):
        base = JOBS_ROOT / 'test_workspace' / 'game_diagnostics'
        base.mkdir(parents=True, exist_ok=True)
        self.temp = tempfile.TemporaryDirectory(dir=base)
        self.addCleanup(self.temp.cleanup)
        self.local_low = Path(self.temp.name) / '中文 Local Low'
        self.directory = self.local_low / 'Colossal Order/Cities in Motion 2/SyncDiagnostics'

    def test_missing_profile_is_read_only_and_has_no_directory(self):
        from application.game_diagnostics import read_diagnostics_directory
        with patch('application.game_diagnostics._local_low_directory', return_value=self.local_low):
            self.assertIsNone(read_diagnostics_directory())
        self.assertFalse(self.local_low.exists())

    def test_native_directory_is_used_even_without_a_loaded_dll(self):
        from application.game_diagnostics import read_diagnostics_directory
        self.directory.mkdir(parents=True)
        with patch('application.game_diagnostics._local_low_directory', return_value=self.local_low):
            self.assertEqual(read_diagnostics_directory(), self.directory)
        with patch('application.game_diagnostics._local_low_directory', return_value=None):
            self.assertIsNone(read_diagnostics_directory())

    def test_file_at_expected_directory_is_not_opened(self):
        from application.game_diagnostics import read_diagnostics_directory
        self.directory.parent.mkdir(parents=True)
        self.directory.write_text('fixture')
        with patch('application.game_diagnostics._local_low_directory', return_value=self.local_low):
            self.assertIsNone(read_diagnostics_directory())

    def test_button_opens_file_url_and_preserves_drafts(self):
        from ui.repairs_page import RepairsPage
        self.directory.mkdir(parents=True)
        session = synthetic_session()
        session.set_value('transit.group_penalty', 'not yet valid')
        session.set_value('fixes.multiplayer_sync', True)
        before = session.raw_values
        with patch('ui.repairs_page.read_diagnostics_directory', return_value=self.directory):
            page = RepairsPage(session)
            button = page.findChild(QPushButton, 'open_sync_diagnostics')
            self.assertIsNotNone(button)
            self.assertEqual(button.text(), '打开诊断日志文件夹')
            self.assertTrue(button.isEnabled())
            with patch('ui.repairs_page.QDesktopServices.openUrl', return_value=True) as opened:
                button.click()
            self.assertEqual(opened.call_count, 1)
            self.assertTrue(opened.call_args.args[0].isLocalFile())
            self.assertEqual(Path(opened.call_args.args[0].toLocalFile()), self.directory)
            self.assertEqual(session.raw_values, before)
            page.close()
            page.deleteLater()
            APP.processEvents()

    def test_navigation_refreshes_new_directory_and_click_rechecks_deletion(self):
        from ui.repairs_page import RepairsPage
        with patch('ui.repairs_page.read_diagnostics_directory', return_value=None) as directory:
            page = RepairsPage(None)
            button = page.findChild(QPushButton, 'open_sync_diagnostics')
            self.assertIsNotNone(button)
            self.assertFalse(button.isEnabled())
            self.assertEqual(button.toolTip(), '尚未生成诊断日志。')
            page.show()
            APP.processEvents()
            page.hide()
            self.directory.mkdir(parents=True)
            directory.return_value = self.directory
            page.show()
            APP.processEvents()
            self.assertTrue(button.isEnabled())
            self.assertEqual(button.toolTip(), '')
            directory.return_value = None
            with patch('ui.repairs_page.QDesktopServices.openUrl') as opened:
                button.click()
            opened.assert_not_called()
            self.assertFalse(button.isEnabled())
            page.close()
            page.deleteLater()
            APP.processEvents()

    def test_installed_legacy_repairs_offer_save_all_without_changing_checkboxes(self):
        from ui.window import ModifierWindow
        for repair in ('map_recovery', 'multiplayer_sync'):
            session = synthetic_session()
            source = session.snapshot
            source.values['fixes.' + repair] = True
            source.values['fixes.' + repair + '_requires_upgrade'] = True
            session = type(session)(source)
            window = ModifierWindow(None)
            try:
                window.set_session(session)
                self.assertTrue(window.save_button.isEnabled())
                window.activate_page('repairs')
                self.assertTrue(window._pages['repairs'].editors['fixes.' + repair].isChecked())
                self.assertEqual(session.raw_values, {})
            finally:
                window.set_session(None)
                window.close()
                window.deleteLater()
                APP.processEvents()


if __name__ == '__main__':
    unittest.main(verbosity=2)
