"""At the TTL boundary, exercise the real AccessStore acquire/commit sequence."""
import os
import unittest

import clr
from System import Activator, Array, Boolean, DateTime, Environment, Int32, Object, UInt32, UInt64
from System.Reflection import BindingFlags
from System.Runtime.Serialization import FormatterServices
import test_loading_walk_native as fixtures


@unittest.skipUnless(os.environ.get('CIM2_REV8_SIMULATION_DLL'), 'set a candidate with strategy B and TTL')
class AccessExpiryTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        Environment.SetEnvironmentVariable('CIM2_WALK_ACCESS_UPDATE', 'TTL')
        Environment.SetEnvironmentVariable('CIM2_WALK_FORCE_FULL', None)
        fixtures.LoadingWalkNativeTests.setUpClass.__func__(cls)

    make = fixtures.LoadingWalkNativeTests.make
    invoke = fixtures.LoadingWalkNativeTests.invoke

    def test_two_real_acquires_wait_on_one_expired_ticket(self):
        get = self.assembly.GetType
        walk = get('CIM2WalkTiming')
        flags = self.instance | BindingFlags.Static
        prepare, store_type, end_type, endpoint_type, key_type, world_type = (
            get(name) for name in ('CIM2WalkTiming+Preparation', 'CIM2WalkTiming+AccessStore',
                                   'CIM2WalkTiming+NativeLayerWalkDriver+End', 'CIM2WalkTiming+EndpointKey',
                                   'CIM2WalkTiming+AccessKey', 'GameState'))
        state = FormatterServices.GetUninitializedObject(world_type)
        p = self.make(prepare)
        for field, value in (('State', state), ('Status', Int32(1)),
                             ('Epoch', Int32(walk.GetMethod('Epoch', flags).Invoke(None, None)))):
            prepare.GetField(field, flags).SetValue(p, value)
        walk.GetField('current', flags).SetValue(None, p)
        store = self.make(store_type, p)
        origin, stop = self.make(end_type), self.make(end_type)
        end_type.GetField('OffsetA').SetValue(origin, Int32(14))
        key = Activator.CreateInstance(key_type)
        for name, value in (('From', self.make(endpoint_type, origin)),
                            ('To', self.make(endpoint_type, stop)), ('Seed', UInt64(1337))):
            key_type.GetField(name).SetValue(key, value)

        def clock(ticks):
            world_type.GetField('m_simulationTime', flags).SetValue(state, DateTime(ticks))

        def acquire():
            return self.invoke(store, 'Acquire', key, origin, stop, UInt64(1337), Boolean(False))

        def finish(value, status, length):
            typ = value.GetType()
            typ.GetField('Status').SetValue(value, Int32(status))
            typ.GetField('Length').SetValue(value, UInt32(length))
            typ.GetField('Ticket').SetValue(value, None)
            self.invoke(store, 'Complete', value, Boolean(True))

        ttl, initial = 6_000_000_000, 10
        clock(initial)
        finish(acquire(), 4, 0)
        clock(initial+ttl-1)
        fresh = acquire()
        self.assertEqual(fresh.GetType().GetField('Status').GetValue(fresh), 4)
        clock(initial+ttl)
        first, second = acquire(), acquire()
        self.assertTrue(Object.ReferenceEquals(first, second))
        self.assertEqual(first.GetType().GetField('Status').GetValue(first), 0)
        self.assertIsNotNone(first.GetType().GetField('Ticket').GetValue(first))
        clock(initial+ttl+2)
        finish(first, 1, 188)
        result = acquire()
        self.assertEqual(result.GetType().GetField('Length').GetValue(result), 188)
        counts = walk.GetMethod('GetBuildingAccessUpdateDiagnostics', flags).Invoke(None, None)
        self.assertEqual([counts[i] for i in (6, 9, 10, 11, 12)], [1, 2, 1, 2, 1])


if __name__ == '__main__':
    unittest.main()
