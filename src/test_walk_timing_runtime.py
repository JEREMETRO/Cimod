"""Exercise the installed walk module on an empty real game assembly."""
from pathlib import Path
import tempfile
import unittest

import clr
import System
from System.Reflection import Assembly, BindingFlags
from System.Runtime.Serialization import FormatterServices

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from walk_timing_patch import install_walk_timing


class WalkTimingRuntimeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        unity = ROOT / 'data/UnityEngine.dll'
        if not unity.exists():
            unity = Path(r'D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed/UnityEngine.dll')
        Assembly.LoadFile(str(unity))
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'walk.dll'
            native = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
            try:
                install_walk_timing(native.MainModule)
                native.Write(str(path))
            finally:
                native.Dispose()
            cls.assembly = Assembly.Load(System.Array[System.Byte](path.read_bytes()))
        cls.helper = cls.assembly.GetType('CIM2WalkTiming')

    def invoke(self, name, *args):
        values = System.Array[System.Object](list(args))
        result = self.helper.GetMethod(name).Invoke(None, values)
        return result, values

    def make(self, name):
        return FormatterServices.GetUninitializedObject(self.assembly.GetType(name))

    def world(self):
        state = self.make('GameState')
        flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        field = state.GetType().GetField('m_transportManager', flags)
        field.SetValue(state, FormatterServices.GetUninitializedObject(field.FieldType))
        return state

    def test_offline_empty_and_retired(self):
        world = self.world()
        handle, _ = self.invoke('BeginOfflineWalkTiming', world)
        self.assertEqual(self.invoke('InspectStatus', handle, world)[0], 1)
        self.assertIsNone(self.invoke('TakeOfflineWalkAction', handle)[0])
        self.invoke('EndOfflineWalkTiming', handle)
        self.assertEqual(self.invoke('InspectStatus', handle, world)[0], 2)

    def test_live_empty_wake_cancel_and_edit(self):
        world = self.world()
        kept = self.make('PathManager+PathFindAction')
        cancelled = self.make('PathManager+PathFindAction')
        self.assertTrue(self.invoke('Hold', world, kept, None)[0])
        self.assertTrue(self.invoke('Hold', world, cancelled, None)[0])
        self.invoke('Forget', cancelled)
        self.invoke('Frame', world)
        handle = self.invoke('GameWalkHandle', world)[0]
        self.assertIsNotNone(handle)
        action, values = self.invoke('TakeWake', world, False)
        self.assertEqual(action, kept)
        self.assertTrue(values[1])
        self.assertIsNone(self.invoke('TakeWake', world, False)[0])
        self.invoke('InvalidateWalkRoads')
        self.assertEqual(self.invoke('InspectStatus', handle, world)[0], 2)
        self.invoke('Frame', world)
        replacement = self.invoke('GameWalkHandle', world)[0]
        self.assertIsNotNone(replacement)
        self.invoke('WorldEnded', world)
        self.assertEqual(self.invoke('InspectStatus', replacement, world)[0], 2)

    def test_unpublished_preview_lane_writes_do_not_retire_the_world(self):
        world = self.world()
        self.invoke('Frame', world)
        handle = self.invoke('GameWalkHandle', world)[0]
        preview = self.make('RoadData')
        flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        lane_field = preview.GetType().GetField('m_lanes', flags)
        lane_type = lane_field.FieldType.GetElementType()
        lanes = System.Array.CreateInstance(lane_type, 1)
        first = FormatterServices.GetUninitializedObject(lane_type)
        lanes.SetValue(first, 0)
        lane_field.SetValue(preview, lanes)
        # Geometry previews from the road tool, icons, asset browser or thumbnails
        # all lack a self-owned native pedestrian segment.
        segment = self.make('RoadPathSegment')
        road_field = segment.GetType().GetField('m_road', flags)
        road_field.SetValue(segment, self.make('RoadData'))
        preview.GetType().GetField('m_walkSegmentA', flags).SetValue(preview, segment)
        snapshot = self.invoke('CaptureLanes', preview)[0]
        self.assertIsNone(snapshot)
        length = lane_type.GetField('m_length', flags)
        length.SetValue(first, System.Int32(101))
        self.invoke('FinishLanes', preview, snapshot)
        self.assertEqual(self.invoke('InspectStatus', handle, world)[0], 1)
        road_field.SetValue(segment, preview)
        snapshot = self.invoke('CaptureLanes', preview)[0]
        self.assertIsNotNone(snapshot)
        self.invoke('FinishLanes', preview, snapshot)
        self.assertEqual(self.invoke('InspectStatus', handle, world)[0], 1)
        length.SetValue(first, System.Int32(102))
        self.invoke('FinishLanes', preview, snapshot)
        self.assertEqual(self.invoke('InspectStatus', handle, world)[0], 2)
        self.invoke('WorldEnded', world)

    def test_only_exhausted_native_frontier_certifies_no_path(self):
        flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        road = self.assembly.GetType('RoadPathSegment')
        segment = self.assembly.GetType('PathManager+Segment')
        action = self.assembly.GetType('PathManager+PathFindAction')
        empty = FormatterServices.GetUninitializedObject(action)
        proof = action.GetMethod('CIM2_ConfirmedNoWalk')
        self.assertFalse(proof.Invoke(empty, None))
        start, end = (FormatterServices.GetUninitializedObject(road) for _ in range(2))
        for node in (start, end):
            for name in ('m_connectedTo', 'm_connectedFrom'):
                segment.GetField(name, flags).SetValue(node, System.Array.CreateInstance(segment, 0))
        layer = self.make('PathManager+Layer')
        layer.GetType().GetField('m_priorityBuffer', flags).SetValue(layer, System.Array.CreateInstance(segment, 1024))
        args = System.Array[System.Object]([*[System.UInt32(0)]*4, start, System.Int32(0), end, System.Int32(0),
                                          None, System.Int32(0), None, System.Int32(0), System.UInt64(1337)])
        ctor = next(c for c in action.GetConstructors(flags) if len(c.GetParameters())==len(args))
        request = ctor.Invoke(args)
        tag = self.assembly.GetType('PathManager').GetMethod('CIM2_TagWalkRequest')
        tag.Invoke(None, System.Array[System.Object]([System.Int32(2), request]))
        action.GetMethod('Execute', flags).Invoke(request, System.Array[System.Object]([layer]))
        self.assertIsNone(action.GetField('m_result', flags).GetValue(request))
        self.assertTrue(proof.Invoke(request, None))
        tag.Invoke(None, System.Array[System.Object]([System.Int32(3), request]))
        self.assertFalse(proof.Invoke(request, None))


if __name__ == '__main__':
    unittest.main()
