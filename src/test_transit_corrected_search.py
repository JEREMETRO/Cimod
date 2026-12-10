"""Exercise the installed CLR search, not a Python model of the algorithm."""
from pathlib import Path
import shutil,subprocess
from cim2_modifier import AssemblyEditor
ROOT = Path(__file__).resolve().parents[1]
revision=subprocess.check_output(['git','rev-parse','HEAD'],cwd=ROOT,text=True).strip()
target = ROOT / 'jobs/test_workspace/corrected-search' / revision / 'Assembly-CSharp.dll'
target.parent.mkdir(parents=True, exist_ok=True)
shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', target)
target.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
AssemblyEditor(target).patch_transit_options(transit_service_enabled=False, max_lines=2)
AssemblyEditor(target).patch_transit_options(transit_service_enabled=False, max_lines=2)
AssemblyEditor(target).patch_game_fixes(None, True)
import clr
from System import Array, Int32, UInt32, UInt64, DateTime, Object
from System.Reflection import Assembly, BindingFlags
from System.Runtime.Serialization import FormatterServices
Assembly.LoadFrom(r'D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed\UnityEngine.dll')
game = Assembly.LoadFile(str(target))
F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance
new = FormatterServices.GetUninitializedObject
helper = game.GetType('CIM2ArrivalMargin')
search = helper.GetMethod('SearchCorrected', F)
assert search is not None, 'corrected request-local search is absent'
S = game.GetType('PathManager+Segment')
T = game.GetType('TransportPathSegment')
A = game.GetType('PathManager+PathFindAction')
I = game.GetType('PathManager+PathFindAction+SegmentItem')
L = game.GetType('LineData')

# These synthetic transport nodes have no physical RoadData. Publish their explicitly
# declared directed walking measurements through the same snapshot read by the game.
fixture_nodes = {}
fixture_dirty = False

def prepare_fixture_walk():
    global fixture_dirty
    owner = game.GetType('CIM2WalkTiming')
    current = owner.GetField('current', F)
    epoch = owner.GetField('roadEpoch', F).GetValue(None)
    previous = current.GetValue(None)
    if not fixture_dirty and previous is not None and previous.GetType().GetField('Epoch', F).GetValue(previous) == epoch:
        return
    from System import Activator
    prep = new(current.FieldType)
    rows = Activator.CreateInstance(prep.GetType().GetField('Rows', F).FieldType)
    lengths = []
    def slots(node, direction):
        neighbors = S.GetField('m_connected'+direction, F).GetValue(node)
        measured = T.GetField('m_cLen'+direction, F).GetValue(node)
        ids = []
        for i in range(len(neighbors) if neighbors is not None else 0):
            ids.append(Int32(len(lengths)))
            lengths.append(UInt32(measured[i] if measured is not None and i < len(measured) else 0))
        return arr(Int32, ids)
    out_rows, in_rows = [], []
    for index, node in enumerate(fixture_nodes):
        rows.Add(node, Int32(index))
        out_rows.append(slots(node, 'To'))
        in_rows.append(slots(node, 'From'))
    snapshot_type = prep.GetType().GetField('Snapshot', F).FieldType
    snapshot = snapshot_type.GetConstructors(F)[0].Invoke([arr(Array[Int32], out_rows), arr(Array[Int32], in_rows), arr(UInt32, lengths), arr(UInt32, [])])
    for name, value in [('State',state),('Epoch',Int32(epoch)),('Rows',rows),('Snapshot',snapshot),('Status',Int32(1))]:
        put(prep, name, value)
    current.SetValue(None, prep)
    fixture_dirty = False

def put(o, name, value):
    global fixture_dirty
    if name in ('m_connectedTo', 'm_connectedFrom', 'm_cLenTo', 'm_cLenFrom') and T.IsInstanceOfType(o):
        fixture_nodes[o] = True
        fixture_dirty = True
    t = o.GetType()
    while t:
        f = t.GetField(name, F)
        if f is not None:
            f.SetValue(o, value)
            return
        t = t.BaseType
    raise AssertionError(name)

def arr(t, values):
    a = Array.CreateInstance(t, len(values))
    for k, v in enumerate(values): a.SetValue(v, k)
    return a

def line(identity):
    o = new(L); put(o, 'm_objectID', UInt32(identity));put(o,'m_active',True);put(o,'m_complete',True); return o

def node(length, identity, group=None, incoming=(), connections=None):
    o = new(T)
    put(o, 'm_length', UInt32(length))
    put(o, 'm_stopIndex', Int32(identity))
    put(o, 'm_line', group)
    put(o, 'm_groupObject', group)
    put(o, 'm_connectedFrom', arr(S, incoming))
    for incoming_index,predecessor in enumerate(incoming):
        f=S.GetField('m_connectedTo',F);old=f.GetValue(predecessor)
        put(predecessor,'m_connectedTo',arr(S,([] if old is None else list(old))+[o]))
        old_lengths=T.GetField('m_cLenTo',F).GetValue(predecessor)
        put(predecessor,'m_cLenTo',arr(UInt32,([] if old_lengths is None else [UInt32(x) for x in old_lengths])+[UInt32(0 if connections is None else connections[incoming_index])]))
    if connections is not None: put(o, 'm_cLenFrom', arr(UInt32, [UInt32(x) for x in connections]))
    return o

def entries(values):
    if 'state' in globals():
        prepare_fixture_walk()
    result=[]
    for s, off in values:
        i=new(I); put(i, 'm_segment', s); put(i, 'm_offset', Int32(off)); result.append(i)
    return arr(I, result)

def run(starts, ends, maximum=0, quality=0, cost=0):
    a=new(A)
    put(a, 'm_startSegments', entries(starts)); put(a, 'm_endSegments', entries(ends))
    put(a, 'm_randomSeed', UInt64(123456789))
    for name, value in [('m_qualityPenalty', quality), ('m_costPenalty', cost), ('m_groupPenalty', 0)]: put(a, name, UInt32(value))
    search.Invoke(None, [a, None, Int32(maximum)])
    result=A.GetField('m_result', F).GetValue(a)
    return ([] if result is None else list(result), int(A.GetField('m_length', F).GetValue(a)))

g=line(1)
s=node(10000, 0, g)
assert run([(s,-5001)], [(s,100)]) == ([s],15100), 'single segment includes both walks and whole ride'
m=node(10000, 1, g, [s], [0]); e=node(10000, 2, g, [m], [0])
for history in (0,7000,-17001):
    put(m,'m_startOffset',Int32(history))
    assert run([(s,-5001)],[(e,100)]) == ([s,m,e],35100), 'history cannot change request cost'
assert run([(s,-5001),(m,-100001)],[(e,100)]) == ([s,m,e],35100), 'passing another origin incurs no access walk'
assert run([(s,-17001),(s,-5001)],[(e,300),(e,100)]) == ([s,m,e],35100), 'duplicate endpoints choose cheapest access/egress'
a=node(0, 3, g, [s],[1000000]); b=node(70000, 4,g,[s],[0]); end=node(0,5,g,[a,b],[0,0])
assert run([(s,-1)],[(end,100)]) == ([s,b,end],80100), 'later cheaper discovery must relax origin'
put(end,'m_connectedFrom',arr(S,[b,a]))
assert run([(s,-1)],[(end,100)]) == ([s,b,end],80100), 'neighbor order cannot change optimal route'
equal1=node(50000,31,g,[s],[0]);equal2=node(50000,32,g,[s],[0]);tie_end=node(0,33,g,[equal1,equal2],[0,0])
chosen=run([(s,-1)],[(tie_end,0)])
put(tie_end,'m_connectedFrom',arr(S,[equal2,equal1]))
assert run([(s,-1)],[(tie_end,0)])==chosen,'exact ties must use persistent identity rather than discovery order'
far1=node(100000000,41,g,[s],[0]);far2=node(90000000,42,g,[s],[0]);far_end=node(0,43,g,[far1,far2],[0,0])
assert run([(s,-1)],[(far_end,0)])[0]==[s,far2,far_end],'large costs beyond old final bucket remain ordered'
# A cheap three-block suffix must not suppress an admissible one-block suffix.
other=line(2)
via=node(0,6,other,[s],[0]); direct=node(200000,7,g,[s],[0]); dest=node(0,8,g,[via,direct],[0,0])
assert run([(s,-1)],[(dest,0)],1)[0] == [s,direct,dest]
assert run([(s,-1)],[(dest,0)],3)[0] == [s,via,dest], 'useful A-B-A remains legal'
# Quality and cost still influence primary cost, while returned length is physical proxy.
put(via,'m_quality',UInt32(100)); put(via,'m_cost',UInt32(100))
assert run([(s,-1)],[(dest,0)],quality=1000)[0] == [s,direct,dest]
assert run([(s,-1)],[(dest,0)],cost=1000)[0] == [s,direct,dest]
print('corrected CLR endpoints, request isolation, relaxation, order, line blocks, preferences passed')

# The actual public Execute path enrolls corrected passenger searches even
# when timetable filtering is disabled; road layers never enroll.
state=new(game.GetType('GameState'));put(state,'m_simulationTime',DateTime(2013,6,5,8,0,0))
put(g,'m_gameState',state)
layer=new(game.GetType('PathManager+Layer'))
put(layer,'m_queueLock',Object());put(layer,'m_priorityBuffer',arr(S,[None]*1024))
def request(layer_index):
    a=new(A);put(a,'m_startSegments',entries([(s,-5001)]));put(a,'m_endSegments',entries([(e,100)]))
    helper.GetMethod('Enroll',F).Invoke(None,[Int32(layer_index),a,Int32(0),Int32(180),Int32(45)])
    return a
road=request(1)
assert A.GetField('CIM2_TransitJob',F).GetValue(road) is None
passenger=request(3)
assert A.GetField('CIM2_TransitJob',F).GetValue(passenger) is not None
A.GetMethod('Execute',F).Invoke(passenger,[layer])
assert list(A.GetField('m_result',F).GetValue(passenger)) == [s,m,e]
assert int(A.GetField('m_length',F).GetValue(passenger)) == 35100
assert A.BaseType.GetField('m_ready',F).GetValue(passenger)
assert A.GetField('m_startSegments',F).GetValue(passenger) is None
assert int(helper.GetMethod('CorrectedMaxLines',F).Invoke(None,None)) == 2
print('layer-3 actual Execute uses corrected kernel with timetable filtering off; road boundary retained')

put(s,'m_quality',UInt32(0xffffffff));put(s,'m_cost',UInt32(0xffffffff))
extreme=new(A);put(extreme,'m_qualityPenalty',UInt32(0xffffffff));put(extreme,'m_costPenalty',UInt32(0xffffffff))
weight=helper.GetMethod('SearchWeight',F)
expected=(1*(1024+2*0xffffffff**2))>>10
assert int(weight.Invoke(None,[extreme,s,UInt64(1)]))==expected,'weight sum must not wrap before shifting'
expected=((1<<32)*(1024+0xffffffff**2))>>10
put(extreme,'m_costPenalty',UInt32(0))
assert int(weight.Invoke(None,[extreme,s,UInt64(1<<32)]))==min(expected,0xffffffffffffffff),'shifted product must saturate only when the final cost overflows'
from random import Random
arithmetic_rng=Random(74152);U32=(1<<32)-1;U64=(1<<64)-1
weight_cases=[(U32,1,0,0,U32),(U32-1024,1,0,0,U32),(U32-1024,1,1,1,U32),(U32,U32,U32,U32,1),(U32,U32,U32,U32,U64)]
for _ in range(500):
    values=[arithmetic_rng.randrange(10001) if arithmetic_rng.randrange(2) else arithmetic_rng.getrandbits(32) for _ in range(4)]
    weight_cases.append((*values,arithmetic_rng.choice([0,1,1023,1024,U32,U32+1,U64,arithmetic_rng.getrandbits(64)])))
for quality,quality_penalty,cost,cost_penalty,length in weight_cases:
    put(s,'m_quality',UInt32(quality));put(s,'m_cost',UInt32(cost));put(extreme,'m_qualityPenalty',UInt32(quality_penalty));put(extreme,'m_costPenalty',UInt32(cost_penalty))
    expected=min(U64,(length*(1024+quality*quality_penalty+cost*cost_penalty))>>10)
    assert int(weight.Invoke(None,[extreme,s,UInt64(length)]))==expected,'optimized weight differs from independent arbitrary-precision arithmetic'
multiply=helper.GetMethod('SearchMultiply',F)
for _ in range(500):
    a=arithmetic_rng.choice([0,1,U32,U32+1,U64,arithmetic_rng.getrandbits(64)]);b=arithmetic_rng.choice([0,1,U32,U32+1,U64,arithmetic_rng.getrandbits(64)])
    assert int(multiply.Invoke(None,[UInt64(a),UInt64(b)]))==min(U64,a*b),'optimized multiplication crossed its saturation boundary'
put(s,'m_quality',UInt32(U32));put(s,'m_cost',UInt32(U32));put(extreme,'m_qualityPenalty',UInt32(U32));put(extreme,'m_costPenalty',UInt32(0))
print('wide integer cost boundaries passed')

job=A.GetField('CIM2_TransitJob',F).GetValue(passenger)
put(state,'m_simulationTime',DateTime(2013,6,5,8,5,0))
assert not helper.GetMethod('Stale',F).Invoke(None,[job]), 'timetable-disabled result has no five-minute expiry'
helper.GetMethod('ChangedGraph',F).Invoke(None,None)
assert helper.GetMethod('Stale',F).Invoke(None,[job]), 'graph edits still invalidate corrected results'
duplicates=new(A);put(duplicates,'m_startSegments',entries([(s,-5001),(s,-100001)]))
assert int(helper.GetMethod('RequestStartOffset',F).Invoke(None,[duplicates,s]))==-5001

# A complete ETA must include the last ride and exit walk. Boarding validity
# alone remains permissive when the destination offset has not been learned.
from System import Int64
ST=game.GetType('LineData+Stop');TT=game.GetType('LineData+TimeTable');ROW=game.GetType('LineData+TimeTableRow')
timed=line(9);put(timed,'m_gameState',state)
put(state,'m_frameTimeSpan',Int32(1000000));put(state,'m_citizenSpeed',Int32(100));put(state,'m_simulationTime',DateTime(2013,6,5,8,0,0))
MINUTE=600000000
stops=[]
for minutes in [0,10,20]:
    stop=new(ST);put(stop,'m_timeOffset',Int64(minutes*MINUTE))
    point=new(game.GetType('StopData'));put(point,'m_prefabObject',new(game.GetType('StopObject')));put(stop,'m_stop',point);stops.append(stop)
put(timed,'m_stops',arr(ST,stops))
table=new(TT);rows=[]
for minute in [490,500,510]:
    row=new(ROW);put(row,'m_departure',Int64(minute*MINUTE));rows.append(row)
put(table,'m_activeDays',Int32(127));put(table,'m_rows',arr(ROW,rows));put(timed,'m_timeTables',arr(TT,[table]))
t0=node(10000,0,timed);t1=node(10000,1,timed,[t0],[0])
put(stops[0],'m_segment',t0);put(stops[1],'m_segment',t1)
timing=new(A);put(timing,'m_startSegments',entries([(t0,-192001)]));put(timing,'m_endSegments',entries([(t1,38400)]));put(timing,'m_result',arr(S,[t0,t1]))
forecast=helper.GetMethod('CompleteArrival',F)
assert forecast is not None,'complete ETA is absent'
assert int(forecast.Invoke(None,[timing,Int32(180),Int32(45)]))==DateTime(2013,6,5,8,31,0).Ticks
put(stops[2],'m_timeOffset',Int64(0))
assert int(helper.GetMethod('Failure',F).Invoke(None,[timing,Int32(180),Int32(45)]))<0
assert int(forecast.Invoke(None,[timing,Int32(180),Int32(45)]))==-1,'unknown final ride cannot become a zero-duration winning ETA'

# A second, bounded time-aware candidate can beat the nominal route while
# retaining the citizen's fare and quality weights.
put(stops[2],'m_timeOffset',Int64(20*MINUTE))
fast=line(10);put(fast,'m_gameState',state);fast_stops=[]
for minutes in [0,1,2]:
    stop=new(ST);put(stop,'m_timeOffset',Int64(minutes*MINUTE));fast_stops.append(stop)
put(fast,'m_stops',arr(ST,fast_stops));fast_table=new(TT);fast_rows=[]
for minute in [485,495,505]:
    row=new(ROW);put(row,'m_departure',Int64(minute*MINUTE));fast_rows.append(row)
put(fast_table,'m_activeDays',Int32(127));put(fast_table,'m_rows',arr(ROW,fast_rows));put(fast,'m_timeTables',arr(TT,[fast_table]))
f0=node(100000,0,fast);f1=node(100000,1,fast,[f0],[0])
choice=new(A);put(choice,'m_startSegments',entries([(t0,-1),(f0,-1)]));put(choice,'m_endSegments',entries([(t1,0),(f1,0)]))
timed_search=helper.GetMethod('SearchTimed',F)
assert timed_search is not None,'bounded time-aware candidate search is absent'
unknown=new(A);put(unknown,'m_startSegments',entries([(t0,-1)]));put(unknown,'m_endSegments',entries([(t1,100)]))
put(stops[2],'m_timeOffset',Int64(0))
timed_search.Invoke(None,[unknown,None,Int32(0),Int32(180),Int32(45)])
assert list(A.GetField('m_result',F).GetValue(unknown) or [])==[t0,t1], 'unlearned final offset must retain otherwise valid terminal reachability'
assert int(A.GetField('m_length',F).GetValue(unknown))==20100
assert int(forecast.Invoke(None,[unknown,Int32(180),Int32(45)]))==-1, 'unknown fallback must not acquire a made-up ETA'
terminal_point=ST.GetField('m_stop',F).GetValue(stops[2]);put(stops[2],'m_stop',None)
timed_search.Invoke(None,[unknown,None,Int32(0),Int32(180),Int32(45)])
assert A.GetField('m_result',F).GetValue(unknown) is None, 'deleted physical alighting stop cannot become an unknown fallback'
put(stops[2],'m_stop',terminal_point);put(stops[1],'m_pathDirty',True)
timed_search.Invoke(None,[unknown,None,Int32(0),Int32(180),Int32(45)])
assert A.GetField('m_result',F).GetValue(unknown) is None, 'dirty terminal ride cannot become an unknown fallback'
put(stops[1],'m_pathDirty',False)
single_unknown=new(A);put(single_unknown,'m_startSegments',entries([(t1,-1)]));put(single_unknown,'m_endSegments',entries([(t1,100)]))
timed_search.Invoke(None,[single_unknown,None,Int32(0),Int32(180),Int32(45)])
assert list(A.GetField('m_result',F).GetValue(single_unknown) or [])==[t1], 'single-segment unknown terminal must remain reachable'
put(stops[1],'m_timeOffset',Int64(-1))
timed_search.Invoke(None,[unknown,None,Int32(0),Int32(180),Int32(45)])
assert A.GetField('m_result',F).GetValue(unknown) is None, 'unknown intermediate ride cannot be traversed as zero time'
put(stops[1],'m_timeOffset',Int64(10*MINUTE))
timed_search.Invoke(None,[choice,None,Int32(0),Int32(180),Int32(45)])
assert list(A.GetField('m_result',F).GetValue(choice))==[f0,f1], 'known route must beat an unmeasured terminal regardless of its apparent prefix ETA'
put(stops[2],'m_timeOffset',Int64(20*MINUTE))
timed_search.Invoke(None,[choice,None,Int32(0),Int32(180),Int32(45)])
assert list(A.GetField('m_result',F).GetValue(choice))==[f0,f1], 'complete arrival must include wait plus all riding'
# The public saved-path scorer also measures paths outside the candidate window.
walk_owner = game.GetType('CIM2WalkTiming')
walk_handle = walk_owner.GetMethod('GameWalkHandle', F).Invoke(None, [state])
origin_ticks = DateTime(2013,6,5,8,0,0).Ticks
saved_scorer = helper.GetMethod('ScoreTimedPathV2', F)
def saved_score(path, handle=walk_handle, gap=180, buffer=45):
    args = Array[Object]([handle, choice, arr(S, path), Int64(origin_ticks), Int32(gap), Int32(buffer), None, None])
    status = int(saved_scorer.Invoke(None, args))
    return status, [list(row) for row in args[6]], list(args[7])

query = Array[Object]([walk_handle, choice, Int32(0), Int32(180), Int32(45), Int32(5), None, None, None, None, None])
assert helper.GetMethod('InspectTimedChoicesV2', F).Invoke(None,query) == 1
assert [list(path) for path in query[7]] == [[f0,f1]]
assert saved_score([f0,f1]) == (1, [list(row) for row in query[9][0]], list(query[10][0]))
status, steps, costs = saved_score([t0,t1])
assert status == 1 and len(costs) == 2 and [step[0] for step in steps] == [1,0,-1]
assert steps[0][2] == origin_ticks and steps[-1][-1] > query[9][0][2][5]
assert saved_score([t1]) == (4, [], [])
assert saved_score([t0,f1]) == (4, [], [])
assert saved_score([t0,t1], None) == (0, [], [])
# A saved request can carry the simulation job's memo for a different service rule.
for options, expected in [((0,0),4), ((180,45),1)]:
    assert saved_score([f0,f1], gap=options[0], buffer=options[1])[0] == expected
helper.GetMethod('Enroll', F).Invoke(None, [Int32(3),choice,Int32(1),Int32(180),Int32(45)])
assert helper.GetMethod('BoardFor', F).Invoke(None, [choice,fast,Int32(0),Int64(origin_ticks),Int32(180),Int32(45)]) >= origin_ticks
assert saved_score([f0,f1], gap=0, buffer=0) == (4, [], [])


put(f0,'m_cost',UInt32(100));put(f1,'m_cost',UInt32(100));put(choice,'m_costPenalty',UInt32(1000))
timed_search.Invoke(None,[choice,None,Int32(0),Int32(180),Int32(45)])
assert list(A.GetField('m_result',F).GetValue(choice))==[t0,t1], 'money-sensitive group retains the affordable weighted route'
put(choice,'m_costPenalty',UInt32(0));put(f0,'m_cost',UInt32(0));put(f1,'m_cost',UInt32(0))
helper.GetMethod('Enroll',F).Invoke(None,[Int32(3),choice,Int32(1),Int32(180),Int32(45)])
A.GetMethod('Execute',F).Invoke(choice,[layer])
assert A.BaseType.GetField('m_ready',F).GetValue(choice), 'timetable search must complete in one batch without an added weighted search'
assert list(A.GetField('m_result',F).GetValue(choice))==[f0,f1]
job=A.GetField('CIM2_TransitJob',F).GetValue(choice)
assert int(job.GetType().GetField('Searches',F).GetValue(job))==1
assert int(job.GetType().GetField('TimedHeuristicPops',F).GetValue(job))==0, 'simple complete requests must not pay for a city-wide reverse traversal'

put(stops[1],'m_timeOffset',Int64(30*MINUTE));put(fast_stops[1],'m_timeOffset',Int64(32*MINUTE))
for line_object in (timed,fast):
    table=new(TT);rows=[]
    for minute in [480,490,500]:
        row=new(ROW);put(row,'m_departure',Int64(minute*MINUTE));rows.append(row)
    put(table,'m_activeDays',Int32(127));put(table,'m_rows',arr(ROW,rows));put(line_object,'m_timeTables',arr(TT,[table]))
helper.GetMethod('Changed',F).Invoke(None,None)
distribution=new(A);put(distribution,'m_startSegments',entries([(t0,-1),(f0,-1)]));put(distribution,'m_endSegments',entries([(t0,0),(f0,0)]))
selected=[0,0]
for seed in range(1200):
    put(distribution,'m_randomSeed',UInt64(seed))
    timed_search.Invoke(None,[distribution,None,Int32(0),Int32(180),Int32(45)])
    path=list(A.GetField('m_result',F).GetValue(distribution));selected[0 if path[0]==t0 else 1]+=1
assert 0<selected[1]<selected[0], 'near-time choices need a non-degenerate normal preference for the faster route'
print('30/32-minute candidate distribution',selected)
same_stop=new(A);put(same_stop,'m_startSegments',entries([(t0,-17001),(t0,-5001)]));put(same_stop,'m_endSegments',entries([(t0,100)]))
timed_search.Invoke(None,[same_stop,None,Int32(0),Int32(180),Int32(45)])
assert int(A.GetField('m_length',F).GetValue(same_stop))==15100, 'duplicate timed origins must use the same closest access as scoring and validation'
put(same_stop,'m_startSegments',entries([(t0,-5001),(t0,-17001)]));timed_search.Invoke(None,[same_stop,None,Int32(0),Int32(180),Int32(45)])
assert int(A.GetField('m_length',F).GetValue(same_stop))==15100, 'duplicate timed origin order changed access length'

# Equally useful alternatives must not concentrate on one stable line ID.
put(fast_stops[1],'m_timeOffset',Int64(30*MINUTE));equal_selected=[0,0]
for seed in range(2000):
    put(distribution,'m_randomSeed',UInt64(seed))
    timed_search.Invoke(None,[distribution,None,Int32(0),Int32(180),Int32(45)])
    path=list(A.GetField('m_result',F).GetValue(distribution));equal_selected[0 if path[0]==t0 else 1]+=1
assert all(900<count<1100 for count in equal_selected), 'equal alternatives must share demand without a persistent line-ID bias'
print('equal-time equivalent alternatives distribution',equal_selected)

# A genuine saving in fare remains a reason to retain the slower option.
put(fast_stops[1],'m_timeOffset',Int64(32*MINUTE));put(t0,'m_cost',UInt32(1));put(distribution,'m_costPenalty',UInt32(128))
tradeoff=[0,0]
for seed in range(1200):
    put(distribution,'m_randomSeed',UInt64(seed))
    timed_search.Invoke(None,[distribution,None,Int32(0),Int32(180),Int32(45)])
    path=list(A.GetField('m_result',F).GetValue(distribution));tradeoff[0 if path[0]==t0 else 1]+=1
assert 0<tradeoff[0]<1200 and 0<tradeoff[1]<1200, 'fare/time tradeoff cannot collapse into an unconditional shortest-time choice'
print('fare/time tradeoff distribution',tradeoff)

# Long searches yield deterministic work slices, not one long graph barrier.
long_line=line(22);put(long_line,'m_gameState',state);long_stops=[];long_nodes=[]
for i in range(651):
    stop=new(ST);put(stop,'m_timeOffset',Int64(i*10000000));long_stops.append(stop)
put(long_line,'m_stops',arr(ST,long_stops));put(long_line,'m_timeTables',L.GetField('m_timeTables',F).GetValue(timed))
for i in range(650):long_nodes.append(node(1000,i,long_line,[] if i==0 else [long_nodes[-1]],[] if i==0 else [0]))
def long_request():
    a=new(A);put(a,'m_startSegments',entries([(long_nodes[0],-1)]));put(a,'m_endSegments',entries([(long_nodes[-1],100)]))
    helper.GetMethod('Enroll',F).Invoke(None,[Int32(3),a,Int32(1),Int32(180),Int32(45)])
    j=A.GetField('CIM2_TransitJob',F).GetValue(a);put(j,'Searches',Int32(255));return a,j
long_action,long_job=long_request();A.GetMethod('Execute',F).Invoke(long_action,[layer])
assert not A.BaseType.GetField('m_ready',F).GetValue(long_action),'650-node request monopolized one work batch'
assert A.GetField('m_result',F).GetValue(long_action) is None
work=long_job.GetType().GetField('TimedWork',F).GetValue(long_job)
for i in range(8):
    if work.GetType().GetField('PotentialFinished',F).GetValue(work):break
    put(layer,'m_queueFirst',None);put(layer,'m_queueLast',None);put(long_action,'m_next',None)
    A.GetMethod('Execute',F).Invoke(long_action,[layer])
assert work.GetType().GetField('PotentialFinished',F).GetValue(work)
heap=work.GetType().GetField('Heap',F).GetValue(work);label_type=game.GetType('CIM2ArrivalMargin+SearchLabel')
for i in range(1000):
    label=new(label_type);put(label,'Position',Int32(-1));put(label,'Obsolete',True);put(label,'Cost',UInt64(0))
    heap.GetType().GetMethod('Update',F).Invoke(heap,[label])
before=int(heap.GetType().GetField('Count',F).GetValue(heap))
put(layer,'m_queueFirst',None);put(layer,'m_queueLast',None);put(long_action,'m_next',None)
A.GetMethod('Execute',F).Invoke(long_action,[layer])
assert before-int(heap.GetType().GetField('Count',F).GetValue(heap))==256, 'obsolete heap entries must also consume the slice and cancellation budget'
put(layer,'m_queueFirst',None);put(layer,'m_queueLast',None);put(long_action,'m_next',None)
for step in range(20):
    A.GetMethod('Execute',F).Invoke(long_action,[layer])
    if A.BaseType.GetField('m_ready',F).GetValue(long_action):break
    put(layer,'m_queueFirst',None);put(layer,'m_queueLast',None);put(long_action,'m_next',None)
assert A.BaseType.GetField('m_ready',F).GetValue(long_action)
assert int(long_job.GetType().GetField('Searches',F).GetValue(long_job))==256,'slices must share one search budget slot'
assert int(A.GetField('m_length',F).GetValue(long_action))==650100

# Thousands of inexpensive branches that cannot reach the destination must
# not exhaust the budget before a valid, slower direct ride is considered.
decoy_line=line(23);put(decoy_line,'m_gameState',state);decoy_stops=[];decoy_nodes=[]
for i in range(9001):
    stop=new(ST);put(stop,'m_timeOffset',Int64(i*1000000));decoy_stops.append(stop)
put(decoy_line,'m_stops',arr(ST,decoy_stops));put(decoy_line,'m_timeTables',L.GetField('m_timeTables',F).GetValue(timed))
for i in range(9000):decoy_nodes.append(node(1000,i,decoy_line,[] if i==0 else [decoy_nodes[-1]],[] if i==0 else [0]))
direct_with_decoys=new(A);put(direct_with_decoys,'m_startSegments',entries([(decoy_nodes[0],-1),(f0,-1)]));put(direct_with_decoys,'m_endSegments',entries([(f0,0)]))
timed_search.Invoke(None,[direct_with_decoys,None,Int32(0),Int32(180),Int32(45)])
assert list(A.GetField('m_result',F).GetValue(direct_with_decoys) or [])==[f0], 'irrelevant cheap branches erased an available direct ride'
put(decoy_nodes[-1],'m_connectedTo',arr(S,[f0]));put(decoy_nodes[-1],'m_cLenTo',arr(UInt32,[UInt32(2000000000)]))
put(f0,'m_connectedFrom',arr(S,[decoy_nodes[-1]]));put(f0,'m_cLenFrom',arr(UInt32,[UInt32(2000000000)]))
timed_search.Invoke(None,[direct_with_decoys,None,Int32(0),Int32(180),Int32(45)])
assert list(A.GetField('m_result',F).GetValue(direct_with_decoys) or [])==[f0], 'costly reachable branches must be guided by a numeric remaining-cost bound'

# A timed terminal already in the heap is still available when the last
# permitted pop has been used. It requires no reverse search or suffix.
cutoff_action=new(A)
put(cutoff_action,'m_startSegments',entries([(f0,-1)]))
put(cutoff_action,'m_endSegments',entries([(f0,0)]))
start_timed=helper.GetMethod('StartTimedSearch',F)
return_work=helper.GetMethod('ReturnTimedWork',F)
step_timed=helper.GetMethod('StepTimedSearch',F)
cutoff_work=start_timed.Invoke(None,[cutoff_action,None,Int32(0),Int32(180),Int32(45)])
try:
    put(cutoff_work,'Pops',Int32(16384))
    put(cutoff_work,'RecoveringEmpty',True)
    put(cutoff_work,'PotentialFinished',True)
    assert step_timed.Invoke(None,[cutoff_work,Int32(256)])
    assert cutoff_work.GetType().GetField('Best',F).GetValue(cutoff_work) is not None, 'a queued timed terminal was lost at the pop boundary'
    assert not cutoff_work.GetType().GetField('BudgetIncomplete',F).GetValue(cutoff_work)
finally:return_work.Invoke(None,[cutoff_work])

# Time histories at one slot are not interchangeable. Non-dominated labels
# omitted by the per-slot quota must count as a budget limitation.
cutoff_work=start_timed.Invoke(None,[cutoff_action,None,Int32(0),Int32(180),Int32(45)])
try:
    from System import Object
    prefix=new(game.GetType('CIM2ArrivalMargin+SearchLabel'))
    put(prefix,'Node',decoy_nodes[0]);put(prefix,'TimedDepth',Int32(1));put(prefix,'TimedBoardings',Int32(1))
    relax=helper.GetMethod('RelaxTimedLeg',F)
    n=Int32(1);t=int(cutoff_work.GetType().GetField('Origin',F).GetValue(cutoff_work))
    for i in range(10):
        args=Array[Object]([cutoff_work,f0,prefix,Int64(t+(i+1)*1000000),UInt64(0),UInt64(100000),Int32(2),UInt64(0),n,Int64(0),Int64(0)])
        relax.Invoke(None,args);n=Int32(args[8])
    assert cutoff_work.GetType().GetField('NodeBudgetOmitted',F).GetValue(cutoff_work)
finally:return_work.Invoke(None,[cutoff_work])
print('empty cutoff preserves queued terminal and distinguishes per-slot budget')

# Two equally good physical transfer locations share passengers, rather than
# inheriting one heap-discovery/line-ID preference.
def scheduled_line(identity,offsets,phase=0):
    value=line(identity);put(value,'m_gameState',state);data=[]
    for offset in offsets:
        stop=new(ST);put(stop,'m_timeOffset',Int64(offset*MINUTE));data.append(stop)
    put(value,'m_stops',arr(ST,data));table=new(TT);rows=[]
    for minute in range(phase,1440,10):
        row=new(ROW);put(row,'m_departure',Int64(minute*MINUTE));rows.append(row)
    put(table,'m_activeDays',Int32(127));put(table,'m_rows',arr(ROW,rows));put(value,'m_timeTables',arr(TT,[table]));return value

# The short splice cap constrains synthesized proposals, not a proof already
# retained as a forward label. Exercise an actual 34-leg contiguous ride.
terminal_line=scheduled_line(689,list(range(35)))
terminal_chain=[]
for slot in range(34):
    terminal_chain.append(node(1000,slot,terminal_line,terminal_chain[-1:] or [],[0] if slot>0 else []))
for left,right in zip(terminal_chain,terminal_chain[1:]):
    put(left,'m_connectedTo',arr(S,[right]));put(left,'m_cLenTo',arr(UInt32,[UInt32(0)]))
long_cutoff=new(A)
put(long_cutoff,'m_startSegments',entries([(terminal_chain[0],-1)]))
put(long_cutoff,'m_endSegments',entries([(terminal_chain[-1],0)]))
long_work=start_timed.Invoke(None,[long_cutoff,None,Int32(0),Int32(180),Int32(45)])
try:
    put(long_work,'PotentialFinished',True)
    for _ in range(33):assert not step_timed.Invoke(None,[long_work,Int32(1)])
    put(long_work,'Pops',Int32(16384));put(long_work,'RecoveringEmpty',True)
    assert step_timed.Invoke(None,[long_work,Int32(256)])
    helper.GetMethod('FinishTimedSearch',F).Invoke(None,[long_work])
    recovered=A.GetField('m_result',F).GetValue(long_cutoff)
    assert recovered is not None and list(recovered)==terminal_chain, 'long proven terminal incorrectly used the splice depth cap'
finally:return_work.Invoke(None,[long_work])
print('bounded recovery delivers a 34-leg native terminal already in the heap')


def check_first_service_loop():
    def service_line(identity, offsets, departures):
        value = scheduled_line(identity, offsets)
        stops = L.GetField('m_stops', F).GetValue(value)
        for stop in stops:
            point = new(game.GetType('StopData'))
            put(point, 'm_prefabObject', new(game.GetType('StopObject')))
            put(stop, 'm_stop', point)
        table = L.GetField('m_timeTables', F).GetValue(value)[0]
        rows = [new(ROW) for _ in departures]
        for row, departure in zip(rows, departures):
            put(row, 'm_departure', Int64(departure * MINUTE))
        put(table, 'm_rows', arr(ROW, rows))
        return value, stops

    def graph(distinct_return):
        outward, stops = service_line(690, [0,10,20,30] if distinct_return else [0,10], [0,20,40])
        overnight, night_stops = service_line(691, [0,10], [15,35,55])
        dawn, dawn_stops = service_line(692, [0,10], [80,90])
        first = node(1024, 0, outward)
        night = node(1024, 0, overnight, [first], [0])
        if distinct_return:
            back = node(1024, 2, outward, [night], [0])
            put(stops[2], 'm_segment', back)
            put(night_stops[0], 'm_stop', ST.GetField('m_stop', F).GetValue(stops[1]))
            put(night_stops[1], 'm_stop', ST.GetField('m_stop', F).GetValue(stops[2]))
        else:
            back = first
            put(first, 'm_connectedFrom', arr(S, [night]))
            put(first, 'm_cLenFrom', arr(UInt32, [UInt32(0)]))
            put(night, 'm_connectedTo', arr(S, [first]))
            put(night, 'm_cLenTo', arr(UInt32, [UInt32(0)]))
        home = node(1024, 0, dawn, [first,back] if distinct_return else [first], [0,0] if distinct_return else [0])
        for stop, segment in [(stops[0],first),(night_stops[0],night),(dawn_stops[0],home)]:
            put(stop, 'm_segment', segment)
        request = new(A)
        put(request, 'm_startSegments', entries([(first,-1)]))
        put(request, 'm_endSegments', entries([(home,0)]))
        return request, [first,night,back,home]

    old_now = game.GetType('GameState').GetField('m_simulationTime', F).GetValue(state)
    put(state, 'm_simulationTime', DateTime(2013,6,8,0,0,0))
    try:
        request, cycle = graph(False)
        start_search = helper.GetMethod('StartTimedSearch', F)
        end_search = helper.GetMethod('ReturnTimedWork', F)
        seed = helper.GetMethod('SeedTimedPath', F)
        options = [Int32(0), Int32(180), Int32(45)]
        timed_search.Invoke(None,[request,None,*options])
        assert A.GetField('m_result',F).GetValue(request) is None, 'a repeated ride segment replaced a wait outside the first-service window'
        work = start_search.Invoke(None, [request,None,*options])
        try:
            assert not seed.Invoke(None, [work, arr(S,cycle)]), 'a prior timed seed reintroduced the same ride segment'
        finally:
            end_search.Invoke(None, [work])
        timed_search.Invoke(None,[request,None,Int32(0),Int32(180),Int32(90)])
        assert list(A.GetField('m_result',F).GetValue(request)) == [cycle[0],cycle[-1]]
        request, valid_return = graph(True)
        timed_search.Invoke(None,[request,None,*options])
        assert list(A.GetField('m_result',F).GetValue(request)) == valid_return, 'shared-platform transfers onto a new segment of the same line remain valid'

        # A→J and B→C→J both arrive at 00:30. The former changes lines less,
        # but only the latter can ride A after J without repeating a segment.
        lines_and_stops = [service_line(700+i,[0,duration],departures)
                           for i,(duration,departures) in enumerate([
                               (10,[0,50]),(5,[0,50]),(7,[8,55]),(10,[20,70]),(10,[85,95])])]
        first, alternate, change, join, last = [node(1024,0,line) for line,_ in lines_and_stops]
        segments = [first,alternate,change,join,last]
        for (_,stops), segment in zip(lines_and_stops,segments):
            put(stops[0], 'm_segment', segment)
        for segment, successors in [(first,[join,last]),(alternate,[change]),(change,[join]),(join,[first])]:
            put(segment, 'm_connectedTo', arr(S, successors))
            put(segment, 'm_cLenTo', arr(UInt32, [UInt32(0)]*len(successors)))
        for segment, predecessors in [(first,[join]),(change,[alternate]),(join,[first,change]),(last,[first])]:
            put(segment, 'm_connectedFrom', arr(S, predecessors))
            put(segment, 'm_cLenFrom', arr(UInt32, [UInt32(0)]*len(predecessors)))
        request = new(A)
        put(request, 'm_endSegments', entries([(last,0)]))
        for final_offset in (10,0):
            put(lines_and_stops[-1][1][1], 'm_timeOffset', Int64(final_offset*MINUTE))
            for starts in ([alternate],[first,alternate],[alternate,first]):
                put(request, 'm_startSegments', entries([(segment,-1) for segment in starts]))
                timed_search.Invoke(None,[request,None,*options])
                path = A.GetField('m_result',F).GetValue(request)
                assert path is not None and list(path) == [alternate,change,join,first,last], (
                    'an equally timed prefix cannot dominate a prefix that still has a legal continuation', final_offset)

        # Forty diamonds offer 2**40 distinct paths, while the bounded label
        # map must finish a valid route without exhausting the search budget.
        dense, common_stops = service_line(750,[0,1],range(100))
        timetable = L.GetField('m_timeTables', F).GetValue(dense)

        def diamond_segment(identity, incoming=()):
            branch = line(identity)
            put(branch, 'm_gameState', state)
            put(branch, 'm_timeTables', timetable)
            stops = [new(ST),new(ST)]
            for stop, source_stop in zip(stops,common_stops):
                put(stop, 'm_stop', ST.GetField('m_stop', F).GetValue(source_stop))
            put(stops[1], 'm_timeOffset', Int64(MINUTE))
            put(branch, 'm_stops', arr(ST,stops))
            segment = node(1024,0,branch,incoming,[0]*len(incoming))
            put(stops[0], 'm_segment', segment)
            return segment

        first = joining = diamond_segment(751)
        for i in range(40):
            cheap = diamond_segment(752+3*i,[joining])
            dear = diamond_segment(753+3*i,[joining])
            put(dear, 'm_quality', UInt32(50))
            joining = diamond_segment(754+3*i,[cheap,dear])
        request = new(A)
        put(request, 'm_startSegments', entries([(first,-1)]))
        put(request, 'm_endSegments', entries([(joining,0)]))
        put(request, 'm_qualityPenalty', UInt32(100))
        work = start_search.Invoke(None, [request,None,*options])
        try:
            step = helper.GetMethod('StepTimedSearch', F)
            for _ in range(32):
                if step.Invoke(None,[work,Int32(256)]):
                    break
            else:
                raise AssertionError('diamonds exhausted 8,192 scheduled pops')
            helper.GetMethod('FinishTimedSearch', F).Invoke(None,[work])
            path = list(A.GetField('m_result',F).GetValue(request) or [])
            assert len(path) == 81 and path[0] == first and path[-1] == joining
            pops = int(work.GetType().GetField('Pops', F).GetValue(work))
            labels = int(work.GetType().GetField('Allocated', F).GetValue(work))
            assert pops < 8192 and labels < 16384
            table = work.GetType().GetField('Labels', F).GetValue(work)
            active_counts = []
            for label in table.GetType().GetField('Entries', F).GetValue(table):
                if label is None:
                    continue
                active = 0
                while label is not None:
                    active += not bool(label.GetType().GetField('Obsolete', F).GetValue(label))
                    label = label.GetType().GetField('Peer', F).GetValue(label)
                active_counts.append(active)
            assert max(active_counts) <= 8
            print('40 sequential diamonds remain bounded:', pops, 'pops,', labels, 'labels,',
                  active_counts.count(8), 'of', len(active_counts), 'nodes retain the eight-label cap')
        finally:
            end_search.Invoke(None,[work])

        # Boarding an earlier stop can shorten a transfer walk. The earlier
        # segment is legal only when it is absent from the complete route.
        base = DateTime(2013,6,8,6,0,0)
        put(state, 'm_simulationTime', base)
        transfer, transfer_stops = service_line(693, [0,1,2,3], [360,370,380])
        put(transfer, 'm_owner', new(game.GetType('CompanyData')))
        link, link_stops = service_line(694, [0,1], [360,370,380])
        put(link_stops[1], 'm_timeOffset', Int64(40*10000000))
        earlier = node(1024, 1, transfer)
        transfer_from = node(1024, 0, link, [earlier], [0])
        chosen = node(1024, 2, transfer, [transfer_from,earlier], [24000,0])
        put(transfer_from, 'm_connectedTo', arr(S, [chosen,earlier]))
        put(transfer_from, 'm_cLenTo', arr(UInt32, [UInt32(24000),UInt32(1000)]))
        put(earlier, 'm_connectedFrom', arr(S, [transfer_from]))
        put(earlier, 'm_cLenFrom', arr(UInt32, [UInt32(1000)]))
        put(transfer_stops[1], 'm_segment', earlier)
        put(transfer_stops[2], 'm_segment', chosen)
        label_type = game.GetType('CIM2ArrivalMargin+SearchLabel')
        result_path = helper.GetMethod('TimedResultPath', F)

        def label(segment, previous, ticks, length):
            value = new(label_type)
            put(value, 'Node', segment)
            put(value, 'Next', previous)
            put(value, 'Time', Int64(ticks))
            put(value, 'Length', UInt64(length))
            return value

        for repeat in (False,True):
            request = new(A)
            put(request, 'm_startSegments', entries([((earlier if repeat else transfer_from),-1)]))
            put(request, 'm_endSegments', entries([(chosen,0)]))
            work = start_search.Invoke(None, [request,None,*options])
            try:
                put(work, 'FastestDuration', Int64(3*MINUTE))
                initial = label(earlier,None,base.Ticks-MINUTE,1024) if repeat else None
                prior_length = 2048 if repeat else 1024
                previous = label(transfer_from,initial,base.Ticks+40*10000000,prior_length)
                length = prior_length+1024+24000
                arguments = Array[Object]([work, label(chosen,previous,base.Ticks+3*MINUTE,length), UInt64(0)])
                path = list(result_path.Invoke(None, arguments))
                assert path == ([earlier,transfer_from,chosen] if repeat else [transfer_from,earlier,chosen])
                assert int(arguments[2]) == (length if repeat else length-24000+1000+1024)
            finally:
                end_search.Invoke(None, [work])
    finally:
        put(state, 'm_simulationTime', old_now)

check_first_service_loop()

common_a=scheduled_line(40,[0,0,5,10,15]);common_b=scheduled_line(41,[0,0,5,10,15])
ca1=node(1000,1,common_a);ca2=node(1000,2,common_a,[ca1],[0]);cb2=node(1000,2,common_b,[ca1],[0]);cb3=node(1000,3,common_b,[ca2,cb2],[0,0])
location_choice=new(A);put(location_choice,'m_startSegments',entries([(ca1,-1)]));put(location_choice,'m_endSegments',entries([(cb3,0)]));put(location_choice,'m_groupPenalty',UInt32(819200))
locations=[0,0]
for seed in range(2000):
    put(location_choice,'m_randomSeed',UInt64(seed));timed_search.Invoke(None,[location_choice,None,Int32(0),Int32(180),Int32(45)])
    path=list(A.GetField('m_result',F).GetValue(location_choice));locations[0 if path[1]==ca2 else 1]+=1
assert all(900<count<1100 for count in locations), 'equally useful common transfer locations must share demand'
print('equal common transfer location distribution',locations)

# A fast intermediate service can legitimately rejoin a later run on A.
local=scheduled_line(42,[0,0,5,95,100]);express=scheduled_line(43,[0,0,1],6)
la1=node(1000,1,local);la2=node(1000,2,local,[la1],[0]);ex1=node(1000,1,express,[la1],[0]);la3=node(1000,3,local,[la2,ex1],[0,0])
useful_return=new(A);put(useful_return,'m_startSegments',entries([(la1,-1)]));put(useful_return,'m_endSegments',entries([(la3,0)]));put(useful_return,'m_groupPenalty',UInt32(819200))
timed_search.Invoke(None,[useful_return,None,Int32(0),Int32(180),Int32(45)])
assert list(A.GetField('m_result',F).GetValue(useful_return) or [])==[la1,ex1,la3], 'a genuine express/local A-B-A improvement must remain legal'
assert int(forecast.Invoke(None,[useful_return,Int32(180),Int32(45)]))==DateTime(2013,6,5,8,20,0).Ticks

mix=helper.GetMethod('MixPassengerSeed',F)
assert mix is not None,'same-frame passenger requests need distinct stable seeds before enqueue'
person=new(game.GetType('CitizenData'));put(person,'m_gameState',state)
origin=new(game.GetType('BuildingData'));destination=new(game.GetType('BuildingData'))
put(origin,'m_objectID',UInt32(10));put(destination,'m_objectID',UInt32(20));put(person,'m_sourceLocation',origin);put(person,'m_targetLocation',destination)
seeds=[]
for identity in [1,2,1]:
    put(person,'m_citizenID',Int32(identity));a=new(A);put(a,'m_randomSeed',UInt64(77));mix.Invoke(None,[a,person]);seeds.append(int(A.GetField('m_randomSeed',F).GetValue(a)))
assert seeds[0]==seeds[2] and seeds[0]!=seeds[1], 'selection seed must depend on passenger identity, not worker scheduling'
put(duplicates,'m_startSegments',entries([(s,-100001),(s,-5001)]))
assert int(helper.GetMethod('RequestStartOffset',F).Invoke(None,[duplicates,s]))==-5001

# Compare the fast station snapshot against the independently expanded native
# occurrence list, including duplicate departures, weekday boundaries and ticks.
from System.Collections import Hashtable
station_line=scheduled_line(90,[0,0,15])
station_table=new(TT);station_rows=[]
for minute in [0,0,10,20,300,310,1430,1440,1450]:
    row=new(ROW);put(row,'m_departure',Int64(minute*MINUTE));station_rows.append(row)
put(station_table,'m_activeDays',Int32(65));put(station_table,'m_rows',arr(ROW,station_rows))
put(station_line,'m_timeTables',arr(TT,[station_table,None,station_table]))
helper.GetMethod('Changed',F).Invoke(None,None)
view=helper.GetMethod('TimedLine',F).Invoke(None,[Hashtable(),station_line])
fast_board=helper.GetMethod('TimedBoard',F);expanded=helper.GetMethod('ExpandedNextBoard',F)
checks=0
for day in [3,4,5,9,10]:
    for minute in [0,10,20,45,100,255,300,310,1385,1430,1439]:
        for tick_delta in [-1,0,1,2]:
            ticks=DateTime(2013,6,day).Ticks+minute*MINUTE+tick_delta
            for slot in [0,2]:
                for gap,buffer in [(180,45),(0,0),(15,5),(1440,90)]:
                    arguments=[station_line,Int32(slot),Int64(ticks),Int32(gap),Int32(buffer)]
                    expected=int(expanded.Invoke(None,arguments))
                    actual=int(fast_board.Invoke(None,[view,*arguments[1:]]))
                    assert actual==expected,(day,minute,tick_delta,slot,gap,buffer,actual,expected)
                    checks+=1
print('station snapshot matches expanded duplicate/boundary timetable',checks)
closed_view=helper.GetMethod('TimedLine',F).Invoke(None,[Hashtable(),station_line])
closed_type=closed_view.GetType()
closed_valid=closed_type.GetField('BoardClosedValid',F)
assert closed_valid is not None,'missing exact closed-service interval memo'
for slot in [0,2]:
    offset=int(ST.GetField('m_timeOffset',F).GetValue(L.GetField('m_stops',F).GetValue(station_line)[slot]))
    base=int(DateTime(2013,6,9).Ticks)+offset
    arguments=[closed_view,Int32(slot),Int64(base+100*MINUTE),Int32(180),Int32(45)]
    assert int(fast_board.Invoke(None,arguments))==-1
    assert bool(closed_valid.GetValue(closed_view))
    upper=int(closed_type.GetField('BoardClosedEnd',F).GetValue(closed_view))
    assert upper==int(DateTime(2013,6,9).Ticks)+255*MINUTE-1
    lower=int(closed_type.GetField('BoardClosedStart',F).GetValue(closed_view))
    assert lower==int(DateTime(2013,6,9).Ticks)+20*MINUTE+3,'initial rejection should cover the exact gap after the duplicate predecessor'
    for relative in [100*MINUTE,200*MINUTE,255*MINUTE-1,255*MINUTE,255*MINUTE+1,99*MINUTE]:
        args=[station_line,Int32(slot),Int64(base+relative),Int32(180),Int32(45)]
        assert int(fast_board.Invoke(None,[closed_view,*args[1:]]))==int(expanded.Invoke(None,args)),'closed interval changed a boarding boundary'
    for gap,buffer in [(180,-1),(15,5),(180,45)]:
        args=[station_line,Int32(slot),Int64(base+100*MINUTE),Int32(gap),Int32(buffer)]
        assert int(fast_board.Invoke(None,[closed_view,*args[1:]]))==int(expanded.Invoke(None,args)),'closed interval survived a parameter change'
        if buffer<0:assert not bool(closed_valid.GetValue(closed_view)),'negative buffers cannot cache a closed interval'
print('closed-service memo preserves upper+1 opening, earlier arrivals, station offsets and changed/negative buffers')
for minute in [0,10,300,310,1430]:
    for slot in [0,2,0,2]:
        offset=ST.GetField('m_timeOffset',F).GetValue(L.GetField('m_stops',F).GetValue(station_line)[slot])
        ticks=DateTime(2013,6,9).Ticks+minute*MINUTE+int(offset)
        arguments=[station_line,Int32(slot),Int64(ticks),Int32(180),Int32(45)]
        assert int(fast_board.Invoke(None,[view,*arguments[1:]]))==int(expanded.Invoke(None,arguments)),'a shared relative-time cache lost the station offset'

walk_cost=helper.GetMethod('TimedWalkCost',F);walk_ticks=helper.GetMethod('TimingWalk',F);proxy=helper.GetMethod('TimedProxy',F)
start_work=helper.GetMethod('StartTimedSearch',F);return_work=helper.GetMethod('ReturnTimedWork',F)
walk_probe=new(A);put(walk_probe,'m_startSegments',entries([(ca1,-1)]));put(walk_probe,'m_endSegments',entries([(ca1,0)]))
for frame,speed in [(300000,100),(1000000,100),(1,100),(1000000000,2000000000),(0,100),(300000,0)]:
    put(state,'m_frameTimeSpan',Int32(frame));put(state,'m_citizenSpeed',Int32(speed))
    work=start_work.Invoke(None,[walk_probe,None,Int32(0),Int32(180),Int32(45)])
    try:
        for ticks in [-1,0,1,9374,9375,9376,15624,15625,15626,2000000000,2147483646,2147483647,2147483648,4294967294,4294967295,4294967296,8000000000,600000000000,9223372036854775807]:
            expected=int(proxy.Invoke(None,[Int64(ticks),state]))
            actual=int(helper.GetMethod('TimedWorkProxy',F).Invoke(None,[work,Int64(ticks)]))
            assert actual==expected,('reduced proxy',frame,speed,ticks,actual,expected)
        for length in [0,1,2,3,1023,1024,1025,2147483647,2147483648,4294967294,4294967295]:
            ticks=walk_ticks.Invoke(None,[Int64(length//2),state])
            expected=int(proxy.Invoke(None,[Int64(ticks),state]))
            assert int(walk_cost.Invoke(None,[work,UInt32(length)]))==expected,(frame,speed,length)
    finally:return_work.Invoke(None,[work])
print('fast walk proxy matches tick conversion at normal and extreme settings')

# Exercise the indexed reverse path on real segment references, not a model.
put(state,'m_frameTimeSpan',Int32(1000000));put(state,'m_citizenSpeed',Int32(100))
manager=new(game.GetType('TransportManager'));put(manager,'m_firstLine',long_line);put(state,'m_transportManager',manager)
for stop,node_object in zip(long_stops,long_nodes):put(stop,'m_segment',node_object)
helper.GetMethod('ChangedGraph',F).Invoke(None,None)
indexed,indexed_job=long_request()
for step in range(20):
    put(layer,'m_queueFirst',None);put(layer,'m_queueLast',None);put(indexed,'m_next',None)
    A.GetMethod('Execute',F).Invoke(indexed,[layer])
    assert int(indexed_job.GetType().GetField('TimedSlicePops',F).GetValue(indexed_job))<=256,'cold topology work escaped the shared slice budget'
    if A.BaseType.GetField('m_ready',F).GetValue(indexed):break
assert A.BaseType.GetField('m_ready',F).GetValue(indexed)
assert indexed_job.GetType().GetField('TimedIndexed',F).GetValue(indexed_job),'real line graph did not use indexed reverse search'
assert list(A.GetField('m_result',F).GetValue(indexed))==long_nodes
assert int(A.GetField('m_length',F).GetValue(indexed))==650100
assert int(indexed_job.GetType().GetField('TimedTopologyPops',F).GetValue(indexed_job))>650,'cold construction work was not accounted for'
cached=helper.GetMethod('get_CachedTopology',F);topology=cached.Invoke(None,None)
assert topology is not None
helper.GetMethod('SetOffset',F).Invoke(None,[long_stops[1],Int64(10000001)])
assert cached.Invoke(None,None)==topology,'time learning must not rebuild immutable connection indices'
helper.GetMethod('ChangedLayer',F).Invoke(None,[new(game.GetType('PathManager+Layer'))])
assert cached.Invoke(None,None)==topology,'road graph edits must not rebuild transit topology'
helper.GetMethod('ChangedLayer',F).Invoke(None,[layer]);assert cached.Invoke(None,None) is None
put(long_nodes[-1],'m_connectedFrom',arr(S,[long_nodes[0]]));put(long_nodes[-1],'m_cLenFrom',arr(UInt32,[UInt32(50)]))
fresh=new(A);put(fresh,'m_startSegments',entries([(long_nodes[0],-1)]));put(fresh,'m_endSegments',entries([(long_nodes[-1],0)]))
work=start_work.Invoke(None,[fresh,None,Int32(0),Int32(180),Int32(45)])
try:
    helper.GetMethod('GetTopology',F).Invoke(None,[work])
    for step in range(1000):
        used=int(helper.GetMethod('StepTopologyBuild',F).Invoke(None,[work,Int32(31)]));assert used<=31
        if work.GetType().GetField('TopologyBuild',F).GetValue(work) is None:break
    rebuilt=helper.GetMethod('GetTopology',F).Invoke(None,[work]);assert rebuilt is not None and rebuilt!=topology
    index_method=rebuilt.GetType().GetMethod('Index',F)
    first_index=int(index_method.Invoke(rebuilt,[long_nodes[0]]));last_index=int(index_method.Invoke(rebuilt,[long_nodes[-1]]))
    incoming=rebuilt.GetType().GetField('Incoming',F).GetValue(rebuilt)
    assert list(incoming[last_index])==[first_index],'topology rebuild retained stale incoming connections'
finally:return_work.Invoke(None,[work])
foreign=scheduled_line(91,[0,1]);foreign_node=node(1000,0,foreign)
missing=new(A);put(missing,'m_startSegments',entries([(foreign_node,-1)]));put(missing,'m_endSegments',entries([(foreign_node,0)]))
work=start_work.Invoke(None,[missing,None,Int32(0),Int32(180),Int32(45)])
try:assert helper.GetMethod('GetTopology',F).Invoke(None,[work]) is None,'uncovered native endpoints need original reverse search, never false unreachable'
finally:return_work.Invoke(None,[work])
helper.GetMethod('BeginDrain',F).Invoke(None,None);helper.GetMethod('EndDrain',F).Invoke(None,None)
assert cached.Invoke(None,None) is None,'world drain retained the old transport graph'
print('indexed reverse path, fresh timings, graph fences and uncovered-endpoint fallback passed')

work_a=start_work.Invoke(None,[fresh,None,Int32(0),Int32(180),Int32(45)])
work_b=start_work.Invoke(None,[fresh,None,Int32(0),Int32(180),Int32(45)])
get_topology=helper.GetMethod('GetTopology',F);step_topology=helper.GetMethod('StepTopologyBuild',F)
get_build=lambda w:w.GetType().GetField('TopologyBuild',F).GetValue(w)
get_topology.Invoke(None,[work_a]);builder=get_build(work_a);assert builder is not None
get_topology.Invoke(None,[work_b]);assert get_build(work_b) is None,'two workers simultaneously rebuilt the same generation'
assert int(step_topology.Invoke(None,[work_a,Int32(17)]))<=17
return_work.Invoke(None,[work_a])
get_topology.Invoke(None,[work_b]);assert get_build(work_b)==builder,'a timing restart discarded useful topology construction progress'
helper.GetMethod('ChangedTopology',F).Invoke(None,None)
step_topology.Invoke(None,[work_b,Int32(17)])
assert cached.Invoke(None,None) is None,'a retired generation republished the previous world'
return_work.Invoke(None,[work_b])
helper.GetMethod('ChangedGraph',F).Invoke(None,None)
cancel_build,cancel_job=long_request()
put(layer,'m_queueFirst',None);put(layer,'m_queueLast',None)
A.GetMethod('Execute',F).Invoke(cancel_build,[layer])
cancel_work=cancel_job.GetType().GetField('TimedWork',F).GetValue(cancel_job)
assert get_build(cancel_work) is not None
helper.GetMethod('Cancel',F).Invoke(None,[cancel_build])
put(layer,'m_queueFirst',None);put(layer,'m_queueLast',None);put(cancel_build,'m_next',None)
A.GetMethod('Execute',F).Invoke(cancel_build,[layer])
assert A.BaseType.GetField('m_ready',F).GetValue(cancel_build)
assert cancel_job.GetType().GetField('TimedWork',F).GetValue(cancel_job) is None
assert get_build(cancel_work) is None,'cancelled request retained a partially built world'
helper.GetMethod('ChangedGraph',F).Invoke(None,None)
assert cached.Invoke(None,None) is None
print('cold topology single-builder, sliced work, restart reuse, retired publication and cancellation passed')

# Exact monotone queue oracle, including all 64 distance bits, ties, decreases,
# saturated keys and epoch reuse. The oracle uses arbitrary-precision integers.
from System import Activator
queue_type=game.GetType('CIM2ArrivalMargin+IndexedReverse');queue=Activator.CreateInstance(queue_type,True)
queue_begin=queue_type.GetMethod('Begin',F);queue_update=queue_type.GetMethod('Update',F);queue_pop=queue_type.GetMethod('Pop',F);queue_floor=queue_type.GetMethod('get_Floor',F)
queue_rng=Random(438197)
for size in [1,2,65,513,16,513]:
    queue_begin.Invoke(queue,[Int32(size)]);pending={};settled=set();last_key=0
    for step in range(size*12+100):
        if pending and queue_rng.randrange(3)==0:
            expected_node=min(pending,key=lambda index:pending[index]);expected_key=pending[expected_node][0]
            assert int(queue_floor.Invoke(queue,None))==expected_key
            actual_node=int(queue_pop.Invoke(queue,None));assert actual_node==expected_node,'monotone queue changed exact cost/tie priority'
            pending.pop(actual_node);settled.add(actual_node);last_key=expected_key
        else:
            available=[index for index in range(size) if index not in settled]
            if not available:break
            index=queue_rng.choice(available);tie=(index*0x9e3779b97f4a7c15)&U64
            if index in pending:
                old=pending[index][0]
                if old==last_key:continue
                cost=queue_rng.randrange(last_key,old)
            else:cost=min(U64,last_key+queue_rng.choice([0,1,1<<queue_rng.randrange(64),U64,queue_rng.getrandbits(64)]))
            pending[index]=(cost,tie);queue_update.Invoke(queue,[Int32(index),UInt64(cost),Int32(-1),UInt64(tie)])
        assert int(queue_type.GetField('Count',F).GetValue(queue))==len(pending)
    while pending:
        expected_node=min(pending,key=lambda index:pending[index]);assert int(queue_floor.Invoke(queue,None))==pending[expected_node][0]
        assert int(queue_pop.Invoke(queue,None))==expected_node;pending.pop(expected_node)
for key in [0,U64]:
    put(queue,'Epoch',Int32(2147483647));queue_begin.Invoke(queue,[Int32(65)])
    for index in range(65):queue_update.Invoke(queue,[Int32(index),UInt64(key),Int32(-1),UInt64(64-index)])
    assert [int(queue_pop.Invoke(queue,None)) for _ in range(65)]==list(reversed(range(65)))
queue_begin.Invoke(queue,[Int32(2)])
queue_update.Invoke(queue,[Int32(0),UInt64(1),Int32(-1),UInt64(42)]);queue_update.Invoke(queue,[Int32(1),UInt64(1),Int32(-1),UInt64(42)])
assert [int(queue_pop.Invoke(queue,None)) for _ in range(2)]==[0,1],'equal cost/tie aliases changed original binary-queue order'
print('reverse queue exact order, saturation, decrease-key, aliases and epoch reuse passed')

