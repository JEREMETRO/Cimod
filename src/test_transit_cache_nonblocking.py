"""A simulation-thread setter must not wait behind the city/window cache lock."""
from pathlib import Path
import shutil,threading
from cim2_modifier import AssemblyEditor
ROOT=Path(__file__).resolve().parents[1];target=ROOT/'jobs/test_workspace/transit-cache/Assembly-CSharp.dll'
target.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(ROOT/'data/test_Assembly-CSharp.dll',target)
target.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
AssemblyEditor(target).patch_transit_options(transit_service_enabled=True)
import clr
from System import Int32,Int64,DateTime,Array
from System.Reflection import Assembly,BindingFlags
from System.Runtime.Serialization import FormatterServices
from System.Threading import Monitor
Assembly.LoadFrom(r'D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed\UnityEngine.dll')
game=Assembly.LoadFile(str(target));F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance
helper=game.GetType('CIM2ArrivalMargin');gate=helper.GetField('CacheGate',F).GetValue(None)
started=threading.Event();done=threading.Event();errors=[]
def change():
    started.set()
    try:helper.GetMethod('ChangedGraph',F).Invoke(None,None)
    except Exception as ex:errors.append(str(ex))
    finally:done.set()
thread=threading.Thread(target=change)
Monitor.Enter(gate)
try:
    thread.start();assert started.wait(2)
    returned=done.wait(.25)
finally:Monitor.Exit(gate);thread.join(2)
assert returned,'simulation graph setter blocked on the city-window cache gate'
assert not errors,errors
new=FormatterServices.GetUninitializedObject
def put(obj,name,value):
    t=obj.GetType()
    while t:
        f=t.GetField(name,F)
        if f is not None:f.SetValue(obj,value);return
        t=t.BaseType
    raise AssertionError(name)
state=new(game.GetType('GameState'));manager=new(game.GetType('TransportManager'));line=new(game.GetType('LineData'))
put(state,'m_simulationTime',DateTime(2013,6,5,8,0,0));put(state,'m_transportManager',manager);put(manager,'m_firstLine',line)
put(line,'m_gameState',state);put(line,'m_active',True);put(line,'m_complete',True)
put(line,'m_timeTables',Array.CreateInstance(game.GetType('LineData+TimeTable'),0))
window=helper.GetMethod('GetWindow',F);before=window.Invoke(None,[state,Int32(180),Int32(45)])
stop=new(game.GetType('LineData+Stop'))
helper.GetMethod('SetOffset',F).Invoke(None,[stop,Int64(12345)])
after=window.Invoke(None,[state,Int32(180),Int32(45)])
assert before==after,'learned stop timing needlessly rebuilt coarse whole-city availability'
print('simulation setter is nonblocking; learned timing retains coarse window cache')
