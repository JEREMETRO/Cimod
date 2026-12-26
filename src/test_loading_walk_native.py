"""Compare isolated workers with the stock pedestrian layer in the candidate."""
import os
from pathlib import Path
import time
import unittest

import clr
from System import Array, Int32, Object, UInt32, UInt64
from System.Reflection import Assembly, BindingFlags
from System.Runtime.Serialization import FormatterServices


@unittest.skipUnless(os.environ.get('CIM2_REV8_SIMULATION_DLL'), 'set CIM2_REV8_SIMULATION_DLL to the frozen ON candidate')
class LoadingWalkNativeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        Assembly.LoadFile(str((Path(os.environ['CIM2_MANAGED_ROOT'])/'UnityEngine.dll').resolve()))
        cls.assembly = Assembly.LoadFile(str(Path(os.environ['CIM2_REV8_SIMULATION_DLL']).resolve()))
        cls.instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance

    def make(self, owner, *args):
        constructors = [ctor for ctor in owner.GetConstructors(self.instance)
                        if len(ctor.GetParameters()) == len(args)]
        self.assertEqual(len(constructors),1,str(owner))
        return constructors[0].Invoke(Array[Object](args))

    def invoke(self, target, name, *args):
        return target.GetType().GetMethod(name,self.instance).Invoke(target,Array[Object](args))

    def test_slow_loading_has_no_elapsed_time_ceiling(self):
        from System import Int64
        from System.Diagnostics import Stopwatch
        owner = self.assembly.GetType('CIM2WalkTiming')
        start = FormatterServices.GetUninitializedObject(self.assembly.GetType('CIM2WalkTiming+LoadingStartup'))
        test = owner.GetMethod('LoadingStalled', BindingFlags.Static | BindingFlags.NonPublic)
        freq = int(Stopwatch.Frequency)
        def stalled(now):
            return test.Invoke(None, Array[Object]([start, Int64(now*freq)]))
        for second in (1, 90, 600, 1800, 7200):
            start.GetType().GetField('LastProgress', self.instance).SetValue(start, Int64(second*freq))
            self.assertFalse(stalled(second))
        for _ in range(119):
            self.assertFalse(stalled(7300))
        self.assertTrue(stalled(7300))
        start.GetType().GetField('LastProgress', self.instance).SetValue(start, Int64(7301*freq))
        self.assertFalse(stalled(7301))

    def test_localized_load_counts(self):
        from System import Int64, Boolean
        owner = self.assembly.GetType('CIM2WalkTiming')
        caption = owner.GetMethod('LoadCaption', BindingFlags.Static | BindingFlags.NonPublic)
        def text(stage, en):
            return caption.Invoke(None, Array[Object]([Int32(stage), Int64(41843), Int64(104078), Boolean(en)]))
        self.assertIn('41,843 / 104,078', text(3, False))
        self.assertIn('41,843 / 104,078', text(3, True))
        self.assertNotIn('104,078', text(4, False))
        for en in (False, True):
            self.assertEqual(len(set(text(i,en) for i in range(1,6))),5)

    def test_loading_building_ticket_keeps_native_measurement_inputs(self):
        get=self.assembly.GetType
        driver=FormatterServices.GetUninitializedObject(get('CIM2WalkTiming+NativeLayerWalkDriver'))
        queue = driver.GetType().GetField('queue', self.instance)
        queue.SetValue(driver, FormatterServices.GetUninitializedObject(queue.FieldType))
        endpoint=get('CIM2WalkTiming+NativeLayerWalkDriver+End')
        start,end=self.make(endpoint),self.make(endpoint)
        access = next(m for m in driver.GetType().GetMethods(self.instance)
                      if m.Name == 'AccessTicket' and m.GetParameters().Length == 4)
        regular = access.Invoke(driver, Array[Object]([start, end, UInt64(757), False]))
        loading=self.invoke(driver,'LoadingBuildingTicket',start,end,UInt64(757))
        ticket=regular.GetType()
        self.assertTrue(ticket.GetField('LoadingBuilding').GetValue(loading))
        self.assertFalse(ticket.GetField('LoadingBuilding').GetValue(regular))
        for name in ('BlockAccess','Phase','Seed','Points'):
            field=ticket.GetField(name)
            self.assertEqual(field.GetValue(regular),field.GetValue(loading))
        for name in ('From','To'):
            field=ticket.GetField(name)
            self.assertTrue(Object.ReferenceEquals(field.GetValue(regular),field.GetValue(loading)))

    def test_capture_keeps_mixed_masks_order_and_both_directed_anchors(self):
        get = self.assembly.GetType
        uninitialized = FormatterServices.GetUninitializedObject
        action, layer, segment, manager = (get(name) for name in ('PathManager+PathFindAction',
            'PathManager+Layer','PathManager+Segment','PathManager'))
        road, road_segment, division, objects, world = (get(name) for name in (
            'RoadData','RoadPathSegment','MapDivision','ObjectManager','GameState'))
        capture_type, pool, work, progress = (get('CIM2WalkTiming+'+name) for name in (
            'LoadingRoadCapture','LoadingRoadPool','LoadingRoadWork','LoadingRoadPool+Progress'))
        def put(obj, name, value, owner=None):
            (owner or obj.GetType()).GetField(name,self.instance).SetValue(obj,value)
        def native_array(kind, values):
            value=Array.CreateInstance(kind,len(values))
            for i,item in enumerate(values):
                value.SetValue(item,i)
            return value
        mask=102400
        masks=(mask,mask,mask,mask,mask|4,98304,mask|8,mask,mask)
        links=((4,5),(6,), (4,None,5,8),(6,5), (0,5),(1,), (1,5), (), (1,))
        originals=[uninitialized(road_segment) for _ in links]
        roads=[uninitialized(road) for _ in range(5)]
        for i,(native,neighbors) in enumerate(zip(originals,links)):
            owner=roads[i//2]
            put(native,'m_road',owner,road_segment)
            if i!=8:  # A traversable segment discovered only through the original adjacency.
                put(owner,'m_walkSegmentA' if i%2==0 else 'm_walkSegmentB',native,road)
            for field,value in (('m_typeMask',UInt32(masks[i])),('m_length',UInt32(52000-i*1237)),
                                ('m_quality',UInt32(i*31)),('m_cost',UInt32((i*7)%11)),
                                ('m_connectedFrom',native_array(segment,[None if j is None else originals[j]
                                                                         for j in neighbors]))):
                put(native,field,value,segment)
        cell=uninitialized(division)
        put(cell,'m_largeObjects',native_array(get('ObjectData'),roads))
        put(cell,'m_largeObjectNum',Int32(len(roads)))
        divisions=Array.CreateInstance(division,1,1);divisions.SetValue(cell,0,0)
        owner=uninitialized(objects);put(owner,'m_divisions',divisions)
        game=uninitialized(world);put(game,'m_objectManager',owner)
        capture=self.make(capture_type,game)
        while not self.invoke(capture,'Advance',Int32(3),self.call_max_long()):
            pass
        by_segment=capture_type.GetField('Ids').GetValue(capture)
        nodes=capture_type.GetField('Nodes').GetValue(capture).ToArray()
        incoming=capture_type.GetField('Incoming').GetValue(capture).ToArray()
        node_ids=[int(by_segment[segment]) for segment in originals]
        self.assertEqual(len(nodes),len(originals))
        first=nodes[node_ids[2]].First
        self.assertEqual([int(incoming[i]) for i in range(first,first+4)],
                         [node_ids[4],-1,node_ids[5],node_ids[8]])
        native_layer=uninitialized(layer)
        put(native_layer,'m_priorityBuffer',Array.CreateInstance(segment,1024),layer)
        counts=self.make(progress,Int32(2),Int32(2))
        workers=self.make(pool,nodes,incoming,counts)
        self.assertTrue(self.invoke(workers,'Start'))
        try:
            for i,ends in enumerate(((0,1,2,3),(1,0,3,2),(2,3,0,1),(0,1,7,7),(4,6,2,3))*3):
                a,b,c,d=ends
                ao,bo,co,do=(1300+117*i,19000+417*i,24000-133*i,3400+1941*i)
                seed=UInt64(90811+i*10775)
                single_dest=c==d
                request=self.make(action,UInt32(0),UInt32(mask),UInt32(10),UInt32(10),
                    originals[a],Int32(ao),originals[c],Int32(co),originals[b],Int32(bo),
                    None if single_dest else originals[d],Int32(do),seed)
                self.assertEqual(action.GetField('m_requiredMask',self.instance).GetValue(request),0)
                self.assertEqual(action.GetField('m_groupPenalty',self.instance).GetValue(request),mask)
                manager.GetMethod('CIM2_TagWalkRequest').Invoke(None,Array[Object]([Int32(2),request]))
                self.invoke(request,'Execute',native_layer)
                baseline=action.GetField('m_result').GetValue(request)
                expected=[] if baseline is None else [int(by_segment[node]) for node in baseline]
                expected_state=2 if self.invoke(request,'CIM2_ConfirmedNoWalk') else 1
                ticket=self.make(work)
                for field,value in (('FromA',Int32(node_ids[a])),('FromB',Int32(node_ids[b])),
                    ('ToA',Int32(node_ids[c])),('ToB',Int32(-1 if single_dest else node_ids[d])),
                    ('FromOffsetA',Int32(ao)),('FromOffsetB',Int32(bo)),('ToOffsetA',Int32(co)),
                    ('ToOffsetB',Int32(do)),('Seed',seed)):
                    put(ticket,field,value,work)
                self.assertEqual(self.invoke(workers,'Submit',ticket),1)
                state,deadline=work.GetField('Result'),time.monotonic()+5
                while state.GetValue(ticket)==0 and time.monotonic()<deadline:
                    time.sleep(.002)
                path=work.GetField('Path').GetValue(ticket)
                self.assertEqual((int(state.GetValue(ticket)),[] if path is None else list(path)),
                                 (expected_state,expected))
                self.assertEqual(int(work.GetField('NativeLength').GetValue(ticket)),
                                 int(action.GetField('m_length').GetValue(request)))
        finally:
            self.invoke(workers,'Stop')

    @staticmethod
    def call_max_long():
        from System import Int64
        return Int64(Int64.MaxValue)

    def test_private_workers_match_sequential_actual_native_search(self):
        get = self.assembly.GetType
        manager,segment,action,layer = (get(name) for name in (
            'PathManager','PathManager+Segment','PathManager+PathFindAction','PathManager+Layer'))
        self.assertTrue(manager.GetMethod('CIM2_CanUseLoadingWalk').Invoke(None,None))
        node,work,pool,progress = (get('CIM2WalkTiming+'+name) for name in (
            'LoadingRoadNode','LoadingRoadWork','LoadingRoadPool','LoadingRoadPool+Progress'))
        neighbours=((),(0,), (0,), (1,2), ())
        lengths=(48000,35000,35000,71000,52000)
        live=[FormatterServices.GetUninitializedObject(get('RoadPathSegment')) for _ in neighbours]
        nodes=Array.CreateInstance(node,len(live))
        edges=[]
        for index,(incoming,length) in enumerate(zip(neighbours,lengths)):
            nodes.SetValue(self.make(node,UInt32(102400),UInt32(length),UInt32(0),UInt32(0),
                                     Int32(len(edges)),Int32(len(incoming))),index)
            edges.extend(incoming)
            linked=Array.CreateInstance(segment,len(incoming))
            for edge,parent in enumerate(incoming):
                linked.SetValue(live[parent],edge)
            for field,value in (('m_typeMask',UInt32(102400)),('m_length',UInt32(length)),
                                ('m_startOffset',Int32(9900+index)),
                                ('m_connectedFrom',linked)):
                segment.GetField(field,self.instance).SetValue(live[index],value)
        native_layer=FormatterServices.GetUninitializedObject(layer)
        layer.GetField('m_priorityBuffer',self.instance).SetValue(native_layer,Array.CreateInstance(segment,1024))
        counts=self.make(progress,Int32(2),Int32(2))
        workers=self.make(pool,nodes,Array[Int32](edges),counts)
        self.assertTrue(self.invoke(workers,'Start'))
        expected=[]
        tickets=[]
        try:
            for i in range(48):
                origin,destination=((0,3),(0,4),(0,1),(1,3))[i%4]
                start_offset,end_offset=1000+i*129,4100+i*13
                seed=UInt64(1337+i*173)
                native=self.make(action,UInt32(0),UInt32(102400),UInt32(10),UInt32(10),
                                 live[origin],Int32(start_offset),live[destination],Int32(end_offset),
                                 None,Int32(0),None,Int32(0),seed)
                manager.GetMethod('CIM2_TagWalkRequest').Invoke(None,Array[Object]([Int32(2),native]))
                self.invoke(native,'Execute',native_layer)
                stock=action.GetField('m_result').GetValue(native)
                path=[] if stock is None else [next(j for j,s in enumerate(live) if Object.ReferenceEquals(s,item))
                                             for item in stock]
                exhausted=bool(self.invoke(native,'CIM2_ConfirmedNoWalk'))
                expected.append((2 if exhausted else 1,path,int(action.GetField('m_length').GetValue(native))))
                ticket=self.make(work)
                for field,value in (('FromA',Int32(origin)),('FromB',Int32(-1)),('ToA',Int32(destination)),
                                    ('ToB',Int32(-1)),('FromOffsetA',Int32(start_offset)),
                                    ('ToOffsetA',Int32(end_offset)),('Seed',seed)):
                    work.GetField(field).SetValue(ticket,value)
                deadline=time.monotonic()+10
                admitted=self.invoke(workers,'Submit',ticket)
                while admitted==0 and time.monotonic()<deadline:
                    time.sleep(.002)
                    admitted=self.invoke(workers,'Submit',ticket)
                self.assertEqual(admitted,1)
                tickets.append(ticket)
            for ticket,row in zip(tickets,expected):
                deadline=time.monotonic()+10
                state=work.GetField('Result')
                while state.GetValue(ticket)==0 and time.monotonic()<deadline:
                    time.sleep(.002)
                path=work.GetField('Path').GetValue(ticket)
                self.assertEqual((int(state.GetValue(ticket)),[] if path is None else list(path),
                                  int(work.GetField('NativeLength').GetValue(ticket))),row)
            self.assertEqual(self.invoke(counts,'Snapshot')[0][3],len(tickets))
        finally:
            self.invoke(workers,'Stop')


if __name__=='__main__':
    unittest.main()
