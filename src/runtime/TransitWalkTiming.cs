using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using A=PathManager.PathFindAction;
using S=PathManager.Segment;

public static partial class CIM2WalkTiming {
 const int Pending=0,Ready=1,Retired=2,Failed=3,ConfirmedStationNoPath=4;
 sealed class Preparation {
  public GameState State;
  public int Epoch,Status;
  public bool Offline;
  public WalkQueueLease Queue;
  public WalkTopologyPreparation Topology;
  public WalkTopologyPreparation PreviousTopology;
  public WalkTopologyPreparation.LayoutCheck CheckTopology;
  public volatile WalkDistanceGeneration StationView;
  public DemandStageEgress StageEgress;
  public int StageEgressRevision;
  public WalkTopologyPreparation PlanningTopology;
  public Dictionary<S,int> StationRows;
  public Dictionary<IStopData,int> StationSameStop;
  public S[][] StationForward;
  public int TopologyRevision,RoadEditRevision;
  public bool RuntimeRoadEdited,RuntimeRoadDemandOnly,ReusedStationLayout;
  public int RuntimeSubjectEdited,StationRevision,BuildingRevision,LineRevision,UnknownSubjectRevision;
  public bool RuntimeTransportEdited{get{return (RuntimeSubjectEdited & (SubjectStations|SubjectLines|SubjectUnknown))!=0;}}
  public volatile bool RuntimeTransportFencePassed;
  public PathManager.Action RuntimeTransportFence;
  public int RuntimeRoadClassification;
  public bool InheritedActiveRoadEdit,InheritedUnpublishedStationRoadEdit;
  public volatile bool BuildingRepairComplete;
  public RuntimeWalkRoadEpoch RuntimeRoad;
  public PathManager.Action RuntimeRoadFence;
  public volatile bool RuntimeRoadFencePassed;
  public bool RuntimeRoadFenceUnavailable;
  public bool RuntimeRoadPreparationDone;
  public WalkStationProofWork StationProofWork;
  public WalkProofGraph.OwnerDeltaCapture StationProofCapture;
  public bool StationProofQueued;
  public long StationProofQueueSince;
  public WalkStationIndex.PostingAssembly StationPostings;
  public bool StationPostingsQueued;
  public long StationPostingsQueueSince;
  public WalkDistanceSnapshot Snapshot;
  public S[][] FrozenForward;
  public uint[] DirectedPairs;
  public Dictionary<S,int> Rows;public Dictionary<IStopData,int> SameStop;
  public AccessStore Access;public WalkBuildPump Pump;
  public NativeLayerWalkDriver Driver;
  public WalkProofGraph ProofGraph;
  public WalkProofGraph.Delta ProofDelta;
  public WalkStationIndex Index,PreviousIndex;
  public WalkStationIndex.MarkDirty DirtyStation;
  public long RemovedKeys;
  public bool DeltaReady,DirtyReady,ProofUnavailable;
  public long WarmStarted,WarmUntil;
  public bool LoadingOwner;
  public StationRebuildTrace RebuildTrace;
 }
 sealed class StationRebuildTrace {
  public long Started,PhaseStarted,Published,Calls,ClockLimits;
  public int Phase,TopologySteps,Completed,NativeSubmitted,NativeCompleted;
  public long GraphWork,DeltaWork,DirtyWork;
  public readonly long[] OwnerTicks=new long[6];
 }
 static int roadEpoch;
 static int topologyRevision,roadEditRevision;
 static volatile int pendingRoadChanges;
 static int activeWalkWriters;
 static WalkStationIndex publishedStationIndex;
 static WalkTopologyPreparation publishedStationTopology;
 static int publishedStationTopologyRevision,publishedStationRoadEditRevision;
 static TransportManager publishedStationTransportManager;
 static PathManager publishedStationPathManager;
 static volatile Preparation current;
 static readonly object gate=new object();
 static readonly Dictionary<A,GameState> awaiting=new Dictionary<A,GameState>();
 static readonly LinkedList<A> notifications=new LinkedList<A>();
 static readonly Dictionary<A,LinkedListNode<A>> notificationNodes=new Dictionary<A,LinkedListNode<A>>();
 static WalkQueueLease gameQueue;
 static long WarmStarts,WarmFencesReady,WarmReady,WarmPrefetched,WarmAnchorHits;
 static long WarmRoadSubmitted,WarmRoadCompleted,WarmElapsedTicks,WarmPrimeTicks;
 static long WalkRoadSubmitted,WalkRoadCompleted,WalkRoadSearchReached,WalkRoadSearchExhausted;
 const int NativeWarmLayer=2,TransitWarmLayer=3,MaxWarmRounds=32;
 const int LoadingFrameMicros=16000,EarlyFrameMicros=1500,LoadingStallSeconds=30;
 static long PrestartAttempts,PrestartReady,PrestartFallbacks,PrestartSubmitted,PrestartCompleted;
 static long PrestartReached,PrestartExhausted,PrestartTopologySteps,PrestartEnterStamp,PrestartExitStamp,SnapshotPublishStamp;
 const int PrestartRunning=1,PrestartPublished=2,PrestartTimedOut=3,PrestartUnavailable=4;
 static int PrestartOutcome;
 static long BuildingPrestartEnter,BuildingPrestartExit,BuildingPrestartSubmitted,BuildingPrestartCompleted;
 static long BuildingPrestartRounds,BuildingPrestartWaits,BuildingPrestartOwnerTicks;
 static int BuildingPrestartOutcome;
 static volatile bool observeDirectedPairs;
 sealed class LoadingStartup {
  public GameState State;
  public PathManager Manager;
  public long Observed,Started,LastProgress,ReachedAtStart,ExhaustedAtStart;
  public long BuildingStarted,LastSample,NextLabel;
  public int IdleSamples;
  public float DisplayPosition;
  public string DisplayText;
  public int Outcome,TopologySteps,SubmittedAtStart,CompletedAtStart;
  public int BuildingSubmittedAtStart,BuildingCompletedAtStart;
  public bool StationsCounted;
  public bool TerrainPrepared;
  public Preparation Preparation;
 }
 static long loadSlices,loadWaits,loadRefills,loadWaitTicks,loadStalls;
 public static long[] GetWalkLoadingSliceDiagnostics(){
  return new long[]{Interlocked.Read(ref loadSlices),Interlocked.Read(ref loadWaits),Interlocked.Read(ref loadRefills),
    Interlocked.Read(ref loadWaitTicks),Interlocked.Read(ref loadStalls),Stopwatch.Frequency};
 }
 static volatile LoadingStartup loadingStartup;
 sealed class WarmStart {
  public GameState State;public PathManager Manager;
  public PathManager.Action RoadFence,TransitFence;
  public long Began;
 }
 static volatile WarmStart queuedWarmStart;
 const int SubjectStations=1,SubjectBuildings=2,SubjectLines=4,SubjectUnknown=8;
 static int stationRevision,buildingRevision,lineRevision,unknownSubjectRevision;
 static readonly bool stageOwnsWalkFrame=typeof(GameState).Assembly.GetType("CIM2StageTransit",false)!=null;
 public static bool StageOwnsWalkFrame(){return stageOwnsWalkFrame;}
 static class WarmNative {
  const BindingFlags Fields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
  public static readonly FieldInfo Layers=typeof(PathManager).GetField("m_layers",Fields);
  static readonly Type Layer=typeof(PathManager).GetNestedType("Layer",BindingFlags.Public|BindingFlags.NonPublic);
  static readonly Type Session=typeof(PathManager).Assembly.GetType("SessionData",false);
  public static readonly FieldInfo Editor=Session==null?null:
      Session.GetField("m_editorMode",BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic);
  public static readonly FieldInfo Transit=Layer==null?null:Layer.GetField("CIM2_TransitLayer",Fields);
  public static readonly FieldInfo Gate=Layer==null?null:Layer.GetField("m_queueLock",Fields);
  public static readonly FieldInfo Destroyed=Layer==null?null:Layer.GetField("m_destroyed",Fields);
 }
 public static long[] GetWalkPreparationDiagnostics(){
  return new long[]{Interlocked.Read(ref WarmStarts),Interlocked.Read(ref WarmFencesReady),Interlocked.Read(ref WarmReady),
    Interlocked.Read(ref WarmPrefetched),Interlocked.Read(ref WarmAnchorHits),Interlocked.Read(ref WarmRoadSubmitted),
    Interlocked.Read(ref WarmRoadCompleted),Interlocked.Read(ref WarmElapsedTicks),Interlocked.Read(ref WarmPrimeTicks),
    Interlocked.Read(ref WalkRoadSubmitted),Interlocked.Read(ref WalkRoadCompleted),
    Interlocked.Read(ref WalkRoadSearchReached),Interlocked.Read(ref WalkRoadSearchExhausted),
    Interlocked.Read(ref PrestartAttempts),Interlocked.Read(ref PrestartReady),Interlocked.Read(ref PrestartFallbacks),
    Interlocked.Read(ref PrestartSubmitted),Interlocked.Read(ref PrestartCompleted),Interlocked.Read(ref PrestartReached),
    Interlocked.Read(ref PrestartExhausted),Interlocked.Read(ref PrestartTopologySteps),Interlocked.Read(ref PrestartEnterStamp),
    Interlocked.Read(ref PrestartExitStamp),Interlocked.CompareExchange(ref PrestartOutcome,0,0),Interlocked.Read(ref SnapshotPublishStamp)};
 }
 public static long[] GetBuildingWalkStartupDiagnostics(){
  return new long[]{Interlocked.CompareExchange(ref BuildingPrestartOutcome,0,0),Interlocked.Read(ref BuildingPrestartEnter),
   Interlocked.Read(ref BuildingPrestartExit),Interlocked.Read(ref BuildingPrestartSubmitted),Interlocked.Read(ref BuildingPrestartCompleted),
   Interlocked.Read(ref BuildingPrestartRounds),Interlocked.Read(ref BuildingPrestartWaits),Interlocked.Read(ref BuildingPrestartOwnerTicks)};
 }

 public static void EnableWalkDirectedPairDiagnostics(){observeDirectedPairs=true;}
 public static uint[] GetWalkDirectedPairs(object handle,GameState state){
  var p=handle as Preparation;
  if(InspectStatus(p,state)!=Ready || p.DirectedPairs==null)return null;
  var copy=(uint[])p.DirectedPairs.Clone();
  return InspectStatus(p,state)==Ready?copy:null;
 }
 static uint[] CaptureDirectedPairs(WalkTopologyPreparation graph,WalkDistanceSnapshot snapshot){
  var result=new uint[checked(graph.Alight.Length*3)];
  var identities=new Dictionary<uint,ObjectData>();
  for(int i=0;i<graph.Alight.Length;i++){
   var from=graph.Alight[i] as ObjectData;var to=graph.Board[i] as ObjectData;
   if(!RecordStopIdentity(identities,from) || !RecordStopIdentity(identities,to))return null;
   result[i*3]=from.m_objectID;result[i*3+1]=to.m_objectID;result[i*3+2]=snapshot.PairLength(i);
  }
  return result;
 }
 static bool RecordStopIdentity(Dictionary<uint,ObjectData> identities,ObjectData stop){
  if(Object.ReferenceEquals(stop,null) || stop.m_objectID==0)return false;
  ObjectData known;
  if(identities.TryGetValue(stop.m_objectID,out known))return Object.ReferenceEquals(stop,known);
  identities.Add(stop.m_objectID,stop);return true;
 }

 static bool EligibleLoadingOwner(GameState state){
  return !Object.ReferenceEquals(state,null) && !state.m_gameStarted && state.m_simulationThread==null &&
      CanOptimizeWalkOnline() && WarmNative.Editor!=null && !(bool)WarmNative.Editor.GetValue(null);
 }
 // Called on Unity's owner thread before the game's loading and error checks.
 public static void ObserveWalkLoading(GameState state){
  var start=loadingStartup;
  if(!EligibleLoadingOwner(state)){
   if(start!=null && Object.ReferenceEquals(start.State,state)){
    FinishLoading(start,PrestartUnavailable);loadingStartup=null;
   }
   return;
  }
  if(start!=null && (!Object.ReferenceEquals(start.State,state) ||
     !Object.ReferenceEquals(start.Manager,state.m_pathManager))){
   FinishLoading(start,PrestartUnavailable);start=null;
  }
  if(start==null)loadingStartup=start=new LoadingStartup{State=state,Manager=state.m_pathManager,Observed=Stopwatch.GetTimestamp()};
  if(state.m_errorMessage!=null)FinishLoading(start,PrestartUnavailable);
 }
 public static bool KeepWalkLoadingScreen(){
  var start=loadingStartup;
  return start!=null && start.Outcome<=PrestartRunning && EligibleLoadingOwner(start.State) &&
      start.State.m_errorMessage==null;
 }

 // GameState.StartGame invokes this after terrain startup, before starting the
 // simulation thread. The path layers already exist and own their own queues.
 public static void BeginBeforeGameStart(GameState state){
  try{TryBeginBeforeGameStart(state);}
  catch(Exception){queuedWarmStart=null;}
 }
 static void TryBeginBeforeGameStart(GameState state){
  if(Object.ReferenceEquals(state,null) || state.m_gameStarted || state.m_loadingThread!=null ||
     state.m_simulationThread!=null || !CanOptimizeWalkOnline())return;
  var manager=state.m_pathManager;
  if(Object.ReferenceEquals(manager,null) || Object.ReferenceEquals(state.m_transportManager,null) ||
     WarmNative.Layers==null || WarmNative.Transit==null || WarmNative.Gate==null)return;
  var layers=WarmNative.Layers.GetValue(manager) as Array;
  if(layers==null || layers.Length<=TransitWarmLayer)return;
  var transit=layers.GetValue(TransitWarmLayer);
  if(LayerUnavailable(layers.GetValue(NativeWarmLayer)) || LayerUnavailable(transit))return;
  var roadGate=manager.CIM2_WalkQueueGate();
  var transitGate=transit==null?null:WarmNative.Gate.GetValue(transit);
  if(roadGate==null || transitGate==null || !Monitor.TryEnter(roadGate,0))return;
  try{
   if(!Monitor.TryEnter(transitGate,0))return;
   try{
    // Future transit-layer writes must invalidate the new generation even
    // before the first passenger enrolls. The two markers fence older edits.
    WarmNative.Transit.SetValue(transit,true);
    var start=new WarmStart{State=state,Manager=manager,Began=Stopwatch.GetTimestamp(),
        RoadFence=new PathManager.Action(),TransitFence=new PathManager.Action()};
    manager.AddAction(NativeWarmLayer,start.RoadFence);
    manager.AddAction(TransitWarmLayer,start.TransitFence);
    queuedWarmStart=start;Interlocked.Increment(ref WarmStarts);
   }finally{Monitor.Exit(transitGate);}
  }finally{Monitor.Exit(roadGate);}
 }
 static bool LayerUnavailable(object layer){
  return layer==null || WarmNative.Destroyed==null || (bool)WarmNative.Destroyed.GetValue(layer);
 }
 static bool LoadingLayersAlive(PathManager manager){
  if(Object.ReferenceEquals(manager,null) || WarmNative.Layers==null)return false;
  var layers=WarmNative.Layers.GetValue(manager) as Array;
  return layers!=null && layers.Length>TransitWarmLayer &&
      !LayerUnavailable(layers.GetValue(NativeWarmLayer)) && !LayerUnavailable(layers.GetValue(TransitWarmLayer));
 }

 // A non-ready marker never blocks the loading or simulation owner. Let the
 // normal frame path take over if the startup queue does not settle promptly.
 static bool AwaitWarmFences(GameState state,bool loading,out WarmStart ready){
  ready=null;var start=queuedWarmStart;
  if(start==null)return false;
  if(!Object.ReferenceEquals(start.State,state) || !Object.ReferenceEquals(start.Manager,state.m_pathManager) ||
     !CanOptimizeWalkOnline() || !loading && Stopwatch.GetTimestamp()-start.Began>=Stopwatch.Frequency/4){
   queuedWarmStart=null;return false;
  }
  if(!WalkQueueLease.FenceReady(start.RoadFence) || !WalkQueueLease.FenceReady(start.TransitFence))return true;
  queuedWarmStart=null;ready=start;Interlocked.Increment(ref WarmFencesReady);return false;
 }

 // Earlier installers call this within StartGame. New installs enter through Update.
 public static void PrimeBeforeGameStart(GameState state){
  if(queuedWarmStart!=null)AdvanceBeforeGameStart(state);
 }
 // True permits the original single-player StartGame. False yields to Unity.
 public static bool AdvanceBeforeGameStart(GameState state){
  ObserveWalkLoading(state);
  var start=loadingStartup;
  if(start==null || !Object.ReferenceEquals(start.State,state) || start.Outcome>PrestartRunning)return true;
  try{return StepLoadingStartup(start);}
  catch(Exception){FinishLoading(start,PrestartUnavailable);return true;}
 }
 // No elapsed-time ceiling. A slow frame, minimized window or suspended
 // laptop cannot trip the watchdog without repeated idle owner callbacks.
 static bool LoadingStalled(LoadingStartup start,long now){
  if(start.LastProgress!=start.LastSample){
   start.LastSample=start.LastProgress;start.IdleSamples=0;return false;
  }
  return ++start.IdleSamples>=120 && now-start.LastProgress>=LoadingStallSeconds*Stopwatch.Frequency;
 }
 static string LoadCaption(int phase,long done,long total,bool english){
  switch(phase){
  case 1:return english?"Preparing pedestrian network…":"正在准备步行路网…";
  case 2:return english?"Mapping transfers…":"正在整理换乘站点…";
  case 3:return (english?"Station walks (":"正在计算站间步行距离（")+done.ToString("N0",System.Globalization.CultureInfo.InvariantCulture)+
    " / "+total.ToString("N0",System.Globalization.CultureInfo.InvariantCulture)+(english?")":"）");
  case 4:return (english?"Building access (":"正在计算建筑接驳（已扫描 ")+done.ToString("N0",System.Globalization.CultureInfo.InvariantCulture)+
    (english?" buildings scanned)":" 栋）");
  default:return english?"Finalizing walking routes…":"正在整理步行数据…";
  }
 }
 // Called only by the Unity loading overlay. The bar is stage-local, with
 // no guessed OD denominator while doors are still being enumerated.
 public static float ShowWalkLoadingProgress(UILabel label){
  var start=loadingStartup;
  if(start==null || start.Started==0)return 0.96f;
  try{
   long now=Stopwatch.GetTimestamp();
   if(now<start.NextLabel)return start.DisplayPosition;
   start.NextLabel=now+Stopwatch.Frequency/8;
   var p=start.Preparation;
   int phase=1;long done=0,total=0;float position=0;
   if(p!=null){
    if(start.BuildingStarted!=0){
     var job=buildingWalk;
     phase=4;
     if(job!=null && Object.ReferenceEquals(job.World,p)){
      done=job.Buildings;position=job.LoadingFraction;
      if(job.LoadingScanDrained)phase=5;
     }
    }else if(p.Pump!=null && p.Topology!=null && p.Topology.Alight!=null){
     phase=3;done=p.Pump.Resolved;total=p.Topology.Alight.Length;
     if(total>0)position=(float)done/total;
    }else if(p.Queue.LoadingGraphCaptured){
     phase=2;if(p.Topology!=null)position=p.Topology.LoadingFraction;
    }else position=p.Queue.LoadingCaptureFraction;
   }
   string code=Locale.GetCurrentLocaleCode();
   string caption=LoadCaption(phase,done,total,!String.IsNullOrEmpty(code) && code.StartsWith("en",StringComparison.OrdinalIgnoreCase));
   if(!Object.ReferenceEquals(label,null) && label.text!=caption)label.text=caption;
   start.DisplayText=caption;
   start.DisplayPosition=phase==5?0.99f:Math.Min(0.99f,Math.Max(0f,position));
  }catch(Exception){/* A missing label must not block the game handoff. */}
  return start.DisplayPosition;
 }
 static bool StepLoadingStartup(LoadingStartup start){
  var state=start.State;
  long now=Stopwatch.GetTimestamp();
  long frameDeadline=now+Math.Max(1,LoadingFrameMicros*Stopwatch.Frequency/1000000);
  if(start.Started==0){
   start.Started=start.LastProgress=now;start.Outcome=PrestartRunning;
   start.ReachedAtStart=Interlocked.Read(ref WalkRoadSearchReached);
   start.ExhaustedAtStart=Interlocked.Read(ref WalkRoadSearchExhausted);
   Interlocked.Increment(ref PrestartAttempts);
   Interlocked.Exchange(ref PrestartEnterStamp,now);
   Interlocked.Exchange(ref PrestartOutcome,PrestartRunning);
  }
  if(LoadingStalled(start,now)){
   Interlocked.Increment(ref loadStalls);
   FinishLoading(start,PrestartTimedOut);return true;
  }
  if(!EligibleLoadingOwner(state) || state.m_loadingThread!=null ||
     Object.ReferenceEquals(state.m_transportManager,null) || !LoadingLayersAlive(start.Manager)){
   FinishLoading(start,PrestartUnavailable);return true;
  }
  var p=start.Preparation;
  if(!RoadEditsIdle()){
   if(p==null)return false;
   FinishLoading(start,PrestartUnavailable);return true;
  }
  if(p==null){
   if(!start.TerrainPrepared){
    // StartGame also calls this idempotent operation before its normal handoff.
    if(!Object.ReferenceEquals(state.m_terrainManager,null))state.m_terrainManager.GenerateIfNotLoaded();
    start.TerrainPrepared=true;
   }
   if(queuedWarmStart==null)TryBeginBeforeGameStart(state);
   WarmStart warm;if(AwaitWarmFences(state,true,out warm) || warm==null)return false;
   p=start.Preparation=OnlinePreparation(state,warm);
   p.LoadingOwner=true;
   start.SubmittedAtStart=p.Queue.SubmittedRoads;start.CompletedAtStart=p.Queue.CompletedRoads;
   start.LastProgress=Stopwatch.GetTimestamp();
  }
  int status=InspectStatus(p,state);var topology=p.Topology;
  if(status==Pending){
   long before=WarmProgress(p);
   long remaining=frameDeadline-Stopwatch.GetTimestamp();
   if(remaining<=0)return false;
   AdvanceWarm(p,(int)Math.Max(1,remaining*1000000/Stopwatch.Frequency),true);
   if(WarmProgress(p)!=before)start.LastProgress=Stopwatch.GetTimestamp();
   if(topology!=null)start.TopologySteps=topology.Steps;
   status=InspectStatus(p,state);
  }
  if(status==Pending)return false;
  if(status!=Ready){FinishLoading(start,PrestartUnavailable);return true;}
  if(start.BuildingStarted==0){
   CountStartupStations(start,p);
   start.BuildingStarted=start.LastProgress=Stopwatch.GetTimestamp();
   start.BuildingSubmittedAtStart=p.Queue.SubmittedRoads;start.BuildingCompletedAtStart=p.Queue.CompletedRoads;
   Interlocked.Exchange(ref BuildingPrestartOutcome,PrestartRunning);
   Interlocked.Exchange(ref BuildingPrestartEnter,start.BuildingStarted);
  }
  int building=StepLoadingBuildings(start,p,frameDeadline);
  if(building==Pending)return false;
  FinishLoading(start,building==Ready?PrestartPublished:PrestartUnavailable);
  return true;
 }
 static int StepLoadingBuildings(LoadingStartup start,Preparation p,long deadline){
  long began=Stopwatch.GetTimestamp();int rounds=0,waits=0,status=Pending;
  try{
   while(rounds<MaxWarmRounds && Stopwatch.GetTimestamp()<deadline){
    long before=GetLoadingBuildingProgress(p);
    int completion=p.Queue.LoadingCompletionVersion;
    status=AdvanceLoadingBuildings(p,deadline);rounds++;
    if(status!=Pending)return status;
    if(GetLoadingBuildingProgress(p)!=before){start.LastProgress=Stopwatch.GetTimestamp();continue;}
    if(waits!=0 || deadline-Stopwatch.GetTimestamp()<Stopwatch.Frequency/1000)break;
    waits++;
    if(!p.Queue.WaitLoadingCompletion(completion))break;
   }
   return status;
  }finally{
   Interlocked.Add(ref BuildingPrestartRounds,rounds);Interlocked.Add(ref BuildingPrestartWaits,waits);
   Interlocked.Add(ref BuildingPrestartOwnerTicks,Stopwatch.GetTimestamp()-began);
  }
 }
 static void CountStartupStations(LoadingStartup start,Preparation p){
  if(start.StationsCounted)return;
  start.StationsCounted=true;
  if(p!=null){
   Interlocked.Add(ref PrestartSubmitted,p.Queue.SubmittedRoads-start.SubmittedAtStart);
   Interlocked.Add(ref PrestartCompleted,p.Queue.CompletedRoads-start.CompletedAtStart);
  }
  Interlocked.Add(ref PrestartReached,Interlocked.Read(ref WalkRoadSearchReached)-start.ReachedAtStart);
  Interlocked.Add(ref PrestartExhausted,Interlocked.Read(ref WalkRoadSearchExhausted)-start.ExhaustedAtStart);
 }
 static void FinishLoading(LoadingStartup start,int outcome){
  if(start==null || start.Outcome>PrestartRunning)return;
  var p=start.Preparation;
  bool stationReady=InspectStatus(p,start.State)==Ready;
  if(outcome==PrestartPublished && !stationReady)outcome=PrestartUnavailable;
  int previous=Interlocked.CompareExchange(ref start.Outcome,outcome,PrestartRunning);
  if(previous!=PrestartRunning && Interlocked.CompareExchange(ref start.Outcome,outcome,0)!=0)return;
  var warm=queuedWarmStart;
  if(warm!=null && Object.ReferenceEquals(warm.State,start.State))queuedWarmStart=null;
  if(p!=null){
   if(start.BuildingStarted!=0){
    Interlocked.Add(ref BuildingPrestartSubmitted,p.Queue.SubmittedRoads-start.BuildingSubmittedAtStart);
    Interlocked.Add(ref BuildingPrestartCompleted,p.Queue.CompletedRoads-start.BuildingCompletedAtStart);
    Interlocked.Exchange(ref BuildingPrestartExit,Stopwatch.GetTimestamp());
    Interlocked.Exchange(ref BuildingPrestartOutcome,outcome);
    if(outcome!=PrestartPublished)RetireBuildingWalk(p);
   }
   p.LoadingOwner=false;
   p.Queue.EndLoadingRoadWorkers();
   if(!stationReady && Object.ReferenceEquals(current,p)){
    InvalidateWalkRoads();Retire(p);
   }
  }
  if(start.Started==0)return;
  CountStartupStations(start,p);
  Interlocked.Add(ref PrestartTopologySteps,start.TopologySteps);
  if(stationReady)Interlocked.Increment(ref PrestartReady);
  else Interlocked.Increment(ref PrestartFallbacks);
  Interlocked.Exchange(ref PrestartExitStamp,Stopwatch.GetTimestamp());
  Interlocked.Exchange(ref PrestartOutcome,stationReady?PrestartPublished:outcome);
 }

 sealed class LaneState {
  internal RoadLane Lane;internal int Mask,Directions,Offset,Length;internal RoadLaneDestination Destinations;
  internal LaneState(RoadLane lane){
   Lane=lane;if(lane==null)return;Mask=lane.m_typeMask;Directions=lane.m_directions;
   Offset=lane.m_offset;Length=lane.m_length;Destinations=lane.m_destinations;
  }
  internal bool Matches(RoadLane lane){return Object.ReferenceEquals(lane,Lane) && (lane==null ||
    lane.m_typeMask==Mask && lane.m_directions==Directions && lane.m_offset==Offset &&
    lane.m_length==Length && Object.ReferenceEquals(lane.m_destinations,Destinations));}
 }
 static bool PublishedPedestrianRoad(RoadData road){
  if(current==null || road==null)return false;
  var a=road.m_walkSegmentA;var b=road.m_walkSegmentB;
  return a!=null && Object.ReferenceEquals(a.m_road,road) || b!=null && Object.ReferenceEquals(b.m_road,road);
 }
 public static object CaptureLanes(RoadData road){
  if(!PublishedPedestrianRoad(road))return null;
  if(road.m_lanes==null)return new LaneState[0];
  var lanes=new LaneState[road.m_lanes.Length];
  for(int i=0;i<lanes.Length;i++)lanes[i]=new LaneState(road.m_lanes[i]);
  return lanes;
 }
 public static void FinishLanes(RoadData road,object captured){
  var lanes=captured as LaneState[];
  if(lanes==null || !PublishedPedestrianRoad(road))return;
  if(road.m_lanes==null && lanes.Length==0)return;
  if(lanes!=null && road.m_lanes!=null && road.m_lanes.Length==lanes.Length){
   int i=0;while(i<lanes.Length && lanes[i].Matches(road.m_lanes[i]))i++;
   if(i==lanes.Length)return;
  }
  MarkTrackedRoadChange();
 }
 public static void FinishStop(StopData stop,FixedVector3D position,int angle,BuildingData entrance){
  if(current!=null && (position.x!=stop.m_position.x || position.y!=stop.m_position.y || position.z!=stop.m_position.z ||
    angle!=stop.m_angle || !Object.ReferenceEquals(entrance,stop.m_entrance)))InvalidateWalkSubject(SubjectStations);
 }
 static readonly Dictionary<PathManager.Action,PathManager> roadEdits=new Dictionary<PathManager.Action,PathManager>();
 public static void TrackRoadEdit(PathManager manager,PathManager.Action action){
  lock(gate){roadEdits[action]=manager;pendingRoadChanges=roadEdits.Count;MarkTrackedRoadChange();}
 }
 public static void EndRoadEdit(PathManager.Action action){
  lock(gate){if(roadEdits.Remove(action)){MarkTrackedRoadChange();pendingRoadChanges=roadEdits.Count;}}
 }
 static int Epoch(){return Interlocked.CompareExchange(ref roadEpoch,0,0);}
 public static int WalkRoadEpoch(){return Epoch();}
 public static bool WalkMutationPending(){return pendingRoadChanges!=0 || WalkMutationInProgress();}
 public static int GameWalkPreparationStatus(GameState state){return InspectStatus(current,state);}
 public static int RoutingWalkTimingVersion(){return 2;}
 static void MarkTrackedRoadChange(){lock(gate){roadEditRevision++;Interlocked.Increment(ref roadEpoch);}}
 public static void InvalidateWalkRoads(){InvalidateWalkSubject(SubjectUnknown);}
 public static void InvalidateWalkSubject(int subjects){
  if(subjects==0 || (subjects & ~15)!=0)subjects=SubjectUnknown;
  lock(gate){
   if((subjects & SubjectStations)!=0)stationRevision++;
   if((subjects & SubjectBuildings)!=0)buildingRevision++;
   if((subjects & SubjectLines)!=0)lineRevision++;
   if((subjects & SubjectUnknown)!=0)unknownSubjectRevision++;
   topologyRevision++;Interlocked.Increment(ref roadEpoch);
  }
 }
 static int ChangedWalkSubjects(Preparation old){
  int subjects=0;
  if(old.StationRevision!=stationRevision)subjects|=SubjectStations;
  if(old.BuildingRevision!=buildingRevision)subjects|=SubjectBuildings;
  if(old.LineRevision!=lineRevision)subjects|=SubjectLines;
  if(old.UnknownSubjectRevision!=unknownSubjectRevision)subjects|=SubjectUnknown;
  if(old.Status==Pending || !old.BuildingRepairComplete)subjects|=old.RuntimeSubjectEdited;
  return subjects;
 }
 public static bool BeginWalkMutation(){
  lock(gate){
   if(current==null)return false;
   Interlocked.Increment(ref activeWalkWriters);return true;
  }
 }
 public static void EndWalkMutation(bool entered){
  if(!entered)return;
  lock(gate)Interlocked.Decrement(ref activeWalkWriters);
 }
 static bool WalkMutationInProgress(){return Interlocked.CompareExchange(ref activeWalkWriters,0,0)!=0;}
 static bool CanCommitWalk(Preparation p,bool requireReady){
  // Caller holds gate. All snapshots and dependents publish through the same
  // owner/epoch admission. Active native writers do not run under this lock.
  return p!=null && p.Epoch==Epoch() &&
   (p.Offline || Object.ReferenceEquals(current,p) && roadEdits.Count==0 && !WalkMutationInProgress()) &&
   (!requireReady || p.Status==Ready);
 }
 static Preparation Begin(GameState world,bool offline,WalkQueueLease queue){
  var p=new Preparation{State=world,Epoch=Epoch(),Offline=offline,Queue=queue};
  if(Object.ReferenceEquals(world,null) || Object.ReferenceEquals(world.m_transportManager,null)){p.Status=Failed;return p;}
  p.Topology=new WalkTopologyPreparation(world,p.Epoch);
  // An empty world has a complete graph immediately, even if no road worker exists.
  if(world.m_transportManager.m_firstLine==null)Advance(p,4,1,1,250);
  return p;
 }
 // Callers must own an isolated, deserialized game graph. Dequeue and execute
 // pending pedestrian requests on that graph before the next preparation step.
 public static object BeginOfflineWalkTiming(GameState world){return Begin(world,true,new WalkQueueLease(12,true));}
 public static A TakeOfflineWalkAction(object handle){
  var p=handle as Preparation;return p!=null && p.Offline && (p.Status==Pending || p.Status==Ready) && p.Epoch==Epoch()?p.Queue.TakeOffline():null;
 }
 public static int StepOfflineWalkTiming(object handle,int entries,int requests,int waypoints,int microseconds){
  var p=handle as Preparation;if(p==null || !p.Offline)return Failed;
  if(entries<1 || requests<1 || waypoints<1 || microseconds<1)return Failed;
  return Advance(p,entries,requests,waypoints,microseconds);
 }
 public static void EndOfflineWalkTiming(object handle){var p=handle as Preparation;if(p!=null && p.Offline){Retire(p);p.Queue.AfterLayerStopped();}}
 public static int InspectStatus(object handle,GameState state){
  var p=handle as Preparation;if(p==null)return Pending;
  if(!Object.ReferenceEquals(p.State,state) || p.Epoch!=Epoch() || (!p.Offline && (!Object.ReferenceEquals(current,p) || WalkMutationInProgress())))return Retired;
  return Interlocked.CompareExchange(ref p.Status,0,0);
 }
 static int Advance(Preparation p,int entries,int requests,int waypoints,int micros){
  int status=InspectStatus(p,p.State);if(status!=Pending)return status;
  long started=Stopwatch.GetTimestamp(),deadline=unchecked(started+Math.Max(1,(long)micros*Stopwatch.Frequency/1000000));
  var trace=p.RebuildTrace;if(trace!=null)Interlocked.Increment(ref trace.Calls);
  try{return AdvanceStationDistances(p,entries,requests,waypoints,micros,deadline);}
  finally{if(trace!=null && Stopwatch.GetTimestamp()>=deadline)Interlocked.Increment(ref trace.ClockLimits);}
 }
 static long StartStationPhase(StationRebuildTrace trace,int phase){
  if(trace==null)return 0;
  long now=Stopwatch.GetTimestamp();
  if(trace.Phase!=phase){Interlocked.Exchange(ref trace.PhaseStarted,now);Interlocked.Exchange(ref trace.Phase,phase);}
  return now;
 }
 static void FinishStationPhase(StationRebuildTrace trace,int phase,long started){
  if(trace!=null)Interlocked.Add(ref trace.OwnerTicks[phase-1],Stopwatch.GetTimestamp()-started);
 }
 public static long[] GetWalkStationRebuildDiagnostics(){
  lock(gate){
   var p=current;var t=p==null?null:p.RebuildTrace;
   if(t==null)return new long[]{Epoch(),p==null?Pending:InspectStatus(p,p.State),0,Stopwatch.Frequency,
    0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,notifications.Count,0};
   var index=p.Index;
   return new long[]{Epoch(),InspectStatus(p,p.State),Interlocked.CompareExchange(ref t.Phase,0,0),Stopwatch.Frequency,
    Interlocked.Read(ref t.Started),Interlocked.Read(ref t.PhaseStarted),Interlocked.Read(ref t.Published),Interlocked.Read(ref t.Calls),
    Interlocked.Read(ref t.OwnerTicks[0]),Interlocked.Read(ref t.OwnerTicks[1]),Interlocked.Read(ref t.OwnerTicks[2]),
    Interlocked.Read(ref t.OwnerTicks[3]),Interlocked.Read(ref t.OwnerTicks[4]),Interlocked.Read(ref t.OwnerTicks[5]),
    t.TopologySteps,Interlocked.Read(ref t.GraphWork),Interlocked.Read(ref t.DeltaWork),Interlocked.Read(ref t.DirtyWork),t.Completed,
    index==null?0:index.Reused,t.NativeSubmitted,t.NativeCompleted,notifications.Count,Interlocked.Read(ref t.ClockLimits)};
  }
 }
 static int AdvanceStationDistances(Preparation p,int entries,int requests,int waypoints,int micros,long deadline){
  var trace=p.RebuildTrace;
  // A post-edit index permits more work per callback under the same absolute
  // wall clock. Loading, non-incremental and offline schedules are unchanged.
  bool indexedRebuild=p.PreviousIndex!=null && !forceFullWalk && !p.LoadingOwner;
  int scanEntries=indexedRebuild?entries*8:entries;
  if(p.Driver==null){
   // Capture only after both native fences. Workers build private clones
   // from frozen arrays while the owner indexes the transit lines.
   if(p.LoadingOwner && !p.Queue.PrepareLoadingRoadWorkers(p.State,512,deadline))return Pending;
   if(p.PreviousTopology!=null){
    if(p.CheckTopology==null)p.CheckTopology=new WalkTopologyPreparation.LayoutCheck(p.PreviousTopology,p.State.m_transportManager);
    var check=p.CheckTopology;
    long mark=StartStationPhase(trace,1);
    try{
     if(!p.CheckTopology.Advance(scanEntries,deadline))return Pending;
     lock(gate){
      if(!CanCommitWalk(p,false))return Retired;
      if(p.CheckTopology.Ready && p.TopologyRevision==topologyRevision){
       // Native line slots can be unchanged while newly anchored transfer
       // candidates need a fresh enumeration on the edited road graph.
       p.ReusedStationLayout=true;
       if(p.PreviousTopology.Planning==null){
        var layout=new WalkTopologyPreparation(p.State,p.Epoch,p.PreviousTopology);
        p.Topology=layout;p.StationRows=layout.Index;p.StationSameStop=layout.SameStop;
        p.StationForward=layout.FrozenForward;p.StationView=layout.Generation;
       }
      }
     }
     p.PreviousTopology=null;p.CheckTopology=null;
    }finally{
     if(trace!=null)trace.TopologySteps=check.Steps;
     FinishStationPhase(trace,1,mark);
    }
   }
   if(p.Topology.Generation==null && !p.Topology.Failed){
    long mark=StartStationPhase(trace,1);
    try{
     if(!p.Topology.Step(scanEntries,deadline))return Pending;
    }finally{
     if(trace!=null)trace.TopologySteps=p.Topology.Steps;
     FinishStationPhase(trace,1,mark);
    }
   }
   if(p.Topology.Failed){Interlocked.Exchange(ref p.Status,Failed);return Failed;}
   var graph=p.Topology;
   if(graph.Alight.Length>0){
    if(!PrepareStationProofs(p,scanEntries,deadline))return Pending;
    if(p.RuntimeRoadEdited && p.RuntimeRoadClassification==0)p.RuntimeRoadClassification=1;
    if(RuntimeWalkEditFenced(p) && !p.RuntimeRoadPreparationDone){
     if(!PrepareRuntimeWalkRoads(p,entries,deadline))return Pending;
     p.RuntimeRoadPreparationDone=true;
    }
    int capacity=p.LoadingOwner?Math.Max(12,p.Queue.LoadingSubmissionCapacity):12;
    p.Driver=new NativeLayerWalkDriver(p.State,graph.Alight,graph.Board,p.Queue,30000,p.WarmStarted!=0);
    p.Driver.SetStationIndex(p.Index,p.PreviousIndex,p.DirtyStation);
    if(graph.Planning!=null)p.Driver.SetRequiredNativeStationPairs(graph.RequiredNativePairs);
    p.Driver.EnableStationDemandOnly(p.RuntimeRoadDemandOnly && !p.InheritedUnpublishedStationRoadEdit);
    p.Driver.SetRuntimeRoad(p.RuntimeRoad);
    p.Pump=new WalkBuildPump(graph.Generation,p.Driver,graph.Alight.Length,capacity);
   }
   if(graph.Planning!=null && RuntimeWalkEditFenced(p)){
    lock(gate){
     if(!CanCommitWalk(p,false))return Retired;
     p.PlanningTopology=graph;p.StationRows=graph.Index;p.StationSameStop=graph.SameStop;
     p.StationForward=graph.FrozenForward;p.StationView=graph.Generation;
    }
   }
  }
  if(p.RuntimeRoadEdited && p.RuntimeRoadClassification==0)p.RuntimeRoadClassification=1;
  if(p.Pump!=null && !p.Pump.Finished){
   long left=unchecked(deadline-Stopwatch.GetTimestamp());if(left<=0)return Pending;
   long mark=StartStationPhase(trace,5);
   try{
    if(indexedRebuild)p.Driver.BeginTickUntil(deadline);
    else p.Driver.BeginTick((int)Math.Max(1,Math.Min((long)micros,left*1000000/Stopwatch.Frequency)));
    int admissions=p.LoadingOwner?Math.Max(requests,p.Queue.LoadingSubmissionCapacity):requests;
    bool prepareAnchors=p.LoadingOwner || p.WarmStarted!=0 && Stopwatch.GetTimestamp()<p.WarmUntil;
    p.Pump.Tick(admissions,Math.Max(24,admissions*2),waypoints,prepareAnchors);
    if(!p.Pump.Finished)return Pending;
   }finally{
    if(trace!=null){trace.Completed=p.Pump.Resolved;trace.NativeSubmitted=p.Driver.StationRoadSubmitted;
     trace.NativeCompleted=p.Driver.StationRoadCompleted;}
    FinishStationPhase(trace,5,mark);
   }
  }
  if(indexedRebuild && Stopwatch.GetTimestamp()>=deadline)return Pending;
  if(p.Index!=null && p.Index.NeedsPostings && !FinishStationPostings(p))return Pending;
  long publishStart=StartStationPhase(trace,6);
  try{return PublishStationDistances(p,trace);}
  finally{FinishStationPhase(trace,6,publishStart);}
 }
 static bool FinishStationPostings(Preparation p){
  if(p.StationPostings==null){
   p.StationPostings=p.Index.BeginPostings();p.StationPostingsQueueSince=Stopwatch.GetTimestamp();
  }
  var work=p.StationPostings;
  long waiting=Stopwatch.GetTimestamp()-p.StationPostingsQueueSince;
  if(!p.StationPostingsQueued && work.Result==0){
   p.StationPostingsQueued=TrySubmitRuntimeWork(p.Epoch,2,work.Run,work.Cancel);
   if(!p.StationPostingsQueued && waiting>=Stopwatch.Frequency/2)work.Cancel();
  }
  if(p.StationPostingsQueued && !work.Started && waiting>=2*Stopwatch.Frequency)work.Cancel();
  if(work.Result==0)return false;
  if(work.Result==1)p.Index.PublishPostings(work.Bytes);
  else{p.Index=null;CountWalkIncremental(12);}
  p.StationPostings=null;
  return true;
 }
 static int PublishStationDistances(Preparation p,StationRebuildTrace trace){
  WalkDistanceSnapshot snapshot;
  var ready=p.Topology.Generation.Prepare(p.State,p.Epoch,out snapshot);
  if(ready!=WalkPreparation.Ready){Interlocked.Exchange(ref p.Status,Failed);return Failed;}
  var directedPairs=!p.Offline && observeDirectedPairs?CaptureDirectedPairs(p.Topology,snapshot):null;
  lock(gate){
   if(!CanCommitWalk(p,false)){
    if(!p.Offline)CountWalkIncremental(11);
    return Retired;
   }
   p.SameStop=p.Topology.SameStop;p.Rows=p.Topology.Index;p.FrozenForward=p.Topology.FrozenForward;
   p.StationRows=p.Topology.Index;p.StationSameStop=p.Topology.SameStop;
   p.StationForward=p.Topology.FrozenForward;p.StationView=p.Topology.Generation;
   if(p.Topology.Planning!=null)p.PlanningTopology=p.Topology;
   p.Snapshot=snapshot;p.DirectedPairs=directedPairs;
   p.Driver=null;p.Pump=null;
   if(!p.Offline && p.Index!=null && p.Index.IsComplete){
    if(p.PreviousIndex!=null)p.RemovedKeys=p.PreviousIndex.Count-p.Index.Count+p.Index.NewKeys;
    publishedStationIndex=p.Index;
    p.Topology.ReleaseBuildScratch();publishedStationTopology=p.Topology;
    publishedStationTopologyRevision=p.TopologyRevision;publishedStationRoadEditRevision=p.RoadEditRevision;
    publishedStationTransportManager=p.State.m_transportManager;publishedStationPathManager=p.State.m_pathManager;
    p.PreviousIndex=null;p.DirtyStation=null;
   }
   p.Topology=null;
   if(p.WarmStarted!=0){
    Interlocked.Increment(ref WarmReady);Interlocked.Add(ref WarmElapsedTicks,Stopwatch.GetTimestamp()-p.WarmStarted);
   }
   if(!p.Offline){
    long stamp=Stopwatch.GetTimestamp();Interlocked.Exchange(ref SnapshotPublishStamp,stamp);
    if(trace!=null){Interlocked.Exchange(ref trace.Published,stamp);StartStationPhase(trace,7);}
   }
   Interlocked.Exchange(ref p.Status,Ready);
  }
  return Ready;
 }
 static void Retire(Preparation p){
  if(p==null)return;Interlocked.Exchange(ref p.Status,Retired);
  if(p.StationProofWork!=null)p.StationProofWork.Cancel();
  if(p.StationPostings!=null)p.StationPostings.Cancel();
  RetireRuntimeWalkRoads(p);
  if(Object.ReferenceEquals(p.Queue.ProofGraph,p.ProofGraph))p.Queue.ProofGraph=null;
  RetireAccessDistances(p);
  if(p.Pump!=null)p.Pump.Cancel();
  if(p.StationView!=null)p.StationView.Retire();
  else if(p.Topology!=null && p.Topology.Generation!=null)p.Topology.Generation.Retire();
 }
 public static object GameWalkHandle(GameState state){
  var p=current;return InspectStatus(p,state)==Ready?p:null;
 }
 public static int StationReadStatus(object handle,GameState state){
  var p=handle as Preparation;int status=InspectStatus(p,state);
  if(status==Pending && p!=null && p.StationView!=null &&
      (p.ReusedStationLayout || p.PlanningTopology!=null && RuntimeWalkEditFenced(p)))return Ready;
  return status;
 }
 public static object GameStationReadHandle(GameState state){
  var p=current;return StationReadStatus(p,state)==Ready?p:null;
 }
 public static long[] GetSelectiveStationDiagnostics(){
  lock(gate){
   var p=current;
   if(p==null)return new long[]{Epoch(),Pending,Pending,0,0,0,0,0,0,0,0};
   var view=p.StationView;var pump=p.Pump;
   return new long[]{Epoch(),InspectStatus(p,p.State),StationReadStatus(p,p.State),p.RuntimeRoadClassification,
    p.RuntimeRoadDemandOnly?1:0,p.RuntimeRoadFencePassed?1:0,p.RuntimeRoadFenceUnavailable?1:0,p.ReusedStationLayout?1:0,
    view==null?0:view.UnresolvedStationPairs,pump==null?0:pump.DeferredCount,p.BuildingRepairComplete?1:0};
  }
 }
 public static int RoadAccessReadStatus(object handle,GameState state){
  var p=handle as Preparation;int status=InspectStatus(p,state);
  if(status==Pending && p!=null && RuntimeWalkEditFenced(p) &&
     !p.Offline && !p.LoadingOwner && !WalkMutationPending())return Ready;
  return status;
 }
 public static object GameWalkRoadAccessHandle(GameState state){
  var p=current;return RoadAccessReadStatus(p,state)==Ready?p:null;
 }
 public static int StationReadRow(object handle,GameState state,S segment){
  var p=handle as Preparation;int row;
  if(segment==null || StationReadStatus(p,state)!=Ready || p.StationRows==null || !p.StationRows.TryGetValue(segment,out row))return -1;
  return row;
 }
 public static int TryReadStationDistance(object handle,GameState state,int row,int slot,bool reverse,out int pair,out uint doubled){
  pair=-1;doubled=0;
  var p=handle as Preparation;int status=StationReadStatus(p,state);if(status!=Ready)return status;
  var planning=p.PlanningTopology;
  long now=state.m_simulationTime.Ticks;
  int result=planning==null?p.StationView.ReadStationSlot(state,p.Epoch,row,slot,reverse,now,out pair,out doubled):
    p.StationView.ReadPlanningArc(state,p.Epoch,planning.Planning.Arc(row,slot,reverse),now,out pair,out doubled);
  status=StationReadStatus(p,state);
  if(status==Ready)return result;
  pair=-1;doubled=0;return status;
 }
 public static int TryReadStationPlatform(object handle,GameState state,IStopData stop,out int pair,out uint doubled){
  pair=-1;doubled=0;
  var p=handle as Preparation;int status=StationReadStatus(p,state);if(status!=Ready)return status;
  if(stop==null)return Failed;
  int id;if(!p.StationSameStop.TryGetValue(stop,out id)){
   status=StationReadStatus(p,state);return status==Ready?ConfirmedStationNoPath:status;
  }
  pair=id;int result=p.StationView.ReadStationPair(state,p.Epoch,id,state.m_simulationTime.Ticks,out doubled);
  status=StationReadStatus(p,state);if(status==Ready)return result;
  pair=-1;doubled=0;return status;
 }
 public static int TryReadStationTransfer(object handle,GameState state,TransportPathSegment from,TransportPathSegment to,out int pair,out uint doubled){
  pair=-1;doubled=0;
  var p=handle as Preparation;int status=StationReadStatus(p,state);if(status!=Ready)return status;
  if(from==null || to==null)return Failed;
  int row=StationReadRow(p,state,from);
  if(row<0){status=StationReadStatus(p,state);return status==Ready?Failed:status;}
  var links=p.PlanningTopology==null?p.StationForward[row]:p.PlanningTopology.Planning.Links(row,false);
  for(int slot=0;slot<links.Length;slot++)if(Object.ReferenceEquals(links[slot],to))
   return TryReadStationDistance(p,state,row,slot,false,out pair,out doubled);
  status=StationReadStatus(p,state);return status==Ready?ConfirmedStationNoPath:status;
 }
 public static int TryReadLocalTransfer(object handle,GameState state,TransportPathSegment from,TransportPathSegment to,
   out int pair,out uint doubled){
  pair=-1;doubled=0;
  var p=handle as Preparation;int status=StationReadStatus(p,state);
  if(status!=Ready)return status;
  if(p.PlanningTopology==null)return Failed;
  return TryReadStationTransfer(p,state,from,to,out pair,out doubled);
 }
 public static bool IsStationPairPending(object handle,GameState state,int pair){
  var p=handle as Preparation;
  return StationReadStatus(p,state)==Ready && p.StationView.IsStationPairPending(pair,state.m_simulationTime.Ticks) && StationReadStatus(p,state)==Ready;
 }
 public static bool PrioritizeStationPair(object handle,GameState state,int pair){
  var p=handle as Preparation;
  lock(gate){return StationReadStatus(p,state)==Ready && CanCommitWalk(p,false) && p.StationView.PrioritizeStationPair(pair);}
 }
 static bool RoadEditsIdle(){lock(gate){return roadEdits.Count==0 && !WalkMutationInProgress();}}
 static bool RuntimeWalkEditFenced(Preparation p){
  return (p.RuntimeRoadEdited || p.RuntimeSubjectEdited!=0) &&
    (!p.RuntimeRoadEdited || p.RuntimeRoadFencePassed && !p.RuntimeRoadFenceUnavailable) &&
    (!p.RuntimeTransportEdited || p.RuntimeTransportFencePassed);
 }
 static bool WaitForRuntimeTransportFence(Preparation p){
  if(!p.RuntimeTransportEdited || p.RuntimeTransportFencePassed)return false;
  var manager=p.State.m_pathManager;
  if(!LoadingLayersAlive(manager) || WarmNative.Gate==null){
   Interlocked.Exchange(ref p.Status,Failed);return true;
  }
  var marker=p.RuntimeTransportFence;
  if(marker!=null){
   if(!WalkQueueLease.FenceReady(marker))return true;
   lock(gate){if(CanCommitWalk(p,false)){p.RuntimeTransportFencePassed=true;return false;}}
   return true;
  }
  var transit=((Array)WarmNative.Layers.GetValue(manager)).GetValue(TransitWarmLayer);
  var nativeGate=WarmNative.Gate.GetValue(transit);
  if(nativeGate==null || !Monitor.TryEnter(nativeGate,0))return true;
  try{
   if(InspectStatus(p,p.State)==Pending && !WalkMutationPending()){
    marker=new PathManager.Action();
    manager.AddAction(TransitWarmLayer,marker);p.RuntimeTransportFence=marker;
   }
  }finally{Monitor.Exit(nativeGate);}
  return true;
 }
 static bool WaitForRuntimeRoadFence(Preparation p){
  if(!p.RuntimeRoadEdited || p.RuntimeRoadFencePassed)return false;
  var manager=p.State.m_pathManager;
  if(!LoadingLayersAlive(manager)){
   Interlocked.Exchange(ref p.Status,Failed);return true;
  }
  var marker=p.RuntimeRoadFence;
  if(marker!=null && WalkQueueLease.FenceReady(marker)){
   lock(gate){if(CanCommitWalk(p,false)){p.RuntimeRoadFencePassed=true;return false;}}
   return true;
  }
  if(Stopwatch.GetTimestamp()-p.RebuildTrace.Started>=2*Stopwatch.Frequency){
   p.RuntimeRoadFenceUnavailable=true;p.PreviousTopology=null;
  }
  if(marker==null){
   var native=manager.CIM2_WalkQueueGate();
   if(native!=null && Monitor.TryEnter(native,0)){
    try{
     if(InspectStatus(p,p.State)==Pending && !WalkMutationPending()){
      marker=new PathManager.Action();manager.AddAction(NativeWarmLayer,marker);p.RuntimeRoadFence=marker;
     }
    }finally{Monitor.Exit(native);}
   }
  }
  return true;
 }
 static Preparation OnlinePreparation(GameState state,WarmStart warm){
  var p=current;
  if(p==null || !Object.ReferenceEquals(p.State,state) || p.Epoch!=Epoch()){
   lock(gate){
    p=current;
    bool inheritedActive=p!=null && Object.ReferenceEquals(p.State,state) && p.RuntimeRoadEdited &&
      !p.RuntimeRoadDemandOnly && (p.Status!=Ready || BuildingAccessAEnabled() && !p.BuildingRepairComplete);
    // This checks managed ownership only. The loading and edit fences validate the native layers.
    bool local=CanPreparePublishedWalking() && !Object.ReferenceEquals(state.m_pathManager,null) && (WarmNative.Editor==null || !(bool)WarmNative.Editor.GetValue(null));
    int subjects=local && p!=null && Object.ReferenceEquals(p.State,state)?ChangedWalkSubjects(p):0;
    bool unpublishedStationRoadEdit=p!=null && Object.ReferenceEquals(p.State,state) && p.RuntimeRoadEdited &&
      p.Status!=Ready;
    if(p!=null)Retire(p);
    if(gameQueue==null || p==null || !Object.ReferenceEquals(p.State,state)){
     gameQueue=new WalkQueueLease(12,false);publishedStationIndex=null;
     ClearStationLayout();
    }
    int epoch=Epoch();
    long started=Stopwatch.GetTimestamp();
    bool sameLayout=publishedStationTopology!=null && (publishedStationTopology.Planning!=null)==local &&
      topologyRevision==publishedStationTopologyRevision &&
      Object.ReferenceEquals(state.m_transportManager,publishedStationTransportManager) &&
      Object.ReferenceEquals(state.m_pathManager,publishedStationPathManager) && !forceFullWalk;
    current=p=new Preparation{State=state,Epoch=epoch,Queue=gameQueue,Topology=new WalkTopologyPreparation(state,epoch,local),
       PreviousIndex=publishedStationIndex,
       TopologyRevision=topologyRevision,RoadEditRevision=roadEditRevision,
       RuntimeSubjectEdited=subjects,StationRevision=stationRevision,BuildingRevision=buildingRevision,
       LineRevision=lineRevision,UnknownSubjectRevision=unknownSubjectRevision,
       RuntimeRoadEdited=p!=null && Object.ReferenceEquals(p.State,state) && (p.RoadEditRevision!=roadEditRevision || inheritedActive),
       InheritedActiveRoadEdit=inheritedActive,InheritedUnpublishedStationRoadEdit=unpublishedStationRoadEdit,
       PreviousTopology=sameLayout && publishedStationRoadEditRevision!=roadEditRevision?publishedStationTopology:null,
       RebuildTrace=new StationRebuildTrace{Started=started,PhaseStarted=started},
       WarmStarted=warm==null?0:warm.Began,WarmUntil=warm==null?0:warm.Began+60*Stopwatch.Frequency};
   }
  }
  return p;
 }
 static void ClearStationLayout(){
  publishedStationTopology=null;publishedStationTransportManager=null;publishedStationPathManager=null;
 }
 static long WarmProgress(Preparation p){
  return (p.Topology==null?0L:p.Topology.Steps)+(p.Pump==null?0L:p.Pump.Progress)+p.Queue.SubmittedRoads+
      p.Queue.CompletedRoads+p.Queue.LoadingPreparationProgress+
      (p.ProofGraph==null?0:p.ProofGraph.Progress)+(p.ProofDelta==null?0:p.ProofDelta.Progress)+
      (p.DirtyStation==null?0:p.DirtyStation.Progress);
 }
 static void AdvanceWarm(Preparation p,int micros,bool priming){
  long started=Stopwatch.GetTimestamp();
  long deadline=started+Math.Max(1,micros*Stopwatch.Frequency/1000000);
  int submitted=p.Queue.SubmittedRoads,completed=p.Queue.CompletedRoads;
  bool waited=false;
  if(priming)Interlocked.Increment(ref loadSlices);
  for(int round=0;round<MaxWarmRounds;round++){
   long left=deadline-Stopwatch.GetTimestamp();if(left<=0)break;
   int completion=priming?p.Queue.LoadingCompletionVersion:0;
   long previous=WarmProgress(p);
   int status=Advance(p,512,12,4096,(int)Math.Max(1,left*1000000/Stopwatch.Frequency));
   if(status!=Pending)break;
   if(WarmProgress(p)!=previous)continue;
   // Only the single-player loading owner may yield to the private pool.
   // One missed wake costs at most one 1 ms wait per loading callback.
   if(!priming || !p.LoadingOwner || waited || round+1>=MaxWarmRounds ||
      !p.Queue.HasOutstandingLoadingSearch || !EligibleLoadingOwner(p.State) ||
      deadline-Stopwatch.GetTimestamp()<Stopwatch.Frequency/1000)break;
   waited=true;Interlocked.Increment(ref loadWaits);
   long waitBegin=Stopwatch.GetTimestamp();
   bool advanced=p.Queue.WaitLoadingCompletion(completion);
   Interlocked.Add(ref loadWaitTicks,Stopwatch.GetTimestamp()-waitBegin);
   if(!advanced)break;
   Interlocked.Increment(ref loadRefills);
  }
  Interlocked.Add(ref WarmRoadSubmitted,p.Queue.SubmittedRoads-submitted);
  Interlocked.Add(ref WarmRoadCompleted,p.Queue.CompletedRoads-completed);
  if(priming)Interlocked.Add(ref WarmPrimeTicks,Stopwatch.GetTimestamp()-started);
 }
 // The simulation owns physical anchor creation, including vanilla spatial queries.
 // GameState.SimulationStep reaches this point before its paused/running branch.
 public static void Frame(GameState state){
  if(Object.ReferenceEquals(state,null) || Object.ReferenceEquals(state.m_transportManager,null))return;
  RecordAccessSteps(state);
  if(!RoadEditsIdle())return;
  var loading=loadingStartup;
  if(loading!=null && Object.ReferenceEquals(loading.State,state) && state.m_gameStarted){
   FinishLoading(loading,PrestartUnavailable);loadingStartup=null;
  }
  WarmStart warm;if(AwaitWarmFences(state,false,out warm))return;
  var p=OnlinePreparation(state,warm);
  MaintainRuntimeWalkRoads(p);
  if(p.Status==Pending){
   if(WaitForRuntimeTransportFence(p) || WaitForRuntimeRoadFence(p))return;
   if(p.WarmStarted!=0 && !CanOptimizeWalkOnline()){InvalidateWalkRoads();p=OnlinePreparation(state,null);}
   bool buildingTurn=TakeBuildingOwnerTurn(!DisableActiveBuildingRebuild() && HasReadyLocalBuildingWork(p) || BuildingSubjectEditReady(p) && HasBuildingWalkRebuild(p) ||
    p.RuntimeRoadPreparationDone && p.RuntimeRoadClassification!=0 &&
    (HasBuildingWalkRebuild(p) || p.RuntimeRoadDemandOnly && BuildingAccessAEnabled()));
   bool live=(activeAccess.Count!=0 || pendingAccessCount!=0) && RoadAccessStatus(p)==Ready;
   if(!buildingTurn && !live && p.WarmStarted!=0 && Stopwatch.GetTimestamp()<p.WarmUntil){
    AdvanceWarm(p,EarlyFrameMicros,false);return;
   }
   long until=AccessDeadline();
   // Maintenance takes the first share. A sustained live queue cannot starve
   // unrequested destructive repairs, even when the game clock is paused.
   long repairUntil=live?until-Math.Max(1,Stopwatch.Frequency*375/1000000):until;
   if(buildingTurn)AdvanceBuildingWalkFromFrame(p,repairUntil);
   else{
    long left=repairUntil-Stopwatch.GetTimestamp();
    if(left>0)Advance(p,512,12,4096,(int)Math.Max(1,Math.Min(750,left*1000000/Stopwatch.Frequency)));
   }
   if(live){
    int spent=AccessFrame(p,until,true,AccessVisitsPerFrame);
    accessCredits=Math.Max(0,accessCredits-spent);
   }
  }
  else AccessFrame(p,TakeBuildingOwnerTurn(HasBuildingWalkRebuild(p) || IsBuildingAccessAProofPending(p)));
 }
 public static A TakeWake(GameState state,out bool valid){
  lock(gate){
   valid=false;var p=current;int status=InspectStatus(p,state);
   int stationStatus=status==Failed?Failed:StationReadStatus(p,state);
   bool takeStation=notifications.Count!=0 && (stationStatus==Ready || stationStatus==Failed);
   int accessStatus=p==null || !Object.ReferenceEquals(p.State,state)?Pending:RoadAccessStatus(p);
   bool takeAccess=accessWakeOrder.Count!=0 && (accessStatus==Ready || accessStatus==Failed);
   for(int attempt=0;attempt<3;attempt++){
    int wakeClass=nextWalkWakeClass;nextWalkWakeClass=(wakeClass+1)%3;
    if(wakeClass==0 && takeAccess)return TakeAccessWake(state,accessStatus,out valid);
    if(wakeClass==1){
     A pair=TakeStationPairWake(state,out valid);if(pair!=null)return pair;
    }
    if(wakeClass==2 && takeStation){
     A action=notifications.First.Value;GameState expected=awaiting[action];
     notifications.RemoveFirst();notificationNodes.Remove(action);awaiting.Remove(action);
     valid=stationStatus==Ready && Object.ReferenceEquals(state,expected);return action;
    }
   }
   return null;
  }
 }
 public static void LayerStopped(PathManager manager){
  var loading=loadingStartup;
  if(loading!=null && Object.ReferenceEquals(loading.Manager,manager)){
   FinishLoading(loading,PrestartUnavailable);loadingStartup=null;
  }
  lock(gate){
   var warm=queuedWarmStart;if(warm!=null && Object.ReferenceEquals(warm.Manager,manager))queuedWarmStart=null;
   var dead=new List<PathManager.Action>();
   foreach(var item in roadEdits)if(Object.ReferenceEquals(item.Value,manager))dead.Add(item.Key);
   foreach(var item in dead)roadEdits.Remove(item);
   pendingRoadChanges=roadEdits.Count;
   var p=current;if(p!=null && Object.ReferenceEquals(p.State.m_pathManager,manager))WorldEnded(p.State);
  }
 }
 public static void WorldEnded(GameState world){
  var loading=loadingStartup;
  if(loading!=null && Object.ReferenceEquals(loading.State,world)){
   FinishLoading(loading,PrestartUnavailable);loadingStartup=null;
  }
  lock(gate){
   var warm=queuedWarmStart;if(warm!=null && Object.ReferenceEquals(warm.State,world))queuedWarmStart=null;
   var p=current;if(p==null || !Object.ReferenceEquals(p.State,world))return;
   Retire(p);current=null;if(gameQueue!=null)gameQueue.AfterLayerStopped();gameQueue=null;
   publishedStationIndex=null;
   ClearStationLayout();
   ClearBuildingWalk(world);
   ClearSubjectPoses(world);
   awaiting.Clear();notificationNodes.Clear();notifications.Clear();ClearAccessWakes();ClearGameAccess();
  }
 }
 public static bool Hold(GameState state,A action,out object handle){
  lock(gate){
   var p=current;if(StationReadStatus(p,state)==Ready){handle=p;return false;}
   handle=null;
   if(!awaiting.ContainsKey(action)){awaiting.Add(action,state);notificationNodes.Add(action,notifications.AddLast(action));}
   return true;
  }
 }
 public static void DeferWake(GameState state,A action){
  // The action was already eligible. Try it again against the current fences.
  lock(gate){QueueAccessWake(state,action,true);}
 }
 public static void Forget(A action){
  lock(gate){
   LinkedListNode<A> node;
   if(notificationNodes.TryGetValue(action,out node)){notifications.Remove(node);notificationNodes.Remove(action);awaiting.Remove(action);}
   RemoveAccessWake(action);
  }
 }
 public static int Row(object handle,S node){
  var p=handle as Preparation;int row;return p==null || p.Snapshot==null || !p.Rows.TryGetValue(node,out row)?-1:row;
 }
 // Slots and direction agree with both selective and fully measured readers.
 public static S[] PlanningLinks(object handle,S node,bool reverse){
  var p=handle as Preparation;var graph=p==null?null:p.PlanningTopology;
  if(graph==null || node==null)return node==null?null:reverse?node.m_connectedFrom:node.m_connectedTo;
  int row;return graph.Index.TryGetValue(node,out row)?graph.Planning.Links(row,reverse):graph.Planning.Links(-1,reverse);
 }
 public static object PlanningLayoutKey(object handle){
  var p=handle as Preparation;return p==null || p.PlanningTopology==null?null:p.PlanningTopology.Planning;
 }
 static uint ReadPlanningSlot(object handle,int row,int slot,bool reverse){
  var p=handle as Preparation;if(row<0 || p==null || p.Snapshot==null)return uint.MaxValue;
  var graph=p.PlanningTopology;
  if(graph!=null)return graph.ReadPlanningLength(p.Snapshot,row,slot,reverse);
  return reverse?p.Snapshot.From(row,slot):p.Snapshot.To(row,slot);
 }
 public static uint From(object handle,int row,int slot){return ReadPlanningSlot(handle,row,slot,true);}
 public static uint To(object handle,int row,int slot){return ReadPlanningSlot(handle,row,slot,false);}
 public static int TryGetPlatformWalk(object handle,IStopData stop,GameState state,out long fixedLength){
  fixedLength=0;var p=handle as Preparation;int status=InspectStatus(p,state);
  if(status!=Ready || stop==null)return status==Ready?4:status;
  int pair;uint value=p.SameStop.TryGetValue(stop,out pair)?p.Snapshot.PairLength(pair):uint.MaxValue;
  status=InspectStatus(p,state);
  if(status!=Ready)return status;
  if(value==uint.MaxValue)return 4;
  fixedLength=value/2;return Ready;
 }
 public static int TryGetDirectedTransferWalk(object handle,TransportPathSegment from,TransportPathSegment to,out long fixedLength){
  fixedLength=0;var p=handle as Preparation;if(p==null)return Pending;if(from==null || to==null || from.m_line==null || to.m_line==null)return Failed;
  var world=from.m_line.m_gameState;
  int status=InspectStatus(p,world);if(status!=Ready)return status;
  int row=Row(p,from);
  var links=row<0?null:p.PlanningTopology==null?p.FrozenForward[row]:p.PlanningTopology.Planning.Links(row,false);
  uint value=uint.MaxValue;
  if(links!=null)for(int i=0;i<links.Length;i++)if(Object.ReferenceEquals(links[i],to)){
   value=To(p,row,i);break;
  }
  status=InspectStatus(p,world);
  if(status!=Ready)return status;
  if(value==uint.MaxValue)return 4;
  fixedLength=value/2;return Ready;
 }
}
