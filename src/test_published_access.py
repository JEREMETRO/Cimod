"""Exercise the published ingress/egress decoder without a live Unity world."""
import os
from pathlib import Path
import unittest

import clr
from System import Array, Boolean, Int32, Object, UInt32
from System.Reflection import Assembly, BindingFlags


@unittest.skipUnless(os.environ.get('CIM2_REV9_SIMULATION_DLL'), 'requires a tracked candidate')
class PublishedAccess(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        Assembly.LoadFile(str((Path(os.environ['CIM2_MANAGED_ROOT'])/'UnityEngine.dll').resolve()))
        a = Assembly.LoadFile(str(Path(os.environ['CIM2_REV9_SIMULATION_DLL']).resolve()))
        cls.flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance
        cls.assembly = a
        cls.walk = a.GetType('CIM2WalkTiming')
        cls.reader = cls.walk.GetMethod('PublishedAccessMeasurement', cls.flags)

    def test_empty_native_boarding_slots_are_not_pending_access(self):
        from System import Int64
        from System.Runtime.Serialization import FormatterServices
        request_type = self.walk.GetNestedType('AccessRequest', self.flags)
        binding = self.walk.GetNestedType('AccessBinding', self.flags)
        empty = FormatterServices.GetUninitializedObject(binding)
        for field in ('Starts', 'Ends'):
            array = binding.GetField(field, self.flags)
            array.SetValue(empty, Array.CreateInstance(array.FieldType.GetElementType(), 2))
        request = request_type.GetConstructors(self.flags)[0].Invoke(Array[Object]([None, None, empty, Int64(0)]))
        for start, field in [(True, 'Starts'), (False, 'Ends')]:
            self.assertTrue(request_type.GetMethod('ReadDirection', self.flags).Invoke(
                request, Array[Object]([None, Boolean(start), Int32(1)])))
            self.assertEqual(0, request_type.GetField(field, self.flags).GetValue(request).Count)

    def test_only_verified_final_slot_is_skippable(self):
        from System.Runtime.Serialization import FormatterServices

        def blank(name):
            return FormatterServices.GetUninitializedObject(self.assembly.GetType(name))

        def put(target, name, value):
            target.GetType().GetField(name, self.flags).SetValue(target, value)

        state, manager, line = (blank(n) for n in ('GameState', 'TransportManager', 'LineData'))
        put(state, 'm_transportManager', manager)
        put(manager, 'm_firstLine', line)
        stops = Array.CreateInstance(self.assembly.GetType('LineData+Stop'), 2)
        segments = []
        for i in range(2):
            node, stop = blank('TransportPathSegment'), blank('LineData+Stop')
            put(node, 'm_line', line)
            put(node, 'm_stopIndex', Int32(i))
            put(stop, 'm_segment', node)
            put(stop, 'm_stop', blank('StopData'))
            segments.append(node)
            stops.SetValue(stop, i)
        put(line, 'm_stops', stops)
        kind = self.walk.GetNestedType('WalkTopologyPreparation', self.flags)
        ctor, = [m for m in kind.GetConstructors(self.flags) if len(m.GetParameters()) == 2]
        lookup = kind.GetMethod('TryAccessStop', self.flags)

        def expect(node, start, valid, slot=None):
            args = Array[Object]([node, Boolean(start), None])
            self.assertEqual(valid, lookup.Invoke(table, args))
            if slot is None:
                self.assertIsNone(args[2])
            else:
                self.assertTrue(Object.ReferenceEquals(args[2], stops.GetValue(slot).m_stop))

        for number in (1, 0):
            put(segments[1], 'm_stopIndex', Int32(number))
            table = ctor.Invoke(Array[Object]([state, Int32(0)]))
            for i in range(2):
                kind.GetMethod('Next', self.flags).Invoke(table, None)
            expect(segments[0], True, True, 0)
            expect(segments[0], False, True, 1)
            expect(segments[1], True, number == 1)
            expect(blank('TransportPathSegment'), True, False)

    def read(self, boarding, doubled, door=12):
        self.assertIsNotNone(self.reader, 'missing published walking decoder')
        m = self.reader.Invoke(None, Array[Object]([Boolean(boarding), Int32(door), UInt32(doubled)]))
        if m is None:
            return None
        return tuple(int(m.GetType().GetField(n, self.flags).GetValue(m)) for n in ('Status','Reason','Length'))

    def test_complete_distances_preserve_native_integer_units_and_zero(self):
        for start in (True, False):
            for n in (0, 1, 102400, 1073741823):
                self.assertEqual(self.read(start, 2*n), (1, 0, n))

    def test_failure_or_unpublished_distance_defers_without_declaring_no_route(self):
        for start in (True, False):
            for bad in (0xfffffffe,0xfffffffd,3,0x80000000):
                self.assertIsNone(self.read(start,bad))

    def test_missing_source_and_no_path_never_create_a_boarding_stop(self):
        self.assertEqual(self.read(True,0,-1), (9,1,0))
        self.assertEqual(self.read(True,0xffffffff), (4,0,0))

    def test_native_last_leg_completion_stays_distinct_from_zero_walk(self):
        self.assertEqual(self.read(False,0,-1), (7,1,0))
        self.assertEqual(self.read(False,0xffffffff), (7,2,0))
        self.assertEqual(self.read(False,0), (1,0,0))
