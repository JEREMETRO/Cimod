using System;
using System.Collections;
using System.Threading;
using S = PathManager.Segment;
using A = PathManager.PathFindAction;

public static partial class CIM2ArrivalMargin {
 public class DeparturePattern {
  public LineData.TimeTable[] Tables;
  public ArrayList Phases=new ArrayList();
  public long[] Values;public int[] EqualRuns;
  public long Maximum;
  public int Revision;
 }
 static volatile Hashtable Patterns=new Hashtable();
 static int PatternRevision;
 public static int PatternBuilds;
 public static int DepartureListBuilds;
 public static int LowerBound(ArrayList data,long value) {
  int lo=0,hi=data.Count;
  while(lo<hi){int mid=lo+(hi-lo)/2;if((long)data[mid]<value)lo=mid+1;else hi=mid;}
  return lo;
 }
 public static DeparturePattern GetPattern(LineData line) {
  var tables=line==null?null:line.m_timeTables;if(tables==null)return null;
  int revision=Interlocked.CompareExchange(ref PatternRevision,0,0);var patterns=Patterns;
  var pattern=patterns[line] as DeparturePattern;
  if(pattern!=null && pattern.Revision==revision && pattern.Tables==tables)return pattern;
    pattern=new DeparturePattern();pattern.Tables=tables;pattern.Revision=revision;
    for(int ti=0;ti<pattern.Tables.Length;ti++) {
     var table=pattern.Tables[ti];var rows=table==null?null:table.m_rows;if(rows==null)continue;
     foreach(var row in rows) {
      long d=row.m_departure;if(d<0 || d>DateTime.MaxValue.Ticks-ti)continue;
      for(int day=0;day<7;day++) {
       if((table.m_activeDays & (1<<((day+1)%7)))==0 || d+ti>DateTime.MaxValue.Ticks-day*Day)continue;
       long origin=d+ti+day*Day;pattern.Maximum=Math.Max(pattern.Maximum,origin);pattern.Phases.Add(origin%(7*Day));
      }
     }
    }
    pattern.Phases.Sort();pattern.Values=(long[])pattern.Phases.ToArray(typeof(long));pattern.EqualRuns=new int[pattern.Values.Length];
    for(int i=0;i<pattern.Values.Length;i++)pattern.EqualRuns[i]=i>0 && pattern.Values[i]==pattern.Values[i-1]?pattern.EqualRuns[i-1]+1:1;
    Interlocked.Increment(ref PatternBuilds);
  lock(CacheGate){
   if(revision==Interlocked.CompareExchange(ref PatternRevision,0,0)){
    var copy=(Hashtable)Patterns.Clone();
    if(copy.Count>=1024 && !copy.ContainsKey(line)){object evict=null;foreach(object key in copy.Keys){evict=key;break;}if(evict!=null)copy.Remove(evict);}
    copy[line]=pattern;Patterns=copy;
   }
  }
  return pattern;
 }
 public static ArrayList Departures(LineData line,long arrival,long offset) {
  DepartureListBuilds++;
  var pattern=GetPattern(line);if(pattern==null)return new ArrayList();
  // Preserve the original behavior near DateTime's lower/upper bounds, where
  // not every service row has its first occurrence or offset is representable.
  if(offset<0 || offset>DateTime.MaxValue.Ticks-pattern.Maximum || arrival<offset+pattern.Maximum)return RawDepartures(line,arrival,offset);
  long week=7*Day,relative=arrival-offset,phase=relative%week,baseTime=relative-phase+offset;
  int split=LowerBound(pattern.Phases,phase+1);
  var times=new ArrayList();
  for(int part=0;part<2;part++) {
   for(int i=split;i<pattern.Phases.Count;i++) {
    long t=baseTime-week+(long)pattern.Phases[i];
    if(part!=0){if(t>DateTime.MaxValue.Ticks-week)continue;t+=week;}
    times.Add(t);
   }
   for(int i=0;i<split;i++) {
    long t=baseTime+(long)pattern.Phases[i];
    if(part!=0){if(t>DateTime.MaxValue.Ticks-week)continue;t+=week;}
    times.Add(t);
   }
  }
  return times;
 }
 // Virtual indexing of the exact sorted two-week occurrence list used by
 // Departures. No per-query ArrayList, boxed tick values, or sorting.
 static long DepartureAt(DeparturePattern pattern,int split,long basis,int index) {
  int count=pattern.Phases.Count,position=split+index;
  return basis-7*Day+(long)pattern.Phases[position%count]+(position/count)*(7*Day);
 }
 public static long NextBoard(LineData line,int index,long arrival,int gap,int buffer) {
  long busBoard;if(BusTryNextBoard(line,index,arrival,gap,buffer,out busBoard))return busBoard;
  if(!Ready(line,index) || line.m_timeTables==null || arrival<0)return -1;
  long offset=line.m_stops[index].m_timeOffset;
  if(arrival<offset)return -1;
  var pattern=GetPattern(line);
  if(pattern.Phases.Count==0)return -1;
  long week=7*Day,limit=DateTime.MaxValue.Ticks;
  if(offset<0 || offset>limit-pattern.Maximum || arrival<offset+pattern.Maximum || arrival>limit-week)
   return ExpandedNextBoard(line,index,arrival,gap,buffer);
  long relative=arrival-offset,phase=relative%week,basis=relative-phase+offset;
  int split=LowerBound(pattern.Phases,phase+1),count=2*pattern.Phases.Count;
  int lo=0,hi=count;
  while(lo<hi){int mid=lo+(hi-lo)/2;if(DepartureAt(pattern,split,basis,mid)<arrival)lo=mid+1;else hi=mid;}
  int next=lo;long gapTicks=(long)gap*Minute;
  while(next<count) {
   long boarding=DepartureAt(pattern,split,basis,next);
   bool starts=next==0 || boarding-DepartureAt(pattern,split,basis,next-1)>gapTicks;
   if(starts && boarding-arrival>(long)buffer*Minute)return -1;
   long last=boarding;
   while(last-arrival<10*Minute && ++next<count) {
    long following=DepartureAt(pattern,split,basis,next);
    if(following-last>gapTicks)break;
    last=following;
   }
   if(last-arrival>=10*Minute)return boarding;
  }
  return -1;
 }
 public const int LifetimeMinutes=10;
 const int ExplicitCancel=1, DeadlineCancel=2;
 public static int SearchLimit(){return 256;}
 // Diagnostic comparison: 0 skips alternate-branch proofs, 1 completes them,
 // 2 only proves cheap disconnections; unknown connectivity always searches.
 public static int PruneMode=0;
 public class TransitJob {
  public object WalkHandle;public bool WaitingForWalk;
  public A Action;
  public PathManager.Layer Layer;
  public GameState State;
  public CitizenData Owner;
  public BuildingData Target;
  public A.SegmentItem[] Starts,Ends;
  public long Created,Bucket;
  public bool PrepareAccessBeforeSearch;
  public long SearchDeadline=long.MaxValue;
  public int Gap,Buffer,Searches,Sets,EdgeCount,Generation,Cancelled,Completed,NativeNodes;
  public ulong Seed;
  public string Outcome;
  public bool Initial=true;
  public bool ServiceEnabled;
  public int TimedPops,TimedLabels;public bool TimedLimited,TimedIndexed;
  public bool TimedBudgetIncomplete;
  public object TimedWork;public int TimedSlices,TimedSlicePops,TimedHeuristicPops,TimedTopologyPops;
  public int TimedCacheChecks;public bool TimedCacheUsed,TimedCacheRejected,TimedCacheUpgraded;public uint TimedCacheScale;public ulong TimedCacheShift;
  public bool Selected;
  public Reachability Reach;
  public Queue Proofs=new Queue();
  public Hashtable BoardMemo=new Hashtable();
  public Work Pending;
  public Exclusion Current,Catalog;
  public Hashtable Seen=new Hashtable();
 }
 public class Reachability {
  public Hashtable Origins=new Hashtable(),Seen=new Hashtable();
  public Queue Queue=new Queue();
  public Exclusion Bans;
 }
 public static Reachability StartReach(A action,Exclusion bans) {
  var r=new Reachability();r.Bans=bans;
  if(action==null)return null;
  if(action.m_startSegments!=null)foreach(var x in action.m_startSegments)
   if(SegmentAllowed(action,x.m_segment) && Allowed(bans,null,x.m_segment))r.Origins[x.m_segment]=true;
  if(action.m_endSegments!=null)foreach(var x in action.m_endSegments)
   if(SegmentAllowed(action,x.m_segment) && !r.Seen.ContainsKey(x.m_segment)){r.Seen.Add(x.m_segment,true);r.Queue.Enqueue(x.m_segment);}
  return r;
 }
 // 0 = pending; 1 = connected; -1 = proven disconnected. No native temp fields.
 public static int ReachSlice(A action,Reachability r) {
  return ReachSliceLimited(action,r,512);
 }
 public static int ReachSliceLimited(A action,Reachability r,int limit) {
  if(r.Origins.Count==0)return -1;
  for(int count=0;count<limit && r.Queue.Count>0;count++) {
   var node=(S)r.Queue.Dequeue();if(r.Origins.ContainsKey(node))return 1;
   if(node.m_connectedFrom==null)continue;
   foreach(var from in node.m_connectedFrom) {
    if(!SegmentAllowed(action,from) || (from.m_typeMask & action.m_requiredMask)!=action.m_requiredMask ||
       !Allowed(r.Bans,from,node) || r.Seen.ContainsKey(from))continue;
    r.Seen.Add(from,true);r.Queue.Enqueue(from);
   }
  }
  return r.Queue.Count==0?-1:0;
 }
 public static bool ContainsProof(Exclusion candidate,Exclusion proof) {
  for(var p=proof;p!=null;p=p.Parent)if(Allowed(candidate,p.From,p.To))return false;
  return true;
 }
 static bool Proven(TransitJob job) {
  foreach(Exclusion proof in job.Proofs)if(ContainsProof(job.Current,proof))return true;
  return false;
 }
 public static long BoardFor(A action,LineData line,int index,long arrival,int gap,int buffer) {
  var job=action.CIM2_TransitJob as TransitJob;if(job==null)return NextBoard(line,index,arrival,gap,buffer);
  var cache=job.BoardMemo[line] as Hashtable;
  if(cache==null){if(job.BoardMemo.Count>=256)job.BoardMemo.Clear();cache=new Hashtable();job.BoardMemo[line]=cache;}
  string key=index.ToString()+":"+arrival.ToString();
  if(cache.ContainsKey(key))return (long)cache[key];
  long result=NextBoard(line,index,arrival,gap,buffer);
  if(cache.Count>=512)cache.Clear();cache[key]=result;return result;
 }
 static readonly object JobGate=new object();
 static readonly Hashtable ActiveJobs=new Hashtable();
 static int DataGeneration,Draining;

 public static GameState RequestState(A action) {
  if(action.m_startSegments!=null)foreach(var x in action.m_startSegments){var t=x.m_segment as TransportPathSegment;if(t!=null && t.m_line!=null)return t.m_line.m_gameState;}
  if(action.m_endSegments!=null)foreach(var x in action.m_endSegments){var t=x.m_segment as TransportPathSegment;if(t!=null && t.m_line!=null)return t.m_line.m_gameState;}
  return null;
 }
 public static void Enroll(int index,PathManager.Action request,int enabled,int gap,int buffer) {
  var action=request as A;
  // Audited v1.6.3 boundary: layer 3's sole PathFindAction producer is
  // CitizenData.TickIdle's passenger request. Roads use other layers.
  if(index!=3 || (enabled==0 && !RoutingOptimizationEnabled()) || action==null || action.CIM2_TransitJob!=null)return;
  var state=RequestState(action);if(state==null)return;
  var job=new TransitJob();job.Action=action;job.State=state;job.Created=state.m_simulationTime.Ticks;
  job.Bucket=-1;job.Generation=-1;job.Gap=gap;job.Buffer=buffer;job.Seed=action.m_randomSeed;
  job.ServiceEnabled=enabled!=0;
  job.PrepareAccessBeforeSearch=RoutingOptimizationEnabled() && action.CIM2_AccessWalk!=null;
  job.Starts=action.m_startSegments;job.Ends=action.m_endSegments;
  action.CIM2_TransitJob=job;
  Monitor.Enter(JobGate);
  try {if(Draining!=0)job.Cancelled=ExplicitCancel;ActiveJobs[action]=job;}finally{Monitor.Exit(JobGate);}
 }
 static bool OwnerChanged(TransitJob job){
  return job.Owner!=null && (job.Owner.m_pathFindAction!=job.Action || job.Owner.m_targetLocation!=job.Target);
 }
 static long Deadline(TransitJob job){
  return job.PrepareAccessBeforeSearch?Interlocked.Read(ref job.SearchDeadline):job.Created+LifetimeMinutes*Minute;
 }
 static bool DeadlineReached(TransitJob job){return job.State.m_simulationTime.Ticks>=Deadline(job);}
 static void StartSearchDeadline(TransitJob job){
  if(job.PrepareAccessBeforeSearch && Deadline(job)==long.MaxValue)
   Interlocked.CompareExchange(ref job.SearchDeadline,job.State.m_simulationTime.Ticks+LifetimeMinutes*Minute,long.MaxValue);
 }
 public static bool IsCancelled(TransitJob job) {
  return Interlocked.CompareExchange(ref job.Cancelled,0,0)!=0 || OwnerChanged(job) || DeadlineReached(job);
 }
 public static void Bind(CitizenData owner) {
  var a=owner.m_pathFindAction;var job=a==null?null:a.CIM2_TransitJob as TransitJob;
  if(job!=null){job.Target=owner.m_targetLocation;job.Owner=owner;}
 }
 public static void CancelCitizen(CitizenData owner){Cancel(owner.m_pathFindAction);}
 public static bool Poll(CitizenData owner) {
  var a=owner.m_pathFindAction;var job=a==null?null:a.CIM2_TransitJob as TransitJob;
  if(job==null)return true;
  int cancellation=Interlocked.CompareExchange(ref job.Cancelled,0,0);
  bool ownerChanged=OwnerChanged(job);
  if(cancellation!=0 || ownerChanged || (DeadlineReached(job) && (!job.PrepareAccessBeforeSearch || !a.m_ready))) {
   CancelJob(job,cancellation!=0?cancellation:ownerChanged?ExplicitCancel:DeadlineCancel);
   // Detach instead of publishing completion while the worker still owns a.
   var empty=new A();empty.m_ready=true;owner.m_pathFindAction=empty;return true;
  }
  if(!a.m_ready)return false;
  // Native Action.Execute sets ready before releasing this monitor. Acquire
  // publication visibility without turning that final handoff into a wait.
  if(!Monitor.TryEnter(a,0))return false;
  try {if(!a.m_ready)return false;}finally{Monitor.Exit(a);}
  if(a.m_result==null){CIM2WalkTiming.ForgetAccess(a);return true;}
  bool valid;
  a.m_startSegments=job.Starts;a.m_endSegments=job.Ends;
  try {valid=!Stale(job) && (!job.ServiceEnabled || FailureOnSimulationThread(a,job.Gap,job.Buffer)<0) && !Stale(job);}
  finally{a.m_startSegments=null;a.m_endSegments=null;}
  if(valid && CIM2WalkTiming.GameAccessCurrent(a) && (job.WalkHandle==null || CIM2WalkTiming.InspectStatus(job.WalkHandle,job.State)==1)){job.WalkHandle=null;CIM2WalkTiming.ForgetAccess(a);return true;}
  if(job.Searches>=SearchLimit()){CIM2WalkTiming.ForgetAccess(a);a.m_result=null;a.m_length=0;return true;}
  Monitor.Enter(JobGate);
  try {
   if(Draining!=0 || IsCancelled(job)){
    if(DeadlineReached(job) && !OwnerChanged(job) && Draining==0 && job.Cancelled==0)job.Outcome="timeout";
    CIM2WalkTiming.ForgetAccess(a);a.m_result=null;a.m_length=0;return true;
   }
   a.m_ready=false;a.m_result=null;a.m_length=0;
   a.m_startSegments=job.Starts;a.m_endSegments=job.Ends;
   job.Completed=0;job.Outcome=null;job.Bucket=-1;ActiveJobs[a]=job;job.Layer.AddAction(a);
  }finally{Monitor.Exit(JobGate);}
  return false;
 }
 public static void Cancel(A action) {
  var job=action==null?null:action.CIM2_TransitJob as TransitJob;
  if(job!=null)CancelJob(job,ExplicitCancel);
 }
 static void CancelJob(TransitJob job,int reason){
  Interlocked.CompareExchange(ref job.Cancelled,reason,0);
  lock(JobGate){if(job.WaitingForWalk)Complete(job,false);else if(job.Completed!=0)CIM2WalkTiming.ForgetAccess(job.Action);}
 }
 public static void Changed() {
  ChangedTopology();
  Interlocked.Increment(ref DataGeneration);
  Interlocked.Increment(ref PatternRevision);Patterns=new Hashtable();ResetWindowCache();
 }
 public static void ChangedRouting(){Interlocked.Increment(ref DataGeneration);}
 public static void ChangedGraph(){CIM2WalkTiming.InvalidateWalkRoads();Interlocked.Increment(ref DataGeneration);ChangedTopology();ResetWindowCache();}
 public static void ChangedLayer(PathManager.Layer layer){if(layer.CIM2_TransitLayer)ChangedGraph();}
 public static void ChangedSegment(PathManager.Layer layer,S segment,uint length,uint quality,uint cost) {
  if(layer.CIM2_TransitLayer && segment!=null &&
     (segment.m_length!=length || segment.m_quality!=quality || segment.m_cost!=cost))ChangedRouting();
 }
 public static void SetOffset(LineData.Stop stop,long value){if(stop.m_timeOffset!=value){stop.m_timeOffset=value;ChangedRouting();}}
 public static void SetDirty(LineData.Stop stop,bool value){if(stop.m_pathDirty!=value){stop.m_pathDirty=value;ChangedRouting();}}
 static long ReturnBucket(long duration){return duration<=0?0:(duration/(5*Minute)+(duration%(5*Minute)==0?0:1));}
 public static void SetDuration(LineData line,long value){if(line.m_estimatedDuration!=value){long before=ReturnBucket(line.m_estimatedDuration-line.m_departureOffset);line.m_estimatedDuration=value;ChangedRouting();if(before!=ReturnBucket(value-line.m_departureOffset))ResetWindowCache();}}
 public static void SetDepartureOffset(LineData line,long value){if(line.m_departureOffset!=value){long before=ReturnBucket(line.m_estimatedDuration-line.m_departureOffset);line.m_departureOffset=value;ChangedRouting();if(before!=ReturnBucket(line.m_estimatedDuration-value))ResetWindowCache();}}
 public static void BeginDrain() {
  Monitor.Enter(JobGate);
  try {
   Draining++;
   var sleeping=new ArrayList();
   foreach(TransitJob job in ActiveJobs.Values){
    Interlocked.CompareExchange(ref job.Cancelled,ExplicitCancel,0);
    if(job.WaitingForWalk)sleeping.Add(job);
   }
   foreach(TransitJob job in sleeping)Complete(job,false);
  }
  finally{Monitor.Exit(JobGate);}
  Changed();
 }
 public static void EndDrain() {
  Monitor.Enter(JobGate);try{if(Draining>0)Draining--;}finally{Monitor.Exit(JobGate);}
  // A search already validating when cancellation arrived may have rebuilt a
  // pattern during the drain. Release its world references after synchronization.
  Changed();
 }
 // Injector replaces this body with a nonvirtual base Action.Execute call.
 public static void Publish(A action,PathManager.Layer layer) {throw new NotImplementedException();}
 static void Complete(TransitJob job,bool success) {
  if(Interlocked.Exchange(ref job.Completed,1)!=0)return;
  if(job.WaitingForWalk)CIM2WalkTiming.Forget(job.Action);
  job.WaitingForWalk=false;if(!success)job.WalkHandle=null;
  var a=job.Action;
  if(success)job.Outcome="success";
  else if(job.Cancelled==DeadlineCancel)job.Outcome="timeout";
  else if(job.Cancelled!=0 || OwnerChanged(job))job.Outcome="cancelled";
  else if(DeadlineReached(job))job.Outcome="timeout";
  else if(job.Outcome==null)job.Outcome=job.TimedBudgetIncomplete?"timed_budget":
   job.Searches>=SearchLimit() || job.Sets>=MaxExclusionSets?"budget":"no_candidate";
  if(!success){CIM2WalkTiming.ForgetAccess(a);a.m_result=null;a.m_length=0;}
  a.m_startSegments=null;a.m_endSegments=null;a.CIM2_TransitSnapshot=null;
  job.Pending=null;job.Current=null;job.Catalog=null;job.Reach=null;DropTimedWork(job);job.Seen.Clear();job.Proofs.Clear();job.BoardMemo.Clear();
  Monitor.Enter(JobGate);try{ActiveJobs.Remove(a);}finally{Monitor.Exit(JobGate);}
  Publish(a,job.Layer);
 }
 static void Requeue(TransitJob job) {
  var a=job.Action;a.m_result=null;a.m_length=0;
  Monitor.Enter(JobGate);
  try {
   if(Draining!=0 || IsCancelled(job)){Complete(job,false);return;}
   job.Layer.AddAction(a);
  }finally{Monitor.Exit(JobGate);}
 }
 static void ResetSearch(TransitJob job) {
  job.Pending=null;job.Current=null;job.Catalog=null;job.Seen.Clear();job.EdgeCount=0;job.Initial=true;
  job.Selected=false;job.Reach=null;job.Proofs.Clear();job.BoardMemo.Clear();
  job.TimedPops=0;job.TimedLabels=0;job.TimedLimited=job.TimedBudgetIncomplete=false;
  DropTimedWork(job);job.TimedSlices=0;job.TimedSlicePops=0;
  job.Bucket=job.State.m_simulationTime.Ticks/(5*Minute);
  job.Generation=Interlocked.CompareExchange(ref DataGeneration,0,0);
  // A timetable search validates each line at the actual transfer time. A
  // city snapshot at departure would exclude first services opening en route.
  job.Action.CIM2_TransitSnapshot=job.ServiceEnabled && !(RoutingOptimizationEnabled() && TimedRequest(job.Action))
   ?GetWindow(job.State,job.Gap,job.Buffer):null;
 }
 static bool Stale(TransitJob job) {
  return (job.ServiceEnabled && job.Bucket!=job.State.m_simulationTime.Ticks/(5*Minute)) || job.Generation!=Interlocked.CompareExchange(ref DataGeneration,0,0);
 }
 static void Alternatives(TransitJob job,int fail) {
  var rejected=job.Action.m_result;Work batch=null,tail=null;
  for(int i=fail;i>=0 && job.Sets<MaxExclusionSets;i--) {
   S from=i==0?null:rejected[i-1],to=rejected[i];
   if(!Allowed(job.Current,from,to))continue;
   var edge=job.Catalog;
   while(edge!=null && (edge.From!=from || edge.To!=to))edge=edge.Parent;
   if(edge==null){edge=new Exclusion();edge.From=from;edge.To=to;edge.Id=job.EdgeCount++;edge.Parent=job.Catalog;job.Catalog=edge;}
   var b=new Exclusion();b.From=from;b.To=to;b.Parent=job.Current;b.Id=edge.Id;
   string key=Key(b);if(job.Seen.ContainsKey(key))continue;
   job.Seen.Add(key,true);job.Sets++;
   var w=new Work();w.Bans=b;if(batch==null)batch=w;else tail.Next=w;tail=w;
  }
  if(tail!=null){tail.Next=job.Pending;job.Pending=batch;}
 }
 public static bool CheckCancelled(A action) {
  var job=action.CIM2_TransitJob as TransitJob;
  return job!=null && (++job.NativeNodes%256)==0 && IsCancelled(job);
 }
 public static void WakeWalkRequests(GameState state){
  for(int i=0;i<16;i++){
   if(!Monitor.TryEnter(JobGate,0))return;
   try{
    bool valid;var action=CIM2WalkTiming.TakeWake(state,out valid);if(action==null)return;
    var job=action.CIM2_TransitJob as TransitJob;
    if(job==null || !job.WaitingForWalk || job.Completed!=0)continue;
    if(Draining!=0 || IsCancelled(job)){Complete(job,false);continue;}
    if(!valid){job.Outcome=Object.ReferenceEquals(job.State,state)?"access_measurement_failed":"cancelled";Complete(job,false);continue;}
    var queue=job.Layer.CIM2_WalkQueueGate();
    if(queue==null){job.Outcome="access_measurement_failed";Complete(job,false);continue;}
    if(!Monitor.TryEnter(queue,0)){CIM2WalkTiming.DeferWake(state,action);return;}
    try{job.WaitingForWalk=false;job.Layer.AddAction(action);}finally{Monitor.Exit(queue);}
   }finally{Monitor.Exit(JobGate);}
  }
 }
 public static bool TryBatch(A action,PathManager.Layer layer) {
  var job=action.CIM2_TransitJob as TransitJob;if(job==null)return false;
  job.Layer=layer;layer.CIM2_TransitLayer=true;
  if(job.Completed!=0)return true;
  try {
   if(IsCancelled(job) || (job.Searches>=SearchLimit() && job.TimedWork==null)){Complete(job,false);return true;}
   if(Stale(job))ResetSearch(job);
   if(job.Searches>=SearchLimit() && job.TimedWork==null){Complete(job,false);return true;}
   bool optimized=RoutingOptimizationEnabled();
   bool usesWalk=optimized && (action.CIM2_AccessWalk!=null || TimedRequest(action));
   bool timed=usesWalk && job.ServiceEnabled;
   if(usesWalk && CIM2WalkTiming.InspectStatus(job.WalkHandle,job.State)!=1){
    object handle=CIM2WalkTiming.GameWalkHandle(job.State);
    if(handle==null){
     lock(JobGate){
      if(Draining!=0 || IsCancelled(job)){Complete(job,false);return true;}
      if(CIM2WalkTiming.Hold(job.State,action,out handle)){job.WaitingForWalk=true;return true;}
     }
    }
    if(job.WalkHandle!=null && !Object.ReferenceEquals(job.WalkHandle,handle))ResetSearch(job);
    job.WalkHandle=handle;
   }
   if(usesWalk && action.CIM2_AccessWalk!=null){
    A.SegmentItem[] starts,ends;int status;
    lock(JobGate){
     status=CIM2WalkTiming.GameAccessViewWithDeadline(job.WalkHandle,action,Deadline(job),out starts,out ends);
     if(status==0){job.WaitingForWalk=true;return true;}
    }
    if(status==2){Requeue(job);return true;}
    if(status!=1){job.Outcome="access_measurement_failed";Complete(job,false);return true;}
    if(starts.Length==0 || ends.Length==0){job.Outcome="access_disconnected";Complete(job,false);return true;}
    job.Starts=action.m_startSegments=starts;job.Ends=action.m_endSegments=ends;
   }
   // Access preparation and route search share one deadline; only the first search starts it.
   StartSearchDeadline(job);
   if(!job.Selected && job.TimedWork==null) {
    if(job.Initial){job.Initial=false;}else {
     if(job.Pending==null){Complete(job,false);return true;}
     job.Current=job.Pending.Bans;job.Pending=job.Pending.Next;
    }
    if(Proven(job)){if(job.Pending==null)Complete(job,false);else Requeue(job);return true;}
    job.Reach=timed || (job.Current!=null && PruneMode==0)?null:StartReach(action,job.Current);job.Selected=true;
   }
   int reachable=timed?1:job.Current==null?ReachSlice(action,job.Reach):
    (PruneMode==0?1:ReachSliceLimited(action,job.Reach,PruneMode==2?64:512));
   if(reachable==0 && job.Current!=null && PruneMode==2)reachable=1;
   if(reachable==0){Requeue(job);return true;}
   job.Selected=false;job.Reach=null;
   if(reachable<0) {
    if(job.Proofs.Count>=128)job.Proofs.Dequeue();job.Proofs.Enqueue(job.Current);
    if(job.Pending==null){if(job.Searches==0)job.Outcome="disconnected";Complete(job,false);}else Requeue(job);return true;
   }
   action.m_result=null;action.m_length=0;action.m_randomSeed=job.Seed;job.NativeNodes=0;
   if(timed){
    if(!TimedSlice(job)){
     if(IsCancelled(job)){Complete(job,false);return true;}
     if(Stale(job))ResetSearch(job);Requeue(job);return true;
    }
   }else{
    job.Searches++;
    if(optimized)SearchCorrected(action,job.Current,CorrectedMaxLines());
    else {
     RunNative(action,layer,job.Current);
     // Match the native search's random state for subsequent timetable retries.
     if(job.Searches==1)job.Seed=action.m_randomSeed;
    }
   }
   if(IsCancelled(job)){Complete(job,false);return true;}
   if(Stale(job) || usesWalk && CIM2WalkTiming.InspectStatus(job.WalkHandle,job.State)!=1){ResetSearch(job);Requeue(job);return true;}
   if(action.m_result!=null) {
    int fail=job.ServiceEnabled?Failure(action,job.Gap,job.Buffer):-1;
    if(fail<0){Complete(job,true);return true;}
    Alternatives(job,fail);
   }
   if(job.Pending==null || job.Searches>=SearchLimit())Complete(job,false);else Requeue(job);
  }catch{Complete(job,false);throw;}
  return true;
 }
}
