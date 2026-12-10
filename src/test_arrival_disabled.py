"""Disabled filter retains complete native output, cleanup and ready signaling."""
from pathlib import Path
import shutil
from cim2_modifier import AssemblyEditor
ROOT=Path(__file__).resolve().parents[1]
target=ROOT/'jobs/test_workspace/arrival-disabled/Assembly-CSharp.dll'
target.parent.mkdir(parents=True,exist_ok=True)
shutil.copy2(ROOT/'data/test_Assembly-CSharp.dll',target)
target.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
AssemblyEditor(target).patch_daily_plan_schedule(transit_service_enabled=False)
import clr
from System import Array, Int32
from System.Reflection import Assembly, BindingFlags
from System.Runtime.Serialization import FormatterServices
Assembly.LoadFrom(r'D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed\UnityEngine.dll')
a=Assembly.LoadFile(str(target));flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic
new=FormatterServices.GetUninitializedObject
sg=a.GetType('PathManager+Segment');tr=a.GetType('TransportPathSegment')
act=a.GetType('PathManager+PathFindAction');it=a.GetType('PathManager+PathFindAction+SegmentItem')
t=new(tr);task=new(act);context=new(a.GetType('PathManager+Layer'))
def put(obj,name,value):
    tp=obj.GetType()
    while tp:
        field=tp.GetField(name,flags)
        if field is not None:field.SetValue(obj,value);return
        tp=tp.BaseType
    raise AssertionError(name)
item=new(it);put(item,'m_segment',t);put(item,'m_offset',Int32(0))
items=Array.CreateInstance(it,1);items.SetValue(item,0)
put(task,'m_startSegments',items);put(task,'m_endSegments',items)
put(context,'m_priorityBuffer',Array.CreateInstance(sg,1024))
act.GetMethod('Execute',flags).Invoke(task,[context])
assert list(act.GetField('m_result',flags).GetValue(task))==[t] # no line/table/offset metadata
assert act.GetField('m_startSegments',flags).GetValue(task) is None
assert act.GetField('m_endSegments',flags).GetValue(task) is None
assert task.GetType().BaseType.GetField('m_ready',flags).GetValue(task)
assert sg.GetField('m_tempPathNext',flags).GetValue(t) is None
print('disabled complete native search preserves result, arrays cleanup and ready signal')
