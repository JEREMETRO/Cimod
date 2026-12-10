"""Actual patched CLR regression for station arrival, not a Python replica."""
from pathlib import Path
import shutil
from cim2_modifier import AssemblyEditor
ROOT = Path(__file__).resolve().parents[1]
import sys,json,hashlib
from arrival_runtime_blob import SOURCE_SHA256
for name,digest in SOURCE_SHA256.items():
    assert hashlib.sha256((ROOT/'src/runtime'/name).read_bytes()).hexdigest()==digest, 'rebuild arrival template after editing C#'
existing=len(sys.argv)==3 and sys.argv[1]=='--existing'
repeat='--repeat' in sys.argv
transit_only='--transit-only' in sys.argv
TARGET = Path(sys.argv[2]).resolve() if existing else ROOT / ('jobs/test_workspace/arrival-transit-only/Assembly-CSharp.dll' if transit_only else ('jobs/test_workspace/arrival-repeat/Assembly-CSharp.dll' if repeat else 'jobs/test_workspace/arrival/Assembly-CSharp.dll'))
if not existing:
    TARGET.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', TARGET)
    TARGET.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
    if transit_only:
        AssemblyEditor(TARGET).patch_transit_options(transit_service_enabled=True,max_lines=2)
    else:
        AssemblyEditor(TARGET).patch_daily_plan_schedule(transit_service_enabled=True,max_lines=2)
    if repeat:AssemblyEditor(TARGET).patch_daily_plan_schedule(transit_service_enabled=True,max_lines=2)
import clr
from System import Array, Int32, Int64, UInt32, DateTime
from System.Reflection import Assembly, BindingFlags
from System.Runtime.Serialization import FormatterServices
Assembly.LoadFrom(r'D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed\UnityEngine.dll')
a = Assembly.LoadFile(str(TARGET))
helper = a.GetType('CIM2ArrivalMargin')
assert helper is not None, 'station-arrival margin runtime is absent'
flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
new = FormatterServices.GetUninitializedObject

def put(obj, name, value):
    t = obj.GetType()
    while t:
        f = t.GetField(name, flags)
        if f is not None:
            f.SetValue(obj, value)
            return
        t = t.BaseType
    raise AssertionError(name)

def arr(t, values):
    r = Array.CreateInstance(t, len(values))
    for i, v in enumerate(values): r.SetValue(v, i)
    return r

MIN = 600000000
lt = a.GetType('LineData'); st = a.GetType('LineData+Stop')
tt = a.GetType('LineData+TimeTable'); rt = a.GetType('LineData+TimeTableRow')
sg = a.GetType('PathManager+Segment'); tr = a.GetType('TransportPathSegment')
state = new(a.GetType('GameState'))
put(state, 'm_frameTimeSpan', Int32(1000000))
put(state, 'm_citizenSpeed', Int32(100))
now = DateTime(2026,9,21,22,0,0)
put(state, 'm_simulationTime', now)

def line(days, minutes, offsets):
    l = new(lt); table = new(tt)
    rows = []
    for minute in minutes:
        row = new(rt); put(row, 'm_departure', Int64(minute*MIN)); rows.append(row)
    put(table,'m_activeDays',Int32(days)); put(table,'m_rows',arr(rt,rows))
    put(l,'m_timeTables',arr(tt,[table])); put(l,'m_gameState',state)
    stops=[]
    for offset in offsets:
        stop=new(st); put(stop,'m_timeOffset',Int64(offset*MIN)); stops.append(stop)
    put(l,'m_stops',arr(st,stops))
    return l

def board(l, index, ticks):
    return bool(helper.GetMethod('CanBoard',flags).Invoke(None,[l,Int32(index),Int64(ticks),Int32(180),Int32(60)]))

l=line(2,[20*60,22*60],[0,30,60])
assert board(l,1,now.Ticks+20*MIN), 'exact 10-minute margin must pass after last departure'
assert not board(l,1,now.Ticks+20*MIN+1), 'one tick below margin must fail'
assert board(l,0,now.Ticks-10*MIN), 'zero offset at origin is legitimate'
assert not board(line(2,[22*60],[0,0,0]),2,now.Ticks-20*MIN), 'unprepared intermediate offset must fail'
sunday=line(1,[23*60+50],[0,40])
mon=DateTime(2026,9,21,0,20,0).Ticks
assert board(sunday,1,mon), 'Sunday service arrival on Monday must pass inclusive boundary'
assert not board(sunday,1,mon+1)
print('station boundaries, departed service, Sunday/Monday, unprepared offsets passed')

# Path estimate uses the actual negative start-offset encoding, not suffix cost.
act=a.GetType('PathManager+PathFindAction'); layer=a.GetType('PathManager+Layer')
it=a.GetType('PathManager+PathFindAction+SegmentItem')
def task(nodes, offset=0):
    v=new(act); entry=new(it)
    put(entry,'m_segment',nodes[0]); put(entry,'m_offset',Int32(offset))
    put(v,'m_startSegments',arr(it,[entry])); put(v,'m_result',arr(sg,nodes))
    return v

def transport(l,index):
    t=new(tr);put(t,'m_line',l);put(t,'m_groupObject',l);put(t,'m_stopIndex',Int32(index));return t

def failure(v):
    return int(helper.GetMethod('Failure',flags).Invoke(None,[v,Int32(180),Int32(60)]))

single=transport(line(2,[22*60+20],[0,10]),0)
assert failure(task([single],-384001))==-1  # 192,000 distance -> 10 min, margin=10 min
assert failure(task([single],-384003))==0  # one extra distance unit arrives late
first=transport(line(2,[22*60+10,22*60+20],[0,10]),0)
second=transport(line(2,[22*60+30],[0,10]),0)
assert failure(task([first,second]))==-1 # wait 10, ride 10, then margin=10
late=transport(line(2,[22*60+29],[0,10]),0)
assert failure(task([first,late]))==1, 'transfer must include waiting and riding'
# Staying on a vehicle does not trigger the margin again at each intermediate stop.
through=line(2,[22*60+10],[0,10,20])
assert failure(task([transport(through,0),transport(through,1)]))==-1
print('negative origin offset, accumulated waiting/riding, every boarding, same-line continuation passed')

terminal_line=line(2,[22*60+30],[0,0,0]);terminal=transport(terminal_line,1)
put(terminal_line.GetType().GetField('m_stops',flags).GetValue(terminal_line)[1],'m_segment',terminal)
assert failure(task([terminal]))==-1
assert bool(helper.GetMethod('StageRemaining',flags).Invoke(None,[arr(sg,[terminal]),Int32(0),Int32(1),
    terminal_line,Int32(1),Int64(now.Ticks),Int32(180),Int32(60)])), 'unlearned terminal ETA must not block an eligible boarding'
print('remaining Stage service preserves native terminal-offset boundary')

def entries(nodes, offset=0):
    result=[]
    for node in nodes:
        x=new(it);put(x,'m_segment',node);put(x,'m_offset',Int32(offset));result.append(x)
    return arr(it,result)
def execute(starts,ends,offset=0,quality=0):
    v=new(act);put(v,'m_startSegments',entries(starts,offset));put(v,'m_endSegments',entries(ends))
    put(v,'m_qualityPenalty',UInt32(quality))
    context=new(layer);put(context,'m_priorityBuffer',arr(sg,[None]*1024))
    act.GetMethod('Execute',flags).Invoke(v,[context])
    return act.GetField('m_result',flags).GetValue(v)
def connect(to,*predecessors):put(to,'m_connectedFrom',arr(sg,predecessors))

assert list(execute([single],[single],-384001))==[single]
assert execute([single],[single],-384003) is None
# The cheaper invalid suffix must not permanently occupy the shared upstream road.
start=new(sg);shared=new(sg);connect(shared,start)
closed=transport(line(2,[22*60+9],[0,10]),0)
opened=transport(line(2,[22*60+20],[0,10]),0)
connect(opened,shared);connect(closed,shared)
result=execute([start],[opened,closed])
assert result is not None and list(result)==[start,shared,opened], 'shared-prefix alternative lost'
for node in (start,shared,closed,opened):
    assert sg.GetField('m_tempPathNext',flags).GetValue(node) is None
    assert sg.GetField('m_tempBufferNext',flags).GetValue(node) is None
print('complete Execute: precise origin walk, reject, shared-prefix alternative and cleanup passed')

# Native TimeTable activeDays uses System.DayOfWeek: Sunday=bit0, Monday=bit1.
assert board(line(2,[22*60],[0,0]),1,now.Ticks-10*MIN), 'first passenger stop may legally have zero offset'
# Sunday rows after 24:00 belong to Sunday service even though arrival is Monday.
overnight=line(1,[23*60,25*60],[0,0,40])
assert board(overnight,2,DateTime(2026,9,21,1,30,0).Ticks)
assert not board(overnight,2,DateTime(2026,9,21,1,30,0).Ticks+1)
print('native weekday bits and >24-hour service-day rows passed')

from System.Runtime.CompilerServices import RuntimeHelpers
for method in helper.GetMethods(flags):
    if method.DeclaringType==helper:RuntimeHelpers.PrepareMethod(method.MethodHandle)
RuntimeHelpers.PrepareMethod(act.GetMethod('CIM2_ExecuteArrivalSearch',flags).MethodHandle)
print(('repeat-save' if repeat else 'first-save')+' runtime methods JIT passed')
# Assertions on the installed metadata prevent a .NET 4 helper dependency from
# silently making a desktop-only success incompatible with the game's CLR.
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
image=AssemblyDefinition.ReadAssembly(str(TARGET))
assert not any(str(r.Name) in ('ArrivalTemplate','mscorlib') and (str(r.Name)=='ArrivalTemplate' or int(r.Version.Major)!=2) for r in image.MainModule.AssemblyReferences)
assert len([t for t in image.MainModule.Types if str(t.Name)=='CIM2ArrivalMargin'])==1
line_def=next(t for t in image.MainModule.Types if str(t.Name)=='LineData')
for name in ('InsertStop','RemoveStop','PostReplaceStop'):
    edit=next(m for m in line_def.Methods if str(m.Name)==name)
    assert sum(str(getattr(i.Operand,'Name',''))=='InvalidateOffsets' for i in edit.Body.Instructions)==1
image.Dispose()
print('only game-compatible core-library references, no contract stub assembly')

# Same boarding node, different prefix: never ban a whole line on a late path.
same=transport(line(2,[22*60+20],[0,10]),0)
origin=new(sg);fast=new(sg);slow=new(sg)
put(slow,'m_length',UInt32(192001));put(fast,'m_quality',UInt32(100000))
connect(fast,origin);connect(slow,origin);connect(same,fast,slow)
result=execute([origin],[same],quality=1024)
assert result is not None and list(result)==[origin,fast,same]
# Current time is before the first buffer; a future arrival inside it is allowed.
future=transport(line(2,[23*60+30],[0,10]),0)
assert list(execute([future],[future],-1152001))==[future] # 30-minute origin walk
# A stop being rebuilt must not lend a stale offset to the margin calculation.
dirty=line(2,[22*60+20],[0,0,30]);stops=lt.GetField('m_stops',flags).GetValue(dirty)
put(stops[1],'m_pathDirty',True) # incoming route 1 -> 2
assert not board(dirty,2,now.Ticks)
helper.GetMethod('InvalidateOffsets',flags).Invoke(None,[dirty])
assert all(int(st.GetField('m_timeOffset',flags).GetValue(x))==0 for x in stops)
print('faster prefix to same stop, future first-buffer and dirty-offset invalidation passed')

# Long-gap and first-buffer rules are evaluated at station arrival, with exact ticks.
gapline=line(2,[20*60,23*60+1,23*60+30],[0,0])
assert not board(gapline,1,now.Ticks)
assert board(gapline,1,DateTime(2026,9,21,23,1,0).Ticks)
# Native table-index tiebreak adds one tick to the second table's departures.
multi=line(2,[22*60+20],[0,0]);tables=lt.GetField('m_timeTables',flags).GetValue(multi)
put(multi,'m_timeTables',arr(tt,[None,tables[0]]))
assert board(multi,1,now.Ticks+10*MIN+1)
assert not board(multi,1,now.Ticks+10*MIN+2)
print('station gap, exact next departure and native table-index tick passed')

# The complete Execute must retain the configured two-line ceiling.
third=transport(line(2,[23*60],[0,10]),0)
connect(second,first);connect(third,second)
assert execute([first],[third]) is None, 'native branch bypassed the max-lines candidate gate'
print('complete Execute retains the configured max-lines gate')

# A banned origin must remain usable as an intermediate node from another origin.
early=new(sg);later=new(sg);put(later,'m_length',UInt32(576000))
upcoming=transport(line(2,[23*60+30],[0,10]),0)
connect(early,later);connect(upcoming,early)
assert list(execute([early,later],[upcoming]))==[later,early,upcoming]
print('excluded origin remains traversable from another origin')

from async_transit_cases import verify as verify_async
verify_async(globals())

from prefilter_cases import verify as verify_prefilter
verify_prefilter(globals())

from arrival_special_cases import verify
special_case_count = verify(globals())
from midnight_search_cases import verify as verify_midnight
midnight_cases = verify_midnight(globals())

if existing:
    report={'ok':True,'dll_sha256':hashlib.sha256(TARGET.read_bytes()).hexdigest(),'source':'actual EXE-produced DLL, no source repatching','special_case_count':special_case_count,'prefilter_verified':True,'async_verified':True,'midnight_cases':midnight_cases}
    (TARGET.parent/'arrival_runtime_result.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')

if not existing and not repeat and not transit_only:
    import subprocess
    subprocess.run([sys.executable, str(Path(__file__).resolve()), "--repeat"],check=True,cwd=ROOT)

    subprocess.run([sys.executable, str(Path(__file__).resolve()), "--transit-only"],check=True,cwd=ROOT)
