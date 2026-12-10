"""Run complete native Execute on a tiny graph, including queue cleanup."""
from pathlib import Path
import shutil
import clr
from System import Array, Int32, UInt32, DateTime
from System.Reflection import Assembly, BindingFlags
from System.Runtime.Serialization import FormatterServices
from cim2_modifier import AssemblyEditor

root = Path(__file__).resolve().parents[1]
target = root / 'jobs' / 'test_workspace' / 'PathExecution.dll'
shutil.copy2(root / 'data' / 'test_Assembly-CSharp.dll', target)
target.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
AssemblyEditor(target).patch_daily_plan_schedule(transit_service_enabled=True, max_lines=2)
Assembly.LoadFrom(r'D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed\UnityEngine.dll')
a = Assembly.LoadFile(str(target))
flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
new = FormatterServices.GetUninitializedObject
segment = a.GetType('PathManager+Segment')
transport = a.GetType('TransportPathSegment')
action = a.GetType('PathManager+PathFindAction')
item = a.GetType('PathManager+PathFindAction+SegmentItem')
layer = a.GetType('PathManager+Layer')
line_type = a.GetType('LineData')
state_type = a.GetType('GameState')

def put(obj, name, value):
    t = obj.GetType()
    while t is not None:
        f = t.GetField(name, flags)
        if f is not None:
            f.SetValue(obj, value)
            return
        t = t.BaseType
    raise AssertionError(name)

def items(nodes):
    result = Array.CreateInstance(item, len(nodes))
    for i, node in enumerate(nodes):
        entry = new(item)
        put(entry, 'm_segment', node)
        put(entry, 'm_offset', Int32(0))
        result.SetValue(entry, i)
    return result

def execute(starts, ends):
    task = new(action)
    put(task, 'm_startSegments', items(starts))
    put(task, 'm_endSegments', items(ends))
    context = new(layer)
    put(context, 'm_priorityBuffer', Array.CreateInstance(segment, 1024))
    action.GetMethod('Execute', flags).Invoke(task, [context])
    return action.GetField('m_result', flags).GetValue(task)

state = new(state_type)
put(state, 'm_simulationTime', DateTime(2026, 9, 21, 12, 0, 0))
line = new(line_type)
put(line, 'm_gameState', state)
closed = new(transport)
put(closed, 'm_line', line)
assert execute([], [closed]) is None
assert segment.GetField('m_tempPathNext', flags).GetValue(closed) is None
print('closed terminal rejected, queue drained and temporary fields cleaned')

road = new(segment)
result = execute([road], [road, closed])
assert result is not None and len(result) == 1 and result[0] == road
print('closed candidate skipped; alternative remains reachable')

start = new(segment)
shared = new(segment)
end = new(segment)
def connect(node, predecessor):
    links = Array.CreateInstance(segment, 1)
    links.SetValue(predecessor, 0)
    put(node, 'm_connectedFrom', links)
connect(shared, start)
connect(end, shared)
connect(closed, shared)
result = execute([start], [end, closed])
assert result is not None and list(result) == [start, shared, end]
print('closed route cannot occupy shared upstream nodes; open route selected')
