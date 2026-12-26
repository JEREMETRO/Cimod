"""Exercise numeric spatial postings once the standalone source is included in a test DLL."""

import os
from pathlib import Path
import unittest


@unittest.skipUnless(os.environ.get('CIM2_ANCHOR_SPATIAL_TEST_DLL'), 'set the test DLL containing the spatial index')
class AnchorSpatialIndexTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        import clr
        from System import Activator, Array, Boolean, Convert, Enum, Int32, Int64, Object, UInt32
        from System.Reflection import Assembly, BindingFlags
        cls.Activator, cls.Array, cls.Boolean, cls.Enum = Activator, Array, Boolean, Enum
        cls.Int32, cls.Int64, cls.Object, cls.UInt32 = Int32, Int64, Object, UInt32
        cls.Convert = Convert
        cls.flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        managed = os.environ.get('CIM2_MANAGED_ROOT')
        if managed:
            Assembly.LoadFile(str((Path(managed) / 'UnityEngine.dll').resolve()))
        dll = Path(os.environ['CIM2_ANCHOR_SPATIAL_TEST_DLL']).resolve()
        cls.owner = Assembly.LoadFile(str(dll)).GetType('CIM2WalkTiming+WalkAnchorSpatialIndex', True)
        cls.key_type = cls.owner.GetNestedType('QueryKey', BindingFlags.NonPublic)
        cls.kind = cls.owner.GetNestedType('QueryKind', BindingFlags.NonPublic)

    def create(self, limit=8*1024*1024):
        ctor = self.owner.GetConstructors(self.flags)[0]
        return ctor.Invoke(self.Array[self.Object]([self.Int64(limit)]))

    def call(self, index, name, *args):
        return self.owner.GetMethod(name, self.flags).Invoke(index, self.Array[self.Object](args))

    def key(self, identity, kind):
        key = self.Activator.CreateInstance(self.key_type)
        self.key_type.GetField('Subject', self.flags).SetValue(key, self.UInt32(identity))
        self.key_type.GetField('Kind', self.flags).SetValue(key, self.Enum.ToObject(self.kind, self.Int32(kind)))
        return key

    def add(self, index, identity, bounds, road=0, kind=0):
        key = self.key(identity, kind)
        return self.call(index, 'Add', key, self.Boolean(bounds is not None),
                         *(self.Int32(v) for v in (bounds or (0, 0, 0, 0))), self.UInt32(road))

    def collect(self, index, old=(), new=(), old_roads=(), new_roads=()):
        method = self.owner.GetMethod('CopyAffected', self.flags)
        output = self.Activator.CreateInstance(method.GetParameters()[4].ParameterType)
        ok = self.call(index, 'CopyAffected',
                       self.Array[self.Int32](old), self.Array[self.Int32](new),
                       self.Array[self.UInt32](old_roads), self.Array[self.UInt32](new_roads), output)
        return ok, {(int(item.Subject), int(self.Convert.ToInt32(item.Kind))) for item in output}

    def test_native_padding_and_inclusive_cells_with_no_road_anchor(self):
        index = self.create()
        self.assertTrue(self.add(index, 1, (2048, 2048, 2048, 2048)))
        self.assertTrue(self.add(index, 2, (2047, 2047, 2047, 2047)))
        self.assertTrue(self.add(index, 3, (-4194304, -4194304, -4194304, -4194304)))
        self.assertTrue(self.add(index, 4, (-4300000, -4290000, -4300000, -4290000)))
        self.assertTrue(self.call(index, 'Seal'))
        self.assertEqual(self.collect(index, old=[63*128+63]), (True, {(2,0)}))
        self.assertEqual(self.collect(index, old=[64*128+64]), (True, {(1,0),(2,0)}))
        self.assertEqual(self.collect(index, old=[0]), (True, {(3,0)}))

    def test_old_new_and_bound_road_postings_deduplicate_by_query(self):
        index = self.create()
        self.assertTrue(self.add(index, 10, (0,0,0,0), road=51, kind=1))
        self.assertTrue(self.add(index, 10, (0,0,0,0), road=51, kind=1))
        self.assertTrue(self.add(index, 10, None, road=52, kind=2))
        self.assertTrue(self.add(index, 11, (100000,100000,100000,100000)))
        self.assertTrue(self.call(index, 'Seal'))
        self.assertEqual(self.collect(index, old=[63*128+63], new=[64*128+64,65*128+65],
                                      old_roads=[51], new_roads=[52]), (True, {(10,1),(10,2),(11,0)}))

    def test_retained_copy_excludes_dirty_subjects_and_preserves_bindings(self):
        import clr
        from System import Type
        from System.Reflection.Emit import DynamicMethod, OpCodes
        signature = self.owner.GetMethod('CopyRetained', self.flags).GetParameters()
        callback_type = signature[2].ParameterType
        def active(value):
            method = DynamicMethod('ContinueCopy',clr.GetClrType(self.Boolean),self.Array[Type]([]))
            il = method.GetILGenerator()
            il.Emit(OpCodes.Ldc_I4_1 if value else OpCodes.Ldc_I4_0)
            il.Emit(OpCodes.Ret)
            return method.CreateDelegate(callback_type)

        index = self.create()
        self.assertTrue(self.add(index, 1, (0,0,0,0)))
        self.assertTrue(self.add(index, 2, (0,0,0,0)))
        self.assertTrue(self.add(index, 21, None, road=77, kind=1))
        self.assertTrue(self.add(index, 22, None, road=77, kind=2))
        self.assertTrue(self.call(index, 'Seal'))
        buildings = self.Activator.CreateInstance(signature[0].ParameterType)
        stations = self.Activator.CreateInstance(signature[1].ParameterType)
        from System import Byte
        buildings.Add(self.UInt32(1),Byte(0))
        stations.Add(self.UInt32(21),Byte(0))
        self.assertIsNone(self.call(index,'CopyRetained',buildings,stations,active(False)))
        clone = self.call(index,'CopyRetained',buildings,stations,active(True))
        self.assertIsNotNone(clone)
        self.assertEqual(self.collect(clone,old_roads=[77]),(False,set()))
        self.assertTrue(self.add(clone,1,None,road=91))
        self.assertTrue(self.call(clone,'Seal'))
        self.assertEqual(self.collect(clone,old=[64*128+64],new_roads=[77,91]),(True,{(1,0),(2,0),(22,2)}))
        self.assertEqual(self.collect(index,old_roads=[77]),(True,{(21,1),(22,2)}))

    def test_first_bad_query_diagnostics_are_preserved(self):
        index = self.create()
        self.assertTrue(self.add(index, 5, (0,0,0,0)))
        self.assertFalse(self.add(index, 9, (2147483647,2147483647,0,0),kind=2))
        self.assertFalse(self.add(index, 13, None,kind=1))
        self.assertEqual(int(self.call(index,'get_FailureSubject')),9)
        self.assertEqual(self.Convert.ToInt32(self.call(index,'get_FailureKind')),2)
        self.assertEqual(self.Convert.ToInt32(self.call(index,'get_Detail')),2)
        self.assertEqual(int(self.call(index,'get_QueryCount')),1)

    def test_current_station_binding_checks_both_road_and_query_branch(self):
        index = self.create()
        self.assertTrue(self.add(index, 10, (0,0,0,0), road=51, kind=1))
        self.assertTrue(self.add(index, 10, None, road=52, kind=2))
        self.assertTrue(self.call(index, 'Seal'))
        for kind, spatial, road, expected in ((1,True,51,True),(2,False,52,True),(1,False,51,False),
                                               (1,True,99,False),(2,False,0,False),(2,True,52,False)):
            actual = self.call(index, 'MatchesBinding', self.key(10, kind), self.Boolean(spatial), self.UInt32(road))
            self.assertEqual(actual, expected)
        self.assertEqual(self.collect(index, new_roads=[51]), (True, {(10,1)}))

    def test_cell_id_is_x_major_and_distinct_from_its_transpose(self):
        index = self.create()
        self.assertTrue(self.add(index, 15, (100000,100000,0,0)))
        self.assertTrue(self.call(index, 'Seal'))
        self.assertEqual(self.collect(index, old=[65*128+64]), (True, {(15,0)}))
        self.assertEqual(self.collect(index, old=[64*128+65]), (True, set()))

    def test_invalid_conflicting_and_partial_inputs_require_full_validation(self):
        index = self.create()
        self.assertTrue(self.add(index, 1, None, road=1))
        self.assertFalse(self.add(index, 1, None, road=2))
        self.assertFalse(self.call(index, 'Seal'))
        self.assertEqual(self.collect(index, old_roads=[1]), (False, set()))

        index = self.create()
        self.assertTrue(self.add(index, 1, (0,0,0,0)))
        self.assertTrue(self.call(index, 'Seal'))
        self.assertEqual(self.collect(index, old=[64*128+64],new=[16384]), (False, set()))

        index = self.create()
        self.assertFalse(self.add(index, 1, (2147483647,2147483647,0,0)))
        self.assertFalse(self.call(index, 'Seal'))

        index = self.create(1)
        self.assertFalse(self.add(index, 1, None, road=1))
        self.assertFalse(self.call(index, 'Seal'))

if __name__ == '__main__':
    unittest.main()
