"""Run coordination tests against a frozen installed candidate without building a fixture DLL."""

import os
from pathlib import Path
import threading
import time
import unittest


@unittest.skipUnless(os.environ.get('CIM2_COORDINATION_DLL'), 'requires a frozen installed candidate')
class RuntimeWalkCoordination(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        import clr  # noqa: F401
        from System.Reflection import Assembly, BindingFlags
        from System.Runtime.Serialization import FormatterServices

        managed = Path(os.environ['CIM2_MANAGED_ROOT'])
        Assembly.LoadFrom(str(managed / 'UnityEngine.dll'))
        cls.game = Assembly.LoadFile(str(Path(os.environ['CIM2_COORDINATION_DLL']).resolve()))
        cls.flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance
        cls.walk = cls.game.GetType('CIM2WalkTiming')
        cls.arrival = cls.game.GetType('CIM2ArrivalMargin')
        cls.new = staticmethod(FormatterServices.GetUninitializedObject)

    def invoke(self, owner, name, obj=None, args=None):
        return owner.GetMethod(name, self.flags).Invoke(obj, args)

    def field(self, obj, name):
        owner = obj.GetType()
        while owner is not None:
            found = owner.GetField(name, self.flags)
            if found is not None:
                return found
            owner = owner.BaseType
        self.fail(f'Missing {name}')

    def set(self, obj, **values):
        for key, value in values.items():
            self.field(obj, key).SetValue(obj, value)
        return obj

    def get(self, obj, name):
        return self.field(obj, name).GetValue(obj)

    @staticmethod
    def array(type_, values):
        from System import Array

        items = Array.CreateInstance(type_, len(values))
        for index, value in enumerate(values):
            items.SetValue(value, index)
        return items

    def test_worker_quota_and_fixed_clock_owner_turns(self):
        from System import Int32
        from System.Threading import ThreadStart

        row = self.invoke(self.walk, 'GetWalkRuntimeWorkerDiagnostics')[0]
        self.assertEqual(int(row[1]), max(0, min(int(row[0])-6, int(row[0])//2)))
        thread_stats = self.walk.GetField('runtimeThreadStats', self.flags)
        self.assertTrue(any(str(a.GetType().FullName) == 'System.ThreadStaticAttribute'
                            for a in thread_stats.GetCustomAttributes(False)))
        for _clock_frame in (0, 1):
            # The frame number is absent from the owner arbitration contract.
            turns = [bool(self.invoke(self.walk, 'TakeBuildingOwnerTurn', args=[True])) for _ in range(16)]
            self.assertEqual(sum(turns), 4)
            self.assertEqual(turns[:4], turns[4:8])

        completed = threading.Event()
        def reserve(count, ceiling, plan=False):
            return self.invoke(self.walk, 'ReserveRuntimeWorkers', args=[Int32(count), Int32(ceiling), plan])
        epoch = self.invoke(self.walk, 'WalkRoadEpoch')
        def submit():
            return self.invoke(self.walk, 'TrySubmitRuntimeWork', args=[Int32(epoch), Int32(2), ThreadStart(completed.set), None])
        self.assertEqual(reserve(4, 0), 0)
        if int(row[1])==0:
            self.assertFalse(submit())
            return
        self.assertEqual(reserve(4, 1), 1)
        try:
            self.assertEqual(reserve(4, 1), 0)
        finally:
            self.invoke(self.walk, 'ReleaseWalkRuntimeWorkers', args=[Int32(1)])
        # A pre-existing pure-data lease simulates a blocked submission. The
        # failed submit must clear its pending flag so it can try once more.
        self.assertEqual(reserve(1, int(row[1]), True), 1)
        try:
            self.assertFalse(submit())
        finally:
            self.invoke(self.walk, 'ReleaseRuntimePlan')
        self.assertTrue(submit())
        self.assertTrue(completed.wait(3))
        until = time.monotonic() + 3
        while self.walk.GetField('runtimePlanPending', self.flags).GetValue(None) and time.monotonic() < until:
            time.sleep(.01)
        self.assertEqual(self.walk.GetField('runtimePlanPending', self.flags).GetValue(None), 0)
        self.assertEqual(self.invoke(self.walk, 'GetWalkRuntimeWorkerDiagnostics')[0][2], 0)

    def test_non_timed_resume_preserves_a_real_branch_and_budget(self):
        from System import Activator, Array, DateTime, Int32, Int64, Object, UInt32, UInt64

        get_type = self.game.GetType
        pfa, segment = get_type('PathManager+PathFindAction'), get_type('PathManager+Segment')
        transport, stop = get_type('TransportPathSegment'), get_type('LineData+Stop')
        item = get_type('PathManager+PathFindAction+SegmentItem')
        state = self.set(self.new(get_type('GameState')), m_simulationTime=DateTime(2013, 7, 1, 7, 27, 0))
        layer = self.set(self.new(get_type('PathManager+Layer')), m_queueLock=Object(), m_priorityBuffer=self.array(segment, [None]*32))
        current = self.walk.GetField('current', self.flags)
        original = current.GetValue(None)
        prune = self.arrival.GetField('PruneMode', self.flags)
        old_prune = prune.GetValue(None)

        try:
            for excluded in (False, True):
                with self.subTest(exclusion=excluded):
                    line = self.set(self.new(get_type('LineData')), m_objectID=UInt32(1), m_gameState=state,
                                    m_active=True, m_complete=True, m_stops=self.array(stop, [self.new(stop) for _ in range(3)]))
                    source, destination, other = [self.set(self.new(transport), m_line=line, m_groupObject=line,
                        m_stopIndex=Int32(i), m_length=UInt32(12000)) for i in range(3)]
                    for slot, node in zip(self.get(line, 'm_stops'), (source, destination, other), strict=True):
                        self.set(slot, m_segment=node)
                    self.set(source, m_connectedTo=self.array(segment, [destination, other]),
                             m_cLenTo=self.array(UInt32, [UInt32(0), UInt32(0)]))
                    for node in (destination, other):
                        self.set(node, m_connectedFrom=self.array(segment, [source]), m_cLenFrom=self.array(UInt32, [UInt32(0)]))

                    epoch = self.invoke(self.walk, 'WalkRoadEpoch')
                    prep = self.new(current.FieldType)
                    rows = Activator.CreateInstance(self.field(prep, 'StationRows').FieldType)
                    for index, node in enumerate((source, destination, other)):
                        rows.Add(node, Int32(index))
                    table = self.field(prep, 'StationView').FieldType.GetConstructors(self.flags)[0].Invoke([
                        state, Int32(epoch), self.array(Array[Int32], [self.array(Int32, [Int32(0), Int32(1)]), self.array(Int32, []), self.array(Int32, [])]),
                        self.array(Array[Int32], [self.array(Int32, []), self.array(Int32, [Int32(0)]), self.array(Int32, [Int32(1)])]),
                        Int32(2), self.array(UInt32, [])])
                    self.set(prep, State=state, Epoch=Int32(epoch), ReusedStationLayout=True, StationRows=rows, StationView=table)
                    current.SetValue(None, prep)
                    def entry(node, offset):
                        return self.set(self.new(item), m_segment=node, m_offset=Int32(offset))
                    query = self.set(self.new(pfa), m_startSegments=self.array(item, [entry(source, -1)]),
                                     m_endSegments=self.array(item, [entry(destination, 0)]), m_randomSeed=UInt64(111837))
                    self.invoke(self.arrival, 'Enroll', args=[Int32(3), query, Int32(0), Int32(180), Int32(45)])
                    job = self.get(query, 'CIM2_TransitJob')
                    self.invoke(self.arrival, 'ResetSearch', args=[job])
                    if excluded:
                        exclusion = self.set(self.new(get_type('CIM2ArrivalMargin+Exclusion')), From=source, To=other)
                        reach = self.invoke(self.arrival, 'StartReach', args=[query, exclusion])
                        self.set(job, Initial=False, Current=exclusion, Selected=True, Reach=reach)
                        prune.SetValue(None, Int32(1))
                    else:
                        prune.SetValue(None, Int32(0))
                    self.invoke(pfa, 'Execute', query, [layer])
                    self.assertTrue(self.get(job, 'WaitingForWalk'))
                    self.assertTrue(self.get(job, 'ResumeAfterStationReach'))
                    self.assertEqual(self.get(job, 'Searches'), 0)
                    self.assertIsNone(self.get(query, 'm_result'))
                    self.assertTrue(self.invoke(table.GetType(), 'Resolve', table, [Int32(0), UInt32(200)]))
                    self.invoke(self.arrival, 'WakeWalkRequests', args=[state])
                    self.assertEqual(self.get(layer, 'm_queueFirst'), query)
                    self.set(layer, m_queueFirst=None, m_queueLast=None)
                    self.invoke(pfa, 'Execute', query, [layer])
                    self.assertEqual(list(self.get(query, 'm_result')), [source, destination])
                    self.assertEqual(self.get(job, 'Searches'), 1)
                    self.assertEqual(int(self.get(job, 'Seed')), 111837)
                    # A cold pair remains unresolved in the same valid epoch.
                    self.assertTrue(self.invoke(table.GetType(), 'IsStationPairPending', table, [Int32(1), Int64(0)]))
                    self.assertIsNone(self.invoke(self.walk, 'GameWalkHandle', args=[state]))
                    self.assertEqual(self.invoke(self.walk, 'GameStationReadHandle', args=[state]), prep)
        finally:
            current.SetValue(None, original)
            prune.SetValue(None, Int32(old_prune))

    def test_existing_stage_queries_only_its_cold_pair(self):
        from System import Activator, Array, Int32, Int64, Object, UInt32

        state = self.new(self.game.GetType('GameState'))
        transport = self.game.GetType('TransportPathSegment')
        segment = self.game.GetType('PathManager+Segment')
        line = self.set(self.new(self.game.GetType('LineData')), m_gameState=state)
        previous, used, unused = [self.set(self.new(transport), m_line=line) for _ in range(3)]
        current = self.walk.GetField('current', self.flags)
        original = current.GetValue(None)
        prep = self.new(current.FieldType)
        rows = Activator.CreateInstance(self.field(prep, 'StationRows').FieldType)
        for index, node in enumerate((previous, used, unused)):
            rows.Add(node, Int32(index))
        epoch = self.invoke(self.walk, 'WalkRoadEpoch')
        blank = self.array(Int32, [])
        table = self.field(prep, 'StationView').FieldType.GetConstructors(self.flags)[0].Invoke([
            state, Int32(epoch), self.array(Array[Int32], [self.array(Int32, [Int32(0), Int32(1)]), blank, blank]),
            self.array(Array[Int32], [blank, self.array(Int32, [Int32(0)]), self.array(Int32, [Int32(1)])]),
            Int32(2), self.array(UInt32, [])])
        empty = self.array(segment, [])
        forwards = self.array(empty.GetType(), [self.array(segment, [used, unused]), empty, empty])
        self.set(prep, State=state, Epoch=Int32(epoch), ReusedStationLayout=True, StationRows=rows,
                 StationView=table, StationForward=forwards)
        current.SetValue(None, prep)
        try:
            stage = self.game.GetType('CIM2StageTransit')
            args = Array[Object]([prep, state, previous, used, Int64(0)])
            # No new path action is enrolled. The existing stage's own lookup
            # must nominate its exact ordered transfer for scheduling.
            self.assertEqual(self.invoke(stage, 'StageTransferDistance', args=args), 0)
            self.assertTrue(self.invoke(table.GetType(), 'StationPriorityRequested', table, [Int32(0)]))
            self.assertFalse(self.invoke(table.GetType(), 'StationPriorityRequested', table, [Int32(1)]))
            self.assertTrue(self.invoke(table.GetType(), 'Resolve', table, [Int32(0), UInt32(413)]))
            self.assertEqual(self.invoke(stage, 'StageTransferDistance', args=args), 1)
            self.assertEqual(int(args[4]), 413)
            self.assertTrue(self.invoke(table.GetType(), 'IsStationPairPending', table, [Int32(1), Int64(0)]))
        finally:
            current.SetValue(None, original)


if __name__ == '__main__':
    unittest.main()
