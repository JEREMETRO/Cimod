"""Exercise the measured raw dependency proofs with actual native searches."""
import os
from pathlib import Path
import unittest

import clr
from System import Array, Boolean, Int32, Int64, Object, UInt32, UInt64
from System.Reflection import Assembly, BindingFlags
from System.Runtime.Serialization import FormatterServices


@unittest.skipUnless(os.environ.get('CIM2_REV9_SIMULATION_DLL'), 'use the frozen incremental ON candidate')
class WalkIncrementalRuntimeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        Assembly.LoadFile(str((Path(os.environ['CIM2_MANAGED_ROOT'])/'UnityEngine.dll').resolve()))
        cls.assembly=Assembly.LoadFile(str(Path(os.environ['CIM2_REV9_SIMULATION_DLL']).resolve()))
        cls.flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static

    def get(self,name):
        return self.assembly.GetType(name)

    def helper(self,name):
        return self.get('CIM2WalkTiming+'+name)

    def construct(self,owner,*args):
        choices=[ctor for ctor in owner.GetConstructors(self.flags) if len(ctor.GetParameters())==len(args)]
        self.assertEqual(len(choices),1,str(owner))
        return choices[0].Invoke(Array[Object](args))

    @staticmethod
    def native_array(kind,values):
        result=Array.CreateInstance(kind,len(values))
        for i,value in enumerate(values):
            result.SetValue(value,i)
        return result

    def put(self,obj,name,value,owner=None):
        (owner or obj.GetType()).GetField(name,self.flags).SetValue(obj,value)

    def call(self,obj,name,*args):
        return obj.GetType().GetMethod(name,self.flags).Invoke(obj,Array[Object](args))

    def static(self,owner,name,*args):
        return owner.GetMethod(name,self.flags).Invoke(None,Array[Object](args))

    def test_runtime_negative_dependencies_match_native_expanded_footprint(self):
        self.build()
        self.change_edges(4, 3, 3)
        graph=self.capture()
        proof,origin,destination,seed=self.search(graph,0,4)
        footprint=proof.GetType().GetField('Footprint',self.flags).GetValue(proof)
        expected=list(footprint.GetType().GetField('Search',self.flags).GetValue(footprint))
        node_type=self.helper('LoadingRoadNode')
        nodes=self.native_array(node_type,[
            self.construct(node_type,UInt32(1),UInt32(53800),UInt32(0),UInt32(0),Int32(first),Int32(count))
            for first,count in ((0,0),(0,1),(1,1),(2,0),(2,2),(4,0))
        ])
        incoming=Array[Int32]([0,1,3,3])
        work=self.construct(self.helper('LoadingRoadWork'))
        for name,value in (('FromA',0),('FromB',-1),('ToA',4),('ToB',-1)):
            self.put(work,name,Int32(value))
        self.put(work,'Expanded',Array[Int32]([4,3]))
        scratch=self.construct(self.helper('RuntimeNegativeSearchScratch'),Int32(len(nodes)))
        packed=self.call(scratch,'Pack',work,nodes,incoming)
        self.assertEqual(list(packed),expected)
        length=proof.GetType().GetField('FixedLength',self.flags).GetValue(proof)
        def candidate(dependencies):
            return self.construct(proof.GetType(),graph,origin,destination,seed,
                                  dependencies,Array[Int32]([]),UInt32(length),Boolean(True))
        self.assertTrue(self.static(self.walk,'NumericNegativeProofMatches',candidate(packed),proof))
        self.assertFalse(self.static(self.walk,'NumericNegativeProofMatches',candidate(Array[Int32](expected[:-1])),proof))
        self.assertFalse(self.static(self.walk,'NumericNegativeProofMatches',candidate(packed),None))
        for invalid in (Array[Int32]([4,99]),Array[Int32]([]),None):
            self.put(work,'Expanded',invalid)
            self.assertIsNone(self.call(scratch,'Pack',work,nodes,incoming))
        self.put(work,'Expanded',Array[Int32]([3,4,4]))
        self.assertIsNone(self.call(scratch,'Pack',work,nodes,Array[Int32]([0,1,3,-2])))
        self.assertEqual(list(self.call(scratch,'Pack',work,nodes,incoming)),expected)

    def build(self):
        new=FormatterServices.GetUninitializedObject
        self.segment=self.get('PathManager+Segment')
        self.road_segment=self.get('RoadPathSegment')
        self.walk=self.get('CIM2WalkTiming')
        self.layer=new(self.get('PathManager+Layer'))
        self.put(self.layer,'m_priorityBuffer',Array.CreateInstance(self.segment,1024))
        self.curves=[]
        self.roads=[]
        self.segments=[]
        for _ in range(6):
            road=new(self.get('RoadData'))
            curve=new(self.get('RoadSegmentData'))
            path=new(self.road_segment)
            self.put(road,'m_type',new(self.get('RoadType')))
            self.put(road,'m_lanes',Array.CreateInstance(self.get('RoadLane'),0))
            self.put(road,'m_segments',self.native_array(self.get('RoadSegmentData'),[curve]))
            self.put(road,'m_walkSegmentA',path)
            self.put(path,'m_road',road)
            self.put(path,'m_typeMask',UInt32(1),self.segment)
            self.put(path,'m_length',UInt32(53800),self.segment)
            self.curves.append(curve);self.roads.append(road);self.segments.append(path)
        for i,indices in enumerate(((),(0,),(1,),(),(3,),())):
            self.change_edges(i,*indices)
        division=new(self.get('MapDivision'))
        self.put(division,'m_largeObjects',self.native_array(self.get('ObjectData'),self.roads))
        self.put(division,'m_largeObjectNum',Int32(len(self.roads)))
        divisions=Array.CreateInstance(division.GetType(),1,1);divisions.SetValue(division,0,0)
        manager=new(self.get('ObjectManager'))
        self.put(manager,'m_divisions',divisions)
        self.world=new(self.get('GameState'))
        self.put(self.world,'m_objectManager',manager)

    def change_edges(self,at,*indices):
        values=self.native_array(self.segment,[self.segments[i] for i in indices])
        self.put(self.segments[at],'m_connectedFrom',values,self.segment)

    def capture(self):
        epoch=self.static(self.walk,'Epoch')
        graph=self.construct(self.helper('WalkProofGraph'),self.world,Int32(epoch))
        while not self.call(graph,'Advance',Int32(5),Int64(Int64.MaxValue)):
            pass
        self.assertTrue(self.call(graph,'get_Ready'))
        return graph

    def search(self,graph,a,b):
        path=self.get('PathManager+PathFindAction')
        observer=self.construct(self.helper('WalkRoadObserver'))
        seed=UInt64(1337)
        origin,destination=[self.construct(self.helper('NativeLayerWalkDriver+End')) for _ in range(2)]
        self.put(origin,'A',self.segments[a]);self.put(destination,'A',self.segments[b])
        action=self.construct(path,UInt32(0),UInt32(102400),UInt32(10),UInt32(10),
                              origin.A,Int32(0),destination.A,Int32(0),
                              None,Int32(0),None,Int32(0),seed)
        self.put(action,'CIM2_WalkRoadObserver',observer)
        self.static(self.get('PathManager'),'CIM2_TagWalkRequest',Int32(2),action)
        self.call(action,'Execute',self.layer)
        result=path.GetField('m_result',self.flags).GetValue(action)
        road_path=None if result is None else self.native_array(self.road_segment,list(result))
        exhausted=self.call(action,'CIM2_ConfirmedNoWalk')
        footprint=observer.GetType().GetField('Expanded',self.flags).GetValue(observer)
        self.assertGreater(footprint.Count,0)
        length=path.GetField('m_length',self.flags).GetValue(action)
        proof=self.call(graph,'Prove',origin,destination,seed,footprint.Keys,road_path,UInt32(length),exhausted)
        self.assertIsNotNone(proof)
        return proof,origin,destination,seed

    def delta(self,new,old):
        delta=self.call(new,'Compare',old)
        self.assertIsNotNone(delta)
        while not self.call(delta,'Advance',Int32(5),Int64(Int64.MaxValue)):
            pass
        return delta

    def reuse(self,delta,data):
        args=Array[Object]([*data,Int32(0)])
        result=delta.GetType().GetMethod('Reuse',self.flags).Invoke(delta,args)
        return result,int(args[4])

    def reuse_indexed(self,dirty,key,data):
        _,start,end,seed=data
        args=Array[Object]([key,start,end,seed,Int32(0),None])
        result=dirty.GetType().GetMethod('Reuse',self.flags).Invoke(dirty,args)
        return result,int(args[4])

    def test_unrelated_edges_reuse_and_new_bridge_invalidates_native_exhaustion(self):
        self.build()
        graph=self.capture()
        connected=self.search(graph,0,2)
        stranded=self.search(graph,0,4)
        self.assertFalse(connected[0].Unreachable)
        self.assertTrue(stranded[0].Unreachable)
        stop_type=self.get('StopData')
        stops=[FormatterServices.GetUninitializedObject(stop_type) for _ in range(3)]
        key_type=self.helper('WalkPhysicalKey')
        connected_key,stranded_key=[self.construct(key_type,stops[0],stops[i]) for i in (1,2)]
        origin=self.construct(self.helper('WalkStationIndex'),graph,Int32(2),Int32(graph.EpochAtCapture))
        self.assertTrue(self.call(origin,'Add',Int32(0),connected_key,connected[0],False,None))
        self.assertTrue(self.call(origin,'Add',Int32(1),stranded_key,stranded[0],False,None))
        self.change_edges(4,3,0)
        self.static(self.walk,'InvalidateWalkRoads')
        changed=self.capture()
        patch=self.delta(changed,graph)
        dirty=self.call(origin,'Compare',patch)
        while not self.call(dirty,'Advance',Int32(5),Int64(Int64.MaxValue)):
            pass
        self.assertEqual(self.call(dirty,'get_DirtyCount'),1)
        retained,reason=self.reuse_indexed(dirty,connected_key,connected)
        self.assertEqual(reason,0)
        self.assertEqual(retained.FixedLength,self.search(changed,0,2)[0].FixedLength)
        rejected,reason=self.reuse_indexed(dirty,stranded_key,stranded)
        self.assertIsNone(rejected)
        self.assertEqual(reason,9)
        self.assertFalse(self.search(changed,0,4)[0].Unreachable)

    def test_proof_marks_preserve_sorted_sparse_output_and_isolate_busy_scratch(self):
        self.build()
        graph=self.capture()
        _,origin,destination,seed=self.search(graph,0,2)
        lease=graph.GetType().GetField('proofScratchInUse',self.flags)
        scratch=graph.GetType().GetField('proofScratch',self.flags)

        def prove(expanded,route,unreachable=False):
            return self.call(graph,'Prove',origin,destination,seed,
                             self.native_array(self.segment,expanded),route,UInt32(42),unreachable)

        def ids(proof,name):
            footprint=proof.GetType().GetField('Footprint',self.flags).GetValue(proof)
            return list(footprint.GetType().GetField(name,self.flags).GetValue(footprint))

        route=self.native_array(self.road_segment,[self.segments[i] for i in (2,1,2)])
        expanded=[self.segments[i] for i in (2,1,2)]
        first=prove(expanded,route)
        seed_scratch=scratch.GetValue(graph)
        self.assertEqual(ids(first,'Search'),[0,1,2])
        self.assertEqual(ids(first,'Geometry'),[1,2])
        lease.SetValue(graph,Int32(1))
        try:
            contended=prove(list(reversed(expanded)),route)
            self.assertEqual(lease.GetValue(graph),1)
        finally:
            lease.SetValue(graph,Int32(0))
        self.assertTrue(Object.ReferenceEquals(seed_scratch,scratch.GetValue(graph)))
        for name in ('Search','Geometry'):
            self.assertEqual(ids(contended,name),ids(first,name))

        # Reject evidence after the collector has seen an unrelated valid node.
        foreign=FormatterServices.GetUninitializedObject(self.road_segment)
        self.assertIsNone(prove([self.segments[5],foreign],route))
        self.assertEqual(lease.GetValue(graph),0)
        smaller=prove([self.segments[0]],None,True)
        self.assertEqual(ids(smaller,'Search'),[0,2])
        self.assertEqual(ids(smaller,'Geometry'),[])
        self.assertEqual(ids(first,'Search'),[0,1,2])
        self.assertEqual(ids(first,'Geometry'),[1,2])

    def test_existing_path_drops_on_geometry_change(self):
        self.build()
        graph=self.capture()
        proof=self.search(graph,0,2)
        vector=self.construct(self.get('FixedVector3D'),Int32(1),Int32(2),Int32(3))
        self.put(self.curves[1],'m_v2',vector)
        self.static(self.walk,'InvalidateWalkRoads')
        patch=self.delta(self.capture(),graph)
        rejected,reason=self.reuse(patch,proof)
        self.assertIsNone(rejected)
        self.assertEqual(reason,10)

    def numeric_delta(self,before,after):
        capture=self.call(after,'CaptureOwnerDelta',before)
        self.assertIsNotNone(capture)
        while not self.call(capture,'Advance',Int32(5),Int64(Int64.MaxValue)):
            pass
        data=capture.GetType().GetField('Input',self.flags).GetValue(capture)
        relative=self.construct(self.helper('WalkProofGraph+Delta'),data)
        while not self.call(relative,'Advance',Int32(5),Int64(Int64.MaxValue)):
            pass
        return relative

    def test_digitized_graph_distinguishes_added_edges_from_reordered_ones(self):
        self.build()
        before=self.capture()
        self.change_edges(4,3,0,1)
        self.static(self.walk,'InvalidateWalkRoads')
        after=self.capture()
        self.assertTrue(self.call(self.numeric_delta(before,after),'get_PureAddition'))
        self.change_edges(4,3,1,0)
        self.static(self.walk,'InvalidateWalkRoads')
        reordered=self.capture()
        self.assertFalse(self.call(self.numeric_delta(after,reordered),'get_PureAddition'))

    def test_unqueried_pair_leaves_confirmed_pairs_readable_and_priority_is_idempotent(self):
        self.build()
        epoch=self.static(self.walk,'Epoch')
        rows=Array[Array[Int32]]([Array[Int32]([0,1,2,-2,-3])])
        generation=self.construct(self.helper('WalkDistanceGeneration'),self.world,Int32(epoch),rows,rows,
                                  Int32(3),Array[UInt32]([]))
        self.assertTrue(self.call(generation,'Resolve',Int32(0),UInt32(37)))
        self.assertTrue(self.call(generation,'Unreachable',Int32(1)))
        def read(slot):
            args=Array[Object]([self.world,Int32(epoch),Int32(0),Int32(slot),False,Int64(0),Int32(-1),UInt32(0)])
            status=generation.GetType().GetMethod('ReadStationSlot',self.flags).Invoke(generation,args)
            return int(status),int(args[6]),int(args[7])
        for _ in range(100):
            self.assertEqual(read(0),(1,0,74))
            self.assertEqual(read(3),(1,-1,0))
        self.assertEqual(read(1),(4,1,0))
        self.assertEqual(read(2),(0,2,0))
        self.assertEqual(read(5),(3,-1,0))
        self.assertFalse(self.call(generation,'Publish'))
        for _ in range(2):self.assertTrue(self.call(generation,'PrioritizeStationPair',Int32(2)))
        args=Array[Object]([Int32(-1)])
        pick=generation.GetType().GetMethod('TryGetStationPriority',self.flags)
        self.assertTrue(pick.Invoke(generation,args));self.assertEqual(int(args[0]),2)
        self.assertFalse(pick.Invoke(generation,args))
        self.call(generation,'Retire')
        self.assertEqual(read(0),(2,-1,0))

    def test_recent_native_proof_expires_on_first_read_without_resolving_the_generation(self):
        self.build()
        before=self.capture()
        proofs=[self.search(before,0,2)[0],self.search(before,0,4)[0]]
        verified=60_000_000_000
        expiry=verified+6_000_000_000
        for proof in proofs:
            self.put(proof,'StationVerificationTicks',Int64(verified))
        self.change_edges(4,3,0)
        self.static(self.walk,'InvalidateWalkRoads')
        after=self.capture()
        self.assertTrue(self.call(self.delta(after,before),'get_PureAddition'))
        epoch=after.EpochAtCapture
        rows=Array[Array[Int32]]([Array[Int32]([0,1])])
        generation=self.construct(self.helper('WalkDistanceGeneration'),self.world,Int32(epoch),rows,rows,
                                  Int32(2),Array[UInt32]([]))
        self.assertTrue(self.call(generation,'PrioritizeStationPair',Int32(0)))
        for pair,proof in enumerate(proofs):
            self.assertTrue(self.call(generation,'RetainRecentStationDistance',
                                     Int32(pair),proof,Int64(expiry-10_000_000)))

        def read(slot,reverse,ticks):
            args=Array[Object]([self.world,Int32(epoch),Int32(0),Int32(slot),reverse,Int64(ticks),Int32(-1),UInt32(0)])
            result=generation.GetType().GetMethod('ReadStationSlot',self.flags).Invoke(generation,args)
            return int(result),int(args[6]),int(args[7])

        for reverse in (False,True):
            self.assertEqual(read(0,reverse,expiry-10_000_000),(1,0,2*proofs[0].FixedLength))
            self.assertEqual(read(1,reverse,expiry-10_000_000),(4,1,0))
        self.assertFalse(self.call(generation,'Publish'))
        self.assertFalse(self.call(generation,'IsStationPairPending',Int32(0),Int64(expiry-1)))
        self.assertEqual(read(0,False,expiry),(0,0,0))
        self.assertEqual(read(1,True,expiry),(0,1,0))
        for _ in range(2):
            self.assertTrue(self.call(generation,'PrioritizeStationPair',Int32(1)))
        arg=Array[Object]([Int32(-1)])
        pick=generation.GetType().GetMethod('TryGetStationPriority',self.flags)
        self.assertTrue(pick.Invoke(generation,arg))
        self.assertEqual(int(arg[0]),1)
        self.assertFalse(pick.Invoke(generation,arg))
        replacement=self.search(after,0,4)[0]
        self.assertFalse(replacement.Unreachable)
        self.assertTrue(self.call(generation,'Resolve',Int32(1),UInt32(replacement.FixedLength)))
        self.assertEqual(read(1,True,expiry+6_000_000_000),(1,1,2*replacement.FixedLength))
        self.assertEqual(read(0,False,expiry+6_000_000_000),(0,0,0))
        self.assertFalse(self.call(generation,'Publish'))
        self.assertTrue(self.call(generation,'Resolve',Int32(0),UInt32(proofs[0].FixedLength)))
        self.assertTrue(self.call(generation,'Publish'))
        self.assertEqual(read(1,True,expiry+12_000_000_000),(1,1,2*replacement.FixedLength))
        self.call(generation,'Retire')
        self.assertEqual(read(1,True,expiry-1),(2,-1,0))

    def indexed_pump(self, count, misses):
        self.build()
        before=self.capture()
        proof,origin,destination,seed=self.search(before,0,2)
        stop_type=self.get('StopData')
        stops=[FormatterServices.GetUninitializedObject(stop_type) for _ in range(count+1)]
        old=self.construct(self.helper('WalkStationIndex'),before,Int32(count),Int32(before.EpochAtCapture))
        for position,stop in enumerate(stops[1:]):
            key=self.construct(self.helper('WalkPhysicalKey'),stops[0],stop)
            self.assertTrue(self.call(old,'Add',Int32(position),key,None if position in misses else proof,False,None))
        self.static(self.walk,'InvalidateWalkRoads')
        current=self.capture()
        rebased=self.call(old,'Compare',self.delta(current,before))
        while not self.call(rebased,'Advance',Int32(5),Int64(Int64.MaxValue)):
            pass
        new=self.construct(self.helper('WalkStationIndex'),current,Int32(count),Int32(current.EpochAtCapture))
        queue=self.construct(self.helper('WalkQueueLease'),Int32(1),True)
        ipoint=self.get('IStopData')
        driver=self.construct(self.helper('NativeLayerWalkDriver'),self.world,
                              self.native_array(ipoint,[stops[0]]*count),self.native_array(ipoint,stops[1:]),queue,Int32(30000))
        self.call(driver,'SetStationIndex',new,old,rebased)
        rows=Array[Array[Int32]]([])
        generation=self.construct(self.helper('WalkDistanceGeneration'),self.world,Int32(current.EpochAtCapture),
                                  rows,rows,Int32(count),Array[UInt32]([]))
        pump=self.construct(self.helper('WalkBuildPump'),generation,driver,Int32(count),Int32(1))
        prepared=pump.GetType().GetField('prepared',self.flags).GetValue(pump)
        # Use exact native anchors and seed while bypassing the Unity-only spatial fixture.
        for position in range(count):
            ticket=self.call(driver,'Submit',Int32(position))
            self.put(ticket,'From',origin);self.put(ticket,'To',destination)
            self.put(ticket,'Seed',seed);self.put(ticket,'Phase',Int32(2))
            entry=self.construct(self.helper('WalkBuildPump+Entry'))
            self.put(entry,'Pair',Int32(position));self.put(entry,'Ticket',ticket)
            prepared.Enqueue(entry)
        self.put(driver,'deadline',Int64(0))
        return pump,driver,queue,new

    def tick_pump(self,pump,submissions,inspections):
        method=next(method for method in pump.GetType().GetMethods(self.flags)
                    if method.Name=='Tick' and len(method.GetParameters())==3)
        method.Invoke(pump,Array[Object]([Int32(submissions),Int32(inspections),Int32(4096)]))

    def test_indexed_hits_finish_with_no_road_submission_budget(self):
        pump,driver,queue,index=self.indexed_pump(32,())
        self.tick_pump(pump,0,0)
        self.assertEqual(self.call(pump,'get_Resolved'),0)
        self.call(driver,'BeginTick',Int32(1000000))
        self.tick_pump(pump,0,0)
        self.assertTrue(self.call(pump,'get_Finished'))
        self.assertEqual((self.call(pump,'get_Resolved'),self.call(index,'get_Reused'),
                          self.call(queue,'get_SubmittedRoads')),(32,32,0))

    def test_indexed_hits_advance_while_road_capacity_is_full(self):
        pump,driver,queue,index=self.indexed_pump(32,(0,31))
        self.call(driver,'BeginTick',Int32(1000000))
        self.tick_pump(pump,1,2)
        self.assertFalse(self.call(pump,'get_Finished'))
        self.assertEqual((self.call(pump,'get_Resolved'),self.call(index,'get_Reused'),
                          self.call(queue,'get_SubmittedRoads')),(30,30,1))
        waiting=pump.GetType().GetField('needsRoad',self.flags).GetValue(pump)
        self.assertEqual(self.call(waiting,'get_Count'),1)
        self.call(pump,'Cancel')
        self.assertTrue(self.call(pump,'get_Finished'))
        self.assertEqual((self.call(waiting,'get_Count'),self.call(queue,'get_SubmittedRoads')),(0,1))


if __name__=='__main__':
    unittest.main()
