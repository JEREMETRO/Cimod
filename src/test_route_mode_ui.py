"""An independent child of route optimization, tested through real Qt checkbox input."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from pathlib import Path
import unittest

from PySide6.QtCore import QPoint, Qt
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication, QCheckBox

from application.editor_session import EditorSession
from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope, ValidatedChanges
from ui.transit_page import TransitPage

APP = QApplication.instance() or QApplication([])
PARENT = 'fixes.stage_transit'
CHILD = 'transit.actual_walk'


class RouteModeUiTests(unittest.TestCase):
    def test_child_and_transit_hours_are_independent(self):
        identity = FileIdentity(Path('Assembly-CSharp.dll'), 'a' * 64, None)
        values = {PARENT:False, CHILD:False, 'transit.service_enabled':False,
                  'transit.max_lines_enabled':False, 'fixes.bus_timetable':True,
                  'simulation.enabled':False, 'simulation.x64_enabled':False}
        session = EditorSession(EditorSnapshot(identity, values, {}, 'fixture'))
        page = TransitPage(session)
        try:
            page.resize(720, 580)
            page.show()
            APP.processEvents()
            parent = page.findChild(QCheckBox, PARENT)
            child = page.findChild(QCheckBox, CHILD)
            self.assertIsNotNone(child)
            self.assertEqual(child.accessibleName(), '使用实际步行距离')
            self.assertFalse(child.isEnabled())
            self.assertFalse(child.isChecked())
            self.assertGreater(child.mapTo(page, child.rect().topLeft()).x(),
                               parent.mapTo(page, parent.rect().topLeft()).x())
            self.assertGreater(child.mapTo(page, child.rect().topLeft()).y(),
                               parent.mapTo(page, parent.rect().bottomLeft()).y())
            def click(check):
                QTest.mouseClick(check, Qt.MouseButton.LeftButton, pos=QPoint(8, check.height() // 2))
                APP.processEvents()
            click(parent)
            self.assertTrue(child.isEnabled())
            click(child)
            self.assertTrue(child.isChecked())
            self.assertFalse(session.snapshot.values[CHILD])
            change = session.validate(SaveScope.STAGE_FIX)
            self.assertIsInstance(change, ValidatedChanges)
            self.assertEqual(change.dirty_keys, {PARENT, CHILD})
            self.assertFalse(change.values['transit.service_enabled'])
            click(parent)
            self.assertFalse(child.isEnabled())
            self.assertIn(CHILD, session.held_dirty_keys)
            self.assertFalse(session.validate(SaveScope.ALL_CHANGES).dirty_keys)
            click(parent)
            self.assertTrue(child.isChecked())
            service = page.findChild(QCheckBox, 'transit.service_enabled')
            click(service)
            self.assertTrue(child.isChecked())
            click(child)
            self.assertFalse(child.isChecked())
        finally:
            page.close()
            page.deleteLater()
            APP.processEvents()


if __name__ == '__main__':
    unittest.main()
