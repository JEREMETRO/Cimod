"""Integer redistribution and real window-system gestures; no game files."""
import os
from pathlib import Path
ROOT = Path(__file__).resolve().parents[1]
os.environ['TEMP'] = str(ROOT / 'jobs/ui-probe/temp')
os.environ['TMP'] = os.environ['TEMP']
os.environ['PYTHONDONTWRITEBYTECODE'] = '1'
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
import random
import unittest

from PySide6.QtCore import QPoint, Qt
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication
from ui.chain_chart import ChainDistributionChart, redistribute

APP = QApplication.instance() or QApplication(['chain-chart-check'])


class RedistributionTests(unittest.TestCase):
    def test_increase_removes_equal_shares_and_redistributes_after_zero(self):
        self.assertEqual(redistribute({'a': 1000, 'b': 100, 'c': 3900, 'd': 5000}, 'a', 4000),
                         {'a': 4000, 'b': 0, 'c': 2450, 'd': 3550})

    def test_decrease_adds_equally_with_stable_integer_remainder(self):
        self.assertEqual(redistribute({'a': 6000, 'b': 1000, 'c': 1000, 'd': 2000}, 'a', 5995),
                         {'a': 5995, 'b': 1002, 'c': 1002, 'd': 2001})
        self.assertEqual(redistribute({'a': 0, 'b': 3334, 'c': 3333, 'd': 3333}, 'a', 5),
                         {'a': 5, 'b': 3332, 'c': 3331, 'd': 3332})

    def test_clamps_target_to_zero_and_one_hundred_percent(self):
        original = {'a': 4000, 'b': 100, 'c': 5900}
        self.assertEqual(redistribute(original, 'a', 10001), {'a': 10000, 'b': 0, 'c': 0})
        self.assertEqual(redistribute(original, 'a', -1), {'a': 0, 'b': 2100, 'c': 7900})
        self.assertEqual(original, {'a': 4000, 'b': 100, 'c': 5900})

    def test_restricted_templates_stay_zero_and_cannot_be_selected(self):
        row = {'0': 2000, '31': 8000, '2331': 0, '242331': 0}
        allowed = ('0', '31')
        self.assertEqual(redistribute(row, '0', 7000, allowed),
                         {'0': 7000, '31': 3000, '2331': 0, '242331': 0})
        with self.assertRaises(ValueError):
            redistribute(row, '2331', 100, allowed)
        with self.assertRaises(ValueError):
            redistribute({'0': 9999, '2331': 1}, '0', 2000, ('0',))

    def test_invalid_rows_rejected_and_only_allowed_item_cannot_change(self):
        for row in ({}, {'a': 9999}, {'a': True, 'b': 9999}, {'a': -1, 'b': 10001}):
            with self.subTest(row=row), self.assertRaises(ValueError):
                redistribute(row, 'a', 1000)
        self.assertEqual(redistribute({'a': 10000, 'b': 0}, 'a', 0, ('a',)),
                         {'a': 10000, 'b': 0})
        with self.assertRaises(ValueError):
            redistribute({'a': 10000}, 'a', 1.5)

    def test_seeded_rows_preserve_integer_total_and_determinism(self):
        generator = random.Random(812)
        for _ in range(300):
            cuts = sorted([0, 10000] + [generator.randrange(10001) for _ in range(8)])
            row = {str(i): right - left for i, (left, right) in enumerate(zip(cuts, cuts[1:]))}
            key, target = generator.choice(tuple(row)), generator.randrange(10001)
            result = redistribute(row, key, target)
            self.assertEqual(result[key], target)
            self.assertEqual(sum(result.values()), 10000)
            self.assertTrue(all(type(value) is int and 0 <= value <= 10000 for value in result.values()))
            self.assertEqual(result, redistribute(row, key, target))


class ChartGestureTests(unittest.TestCase):
    def setUp(self):
        self.chart = ChainDistributionChart()
        self.chart.resize(600, 132)
        self.chart.set_distribution(['a', 'b', 'c'], ['A', 'B', 'C'], [4000, 1000, 5000])
        self.chart.show()
        self.chart.activateWindow()
        APP.processEvents()
        self.edits, self.previews = [], []
        self.chart.distributionEdited.connect(self.edits.append)
        self.chart.distributionPreviewed.connect(self.previews.append)

    def tearDown(self):
        self.chart.close()
        self.chart.deleteLater()
        APP.processEvents()

    def point(self, fraction, rail=True):
        rect = self.chart.slider_rect() if rail else self.chart.bar_rect()
        return QPoint(round(rect.left() + rect.width() * fraction), round(rect.center().y()))

    def press(self, point):
        QTest.mousePress(self.chart.windowHandle(), Qt.MouseButton.LeftButton, pos=point)
        APP.processEvents()

    def move(self, point):
        QTest.mouseMove(self.chart.windowHandle(), point)
        APP.processEvents()

    def release(self, point):
        QTest.mouseRelease(self.chart.windowHandle(), Qt.MouseButton.LeftButton, pos=point)
        APP.processEvents()

    def test_mouse_drag_previews_without_committing_then_emits_once_on_release(self):
        self.press(self.point(.4))
        self.move(self.point(.6))
        self.move(self.point(.8))
        self.assertEqual(self.edits, [])
        self.assertTrue(self.previews)
        self.assertAlmostEqual(self.chart.distribution()['a'], 8000, delta=20)
        self.assertEqual(self.chart.distribution()['b'], 0)
        self.release(self.point(.8))
        self.assertEqual(len(self.edits), 1)
        self.assertEqual(sum(self.edits[0].values()), 10000)

    def test_escape_cancels_entire_gesture_and_release_does_not_commit(self):
        self.press(self.point(.4))
        self.move(self.point(.7))
        QTest.keyClick(self.chart, Qt.Key.Key_Escape)
        self.release(self.point(.7))
        self.assertEqual(self.chart.distribution(), {'a': 4000, 'b': 1000, 'c': 5000})
        self.assertEqual(self.edits, [])
        self.assertEqual(self.previews[-1], {'a': 4000, 'b': 1000, 'c': 5000})

    def test_zero_share_can_be_selected_and_dragged(self):
        self.chart.set_distribution(['a', 'b', 'c'], ['A', 'B', 'C'], [0, 5000, 5000])
        self.chart.select_key('a')
        self.press(self.point(0))
        self.move(self.point(.2))
        self.release(self.point(.2))
        self.assertEqual(len(self.edits), 1)
        self.assertAlmostEqual(self.edits[0]['a'], 2000, delta=20)

    def test_dragging_segment_selects_it_and_adjusts_by_pointer_delta(self):
        self.press(self.point(.45, rail=False))
        self.move(self.point(.55, rail=False))
        self.release(self.point(.55, rail=False))
        self.assertEqual(self.chart.selected_key(), 'b')
        self.assertEqual(len(self.edits), 1)
        self.assertAlmostEqual(self.edits[0]['b'], 2000, delta=20)

    def test_readonly_and_invalid_distribution_cannot_start_drag(self):
        for values, editable in (([4000, 1000, 5000], False), ([4000, 1000, 4000], True)):
            self.chart.set_distribution(['a', 'b', 'c'], ['A', 'B', 'C'], values, editable=editable)
            self.press(self.point(.4))
            self.move(self.point(.7))
            self.release(self.point(.7))
            self.assertEqual(self.edits, [])

    def test_refresh_during_drag_cancels_old_gesture_and_uses_new_values(self):
        self.press(self.point(.4))
        self.move(self.point(.7))
        self.chart.set_distribution(['a', 'b', 'c'], ['A', 'B', 'C'], [3000, 3000, 4000])
        self.release(self.point(.7))
        self.assertEqual(self.chart.distribution(), {'a': 3000, 'b': 3000, 'c': 4000})
        self.assertEqual(self.edits, [])

    def test_click_without_change_is_not_a_draft_commit(self):
        point = self.point(.2, rail=False)
        self.press(point)
        self.release(point)
        self.assertEqual(self.edits, [])

    def test_outside_release_clamps_and_finishes_once(self):
        self.press(self.point(.4))
        outside = QPoint(self.chart.width() + 50, self.point(.4).y())
        self.move(outside)
        self.release(outside)
        self.assertEqual(self.edits, [{'a': 10000, 'b': 0, 'c': 0}])
        self.release(outside)
        self.assertEqual(len(self.edits), 1)

    def test_hiding_or_disabling_discards_preview(self):
        for action in (self.chart.hide, lambda: self.chart.setEnabled(False)):
            self.chart.show()
            self.chart.setEnabled(True)
            APP.processEvents()
            self.press(self.point(.4))
            self.move(self.point(.7))
            action()
            APP.processEvents()
            self.assertEqual(self.chart.distribution(), {'a': 4000, 'b': 1000, 'c': 5000})
            self.assertEqual(self.edits, [])
            self.release(self.point(.7))

    def test_selecting_another_key_cancels_uncommitted_preview(self):
        self.press(self.point(.4))
        self.move(self.point(.7))
        self.chart.select_key('c')
        self.release(self.point(.7))
        self.assertEqual(self.chart.selected_key(), 'c')
        self.assertEqual(self.chart.distribution(), {'a': 4000, 'b': 1000, 'c': 5000})
        self.assertEqual(self.edits, [])

    def test_keyboard_uses_same_integer_redistribution_and_boundaries(self):
        self.chart.setFocus()
        QTest.keyClick(self.chart, Qt.Key.Key_Right, Qt.KeyboardModifier.ControlModifier)
        self.assertEqual(self.edits[-1], {'a': 4001, 'b': 999, 'c': 5000})
        QTest.keyClick(self.chart, Qt.Key.Key_End)
        self.assertEqual(self.edits[-1], {'a': 10000, 'b': 0, 'c': 0})
        QTest.keyClick(self.chart, Qt.Key.Key_Home)
        self.assertEqual(self.edits[-1], {'a': 0, 'b': 5000, 'c': 5000})

    def test_selected_zero_restricted_templates_never_receive_share(self):
        self.chart.set_distribution(['a', 'b', '2331', '242331'], ['A', 'B', 'C', 'D'],
                                    [4000, 6000, 0, 0], allowed=['a', 'b'])
        self.chart.select_key('2331')
        self.assertEqual(self.chart.selected_key(), 'a')
        self.press(self.point(.4))
        self.move(self.point(.8))
        self.release(self.point(.8))
        self.assertEqual(self.edits[0]['2331'], 0)
        self.assertEqual(self.edits[0]['242331'], 0)

    def test_return_to_original_segment_share_does_not_commit_rounding_noise(self):
        start = self.point(.2, rail=False)
        self.press(start)
        self.move(self.point(.4, rail=False))
        self.move(start)
        self.release(start)
        self.assertEqual(self.chart.distribution(), {'a': 4000, 'b': 1000, 'c': 5000})
        self.assertEqual(self.edits, [])


if __name__ == '__main__':
    unittest.main(verbosity=2)
