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
 const int CandidateTimer=6,WaitingCandidateTimer=5;
 const int CandidateDeferred=0,CandidateRestarted=1,CandidateTerminal=-1;
 const int ExplicitCancel=1, DeadlineCancel=2;
 public static int SearchLimit(){return 256;}
 // Diagnostic comparison: 0 skips alternate-branch proofs, 1 completes them,
 // 2 only proves cheap disconnections; unknown connectivity always searches.
 public static int PruneMode=0;
 public class TransitJob {
  public object WalkHandle;public bool WaitingForWalk,PartialWalk,ResumeAfterStationReach;
  public long AttemptOrigin=-1;
  public A Action;
  public PathManager.Layer Layer;
  public GameState State;
  public CitizenData Owner;
  public BuildingData Target,Source;
  public A.SegmentItem[] Starts,Ends;
  public long Created,Bucket;
  public bool PrepareAccessBeforeSearch;
  public long SearchDeadline=long.MaxValue;
  public int Gap,Buffer,Searches,Sets,EdgeCount,Generation,Cancelled,Completed,NativeNodes;
  public ulong Seed;
  public ulong InitialSeed;
  public int CandidateRoad,CandidateGraph,CandidateRetries;
  public bool CandidateStamped;
  public object AccessReceipt;
  public int[] QualityReads;
  public string Outcome;
  public bool Initial=true;
  public bool ServiceEnabled;
  public int TimedPops,TimedLabels;public bool TimedLimited,TimedIndexed;
  public bool TimedBudgetIncomplete;
  public long TimedRetryOrigin=-1;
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
   var owner=action.CIM2_TransitJob as TransitJob;
   var links=owner==null || owner.WalkHandle==null?node.m_connectedFrom:CIM2WalkTiming.PlanningLinks(owner.WalkHandle,node,true);
   if(links==null)continue;
   foreach(var from in links) {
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
 static readonly Hashtable PendingCandidateRetries=new Hashtable();
 static int DataGeneration,CandidateGraphGeneration,Draining;
 static volatile int pendingCandidateRetryCount;
 sealed class CandidateRetry {
  public GameState State;
  public BuildingData Source,Target;
  public ulong Seed;
  public long Created,Deadline;
  public int Count,Searches,Sets;
 }
 sealed class CandidateCapture {
  public CitizenData Owner;
  public A Action;
  public CandidateRetry Retry;
  public int Road,Graph;
 }
 static readonly LocalDataStoreSlot CandidateCaptureSlot=Thread.AllocateDataSlot();
 static CandidateCapture CapturingCandidates(){return Thread.GetData(CandidateCaptureSlot) as CandidateCapture;}

 static int CandidateGraph(){return Interlocked.CompareExchange(ref CandidateGraphGeneration,0,0);}
 static void BeginCandidateCapture(CitizenData owner){
  var input=CapturingCandidates();
  if(input==null){input=new CandidateCapture();Thread.SetData(CandidateCaptureSlot,input);}
  input.Owner=owner;input.Action=null;input.Retry=null;
  input.Road=CIM2WalkTiming.WalkRoadEpoch();input.Graph=CandidateGraph();
 }
 public static void EndCandidateCapture(CitizenData owner){
  var input=CapturingCandidates();
  if(input==null || !Object.ReferenceEquals(input.Owner,owner))return;
  input.Owner=null;input.Action=null;input.Retry=null;
  if(pendingCandidateRetryCount!=0)TakeCandidateRetry(owner);
 }
 static CandidateRetry TakeCandidateRetry(CitizenData owner){
  lock(JobGate){
   var retry=PendingCandidateRetries[owner] as CandidateRetry;
   PendingCandidateRetries.Remove(owner);pendingCandidateRetryCount=PendingCandidateRetries.Count;
   return retry;
  }
 }
 static void BindCandidateCapture(A action,CitizenData owner){
  var input=CapturingCandidates();
  if(input==null || !Object.ReferenceEquals(input.Owner,owner))return;
  input.Action=action;
  input.Retry=pendingCandidateRetryCount==0?null:TakeCandidateRetry(owner);
  var retry=input.Retry;
  if(retry==null)return;
  if(Object.ReferenceEquals(retry.State,owner.m_gameState) && Object.ReferenceEquals(retry.Source,owner.m_sourceLocation) &&
     Object.ReferenceEquals(retry.Target,owner.m_targetLocation))action.m_randomSeed=retry.Seed;
  else input.Retry=null;
 }
 // One save scope per world. A detached chain uses the same native queue
 // links, but is invisible to native fence markers until the save ends.
 sealed class TransitSavePause {
  public readonly GameState State;
  public int Depth;
  public PathManager.Layer Layer;
  public PathManager.Action First,Last,RetryFirst,RetryLast;
  public TransitSavePause(GameState state){State=state;}
 }
 static readonly Hashtable TransitSavePauses=new Hashtable();
 static volatile int ActiveTransitSaves;
 static readonly LocalDataStoreSlot TransitSaveSlot=Thread.AllocateDataSlot();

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
  job.Bucket=-1;job.Generation=-1;job.Gap=gap;job.Buffer=buffer;job.InitialSeed=job.Seed=action.m_randomSeed;
  job.ServiceEnabled=enabled!=0;
  job.PrepareAccessBeforeSearch=RoutingOptimizationEnabled() && action.CIM2_AccessWalk!=null;
  job.Starts=action.m_startSegments;job.Ends=action.m_endSegments;
  var captured=CapturingCandidates();
  if(captured!=null && Object.ReferenceEquals(captured.Action,action)){
   job.CandidateStamped=true;job.CandidateRoad=captured.Road;job.CandidateGraph=captured.Graph;
   var retry=captured.Retry;
   if(retry!=null){
    job.Created=retry.Created;job.SearchDeadline=retry.Deadline;job.CandidateRetries=retry.Count;
    job.Searches=retry.Searches;job.Sets=retry.Sets;
   }
  }
  action.CIM2_TransitJob=job;
  Monitor.Enter(JobGate);
  try {if(Draining!=0)job.Cancelled=ExplicitCancel;ActiveJobs[action]=job;}finally{Monitor.Exit(JobGate);}
 }
 static bool OwnerChanged(TransitJob job){
  return job.Owner!=null && (job.Owner.m_pathFindAction!=job.Action || job.Owner.m_targetLocation!=job.Target ||
    job.Owner.m_sourceLocation!=job.Source);
 }
 static bool CandidateChanged(TransitJob job){
  return job.CandidateStamped && (job.CandidateRoad!=CIM2WalkTiming.WalkRoadEpoch() || job.CandidateGraph!=CandidateGraph());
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
  if(job!=null){job.Source=owner.m_sourceLocation;job.Target=owner.m_targetLocation;job.Owner=owner;}
 }
 public static void CancelCitizen(CitizenData owner){
  if(pendingCandidateRetryCount!=0)TakeCandidateRetry(owner);
  Cancel(owner.m_pathFindAction);
 }
 // Boarded and moving citizens stay under the native owner. Only a citizen
 // already waiting at a boarding point can wait for inconclusive topology.
 public static bool MayAdvanceDeliveredTransit(CitizenData owner){
  if(!RoutingOptimizationEnabled() || owner.m_currentTransport!=null || owner.m_currentStop==null ||
     owner.m_character==null || !owner.m_character.m_atDestination || owner.m_timer>0)return true;
  var data=owner.m_transportPath;int start=owner.m_transportIndex;
  if(data==null || data.m_path==null || (uint)start>=(uint)data.m_path.Length || owner.m_gameState==null)return true;
  int walk=CIM2WalkTiming.GameWalkPreparationStatus(owner.m_gameState);
  if(!CIM2WalkTiming.WalkMutationPending() && walk!=0 && walk!=2)return true;
  var segment=data.m_path[start] as TransportPathSegment;
  var line=segment==null?null:segment.m_line;
  if(line==null || !line.m_active || !line.m_complete ||
     line.m_lineEditTime>=data.m_pathFindTime || !Object.ReferenceEquals(line.m_gameState,owner.m_gameState))return false;
  var stops=line.m_stops;int index=segment.m_stopIndex;
  if(stops==null || index<0 || index>=stops.Length-1)return false;
  var here=stops[index];var ahead=stops[index+1];
  return here!=null && here.m_stop!=null && ahead!=null && ahead.m_stop!=null &&
   Object.ReferenceEquals(here.m_segment,segment) && Object.ReferenceEquals(here.m_stop,owner.m_currentStop.m_stop);
 }
 static int RetryNativeCandidates(TransitJob job,CitizenData owner){
  lock(JobGate){
   if(DeadlineReached(job)){job.Outcome="timeout";return CandidateTerminal;}
   if(OwnerChanged(job) || job.Cancelled!=0){job.Outcome="cancelled";return CandidateTerminal;}
   if(!job.CandidateStamped || owner.m_timer!=WaitingCandidateTimer){
    job.Outcome="candidate_stage_changed";return CandidateTerminal;
   }
   if(Draining!=0 || TransitSavePauses.ContainsKey(job.State) || CIM2WalkTiming.WalkMutationPending())return CandidateDeferred;
   if(job.PrepareAccessBeforeSearch){
    int walk=CIM2WalkTiming.GameWalkRoadAccessHandle(job.State)!=null?1:CIM2WalkTiming.GameWalkPreparationStatus(job.State);
    if(walk==0 || walk==2)return CandidateDeferred;
    if(walk!=1){job.Outcome="walk_rebuild_failed";return CandidateTerminal;}
   }
   if(job.Searches>=SearchLimit() || job.Sets>=MaxExclusionSets){
    job.Outcome="retry_budget";return CandidateTerminal;
   }
   PendingCandidateRetries[owner]=new CandidateRetry{State=job.State,Source=owner.m_sourceLocation,Target=owner.m_targetLocation,
    Seed=job.InitialSeed,Created=job.Created,Deadline=Deadline(job),Count=job.CandidateRetries+1,Searches=job.Searches,Sets=job.Sets};
   pendingCandidateRetryCount=PendingCandidateRetries.Count;
   owner.m_pathFindAction=null;owner.m_timer=CandidateTimer;
  }
  job.Outcome="stale_candidates";job.WalkHandle=null;job.AccessReceipt=null;
  CIM2WalkTiming.ForgetAccess(job.Action);return CandidateRestarted;
 }
 public static bool Poll(CitizenData owner) {
  var a=owner.m_pathFindAction;var job=a==null?null:a.CIM2_TransitJob as TransitJob;
  if(job==null){
   if(a==null && owner.m_timer==CandidateTimer && RoutingOptimizationEnabled())BeginCandidateCapture(owner);
   return true;
  }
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
  // A terminal negative has the same handoff boundary as a positive route.
  // Suspension or a partially applied graph edit must not become a no-route.
  if(job.CandidateStamped && (CIM2WalkTiming.WalkMutationPending() || ActiveTransitSaves!=0 ||
     Interlocked.CompareExchange(ref Draining,0,0)!=0) && !DeadlineReached(job))return false;
  if(a.m_result==null && (job.Outcome=="timeout" || job.Outcome=="cancelled")){
   job.AccessReceipt=null;CIM2WalkTiming.ForgetAccess(a);return true;
  }
  bool staleEndpoints=CandidateChanged(job) ||
   !CIM2WalkTiming.GameAccessReceiptCurrent(job.AccessReceipt,owner.m_sourceLocation,owner.m_targetLocation);
  if(job.CandidateStamped && (staleEndpoints || (a.m_result==null && job.Generation>=0 && Stale(job)))){
   if(RetryNativeCandidates(job,owner)!=CandidateTerminal)return false;
   job.AccessReceipt=null;job.WalkHandle=null;
   CIM2WalkTiming.ForgetAccess(a);a.m_result=null;a.m_length=0;return true;
  }
  if(a.m_result==null){job.AccessReceipt=null;CIM2WalkTiming.ForgetAccess(a);return true;}
  bool valid;
  a.m_startSegments=job.Starts;a.m_endSegments=job.Ends;
  try {valid=!Stale(job) && (!job.ServiceEnabled || FailureOnSimulationThread(a,job.Gap,job.Buffer)<0) && !Stale(job);}
  catch(StationReadUnavailable){valid=false;}
  finally{a.m_startSegments=null;a.m_endSegments=null;}
  if(valid && !CandidateChanged(job) && CIM2WalkTiming.GameAccessCurrent(a) &&
     (job.WalkHandle==null || PlanningStationStatus(job,job.WalkHandle,job.State)==1)){
   if(job.PartialWalk && CIM2WalkTiming.InspectStatus(job.WalkHandle,job.State)==0)Interlocked.Increment(ref partialRoutesDelivered);
   job.WalkHandle=null;job.AccessReceipt=null;CIM2WalkTiming.ForgetAccess(a);return true;
  }
  if(job.Searches>=SearchLimit()){CIM2WalkTiming.ForgetAccess(a);a.m_result=null;a.m_length=0;return true;}
  Monitor.Enter(JobGate);
  try {
   if(IsCancelled(job)){
    if(DeadlineReached(job) && !OwnerChanged(job) && job.Cancelled==0)job.Outcome="timeout";
    CIM2WalkTiming.ForgetAccess(a);a.m_result=null;a.m_length=0;return true;
   }
   if(Draining!=0 || TransitSavePauses.ContainsKey(job.State) || CIM2WalkTiming.WalkMutationPending())return false;
   a.m_ready=false;a.m_result=null;a.m_length=0;
   a.m_startSegments=job.Starts;a.m_endSegments=job.Ends;
   job.Completed=0;job.Outcome=null;job.AccessReceipt=null;job.Bucket=-1;ActiveJobs[a]=job;job.Layer.AddAction(a);
  }finally{Monitor.Exit(JobGate);}
  return false;
 }
 public static void Cancel(A action) {
  var job=action==null?null:action.CIM2_TransitJob as TransitJob;
  if(job!=null)CancelJob(job,ExplicitCancel);
 }
 static void CancelJob(TransitJob job,int reason){
  Interlocked.CompareExchange(ref job.Cancelled,reason,0);
  lock(JobGate){
   if(job.WaitingForWalk)Complete(job,false);
   else if(job.Completed!=0){job.AccessReceipt=null;CIM2WalkTiming.ForgetAccess(job.Action);}
  }
 }
 public static void Changed() {
  ChangedTopology();
  Interlocked.Increment(ref DataGeneration);
  Interlocked.Increment(ref PatternRevision);Patterns=new Hashtable();ResetWindowCache();
 }
 public static void ChangedRouting(){Interlocked.Increment(ref DataGeneration);}
 public static void ChangedGraph(){
  CIM2WalkTiming.InvalidateWalkRoads();Interlocked.Increment(ref DataGeneration);Interlocked.Increment(ref CandidateGraphGeneration);
  ChangedTopology();ResetWindowCache();
 }
 public static void ChangedLayer(PathManager.Layer layer){if(layer.CIM2_TransitLayer)ChangedGraph();}
 public static void ChangedSegment(PathManager.Layer layer,S segment,uint length,uint quality,uint cost) {
  if(!layer.CIM2_TransitLayer || segment==null)return;
  if(segment.m_length!=length || segment.m_cost!=cost){ChangedRouting();return;}
  if(segment.m_quality==quality)return;
  // An entry is proof for exactly one revision. A concurrent reader that
  // sees a revision before its entry is published must retry conservatively.
  int revision=Interlocked.Increment(ref DataGeneration);
  long stamp=((long)revision<<32)|(uint)QualityBit(segment);
  Interlocked.Exchange(ref QualityChanges[revision & (QualityHistory-1)],stamp);
 }
 public static void SetOffset(LineData.Stop stop,long value){if(stop.m_timeOffset!=value){stop.m_timeOffset=value;ChangedRouting();}}
 public static void SetDirty(LineData.Stop stop,bool value){if(stop.m_pathDirty!=value){stop.m_pathDirty=value;ChangedRouting();}}
 static long ReturnBucket(long duration){return duration<=0?0:(duration/(5*Minute)+(duration%(5*Minute)==0?0:1));}
 public static void SetDuration(LineData line,long value){if(line.m_estimatedDuration!=value){long before=ReturnBucket(line.m_estimatedDuration-line.m_departureOffset);line.m_estimatedDuration=value;ChangedRouting();if(before!=ReturnBucket(value-line.m_departureOffset))ResetWindowCache();}}
 public static void SetDepartureOffset(LineData line,long value){if(line.m_departureOffset!=value){long before=ReturnBucket(line.m_estimatedDuration-line.m_departureOffset);line.m_departureOffset=value;ChangedRouting();if(before!=ReturnBucket(line.m_estimatedDuration-value))ResetWindowCache();}}
 public static void BeginTransitSave(GameState state){
  lock(JobGate){
   var existing=Thread.GetData(TransitSaveSlot) as TransitSavePause;
   if(existing!=null){
    if(!Object.ReferenceEquals(existing.State,state))
     throw new InvalidOperationException("Cannot save a second transit world inside a save");
    existing.Depth++;
    return;
   }
   var pause=new TransitSavePause(state);
   TransitSavePauses.Add(state,pause);
   pause.Depth=1;Thread.SetData(TransitSaveSlot,pause);ActiveTransitSaves++;
  }
 }
 public static bool SavingPathManager(PathManager manager){
  var pause=Thread.GetData(TransitSaveSlot) as TransitSavePause;
  return pause!=null && Object.ReferenceEquals(pause.State.m_pathManager,manager);
 }
 static bool HoldForTransitSave(TransitJob job,bool continuation){
  // Caller owns JobGate and the Action has already been removed from Layer3.
  var pause=TransitSavePauses[job.State] as TransitSavePause;
  if(pause==null || job.Owner==null || IsCancelled(job))return false;
  if(pause.Layer!=null && !Object.ReferenceEquals(pause.Layer,job.Layer))
   throw new InvalidOperationException("Transit save crossed path layers");
  pause.Layer=job.Layer;
  if(continuation){
   if(pause.RetryLast==null)pause.RetryFirst=job.Action;else pause.RetryLast.m_next=job.Action;
   pause.RetryLast=job.Action;
  }else{
   if(pause.Last==null)pause.First=job.Action;else pause.Last.m_next=job.Action;
   pause.Last=job.Action;
  }
  return true;
 }
 public static void EndTransitSave(GameState state){
  lock(JobGate){
   var pause=Thread.GetData(TransitSaveSlot) as TransitSavePause;
   if(pause==null || !Object.ReferenceEquals(pause.State,state) || --pause.Depth!=0)return;
   Thread.SetData(TransitSaveSlot,null);ActiveTransitSaves--;TransitSavePauses.Remove(state);
   if(pause.RetryFirst!=null){
    if(pause.Last==null)pause.First=pause.RetryFirst;else pause.Last.m_next=pause.RetryFirst;
    pause.Last=pause.RetryLast;pause.RetryFirst=pause.RetryLast=null;
   }
   if(pause.First==null)return;
   var layer=pause.Layer;
   var queue=layer.CIM2_WalkQueueGate();
   if(queue==null){DrainSavedTransit(pause.First);return;}
   // Same lock and tail insertion as native Layer.AddAction. No individual
   // actions are allocated, rerun, or waited on by the save thread.
   lock(queue){
    if(layer.m_queueLast==null)layer.m_queueFirst=pause.First;
    else layer.m_queueLast.m_next=pause.First;
    layer.m_queueLast=pause.Last;
    Monitor.Pulse(queue);
   }
  }
 }
 public static int TransitSaveProjection(CitizenData owner){
  var action=owner.m_pathFindAction;
  if(action==null)return 0;
  var job=action.CIM2_TransitJob as TransitJob;
  if(job==null || !Object.ReferenceEquals(job.Owner,owner))return 0;
  var pause=Thread.GetData(TransitSaveSlot) as TransitSavePause;
  if(pause==null || !Object.ReferenceEquals(pause.State,owner.m_gameState))return 0;
  if(action.m_ready){
   // A ready result held back by a temporary save can still be obsolete.
   // Read only version fields here; physical pose checks belong to Poll.
   if(!job.CandidateStamped || owner.m_timer!=WaitingCandidateTimer ||
      (!CandidateChanged(job) && (job.Generation<0 || !Stale(job))))return 0;
   return IsCancelled(job)?2:1;
  }
  // Native PathFindAction save data has no inputs or queue. A not-ready
  // serialized action would block stock TickIdle forever after a reload.
  // Cancelled and superseded work goes directly to the native empty-action path.
  return job.Completed==0 && !IsCancelled(job)?1:2;
 }
 static void DrainSavedTransit(PathManager.Action first){
  for(var action=first;action!=null;){
   var next=action.m_next;action.m_next=null;
   var job=(TransitJob)((A)action).CIM2_TransitJob;
   Interlocked.CompareExchange(ref job.Cancelled,ExplicitCancel,0);
   Complete(job,false);
   action=next;
  }
 }
 public static void BeginDrain() {
  Monitor.Enter(JobGate);
  try {
   Draining++;
   PendingCandidateRetries.Clear();
   pendingCandidateRetryCount=0;
   var sleeping=new ArrayList();
   foreach(TransitJob job in ActiveJobs.Values){
    Interlocked.CompareExchange(ref job.Cancelled,ExplicitCancel,0);
    if(job.WaitingForWalk)sleeping.Add(job);
   }
   foreach(TransitJob job in sleeping)Complete(job,false);
   foreach(TransitSavePause pause in TransitSavePauses.Values){
    DrainSavedTransit(pause.First);DrainSavedTransit(pause.RetryFirst);
    pause.First=pause.Last=pause.RetryFirst=pause.RetryLast=null;
   }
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
  job.AccessReceipt=CIM2WalkTiming.CaptureGameAccessReceipt(a);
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
   if(ActiveTransitSaves!=0 && HoldForTransitSave(job,true))return;
   job.Layer.AddAction(a);
  }finally{Monitor.Exit(JobGate);}
 }
 // The ring stores no game references. Collisions in the per-search filter
 // cause extra rechecks only. Never advance the original revision on a hit:
 // later slices can still encounter an edge changed during an earlier slice.
 const int QualityHistory=64, QualityWords=128;
 static readonly long[] QualityChanges=new long[QualityHistory];
 static int QualityBit(S segment){
  uint h=unchecked((uint)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(segment));
  return (int)((h^(h>>16)^(h>>5)) & (QualityWords*32-1));
 }
 static uint ReadQuality(A action,S segment){
  var job=action.CIM2_TransitJob as TransitJob;
  if(job!=null && job.QualityReads!=null){
   int bit=QualityBit(segment);
   job.QualityReads[bit>>5]|=1<<(bit&31);
  }
  return segment.m_quality;
 }
 static int ReadPlatformQuality(A action,IStopData platform){
  // Unrecognised providers and depots may derive quality from mutable stock.
  var job=action.CIM2_TransitJob as TransitJob;
  if(job!=null && platform.GetType()!=typeof(StopData))job.QualityReads=null;
  return platform.GetQuality();
 }
 static bool UnrelatedQualityChanges(TransitJob job,int current){
  int origin=job.Generation;
  var reads=job.QualityReads;
  if(reads==null || origin<0 || current<=origin || current-origin>QualityHistory)return false;
  for(int v=current;v>origin;v--){
   long stamp=Interlocked.Read(ref QualityChanges[v & (QualityHistory-1)]);
   if((int)(stamp>>32)!=v)return false;
   int bit=unchecked((int)stamp);
   if((reads[bit>>5] & (1<<(bit&31)))!=0)return false;
  }
  return current==Interlocked.CompareExchange(ref DataGeneration,0,0);
 }
 static void ResetSearch(TransitJob job) {
  job.Pending=null;job.Current=null;job.Catalog=null;job.Seen.Clear();job.EdgeCount=0;job.Initial=true;
  job.Selected=false;job.Reach=null;job.Proofs.Clear();job.BoardMemo.Clear();
  job.TimedPops=0;job.TimedLabels=0;job.TimedLimited=job.TimedBudgetIncomplete=false;
  DropTimedWork(job);job.TimedRetryOrigin=job.AttemptOrigin=-1;job.ResumeAfterStationReach=false;job.TimedSlices=0;job.TimedSlicePops=0;
  job.Bucket=job.State.m_simulationTime.Ticks/(5*Minute);
  job.Generation=Interlocked.CompareExchange(ref DataGeneration,0,0);
  if(job.QualityReads!=null)Array.Clear(job.QualityReads,0,job.QualityReads.Length);
  // A timetable search validates each line at the actual transfer time. A
  // city snapshot at departure would exclude first services opening en route.
  job.Action.CIM2_TransitSnapshot=job.ServiceEnabled && !(RoutingOptimizationEnabled() && TimedRequest(job.Action))
   ?GetWindow(job.State,job.Gap,job.Buffer):null;
 }
 static bool Stale(TransitJob job) {
  if(job.ServiceEnabled && job.Bucket!=job.State.m_simulationTime.Ticks/(5*Minute))return true;
  int current=Interlocked.CompareExchange(ref DataGeneration,0,0);
  return job.Generation!=current && !UnrelatedQualityChanges(job,current);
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
 // The optional scheduler replaces this no-op. Both normal and asynchronous
 // continuations use the exact same timed search and final validation.
 static bool QueueTimedSlice(TransitJob job,PathManager.Layer layer){return false;}
 public static void ResumeTimedSlice(TransitJob job,bool finished,bool retry){
  try{
   if(IsCancelled(job)){Complete(job,false);return;}
   var work=(TimedSearchWork)job.TimedWork;
   work.ParallelTopology=null;
   if(Stale(job) || CIM2WalkTiming.InspectStatus(job.WalkHandle,job.State)!=1 ||
      work.ProxyFrame!=job.State.m_frameTimeSpan || work.ProxyCitizenSpeed!=job.State.m_citizenSpeed){
    ResetSearch(job);Requeue(job);return;
   }
   if(retry){
    // Reuse the selected exclusion set, seed and origin in the serial replay.
    job.TimedRetryOrigin=work.Origin;job.Selected=true;job.Searches--;
    DropTimedWork(job);job.TimedSlices=job.TimedSlicePops=0;Requeue(job);return;
   }
   if(!finished){Requeue(job);return;}
   FinishTimedSlice(job,work);
   FinishBatch(job,true);
  }catch{Complete(job,false);throw;}
 }
 static void FinishBatch(TransitJob job,bool usesWalk){
  if(IsCancelled(job)){Complete(job,false);return;}
  if(Stale(job) || usesWalk && PlanningStationStatus(job,job.WalkHandle,job.State)!=1){ResetSearch(job);Requeue(job);return;}
  var action=job.Action;
  if(action.m_result!=null){
   int fail=job.ServiceEnabled?Failure(action,job.Gap,job.Buffer):-1;
   if(fail<0){Complete(job,true);return;}
   Alternatives(job,fail);
  }
  if(job.Pending==null || job.Searches>=SearchLimit())Complete(job,false);else Requeue(job);
 }
 public static bool TryBatch(A action,PathManager.Layer layer) {
  var job=action.CIM2_TransitJob as TransitJob;if(job==null)return false;
  job.Layer=layer;layer.CIM2_TransitLayer=true;
  if(job.Completed!=0)return true;
  try {
   if(IsCancelled(job) || (job.Searches>=SearchLimit() && job.TimedWork==null)){Complete(job,false);return true;}
   if(CandidateChanged(job)){job.Outcome="stale_candidates";Complete(job,false);return true;}
   if(ActiveTransitSaves!=0)lock(JobGate){if(HoldForTransitSave(job,false))return true;}
   if(Stale(job))ResetSearch(job);
   if(job.Searches>=SearchLimit() && job.TimedWork==null){Complete(job,false);return true;}
   bool optimized=RoutingOptimizationEnabled();
   if(job.PartialWalk && CIM2WalkTiming.InspectStatus(job.WalkHandle,job.State)==1)job.PartialWalk=false;
   bool usesWalk=optimized && (action.CIM2_AccessWalk!=null || TimedRequest(action));
   bool timed=usesWalk && job.ServiceEnabled;
   if(usesWalk && action.CIM2_AccessWalk!=null){
    A.SegmentItem[] starts,ends;int status;
    lock(JobGate){
     if(IsCancelled(job)){Complete(job,false);return true;}
     if(ActiveTransitSaves!=0 && HoldForTransitSave(job,false))return true;
     object accessHandle=CIM2WalkTiming.GameWalkRoadAccessHandle(job.State);
     if(accessHandle==null && CIM2WalkTiming.HoldForGameAccess(job.State,action,out accessHandle)){
      job.WaitingForWalk=true;return true;
     }
     status=CIM2WalkTiming.GameAccessViewWithDeadline(accessHandle,action,Deadline(job),out starts,out ends);
     if(status==0){
      if(CIM2WalkTiming.InspectStatus(accessHandle,job.State)!=1)Interlocked.Increment(ref earlyAccessWaits);
      job.WaitingForWalk=true;return true;
     }
    }
    if(status==2){Requeue(job);return true;}
    if(status!=1){job.Outcome="access_measurement_failed";Complete(job,false);return true;}
    if(starts.Length==0 || ends.Length==0){job.Outcome="access_disconnected";Complete(job,false);return true;}
    job.Starts=action.m_startSegments=starts;job.Ends=action.m_endSegments=ends;
   }
   if(usesWalk && PlanningStationStatus(job,job.WalkHandle,job.State)!=1){
    object handle=CIM2WalkTiming.GameStationReadHandle(job.State);
    if(handle==null){
     lock(JobGate){
      if(Draining!=0 || IsCancelled(job)){Complete(job,false);return true;}
      if(CIM2WalkTiming.Hold(job.State,action,out handle)){job.WaitingForWalk=true;return true;}
     }
    }
    if(job.WalkHandle!=null && !Object.ReferenceEquals(job.WalkHandle,handle))ResetSearch(job);
    job.WalkHandle=handle;job.PartialWalk=CIM2WalkTiming.InspectStatus(handle,job.State)!=1;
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
   int reachable=timed || job.ResumeAfterStationReach?1:job.Current==null?ReachSlice(action,job.Reach):
    (PruneMode==0?1:ReachSliceLimited(action,job.Reach,PruneMode==2?64:512));
   job.ResumeAfterStationReach=false;
   if(reachable==0 && job.Current!=null && PruneMode==2)reachable=1;
   if(reachable==0){Requeue(job);return true;}
   job.Selected=false;job.Reach=null;
   if(reachable<0) {
    if(job.Proofs.Count>=128)job.Proofs.Dequeue();job.Proofs.Enqueue(job.Current);
    if(job.Pending==null){if(job.Searches==0)job.Outcome="disconnected";Complete(job,false);}else Requeue(job);return true;
   }
   action.m_result=null;action.m_length=0;action.m_randomSeed=job.Seed;job.NativeNodes=0;
   if(timed){
    int result=DispatchTimedSlice(job);
    if(result==2)return true;
    if(result==0){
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
   FinishBatch(job,usesWalk);
  }catch(StationReadUnavailable pending){WaitForActualStationPair(job,pending);}
  catch{Complete(job,false);throw;}
  return true;
 }
}
