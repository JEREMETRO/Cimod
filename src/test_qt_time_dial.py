"""Real ring input and popup draft boundaries; no file or game operations."""
import math
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
import unittest

from PySide6.QtCore import QPoint, Qt
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication, QDialogButtonBox, QPushButton, QWidget

from ui.time_dial import TimeDial, TimeDialPopup

APP = QApplication.instance() or QApplication([])


class TimeDialTests(unittest.TestCase):
    def setUp(self):
        self.widgets = []

    def tearDown(self):
        for widget in reversed(self.widgets):
            widget.close()
            widget.deleteLater()
        APP.processEvents()

    def show(self, widget):
        self.widgets.append(widget)
        widget.show()
        APP.processEvents()
        return widget

    def point(self, dial, value, count, ring):
        # Independent polar positions in Qt logical pixels, matching visible tracks.
        radius = min(dial.width(), dial.height()) / 2
        radius *= .74 if ring == 'hour' else .51
        angle = value * math.tau / count - math.pi / 2
        return QPoint(round(dial.width() / 2 + radius * math.cos(angle)),
                      round(dial.height() / 2 + radius * math.sin(angle)))

    def drag(self, dial, values, count, ring):
        start = self.point(dial, values[0], count, ring)
        # Window-system delivery verifies both hit testing and actual drag routing.
        window = dial.window()
        handle = window.windowHandle()
        QTest.mousePress(handle, Qt.MouseButton.LeftButton, pos=dial.mapTo(window, start))
        for value in values[1:]:
            position = dial.mapTo(window, self.point(dial, value, count, ring))
            QTest.mouseMove(handle, position, 5)
        QTest.mouseRelease(handle, Qt.MouseButton.LeftButton, pos=position)
        APP.processEvents()

    def test_hour_ring_drag_preserves_minute_and_uses_all_24_hours(self):
        dial = self.show(TimeDial(450))
        self.drag(dial, (7, 12, 18, 23), 24, 'hour')
        self.assertEqual(dial.value(), 1410)
        self.assertEqual(dial.timeText(), '23:30')

    def test_minute_ring_drag_has_single_minute_precision(self):
        dial = self.show(TimeDial(450))
        self.drag(dial, (30, 45, 59), 60, 'minute')
        self.assertEqual(dial.value(), 479)
        self.assertEqual(dial.timeText(), '07:59')

    def test_drag_keeps_original_ring_when_pointer_crosses_other_ring(self):
        dial = self.show(TimeDial(450))
        QTest.mousePress(dial, Qt.MouseButton.LeftButton,
                         pos=self.point(dial, 7, 24, 'hour'))
        destination = self.point(dial, 12, 24, 'minute')
        QTest.mouseMove(dial, destination, 5)
        QTest.mouseRelease(dial, Qt.MouseButton.LeftButton, pos=destination)
        self.assertEqual(dial.value(), 750)

    def test_duration_ring_edits_clamp_to_schema_limits(self):
        dial = self.show(TimeDial(105, minimum=1, maximum=1000))
        self.drag(dial, (1, 18, 23), 24, 'hour')
        self.assertEqual(dial.value(), 1000)
        self.assertEqual(dial.timeText(), '16:40')
        dial.setValue(1)
        self.drag(dial, (1, 0), 60, 'minute')
        self.assertEqual(dial.value(), 1)

    def test_keyboard_selects_components_and_clamps_without_wrapping(self):
        dial = self.show(TimeDial(450))
        dial.setFocus()
        QTest.keyClick(dial, Qt.Key.Key_Up)
        self.assertEqual(dial.value(), 510)
        QTest.keyClick(dial, Qt.Key.Key_Right)
        QTest.keyClick(dial, Qt.Key.Key_Down)
        self.assertEqual(dial.value(), 509)
        QTest.keyClick(dial, Qt.Key.Key_End)
        QTest.keyClick(dial, Qt.Key.Key_Up)
        self.assertEqual(dial.value(), 1439)
        QTest.keyClick(dial, Qt.Key.Key_Home)
        QTest.keyClick(dial, Qt.Key.Key_Down)
        self.assertEqual(dial.value(), 0)

    def test_popup_accept_emits_final_draft_once_with_enter(self):
        popup = self.show(TimeDialPopup(450))
        accepted = []
        popup.valueAccepted.connect(accepted.append)
        QTest.keyClick(popup.dial, Qt.Key.Key_Up)
        self.assertEqual(accepted, [])
        QTest.keyClick(popup.dial, Qt.Key.Key_Return)
        self.assertEqual(accepted, [510])
        self.assertFalse(popup.isVisible())

    def test_popup_cancel_and_escape_do_not_emit_edited_value(self):
        for cancel_key in (False, True):
            popup = self.show(TimeDialPopup(450))
            accepted = []
            popup.valueAccepted.connect(accepted.append)
            popup.dial.setValue(750)
            if cancel_key:
                QTest.keyClick(popup.dial, Qt.Key.Key_Escape)
            else:
                QTest.mouseClick(popup.buttons.button(QDialogButtonBox.StandardButton.Cancel),
                                 Qt.MouseButton.LeftButton)
            self.assertEqual(accepted, [])
            self.assertFalse(popup.isVisible())

    def test_popup_ok_button_emits_only_when_explicitly_confirmed(self):
        popup = self.show(TimeDialPopup(450, minimum=1, maximum=1000))
        accepted = []
        popup.valueAccepted.connect(accepted.append)
        popup.dial.setValue(1000)
        self.assertEqual(accepted, [])
        QTest.mouseClick(popup.buttons.button(QDialogButtonBox.StandardButton.Ok),
                         Qt.MouseButton.LeftButton)
        self.assertEqual(accepted, [1000])

    def test_popup_outside_click_discards_draft(self):
        parent = self.show(QWidget())
        parent.setGeometry(0, 0, 700, 650)
        anchor = QPushButton(parent)
        anchor.setGeometry(20, 20, 80, 30)
        anchor.show()
        popup = TimeDialPopup(450, parent=parent)
        self.widgets.append(popup)
        accepted = []
        popup.valueAccepted.connect(accepted.append)
        popup.open_at(anchor)
        APP.processEvents()
        popup.dial.setValue(750)
        QTest.mouseClick(parent.windowHandle(), Qt.MouseButton.LeftButton, pos=QPoint(650, 600))
        APP.processEvents()
        self.assertFalse(popup.isVisible())
        self.assertEqual(accepted, [])

    def test_reopened_popup_can_commit_a_new_draft(self):
        popup = self.show(TimeDialPopup(450))
        accepted = []
        popup.valueAccepted.connect(accepted.append)
        QTest.keyClick(popup.dial, Qt.Key.Key_Return)
        popup.dial.setValue(750)
        popup.show()
        APP.processEvents()
        QTest.keyClick(popup.dial, Qt.Key.Key_Return)
        self.assertEqual(accepted, [450, 750])

    def test_popup_anchor_stays_inside_available_screen(self):
        parent = self.show(QWidget())
        screen = APP.primaryScreen().availableGeometry()
        parent.setGeometry(screen.right() - 80, screen.bottom() - 60, 80, 60)
        anchor = QPushButton(parent)
        anchor.setGeometry(20, 20, 60, 30)
        anchor.show()
        popup = TimeDialPopup(0, parent=parent)
        self.widgets.append(popup)
        popup.open_at(anchor)
        APP.processEvents()
        self.assertTrue(screen.contains(popup.frameGeometry()))
        self.assertTrue(popup.dial.hasFocus())


if __name__ == '__main__':
    unittest.main()
