"""Validate stale completed no-route delivery through the installed Poll hook."""
import os
from pathlib import Path
import unittest

import clr
from System import Array, DateTime, Int32, Int64, Object, UInt32, UInt64
from System.Reflection import Assembly, BindingFlags
from System.Runtime.Serialization import FormatterServices


@unittest.skipUnless(os.environ.get('CIM2_STALE_POLL_DLL'), 'use the frozen candidate-refresh assembly')
class StalePollTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        Assembly.LoadFile(str((Path(os.environ['CIM2_MANAGED_ROOT'])/'UnityEngine.dll').resolve()))
        cls.asm=Assembly.LoadFile(str(Path(os.environ['CIM2_STALE_POLL_DLL']).resolve()))
        cls.flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static

    def get(self,name):
        return self.asm.GetType(name)

    def field(self,obj,name,owner=None):
        return (owner or obj.GetType()).GetField(name,self.flags)

    def put(self,obj,name,value,owner=None):
        self.field(obj,name,owner).SetValue(obj,value)

    def call(self,kind,name,*args):
        return self.get(kind).GetMethod(name,self.flags).Invoke(None,Array[Object](args))

    def fixture(self):
        new=FormatterServices.GetUninitializedObject
        owner,source,target,world,action,job=[new(self.get(kind)) for kind in (
            'CitizenData','BuildingData','BuildingData','GameState','PathManager+PathFindAction','CIM2ArrivalMargin+TransitJob')]
        epoch=self.call('CIM2WalkTiming','WalkRoadEpoch')
        self.put(owner,'m_sourceLocation',source);self.put(owner,'m_targetLocation',target)
        self.put(owner,'m_gameState',world);self.put(owner,'m_timer',Int32(5));self.put(owner,'m_pathFindAction',action)
        self.put(action,'m_ready',True,self.get('PathManager+Action'));self.put(action,'CIM2_TransitJob',job)
        for field,value in (('Source',source),('Target',target),('State',world),('Owner',owner),('Action',action),
                            ('Outcome','disconnected'),('CandidateStamped',True),('CandidateRoad',Int32(epoch)),
                            ('Completed',Int32(1)),('InitialSeed',UInt64(19491)),('Searches',Int32(3)),
                            ('Generation',Int32(-1)),('Created',Int64(0))):
            self.put(job,field,value)
        return owner,action,job

    def test_quality_filter_uses_original_revision_for_active_and_completed_reads(self):
        helper='CIM2ArrivalMargin'
        new=FormatterServices.GetUninitializedObject
        layer=new(self.get('PathManager+Layer'))
        self.put(layer,'CIM2_TransitLayer',True)
        def edge():return new(self.get('TransportPathSegment'))
        def update(node,length=0,cost=0):
            self.call(helper,'ChangedSegment',layer,node,UInt32(length),UInt32(27),UInt32(cost))
        def invoke(name,*args):return self.call(helper,name,*args)
        def start():
            owner,action,job=self.fixture()
            generation=self.get(helper).GetField('DataGeneration',self.flags).GetValue(None)
            self.put(job,'Generation',Int32(generation))
            self.put(job,'QualityReads',Array.CreateInstance(Int32,128))
            return action,job
        for completed in (0,1):
            action,job=start()
            self.put(job,'Completed',Int32(completed))
            used,changed=edge(),edge()
            while invoke('QualityBit',used)==invoke('QualityBit',changed):changed=edge()
            invoke('ReadQuality',action,used)
            update(changed)
            self.assertFalse(invoke('Stale',job))
            invoke('ReadQuality',action,changed)
            self.assertTrue(invoke('Stale',job))
        for change in [lambda:update(edge(),1),lambda:update(edge(),0,1),lambda:invoke('ChangedRouting')]:
            action,job=start()
            change()
            self.assertTrue(invoke('Stale',job))
        action,job=start()
        for i in range(64):update(edge())
        self.assertFalse(invoke('Stale',job))
        update(edge())
        self.assertTrue(invoke('Stale',job))
        action,job=start()
        self.put(job,'QualityReads',None)
        update(edge())
        self.assertTrue(invoke('Stale',job))

    def test_current_no_route_reaches_native_consumer(self):
        owner,action,job=self.fixture()
        self.assertTrue(self.call('CIM2ArrivalMargin','Poll',owner))
        self.assertTrue(Object.ReferenceEquals(self.field(owner,'m_pathFindAction').GetValue(owner),action))
        self.assertEqual(job.Outcome,'disconnected')

    def test_stale_no_route_returns_to_native_candidate_stage_and_keeps_attempt(self):
        owner,action,job=self.fixture()
        self.call('CIM2WalkTiming','InvalidateWalkRoads')
        self.assertFalse(self.call('CIM2ArrivalMargin','Poll',owner))
        self.assertEqual(self.field(owner,'m_timer').GetValue(owner),6)
        self.assertIsNone(self.field(owner,'m_pathFindAction').GetValue(owner))
        self.assertEqual(job.Outcome,'stale_candidates')
        retries=self.get('CIM2ArrivalMargin').GetField('PendingCandidateRetries',self.flags).GetValue(None)
        retry=retries[owner]
        self.assertEqual((retry.Seed,retry.Searches,retry.Count),(19491,3,1))
        self.assertTrue(self.call('CIM2ArrivalMargin','Poll',owner))
        self.call('CIM2ArrivalMargin','EndCandidateCapture',owner)
        self.assertIsNone(retries[owner])

    def test_three_overlapping_edits_wait_and_consume_one_native_retry(self):
        owner,action,job=self.fixture()
        mark=FormatterServices.GetUninitializedObject(self.get('PathManager+Action'))
        others=[FormatterServices.GetUninitializedObject(mark.GetType()) for _ in range(2)]
        table=self.get('CIM2ArrivalMargin').GetField('PendingCandidateRetries',self.flags).GetValue(None)
        edits=[mark,*others]
        for edit in edits:
            self.call('CIM2WalkTiming','TrackRoadEdit',None,edit)
            self.assertFalse(self.call('CIM2ArrivalMargin','Poll',owner))
            self.assertEqual(self.field(owner,'m_timer').GetValue(owner),5)
            self.assertIsNone(table[owner])
        for edit in edits:
            self.call('CIM2WalkTiming','EndRoadEdit',edit)
        self.assertFalse(self.call('CIM2ArrivalMargin','Poll',owner))
        self.assertEqual(table[owner].Count,1)
        self.assertEqual(self.field(owner,'m_timer').GetValue(owner),6)
        self.assertTrue(self.call('CIM2ArrivalMargin','Poll',owner))
        self.call('CIM2ArrivalMargin','EndCandidateCapture',owner)

    def test_three_settled_edits_remain_inside_the_same_route_budget(self):
        owner,action,job=self.fixture()
        table=self.get('CIM2ArrivalMargin').GetField('PendingCandidateRetries',self.flags).GetValue(None)
        for count in range(3):
            self.call('CIM2WalkTiming','InvalidateWalkRoads')
            self.assertFalse(self.call('CIM2ArrivalMargin','Poll',owner))
            retry=table[owner]
            self.assertEqual((retry.Count,retry.Searches,retry.Seed),(count+1,3,19491))
            self.assertTrue(self.call('CIM2ArrivalMargin','Poll',owner))
            self.call('CIM2ArrivalMargin','EndCandidateCapture',owner)
            # Replace the ready-request envelope for the next edited epoch.
            # The real native candidate factory is also checked by the IL installer.
            self.put(owner,'m_pathFindAction',action)
            self.put(owner,'m_timer',Int32(5))
            self.put(job,'CandidateRoad',Int32(self.call('CIM2WalkTiming','WalkRoadEpoch')))
            self.put(job,'CandidateRetries',Int32(retry.Count))
            self.put(job,'Outcome','disconnected')

    def test_quicksave_projects_stale_result_as_unconsumed_candidate_search(self):
        owner,action,job=self.fixture()
        self.call('CIM2WalkTiming','InvalidateWalkRoads')
        self.call('CIM2ArrivalMargin','BeginTransitSave',job.State)
        try:
            self.assertFalse(self.call('CIM2ArrivalMargin','Poll',owner))
            self.assertTrue(Object.ReferenceEquals(self.field(owner,'m_pathFindAction').GetValue(owner),action))
            self.assertEqual(self.field(owner,'m_timer').GetValue(owner),5)
            self.assertEqual(self.call('CIM2ArrivalMargin','TransitSaveProjection',owner),1)
            self.assertEqual(job.CandidateRetries,0)
        finally:
            self.call('CIM2ArrivalMargin','EndTransitSave',job.State)
        self.assertFalse(self.call('CIM2ArrivalMargin','Poll',owner))
        self.assertEqual(self.field(owner,'m_timer').GetValue(owner),6)
        self.assertTrue(self.call('CIM2ArrivalMargin','Poll',owner))
        self.call('CIM2ArrivalMargin','EndCandidateCapture',owner)

    def test_unstarted_access_deadline_survives_old_creation_time(self):
        owner,action,job=self.fixture()
        self.put(job,'PrepareAccessBeforeSearch',True)
        self.put(job,'SearchDeadline',Int64(Int64.MaxValue))
        self.put(job.State,'m_simulationTime',DateTime(Int64(60*60*10000000)))
        self.call('CIM2WalkTiming','InvalidateWalkRoads')
        # This isolated game has no published station table. The original
        # access allowance stays unstarted while it is being prepared.
        self.assertFalse(self.call('CIM2ArrivalMargin','Poll',owner))
        self.assertTrue(Object.ReferenceEquals(self.field(owner,'m_pathFindAction').GetValue(owner),action))
        self.assertEqual(job.Outcome,'disconnected')

    def test_station_owner_progresses_without_new_passenger_requests(self):
        new=FormatterServices.GetUninitializedObject
        world=new(self.get('GameState'))
        self.put(world,'m_transportManager',new(self.get('TransportManager')))
        helper='CIM2WalkTiming'
        self.assertEqual(self.call(helper,'GameWalkPreparationStatus',world),0)
        try:
            self.call(helper,'Frame',world)
            self.assertEqual(self.call(helper,'GameWalkPreparationStatus',world),1)
            self.call(helper,'InvalidateWalkRoads')
            self.assertEqual(self.call(helper,'GameWalkPreparationStatus',world),2)
            self.call(helper,'Frame',world)
            self.assertEqual(self.call(helper,'GameWalkPreparationStatus',world),1)
        finally:
            self.call(helper,'WorldEnded',world)
        self.assertEqual(self.call(helper,'GameWalkPreparationStatus',world),0)

    def test_an_unrelated_edit_does_not_replace_a_delivered_path(self):
        owner,_,_=self.fixture()
        path=FormatterServices.GetUninitializedObject(self.get('CitizenData+PathData'))
        self.put(owner,'m_timer',Int32(2))
        self.put(owner,'m_pathFindAction',None)
        self.put(owner,'m_transportPath',path)
        self.call('CIM2WalkTiming','InvalidateWalkRoads')
        self.assertTrue(self.call('CIM2ArrivalMargin','Poll',owner))
        self.assertEqual(self.field(owner,'m_timer').GetValue(owner),2)
        self.assertTrue(Object.ReferenceEquals(self.field(owner,'m_transportPath').GetValue(owner),path))

    def test_boarding_boundary_keeps_vehicle_and_only_waits_on_disputed_ground_leg(self):
        owner,_,job=self.fixture()
        new=FormatterServices.GetUninitializedObject
        path,line,segment,here,ahead,platform,next_platform,character=[new(self.get(kind)) for kind in (
            'CitizenData+PathData','LineData','TransportPathSegment','LineData+Stop','LineData+Stop',
            'StopData','StopData','CharacterData')]
        self.put(owner,'m_timer',Int32(0))
        self.put(owner,'m_transportIndex',Int32(0))
        self.put(owner,'m_currentStop',here)
        self.put(owner,'m_character',character)
        self.put(owner,'m_transportPath',path)
        self.put(character,'m_atDestination',True)
        self.put(segment,'m_line',line)
        self.put(line,'m_gameState',job.State)
        self.put(line,'m_active',True);self.put(line,'m_complete',True)
        self.put(line,'m_lineEditTime',Int64(10));self.put(path,'m_pathFindTime',Int64(20))
        stops=Array.CreateInstance(here.GetType(),2)
        stops.SetValue(here,0);stops.SetValue(ahead,1);self.put(line,'m_stops',stops)
        self.put(here,'m_stop',platform);self.put(ahead,'m_stop',next_platform)
        nodes=Array.CreateInstance(self.get('PathManager+Segment'),1)
        nodes.SetValue(segment,0);self.put(path,'m_path',nodes)
        self.put(here,'m_segment',segment)
        # The isolated game has no published station table, so an immediately
        # boardable unchanged stop is allowed by its live identity alone.
        self.assertTrue(self.call('CIM2ArrivalMargin','MayAdvanceDeliveredTransit',owner))
        self.put(here,'m_segment',None)
        self.assertFalse(self.call('CIM2ArrivalMargin','MayAdvanceDeliveredTransit',owner))
        vehicle=new(self.get('LineData+Vehicle'))
        self.put(owner,'m_currentTransport',vehicle)
        self.assertTrue(self.call('CIM2ArrivalMargin','MayAdvanceDeliveredTransit',owner))
        self.assertTrue(Object.ReferenceEquals(self.field(owner,'m_currentTransport').GetValue(owner),vehicle))
        self.assertTrue(Object.ReferenceEquals(self.field(owner,'m_transportPath').GetValue(owner),path))


if __name__=='__main__':
    unittest.main()
