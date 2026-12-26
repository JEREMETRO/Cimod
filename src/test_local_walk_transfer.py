"""Exercise local-transfer capture, physical enumeration and directed dominance on the built kernel."""
import os
from pathlib import Path
import unittest

import clr
from System import Activator, Array, Boolean, Int32, Int64, Object, Type, UInt32
from System.Reflection import Assembly, BindingFlags
from System.Reflection.Emit import DynamicMethod, OpCodes
from System.Runtime.Serialization import FormatterServices


class LocalTransferFixture:
    dll_variable = 'CIM2_LOCAL_TRANSFER_DLL'
    instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
    static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static

    @classmethod
    def setUpClass(cls):
        managed = Path(os.environ['CIM2_MANAGED_ROOT'])
        Assembly.LoadFile(str((managed / 'UnityEngine.dll').resolve()))
        cls.assembly = Assembly.LoadFile(str(Path(os.environ[cls.dll_variable]).resolve()))
        cls.helper = cls.assembly.GetType('CIM2WalkTiming', True)

    def typ(self, name):
        return self.assembly.GetType(name, True)

    def blank(self, name):
        return FormatterServices.GetUninitializedObject(self.typ(name))

    def array(self, name, values):
        result = Array.CreateInstance(self.typ(name), len(values))
        for i, value in enumerate(values):
            result.SetValue(value, i)
        return result

    def field(self, obj, name):
        owner = obj.GetType()
        while owner is not None:
            field = owner.GetField(name, self.instance)
            if field is not None:
                return field
            owner = owner.BaseType
        self.fail(name)

    def put(self, obj, **fields):
        for name, value in fields.items():
            self.field(obj, name).SetValue(obj, value)
        return obj

    def read(self, obj, name):
        return self.field(obj, name).GetValue(obj)

    def construct(self, name, *args):
        typ = self.typ(name)
        ctor = next(c for c in typ.GetConstructors(self.instance) if c.GetParameters().Length == len(args))
        return ctor.Invoke(Array[Object](args))

    def call(self, obj, name, *args):
        params = Array[Object](args)
        return obj.GetType().GetMethod(name, self.instance).Invoke(obj, params), params

    def type_object(self):
        return self.put(self.blank('VehicleTypeObject'), m_stopCatchmentRule=Int32(100))

    def station(self, metres, waypoint=False):
        prefab = self.put(self.blank('StopObject'), m_catchmentArea=Int32(metres),
                          m_types=self.array('VehicleTypeObject', [self.type_object()]), m_waypoint=Boolean(waypoint))
        return self.put(self.blank('StopData'), m_prefabObject=prefab)

    def line(self, points, active=True):
        line = self.put(self.blank('LineData'), m_gameState=self.world, m_active=Boolean(active),
                        m_complete=Boolean(True), m_type=self.type_object())
        records = []
        for i, point in enumerate(points):
            segment = self.put(self.blank('TransportPathSegment'), m_line=line, m_stopIndex=Int32(i))
            records.append(self.put(self.blank('LineData+Stop'), m_line=line, m_stop=point, m_segment=segment))
        return self.put(line, m_stops=self.array('LineData+Stop', records))

    def scan(self, lines):
        layout = self.construct('CIM2WalkTiming+LocalTransferLayout', self.world)
        for line in lines:
            for i in range(self.read(line, 'm_stops').Length):
                self.call(layout, 'AddSlot', line, Int32(i))
        cursor = self.call(layout, 'CreateCursor')[0]
        result = []
        for _ in range(10000):
            more, args = self.call(cursor, 'Step', None)
            if not more:
                return result
            if args[0] is not None:
                result.append(args[0])
        self.fail('local cursor did not finish')

    def property(self, pair, name):
        return self.call(pair, 'get_'+name)[0]

    def pair(self, pairs, source, target):
        matching = [pair for pair in pairs if Object.ReferenceEquals(self.property(pair, 'Source'), source)
                    and Object.ReferenceEquals(self.property(pair, 'Target'), target)]
        self.assertEqual(len(matching), 1)
        return matching[0]

    def candidate(self, pair, source=0, target=0):
        ok, args = self.call(pair, 'TryGetCandidate', Int32(source), Int32(target), None)
        self.assertTrue(ok)
        return args[2]

    def setUp(self):
        self.world = self.blank('GameState')

    def station_graph(self):
        a = [self.station(80) for _ in range(3)]
        b = [self.station(80) for _ in range(3)]
        first, second = self.line(a), self.line(b)
        self.put(first, m_nextLine=second)
        manager = self.put(self.blank("TransportManager"), m_firstLine=first)
        self.put(self.world, m_transportManager=manager)
        a0, a1, _ = [self.read(stop, "m_segment") for stop in self.read(first, "m_stops")]
        _, b1, _ = [self.read(stop, "m_segment") for stop in self.read(second, "m_stops")]
        self.put(a0, m_connectedTo=self.array("PathManager+Segment", [a1]),
                 m_cLenTo=Array[UInt32]([UInt32(764)]))
        self.put(a1, m_connectedFrom=self.array("PathManager+Segment", [a0]),
                 m_cLenFrom=Array[UInt32]([UInt32(764)]))
        owner = self.typ("CIM2WalkTiming+WalkTopologyPreparation")
        construct = next(c for c in owner.GetConstructors(self.instance)
                         if c.GetParameters().Length == 3 and c.GetParameters()[2].ParameterType == clr.GetClrType(Boolean))
        topology = construct.Invoke(Array[Object]([self.world, Int32(71), Boolean(True)]))
        for _ in range(200):
            if self.call(topology, "Step", Int32(24), Int64(Int64.MaxValue))[0]:
                break
        else:
            self.fail("local transfer layout did not finish")
        self.assertFalse(self.call(topology, "get_Failed")[0])
        layout = self.call(topology, "get_Planning")[0]
        generation = self.call(topology, "get_Generation")[0]
        forward = self.call(layout, "Links", Int32(0), Boolean(False))[0]
        reverse = self.call(layout, "Links", Int32(4), Boolean(True))[0]
        self.assertTrue(Object.ReferenceEquals(forward[0], a1))
        self.assertEqual(self.read(a0, "m_connectedTo").Length, 1)
        self.assertEqual(self.read(a1, "m_connectedFrom").Length, 1)
        out_slot = next(i for i,n in enumerate(forward) if Object.ReferenceEquals(n,b1))
        arc = self.call(layout, "Arc", Int32(0), Int32(out_slot), Boolean(False))[0]
        return topology, generation, layout, a0, a1, b1, arc


@unittest.skipUnless(os.environ.get('CIM2_LOCAL_TRANSFER_DLL'), 'set CIM2_LOCAL_TRANSFER_DLL to a frozen candidate')
class LocalTransferTests(LocalTransferFixture, unittest.TestCase):
    def test_real_native_slots_skip_waypoints_and_terminal_roles(self):
        a, shared, b, c, upper1, upper2, fake = [self.station(80) for _ in range(7)]
        waypoint = self.station(80, waypoint=True)
        depot = self.blank('DepotData')
        first = self.line([depot, a, waypoint, shared, b, depot, upper1, upper2])
        second = self.line([depot, c, shared, a])
        pairs = self.scan([first, second, self.line([depot, fake, b], active=False)])
        sources = [self.property(p, 'Source') for p in pairs]
        targets = [self.property(p, 'Target') for p in pairs]
        for invalid in (waypoint, depot, fake):
            self.assertFalse(any(Object.ReferenceEquals(invalid, e) for e in sources + targets))
        self.assertFalse(any(Object.ReferenceEquals(upper1, e) for e in sources))
        self.assertFalse(any(Object.ReferenceEquals(upper2, e) for e in targets))
        cross = self.pair(pairs, shared, c)
        self.assertEqual(self.property(cross, 'SourceCount'), 2)
        self.assertEqual(self.property(cross, 'TargetCount'), 1)
        candidate = self.candidate(cross)
        from_, to = self.read(candidate, 'From'), self.read(candidate, 'To')
        self.assertEqual(self.read(from_, 'Slot'), 3)
        self.assertEqual(self.read(self.read(from_, 'ArriveSegment'), 'm_stopIndex'), 2)
        self.assertEqual(self.read(self.read(to, 'DepartSegment'), 'm_stopIndex'), 1)
        same = self.pair(pairs, shared, shared)
        self.assertFalse(self.call(same, 'TryGetCandidate', Int32(0), Int32(0), None)[0])
        self.assertTrue(self.call(same, 'TryGetCandidate', Int32(0), Int32(1), None)[0])

    def test_strict_limit_and_directional_ties(self):
        a = [self.station(80) for _ in range(6)]
        b = [self.station(120) for _ in range(6)]
        pairs = self.scan([self.line(a), self.line(b)])
        candidate = self.candidate(self.pair(pairs, a[3], b[2]))
        expected = [(a[2], b[2], True), (a[4], b[2], False), (a[3], b[1], True), (a[3], b[3], False)]
        for i, (source, target, preceding) in enumerate(expected):
            dep = self.call(candidate, 'Dependency', Int32(i))[0]
            self.assertTrue(Object.ReferenceEquals(self.read(dep, 'From'), source))
            self.assertTrue(Object.ReferenceEquals(self.read(dep, 'To'), target))
            self.assertEqual(self.read(dep, 'Preceding'), preceding)
        evaluator = next(m for m in self.helper.GetMethods(self.static)
                         if m.Name == 'EvaluateLocalTransfer' and m.GetParameters().Length == 7)

        def decide(value, rivals=(UInt32.MaxValue,)*4):
            args = Array[Object]([candidate, UInt32(value), *(UInt32(v) for v in rivals), UInt32(0)])
            return evaluator.Invoke(None, args), args[6]

        self.assertEqual(decide(120*1024-1), (1, 120*1024-1))
        self.assertEqual(decide(120*1024), (4, 0))
        self.assertEqual(decide(4000, (4001,4000,4001,4000)), (1, 4000))
        self.assertEqual(decide(4000, (4000,4001,4001,4001)), (4, 0))
        self.assertEqual(decide(4000, (4001,4001,4000,4001)), (4, 0))
        self.assertEqual(decide(4000, (4001,3999,4001,4001)), (4, 0))

    def attach_bounded_road(self, stop, x):
        geometry = self.blank('RoadSegmentData')
        for i in range(4):
            point = self.construct('FixedVector3D', Int32(1024*x+4096*i), Int32(0), Int32(0))
            self.put(geometry, **{'m_v'+str(i+1): point})
        road = self.put(self.blank('RoadData'), m_type=self.blank('RoadType'),
                        m_segments=self.array('RoadSegmentData', [geometry]))
        self.put(road, m_walkSegmentA=self.put(self.blank('RoadPathSegment'), m_road=road),
                 m_walkSegmentB=self.put(self.blank('RoadPathSegment'), m_road=road))
        self.put(stop, m_parent=road)

    def test_station_coverage_grid_uses_both_radii_and_station_centres(self):
        start, source, far, wide, unknown, elevated, terminal = [self.station(v) for v in (80,80,80,450,80,80,80)]
        for point, x, y in ((far,1400,0),(wide,400,0),(unknown,30,0),(elevated,0,1400)):
            self.put(point,m_position=self.construct('FixedVector3D',Int32(1024*x),Int32(1024*y),Int32(0)))
        # Coverage uses station positions even when road anchors are unknown
        # or far from the station centre.
        self.attach_bounded_road(source,0)
        self.attach_bounded_road(wide,1800)
        pairs = self.scan([self.line([start,source]),self.line([far,wide,unknown,elevated,terminal])])
        self.assertFalse(any(Object.ReferenceEquals(self.property(p,'Source'), source) and
                             Object.ReferenceEquals(self.property(p,'Target'), far) for p in pairs))
        self.pair(pairs,source,wide)
        self.pair(pairs,source,unknown)
        self.assertFalse(any(Object.ReferenceEquals(self.property(p,'Source'),source) and
                             Object.ReferenceEquals(self.property(p,'Target'),elevated) for p in pairs))

    def test_native_coverage_uses_inclusive_center_and_exclusive_xyz_radius(self):
        point = self.typ('CIM2WalkTiming+LocalTransferPoint')
        coverage = point.GetMethod('WithinCoverage',self.static)
        def vector(x,y,z):
            return self.construct('FixedVector3D',Int32(x),Int32(y),Int32(z))
        def within(first,second,radius):
            return coverage.Invoke(None,Array[Object]([first,second,Int32(radius)]))
        origin = vector(0,0,0)
        self.assertTrue(within(origin,origin,10))
        self.assertTrue(within(origin,vector(5,5,5),10))
        self.assertFalse(within(origin,vector(6,0,8),10))
        self.assertFalse(within(origin,vector(6,6,6),10))
        self.assertFalse(within(origin,vector(int(Int32.MaxValue),int(Int32.MaxValue),int(Int32.MaxValue)),int(Int32.MaxValue)))
        self.assertFalse(within(vector(int(Int32.MinValue),0,0),vector(int(Int32.MaxValue),0,0),int(Int32.MaxValue)))
        self.assertFalse(within(origin,origin,0))
    def test_coverage_matches_native_get_stops_global_and_local_thresholds(self):
        source, origin, target, terminal = [self.station(80) for _ in range(4)]
        first, second = self.line([source,origin]), self.line([target,terminal])
        row = self.read(second,'m_stops')[0]
        grid = Array.CreateInstance(self.typ('LineData+Stop'),64,64)
        grid.SetValue(row,32,32)
        manager = self.put(self.blank('TransportManager'),m_gameState=self.world,m_stops=grid)
        start = self.construct('FixedVector3D',Int32(0),Int32(0),Int32(0))
        radius = int(self.call(self.read(target,'m_prefabObject'),'GetCatchmentArea')[0])

        def present(pairs):
            return any(Object.ReferenceEquals(self.property(pair,'Source'),origin) and
                       Object.ReferenceEquals(self.property(pair,'Target'),target) for pair in pairs)

        for global_limit, distance, expected in ((radius*2,radius-1,True),(radius*2,radius,False),
                                                 (radius//2,radius//2-1,True),(radius//2,radius//2,False)):
            self.put(self.world,m_maxCatchmentArea=Int32(global_limit))
            self.put(target,m_position=self.construct('FixedVector3D',Int32(0),Int32(distance),Int32(0)))
            native, _ = self.call(manager,'GetStops',start,Int32(radius),Int32(0))
            self.assertEqual(native is not None,expected)
            self.assertEqual(present(self.scan([first,second])),expected)
        self.put(self.world,m_maxCatchmentArea=Int32(0))
        self.assertTrue(present(self.scan([first,second])))

    def test_box_distance_preserves_boundaries_unknowns_and_extreme_coordinates(self):
        kind = self.typ('CIM2WalkTiming+LocalTransferBounds')

        def box(x,z,known=True):
            return self.put(Activator.CreateInstance(kind),Known=Boolean(known),
                            MinX=Int32(x),MaxX=Int32(x),MinZ=Int32(z),MaxZ=Int32(z))

        def outside(first,second,radius):
            result = self.call(first,'Outside',second,Int32(radius))[0]
            self.assertEqual(result,self.call(second,'Outside',first,Int32(radius))[0])
            return result

        origin = box(0,0)
        self.assertFalse(outside(origin,box(6,8),10))
        self.assertFalse(outside(origin,box(5,8),10))
        self.assertFalse(outside(origin,box(7,8),10))
        self.assertTrue(outside(origin,box(8,8),10))
        self.assertFalse(outside(origin,box(8,8,False),10))
        self.assertFalse(outside(origin,box(0,0),0))
        limit = int(Int32.MaxValue)
        lower = int(Int32.MinValue)
        self.assertTrue(outside(box(lower,lower),box(limit,limit),limit))
        self.assertTrue(outside(origin,box(limit,limit),limit))
        self.assertFalse(outside(origin,box(limit,0),limit))

    def test_far_adjacent_rival_is_omitted_and_rebuilt_after_road_change(self):
        a = [self.station(radius) for radius in (80,2000,80,80)]
        b = [self.station(80) for _ in range(3)]
        first, second = self.line(a), self.line(b)
        for stop, x in ((a[2],0),(b[0],0),(a[1],1400)):
            self.attach_bounded_road(stop,x)
        self.put(first,m_nextLine=second)
        self.put(self.world,m_transportManager=self.put(self.blank('TransportManager'),m_firstLine=first))

        def candidate():
            pairs = self.scan([first,second])
            return self.candidate(self.pair(pairs,a[2],b[0]))

        initial = candidate()
        topology = self.construct('CIM2WalkTiming+WalkTopologyPreparation',self.world,Int32(71),Boolean(True))
        old = self.call(initial,'Dependency',Int32(0))[0]
        self.assertIsNone(self.read(old,'From'))
        self.assertEqual(self.call(topology,'RegisterDependency',initial,Int32(0))[0],-1)
        unknown = self.call(initial,'Dependency',Int32(1))[0]
        self.assertTrue(Object.ReferenceEquals(self.read(unknown,'From'),a[3]))
        self.assertGreaterEqual(self.call(topology,'RegisterDependency',initial,Int32(1))[0],0)

        self.attach_bounded_road(a[1],0)
        rebuilt = candidate()
        closer = self.call(rebuilt,'Dependency',Int32(0))[0]
        self.assertTrue(Object.ReferenceEquals(self.read(closer,'From'),a[1]))
        self.assertGreaterEqual(self.call(topology,'RegisterDependency',rebuilt,Int32(0))[0],0)
        self.assertIsNone(self.read(self.call(initial,'Dependency',Int32(0))[0],'From'))

    def test_missing_native_comparison_remains_pending(self):
        a = [self.station(80) for _ in range(4)]
        b = [self.station(80) for _ in range(3)]
        candidate = self.candidate(self.pair(self.scan([self.line(a), self.line(b)]), a[2], b[0]))
        # Real typed delegate. Return the main pair and its same-source successor
        # as reachable, and report Pending for different source anchor reads.
        stop, unsigned = self.typ('IStopData'), clr.GetClrType(UInt32)
        reader = DynamicMethod('PendingRival', clr.GetClrType(Int32),
                               Array[Type]([stop, stop, stop, unsigned.MakeByRefType()]))
        il = reader.GetILGenerator()
        il.Emit(OpCodes.Ldarg_3)
        il.Emit(OpCodes.Ldc_I4, Int32(4000))
        il.Emit(OpCodes.Stind_I4)
        il.Emit(OpCodes.Ldarg_0)
        il.Emit(OpCodes.Ldarg_1)
        il.Emit(OpCodes.Ceq)
        il.Emit(OpCodes.Ret)
        delegate = reader.CreateDelegate(self.typ('CIM2WalkTiming+LocalTransferDistance'), a[2])
        evaluator = next(m for m in self.helper.GetMethods(self.static)
                         if m.Name == 'EvaluateLocalTransfer' and m.GetParameters().Length == 3)
        args = Array[Object]([candidate, delegate, UInt32(0)])
        self.assertEqual(evaluator.Invoke(None, args), 0)
        self.assertEqual(args[2], 0)


    def test_store_links_preserve_native_slots_and_share_pending_directed_measurements(self):
        topology, generation, layout, a0, a1, b1, arc = self.station_graph()
        reverse = self.call(layout, "Links", Int32(4), Boolean(True))[0]
        in_slot = next(i for i,n in enumerate(reverse) if Object.ReferenceEquals(n,a0))
        reciprocal = self.call(layout, "Arc", Int32(4), Int32(in_slot), Boolean(True))[0]
        self.assertTrue(Object.ReferenceEquals(arc, reciprocal))
        self.assertEqual(self.call(topology, "get_RequiredNativePairs")[0], 0)

        def read_arc(edge):
            value, args = self.call(generation, "ReadPlanningArc", self.world, Int32(71), edge, Int64(0), Int32(-1), UInt32(0))
            return value, args[4], args[5]

        continuation = self.call(layout, "Arc", Int32(0), Int32(0), Boolean(False))[0]
        self.assertEqual(read_arc(continuation), (1,-1,764))
        main = self.read(arc, "Pair")
        next_source = self.read(arc, "NextSource")
        prior_target = self.read(arc, "PreviousTarget")
        self.assertEqual(read_arc(arc), (0,main,0))
        self.call(generation, "Resolve", Int32(main), UInt32(6000))
        self.assertEqual(read_arc(reciprocal), (0,next_source,0))
        self.call(generation, "NoAnchor", Int32(next_source))
        self.assertEqual(read_arc(arc), (0,prior_target,0))
        self.call(generation, "Resolve", Int32(prior_target), UInt32(6010))
        self.assertEqual(read_arc(arc), (1,-1,12000))
        self.assertEqual(read_arc(reciprocal), (1,-1,12000))


if __name__ == '__main__':
    unittest.main()
