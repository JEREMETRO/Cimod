using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

public static partial class CIM2WalkTiming {
 static readonly string runtimeWalkWorkerOption=Environment.GetEnvironmentVariable("CIM2_WALK_RUNTIME_WORKERS");
 static readonly bool runtimeWalkWorkersRequested=String.IsNullOrEmpty(runtimeWalkWorkerOption) || runtimeWalkWorkerOption=="1";
 static RuntimeWalkRoadEpoch latestRuntimeWalkRoad;
 static readonly string numericNegativeProofOption=Environment.GetEnvironmentVariable("CIM2_WALK_NUMERIC_NEGATIVE_PROOF");
 static readonly bool verifyNumericNegativeProof=numericNegativeProofOption=="verify";
 static readonly bool numericNegativeProofRequested=numericNegativeProofOption=="1" || verifyNumericNegativeProof;
 static int numericNegativeProofDisabled;
 static long numericNegativeProofAccepted,numericNegativeProofUncovered,numericNegativeProofMismatch;
 static bool NumericNegativeProofEnabled{
  get{return numericNegativeProofRequested && Interlocked.CompareExchange(ref numericNegativeProofDisabled,0,0)==0;}
 }
 public static long[] GetNumericNegativeProofDiagnostics(){
  return new long[]{numericNegativeProofRequested?1:0,verifyNumericNegativeProof?1:0,NumericNegativeProofEnabled?1:0,
   Interlocked.Read(ref numericNegativeProofAccepted),Interlocked.Read(ref numericNegativeProofUncovered),
   Interlocked.Read(ref numericNegativeProofMismatch)};
 }
 internal static bool NumericNegativeProofMatches(WalkRoadProof numeric,WalkRoadProof original){
  return numeric!=null && original!=null && Object.ReferenceEquals(numeric.Graph,original.Graph) &&
   numeric.Unreachable && original.Unreachable && numeric.FixedLength==original.FixedLength &&
   numeric.Footprint.Matches(original.Footprint);
 }

 internal enum RuntimeRoadAdmissionResult { Unsupported, Accepted, LockBusy, QueueFull }
 internal struct RuntimeRoadAdmission {
  const int MaxAttempts=3;
  internal static readonly long RetryDelay=Math.Max(1,Stopwatch.Frequency/500);
  internal static readonly long RetryWindow=Math.Max(1,Stopwatch.Frequency/20);
  long expires,next;
  int failures;
  public bool Retrying{get{return failures!=0;}}
  public bool Expired(long now){return failures>=MaxAttempts || failures!=0 && now>=expires;}
  public bool Waiting(long now){return failures!=0 && now<next;}
  public bool RetryAfterPressure(long now){
   if(failures++==0)expires=now+RetryWindow;
   next=now+RetryDelay;
   return !Expired(now);
  }
 }

 // Populated on the owner during the shared live-graph capture; no game object references.
 internal sealed class RuntimeRoadNumericSnapshot {
  readonly List<LoadingRoadNode> nodes=new List<LoadingRoadNode>();
  readonly List<int> incoming=new List<int>();
  public int NodeCount{get{return nodes.Count;}}
  public int EdgeCount{get{return incoming.Count;}}
  public void AddNode(uint mask,uint length,uint quality,uint cost,int incomingCount){
   nodes.Add(new LoadingRoadNode(mask,length,quality,cost,incoming.Count,incomingCount));
  }
  public void AddIncoming(int ordinal){incoming.Add(ordinal);}
  public LoadingRoadNode[] CopyNodes(){return nodes.ToArray();}
  public int[] CopyIncoming(){return incoming.ToArray();}
 }

 sealed class RuntimeRoadFlattening {
  readonly RuntimeRoadNumericSnapshot source;
  public LoadingRoadNode[] Nodes;
  public int[] Incoming;
  int state;
  public int State{get{return Interlocked.CompareExchange(ref state,0,0);}}
  public RuntimeRoadFlattening(RuntimeRoadNumericSnapshot source){this.source=source;}
  public void Run(){
   if(State!=0)return;
   Nodes=source.CopyNodes();Incoming=source.CopyIncoming();
   Interlocked.CompareExchange(ref state,1,0);
  }
  public void Cancel(){Interlocked.Exchange(ref state,-1);}
 }

 // The owner holds world and segment references. Each worker receives only immutable
 // numeric node/edge arrays, a request of scalar inputs and its own native scratch.
 internal sealed class RuntimeWalkRoadEpoch {
  const long MaxBytes=96L*1024*1024;
  const int MaxWorkers=4;
  readonly int epoch;
  WalkProofGraph source;
  LoadingRoadNode[] nodes;
  int[] incoming;
  RuntimeRoadFlattening flatten;
  LoadingRoadNode[] packedNodes;
  int[] packedIncoming;
  int packNode,packEdge;
  bool flattenQueued;
  long flattenStarted;
  LoadingRoadPool executor;
  LoadingRoadPool.Progress progress;
  bool unavailable;
  long lastDispatch;
  long offered,submitted,pressure,unsupported,replayed,retired,bytes,buildTicks;
  long stationSubmitted,buildingSubmitted,prioritySubmitted;
  long lockBusy,queueFull,retryOffers,retryAccepted,pressureFallback;
  readonly long began=Stopwatch.GetTimestamp();

  public RuntimeWalkRoadEpoch(int epoch){this.epoch=epoch;}
  public bool Current(){
   return epoch==Epoch() && Interlocked.Read(ref retired)==0 &&
    !WalkMutationInProgress() && CanOptimizeWalkOnline();
  }

  public bool Prepare(WalkProofGraph graph,int units,long deadline){
   if(unavailable || executor!=null)return true;
   if(nodes!=null){TryStart();return true;}
   if(!Current() || graph==null || graph.Failed){unavailable=true;return true;}
   if(!graph.Ready)return false;
   if(packedNodes!=null)return PackCapturedRoads(units,deadline);
   if(source==null){
    source=graph;
    var numeric=graph.TakePrivateNumericSnapshot();
    if(numeric==null){
     // The first local building edit can reuse a sealed startup graph whose
     // capture did not request native-worker numeric arrays. Export those
     // already captured facts within the same owner budget.
     int count=graph.PrivateRoadNodeCount,edgeCount=graph.PrivateRoadEdgeCount;
     long minimum=1024L*1024+128L*count+(4L+IntPtr.Size)*edgeCount;
     if(count==0 || minimum>MaxBytes){unavailable=true;return true;}
     packedNodes=new LoadingRoadNode[count];packedIncoming=new int[edgeCount];
     return PackCapturedRoads(units,deadline);
    }
    if(numeric.NodeCount==0){unavailable=true;return true;}
    long perWorker=1024L*1024+104L*numeric.NodeCount+(long)IntPtr.Size*numeric.EdgeCount;
    long flattenBytes=48L*numeric.NodeCount+8L*numeric.EdgeCount;
    if(perWorker+flattenBytes>MaxBytes){unavailable=true;return true;}
    flatten=new RuntimeRoadFlattening(numeric);
    flattenStarted=Stopwatch.GetTimestamp();
   }
   if(!Current()){Retire();return true;}
   if(Stopwatch.GetTimestamp()-flattenStarted>2L*Stopwatch.Frequency){
    flatten.Cancel();flatten=null;unavailable=true;return true;
   }
   if(!flattenQueued){
    if(!TrySubmitRuntimeWork(epoch,2,flatten.Run,flatten.Cancel))return false;
    flattenQueued=true;return false;
   }
   if(flatten.State==0)return false;
   if(flatten.State<0){unavailable=true;flatten=null;return true;}
   nodes=flatten.Nodes;incoming=flatten.Incoming;flatten=null;
   TryStart();
   return true;
  }

  bool PackCapturedRoads(int units,long deadline){
   while(units-->0 && packNode<packedNodes.Length && Stopwatch.GetTimestamp()<deadline){
    if(!source.CopyPrivateRoadNode(packNode,packedNodes,packedIncoming,ref packEdge)){
     unavailable=true;packedNodes=null;packedIncoming=null;return true;
    }
    packNode++;
   }
   if(packNode!=packedNodes.Length)return false;
   if(packEdge!=packedIncoming.Length){unavailable=true;packedNodes=null;packedIncoming=null;return true;}
   nodes=packedNodes;incoming=packedIncoming;packedNodes=null;packedIncoming=null;
   TryStart();return true;
  }
  bool TryStart(){
   if(executor!=null && !executor.Stopped)return true;
   if(nodes==null || incoming==null || !Current())return false;
   if(executor!=null && !executor.RuntimeReservationReleased)return false;
   long each=1024L*1024+104L*nodes.Length+(long)IntPtr.Size*incoming.Length+
    (NumericNegativeProofEnabled?RuntimeNegativeSearchScratch.Bytes(nodes.Length):0);
   long common=24L*nodes.Length+4L*incoming.Length+
    (NumericNegativeProofEnabled?LoadingRoadPool.MaxNegativeSearchBytes:0);
   int desired=(int)Math.Min(MaxWorkers,Math.Max(0,(MaxBytes-common)/each));
   int reserved=TryReserveWalkRuntimeWorkers(desired);
   if(reserved<=0)return false;
   bool handed=false;
   try{
    bytes=common+each*reserved;
    var nextProgress=new LoadingRoadPool.Progress(Environment.ProcessorCount,reserved);
    var nextExecutor=new LoadingRoadPool(nodes,incoming,nextProgress);
    nextExecutor.EnableRuntimeRole(reserved);handed=true;
    executor=nextExecutor;progress=nextProgress;
    buildTicks=Stopwatch.GetTimestamp()-began;
    lastDispatch=Stopwatch.GetTimestamp();
    if(executor.Start())return true;
    unavailable=true;return false;
   }catch(Exception){
    if(!handed)ReleaseWalkRuntimeWorkers(reserved);
    else executor.CancelRuntime();
    unavailable=true;return false;
   }
  }

  public int Capacity{get{return executor==null || executor.Stopped?0:progress.Configured*2;}}

  public RuntimeRoadAdmissionResult TryDispatch(NativeLayerWalkDriver.End from,NativeLayerWalkDriver.End to,ulong seed,
    bool proof,bool station,bool priority,bool retry,ref LoadingRoadWork work){
   offered++;if(retry)retryOffers++;
   if(!Current() || unavailable || !TryStart()){unsupported++;return RuntimeRoadAdmissionResult.Unsupported;}
   var pool=executor;var graph=source;
   if(pool==null || graph==null){unsupported++;return RuntimeRoadAdmissionResult.Unsupported;}
   if(work==null){
    int a=graph.PrivateRoadOrdinal(from.A),b=graph.PrivateRoadOrdinal(from.B);
    int c=graph.PrivateRoadOrdinal(to.A),d=graph.PrivateRoadOrdinal(to.B);
    if(a< -1 || b< -1 || c< -1 || d< -1 || a<0 && b<0 || c<0 && d<0){
     unsupported++;return RuntimeRoadAdmissionResult.Unsupported;
    }
    work=new LoadingRoadWork{FromA=a,FromB=b,ToA=c,ToB=d,FromOffsetA=from.OffsetA,
     FromOffsetB=from.OffsetB,ToOffsetA=to.OffsetA,ToOffsetB=to.OffsetB,Seed=seed,Observe=proof};
   }
   var result=pool.TrySubmitRuntime(work,priority);
   switch(result){
    case RuntimeRoadAdmissionResult.LockBusy:pressure++;lockBusy++;return result;
    case RuntimeRoadAdmissionResult.QueueFull:pressure++;queueFull++;return result;
    case RuntimeRoadAdmissionResult.Unsupported:unsupported++;return result;
   }
   submitted++;lastDispatch=Stopwatch.GetTimestamp();
   if(retry)retryAccepted++;
   if(station)stationSubmitted++;else buildingSubmitted++;
   if(priority)prioritySubmitted++;
   return result;
  }
  public bool CanRetryAdmission(){
   var pool=executor;
   return !unavailable && pool!=null && !pool.Stopped && Current();
  }
  public void RecordPressureFallback(){pressureFallback++;}
  public long[] AdmissionDiagnostics(){
   return new long[]{epoch,lockBusy,queueFull,retryOffers,retryAccepted,pressureFallback};
  }

  public int Observe(LoadingRoadWork work){
   var pool=executor;
   if(!Current() || pool==null){replayed++;return -1;}
   int result=pool.ObserveRuntime(work);
   if(result<0)replayed++;
   return result;
  }
  public void Promote(LoadingRoadWork work){
   if(work!=null && executor!=null && Current())executor.PromoteRuntime(work);
  }

  public RoadPathSegment Original(int id){
   var graph=source;return graph==null?null:graph.PrivateRoadOriginal(id);
  }
  public void DiscardNegativeSearch(LoadingRoadWork work){
   var pool=work==null?null:work.RuntimeLease as LoadingRoadPool;
   if(pool!=null)pool.TakeNegativeSearch(work);
  }
  public WalkRoadProof TakeNegativeProof(LoadingRoadWork work,WalkProofGraph graph,
    NativeLayerWalkDriver.End from,NativeLayerWalkDriver.End to,ulong seed,uint length){
   var pool=work==null?null:work.RuntimeLease as LoadingRoadPool;
   if(pool==null)return null;
   var search=pool.TakeNegativeSearch(work);
   if(search==null || !Current() || !Object.ReferenceEquals(pool,executor) ||
      !Object.ReferenceEquals(graph,source) || !graph.Ready || graph.EpochAtCapture!=epoch ||
      work.Result!=2 || !work.Observe || work.Seed!=seed ||
      work.FromA!=graph.PrivateRoadOrdinal(from.A) || work.FromB!=graph.PrivateRoadOrdinal(from.B) ||
      work.ToA!=graph.PrivateRoadOrdinal(to.A) || work.ToB!=graph.PrivateRoadOrdinal(to.B) ||
      work.FromOffsetA!=from.OffsetA || work.FromOffsetB!=from.OffsetB ||
      work.ToOffsetA!=to.OffsetA || work.ToOffsetB!=to.OffsetB)return null;
   return new WalkRoadProof(graph,from,to,seed,search,emptyNegativeGeometry,length,true);
  }
  static readonly int[] emptyNegativeGeometry=new int[0];

  public PathManager.Segment[] Expanded(LoadingRoadWork work){
   if(work.Expanded==null)return null;
   var result=new PathManager.Segment[work.Expanded.Length];
   for(int i=0;i<result.Length;i++)result[i]=Original(work.Expanded[i]);
   return result;
  }
  public void Maintain(){
   if(executor!=null && !executor.Stopped && executor.RuntimePending==0 &&
      Interlocked.CompareExchange(ref progress.Active,0,0)==0 &&
      Stopwatch.GetTimestamp()-lastDispatch>15L*Stopwatch.Frequency)
    executor.CancelRuntime();
  }
  public void Retire(){
   Interlocked.Exchange(ref retired,1);nodes=null;incoming=null;source=null;
   packedNodes=null;packedIncoming=null;
   if(flatten!=null){flatten.Cancel();flatten=null;}
   if(executor!=null)executor.CancelRuntime();
  }
  public long[][] Diagnostics(){
   var pool=executor;
   var workerRows=progress==null?new[]{new long[8]}:progress.Snapshot();
   var result=new long[workerRows.Length+1][];
   result[0]=new long[]{epoch,offered,submitted,pressure,unsupported,replayed,retired,bytes,buildTicks,
     stationSubmitted,buildingSubmitted,prioritySubmitted,pool==null?0:pool.RuntimePending};
   for(int i=0;i<workerRows.Length;i++){
    if(i==0 || pool==null)result[i+1]=workerRows[i];
    else{
     var row=new long[workerRows[i].Length+1];
     Array.Copy(workerRows[i],row,workerRows[i].Length);
     row[row.Length-1]=pool.RuntimeCpu(i-1);result[i+1]=row;
    }
   }
   return result;
  }
 }

 static bool PrepareRuntimeWalkRoads(Preparation p,int units,long deadline,bool localBuildings=false){
  if(!runtimeWalkWorkersRequested || p.Offline || p.LoadingOwner ||
    !(localBuildings || p.RuntimeRoadEdited || p.RuntimeSubjectEdited!=0) ||
    !LoadingRoadContract.Available || !CanOptimizeWalkOnline())return true;
  if(localBuildings){
   lock(gate){if(!CanCommitWalk(p,false) || PlanningLayoutKey(p)==null)return false;}
  }else if(!RuntimeWalkEditFenced(p))return false;
  if(p.RuntimeRoad==null){p.RuntimeRoad=new RuntimeWalkRoadEpoch(p.Epoch);latestRuntimeWalkRoad=p.RuntimeRoad;}
  if(p.ProofGraph==null)p.ProofGraph=new WalkProofGraph(p.State,p.Epoch,true);
  if(!p.ProofGraph.Ready && !p.ProofGraph.Advance(units,deadline))return false;
  return p.RuntimeRoad.Prepare(p.ProofGraph,units,deadline);
 }
 static void MaintainRuntimeWalkRoads(Preparation p){
  if(p.RuntimeRoad!=null)p.RuntimeRoad.Maintain();
 }
 static void RetireRuntimeWalkRoads(Preparation p){
  var runtime=p.RuntimeRoad;if(runtime!=null)runtime.Retire();
 }
 // Epoch, lock busy, queue full, retry offers, retry acceptances, bounded fallbacks.
 public static long[] GetRuntimeWalkRoadAdmissionDiagnostics(){
  var runtime=latestRuntimeWalkRoad;return runtime==null?new long[6]:runtime.AdmissionDiagnostics();
 }
 public static long[][] GetRuntimeWalkRoadDiagnostics(){
  var runtime=latestRuntimeWalkRoad;return runtime==null?new[]{new long[13]}:runtime.Diagnostics();
 }

 // One numeric scratch per private executor. Null is the legacy-proof fallback.
 internal sealed class RuntimeNegativeSearchScratch {
  const int MaxSearch=WalkRoadObserver.MaxExpanded;
  readonly bool[] marked;
  readonly int[] touched=new int[MaxSearch];
  int count;
  public RuntimeNegativeSearchScratch(int nodes){marked=new bool[nodes];}
  public static long Bytes(int nodes){return nodes+8L*MaxSearch+128;}
  bool Add(int id){
   if(id<0 || id>=marked.Length)return id==-1;
   if(marked[id])return true;
   if(count==touched.Length)return false;
   marked[id]=true;touched[count++]=id;return true;
  }
  public int[] Pack(LoadingRoadWork work,LoadingRoadNode[] nodes,int[] incoming){
   var expanded=work.Expanded;
   if(expanded==null || expanded.Length==0 || expanded.Length>MaxSearch || nodes.Length!=marked.Length)return null;
   try{
    if(!Add(work.FromA) || !Add(work.FromB) || !Add(work.ToA) || !Add(work.ToB))return null;
    foreach(int id in expanded){
     if(id<0 || !Add(id))return null;
     var node=nodes[id];
     if(node.First<0 || node.Count<0 || node.First>incoming.Length || node.Count>incoming.Length-node.First)return null;
     for(int j=0;j<node.Count;j++)if(!Add(incoming[node.First+j]))return null;
    }
    var result=new int[count];
    Array.Copy(touched,result,count);Array.Sort((Array)result);return result;
   }finally{
    for(int i=0;i<count;i++)marked[touched[i]]=false;
    count=0;
   }
  }
 }

 sealed partial class LoadingRoadPool {
  internal const int MaxNegativeSearchBytes=2*1024*1024;
  static readonly int[] closedNegativeSearch=new int[0];
  int negativeSearchBytes;
  void PublishNegativeSearch(LoadingRoadWork work,int[] search){
   if(search==null || stopped)return;
   int bytes=32+4*search.Length;
   if(Interlocked.Add(ref negativeSearchBytes,bytes)>MaxNegativeSearchBytes){
    Interlocked.Add(ref negativeSearchBytes,-bytes);return;
   }
   if(Interlocked.CompareExchange(ref work.NegativeSearch,search,null)!=null)
    Interlocked.Add(ref negativeSearchBytes,-bytes);
  }
  internal int[] TakeNegativeSearch(LoadingRoadWork work){
   var search=Interlocked.Exchange(ref work.NegativeSearch,closedNegativeSearch) as int[];
   if(search==null || Object.ReferenceEquals(search,closedNegativeSearch))return null;
   Interlocked.Add(ref negativeSearchBytes,-(32+4*search.Length));return search;
  }
  // Runtime-only priority queue. The loading path continues to use its original
  // scheduling and all-core capacity. The simulation owner never waits on workers.
  readonly Queue<LoadingRoadWork> runtimePriority=new Queue<LoadingRoadWork>();
  readonly long[] runtimeCpuTicks=new long[MaxRuntimeRoadWorkers];
  readonly long[] runtimeCpuBase=new long[MaxRuntimeRoadWorkers];
  const int MaxRuntimeRoadWorkers=4;
  bool runtimeRole;
  int runtimeReserved,runtimePending,runtimePriorityBurst;
  public bool RuntimeReservationReleased{get{return Interlocked.CompareExchange(ref runtimeReserved,0,0)==0;}}
  public int RuntimePending{get{return Interlocked.CompareExchange(ref runtimePending,0,0);}}
  public void EnableRuntimeRole(int reserved){runtimeRole=true;runtimeReserved=reserved;}

  public void CancelRuntime(){
   stopped=true;
   if(!Monitor.TryEnter(gate,0))return;
   try{
    while(pending.Count!=0)pending.Dequeue().Result=-1;
    while(runtimePriority.Count!=0)runtimePriority.Dequeue().Result=-1;
    Interlocked.Exchange(ref runtimePending,0);
    Monitor.PulseAll(gate);
   }finally{Monitor.Exit(gate);}
  }

  public RuntimeRoadAdmissionResult TrySubmitRuntime(LoadingRoadWork work,bool priority){
   if(stopped || work==null || work.RuntimeLease!=null)return RuntimeRoadAdmissionResult.Unsupported;
   if(!Monitor.TryEnter(gate,0))return RuntimeRoadAdmissionResult.LockBusy;
   try{
    if(stopped || work.RuntimeLease!=null)return RuntimeRoadAdmissionResult.Unsupported;
    if(runtimePending>=progress.Configured*2)return RuntimeRoadAdmissionResult.QueueFull;
    work.RuntimeLease=this;
    (priority?runtimePriority:pending).Enqueue(work);
    Interlocked.Increment(ref runtimePending);
    Monitor.Pulse(gate);return RuntimeRoadAdmissionResult.Accepted;
   }finally{Monitor.Exit(gate);}
  }

  public int ObserveRuntime(LoadingRoadWork work){
   if(stopped || work==null || !Object.ReferenceEquals(work.RuntimeLease,this))return -1;
   return work.Result;
  }

  public void PromoteRuntime(LoadingRoadWork target){
   if(stopped || !Object.ReferenceEquals(target.RuntimeLease,this) || !Monitor.TryEnter(gate,0))return;
   try{
    int scan=pending.Count;
    while(scan-->0){
     var item=pending.Dequeue();
     if(Object.ReferenceEquals(item,target))runtimePriority.Enqueue(item);
     else pending.Enqueue(item);
    }
    Monitor.Pulse(gate);
   }finally{Monitor.Exit(gate);}
  }

  LoadingRoadWork TakeRuntime(){
   lock(gate){
    while(!stopped && pending.Count==0 && runtimePriority.Count==0)Monitor.Wait(gate,50);
    if(stopped){
     while(pending.Count!=0)pending.Dequeue().Result=-1;
     while(runtimePriority.Count!=0)runtimePriority.Dequeue().Result=-1;
     Interlocked.Exchange(ref runtimePending,0);
     return null;
    }
    Interlocked.Decrement(ref runtimePending);
    if(runtimePriority.Count!=0 && (pending.Count==0 || runtimePriorityBurst<3)){
     if(runtimePriorityBurst<3)runtimePriorityBurst++;
     return runtimePriority.Dequeue();
    }
    runtimePriorityBurst=0;return pending.Dequeue();
   }
  }

  void ReleaseRuntimeWorker(){
   if(runtimeRole && Interlocked.Decrement(ref runtimeReserved)==0){
    nodes=null;incoming=null;
    ReleaseWalkRuntimeWorkers(progress.Configured);
   }
  }

  void RunOwned(int ordinal){
   if(runtimeRole)runtimeCpuBase[ordinal]=RuntimeThreadCpu.Read();
   try{Run(ordinal);}
   finally{
    if(runtimeRole){
     ReportRuntimeCpu(ordinal);
     ReleaseRuntimeWorker();
    }
   }
  }
  void ReportRuntimeCpu(int index){
   long from=runtimeCpuBase[index],to=RuntimeThreadCpu.Read();
   Interlocked.Exchange(ref runtimeCpuTicks[index],from>=0 && to>=from?to-from:-1);
  }
  public long RuntimeCpu(int index){return Interlocked.Read(ref runtimeCpuTicks[index]);}
 }

 static class RuntimeThreadCpu {
  [DllImport("kernel32.dll")] static extern IntPtr GetCurrentThread();
  [DllImport("kernel32.dll")] static extern bool GetThreadTimes(IntPtr handle,out long creation,out long exit,out long kernel,out long user);
  public static long Read(){
   try{
    long creation,exit,kernel,user;
    return GetThreadTimes(GetCurrentThread(),out creation,out exit,out kernel,out user)?kernel+user:-1;
   }catch(Exception){return -1;}
  }
 }
}
