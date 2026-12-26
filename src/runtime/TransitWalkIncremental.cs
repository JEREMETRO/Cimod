using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using A=PathManager.PathFindAction;
using S=PathManager.Segment;

public static partial class CIM2WalkTiming {
 struct WalkProofEndpoint {
  readonly S a,b;
  readonly int offsetA,offsetB,laneA,laneB;
  readonly FixedVector3D door;
  readonly bool hasDoor;
  public WalkProofEndpoint(NativeLayerWalkDriver.End value){
   a=value.A;b=value.B;offsetA=value.OffsetA;offsetB=value.OffsetB;
   laneA=value.LaneA;laneB=value.LaneB;door=value.Door;hasDoor=value.HasDoor;
  }
  public bool Matches(NativeLayerWalkDriver.End value){
   return Object.ReferenceEquals(a,value.A) && Object.ReferenceEquals(b,value.B) &&
    offsetA==value.OffsetA && offsetB==value.OffsetB && laneA==value.LaneA && laneB==value.LaneB &&
    hasDoor==value.HasDoor && (!hasDoor || SamePoint(door,value.Door));
  }
 }
 internal sealed class WalkRoadFootprint {
  internal readonly int[] Search,Geometry;
  public readonly int Hash,EstimatedBytes;
  internal WalkRoadFootprint(int[] search,int[] geometry){
   Search=search;Geometry=geometry;
   EstimatedBytes=64+4*(search.Length+geometry.Length);
   unchecked{
    int value=search.Length;
    foreach(int id in search)value=value*31+id;
    value=value*31+geometry.Length;
    foreach(int id in geometry)value=value*31+id;
    Hash=value;
   }
  }
  static bool Equal(int[] a,int[] b){
   if(a.Length!=b.Length)return false;
   for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
   return true;
  }
  internal bool Matches(WalkRoadFootprint other){
   return Object.ReferenceEquals(this,other) || Hash==other.Hash && Equal(Search,other.Search) && Equal(Geometry,other.Geometry);
  }
 }
 internal sealed class WalkRoadProof {
  readonly WalkProofEndpoint from,to;
  readonly ulong seed;
  internal readonly WalkProofGraph Graph;
  internal readonly WalkRoadFootprint Footprint;
  public readonly uint FixedLength;
  public readonly bool Unreachable;
  internal long StationVerificationTicks=-1;
  public int EstimatedBytes{get{return 184+Footprint.EstimatedBytes;}}
  public int FootprintBytes{get{return Footprint.EstimatedBytes;}}
  public int DependencyHash{get{return Footprint.Hash;}}
  internal WalkRoadProof(WalkProofGraph graph,NativeLayerWalkDriver.End a,NativeLayerWalkDriver.End b,
    ulong seed,int[] search,int[] geometry,uint length,bool unreachable){
   Graph=graph;from=new WalkProofEndpoint(a);to=new WalkProofEndpoint(b);this.seed=seed;
   Footprint=new WalkRoadFootprint(search,geometry);FixedLength=length;Unreachable=unreachable;
  }
  internal WalkRoadProof(WalkProofGraph graph,NativeLayerWalkDriver.End a,NativeLayerWalkDriver.End b,
    ulong seed,WalkRoadFootprint footprint,uint length,bool unreachable){
   Graph=graph;from=new WalkProofEndpoint(a);to=new WalkProofEndpoint(b);this.seed=seed;
   Footprint=footprint;FixedLength=length;Unreachable=unreachable;
  }
  WalkRoadProof(WalkProofGraph graph,WalkRoadProof previous,WalkRoadFootprint footprint){
   Graph=graph;from=previous.from;to=previous.to;seed=previous.seed;Footprint=footprint;
   FixedLength=previous.FixedLength;Unreachable=previous.Unreachable;
   StationVerificationTicks=previous.StationVerificationTicks;
  }
  internal WalkRoadProof Rebase(WalkProofGraph graph,WalkRoadFootprint footprint){return new WalkRoadProof(graph,this,footprint);}
  internal bool Matches(NativeLayerWalkDriver.End a,NativeLayerWalkDriver.End b,ulong value){
   return seed==value && a!=null && b!=null && from.Matches(a) && to.Matches(b);
  }
 }
 // Request-owned, filled by the reviewed native expansion sites. A concurrent
 // private executor supplies private segments, never references to live roads.
 internal sealed class WalkRoadObserver {
  internal const int MaxExpanded=32768;
  internal readonly Dictionary<S,byte> Expanded=new Dictionary<S,byte>();
  internal bool Incomplete;
  public void Record(S segment){
   if(Incomplete || segment==null)return;
   if(Expanded.Count>=MaxExpanded && !Expanded.ContainsKey(segment)){Incomplete=true;Expanded.Clear();return;}
   Expanded[segment]=0;
  }
 }
 public static void RecordNativeWalkExpansion(A action,S segment){
  var observer=action.CIM2_WalkRoadObserver as WalkRoadObserver;
  if(observer!=null)observer.Record(segment);
 }

 sealed class WalkProofIdentity : IEqualityComparer<S>,IEqualityComparer<RoadData> {
  public bool Equals(S a,S b){return Object.ReferenceEquals(a,b);}
  public bool Equals(RoadData a,RoadData b){return Object.ReferenceEquals(a,b);}
  public int GetHashCode(S value){return RuntimeHelpers.GetHashCode(value);}
  public int GetHashCode(RoadData value){return RuntimeHelpers.GetHashCode(value);}
 }

 internal sealed class WalkProofGraph {
  const int NodeLimit=120000,RoadLimit=90000,EdgeLimit=1200000,GeometryLimit=8000000;
  readonly GameState world;
  readonly PathManager manager;
  readonly ObjectManager objects;
  MapDivision[,] divisions;
  readonly Dictionary<S,int> nodes=new Dictionary<S,int>(new WalkProofIdentity());
  readonly List<S> segmentOrder=new List<S>();
  readonly List<NodeFacts> nodeFacts=new List<NodeFacts>();
  readonly Dictionary<RoadData,int> roads=new Dictionary<RoadData,int>(new WalkProofIdentity());
  readonly List<RoadData> roadOrder=new List<RoadData>();
  readonly List<RoadFacts> roadFacts=new List<RoadFacts>();
  RuntimeRoadNumericSnapshot privateNumericSnapshot;
  ProofScratch proofScratch;
  int proofScratchInUse;
  int x,y,slot,edges,geometryValues;
  public long Progress{get;private set;}
  public bool Ready{get;private set;}
  public bool Failed{get;private set;}
  public readonly int EpochAtCapture;
  internal int NodeCount{get{return nodeFacts.Count;}}
  internal int RoadCount{get{return roadFacts.Count;}}
  internal int PrivateRoadNodeCount{get{return Ready?nodeFacts.Count:0;}}
  internal int PrivateRoadEdgeCount{get{return Ready?edges:0;}}
  internal int PrivateRoadOrdinal(S segment){
   if(Object.ReferenceEquals(segment,null))return -1;
   int id;return Ready && nodes.TryGetValue(segment,out id)?id:-2;
  }
  internal RoadPathSegment PrivateRoadOriginal(int id){return (RoadPathSegment)segmentOrder[id];}
  // Only fields copied at capture time are encoded here. Native references
  // serve as managed identities and no original segment fields are read.
  internal bool CopyPrivateRoadNode(int id,LoadingRoadNode[] destination,int[] incoming,ref int edge){
   if(!Ready || (uint)id>=(uint)nodeFacts.Count || (uint)id>=(uint)destination.Length || edge<0)return false;
   var value=nodeFacts[id];var previous=value.Incoming;
   if(previous.Length>incoming.Length-edge)return false;
   int first=edge;
   foreach(var source in previous){
    int ordinal=PrivateRoadOrdinal(source);if(ordinal < -1)return false;
    incoming[edge++]=ordinal;
   }
   destination[id]=new LoadingRoadNode(value.Mask,value.Length,value.Quality,value.Cost,first,previous.Length);
   return true;
  }
  internal long LogicalBytes{
   get{
    var scratch=proofScratch;
    return 112L*NodeCount+136L*RoadCount+(long)edges*IntPtr.Size+4L*geometryValues+
     (scratch==null?0:scratch.Search.Bytes+scratch.Geometry.Bytes);
   }
  }
  struct NodeFacts {
   public readonly uint Mask,Length,Quality,Cost;
   public readonly object Group;
   public readonly RoadData Road;
   public readonly S[] Incoming;
   public NodeFacts(S segment,S[] incoming){
    Mask=segment.m_typeMask;Length=segment.m_length;Quality=segment.m_quality;Cost=segment.m_cost;
    Group=segment.m_groupObject;Road=((RoadPathSegment)segment).m_road;Incoming=incoming;
   }
   internal bool SameValues(NodeFacts other){
    return Mask==other.Mask && Length==other.Length && Quality==other.Quality && Cost==other.Cost &&
     Object.ReferenceEquals(Group,other.Group) && Object.ReferenceEquals(Road,other.Road);
   }
   public bool Matches(NodeFacts other){return SameValues(other) && RefSequence(Incoming,other.Incoming);}
   public bool PreservedByAddition(NodeFacts other){
    if(!SameValues(other) || Incoming.Length>other.Incoming.Length)return false;
    int i=0;
    foreach(var neighbor in other.Incoming)if(i<Incoming.Length && Object.ReferenceEquals(Incoming[i],neighbor))i++;
    return i==Incoming.Length;
   }
  }
  sealed class RoadFacts {
   public int[] Numbers;
   public RoadData[] Neighbors;
   public S WalkA,WalkB;
   public JunctionData Start,End;
   public bool Matches(RoadFacts other){
    if(other==null || Numbers.Length!=other.Numbers.Length ||
       !Object.ReferenceEquals(Start,other.Start) || !Object.ReferenceEquals(End,other.End) ||
       !Object.ReferenceEquals(WalkA,other.WalkA) || !Object.ReferenceEquals(WalkB,other.WalkB) ||
       !RefSequence(Neighbors,other.Neighbors))return false;
    for(int i=0;i<Numbers.Length;i++)if(Numbers[i]!=other.Numbers[i])return false;
    return true;
   }
  }
  static bool RefSequence(object[] a,object[] b){
   if(a==null || b==null)return a==b;
   if(a.Length!=b.Length)return false;
   for(int i=0;i<a.Length;i++)if(!Object.ReferenceEquals(a[i],b[i]))return false;
   return true;
  }
  public WalkProofGraph(GameState state,int epoch):this(state,epoch,false){}
  public WalkProofGraph(GameState state,int epoch,bool privateNumeric){
   world=state;manager=state.m_pathManager;objects=state.m_objectManager;EpochAtCapture=epoch;
   divisions=Object.ReferenceEquals(objects,null)?null:objects.m_divisions;
   Failed=divisions==null || divisions.GetLength(1)==0;
   if(privateNumeric && !Failed)privateNumericSnapshot=new RuntimeRoadNumericSnapshot();
  }
  internal RuntimeRoadNumericSnapshot TakePrivateNumericSnapshot(){
   if(!Ready)return null;
   var snapshot=privateNumericSnapshot;privateNumericSnapshot=null;return snapshot;
  }
  bool CurrentOwner(){return Object.ReferenceEquals(manager,world.m_pathManager) && Object.ReferenceEquals(objects,world.m_objectManager);}
  void IncludeSegment(S segment){
   if(segment==null || nodes.ContainsKey(segment))return;
   if(nodes.Count==NodeLimit){Failed=true;return;}
   nodes.Add(segment,segmentOrder.Count);segmentOrder.Add(segment);
  }
  void IncludeRoad(RoadData road){
   if(road==null || roads.ContainsKey(road))return;
   if(roads.Count==RoadLimit){Failed=true;return;}
   roads.Add(road,roadOrder.Count);roadOrder.Add(road);
   IncludeSegment(road.m_walkSegmentA);IncludeSegment(road.m_walkSegmentB);
  }
  void ReadDivision(){
   var division=divisions[x,y];
   if(division!=null && slot<division.m_largeObjectNum){
    if(division.m_largeObjects==null || slot>=division.m_largeObjects.Length){Failed=true;return;}
    IncludeRoad(division.m_largeObjects[slot++] as RoadData);return;
   }
   slot=0;if(++y==divisions.GetLength(1)){y=0;x++;}
  }
  void ReadSegment(){
   var segment=segmentOrder[nodeFacts.Count];
   var road=segment as RoadPathSegment;
   if(road==null || road.GetType()!=typeof(RoadPathSegment) || road.m_groupObject!=null || road.m_road==null){Failed=true;return;}
   IncludeRoad(road.m_road);
   var incoming=segment.m_connectedFrom;
   if(incoming==null || incoming.Length>EdgeLimit-edges){Failed=true;return;}
   edges+=incoming.Length;
   var source=(S[])incoming.Clone();
   foreach(var part in source)IncludeSegment(part);
   var numeric=privateNumericSnapshot;
   if(numeric!=null && !Failed){
    numeric.AddNode(segment.m_typeMask,segment.m_length,segment.m_quality,segment.m_cost,source.Length);
    foreach(var part in source)numeric.AddIncoming(part==null?-1:nodes[part]);
   }
   nodeFacts.Add(new NodeFacts(segment,source));
  }
  static void AddVector(List<int> fields,FixedVector3D value){fields.Add(value.x);fields.Add(value.y);fields.Add(value.z);}
  void AddJunction(JunctionData junction,List<int> values,List<RoadData> neighbors){
   var adjacent=junction==null?null:junction.m_roads;
   values.Add(adjacent==null?-1:adjacent.Length);
   if(junction==null)return;
   AddVector(values,junction.m_position);
   if(adjacent!=null)foreach(var arm in adjacent){neighbors.Add(arm.m_road);IncludeRoad(arm.m_road);}
  }
  void ReadRoad(){
   var road=roadOrder[roadFacts.Count];var type=road.m_type;
   if(type==null || road.m_lanes==null || road.m_segments==null){roadFacts.Add(null);return;}
   var fields=new List<int>();var neighbors=new List<RoadData>();
   fields.Add(type.m_shoulder?1:0);fields.Add(type.m_laneCountA);fields.Add(type.m_laneCountB);fields.Add(type.m_platformWidth);
   fields.Add(road.m_lanes.Length);
   foreach(var lane in road.m_lanes){
    fields.Add(lane==null?0:1);if(lane==null)continue;
    fields.Add(lane.m_length);fields.Add(lane.m_offset);fields.Add(lane.m_typeMask);
    var positions=lane.m_bezierPos;fields.Add(positions==null?-1:positions.Length);
    if(positions!=null){
     if(positions.Length>GeometryLimit-geometryValues-fields.Count){Failed=true;return;}
     fields.AddRange(positions);
    }
   }
   fields.Add(road.m_segments.Length);
   foreach(var segment in road.m_segments){
    fields.Add(segment==null?0:1);if(segment==null)continue;
    AddVector(fields,segment.m_v1);AddVector(fields,segment.m_v2);AddVector(fields,segment.m_v3);AddVector(fields,segment.m_v4);
   }
   AddJunction(road.m_startJunction,fields,neighbors);AddJunction(road.m_endJunction,fields,neighbors);
   if(fields.Count>GeometryLimit-geometryValues){Failed=true;return;}
   geometryValues+=fields.Count;
   roadFacts.Add(new RoadFacts{Numbers=fields.ToArray(),Neighbors=neighbors.ToArray(),
    WalkA=road.m_walkSegmentA,WalkB=road.m_walkSegmentB,Start=road.m_startJunction,End=road.m_endJunction});
  }
  public bool Advance(int budget,long deadline){
   if(Ready || Failed)return true;
   if(!CurrentOwner() || Epoch()!=EpochAtCapture){Failed=true;return true;}
   while(budget--!=0 && Stopwatch.GetTimestamp()<deadline && !Failed){
    if(divisions!=null && x<divisions.GetLength(0))ReadDivision();
    else{
     divisions=null;
     if(nodeFacts.Count<segmentOrder.Count)ReadSegment();
     else if(roadFacts.Count<roadOrder.Count)ReadRoad();
     else{
      Ready=Epoch()==EpochAtCapture && CurrentOwner();
      Failed=!Ready;return true;
     }
    }
    Progress++;
   }
   return Failed;
  }
  sealed class ProofOrdinals {
   readonly bool[] marked;
   readonly List<int> touched=new List<int>();
   public ProofOrdinals(int count){marked=new bool[count];}
   public long Bytes{get{return marked.Length+4L*touched.Capacity;}}
   public void Add(int id){
    if(marked[id])return;
    touched.Add(id);marked[id]=true;
   }
   public int[] Pack(){
    var result=touched.ToArray();Array.Sort((Array)result);return result;
   }
   public void Clear(){
    foreach(int id in touched)marked[id]=false;
    touched.Clear();
   }
  }
  sealed class ProofScratch {
   public readonly ProofOrdinals Search,Geometry;
   public ProofScratch(int nodes,int roads){Search=new ProofOrdinals(nodes);Geometry=new ProofOrdinals(roads);}
  }
  bool AddEndpoint(S segment,ProofOrdinals search){
   if(segment==null)return true;
   int id;if(!nodes.TryGetValue(segment,out id))return false;
   search.Add(id);return true;
  }
  bool AddGeometry(RoadData road,ProofOrdinals geometry){
   int id;if(road==null || !roads.TryGetValue(road,out id))return false;
   var details=roadFacts[id];if(details==null)return false;
   geometry.Add(id);
   // Waypoint measurement reads the junction arms as well as the lanes
   // and curves of the road on the path. Include both junctions and all arms.
   foreach(var leg in details.Neighbors){
    if(leg==null)continue;
    int arm;if(!roads.TryGetValue(leg,out arm) || roadFacts[arm]==null)return false;
    geometry.Add(arm);
   }
   return true;
  }
  internal WalkRoadProof Prove(NativeLayerWalkDriver.End from,NativeLayerWalkDriver.End to,ulong seed,
    IEnumerable<S> expanded,RoadPathSegment[] route,uint length,bool unreachable){
   if(!Ready || Epoch()!=EpochAtCapture || expanded==null || (!unreachable && (route==null || route.Length==0)))return null;
   // The normal owner path leases one accumulator. A nested or concurrent
   // proof gets private scratch without waiting or mutating the owner's marks.
   bool ownsScratch=Interlocked.CompareExchange(ref proofScratchInUse,1,0)==0;
   ProofScratch scratch=null;
   try{
    if(ownsScratch){
     if(proofScratch==null)proofScratch=new ProofScratch(NodeCount,RoadCount);
     scratch=proofScratch;
    }else scratch=new ProofScratch(NodeCount,RoadCount);
    var search=scratch.Search;var geometry=scratch.Geometry;
    if(!AddEndpoint(from.A,search) || !AddEndpoint(from.B,search) ||
       !AddEndpoint(to.A,search) || !AddEndpoint(to.B,search))return null;
    bool popped=false;
    foreach(var segment in expanded){
     popped=true;int id;
     if(!nodes.TryGetValue(segment,out id) || nodeFacts[id].Incoming==null)return null;
     // The native pedestrian mask is zero. Every neighbor remains relevant,
     // in the same position in its original ordered adjacency.
     search.Add(id);
     foreach(var predecessor in nodeFacts[id].Incoming)if(!AddEndpoint(predecessor,search))return null;
    }
    if(!popped)return null;
    if(!unreachable)foreach(var leg in route)
     if(!AddEndpoint(leg,search) || !AddGeometry(leg.m_road,geometry))return null;
    return new WalkRoadProof(this,from,to,seed,search.Pack(),geometry.Pack(),length,unreachable);
   }finally{
    if(ownsScratch){
     if(scratch!=null){scratch.Search.Clear();scratch.Geometry.Clear();}
     Interlocked.Exchange(ref proofScratchInUse,0);
    }
   }
  }
  // The owner converts managed identity to dense ordinals. The worker input
  // contains only immutable copied numbers and cannot retain native objects.
  internal sealed class NumericDeltaInput {
   internal struct Node {
    public int Next;public bool SameValues;public int[] Before,After;
   }
   internal struct Road {
    public int Next;public bool SameEndpoints;public int[] OldNumbers,NewNumbers,OldArms,NewArms;
   }
   public readonly Node[] Nodes;
   public readonly Road[] Roads;
   public readonly bool Added;
   public NumericDeltaInput(int nodes,int roads,bool added){Nodes=new Node[nodes];Roads=new Road[roads];Added=added;}
  }
  internal sealed class OwnerDeltaCapture {
   readonly WalkProofGraph before,after;
   int node,road;
   public readonly NumericDeltaInput Input;
   public OwnerDeltaCapture(WalkProofGraph before,WalkProofGraph after){
    this.before=before;this.after=after;
    Input=new NumericDeltaInput(before.NodeCount,before.RoadCount,after.NodeCount>before.NodeCount || after.RoadCount>before.RoadCount);
   }
   int[] NodeIds(S[] links){
    var result=new int[links.Length];
    for(int i=0;i<links.Length;i++)result[i]=after.PrivateRoadOrdinal(links[i]);
    return result;
   }
   int[] RoadIds(RoadData[] legs){
    var result=new int[legs.Length];
    for(int i=0;i<legs.Length;i++){
     int id;result[i]=Object.ReferenceEquals(legs[i],null)?-1:after.roads.TryGetValue(legs[i],out id)?id:-2;
    }
    return result;
   }
   void CaptureNode(){
    int next;var value=new NumericDeltaInput.Node{Next=-1};
    if(after.nodes.TryGetValue(before.segmentOrder[node],out next)){
     var old=before.nodeFacts[node];var current=after.nodeFacts[next];value.Next=next;
     value.SameValues=old.SameValues(current);value.Before=NodeIds(old.Incoming);value.After=NodeIds(current.Incoming);
    }
    Input.Nodes[node++]=value;
   }
   void CaptureRoad(){
    int next;var value=new NumericDeltaInput.Road{Next=-1};var old=before.roadFacts[road];
    if(old!=null && after.roads.TryGetValue(before.roadOrder[road],out next)){
     var current=after.roadFacts[next];
     if(current!=null){
      value.Next=next;value.SameEndpoints=Object.ReferenceEquals(old.Start,current.Start) && Object.ReferenceEquals(old.End,current.End) &&
       Object.ReferenceEquals(old.WalkA,current.WalkA) && Object.ReferenceEquals(old.WalkB,current.WalkB);
      value.OldNumbers=old.Numbers;value.NewNumbers=current.Numbers;
      value.OldArms=RoadIds(old.Neighbors);value.NewArms=RoadIds(current.Neighbors);
     }
    }
    Input.Roads[road++]=value;
   }
   public bool Advance(int units,long deadline){
    while(units-->0 && Stopwatch.GetTimestamp()<deadline){
     if(node<Input.Nodes.Length)CaptureNode();
     else if(road<Input.Roads.Length)CaptureRoad();
     else return true;
    }
    return node==Input.Nodes.Length && road==Input.Roads.Length;
   }
  }
  internal sealed class Delta {
   WalkProofGraph previous,current;
   NumericDeltaInput numeric;
   readonly int[] nodeMap,roadMap;
   int node,road;
   bool onlyAdditions=true,added;
   internal Delta(WalkProofGraph previous,WalkProofGraph current){
    this.previous=previous;this.current=current;
    nodeMap=new int[previous.nodeFacts.Count];roadMap=new int[previous.roadFacts.Count];
    added=current.nodeFacts.Count>nodeMap.Length || current.roadFacts.Count>roadMap.Length;
   }
   internal Delta(NumericDeltaInput numeric){
    this.numeric=numeric;nodeMap=new int[numeric.Nodes.Length];roadMap=new int[numeric.Roads.Length];added=numeric.Added;
   }
   Delta(int[] nodes,int[] roads,bool onlyAdditions,bool added){
    nodeMap=nodes;roadMap=roads;node=nodes.Length;road=roads.Length;
    this.onlyAdditions=onlyAdditions;this.added=added;
   }
   internal Delta FreezeNumericMap(WalkProofGraph expectedPrevious,WalkProofGraph expectedCurrent){
    if(node!=nodeMap.Length || road!=roadMap.Length || !Object.ReferenceEquals(previous,expectedPrevious) ||
       !Object.ReferenceEquals(current,expectedCurrent))return null;
    return new Delta(nodeMap,roadMap,onlyAdditions,added);
   }
   internal void AttachOwnerGraphs(WalkProofGraph previous,WalkProofGraph current){
    this.previous=previous;this.current=current;numeric=null;
   }
   internal bool Advance(int budget,long deadline){
    if(numeric!=null)return AdvanceNumeric(budget,deadline);
    while(budget>0 && node<nodeMap.Length && Stopwatch.GetTimestamp()<deadline){
     int next;
     bool exists=current.nodes.TryGetValue(previous.segmentOrder[node],out next);
     var old=previous.nodeFacts[node];
     nodeMap[node]=exists && old.Matches(current.nodeFacts[next])?next:-1;
     if(nodeMap[node]<0){
      if(!exists || !old.PreservedByAddition(current.nodeFacts[next]))onlyAdditions=false;
      else added=true;
     }
     node++;budget--;
    }
    while(budget>0 && node==nodeMap.Length && road<roadMap.Length && Stopwatch.GetTimestamp()<deadline){
     int next;var old=previous.roadFacts[road];
     roadMap[road]=old!=null && current.roads.TryGetValue(previous.roadOrder[road],out next) &&
      old.Matches(current.roadFacts[next])?next:-1;
     if(roadMap[road]<0)onlyAdditions=false;
     road++;budget--;
    }
    return node==nodeMap.Length && road==roadMap.Length;
   }
   static bool EqualIds(int[] before,int[] after){
    if(before.Length!=after.Length)return false;
    for(int i=0;i<before.Length;i++)if(before[i]!=after[i])return false;
    return true;
   }
   static bool PreservedOrder(int[] before,int[] after){
    int i=0;
    foreach(int id in after)if(i<before.Length && before[i]==id)i++;
    return i==before.Length;
   }
   bool AdvanceNumeric(int budget,long deadline){
    while(budget>0 && node<nodeMap.Length && Stopwatch.GetTimestamp()<deadline){
     var row=numeric.Nodes[node];
     nodeMap[node]=row.Next>=0 && row.SameValues && EqualIds(row.Before,row.After)?row.Next:-1;
     if(nodeMap[node]<0){
      if(row.Next<0 || !row.SameValues || !PreservedOrder(row.Before,row.After))onlyAdditions=false;
      else added=true;
     }
     node++;budget--;
    }
    while(budget>0 && node==nodeMap.Length && road<roadMap.Length && Stopwatch.GetTimestamp()<deadline){
     var row=numeric.Roads[road];
     roadMap[road]=row.Next>=0 && row.SameEndpoints && EqualIds(row.OldNumbers,row.NewNumbers) &&
      EqualIds(row.OldArms,row.NewArms)?row.Next:-1;
     if(roadMap[road]<0)onlyAdditions=false;
     road++;budget--;
    }
    return node==nodeMap.Length && road==roadMap.Length;
   }
   internal long Progress{get{return node+road;}}
   internal bool PureAddition{get{return node==nodeMap.Length && road==roadMap.Length && onlyAdditions && added;}}
   internal bool NodeChanged(int id){return nodeMap[id]<0;}
   internal bool RoadChanged(int id){return roadMap[id]<0;}
   internal WalkRoadProof Reuse(WalkRoadProof old,NativeLayerWalkDriver.End a,NativeLayerWalkDriver.End b,ulong seed,out int reason){
    reason=7;
    if(old==null || !Object.ReferenceEquals(old.Graph,previous) || node!=nodeMap.Length ||
       road!=roadMap.Length || Epoch()!=current.EpochAtCapture)return null;
    reason=8;if(!old.Matches(a,b,seed))return null;
    var proof=ReuseFootprint(old.Footprint,a,b,seed,old.FixedLength,old.Unreachable,out reason);
    if(proof!=null)proof.StationVerificationTicks=old.StationVerificationTicks;
    return proof;
   }
   internal WalkRoadProof ReuseFootprint(WalkRoadFootprint footprint,NativeLayerWalkDriver.End a,
     NativeLayerWalkDriver.End b,ulong seed,uint length,bool unreachable,out int reason){
    reason=7;
    if(footprint==null || node!=nodeMap.Length || road!=roadMap.Length || Epoch()!=current.EpochAtCapture)return null;
    reason=9;var reads=Remap(footprint.Search,nodeMap);if(reads==null)return null;
    reason=10;var geometry=Remap(footprint.Geometry,roadMap);if(geometry==null)return null;
    reason=0;return new WalkRoadProof(current,a,b,seed,reads,geometry,length,unreachable);
   }
   internal WalkRoadProof Rebase(WalkRoadProof old){
    if(old==null || !Object.ReferenceEquals(old.Graph,previous) || Epoch()!=current.EpochAtCapture)return null;
    var result=RebaseFootprint(old.Footprint);
    return result==null?null:old.Rebase(current,result);
   }
   internal WalkRoadProof ApplyRebased(WalkRoadProof old,WalkRoadFootprint footprint){return old.Rebase(current,footprint);}
   internal WalkRoadProof ApplyRebased(WalkRoadFootprint footprint,NativeLayerWalkDriver.End from,NativeLayerWalkDriver.End to,
      ulong seed,uint length,bool unreachable){
    return new WalkRoadProof(current,from,to,seed,footprint,length,unreachable);
   }
   internal WalkRoadFootprint RebaseFootprint(WalkRoadFootprint footprint){
    if(footprint==null)return null;
    var reads=Remap(footprint.Search,nodeMap);if(reads==null)return null;
    var geometry=Remap(footprint.Geometry,roadMap);if(geometry==null)return null;
    return Object.ReferenceEquals(reads,footprint.Search) && Object.ReferenceEquals(geometry,footprint.Geometry)?
     footprint:new WalkRoadFootprint(reads,geometry);
   }
   static int[] Remap(int[] source,int[] lookup){
    bool identity=true,ascending=true;int last=-1;
    foreach(int id in source){
     int next=lookup[id];if(next<0)return null;
     if(next!=id)identity=false;if(next<last)ascending=false;last=next;
    }
    if(identity)return source;
    var result=new int[source.Length];
    for(int i=0;i<result.Length;i++)result[i]=lookup[source[i]];
    if(!ascending)Array.Sort((Array)result);
    return result;
   }
  }
  internal Delta Compare(WalkProofGraph previous){
   return Ready && previous!=null && previous.Ready && Object.ReferenceEquals(world,previous.world) &&
    Object.ReferenceEquals(manager,previous.manager) && Object.ReferenceEquals(objects,previous.objects)?new Delta(previous,this):null;
  }
  internal OwnerDeltaCapture CaptureOwnerDelta(WalkProofGraph previous){
   return Ready && previous!=null && previous.Ready && Object.ReferenceEquals(world,previous.world) &&
    Object.ReferenceEquals(manager,previous.manager) && Object.ReferenceEquals(objects,previous.objects)?new OwnerDeltaCapture(previous,this):null;
  }
 }

 internal struct WalkPhysicalKey:IEquatable<WalkPhysicalKey> {
  readonly IStopData from,to;
  public WalkPhysicalKey(IStopData from,IStopData to){this.from=from;this.to=to;}
  public bool Equals(WalkPhysicalKey other){return Object.ReferenceEquals(from,other.from) && Object.ReferenceEquals(to,other.to);}
  public override bool Equals(object value){return value is WalkPhysicalKey && Equals((WalkPhysicalKey)value);}
  public override int GetHashCode(){
   unchecked{return RuntimeHelpers.GetHashCode(from)*397^RuntimeHelpers.GetHashCode(to);}
  }
 }
 // A-only inverse index. The result slot is a directed physical key, separate
 // from the transport line slots that can refer to the same key several times.
 internal sealed class WalkStationIndex {
  readonly Dictionary<WalkPhysicalKey,int> keys=new Dictionary<WalkPhysicalKey,int>();
  readonly List<int>[] search,geometry;
  readonly WalkRoadProof[] results;
  readonly WalkRoadFootprint[] footprints;
  readonly int epoch;
  int written,proofCount;
  int reused,newKeys,dirtyKeys;
  readonly bool backgroundPostings;
  bool postingsReady;
  long footprintBytes,indexBytes;
  public readonly WalkProofGraph Graph;
  public int Count{get{return results.Length;}}
  public int ProofCount{get{return proofCount;}}
  public int Reused{get{return reused;}}
  public int NewKeys{get{return newKeys;}}
  public int DirtyKeys{get{return dirtyKeys;}}
  public long FootprintBytes{get{return footprintBytes;}}
  public long IndexBytes{get{return indexBytes;}}
  public WalkStationIndex(WalkProofGraph graph,int pairs,int epoch):this(graph,pairs,epoch,false){}
  public WalkStationIndex(WalkProofGraph graph,int pairs,int epoch,bool backgroundPostings){
   this.epoch=epoch;Graph=graph;results=new WalkRoadProof[pairs];footprints=new WalkRoadFootprint[pairs];
   this.backgroundPostings=backgroundPostings;
   search=new List<int>[graph.NodeCount];geometry=new List<int>[graph.RoadCount];
   indexBytes=(long)(search.Length+geometry.Length+results.Length+footprints.Length)*IntPtr.Size;
  }
  public bool Add(int pair,WalkPhysicalKey key,WalkRoadProof proof,bool isReused,WalkStationIndex previous){
   if(epoch!=Epoch() || (uint)pair>=(uint)results.Length || keys.ContainsKey(key))return false;
   keys.Add(key,pair);
   indexBytes+=48;written++;
   if(isReused)reused++;
   else if(previous==null || !previous.HasKey(key))newKeys++;
   else dirtyKeys++;
   if(proof==null || !Object.ReferenceEquals(proof.Graph,Graph))return true;
   results[pair]=proof;footprints[pair]=proof.Footprint;proofCount++;footprintBytes+=proof.EstimatedBytes;
   if(!backgroundPostings){
    foreach(int read in proof.Footprint.Search)AddOwner(search,read,pair);
    foreach(int read in proof.Footprint.Geometry)AddOwner(geometry,read,pair);
   }
   return true;
  }
  void AddOwner(List<int>[] index,int read,int pair){
   var owners=index[read];
   if(owners==null){owners=index[read]=new List<int>();indexBytes+=40;}
   int capacity=owners.Capacity;owners.Add(pair);
   indexBytes+=4L*(owners.Capacity-capacity);
  }
  public bool IsComplete{get{return written==results.Length && (!backgroundPostings || postingsReady);}}
  internal bool NeedsPostings{get{return backgroundPostings && written==results.Length && !postingsReady;}}
  internal PostingAssembly BeginPostings(){return new PostingAssembly(FreezeNumericDependencies(),epoch);}
  internal void PublishPostings(long bytes){indexBytes+=bytes;postingsReady=true;}
  public bool HasKey(WalkPhysicalKey key){return keys.ContainsKey(key);}
  public MarkDirty Compare(WalkProofGraph.Delta delta){return new MarkDirty(this,delta);}
  internal sealed class NumericDependencies {
   public readonly List<int>[] Search,Geometry;
   public readonly WalkRoadFootprint[] Footprints;
   public NumericDependencies(List<int>[] search,List<int>[] geometry,WalkRoadFootprint[] footprints){
    Search=search;Geometry=geometry;Footprints=footprints;
   }
  }
  internal NumericDependencies FreezeNumericDependencies(){return new NumericDependencies(search,geometry,footprints);}
  internal sealed class PostingAssembly {
   readonly NumericDependencies inputs;
   readonly int epoch;
   public volatile int Result;
   public volatile bool Started;
   public long Bytes;
   public PostingAssembly(NumericDependencies inputs,int epoch){this.inputs=inputs;this.epoch=epoch;}
   public void Cancel(){Result=2;}
   void Add(List<int>[] index,int read,int pair){
    var owners=index[read];
    if(owners==null){owners=index[read]=new List<int>();Bytes+=40;}
    int capacity=owners.Capacity;owners.Add(pair);Bytes+=4L*(owners.Capacity-capacity);
   }
   public void Run(){
    try{
     Started=true;
     for(int pair=0;pair<inputs.Footprints.Length && Result==0 && Epoch()==epoch;pair++){
      var footprint=inputs.Footprints[pair];if(footprint==null)continue;
      foreach(int read in footprint.Search)Add(inputs.Search,read,pair);
      foreach(int read in footprint.Geometry)Add(inputs.Geometry,read,pair);
     }
     if(Result==0 && Epoch()==epoch)Result=1;
    }catch(Exception){Cancel();}
    finally{if(Result==0)Result=2;}
   }
  }
  internal sealed class MarkDirty {
   WalkStationIndex old;
   readonly NumericDependencies inputs;
   readonly WalkProofGraph.Delta delta;
   readonly byte[] dirty;
   int dimension,node,cursor,dirtyCount;
   long visits;
   WalkRoadFootprint[] remapped;
   int rebase;
   public MarkDirty(WalkStationIndex old,WalkProofGraph.Delta delta):this(old.FreezeNumericDependencies(),delta){this.old=old;}
   public MarkDirty(NumericDependencies inputs,WalkProofGraph.Delta delta){
    this.inputs=inputs;this.delta=delta;dirty=new byte[inputs.Footprints.Length];
   }
   public void AttachOwnerIndex(WalkStationIndex old){this.old=old;}
   public int DirtyCount{get{return dirtyCount;}}
   public long Progress{get{return visits;}}
   public bool Advance(int budget,long deadline){
    while(dimension<2 && budget--!=0 && Stopwatch.GetTimestamp()<deadline){
     visits++;
     var index=dimension==0?inputs.Search:inputs.Geometry;
     if(node==index.Length){dimension++;node=cursor=0;continue;}
     var owners=index[node];
     if(owners==null || cursor==0 && !(dimension==0?delta.NodeChanged(node):delta.RoadChanged(node))){
      node++;cursor=0;continue;
     }
     int pair=owners[cursor++];
     if(dirty[pair]==0){dirty[pair]=dimension==0?(byte)9:(byte)10;dirtyCount++;}
     if(cursor==owners.Count){node++;cursor=0;}
    }
    return dimension==2;
   }
   internal bool PrepareRebased(int budget){
    if(remapped==null)remapped=new WalkRoadFootprint[inputs.Footprints.Length];
    while(rebase<remapped.Length && budget-->0){
     if(dirty[rebase]==0)remapped[rebase]=delta.RebaseFootprint(inputs.Footprints[rebase]);
     rebase++;
    }
    return rebase==remapped.Length;
   }
   public WalkRoadProof Reuse(WalkPhysicalKey key,NativeLayerWalkDriver.End from,NativeLayerWalkDriver.End to,
     ulong seed,out int reason,out WalkRoadProof affected){
    affected=null;reason=7;int pair;
    if(dimension!=2 || !old.keys.TryGetValue(key,out pair))return null;
    var proof=old.results[pair];if(proof==null)return null;
    reason=8;if(!proof.Matches(from,to,seed))return null;
    if(dirty[pair]!=0){
     reason=dirty[pair];
     if(reason==9 && delta.PureAddition && proof.StationVerificationTicks>=0)affected=proof;
     return null;
    }
    if(remapped==null)return delta.Reuse(proof,from,to,seed,out reason);
    var footprint=remapped[pair];reason=footprint==null?7:0;
    return footprint==null?null:delta.ApplyRebased(proof,footprint);
   }
  }
 }

 static readonly bool forceFullWalk=String.Equals(Environment.GetEnvironmentVariable("CIM2_WALK_FORCE_FULL"),"1",StringComparison.Ordinal);
 static readonly string stationIndexOption=Environment.GetEnvironmentVariable("CIM2_WALK_STATION_UPDATE");
 static readonly bool stationIndexRequested=String.IsNullOrEmpty(stationIndexOption) || stationIndexOption=="A";
 static readonly string pureAddOption=Environment.GetEnvironmentVariable("CIM2_WALK_PURE_ADD_POLICY");
 static readonly bool pureAddDemand=String.IsNullOrEmpty(pureAddOption) || pureAddOption=="demand";
 sealed class WalkStationProofWork {
  readonly WalkProofGraph.NumericDeltaInput deltaInput;
  readonly WalkStationIndex.NumericDependencies dependencies;
  readonly int epoch;
  int cancelled;
  public volatile int Result;
  public volatile bool Started;
  public WalkProofGraph.Delta Delta;
  public WalkStationIndex.MarkDirty Dirty;
  public long DeltaTicks,DirtyTicks,DeltaWork,DirtyWork;
  public WalkStationProofWork(WalkProofGraph.NumericDeltaInput deltaInput,WalkStationIndex.NumericDependencies dependencies,int epoch){
   this.deltaInput=deltaInput;this.dependencies=dependencies;this.epoch=epoch;
  }
  public void Cancel(){Interlocked.Exchange(ref cancelled,1);Result=2;}
  bool Active(){return Interlocked.CompareExchange(ref cancelled,0,0)==0 && Epoch()==epoch;}
  public void Run(){
   try{
    if(!Active())return;
    Started=true;
    long started=Stopwatch.GetTimestamp();
    Delta=new WalkProofGraph.Delta(deltaInput);
    while(Active() && !Delta.Advance(1024,long.MaxValue)){}
    DeltaTicks=Stopwatch.GetTimestamp()-started;DeltaWork=Delta.Progress;
    if(!Active())return;
    started=Stopwatch.GetTimestamp();Dirty=new WalkStationIndex.MarkDirty(dependencies,Delta);
    while(Active() && !Dirty.Advance(1024,long.MaxValue)){}
    while(Active() && !Dirty.PrepareRebased(32)){}
    DirtyTicks=Stopwatch.GetTimestamp()-started;DirtyWork=Dirty.Progress;
    if(Active())Result=1;
   }catch(Exception){Cancel();}
   finally{if(Result==0)Result=2;}
  }
 }
 static bool PrepareStationProofOnWorker(Preparation p,WalkStationIndex previous,int units,long deadline){
  if(p.StationProofWork==null){
   if(p.StationProofCapture==null){
    p.StationProofCapture=p.ProofGraph.CaptureOwnerDelta(previous.Graph);
    if(p.StationProofCapture==null){p.DeltaReady=p.DirtyReady=true;p.RuntimeRoadClassification=1;return true;}
   }
   if(!p.StationProofCapture.Advance(units,deadline))return false;
   p.StationProofWork=new WalkStationProofWork(p.StationProofCapture.Input,previous.FreezeNumericDependencies(),p.Epoch);
   p.StationProofCapture=null;
   p.StationProofQueueSince=Stopwatch.GetTimestamp();
  }
  var work=p.StationProofWork;
  if(!p.StationProofQueued && work.Result==0){
   p.StationProofQueued=TrySubmitRuntimeWork(p.Epoch,2,work.Run,work.Cancel);
   if(!p.StationProofQueued && Stopwatch.GetTimestamp()-p.StationProofQueueSince>=Stopwatch.Frequency/2)work.Cancel();
  }
  if(p.StationProofQueued && !work.Started && Stopwatch.GetTimestamp()-p.StationProofQueueSince>=2*Stopwatch.Frequency)work.Cancel();
  int result=work.Result;if(result==0)return false;
  var trace=p.RebuildTrace;
  if(result==1){
   work.Delta.AttachOwnerGraphs(previous.Graph,p.ProofGraph);work.Dirty.AttachOwnerIndex(previous);
   p.ProofDelta=work.Delta;p.DirtyStation=work.Dirty;
   if(trace!=null){Interlocked.Exchange(ref trace.DeltaWork,work.DeltaWork);Interlocked.Exchange(ref trace.DirtyWork,work.DirtyWork);}
  }else CountWalkIncremental(12);
  p.RuntimeRoadClassification=result==1 && work.Delta.PureAddition && p.ReusedStationLayout && !p.InheritedActiveRoadEdit && p.RuntimeSubjectEdited==0?2:1;
  p.RuntimeRoadDemandOnly=p.RuntimeRoadClassification==2 && pureAddDemand;
  p.DeltaReady=p.DirtyReady=true;
  p.StationProofWork=null;
  return true;
 }
 static readonly long[] incrementalWalkCounts=new long[14];
 static void CountWalkIncremental(int index){Interlocked.Increment(ref incrementalWalkCounts[index]);}
 public static long[] GetWalkIncrementalDiagnostics(){
  var values=new long[incrementalWalkCounts.Length];
  for(int i=0;i<values.Length;i++)values[i]=Interlocked.Read(ref incrementalWalkCounts[i]);
  values[0]=Epoch();values[1]=forceFullWalk?1:0;return values;
 }
 public static long[] GetWalkStationDependencyDiagnostics(){
  lock(gate){
   var p=current;var index=p==null?null:p.Index;
   return new long[]{Epoch(),stationIndexRequested?1:0,p==null?Pending:InspectStatus(p,p.State),
    index==null?0:index.ProofCount,index==null?0:index.Graph.LogicalBytes,index==null?0:index.IndexBytes,
    index==null?0:index.FootprintBytes,index==null?0:index.DirtyKeys,index==null?0:index.Reused,
    Interlocked.Read(ref incrementalWalkCounts[11]),index==null?0:index.NewKeys,p==null?0:p.RemovedKeys};
  }
 }
 static bool PrepareStationProofs(Preparation p,int units,long deadline){
  if(p.Offline || !stationIndexRequested || !LoadingRoadContract.Available || !CanOptimizeWalkOnline() ||
     p.ProofUnavailable || p.Index!=null)return true;
  var trace=p.RebuildTrace;
  try{
   if(p.ProofGraph==null || !p.ProofGraph.Ready){
    long mark=StartStationPhase(trace,2);
    try{
     if(p.ProofGraph==null)p.ProofGraph=new WalkProofGraph(p.State,p.Epoch,RuntimeWalkEditFenced(p) && runtimeWalkWorkersRequested);
     if(!p.ProofGraph.Advance(units,deadline))return false;
    }finally{
     if(trace!=null && p.ProofGraph!=null)Interlocked.Exchange(ref trace.GraphWork,p.ProofGraph.Progress);
     FinishStationPhase(trace,2,mark);
    }
   }
   if(!p.ProofGraph.Ready){p.ProofGraph=null;p.ProofUnavailable=true;CountWalkIncremental(12);return true;}
   var previous=p.PreviousIndex;
   if(!forceFullWalk && previous!=null && !p.DeltaReady && !p.LoadingOwner){
    StartStationPhase(trace,3);
    if(!PrepareStationProofOnWorker(p,previous,units,deadline))return false;
   }
   if(!forceFullWalk && previous!=null && !p.DeltaReady){
    long mark=StartStationPhase(trace,3);
    try{
     if(p.ProofDelta==null)p.ProofDelta=p.ProofGraph.Compare(previous.Graph);
     if(p.ProofDelta!=null && !p.ProofDelta.Advance(units,deadline))return false;
     p.DeltaReady=true;
    }finally{
     if(trace!=null && p.ProofDelta!=null)Interlocked.Exchange(ref trace.DeltaWork,p.ProofDelta.Progress);
     FinishStationPhase(trace,3,mark);
    }
   }
   if(p.ProofDelta!=null && !p.DirtyReady){
    long mark=StartStationPhase(trace,4);
    try{
     if(p.DirtyStation==null)p.DirtyStation=previous.Compare(p.ProofDelta);
     if(!p.DirtyStation.Advance(units,deadline))return false;
     p.DirtyReady=true;
    }finally{
     if(trace!=null && p.DirtyStation!=null)Interlocked.Exchange(ref trace.DirtyWork,p.DirtyStation.Progress);
     FinishStationPhase(trace,4,mark);
    }
   }
   lock(gate){
    if(!CanCommitWalk(p,false)){CountWalkIncremental(11);return false;}
    int pairs=p.Topology.Alight.Length;
    p.Index=new WalkStationIndex(p.ProofGraph,pairs,p.Epoch,RuntimeWalkEditFenced(p));p.Queue.ProofGraph=p.ProofGraph;
    Interlocked.Exchange(ref incrementalWalkCounts[2],previous==null?0:previous.Count);
    Interlocked.Exchange(ref incrementalWalkCounts[3],pairs);
   }
   return true;
  }catch(Exception){
   p.ProofUnavailable=true;p.ProofGraph=null;p.Index=null;p.ProofDelta=null;p.DirtyStation=null;
   CountWalkIncremental(12);return true;
  }
 }
}
