using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.Serialization;
using System.Threading;
using RoadAction=PathManager.PathFindAction;
using Segment=PathManager.Segment;

public static partial class CIM2WalkTiming {
 static bool UsesDedicatedStationAnchor(IStopData stop,bool boarding,RoadData road,ref ulong seed){
  if(boarding)return road!=null && road.m_type!=null && (int)road.m_type.m_type==0;
  var location=new FixedVector3D();var direction=new FixedVector3D();
  return !stop.GetCharacterPosition(out location,out direction,ref seed);
 }
 internal static bool TryReadCurrentStationAnchorBinding(IStopData stop,bool boarding,
    out WalkAnchorSpatialIndex.QueryKey key,out bool spatial,out uint directRoad){
  key=new WalkAnchorSpatialIndex.QueryKey();spatial=false;directRoad=0;
  var data=stop as StopData;
  if(data==null || data.m_objectID==0)return false;
  try{
   var road=stop.GetRoad();
   if(road!=null && road.m_objectID==0)return false;
   ulong seed=BuildingWalkSeed;
   bool dedicated=UsesDedicatedStationAnchor(stop,boarding,road,ref seed);
   if(dedicated && road==null || !dedicated &&
      (!NativeDoorMethodMatches(data,typeof(PlacementData)) || data.m_prefabObject==null))return false;
   var pos=data.m_position;
   key=new WalkAnchorSpatialIndex.QueryKey{Subject=data.m_objectID,X=pos.x,Y=pos.y,Z=pos.z,
    Kind=boarding?WalkAnchorSpatialIndex.QueryKind.StationBoard:WalkAnchorSpatialIndex.QueryKind.StationAlight};
   spatial=!dedicated;directRoad=road==null?0U:road.m_objectID;
   return true;
  }catch(Exception){return false;}
 }

 internal enum WalkAdvance { WaitingForRoad, Integrating, Reached, NoPedestrianPath, Failed, MissingStationAnchor }
 internal interface IWalkTimedDriver { bool HasTime{get;} }
 internal interface IWalkAnchorPrefetch { bool PrepareAnchors(object ticket); }
 internal interface IWalkIndexedDriver : IWalkTimedDriver {
  bool HasPreviousIndex{get;}
  WalkAdvance CheckStationReuse(object ticket,out uint distance);
  bool WaitForStationDemand(object ticket);
  void PrioritizeStationTicket(object ticket);
 }
 internal interface IWalkBuildDriver {
  // The owner accepts ready search results and integrates native character geometry.
  object Submit(int pair);
  WalkAdvance Advance(object ticket,int waypointBudget,out int advances,out uint fixedLength);
  void Release(object ticket);
 }
 internal sealed class WalkBuildPump {
  const int MaxIndexedChecksPerTick=128;
  sealed class Entry { public int Pair;public object Ticket;public bool Counted,Priority; }
  readonly Queue<Entry> active=new Queue<Entry>();
  readonly Queue<Entry> prepared=new Queue<Entry>();
  readonly Queue<Entry> needsRoad=new Queue<Entry>();
  readonly WalkDistanceGeneration generation;
  readonly IWalkBuildDriver driver;
  readonly int pairs,capacity;
  int next;
  int nextIndexed;
  bool[] scheduled,deferred;
  public int DeferredCount{get;private set;}
  Entry preparing;
  public int Progress{get;private set;}
  public bool Finished{get;private set;}
  public int Submitted{get;private set;}
  public int Resolved{get;private set;}
  public int Waypoints{get;private set;}
  public int FailedPair{get;private set;}
  public WalkBuildPump(WalkDistanceGeneration generation,IWalkBuildDriver driver,int pairs,int capacity){
   if(pairs<0 || capacity<1)throw new ArgumentOutOfRangeException();
   this.generation=generation;this.driver=driver;this.pairs=pairs;this.capacity=capacity;FailedPair=-1;
  }
  // Simulator-owned pump. Each waiting ticket is inspected at most once per tick;
  // unfinished waypoint integration retains its scratch walker for the next slice.
  public void Tick(int submissions,int inspections,int waypointBudget){
   Tick(submissions,inspections,waypointBudget,false);
  }
  public void Tick(int submissions,int inspections,int waypointBudget,bool prefetch){
   if(submissions<0 || inspections<0 || waypointBudget<0)throw new ArgumentOutOfRangeException();
   if(Finished)return;
   if(!generation.IsPending){Finished=true;Clear();return;}
   try{
    var indexed=driver as IWalkIndexedDriver;
    if(indexed!=null && indexed.HasPreviousIndex){TickIndexed(indexed,submissions,inspections,waypointBudget);return;}
    var timed=driver as IWalkTimedDriver;
    int visits=Math.Min(active.Count,inspections);
    while(visits-->0 && waypointBudget>0 && (timed==null || timed.HasTime)){
     inspections--;
     if(!Visit(active.Dequeue(),ref waypointBudget))return;
    }
    // Refill freed native slots in the same callback. Old waiting requests are
    // never polled twice, and both phases share the single wall-clock budget.
    while(next<pairs && submissions>0 && inspections>0 && active.Count<capacity &&
          waypointBudget>0 && (timed==null || timed.HasTime)){
     var entry=TakeEntry();if(entry==null){Abort(next);return;}
     next++;submissions--;inspections--;Submitted++;Progress++;
     if(!Visit(entry,ref waypointBudget))return;
    }
    if(next==pairs && active.Count==0)Publish();
    else if(prefetch)Prefetch();
   }catch{if(!Finished)Abort(next);throw;}
  }
  void TickIndexed(IWalkIndexedDriver indexed,int submissions,int inspections,int waypointBudget){
   int visits=Math.Min(active.Count,inspections);
   while(visits-->0 && waypointBudget>0 && indexed.HasTime){
    inspections--;
    var entry=active.Dequeue();
    if(!entry.Priority && generation.StationPriorityRequested(entry.Pair)){
     entry.Priority=true;indexed.PrioritizeStationTicket(entry.Ticket);
    }
    if(!Visit(entry,ref waypointBudget))return;
   }
   while(needsRoad.Count>0 && submissions>0 && inspections>0 && active.Count<capacity && waypointBudget>0 && indexed.HasTime){
    submissions--;inspections--;
    var entry=TakeRoadEntry();
    if(entry.Priority)indexed.PrioritizeStationTicket(entry.Ticket);
    if(!Visit(entry,ref waypointBudget))return;
   }
   // Cached resolutions do not reserve a road slot. Keep at most one extra
   // bounded batch of anchor-verified misses while the native queue is full.
   int checks=MaxIndexedChecksPerTick;
   while(checks-->0 && needsRoad.Count<capacity && waypointBudget>0 && indexed.HasTime){
    var entry=TakeIndexedEntry();
    if(entry==null){if(next<pairs)Abort(next);break;}
    uint distance;WalkAdvance status;
    try{status=indexed.CheckStationReuse(entry.Ticket,out distance);}
    catch{driver.Release(entry.Ticket);throw;}
    if(status==WalkAdvance.Integrating){preparing=entry;break;}
    if(!entry.Counted){entry.Counted=true;next++;Submitted++;Progress++;}
    if(status==WalkAdvance.WaitingForRoad){
     var native=driver as NativeLayerWalkDriver;
     bool retained=native!=null && native.RetainRecentStationDistance(generation,entry.Ticket);
     if(retained || !entry.Priority && indexed.WaitForStationDemand(entry.Ticket)){
      if(deferred==null)deferred=new bool[pairs];
      deferred[entry.Pair]=true;DeferredCount++;driver.Release(entry.Ticket);continue;
     }
     if(entry.Priority)indexed.PrioritizeStationTicket(entry.Ticket);
     if(submissions==0 || inspections==0 || active.Count>=capacity)needsRoad.Enqueue(entry);
     else{
      submissions--;inspections--;
      if(!Visit(entry,ref waypointBudget))return;
     }
    }else if(!Finish(entry,status,distance))return;
   }
   if(next==pairs && active.Count==0 && needsRoad.Count==0 && !generation.HasUnresolvedStationPairs)Publish();
  }
  void Publish(){Finished=true;if(!generation.Publish() && generation.IsPending)generation.Fail();}
  Entry TakeIndexedEntry(){
   if(preparing!=null){var entry=preparing;preparing=null;return entry;}
   if(scheduled==null)scheduled=new bool[pairs];
   int pair;
   while(generation.TryGetStationPriority(out pair)){
    bool wasDeferred=deferred!=null && deferred[pair];
    if(scheduled[pair] && !wasDeferred)continue;
    if(wasDeferred){deferred[pair]=false;DeferredCount--;}
    scheduled[pair]=true;
    var entry=CreateIndexed(pair);
    entry.Counted=wasDeferred;entry.Priority=true;
    return entry;
   }
   // The indexed edit path never prefetches; existing prepared tickets can
   // still be handed through in order by a caller or a native test fixture.
   while(prepared.Count!=0){
    var entry=prepared.Dequeue();
    if(scheduled[entry.Pair]){driver.Release(entry.Ticket);continue;}
    scheduled[entry.Pair]=true;return entry;
   }
   while(nextIndexed<pairs && scheduled[nextIndexed])nextIndexed++;
   if(nextIndexed==pairs)return null;
   scheduled[nextIndexed]=true;return CreateIndexed(nextIndexed++);
  }
  Entry CreateIndexed(int pair){
   var entry=Create(pair);
   if(entry==null)throw new InvalidOperationException("station driver did not create a prioritized ticket");
   return entry;
  }
  Entry TakeRoadEntry(){
   int count=needsRoad.Count;
   for(int i=0;i<count;i++){
    var entry=needsRoad.Dequeue();
    if(entry.Priority || generation.StationPriorityRequested(entry.Pair)){
     entry.Priority=true;
     while(++i<count)needsRoad.Enqueue(needsRoad.Dequeue());
     return entry;
    }
    needsRoad.Enqueue(entry);
   }
   return needsRoad.Dequeue();
  }
  bool Visit(Entry entry,ref int waypointBudget){
   int used;uint distance;WalkAdvance step;
   try{step=driver.Advance(entry.Ticket,waypointBudget,out used,out distance);}
   catch{driver.Release(entry.Ticket);Abort(entry.Pair);throw;}
   if(used<0 || used>waypointBudget){driver.Release(entry.Ticket);Abort(entry.Pair);throw new InvalidOperationException("waypoint budget exceeded");}
   waypointBudget-=used;Waypoints+=used;Progress+=used;
   if(step==WalkAdvance.WaitingForRoad || step==WalkAdvance.Integrating){active.Enqueue(entry);return true;}
   return Finish(entry,step,distance);
  }
  bool Finish(Entry entry,WalkAdvance step,uint distance){
   if(step!=WalkAdvance.Reached && step!=WalkAdvance.NoPedestrianPath && step!=WalkAdvance.MissingStationAnchor){
    driver.Release(entry.Ticket);Abort(entry.Pair);return false;
   }
   try{
    bool accepted=step==WalkAdvance.Reached?generation.Resolve(entry.Pair,distance):
      step==WalkAdvance.NoPedestrianPath?generation.Unreachable(entry.Pair):generation.NoAnchor(entry.Pair);
    var native=driver as NativeLayerWalkDriver;
    if(accepted && native!=null && step!=WalkAdvance.MissingStationAnchor)native.RecordStationDistance(entry.Pair,entry.Ticket);
   }finally{driver.Release(entry.Ticket);}
   Progress++;Resolved++;
   return true;
  }
  Entry Create(int pair){
   object ticket=driver.Submit(pair);
   return ticket==null?null:new Entry{Pair=pair,Ticket=ticket};
  }
  Entry TakeEntry(){
   if(prepared.Count!=0)return prepared.Dequeue();
   if(preparing==null)return Create(next);
   var item=preparing;preparing=null;return item;
  }
  void Prefetch(){
   var warmer=driver as IWalkAnchorPrefetch;if(warmer==null)return;
   while(prepared.Count<capacity && next+prepared.Count<pairs){
    if(preparing==null)preparing=Create(next+prepared.Count);
    if(preparing==null || !warmer.PrepareAnchors(preparing.Ticket))return;
    prepared.Enqueue(preparing);preparing=null;Progress++;Interlocked.Increment(ref WarmPrefetched);
   }
  }
  void Clear(){
   while(active.Count>0)driver.Release(active.Dequeue().Ticket);
   while(prepared.Count>0)driver.Release(prepared.Dequeue().Ticket);
   while(needsRoad.Count>0)driver.Release(needsRoad.Dequeue().Ticket);
   if(preparing!=null){driver.Release(preparing.Ticket);preparing=null;}
  }
  void Abort(int pair){FailedPair=pair;Finished=true;generation.Fail();Clear();}
  public void Cancel(){if(Finished)return;Finished=true;generation.Retire();Clear();}
 }

 const uint WalkRequiredMask=0,WalkGroupPenalty=102400;
 // Loading owner only. No object in this capture object is passed to a worker.
 sealed class LoadingRoadCapture {
  public const int NodeLimit=120000,EdgeLimit=960000;
  public readonly Dictionary<Segment,int> Ids=new Dictionary<Segment,int>();
  public readonly List<RoadPathSegment> Originals=new List<RoadPathSegment>();
  public List<LoadingRoadNode> Nodes=new List<LoadingRoadNode>();
  public List<int> Incoming=new List<int>();
  MapDivision[,] divisions;
  public long Progress{get;private set;}
  int x,y,slot;
  public float Fraction{get{return divisions==null?1f:(float)x/Math.Max(1,divisions.GetLength(0));}}
  public LoadingRoadCapture(GameState state){
   divisions=state.m_objectManager.m_divisions;
   if(divisions==null || divisions.GetLength(1)==0)throw new InvalidOperationException("Missing road divisions.");
  }
  int Add(Segment segment){
   if(segment==null)return -1;
   int id;if(Ids.TryGetValue(segment,out id))return id;
   var road=segment as RoadPathSegment;
   if(road==null || road.GetType()!=typeof(RoadPathSegment) || road.m_road==null ||
      segment.m_groupObject!=null || Ids.Count==NodeLimit)
    throw new InvalidOperationException("Unsupported pedestrian segment in loading graph.");
   id=Originals.Count;Ids.Add(segment,id);Originals.Add(road);return id;
  }
  public bool Advance(int units,long deadline){
   while(divisions!=null && x<divisions.GetLength(0)){
    if(units--==0 || Stopwatch.GetTimestamp()>=deadline)return false;
    Progress++;
    var division=divisions[x,y];
    if(division!=null && slot<division.m_largeObjectNum){
     var road=division.m_largeObjects[slot++] as RoadData;
     if(road!=null){Add(road.m_walkSegmentA);Add(road.m_walkSegmentB);}
    }else{
     slot=0;
     if(++y==divisions.GetLength(1)){y=0;x++;}
    }
   }
   divisions=null;
   while(Nodes.Count<Originals.Count){
    if(units--==0 || Stopwatch.GetTimestamp()>=deadline)return false;
    Progress++;
    var road=Originals[Nodes.Count];var adjacent=road.m_connectedFrom;
    if(adjacent==null || adjacent.Length>EdgeLimit-Incoming.Count)
     throw new InvalidOperationException("Invalid pedestrian adjacency in loading graph.");
    Nodes.Add(new LoadingRoadNode(road.m_typeMask,road.m_length,road.m_quality,road.m_cost,Incoming.Count,adjacent.Length));
    // The pedestrian request requires no mask bits. Preserve every neighbor,
    // including empty slots and crossing segments with a different type mask.
    foreach(var part in adjacent)Incoming.Add(Add(part));
   }
   return true;
  }
 }
 internal struct LoadingRoadNode {
  public readonly uint Mask,Length,Quality,Cost;
  public readonly int First,Count;
  public LoadingRoadNode(uint mask,uint length,uint quality,uint cost,int first,int count){
   Mask=mask;Length=length;Quality=quality;Cost=cost;First=first;Count=count;
  }
 }
 internal sealed class LoadingRoadWork {
  public int FromA,FromB,ToA,ToB,FromOffsetA,FromOffsetB,ToOffsetA,ToOffsetB;
  public ulong Seed;
  public volatile int Result; // 0 pending, 1 reached, 2 native frontier exhausted, -1 replay
  public int[] Path;
  public bool Observe;
  public object RuntimeLease;
  public int[] Expanded;
  internal object NegativeSearch;
  public uint NativeLength;
 }
 // All references visible to the private workers are primitive inputs or private
 // native scratch. An executor never receives the live World, Layer or segments.
 sealed partial class LoadingRoadPool {
  sealed class Clone : Segment {
   public readonly int Id;
   public Clone(LoadingRoadNode entry,int id){
    Id=id;m_typeMask=entry.Mask;m_length=entry.Length;m_quality=entry.Quality;m_cost=entry.Cost;
   }
  }
  internal sealed class Progress {
   public readonly int Available,Configured;
   public readonly long[][] Workers;
   public int Active,Peak,Fallbacks;
   public Progress(int available,int configured){
    Available=available;Configured=configured;Workers=new long[configured][];
    for(int i=0;i<configured;i++)Workers[i]=new long[5];
   }
   public long[][] Snapshot(){
    var rows=new long[Configured+1][];
    var summary=new long[8];rows[0]=summary;
    summary[0]=Available;summary[1]=Configured;
    summary[2]=Interlocked.CompareExchange(ref Peak,0,0);
    summary[7]=Interlocked.CompareExchange(ref Fallbacks,0,0);
    for(int i=0;i<Configured;i++){
     var row=new long[6];rows[i+1]=row;row[0]=i;
     for(int j=0;j<5;j++)row[j+1]=Interlocked.Read(ref Workers[i][j]);
     for(int j=1;j<=4;j++)summary[j+2]+=row[j];
    }
    return rows;
   }
  }
  LoadingRoadNode[] nodes;
  int[] incoming;
  readonly object gate=new object();
  readonly object completionGate=new object();
  readonly Queue<LoadingRoadWork> pending=new Queue<LoadingRoadWork>();
  readonly Progress progress;
  volatile bool stopped;
  int completedVersion;
  public LoadingRoadPool(LoadingRoadNode[] nodes,int[] incoming,Progress progress){
   this.nodes=nodes;this.incoming=incoming;this.progress=progress;
  }
  public bool Stopped{get{return stopped;}}
  public int CompletionVersion{get{return Interlocked.CompareExchange(ref completedVersion,0,0);}}
  public bool WaitForCompletion(int version){
   if(!Monitor.TryEnter(completionGate,0))return CompletionVersion!=version;
   try{
    if(!stopped && CompletionVersion==version)Monitor.Wait(completionGate,1);
    return CompletionVersion!=version;
   }finally{Monitor.Exit(completionGate);}
  }
  public bool Start(){
   int started=0;
   try{
    for(;started<progress.Configured && !stopped;started++){
     int ordinal=started;
     var thread=new Thread(delegate(){RunOwned(ordinal);},512*1024);
     thread.IsBackground=true;thread.Name=(runtimeRole?"CIM2 runtime walk ":"CIM2 loading walk ")+ordinal;
     if(runtimeRole)thread.Priority=ThreadPriority.BelowNormal;
     thread.Start();
    }
    return !stopped;
   }catch(Exception){Stop();return false;}
   finally{if(runtimeRole)while(started++<progress.Configured)ReleaseRuntimeWorker();}
  }
  public void Stop(){
   if(runtimeRole){CancelRuntime();return;}
   lock(gate){
    stopped=true;
    while(pending.Count!=0)pending.Dequeue().Result=-1;
    Monitor.PulseAll(gate);
   }
   lock(completionGate)Monitor.PulseAll(completionGate);
  }
  public int Submit(LoadingRoadWork work){
   lock(gate){
    if(stopped)return -1;
    if(pending.Count>=progress.Configured*2)return 0;
    pending.Enqueue(work);Monitor.Pulse(gate);return 1;
   }
  }
  LoadingRoadWork Take(){
   if(runtimeRole)return TakeRuntime();
   lock(gate){
    while(!stopped && pending.Count==0)Monitor.Wait(gate);
    return stopped?null:pending.Dequeue();
   }
  }
  void Run(int ordinal){
   var count=progress.Workers[ordinal];LoadingRoadWork work=null;
   try{
    var graph=new Clone[nodes.Length];
    for(int i=0;i<graph.Length && !stopped;i++)graph[i]=new Clone(nodes[i],i);
    var empty=new Segment[0];
    for(int i=0;i<graph.Length && !stopped;i++){
     var node=nodes[i];var parents=node.Count==0?empty:new Segment[node.Count];
     for(int j=0;j<parents.Length;j++)parents[j]=At(graph,incoming[node.First+j]);
     graph[i].m_connectedFrom=parents;
    }
    if(stopped)return;
    var layer=(PathManager.Layer)FormatterServices.GetUninitializedObject(typeof(PathManager.Layer));
    layer.m_priorityBuffer=new Segment[1024];
    RuntimeNegativeSearchScratch negativeScratch=null;
    while((work=Take())!=null){
     long start=Stopwatch.GetTimestamp();
     int active=Interlocked.Increment(ref progress.Active);
     int peak;
     do{peak=Interlocked.CompareExchange(ref progress.Peak,0,0);}
     while(active>peak && Interlocked.CompareExchange(ref progress.Peak,active,peak)!=peak);
     Interlocked.Increment(ref count[0]);
     try{
      var request=new RoadAction(WalkRequiredMask,WalkGroupPenalty,10,10,At(graph,work.FromA),work.FromOffsetA,
       At(graph,work.ToA),work.ToOffsetA,At(graph,work.FromB),work.FromOffsetB,
       At(graph,work.ToB),work.ToOffsetB,work.Seed);
      var observer=work.Observe?new WalkRoadObserver():null;
      if(observer!=null)request.CIM2_WalkRoadObserver=observer;
      PathManager.CIM2_TagWalkRequest(2,request);
      if(runtimeRole)EnterRuntimeWork(1);
      try{request.Execute(layer);}
      finally{if(runtimeRole)ExitRuntimeWork(1);}
      if(observer!=null && !observer.Incomplete && observer.Expanded.Count!=0){
       var expanded=new int[observer.Expanded.Count];int cursor=0;
       foreach(var item in observer.Expanded.Keys)expanded[cursor++]=((Clone)item).Id;
       work.Expanded=expanded;
      }
      var path=request.m_result;
      if(path!=null && path.Length!=0){
       var ids=new int[path.Length];for(int i=0;i<ids.Length;i++)ids[i]=((Clone)path[i]).Id;
       work.Path=ids;work.NativeLength=request.m_length;
       Interlocked.Increment(ref count[1]);work.Result=1;
      }else if(request.CIM2_ConfirmedNoWalk()){
       if(runtimeRole && NumericNegativeProofEnabled && work.Expanded!=null && !stopped){
        if(negativeScratch==null)negativeScratch=new RuntimeNegativeSearchScratch(nodes.Length);
        PublishNegativeSearch(work,negativeScratch.Pack(work,nodes,incoming));
       }
       Interlocked.Increment(ref count[2]);work.Result=2;
      }else throw new InvalidOperationException("Pedestrian search did not produce a terminal result.");
     }finally{
      Interlocked.Add(ref count[4],Stopwatch.GetTimestamp()-start);
     if(runtimeRole && (Interlocked.Read(ref count[0])&63)==0)ReportRuntimeCpu(ordinal);
      Interlocked.Decrement(ref progress.Active);
      lock(completionGate){Interlocked.Increment(ref completedVersion);Monitor.PulseAll(completionGate);}
     }
    }
   }catch(Exception){
    Interlocked.Increment(ref count[3]);
    if(work!=null)work.Result=-1;
    // Native scratch may be dirty after an exception. Retire the pool and replay
    // outstanding work through the original layer instead of reusing any clones.
    Stop();
   }
  }
  static Segment At(Clone[] graph,int id){return id<0?null:graph[id];}
 }

 static volatile LoadingRoadPool.Progress loadingRoadProgress;
 static class LoadingRoadContract {
  public static readonly bool Available=Check();
  static bool Check(){
   try{
    var check=typeof(PathManager).GetMethod("CIM2_CanUseLoadingWalk");
    return check!=null && check.IsStatic && check.ReturnType==typeof(bool) &&
     check.GetParameters().Length==0 && (bool)check.Invoke(null,null);
   }catch(Exception){return false;}
  }
 }
 public static long[][] GetLoadingRoadWorkerDiagnostics(){
  var progress=loadingRoadProgress;
  return progress!=null?progress.Snapshot():new[]{new long[8]};
 }

 // One instance per world's layer, shared across retired and current generations.
 internal sealed class WalkQueueLease {
  readonly int ceiling;
  readonly List<RoadAction> inflight=new List<RoadAction>();
  bool accessPollPending;
  public int Peak,LockMisses,SkippedAtCapacity;
  public int CompletedRoads{get;private set;}
  public int SubmittedRoads{get;private set;}
  public bool NativeCapacityBlocked{get{return offlineWork==null && inflight.Count>=ceiling;}}
  public int Count{get{return inflight.Count;}}
  public bool Online{get{return offlineWork==null;}}
  readonly Queue<RoadAction> offlineWork;
  LoadingRoadCapture loadingGraph;
  LoadingRoadPool loadingPool;
  LoadingRoadPool.Progress loadProgress;
  bool loadInitialized;
  internal WalkProofGraph ProofGraph;
  int loadingOutstanding;
  internal bool HasOutstandingLoadingSearch{get{return loadingOutstanding>0 && loadingPool!=null && !loadingPool.Stopped;}}
  internal int LoadingCompletionVersion{get{return loadingPool==null?0:loadingPool.CompletionVersion;}}
  internal bool WaitLoadingCompletion(int version){
   var pool=loadingPool;return pool!=null && pool.WaitForCompletion(version);
  }
  public bool LoadingGraphCaptured{get{return loadInitialized;}}
  public float LoadingCaptureFraction{get{return loadingGraph==null?0:loadingGraph.Fraction;}}
  public long LoadingPreparationProgress{get{return loadingGraph==null?0:loadingGraph.Progress;}}
  public int LoadingSubmissionCapacity{get{return loadingPool==null || loadingPool.Stopped?ceiling:Math.Max(ceiling,loadProgress.Configured*2);}}
  public WalkQueueLease(int ceiling,bool offline){
   if(ceiling<1)throw new ArgumentOutOfRangeException();
   this.ceiling=ceiling;
   if(offline)offlineWork=new Queue<RoadAction>();
  }
  public bool PrepareLoadingRoadWorkers(GameState state,int units,long deadline){
   if(loadInitialized)return true;
   if(!Online || !LoadingRoadContract.Available || !CanOptimizeWalkOnline() || state.m_gameStarted || state.m_loadingThread!=null ||
      state.m_simulationThread!=null || units<=0){EndLoadingRoadWorkers();return true;}
   try{
    int cores=Math.Max(1,Environment.ProcessorCount);
    // Keep estimated independent graphs, background stacks and queues within a
    // combined process budget. A one-worker pool offers no loading speedup.
    if(cores<2){EndLoadingRoadWorkers();return true;}
    if(loadingGraph==null)loadingGraph=new LoadingRoadCapture(state);
    if(!loadingGraph.Advance(units,deadline))return false;
    var graph=loadingGraph;
    long each=512*1024L+144L*graph.Nodes.Count+(IntPtr.Size+4L)*graph.Incoming.Count;
    int workers=Math.Min(cores,(int)((IntPtr.Size==4?48L:192L)*1024*1024/each));
    loadProgress=new LoadingRoadPool.Progress(cores,workers<2?0:workers);
    loadingRoadProgress=loadProgress;
    if(workers<2 || graph.Nodes.Count==0){EndLoadingRoadWorkers();return true;}
    loadingPool=new LoadingRoadPool(graph.Nodes.ToArray(),graph.Incoming.ToArray(),loadProgress);
    graph.Nodes=null;graph.Incoming=null;
    if(!loadingPool.Start())EndLoadingRoadWorkers();
    loadInitialized=true;return true;
   }catch(Exception){EndLoadingRoadWorkers();return true;}
  }
  public void EndLoadingRoadWorkers(){
   var pool=loadingPool;if(pool!=null)pool.Stop();
   loadingGraph=null;loadingPool=null;loadingOutstanding=0;loadInitialized=true;
  }
  internal void StopLoadingRoadPool(){if(loadingPool!=null)loadingPool.Stop();}
  int LoadingId(Segment segment){
   if(segment==null)return -1;
   int id;return loadingGraph.Ids.TryGetValue(segment,out id)?id:-2;
  }
  internal int SubmitLoading(NativeLayerWalkDriver.End a,NativeLayerWalkDriver.End b,ulong seed,bool observe,out LoadingRoadWork work){
   work=null;
   if(loadingPool==null || loadingPool.Stopped)return -1;
   int aa=LoadingId(a.A),ab=LoadingId(a.B),ba=LoadingId(b.A),bb=LoadingId(b.B);
   if(aa< -1 || ab< -1 || ba< -1 || bb< -1 || (aa<0 && ab<0) || (ba<0 && bb<0)){
    Interlocked.Increment(ref loadProgress.Fallbacks);return -1;
   }
   work=new LoadingRoadWork{FromA=aa,FromB=ab,ToA=ba,ToB=bb,FromOffsetA=a.OffsetA,FromOffsetB=a.OffsetB,
    ToOffsetA=b.OffsetA,ToOffsetB=b.OffsetB,Seed=seed,Observe=observe};
   int submitted=loadingPool.Submit(work);
   if(submitted>0){loadingOutstanding++;SubmittedRoads++;Interlocked.Increment(ref WalkRoadSubmitted);}
   else{work=null;if(submitted<0)Interlocked.Increment(ref loadProgress.Fallbacks);}
   return submitted;
  }
  internal int AcceptLoading(LoadingRoadWork work){
   int result=work.Result;
   if(result==0 && loadingPool!=null && !loadingPool.Stopped)return 0;
   if(loadingOutstanding>0)loadingOutstanding--;
   CompletedRoads++;Interlocked.Increment(ref WalkRoadCompleted);
   if(result<=0 || loadingGraph==null){Interlocked.Increment(ref loadProgress.Fallbacks);return -1;}
   return result;
  }
  internal RoadPathSegment LoadingOriginal(int id){return loadingGraph.Originals[id];}
  internal Segment[] LoadingExpanded(LoadingRoadWork work){
   if(loadingGraph==null || work.Expanded==null)return null;
   var result=new Segment[work.Expanded.Length];
   for(int i=0;i<result.Length;i++)result[i]=LoadingOriginal(work.Expanded[i]);
   return result;
  }
  public RoadAction TakeOffline(){return offlineWork!=null && offlineWork.Count!=0?offlineWork.Dequeue():null;}
  public static bool Ready(RoadAction action){return FenceReady(action);}
  public static bool FenceReady(PathManager.Action action){
   if(!Monitor.TryEnter(action,0))return false;
   try{return action.IsReady();}finally{Monitor.Exit(action);}
  }
  public void Poll(){
   for(int i=inflight.Count-1;i>=0;i--)if(Ready(inflight[i])){
    inflight.RemoveAt(i);CompletedRoads++;
    if(Online)Interlocked.Increment(ref WalkRoadCompleted);
   }
  }
  // Share the bookkeeping scan across an access slice. A ticket still checks
  // native readiness on every visit, and submission still rescans at capacity.
  public void StartAccessFrame(){accessPollPending=true;}
  public void PollAccessFrame(){
   if(!accessPollPending)return;
   accessPollPending=false;Poll();
  }
  // Call only after the native layer shutdown has completed. Retirement alone does not cancel queued native work.
  public void AfterLayerStopped(){EndLoadingRoadWorkers();accessPollPending=false;inflight.Clear();if(offlineWork!=null)offlineWork.Clear();}
  public int Submit(PathManager manager,RoadAction action){
   if(offlineWork!=null){
    if(inflight.Count>=ceiling){Poll();if(inflight.Count>=ceiling)return 0;}
    PathManager.CIM2_TagWalkRequest(2,action);
    offlineWork.Enqueue(action);inflight.Add(action);SubmittedRoads++;Peak=Math.Max(Peak,inflight.Count);return 1;
   }
   if(Object.ReferenceEquals(manager,null))return -1;
   var gate=manager.CIM2_WalkQueueGate();if(gate==null)return -1;
   if(inflight.Count>=ceiling){Poll();if(inflight.Count>=ceiling){SkippedAtCapacity++;return 0;}}
   if(!Monitor.TryEnter(gate,0)){LockMisses++;return 0;}
   try{
    if(!Object.ReferenceEquals(gate,manager.CIM2_WalkQueueGate()))return -1;
    manager.AddAction(2,action);inflight.Add(action);SubmittedRoads++;
    Interlocked.Increment(ref WalkRoadSubmitted);Peak=Math.Max(Peak,inflight.Count);return 1;
   }finally{Monitor.Exit(gate);}
  }
 }

 internal sealed class NativeLayerWalkDriver : IWalkBuildDriver,IWalkIndexedDriver,IWalkAnchorPrefetch {
  internal sealed class End {
   public Segment A,B;public int OffsetA,OffsetB,LaneA,LaneB;
   public bool HasDoor;public FixedVector3D Door;
  }
  sealed class Ticket {
   public RoadAction Action;public End From,To;
   public LoadingRoadWork LoadingSearch,RuntimeSearch,RuntimeOffer;
   public RuntimeWalkRoadEpoch RuntimeOfferOwner,RuntimeSearchOwner;
   public RuntimeRoadAdmission RuntimeAdmission;
   public bool NoRuntime,RuntimePriority,RuntimeTried,Released;
   public bool BlockAccess,Station,LoadingBuilding,LoadingTried,ReuseChecked,Reused,Terminal,Unreachable;
   public WalkRoadProof AffectedStationProof;
   public long StationVerificationTicks=-1;
   public bool DemandOnly;
   public WalkProofGraph ProofGraph;
   public WalkRoadObserver RoadObserver;
   public IEnumerable<Segment> Expanded;
   public WalkRoadProof Proof;
   public uint FixedLength;
   public ulong SearchSeed;
   public List<FixedVector3D> Points;public CharacterData Walker;public FixedVector3D Last;
   public int Pair,Phase,Copied,AdmissionProgress;public long SubmittedAt,AdmissionWaitSince;public RoadPathSegment[] Path;public ulong Seed;public double Length;
  }
  sealed class BoardingAnchor {
   public End Point;public ulong SeedAfter;
  }
  readonly GameState world;
  readonly IStopData[] from,to;
  readonly Dictionary<IStopData,BoardingAnchor> preparedBoarding;
  readonly WalkQueueLease queue;
  WalkStationIndex stationIndex;
  RuntimeWalkRoadEpoch runtimeRoad;
  WalkStationIndex previousStationIndex;
  WalkStationIndex.MarkDirty oldStationIndex;
  bool stationDemandOnly;
  readonly long roadTimeout;
  long deadline;
  public int PeakInitMicros,ExpiredPair=-1;
  internal int StationRoadSubmitted,StationRoadCompleted;
  public NativeLayerWalkDriver(GameState world,IStopData[] from,IStopData[] to,WalkQueueLease queue,int timeoutMillis):
    this(world,from,to,queue,timeoutMillis,false){}
  public NativeLayerWalkDriver(GameState world,IStopData[] from,IStopData[] to,WalkQueueLease queue,int timeoutMillis,bool warm){
   if(Object.ReferenceEquals(world,null) || from.Length!=to.Length || timeoutMillis<1)throw new ArgumentException();
   this.world=world;this.from=from;this.to=to;this.queue=queue;
   if(warm)preparedBoarding=new Dictionary<IStopData,BoardingAnchor>();
   roadTimeout=checked((long)timeoutMillis*System.Diagnostics.Stopwatch.Frequency/1000);
  }
  static long Now(){return System.Diagnostics.Stopwatch.GetTimestamp();}
  void SetTickDeadline(int micros){deadline=Now()+Math.Max(1,(long)micros*System.Diagnostics.Stopwatch.Frequency/1000000);}
  public void BeginTick(int micros){SetTickDeadline(micros);queue.Poll();}
  internal void BeginTickUntil(long wallDeadline){deadline=wallDeadline;queue.Poll();}
  public void BeginAccessTick(int micros){
   SetTickDeadline(micros);queue.PollAccessFrame();
  }
  public bool HasTime{get{return Now()<deadline;}}
  int requiredNativeStationPairs=int.MaxValue;
  internal void SetRequiredNativeStationPairs(int count){requiredNativeStationPairs=count;}
  public bool HasPreviousIndex{get{return oldStationIndex!=null;}}
  public bool WaitForStationDemand(object ticket){return ((Ticket)ticket).DemandOnly;}
  public void PrioritizeStationTicket(object ticket){PrioritizeRuntimeTicket(ticket);}
  internal End Anchor(IStopData stop,bool boarding,ref ulong seed){return Anchor(stop,boarding,0,ref seed);}
  internal End Anchor(IStopData stop,bool boarding,int citizen,ref ulong seed){
   bool noRoadAnchor;return Anchor(stop,boarding,citizen,ref seed,out noRoadAnchor);
  }
  internal End Anchor(IStopData stop,bool boarding,int citizen,ref ulong seed,out bool noRoadAnchor){
   bool dedicated;
   return NativeAnchor(stop,boarding,citizen,ref seed,out noRoadAnchor,out dedicated);
  }
  internal End AnchorWithSpatial(IStopData stop,bool boarding,ref ulong seed,WalkAnchorSpatialIndex spatial){
   bool noRoadAnchor,dedicated;
   return NativeAnchor(stop,boarding,0,ref seed,out noRoadAnchor,out dedicated,spatial);
  }
  End NativeAnchor(IStopData stop,bool boarding,int citizen,ref ulong seed,out bool noRoadAnchor,out bool dedicated,
    WalkAnchorSpatialIndex spatial=null){
   noRoadAnchor=false;
   dedicated=false;
   var point=stop as StopData;
   if(point==null){
    if(spatial!=null){
     var item=stop as ObjectData;
     spatial.Invalidate(item==null?0U:item.m_objectID,
      boarding?WalkAnchorSpatialIndex.QueryKind.StationBoard:WalkAnchorSpatialIndex.QueryKind.StationAlight,
      WalkAnchorSpatialIndex.FailureDetail.DoorDispatch);
    }
    return null;
   }
   var road=stop.GetRoad();
   dedicated=UsesDedicatedStationAnchor(stop,boarding,road,ref seed);
   if(spatial!=null)ObserveNativeStationBounds(spatial,point,boarding,citizen,dedicated,road);
   var end=new End();
   if(!dedicated){
    noRoadAnchor=!CitizenData.FindRoadPosition(world,citizen,ref seed,point,out end.A,out end.B,out end.OffsetA,out end.OffsetB,out end.LaneA,out end.LaneB,true);
    return noRoadAnchor?null:end;
   }
   if(road==null || road.m_lanes==null || road.m_walkSegmentA==null || road.m_walkSegmentB==null)return null;
   int pos=point.GetRandomPos(ref seed),walk=point.GetWaitingLaneIndex(),source=point.GetLaneIndex(road,boarding);
   if((uint)walk>=(uint)road.m_lanes.Length || (uint)source>=(uint)road.m_lanes.Length)return null;
   var lane=road.m_lanes[walk];var service=road.m_lanes[source];if(lane==null || service==null)return null;
   int offset=VehicleData.TransferSegmentPos(pos,service,lane);
   if((lane.m_typeMask&RoadLane.Backward)!=0)offset=lane.m_length-offset;
   end.A=road.m_walkSegmentA;end.B=road.m_walkSegmentB;end.OffsetA=offset;end.OffsetB=lane.m_length-offset;
   end.LaneA=end.LaneB=walk;return end;
  }
  internal End BuildingAnchor(BuildingData building,int citizen,ref ulong seed){
   return BuildingAnchorWithSpatial(building,citizen,ref seed,null);
  }
  internal End BuildingAnchorWithSpatial(BuildingData building,int citizen,ref ulong seed,WalkAnchorSpatialIndex spatial){
   if(building==null){if(spatial!=null)spatial.Invalidate();return null;}
   var e=new End();ulong doorSeed=FixedMath.CalculateSeed(citizen);
   e.HasDoor=true;e.Door=building.GetDoorPosition(ref doorSeed);
   if(spatial!=null)ObserveNativeBuildingBounds(spatial,building,e.Door);
   return CitizenData.FindRoadPosition(world,citizen,ref seed,building,out e.A,out e.B,out e.OffsetA,out e.OffsetB,out e.LaneA,out e.LaneB,true)?e:null;
  }
  internal void SetRuntimeRoad(RuntimeWalkRoadEpoch runtime){runtimeRoad=runtime;}
  internal object AccessTicket(End a,End b,ulong seed,bool trace){return AccessTicket(a,b,seed,trace,true,true);}
  internal object AccessTicket(End a,End b,ulong seed,bool trace,bool runtime,bool priority){
   return new Ticket{From=a,To=b,Seed=seed,Phase=2,BlockAccess=!trace,Points=trace?new List<FixedVector3D>():null,
     NoRuntime=!runtime,RuntimePriority=priority};
  }
  internal void EnableBuildingProofReceipt(object handle){
   var ticket=handle as Ticket;
   if(ticket!=null && queue.ProofGraph!=null && queue.ProofGraph.EpochAtCapture==Epoch())ticket.ProofGraph=queue.ProofGraph;
  }
  internal void PrioritizeRuntimeTicket(object handle){
   var ticket=handle as Ticket;if(ticket==null || ticket.Released)return;
   ticket.RuntimePriority=true;
   var owner=ticket.RuntimeSearchOwner;
   if(owner!=null && Object.ReferenceEquals(owner,runtimeRoad))owner.Promote(ticket.RuntimeSearch);
  }
  internal object LoadingBuildingTicket(End a,End b,ulong seed){
   var ticket=(Ticket)AccessTicket(a,b,seed,false,true,false);ticket.LoadingBuilding=true;
   if(BuildingAccessAEnabled())ticket.ProofGraph=queue.ProofGraph;
   return ticket;
  }
  internal void SetStationIndex(WalkStationIndex index,WalkStationIndex previousIndex,WalkStationIndex.MarkDirty previous){
   stationIndex=index;oldStationIndex=previous;previousStationIndex=previousIndex;
  }
  internal void EnableStationDemandOnly(bool enabled){stationDemandOnly=enabled;}
  internal bool RetainRecentStationDistance(WalkDistanceGeneration generation,object handle){
   var ticket=(Ticket)handle;
   return ticket.AffectedStationProof!=null &&
    generation.RetainRecentStationDistance(ticket.Pair,ticket.AffectedStationProof,world.m_simulationTime.Ticks);
  }
  void VerifyStationMeasurement(Ticket ticket){
   if(ticket.Station)ticket.StationVerificationTicks=world.m_simulationTime.Ticks;
  }
  internal WalkRoadProof GetRoadProof(object handle){
   var ticket=(Ticket)handle;
   if(!ticket.Terminal || ticket.ProofGraph==null || ticket.ProofGraph.EpochAtCapture!=Epoch())return null;
   if(ticket.Proof==null && !ticket.Reused){
    ticket.Proof=ticket.ProofGraph.Prove(ticket.From,ticket.To,ticket.SearchSeed,ticket.Expanded,
      ticket.Path,ticket.FixedLength,ticket.Unreachable);
    if(ticket.Proof!=null)ticket.Proof.StationVerificationTicks=ticket.StationVerificationTicks;
   }
   return ticket.Proof;
  }
  internal void RecordStationDistance(int pair,object handle){
   if(stationIndex==null)return;
   var t=(Ticket)handle;
   if(stationIndex.Add(pair,new WalkPhysicalKey(from[pair],to[pair]),GetRoadProof(t),t.Reused,previousStationIndex))
    CountWalkIncremental(t.Reused?4:t.Unreachable?6:5);
  }
  internal FixedVector3D[] Trace(object ticket){var points=((Ticket)ticket).Points;return points==null?null:points.ToArray();}
  static void AddTarget(Ticket t,FixedVector3D pos){
   double x=(double)pos.x-t.Last.x,y=(double)pos.y-t.Last.y,z=(double)pos.z-t.Last.z;
   if(x!=0 || y!=0 || z!=0){t.Length+=Math.Sqrt(x*x+y*y+z*z);if(t.Points!=null)t.Points.Add(pos);}
   t.Last=pos;
  }
  public object Submit(int pair){return new Ticket{Pair=pair,Seed=1337,Station=true,ProofGraph=stationIndex==null?null:stationIndex.Graph};}
  End StationBoardingAnchor(IStopData stop,ref ulong seed){
   if(preparedBoarding==null || seed!=1337 || stop==null)return Anchor(stop,true,ref seed);
   BoardingAnchor cached;
   if(preparedBoarding.TryGetValue(stop,out cached)){
    seed=cached.SeedAfter;Interlocked.Increment(ref WarmAnchorHits);return cached.Point;
   }
   bool noRoadAnchor,dedicated;
   End point=NativeAnchor(stop,true,0,ref seed,out noRoadAnchor,out dedicated);
   // Only dedicated boarding avoids FindRoadPosition's shared scratch writes.
   // Store the exact seed after GetRandomPos, not the caller's initial seed.
   if(dedicated && point!=null && preparedBoarding.Count<4096)
    preparedBoarding.Add(stop,new BoardingAnchor{Point=point,SeedAfter=seed});
   return point;
  }
  public bool PrepareAnchors(object handle){
   var t=(Ticket)handle;
   if(!HasTime)return false;
   if(t.Phase==0){
    t.To=StationBoardingAnchor(to[t.Pair],ref t.Seed);
    if(t.To==null){t.Phase=t.Pair<requiredNativeStationPairs?-1:-2;return true;}
    t.Phase++;
   }
   if(t.Phase==1 && HasTime){
    t.From=Anchor(from[t.Pair],false,ref t.Seed);
    t.Phase=t.From==null?(t.Pair<requiredNativeStationPairs?-1:-2):2;
   }
   return t.Phase<0 || t.Phase>=2;
  }
  public WalkAdvance CheckStationReuse(object handle,out uint fixedLength){
   var t=(Ticket)handle;fixedLength=0;
   if(!HasTime)return WalkAdvance.Integrating;
   if(t.Phase<0)return t.Phase==-2?WalkAdvance.MissingStationAnchor:WalkAdvance.Failed;
   if(t.Phase<2){
    if(!PrepareAnchors(t))return WalkAdvance.Integrating;
    if(t.Phase<0)return t.Phase==-2?WalkAdvance.MissingStationAnchor:WalkAdvance.Failed;
    if(!HasTime)return WalkAdvance.Integrating;
   }
   t.SearchSeed=t.Seed;
   if(!t.ReuseChecked){
    t.ReuseChecked=true;
    if(t.Station && oldStationIndex!=null){
     int reason;
     WalkRoadProof affected;
     var proof=oldStationIndex.Reuse(new WalkPhysicalKey(from[t.Pair],to[t.Pair]),t.From,t.To,t.SearchSeed,
       out reason,out affected);
     if(stationDemandOnly)t.AffectedStationProof=affected;
     if(proof!=null){
      t.Proof=proof;t.Reused=t.Terminal=true;t.Unreachable=proof.Unreachable;t.FixedLength=fixedLength=proof.FixedLength;
      return proof.Unreachable?WalkAdvance.NoPedestrianPath:WalkAdvance.Reached;
     }
     CountWalkIncremental(reason);
     t.DemandOnly=stationDemandOnly && reason==9;
    }
   }
   return WalkAdvance.WaitingForRoad;
  }
  public WalkAdvance Advance(object handle,int budget,out int used,out uint fixedLength){
   var t=(Ticket)handle;used=0;fixedLength=0;
   if(t.Released || t.RuntimeSearch!=null && (t.RuntimeSearchOwner==null ||
      !Object.ReferenceEquals(t.RuntimeSearchOwner,runtimeRoad) || !t.RuntimeSearchOwner.Current()))
    return WalkAdvance.Failed;
   if(!HasTime)return WalkAdvance.Integrating;
   if(t.Phase<=2){
    var cached=CheckStationReuse(handle,out fixedLength);
    if(cached!=WalkAdvance.WaitingForRoad)return cached;
    if((t.Station || t.LoadingBuilding) && !t.LoadingTried){
     int detached=queue.SubmitLoading(t.From,t.To,t.SearchSeed,t.ProofGraph!=null,out t.LoadingSearch);
     if(detached==0)return WalkAdvance.WaitingForRoad;
     t.LoadingTried=true;
     if(detached>0){if(t.Station)StationRoadSubmitted++;t.Phase=3;t.SubmittedAt=Now();return WalkAdvance.WaitingForRoad;}
    }
    if(!t.RuntimeTried && !t.NoRuntime && t.Action==null && (runtimeRoad!=null || t.RuntimeAdmission.Retrying)){
     var runtime=runtimeRoad;
     long now=Now();
     bool retry=t.RuntimeAdmission.Retrying;
     if(retry && (runtime==null || !Object.ReferenceEquals(runtime,t.RuntimeOfferOwner) ||
        t.RuntimeAdmission.Expired(now) || !runtime.CanRetryAdmission())){
      if(t.RuntimeOfferOwner!=null)t.RuntimeOfferOwner.RecordPressureFallback();
     }else if(runtime!=null){
      if(t.RuntimeAdmission.Waiting(now))return WalkAdvance.WaitingForRoad;
      t.RuntimeOfferOwner=runtime;
      var admission=runtime.TryDispatch(t.From,t.To,t.SearchSeed,t.ProofGraph!=null,t.Station,t.RuntimePriority,
        retry,ref t.RuntimeOffer);
      if(admission==RuntimeRoadAdmissionResult.Accepted){
       t.RuntimeSearch=t.RuntimeOffer;t.RuntimeSearchOwner=runtime;
       t.RuntimeOffer=null;t.RuntimeOfferOwner=null;t.RuntimeAdmission=default(RuntimeRoadAdmission);t.RuntimeTried=true;
       if(t.Station)StationRoadSubmitted++;
       t.Phase=3;t.SubmittedAt=Now();return WalkAdvance.WaitingForRoad;
      }
      if(admission==RuntimeRoadAdmissionResult.LockBusy || admission==RuntimeRoadAdmissionResult.QueueFull){
       if(t.RuntimeAdmission.RetryAfterPressure(Now()))return WalkAdvance.WaitingForRoad;
       runtime.RecordPressureFallback();
      }else if(retry)runtime.RecordPressureFallback();
     }
     t.RuntimeOffer=null;t.RuntimeOfferOwner=null;t.RuntimeAdmission=default(RuntimeRoadAdmission);
     // Once a native action exists this ticket cannot switch execution paths.
     t.RuntimeTried=true;
    }
    if(t.Action==null){
     var a=t.From;var b=t.To;
     t.Action=new RoadAction(WalkRequiredMask,WalkGroupPenalty,10,10,a.A,a.OffsetA,b.A,b.OffsetA,a.B,a.OffsetB,b.B,b.OffsetB,t.Seed);
     if(t.ProofGraph!=null){t.RoadObserver=new WalkRoadObserver();t.Action.CIM2_WalkRoadObserver=t.RoadObserver;}
    }
    int queued=queue.Submit(world.m_pathManager,t.Action);
    if(queued<0)return WalkAdvance.Failed;
    if(queued>0){if(t.Station)StationRoadSubmitted++;t.Phase++;t.SubmittedAt=Now();}
    else if(queue.NativeCapacityBlocked){
     // Normal queueing can outlast a single road execution while other leases finish.
     long now=Now();int progress=queue.CompletedRoads;
     if(t.AdmissionWaitSince==0 || progress!=t.AdmissionProgress){t.AdmissionWaitSince=now;t.AdmissionProgress=progress;}
     else if(now-t.AdmissionWaitSince>roadTimeout){ExpiredPair=t.Pair;return WalkAdvance.Failed;}
    }
    return WalkAdvance.WaitingForRoad;
   }
   if(t.Phase==3){
    if(t.RuntimeSearch!=null){
     int result=t.RuntimeSearchOwner.Observe(t.RuntimeSearch);
     if(result==0 && Now()-t.SubmittedAt<=roadTimeout)return WalkAdvance.WaitingForRoad;
     if(t.Station)StationRoadCompleted++;
     if(result<=0){
      t.RuntimeSearchOwner.DiscardNegativeSearch(t.RuntimeSearch);
      t.RuntimeSearch=null;t.RuntimeSearchOwner=null;t.Phase=2;return WalkAdvance.Integrating;
     }
     if(result==2 && t.ProofGraph!=null && NumericNegativeProofEnabled){
      t.Proof=t.RuntimeSearchOwner.TakeNegativeProof(t.RuntimeSearch,t.ProofGraph,t.From,t.To,t.SearchSeed,t.FixedLength);
      if(t.Proof==null)Interlocked.Increment(ref numericNegativeProofUncovered);
      else if(verifyNumericNegativeProof){
       t.Expanded=t.RuntimeSearchOwner.Expanded(t.RuntimeSearch);
       var original=t.ProofGraph.Prove(t.From,t.To,t.SearchSeed,t.Expanded,null,t.FixedLength,true);
       if(!NumericNegativeProofMatches(t.Proof,original)){
        Interlocked.Increment(ref numericNegativeProofMismatch);
        Interlocked.Exchange(ref numericNegativeProofDisabled,1);
        t.Proof=original;
       }else Interlocked.Increment(ref numericNegativeProofAccepted);
      }else Interlocked.Increment(ref numericNegativeProofAccepted);
     }
     if(t.ProofGraph!=null && t.Proof==null && t.Expanded==null)t.Expanded=t.RuntimeSearchOwner.Expanded(t.RuntimeSearch);
     if(result==2){
      Interlocked.Increment(ref WalkRoadSearchExhausted);
      VerifyStationMeasurement(t);
      if(t.Proof!=null)t.Proof.StationVerificationTicks=t.StationVerificationTicks;
      t.Terminal=t.Unreachable=true;return WalkAdvance.NoPedestrianPath;
     }
     Interlocked.Increment(ref WalkRoadSearchReached);
     t.Path=new RoadPathSegment[t.RuntimeSearch.Path.Length];t.Phase=4;
    }else if(t.LoadingSearch!=null){
     int result=queue.AcceptLoading(t.LoadingSearch);
     if(result==0){
      if(Now()-t.SubmittedAt<=roadTimeout)return WalkAdvance.WaitingForRoad;
      queue.StopLoadingRoadPool();result=queue.AcceptLoading(t.LoadingSearch);
     }
     if(t.Station)StationRoadCompleted++;
     if(result<0){t.LoadingSearch=null;t.Phase=2;return WalkAdvance.Integrating;}
     if(t.ProofGraph!=null)t.Expanded=queue.LoadingExpanded(t.LoadingSearch);
     if(result==2){
      Interlocked.Increment(ref WalkRoadSearchExhausted);
      VerifyStationMeasurement(t);
      t.Terminal=t.Unreachable=true;return WalkAdvance.NoPedestrianPath;
     }
     Interlocked.Increment(ref WalkRoadSearchReached);
     t.Path=new RoadPathSegment[t.LoadingSearch.Path.Length];t.Phase=4;
    }else{
    if(!WalkQueueLease.Ready(t.Action)){
     if(Now()-t.SubmittedAt>roadTimeout){ExpiredPair=t.Pair;return WalkAdvance.Failed;}
     return WalkAdvance.WaitingForRoad;
    }
    if(t.Station)StationRoadCompleted++;
    var found=t.Action.m_result;
    if(t.RoadObserver!=null && !t.RoadObserver.Incomplete)t.Expanded=t.RoadObserver.Expanded.Keys;
    if(found==null || found.Length==0){
     if(!t.Action.CIM2_ConfirmedNoWalk())return WalkAdvance.Failed;
     if(queue.Online)Interlocked.Increment(ref WalkRoadSearchExhausted);
     VerifyStationMeasurement(t);
     t.Terminal=t.Unreachable=true;
     return WalkAdvance.NoPedestrianPath;
    }
    if(queue.Online)Interlocked.Increment(ref WalkRoadSearchReached);
    t.Path=new RoadPathSegment[found.Length];t.Phase++;if(!HasTime)return WalkAdvance.Integrating;
    }
   }
   if(t.Phase==4){
    int size=t.Path.Length;
    while(t.Copied<size && used<budget && HasTime){
     var part=t.RuntimeSearch!=null?t.RuntimeSearchOwner.Original(t.RuntimeSearch.Path[t.Copied]):
      t.LoadingSearch!=null?queue.LoadingOriginal(t.LoadingSearch.Path[t.Copied]):
      t.Action.m_result[t.Copied] as RoadPathSegment;
     if(part==null || part.m_road==null)return WalkAdvance.Failed;
     t.Path[t.Copied++]=part;used++;
    }
    if(t.Copied!=size)return WalkAdvance.Integrating;
    t.LoadingSearch=null;
    t.Phase++;if(!HasTime || used>=budget)return WalkAdvance.Integrating;
   }
   if(t.Phase==5){
    long start=Now();var walker=new CharacterData();walker.m_gameState=world;
    if(!walker.CIM2_MeasureAddPath(t.Path,t.From.LaneA,t.From.OffsetA,t.To.LaneA,t.To.OffsetA))return WalkAdvance.Failed;
    t.Walker=walker;t.Last=t.From.HasDoor?t.From.Door:walker.m_target;
    if(t.Points!=null)t.Points.Add(t.Last);AddTarget(t,walker.m_target);t.Seed=1337;t.Phase++;
    PeakInitMicros=Math.Max(PeakInitMicros,(int)((Now()-start)*1000000/System.Diagnostics.Stopwatch.Frequency));
   }
   if(t.BlockAccess){
    while(!t.Walker.m_atDestination && used<budget && HasTime){
     int until=used+Math.Min(8,budget-used),segment=t.Walker.CIM2_GetWalkSegmentIndex();
     do{
      t.Walker.CIM2_MeasureUpdateTargetPosition(ref t.Seed);
      AddTarget(t,t.Walker.m_target);used++;
     }while(used<until && !t.Walker.m_atDestination && t.Walker.CIM2_GetWalkSegmentIndex()==segment);
    }
   }else{
    while(!t.Walker.m_atDestination && used<budget && HasTime){
     t.Walker.CIM2_MeasureUpdateTargetPosition(ref t.Seed);
     AddTarget(t,t.Walker.m_target);used++;
    }
   }
   // Finish at the building door only after confirming that this visit still has time.
   if(!t.Walker.m_atDestination || (t.BlockAccess && !HasTime))return WalkAdvance.Integrating;
   if(t.To.HasDoor)AddTarget(t,t.To.Door);
   if(t.Length>uint.MaxValue/2 || Double.IsNaN(t.Length))return WalkAdvance.Failed;
   VerifyStationMeasurement(t);
   t.Terminal=true;t.FixedLength=fixedLength=(uint)Math.Round(t.Length);return WalkAdvance.Reached;
  }
  public void Release(object handle){
   var t=(Ticket)handle;t.Walker=null;t.Action=null;t.LoadingSearch=null;t.Path=null;t.From=t.To=null;
   t.Expanded=null;t.RoadObserver=null;t.ProofGraph=null;t.Proof=null;
   if(t.RuntimeSearchOwner!=null)t.RuntimeSearchOwner.DiscardNegativeSearch(t.RuntimeSearch);
   t.Released=true;t.RuntimeSearch=null;t.RuntimeSearchOwner=null;
   t.RuntimeOffer=null;t.RuntimeOfferOwner=null;t.RuntimeAdmission=default(RuntimeRoadAdmission);
  }
 }
}
