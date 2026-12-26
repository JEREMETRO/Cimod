using System;
using S = PathManager.Segment;
using A = PathManager.PathFindAction;

// All arithmetic below is integer game DateTime ticks. No UI, wall clock or RNG.
public static partial class CIM2ArrivalMargin {
 const long Minute = 600000000L, Day = 864000000000L;
 public const int MaxAdditionalSearches=255, MaxExclusionSets=4096;
 public class Exclusion { public S From, To; public Exclusion Parent; public int Id; }
 public class Work { public Exclusion Bans; public Work Next; }

 public class Snapshot {
  public GameState State; public long Bucket; public int Gap,Buffer,Version;
  public System.Collections.Hashtable Lines=new System.Collections.Hashtable();
 }
 static readonly object CacheGate=new object();
 static volatile Snapshot Cached;
 static int WindowVersion;
 public static void ResetWindowCache() {
  System.Threading.Interlocked.Increment(ref WindowVersion);Cached=null;
 }
 public static System.Collections.ArrayList RawDepartures(LineData line,long arrival,long offset) {
  long week=7*Day, limit=DateTime.MaxValue.Ticks;
  var times=new System.Collections.ArrayList();
  for(int tableIndex=0;tableIndex<line.m_timeTables.Length;tableIndex++) {
   var table=line.m_timeTables[tableIndex];
   if(table==null || table.m_rows==null)continue;
   foreach(var row in table.m_rows) {
    long d=row.m_departure;
    if(d<0 || offset>limit-tableIndex || d>limit-offset-tableIndex)continue;
    long origin=d+offset+tableIndex;
    for(int day=0;day<7;day++) {
     if((table.m_activeDays & (1<<((day+1)%7)))==0 || origin>limit-day*Day)continue;
     long first=origin+day*Day;
     // Each active weekday repeats weekly. Keep its nearest occurrence on
     // either side of arrival; raw >24h rows retain their service weekday.
     long weeks=arrival>=first ? (arrival-first)/week : 0;
     long t=first+weeks*week;
     times.Add(t);
     if(t<=limit-week)times.Add(t+week);
    }
   }
  }
  times.Sort();
  return times;
 }
 public static bool WindowActive(LineData line,long now,int gap,int buffer) {
  if(BusHasRoutingSchedule(line))return true;
  if(line==null || line.m_timeTables==null)return false;
  // Unknown UI duration must not manufacture a false disconnection. Precise
  // arrival validation still runs after search. Normal saves contain duration.
  long duration=line.m_estimatedDuration-line.m_departureOffset;
  if(duration<=0)return true;
  duration=((duration+5*Minute-1)/(5*Minute))*(5*Minute);
  var times=Departures(line,now,0);
  long first=-1,last=-1;
  for(int i=0;i<=times.Count;i++) {
   long t=i<times.Count ? (long)times[i] : -1;
   if(first>=0 && (i==times.Count || t-last>(long)gap*Minute)) {
    if(now>=first-(long)buffer*Minute && now-last<duration)return true;
    first=-1;
   }
   if(i<times.Count){if(first<0)first=t;last=t;}
  }
  return false;
 }
 public static Snapshot GetWindow(GameState state,int gap,int buffer) {
  if(state==null || state.m_transportManager==null)return null;
  long now=state.m_simulationTime.Ticks,bucket=now/(5*Minute);
  int version=System.Threading.Interlocked.CompareExchange(ref WindowVersion,0,0);var cached=Cached;
  if(cached!=null && cached.Version==version && cached.State==state && cached.Bucket==bucket && cached.Gap==gap && cached.Buffer==buffer)return cached;
   var snap=new Snapshot();snap.State=state;snap.Bucket=bucket;snap.Gap=gap;snap.Buffer=buffer;snap.Version=version;
   var visited=new System.Collections.Hashtable();
   for(var line=state.m_transportManager.m_firstLine;line!=null && !visited.ContainsKey(line);line=line.m_nextLine) {
    visited.Add(line,true);
    if(line.m_active && line.m_complete && WindowActive(line,now,gap,buffer))snap.Lines.Add(line,true);
   }
   if(version==System.Threading.Interlocked.CompareExchange(ref WindowVersion,0,0))Cached=snap;return snap;
 }
 public static bool SegmentAllowed(A action,S segment) {
  if(segment==null)return false;
  var t=segment as TransportPathSegment;
  var snap=action.CIM2_TransitSnapshot as Snapshot;
  return t==null || (PassengerSegmentAllowed(t) && (snap==null || (t.m_line!=null && snap.Lines.ContainsKey(t.m_line))));
 }
 public static bool Prepare(A action,int gap,int buffer) {
  action.CIM2_TransitSnapshot=null;
  GameState state=null;
  if(action.m_startSegments!=null)foreach(var item in action.m_startSegments) {
   var t=item.m_segment as TransportPathSegment;
   if(t!=null && t.m_line!=null){state=t.m_line.m_gameState;break;}
  }
  if(state==null && action.m_endSegments!=null)foreach(var item in action.m_endSegments) {
   var t=item.m_segment as TransportPathSegment;
   if(t!=null && t.m_line!=null){state=t.m_line.m_gameState;break;}
  }
  var snapshot=GetWindow(state,gap,buffer);action.CIM2_TransitSnapshot=snapshot;
  if(snapshot==null)return true; // Non-transit requests keep native behavior.
  if(action.m_startSegments==null || action.m_endSegments==null)return false;
  var origins=new System.Collections.Hashtable();
  foreach(var item in action.m_startSegments)if(SegmentAllowed(action,item.m_segment))origins[item.m_segment]=true;
  if(origins.Count==0)return false;
  object walkLayout=RoutingOptimizationEnabled() && TimedRequest(action)?StageWalkHandle(state):null;
  var seen=new System.Collections.Hashtable();var queue=new System.Collections.Queue();
  foreach(var item in action.m_endSegments)if(SegmentAllowed(action,item.m_segment) && !seen.ContainsKey(item.m_segment)) {seen.Add(item.m_segment,true);queue.Enqueue(item.m_segment);}
  while(queue.Count>0) {
   var node=(S)queue.Dequeue();if(origins.ContainsKey(node))return true;
   var links=walkLayout==null?node.m_connectedFrom:CIM2WalkTiming.PlanningLinks(walkLayout,node,true);
   if(links==null)continue;
   foreach(var from in links) {
    if(!SegmentAllowed(action,from) || (from.m_typeMask & action.m_requiredMask)!=action.m_requiredMask || seen.ContainsKey(from))continue;
    seen.Add(from,true);queue.Enqueue(from);
   }
  }
  return false;
 }

 public static bool Ready(LineData line, int index) {
  if (line == null || line.m_stops == null || index < 0 || index >= line.m_stops.Length) return false;
  if(BusHasRoutingSchedule(line))return BusContinuationAllowed(line,index,index) && line.m_stops[index]!=null && line.m_stops[index].m_timeOffset>=0;
  // Depot-to-first-stop routing does not define passenger timetable offsets.
  // Its completed request can remain attached until the next TickPaths.
  for (int i=index==0 ? 0 : 1; i<=index; i++) {
   var stop = line.m_stops[i];
   if (stop == null || stop.m_timeOffset < 0) return false;
   // Stop i owns the route i -> i+1, not the route arriving at i.
   // Native vehicles request a path at every departure, even with valid
   // offsets. A pending request alone is not geometry invalidation.
   if ((i<index || index==0) && stop.m_pathDirty) return false;
  }
  // Stop 0 is the depot; TickRunningVehicles starts its scan at 1.
  // The first passenger stop (normally index 1) is also a zero reference.
  if(index<=1 || line.m_stops[index].m_timeOffset>0)return true;
  for(int i=1;i<index;i++)
   if(line.m_stops[i].m_stop==null || line.m_stops[i].m_stop.CanStopHere())return false;
  return true;
 }
 public static void InvalidateOffsets(LineData line) {
  if (line.m_stops == null) return;
  ChangedRouting();
  try{for (int i=0;i<line.m_stops.Length;i++) if (line.m_stops[i]!=null) line.m_stops[i].m_timeOffset=0;}
  finally{ChangedRouting();}
 }
 public static bool CanBoard(LineData line, int index, long arrival, int gap, int buffer) {
  return NextBoard(line,index,arrival,gap,buffer) >= 0;
 }
 // Merge actual dated departures across midnight and table boundaries. A gap
 // strictly greater than the configured limit separates operating periods.
 public static long ExpandedNextBoard(LineData line, int index, long arrival, int gap, int buffer) {
  long busBoard;if(BusTryNextBoard(line,index,arrival,gap,buffer,out busBoard))return busBoard;
  if (!Ready(line,index) || line.m_timeTables == null || arrival < 0) return -1;
  long offset=line.m_stops[index].m_timeOffset;
  if (arrival < offset) return -1;
  var times=Departures(line,arrival,offset);
  int next=LowerBound(times,arrival);
  long gapTicks=(long)gap*Minute;
  while(next<times.Count) {
   long boarding=(long)times[next];
   bool starts=next==0 || boarding-(long)times[next-1]>gapTicks;
   if(starts && boarding-arrival>(long)buffer*Minute)return -1;
   // Only follow the period far enough to establish the ten-minute margin.
   // Continuous 24h service has no artificial end at midnight or Sunday.
   long last=boarding;
   while(last-arrival<10*Minute && ++next<times.Count) {
    long following=(long)times[next];
    if(following-last>gapTicks)break;
    last=following;
   }
   if(last-arrival>=10*Minute)return boarding;
   // With a large buffer, the next period may already be eligible even
   // though the nearest departure lacks sufficient last-service margin.
  }
  return -1;
 }

 public static long WalkTicks(long distance, GameState state) {
  if(distance<=0)return 0;
  if(state==null || state.m_frameTimeSpan<=0 || state.m_citizenSpeed<=0)return -1;
  long speed=512L*state.m_citizenSpeed/100; // CharacterObject default, planning estimate.
  if(speed<=0)return -1;
  return (distance*16L*state.m_frameTimeSpan+speed-1)/speed;
 }
 public static long Connection(S from,S to) {
  if(to.m_connectedFrom==null)return 0;
  for(int i=0;i<to.m_connectedFrom.Length;i++)if(to.m_connectedFrom[i]==from)return to.GetConnectionLengthFrom(i);
  return 0;
 }
 // Return the first failing boarding index, or -1. Native suffix cost is never ETA.
 public static int Failure(A action,int gap,int buffer){return FailureCore(action,gap,buffer,false);}
 // Only Poll calls this from the simulation step, which owns live stop
 // offsets/dirty flags. A proof is local to this call and a contiguous ride.
 public static int FailureOnSimulationThread(A action,int gap,int buffer){return FailureCore(action,gap,buffer,true);}
 static bool FailureNextReady(LineData line,int index){
  int next=index+1;
  if(index>0 && next>0 && next<line.m_stops.Length && line.m_stops[next]!=null && line.m_stops[next].m_timeOffset>0)
   return !line.m_stops[index].m_pathDirty;
  return Ready(line,next);
 }
 static int FailureCore(A action,int gap,int buffer,bool linear) {
  S[] path=action.m_result;
  if(path==null || path.Length==0)return -1;
  GameState state=null;
  for(int i=0;i<path.Length;i++) {
   var t=path[i] as TransportPathSegment;
   if(t!=null && t.m_line!=null) {state=t.m_line.m_gameState;break;}
  }
  if(state==null) {
   for(int i=0;i<path.Length;i++)if(path[i] is TransportPathSegment)return i;
   return -1;
  }
  long time=state.m_simulationTime.Ticks;
  int startOffset=RequestStartOffset(action,path[0]);
  // TickIdle encodes its origin walk as -1 - 2*distance, not as a road prefix.
  if(startOffset<0) {
   long walk=WalkTicks((-(long)startOffset-1)/2,state);
   if(walk<0)return 0; time+=walk;
  }
  var job=action.CIM2_TransitJob as TransitJob;
  bool physical=RoutingOptimizationEnabled() && TimedRequest(action);
  object walkHandle=physical?(job==null?CIM2WalkTiming.GameWalkHandle(state):job.WalkHandle):null;
  TransportPathSegment previous=null;LineData readyLine=null;int readyIndex=-1;
  for(int i=0;i<path.Length;i++) {
   var t=path[i] as TransportPathSegment;
   if(!PassengerTransitionAllowed(previous,t) || (t!=null && !PassengerSegmentAllowed(t)))return i;
   bool continuing=t!=null && previous!=null && previous.m_line==t.m_line && previous.m_stopIndex+1==t.m_stopIndex;
   if(i>0) {
    long distance;
    if(physical && !continuing){if(PlanningDirectedDistance(action,walkHandle,previous,t,out distance)!=1)return i;}
    else distance=Connection(path[i-1],path[i])/2;
    long walk=WalkTicks(distance,state); if(walk<0)return i; time+=walk;
   }
   if(t!=null) {

    if(!continuing) {
     long board=BoardFor(action,t.m_line,t.m_stopIndex,time,gap,buffer);
     if(board<0)return i; time=board;
    }
    if(i+1<path.Length) {
     int next=t.m_stopIndex+1;
     bool reuse=linear && continuing && readyLine==t.m_line && readyIndex==t.m_stopIndex;
     if(!(reuse?FailureNextReady(t.m_line,t.m_stopIndex):Ready(t.m_line,next)))return i;
     readyLine=t.m_line;readyIndex=next;
     long duration=t.m_line.m_stops[next].m_timeOffset-t.m_line.m_stops[t.m_stopIndex].m_timeOffset;
     if(duration<0)return i; time+=duration;
    }
   } else if(i+1<path.Length) {
    long length=path[i].m_length;
    if(i==0 && startOffset>0)length=Math.Max(0,length-startOffset);
    long walk=WalkTicks(length,state); if(walk<0)return i; time+=walk;
   }
   previous=t;
  }
  return PassengerTransitionAllowed(previous,null)?-1:path.Length-1;
 }
 public static bool Allowed(Exclusion bans,S from,S to) {
  for(var b=bans;b!=null;b=b.Parent)if(b.From==from && b.To==to)return false;
  return PassengerTransitionAllowed(from as TransportPathSegment,to as TransportPathSegment);
 }
 // Stage execution validates only the uncompleted suffix. Its first boarding
 // uses the actual stopped vehicle departure, never a different future bus.
 // Original Failure and its worker ownership remain unchanged.
 public static bool StageRemaining(S[] path,int start,int count,LineData line,int index,long departure,int gap,int buffer) {
  if(path==null||line==null||line.m_gameState==null||start<0||count<=0||start+count>path.Length)return false;
  GameState state=line.m_gameState;long now=state.m_simulationTime.Ticks;
  if(!CanBoard(line,index,now,gap,buffer)||departure<now)return false;
  long time=departure;TransportPathSegment previous=null;
  for(int i=start;i<path.Length;i++) {
   S node=i<start+count?line.m_stops[index+i-start].m_segment:path[i];
   var t=node as TransportPathSegment;if(t==null||t.m_line==null || !PassengerSegmentAllowed(t) || !PassengerTransitionAllowed(previous,t))return false;
   bool continuing=previous!=null&&previous.m_line==t.m_line&&previous.m_stopIndex+1==t.m_stopIndex;
   if(previous!=null&&!continuing) {
    // Missing graph linkage cannot be estimated as a zero-duration walk.
    long distance;
    if(RoutingOptimizationEnabled()){
     if(StageTransferDistance(StageWalkHandle(state),state,previous,t,out distance)!=1)return false;
    }else{
     bool linked=false;if(node.m_connectedFrom!=null)foreach(S from in node.m_connectedFrom)if(from==previous){linked=true;break;}
     if(!linked)return false;
     distance=Connection(previous,node)/2;
    }
    long walk=WalkTicks(distance,state);if(walk<0||time>DateTime.MaxValue.Ticks-walk)return false;time+=walk;
    long board=NextBoard(t.m_line,t.m_stopIndex,time,gap,buffer);if(board<0)return false;time=board;
   }
   // As in Failure, the terminal ride has no subsequent boarding to validate.
   // An unlearned destination offset cannot reject an otherwise valid bus.
   if(i+1<path.Length){
    int next=t.m_stopIndex+1;if(!Ready(t.m_line,next))return false;
    long duration=t.m_line.m_stops[next].m_timeOffset-t.m_line.m_stops[t.m_stopIndex].m_timeOffset;
    if(duration<0||time>DateTime.MaxValue.Ticks-duration)return false;time+=duration;
   }
   previous=t;
  }
  return true;
 }
 // Canonical exclusion sets avoid retrying the same subproblem through
 // different rejected prefixes. IDs are local to this search, never serialized.
 public static string Key(Exclusion b) {
  int count=0;for(var x=b;x!=null;x=x.Parent)count++;
  int[] ids=new int[count];int used=0;
  for(var x=b;x!=null;x=x.Parent) {
   int i=used++;while(i>0 && ids[i-1]>x.Id){ids[i]=ids[i-1];i--;}ids[i]=x.Id;
  }
  // Repeated concatenation allocates every growing prefix, quadratic in the
  // exclusion depth. Keep the identical canonical key with one final string.
  var result=new System.Text.StringBuilder(count*6);
  for(int i=0;i<count;i++){result.Append(ids[i]);result.Append(',');}
  return result.ToString();
 }
 // Replaced by a direct call to the cloned native Execute IL by the injector.
 public static void RunNative(A action,PathManager.Layer layer,Exclusion bans) { throw new NotImplementedException(); }
 public static void Finish(A action,PathManager.Layer layer,int enabled,int gap,int buffer) {
  if(enabled==0 || action.m_result==null)return;
  int fail=Failure(action,gap,buffer); if(fail<0)return;
  // A rejected prefix, not a whole line, is excluded. Each subproblem differs by
  // one edge, retaining paths that reach the same boarding stop by a faster walk.
  Work pending=null; Exclusion current=null,catalog=null; int edgeCount=0;
  var seen=new System.Collections.Hashtable();
  ulong seed=action.m_randomSeed;
  int searches=0;
  while(searches<SearchLimit()-1) {
   if(action.m_result!=null) {
    S[] rejected=action.m_result;
    Work batch=null,tail=null;
    for(int i=fail;i>=0 && seen.Count<MaxExclusionSets;i--) {
     S from=i==0 ? null : rejected[i-1]; S to=rejected[i];
     if(!Allowed(current,from,to))continue;
     var edge=catalog;
     while(edge!=null && (edge.From!=from || edge.To!=to))edge=edge.Parent;
     if(edge==null){edge=new Exclusion();edge.From=from;edge.To=to;edge.Id=edgeCount++;edge.Parent=catalog;catalog=edge;}
     var b=new Exclusion();b.From=from;b.To=to;b.Parent=current;b.Id=edge.Id;
     string key=Key(b);if(seen.ContainsKey(key))continue;seen.Add(key,true);
     var w=new Work();w.Bans=b;
     if(batch==null)batch=w;else tail.Next=w;tail=w;
    }
    if(tail!=null){tail.Next=pending;pending=batch;}
   }
   if(pending==null){action.m_result=null;action.m_length=0;return;}
   current=pending.Bans;pending=pending.Next;
   action.m_result=null;action.m_length=0;action.m_randomSeed=seed;
   searches++;RunNative(action,layer,current);
   if(action.m_result==null)continue;
   fail=Failure(action,gap,buffer); if(fail<0)return;
  }
  // Deterministic work budget: never let alternative enumeration monopolize
  // the simulation worker. No unvalidated result may escape on exhaustion.
  action.m_result=null;action.m_length=0;
 }
}
