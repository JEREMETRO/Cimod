"""Exercise the numerical grid diff in a committed Walking candidate DLL."""

import os
from pathlib import Path
import unittest


@unittest.skipUnless(os.environ.get('CIM2_ANCHOR_GRID_TEST_DLL'), 'set the candidate DLL containing the anchor grid')
class AnchorGridDeltaTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        import clr
        from System import Activator, Array, Int32, Int64, Object, UInt32
        from System.Reflection import Assembly, BindingFlags

        managed = os.environ.get('CIM2_MANAGED_ROOT')
        if managed:
            Assembly.LoadFile(str((Path(managed) / 'UnityEngine.dll').resolve()))
        assembly = Assembly.LoadFile(str(Path(os.environ['CIM2_ANCHOR_GRID_TEST_DLL']).resolve()))
        flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        cls.flags = flags
        cls.Activator, cls.Array, cls.Object = Activator, Array, Object
        cls.Int32, cls.Int64, cls.UInt32 = Int32, Int64, UInt32
        cls.road_type = assembly.GetType('CIM2WalkTiming+WalkAnchorGridRoad', True)
        cls.cell_type = assembly.GetType('CIM2WalkTiming+WalkAnchorGridCell', True)
        cls.snapshot_type = assembly.GetType('CIM2WalkTiming+WalkAnchorGridSnapshot', True)
        cls.diff_type = assembly.GetType('CIM2WalkTiming+WalkAnchorGridDifference', True)

    def setUp(self):
        self.world = self.Object()
        self.road_a = self.Object()
        self.road_b = self.Object()
        self.binding = self.Object()

    def args(self, values):
        return self.Array[self.Object](values)

    def make(self, owner, *values):
        return owner.GetConstructors(self.flags)[0].Invoke(self.args(values))

    def call(self, value, name, *values):
        return value.GetType().GetMethod(name, self.flags).Invoke(value, self.args(values))

    def property(self, value, name):
        return self.call(value, 'get_' + name)

    def road(self, identity, instance, words=(0, 0, 0), binding=None):
        return self.make(self.road_type, self.UInt32(identity), instance, binding, None, None,
                         self.Array[self.Int32](words))

    def snapshot(self, epoch, roads, cells=None, owner=None):
        values = self.Array.CreateInstance(self.cell_type, 128 * 128)
        empty = self.make(self.cell_type, self.Int32(102400000), self.Int32(-102400000), self.Array[self.Int32]([]))
        for index in range(values.Length):
            values.SetValue(empty, index)
        for index, (minimum, maximum, ordinals) in (cells or {}).items():
            cell = self.make(self.cell_type, self.Int32(minimum), self.Int32(maximum), self.Array[self.Int32](ordinals))
            values.SetValue(cell, index)
        ids_type = self.snapshot_type.GetConstructors(self.flags)[0].GetParameters()[4].ParameterType
        ids = self.Activator.CreateInstance(ids_type)
        raw = self.Array.CreateInstance(self.road_type, len(roads))
        for index, (identity, road) in enumerate(roads):
            ids.Add(self.UInt32(identity), self.Int32(index))
            raw.SetValue(road, index)
        return self.make(self.snapshot_type, self.world if owner is None else owner, self.Int32(epoch), values, raw, ids)

    def result(self, diff):
        values = self.args([None, None, None, None])
        ok = diff.GetType().GetMethod('TryGetChanges', self.flags).Invoke(diff, values)
        return None if not ok else tuple(tuple(int(item) for item in array) for array in values)

    def compare(self, old, current):
        diff = self.make(self.diff_type, old, current)
        self.assertIsNone(self.result(diff))
        self.assertFalse(self.call(diff, 'Advance', self.Int32(1), self.Int64(0)))
        for _ in range(200):
            if self.call(diff, 'Advance', self.Int32(256), self.Int64(9223372036854775807)):
                break
        else:
            self.fail('diff did not reach a bounded terminal state')
        return diff

    def test_order_is_native_x_major_and_duplicate_memberships_remain_significant(self):
        a, b = self.road(1, self.road_a), self.road(2, self.road_b)
        roads = [(1, a), (2, b)]
        cell = 23 * 128 + 7
        old = self.snapshot(4, roads, {cell: (0, 8, (0, 1, 0))})
        current = self.snapshot(5, roads, {cell: (0, 8, (1, 0, 0))})
        self.assertEqual(self.result(self.compare(old, current)), ((cell,), (cell,), (), ()))

    def test_changed_numeric_words_invalidate_all_cells_and_both_binding_sets(self):
        a = self.road(1, self.road_a, (4, 10, 22), self.binding)
        changed = self.road(1, self.road_a, (4, 11, 22), self.binding)
        refs = {7: (-5, 2, (0,)), 150: (3, 5, (0, 0))}
        diff = self.compare(self.snapshot(5, [(1, a)], refs), self.snapshot(7, [(1, changed)], refs))
        self.assertEqual(self.result(diff), ((7, 150), (7, 150), (1,), (1,)))
        self.assertFalse(self.property(diff, 'HasRemoval'))
        self.assertFalse(self.property(diff, 'HasInsertion'))

    def test_bound_owner_or_effective_y_change_is_detected_for_an_inert_road(self):
        other_binding = self.Object()
        a = self.road(1, self.road_a, (), self.binding)
        rebound = self.road(1, self.road_a, (), other_binding)
        old = self.snapshot(7, [(1, a)], {11: (20, 23, (0,))})
        current = self.snapshot(8, [(1, rebound)], {11: (20, 23, (0,)), 12: (0, 1, ())})
        self.assertEqual(self.result(self.compare(old, current)), ((11, 12), (11, 12), (1,), (1,)))

    def test_persistent_id_reuse_does_not_prove_unchanged_lifetime(self):
        a = self.road(1, self.road_a)
        replaced = self.road(1, self.road_b)
        cell = {5: (-1, 21, (0,))}
        diff = self.compare(self.snapshot(10, [(1, a)], cell), self.snapshot(11, [(1, replaced)], cell))
        self.assertTrue(self.property(diff, 'HasRemoval'))
        self.assertTrue(self.property(diff, 'HasInsertion'))
        self.assertEqual(self.result(diff), ((5,), (5,), (1,), (1,)))

    def test_junction_reconnection_includes_the_removed_and_added_footprints(self):
        removed = self.road(41, self.road_a)
        added = self.road(42, self.road_b)
        old = self.snapshot(72, [(41, removed)], {120: (1, 20, (0,)), 122: (1, 20, (0,))})
        current = self.snapshot(73, [(42, added)], {122: (1, 20, (0,)), 124: (1, 20, (0,))})
        diff = self.compare(old, current)
        self.assertTrue(self.property(diff, 'HasRemoval'))
        self.assertTrue(self.property(diff, 'HasInsertion'))
        self.assertEqual(self.result(diff), ((120, 122, 124), (120, 122, 124), (41,), (42,)))

    def test_removal_and_cross_world_unknown(self):
        a = self.road(1, self.road_a)
        old = self.snapshot(7, [(1, a)], {6: (1, 1, (0,))})
        diff = self.compare(old, self.snapshot(8, []))
        self.assertTrue(self.property(diff, 'HasRemoval'))
        self.assertFalse(self.property(diff, 'HasInsertion'))
        self.assertEqual(self.result(diff), ((6,), (6,), (1,), ()))
        unknown = self.make(self.diff_type, old, self.snapshot(8, [], owner=self.Object()))
        self.assertTrue(self.call(unknown, 'Advance', self.Int32(1), self.Int64(0)))
        self.assertIsNone(self.result(unknown))
        self.assertEqual(str(self.property(unknown, 'Failure')), 'IncompatibleSnapshots')


if __name__ == '__main__':
    unittest.main()
