"""Run original pedestrian searches through a reversible native graph edit."""

import os
import unittest

import clr
from System import Array, Int32, Object, UInt32, UInt64
from System.Reflection import BindingFlags
from System.Runtime.Serialization import FormatterServices
import test_loading_walk_native as fixtures


@unittest.skipUnless(os.environ.get('CIM2_REV8_SIMULATION_DLL'), 'set the committed candidate')
class NativeBuildingEditTest(unittest.TestCase):
    setUpClass = classmethod(fixtures.LoadingWalkNativeTests.setUpClass.__func__)
    make = fixtures.LoadingWalkNativeTests.make
    invoke = fixtures.LoadingWalkNativeTests.invoke

    def test_native_join_and_removal_change_actual_search(self):
        get = self.assembly.GetType
        action, segment, layer = (get('PathManager+'+n) for n in ('PathFindAction','Segment','Layer'))
        add, remove = (get('PathManager+'+n) for n in ('AddSegmentAction','RemoveSegmentAction'))
        path_manager = get('PathManager')
        timed = get('CIM2WalkTiming')
        static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
        uninitialized = FormatterServices.GetUninitializedObject
        nodes = [uninitialized(get('RoadPathSegment')) for _ in range(4)]
        manager = uninitialized(path_manager)
        worker = uninitialized(layer)

        def put(owner, obj, field, value):
            owner.GetField(field, self.instance).SetValue(obj, value)

        def call(owner, method, *values):
            return owner.GetMethod(method, static).Invoke(None, Array[Object](values))

        def adj(links):
            value = Array.CreateInstance(segment, len(links))
            for i, index in enumerate(links):
                value.SetValue(nodes[index], i)
            return value

        for index, node in enumerate(nodes):
            for field, val in (('m_typeMask', UInt32(102400)), ('m_length', UInt32(100000 if index == 1 else 52000)),
                               ('m_quality', UInt32(0)), ('m_cost', UInt32(0))):
                put(segment, node, field, val)
        put(layer, worker, 'm_priorityBuffer', Array.CreateInstance(segment, 1024))

        def links(index, inputs):
            node = nodes[index]
            def mutate(kind):
                ctor = next(c for c in kind.GetConstructors(self.instance)
                            if c.GetParameters()[0].ParameterType == segment)
                edit = ctor.Invoke(Array[Object]([node]))
                call(timed, 'TrackRoadEdit', manager, edit)
                try:
                    self.invoke(edit, 'Execute', worker)
                finally:
                    call(timed, 'EndRoadEdit', edit)
            mutate(remove)
            put(segment, node, 'm_connectedFrom', adj(inputs))
            mutate(add)

        def route(destination):
            ticket = self.make(action, UInt32(0), UInt32(102400), UInt32(10), UInt32(10),
                               nodes[0], Int32(1000), nodes[destination], Int32(3000), None, Int32(0),
                               None, Int32(0), UInt64(1337))
            call(path_manager, 'CIM2_TagWalkRequest', Int32(2), ticket)
            self.invoke(ticket, 'Execute', worker)
            result = action.GetField('m_result', self.instance).GetValue(ticket)
            return (bool(self.invoke(ticket, 'CIM2_ConfirmedNoWalk')), [] if result is None else
                    [next(i for i, node in enumerate(nodes) if Object.ReferenceEquals(node, item))
                     for item in result], int(action.GetField('m_length', self.instance).GetValue(ticket)))

        links(1, (0,))
        links(2, (0, 1))
        old_short = route(2)
        self.assertTrue(route(3)[0])
        self.assertFalse(old_short[0])
        epoch = call(timed, 'Epoch')
        links(3, (0,))
        links(2, (1,))
        self.assertGreater(call(timed, 'Epoch'), epoch)
        self.assertFalse(route(3)[0])
        longer = route(2)
        self.assertFalse(longer[0])
        self.assertGreater(longer[2], old_short[2])
        self.assertIn(1, longer[1])


if __name__ == '__main__':
    unittest.main()
