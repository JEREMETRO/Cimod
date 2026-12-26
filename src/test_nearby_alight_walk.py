"""Exercise Stage v2 against the same directional walk graph used for trip planning."""
import os
import unittest

from test_local_walk_transfer import LocalTransferFixture
from System import Array, Int32, Int64, Object, UInt32


@unittest.skipUnless(os.environ.get('CIM2_NEARBY_WALK_DLL'), 'set CIM2_NEARBY_WALK_DLL to a frozen candidate')
class NearbyAlightWalkTests(LocalTransferFixture, unittest.TestCase):
    dll_variable = 'CIM2_NEARBY_WALK_DLL'

    def invoke(self, name, *args):
        values = Array[Object](args)
        return self.helper.GetMethod(name, self.static).Invoke(None, values), values

    def setUp(self):
        super().setUp()
        graph, self.generation, _, self.a, _, self.b, self.arc = self.station_graph()
        self.prep = self.put(self.blank('CIM2WalkTiming+Preparation'),
                             State=self.world, Epoch=Int32(71), Status=Int32(1),
                             StationView=self.generation, StationRows=self.read(graph, 'Index'),
                             PlanningTopology=graph)
        for name, value in [('current', self.prep), ('roadEpoch', Int32(71)),
                            ('pendingRoadChanges', Int32(0))]:
            field = self.helper.GetField(name, self.static)
            original = field.GetValue(None)
            self.addCleanup(field.SetValue, None, original if name == 'current' else Int32(original))
            field.SetValue(None, value)
        self.handle = self.invoke('PublishedStageWalkHandle', self.world)[0]
        self.assertTrue(Object.ReferenceEquals(self.handle, self.prep))

    def transfer(self, a, b):
        status, args = self.invoke('TryGetPublishedStageTransferWalk',
                                   self.handle, self.world, a, b, Int64(123))
        return status, args[4]

    def test_station_result_keeps_fixed_units_and_directional_no_path(self):
        pair = Int32(self.read(self.arc, 'Pair'))
        self.assertEqual(self.transfer(self.a, self.b), (0, -1))
        self.call(self.generation, 'Resolve', pair, UInt32(6000))
        # A measured pair is insufficient while its local rivals remain unresolved.
        self.assertEqual(self.transfer(self.a, self.b), (0, -1))
        self.call(self.generation, 'NoAnchor', Int32(self.read(self.arc, 'NextSource')))
        self.call(self.generation, 'Resolve', Int32(self.read(self.arc, 'PreviousTarget')), UInt32(6010))
        for _ in range(3):
            self.assertEqual(self.transfer(self.a, self.b), (1, 6000))
        self.assertEqual(self.transfer(self.b, self.a), (0, -1))
        _, args = self.invoke('TryReadLocalTransfer', self.handle, self.world, self.b,
                              self.a, Int32(-1), UInt32(0))
        self.assertNotEqual(args[4], pair)
        self.call(self.generation, 'Unreachable', Int32(args[4]))
        self.assertEqual(self.transfer(self.b, self.a), (4, -1))
        self.assertEqual(self.transfer(self.a, self.b), (1, 6000))

    def test_edit_and_epoch_prevent_stale_station_and_building_reads(self):
        for field, value in [('pendingRoadChanges', 1), ('roadEpoch', 72)]:
            self.helper.GetField(field, self.static).SetValue(None, Int32(value))
            self.assertIsNone(self.invoke('PublishedStageWalkHandle', self.world)[0])
            self.assertEqual(self.transfer(self.a, self.b), (2, -1))
            status, args = self.invoke('TryGetPublishedStageBuildingWalk', self.handle, self.world,
                                       None, Int32(0), None, Int64(123))
            self.assertEqual((status, args[5]), (2, -1))
            self.helper.GetField('pendingRoadChanges', self.static).SetValue(None, Int32(0))

    def test_legacy_hints_are_inert_and_cannot_displace_planned_pairs(self):
        a, b = self.station(80), self.station(80)
        for _ in range(129):
            self.assertFalse(self.invoke('RegisterNearbyAlightWalk', self.world, a, b)[0])
        status, args = self.invoke('TryGetNearbyAlightWalk', self.world, a, b, Int64(123))
        self.assertEqual((status, args[3]), (3, -1))
        self.assertEqual(self.transfer(self.a, self.b), (0, -1))
        self.assertIsNone(self.invoke('PublishedStageWalkHandle', self.blank('GameState'))[0])


if __name__ == '__main__':
    unittest.main()
