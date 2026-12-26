using System;
using System.Collections;
using System.Threading;
using S=PathManager.Segment;

public static partial class CIM2ArrivalMargin {
 sealed class TopologyIndex {
  S[] Keys=new S[512];int[] Values=new int[512];int Count;
  int Slot(S node){uint hash=unchecked((uint)node.GetHashCode());unchecked{hash^=hash>>16;hash*=0x7feb352dU;hash^=hash>>15;hash*=0x846ca68bU;hash^=hash>>16;}int mask=Keys.Length-1,slot=(int)(hash&(uint)mask);while(Keys[slot]!=null && !Object.ReferenceEquals(Keys[slot],node))slot=(slot+1)&mask;return slot;}
  public int this[S node]{
   get{int slot=Slot(node);return Keys[slot]==null?-1:Values[slot];}
   set{
    int slot=Slot(node);if(Keys[slot]!=null){Values[slot]=value;return;}
    if(Count*2>=Keys.Length){var oldKeys=Keys;var oldValues=Values;Keys=new S[oldKeys.Length*2];Values=new int[Keys.Length];
     for(int i=0;i<oldKeys.Length;i++)if(oldKeys[i]!=null){int target=Slot(oldKeys[i]);Keys[target]=oldKeys[i];Values[target]=oldValues[i];}slot=Slot(node);}
    Keys[slot]=node;Values[slot]=value;Count++;
   }
  }
  public bool ContainsKey(S node){return this[node]>=0;}
 }
 sealed class TransitTopology {
  public GameState State;public LineData First;public object WalkLayout;
  public TopologyIndex Indices=new TopologyIndex();public TransportPathSegment[] Nodes;public int[][] Incoming,Positions;
  public int Index(S node){return Indices[node];}
 }
 sealed class TopologyGeneration {public volatile TransitTopology Value;public volatile TopologyBuild Pending;public int Building;}
 static volatile TopologyGeneration TopologyCache=new TopologyGeneration();
 static TransitTopology CachedTopology {get{return TopologyCache.Value;}}
 public static void ChangedTopology(){TopologyCache=new TopologyGeneration();}
 sealed class TopologyBuild {
  public TopologyGeneration Generation;public TransitTopology Graph;public LineData Line;public LineData.Stop[] Stops;
  public ArrayList Nodes=new ArrayList(),Incoming=new ArrayList(),Positions=new ArrayList(),RowIds=new ArrayList(),RowSlots=new ArrayList();
  public Hashtable Lines=new Hashtable();public int Slot=-1,Node,Edge,Inputs,Edges;public S[] From;public bool Seeding=true,InRow,Done,Disabled;
 }
 static bool AddTopologyNode(TopologyBuild build,TransportPathSegment node){
  if(node==null || build.Graph.Indices.ContainsKey(node))return true;
  if(build.Nodes.Count>=65536)return false;build.Graph.Indices[node]=build.Nodes.Count;build.Nodes.Add(node);return true;
 }
 // Positions address slots in a particular ordered walking graph. A road
 // edit can change this order even when the line list itself is unchanged.
 static bool SameWalkLayout(TimedSearchWork work,TransitTopology topology){
  return Object.ReferenceEquals(topology.WalkLayout,CIM2WalkTiming.PlanningLayoutKey(work.WalkHandle));
 }
 static TransitTopology CoveredTopology(TimedSearchWork work,TransitTopology topology){
  var manager=work.State.m_transportManager;
  if(topology==null || topology.Nodes==null || !SameWalkLayout(work,topology) || topology.State!=work.State || manager==null || topology.First!=manager.m_firstLine)return null;
  foreach(S node in work.Origins.Keys)if(topology.Index(node)<0)return null;
  foreach(S node in work.Ends.Keys)if(topology.Index(node)<0)return null;return topology;
 }
 static TransitTopology GetTopology(TimedSearchWork work){
  if(work.ParallelTopology!=null)return CoveredTopology(work,work.ParallelTopology);
  var manager=work.State.m_transportManager;if(manager==null)return null;
  var generation=TopologyCache;var topology=generation.Value;
  if(topology!=null && topology.State==work.State && topology.First==manager.m_firstLine && SameWalkLayout(work,topology))return CoveredTopology(work,topology);
  // Only one worker constructs a generation. Other requests immediately use
  // the original reverse search; no simulation-thread lock or wait is added.
  if(Interlocked.CompareExchange(ref generation.Building,1,0)==0){
   if(!Object.ReferenceEquals(generation,TopologyCache)){Interlocked.Exchange(ref generation.Building,0);return null;}
   topology=generation.Value;
   if(topology!=null && topology.State==work.State && topology.First==manager.m_firstLine && SameWalkLayout(work,topology)){Interlocked.Exchange(ref generation.Building,0);return CoveredTopology(work,topology);}
   try{var build=generation.Pending;generation.Pending=null;
    if(build==null || build.Graph.State!=work.State || build.Graph.First!=manager.m_firstLine || !SameWalkLayout(work,build.Graph)){build=new TopologyBuild();build.Generation=generation;build.Graph=new TransitTopology();build.Graph.State=work.State;build.Graph.WalkLayout=CIM2WalkTiming.PlanningLayoutKey(work.WalkHandle);build.Graph.First=manager.m_firstLine;build.Line=manager.m_firstLine;}work.TopologyBuild=build;}
   catch{Interlocked.Exchange(ref generation.Building,0);throw;}
  }
  return null;
 }
 static void ReleaseTopologyBuild(TimedSearchWork work){
  var build=work.TopologyBuild;work.TopologyBuild=null;if(build==null)return;
  if(!build.Done && Object.ReferenceEquals(build.Generation,TopologyCache) && work.State!=null && work.State.m_transportManager!=null && build.Graph.First==work.State.m_transportManager.m_firstLine)build.Generation.Pending=build;
  Interlocked.Exchange(ref build.Generation.Building,0);
 }
 static int StepTopologyBuild(TimedSearchWork work,int budget){
  var build=work.TopologyBuild;int used=0;
  while(!build.Done && used<budget){
   if(!Object.ReferenceEquals(build.Generation,TopologyCache) || work.State.m_transportManager==null || build.Graph.First!=work.State.m_transportManager.m_firstLine){build.Disabled=build.Done=true;break;}
   if(CheckCancelled(work.Action)){work.Cancelled=work.Finished=work.PotentialFinished=true;break;}
   if(build.Seeding){
    if(build.Line==null){build.Seeding=false;continue;}
    if(build.Slot<0){
     used++;if(++build.Inputs>131072 || build.Lines.Count>=65536){build.Disabled=build.Done=true;break;}
     if(build.Lines.ContainsKey(build.Line)){build.Line=null;continue;}build.Lines[build.Line]=true;build.Stops=build.Line.m_stops;build.Slot=0;continue;
    }
    if(build.Stops==null || build.Slot>=build.Stops.Length){build.Line=build.Line.m_nextLine;build.Slot=-1;continue;}
    used++;if(++build.Inputs>131072){build.Disabled=build.Done=true;break;}
    var stop=build.Stops[build.Slot++];if(stop!=null && !AddTopologyNode(build,stop.m_segment)){build.Disabled=build.Done=true;}continue;
   }
   if(build.Node>=build.Nodes.Count){build.Done=true;break;}
   if(!build.InRow){
    used++;build.From=CIM2WalkTiming.PlanningLinks(work.WalkHandle,(TransportPathSegment)build.Nodes[build.Node],true);build.Edge=0;build.RowIds.Clear();build.RowSlots.Clear();build.InRow=true;continue;
   }
   if(build.From==null || build.Edge>=build.From.Length){
    build.Incoming.Add((int[])build.RowIds.ToArray(typeof(int)));build.Positions.Add((int[])build.RowSlots.ToArray(typeof(int)));build.Node++;build.InRow=false;build.From=null;continue;
   }
   used++;if(++build.Edges>1048576){build.Disabled=build.Done=true;break;}
   int position=build.Edge++;var from=build.From[position] as TransportPathSegment;if(from==null)continue;
   if(!AddTopologyNode(build,from)){build.Disabled=build.Done=true;break;}
   build.RowIds.Add(build.Graph.Indices[from]);build.RowSlots.Add(position);
  }
  work.PotentialBuildPops+=used;
  if(build.Done){
   var graph=build.Graph;
   if(build.Disabled){graph=new TransitTopology();graph.State=build.Graph.State;graph.First=build.Graph.First;graph.WalkLayout=build.Graph.WalkLayout;}
   else {graph.Nodes=(TransportPathSegment[])build.Nodes.ToArray(typeof(TransportPathSegment));graph.Incoming=(int[][])build.Incoming.ToArray(typeof(int[]));graph.Positions=(int[][])build.Positions.ToArray(typeof(int[]));}
   // A retired generation may receive a final write, but it is never again a
   // static root. Invalidation cannot be undone by a late old-world builder.
   if(!work.Cancelled && Object.ReferenceEquals(build.Generation,TopologyCache) && work.State.m_transportManager!=null && graph.First==work.State.m_transportManager.m_firstLine)build.Generation.Value=graph;
   ReleaseTopologyBuild(work);work.Topology=CoveredTopology(work,TopologyCache.Value);
  }
  return used;
 }
 // Numeric reverse labels are private to one request. Epochs avoid clearing
 // full-city arrays on reuse; they never retain game objects after return.
 sealed class IndexedReverse {
  public ulong[] Costs,Ties;public int[] Next,Positions,Visits,Heap;public bool[] Settled;
  public int Epoch,Count,Discovered;
  public void Begin(int count){
   if(Visits==null || Visits.Length<count){Costs=new ulong[count];Ties=new ulong[count];Next=new int[count];Positions=new int[count];Visits=new int[count];Settled=new bool[count];Heap=new int[count];Epoch=0;}
   if(Epoch==int.MaxValue){Array.Clear(Visits,0,Visits.Length);Epoch=0;}Epoch++;Count=Discovered=0;
  }
  public bool Has(int index){return index>=0 && Visits[index]==Epoch;}
  bool Before(int a,int b){return Costs[a]<Costs[b] || (Costs[a]==Costs[b] && Ties[a]<Ties[b]);}
  void Put(int position,int node){Heap[position]=node;Positions[node]=position;}
  public void Update(int node,ulong cost,int next,ulong tie){
   int i;if(!Has(node)){Visits[node]=Epoch;Settled[node]=false;Positions[node]=-1;Discovered++;}Costs[node]=cost;Next[node]=next;Ties[node]=tie;
   i=Positions[node];if(i<0)i=Count++;
   while(i>0){int parent=(i-1)/2;if(!Before(node,Heap[parent]))break;Put(i,Heap[parent]);i=parent;}Put(i,node);
  }
  public int Pop(){
   int result=Heap[0],last=Heap[--Count];Positions[result]=-1;Settled[result]=true;
   if(Count>0){int i=0;while(i*2+1<Count){int child=i*2+1;if(child+1<Count && Before(Heap[child+1],Heap[child]))child++;if(!Before(Heap[child],last))break;Put(i,Heap[child]);i=child;}Put(i,last);}return result;
  }
  public ulong Floor {get{return Costs[Heap[0]];}}
 }
 static void BeginIndexedPotential(TimedSearchWork work){
  var graph=work.Topology;var reverse=work.Reverse;if(reverse==null)work.Reverse=reverse=new IndexedReverse();reverse.Begin(graph.Nodes.Length);
  foreach(DictionaryEntry entry in work.Ends){int node=graph.Index((S)entry.Key);reverse.Update(node,TimedWorkProxy(work,TimingWalk(((int)entry.Value)/2,work.State)),-1,SearchTie(0UL,graph.Nodes[node]));}
 }
 static bool SeedIndexedIncumbent(TimedSearchWork work,int index){
  var reverse=work.Reverse;int count=0;
  for(int i=index;i>=0;i=reverse.Next[i])if(++count>MaxTimedPops)return false;
  var path=new S[count];int position=0;for(int i=index;i>=0;i=reverse.Next[i])path[position++]=work.Topology.Nodes[i];
  return SeedTimedPath(work,path);
 }
 static void StepIndexedPotential(TimedSearchWork work,int budget){
  var graph=work.Topology;var reverse=work.Reverse;int stop=Math.Min(MaxTimedPops,work.PotentialPops+budget);
  while(!work.PotentialLimited && reverse.Count>0 && work.PotentialPops<stop){
   int index=reverse.Pop();work.PotentialPops++;work.PotentialFloor=reverse.Costs[index];
   if(CheckCancelled(work.Action)){work.Cancelled=true;work.Finished=true;break;}
   var node=graph.Nodes[index];ulong ride=0;var view=TimedLine(work.Timing,node.m_line);int next=node.m_stopIndex+1;
   if(view!=null && node.m_stopIndex>=0 && next<view.Ready.Length && view.Ready[node.m_stopIndex] && view.Ready[next]){
    long duration=view.Offsets[next]-view.Offsets[node.m_stopIndex];if(duration>=0)ride=SearchWeight(work.Action,node,TimedWorkProxy(work,duration));
   }
   ulong basis=SearchAdd(reverse.Costs[index],ride),changedBasis=SearchAdd(basis,work.Action.m_groupPenalty);
   int walkRow=PlanningStationRow(work.Action,work.WalkHandle,node);
   var incoming=graph.Incoming[index];var positions=graph.Positions[index];
   for(int i=0;i<incoming.Length;i++){
    int from=incoming[i];bool exists=reverse.Has(from);if(exists && reverse.Settled[from])continue;
    ulong prefix=graph.Nodes[from].m_line==node.m_line && graph.Nodes[from].m_stopIndex+1==node.m_stopIndex?basis:changedBasis;
    if(exists && reverse.Costs[from]<=prefix)continue;
    uint length=PlanningStationEdge(work.Action,work.WalkHandle,walkRow,positions[i],true);if(length==uint.MaxValue)continue;
    ulong cost=SearchAdd(prefix,TimedWalkCost(work,length));
    if(!exists){if(reverse.Discovered>=MaxTimedLabels){work.PotentialLimited=true;work.PotentialOmitted=true;break;}reverse.Update(from,cost,index,SearchTie(0UL,graph.Nodes[from]));}
    else if(cost<reverse.Costs[from])reverse.Update(from,cost,index,reverse.Ties[from]);
   }
   if(!work.PotentialLimited && work.Origins.ContainsKey(node) && SeedIndexedIncumbent(work,index)){work.PotentialLimited=reverse.Count>0;break;}
  }
  if(!work.PotentialOmitted && reverse.Count>0)work.PotentialFloor=reverse.Floor;
  if(work.PotentialPops>=MaxTimedPops)work.PotentialLimited=true;
  work.PotentialFinished=work.Cancelled || reverse.Count==0 || work.PotentialLimited;
 }
}
