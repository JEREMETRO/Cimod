"""Defaults provenance and the real global-save path on isolated DLL copies."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from pathlib import Path
import shutil
import tempfile
import unittest
from PySide6.QtCore import Qt
from PySide6.QtTest import QTest
from application.default_profile import DEFAULT_GROUPS, SOURCE_DLL_SHA256, SOURCE_SIDECAR_SHA256
from application.editor_service import EditorService
from qt_test_support import RealEditorWindow

ROOT = Path(__file__).resolve().parents[1]


class RedesignFileTests(unittest.TestCase):
    def test_defaults_match_registered_modified_dll_and_sidecar(self):
        snapshot = EditorService(ROOT / 'jobs/ui-probe/unused-default-backups').inspect(
            ROOT / 'data/fixtures/GameRuntimeSource.dll')
        self.assertEqual(snapshot.identity.dll_sha256, SOURCE_DLL_SHA256)
        self.assertEqual(snapshot.identity.sidecar_sha256, SOURCE_SIDECAR_SHA256)
        for values in DEFAULT_GROUPS.values():
            for key, value in values.items():
                self.assertEqual(snapshot.values[key], value, key)

    def test_global_save_from_widgets_writes_defaults_and_all_repairs(self):
        root = ROOT / 'jobs/ui-probe/temp'
        root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='ui-redesign-file-', dir=root) as folder:
            target = Path(folder) / '游戏参数.dll'
            shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', target)
            host = RealEditorWindow(Path(folder) / 'backups')
            try:
                host.window.request_file(target)
                host.wait(lambda: host.window.session is not None and not host.window._busy)
                window = host.window
                session = window.session
                baseline = session.snapshot
                window._pages['preferences'].defaults_button.click()
                window.activate_page('transit')
                transit = window._pages['transit']
                transit.advanced.set_expanded(True)
                transit.defaults_button.click()
                transit.editors['transit.service_enabled'].setChecked(True)
                transit.editors['fixes.stage_transit'].setChecked(True)
                window.activate_page('daily')
                daily = window._pages['daily']
                daily.set_daily_included(True)
                daily.editors['daily.chain_mode'].setCurrentIndex(
                    daily.editors['daily.chain_mode'].findData('template'))
                daily.timing_defaults_button.click()
                daily.load_preset_button.click()
                window.activate_page('repairs')
                repairs = window._pages['repairs']
                for key in ('fixes.ui_mesh_capacity', 'fixes.map_recovery',
                            'autosave.quicksave_enabled', 'autosave.daily_enabled'):
                    repairs.editors[key].setChecked(True)
                repairs.editors['autosave.auto_city'].setChecked(False)
                autosave_inputs = {'autosave.interval_minutes': '12',
                                   'autosave.city_name': '测试市',
                                   'autosave.daily_directory': str(Path(folder))}
                for key, value in autosave_inputs.items():
                    repairs.editors[key].setText(value)
                    repairs.editors[key].textEdited.emit(value)
                self.assertEqual(session.snapshot.identity, baseline.identity)
                self.assertFalse(host.errors)
                QTest.mouseClick(window.save_button, Qt.MouseButton.LeftButton)
                host.wait(lambda: not window._busy and not session.active_dirty_keys, timeout=150)
                self.assertFalse(host.errors, host.errors)
                actual = EditorService(Path(folder) / 'backups').inspect(target)
                for values in DEFAULT_GROUPS.values():
                    for key, value in values.items():
                        self.assertEqual(actual.values[key], value, key)
                self.assertTrue(actual.values['transit.service_enabled'])
                for key in ('fixes.stage_transit', 'fixes.ui_mesh_capacity', 'fixes.map_recovery'):
                    self.assertTrue(actual.values[key], key)
                self.assertEqual(actual.values['daily.chain_mode'], 'template')
                self.assertTrue(actual.values['autosave.quicksave_enabled'])
                self.assertTrue(actual.values['autosave.daily_enabled'])
                self.assertFalse(actual.values['autosave.auto_city'])
                self.assertEqual(actual.values['autosave.interval_minutes'], 12)
                self.assertEqual(actual.values['autosave.city_name'], '测试市')
                self.assertEqual(Path(actual.values['autosave.daily_directory']), Path(folder))
                self.assertNotEqual(actual.identity.dll_sha256, baseline.identity.dll_sha256)
            finally:
                host.close()


if __name__ == '__main__':
    unittest.main(verbosity=2)
