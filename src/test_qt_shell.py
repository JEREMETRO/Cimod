"""Acceptance for the real responsive shell, independent of file transactions."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from pathlib import Path
import unittest

from PySide6.QtCore import QPoint, Qt
from PySide6.QtWidgets import QComboBox, QListWidget, QPushButton, QStackedWidget
from PySide6.QtTest import QTest
from application.editor_session import EditorSession
from application.settings_schema import EditorSnapshot, FileIdentity
from ui.app import application_arguments, create_application
from ui.window import ModifierWindow

APP = None


class AppArgumentTests(unittest.TestCase):
    def test_windows_default_gdi_is_process_scoped_and_argv_unchanged(self):
        argv = ['modifier', '--diagnostic']
        environment = {'KEEP': 'unchanged'}
        self.assertEqual(application_arguments(argv, 'win32', environment),
                         ['modifier', '--diagnostic', '-platform', 'windows:fontengine=gdi'])
        self.assertEqual(argv, ['modifier', '--diagnostic'])
        self.assertEqual(environment, {'KEEP': 'unchanged'})

    def test_explicit_platform_and_non_windows_choices_are_retained(self):
        for argv in (['modifier', '-platform', 'offscreen'],
                     ['modifier', '-platform=windows:fontengine=freetype']):
            with self.subTest(argv=argv):
                self.assertEqual(application_arguments(argv, 'win32', {}), argv)
        self.assertEqual(application_arguments(['modifier'], 'win32', {'QT_QPA_PLATFORM': 'offscreen'}), ['modifier'])
        self.assertEqual(application_arguments(['modifier'], 'linux', {}), ['modifier'])

    def test_empty_argv_gets_a_valid_program_name(self):
        self.assertEqual(application_arguments([], 'win32', {}),
                         ['Cimod', '-platform', 'windows:fontengine=gdi'])


class QtShellTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        global APP
        APP = create_application([])

    def setUp(self):
        # No operations are performed; the production controller supplies a worker.
        self.window = ModifierWindow(None)
        self.window.resize(1100, 760)
        self.window.show()
        APP.processEvents()

    def tearDown(self):
        self.window.close()
        self.window.deleteLater()
        APP.processEvents()

    def test_all_navigation_entries_and_disabled_initial_writes(self):
        navigation = self.window.findChild(QListWidget, 'pageNavigation')
        self.assertEqual([navigation.item(i).text() for i in range(navigation.count())],
                         ['出行偏好', '公交出行', '日常活动', '游戏修复'])
        self.assertEqual(self.window.findChild(QPushButton, 'saveAllButton').text(), '保存全部更改')
        self.assertFalse(self.window.findChild(QPushButton, 'saveAllButton').isEnabled())
        self.assertFalse(self.window.findChild(QPushButton, 'restoreButton').isEnabled())

    def test_pages_are_created_only_when_activated(self):
        stack = self.window.findChild(QStackedWidget, 'pageStack')
        self.assertEqual(stack.count(), 1)
        self.window.activate_page('daily')
        self.assertEqual(stack.count(), 2)
        self.window.activate_page('preferences')
        self.assertEqual(stack.count(), 2)
        self.window.activate_page('daily')
        self.assertEqual(stack.count(), 2)
        self.window.activate_page('transit')
        self.window.activate_page('repairs')
        self.assertEqual(stack.count(), 4)

    def test_compact_navigation_and_main_actions_fit_640_by_480(self):
        self.window.resize(640, 480)
        APP.processEvents()
        self.assertEqual((self.window.width(), self.window.height()), (640, 480))
        self.assertFalse(self.window.findChild(QListWidget, 'pageNavigation').isVisible())
        self.assertTrue(self.window.findChild(QComboBox, 'compactNavigation').isVisible())
        for name in ('selectFileButton', 'saveAllButton', 'restoreButton'):
            button = self.window.findChild(QPushButton, name)
            self.assertTrue(button.isVisible(), name)
            origin = button.mapTo(self.window, QPoint(0, 0))
            self.assertTrue(self.window.rect().contains(origin), name)
            self.assertTrue(self.window.rect().contains(origin + QPoint(button.width() - 1, button.height() - 1)), name)

    def test_long_file_path_is_copied_in_full_and_does_not_expand_window(self):
        path = Path('D:/') / ('中文 长目录/' * 30) / 'Assembly-CSharp.dll'
        snapshot = EditorSnapshot(FileIdentity(path, 'a' * 64, None), {}, {}, 'synthetic')
        self.window.set_session(EditorSession(snapshot))
        self.window.resize(640, 480)
        APP.processEvents()
        button = self.window.findChild(QPushButton, 'copyPathButton')
        self.assertTrue(button.isEnabled())
        QTest.mouseClick(button, Qt.MouseButton.LeftButton)
        self.assertEqual(APP.clipboard().text(), str(path))
        self.assertEqual(self.window.width(), 640)

    def test_loaded_dirty_session_enables_save_without_file_io(self):
        snapshot = EditorSnapshot(FileIdentity(Path('synthetic.dll'), 'b' * 64, None),
                                  {'transit.group_penalty': 102400}, {}, 'synthetic')
        session = EditorSession(snapshot)
        session.set_value('transit.group_penalty', '204800')
        self.window.set_session(session)
        self.assertTrue(self.window.findChild(QPushButton, 'saveAllButton').isEnabled())
        events = []
        self.window.saveScopeRequested.connect(events.append)
        QTest.mouseClick(self.window.findChild(QPushButton, 'saveAllButton'), Qt.MouseButton.LeftButton)
        self.assertEqual(events, ['all_changes'])

    def test_keyboard_navigation_changes_page_without_resetting_draft(self):
        snapshot = EditorSnapshot(FileIdentity(Path('synthetic.dll'), 'b' * 64, None),
                                  {'transit.group_penalty': 102400}, {}, 'synthetic')
        session = EditorSession(snapshot)
        session.set_value('transit.group_penalty', 'unfinished')
        self.window.set_session(session)
        navigation = self.window.findChild(QListWidget, 'pageNavigation')
        navigation.setFocus()
        QTest.keyClick(navigation, Qt.Key.Key_Down)
        APP.processEvents()
        self.assertEqual(navigation.currentRow(), 1)
        self.assertEqual(session.raw_value('transit.group_penalty'), 'unfinished')


if __name__ == '__main__':
    unittest.main(verbosity=2)
