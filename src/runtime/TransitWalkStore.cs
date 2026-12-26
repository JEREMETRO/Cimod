using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;

public static partial class CIM2WalkTiming {
 internal enum WalkPreparation { Pending, Ready, Retired, Failed }

 internal sealed class WalkDistanceSnapshot {
  internal const int ContinuousSlot=-2,UnroutableSlot=-3;
  // Native lengths are doubled and therefore even.
  internal static uint MissingAnchor{get{return uint.MaxValue-2;}}
  public static uint NoPath{get{return uint.MaxValue;}}
  readonly int[][] outgoing,incoming;
  readonly uint[] doubled,nativeContinuous;
  internal WalkDistanceSnapshot(int[][] outgoing,int[][] incoming,uint[] doubled,uint[] nativeContinuous){
   this.outgoing=outgoing;this.incoming=incoming;this.doubled=doubled;this.nativeContinuous=nativeContinuous;
  }
  uint Read(int[][] slots,int node,int slot){
   if((uint)node>=(uint)slots.Length)return NoPath;
   var row=slots[node];if((uint)slot>=(uint)row.Length)return NoPath;
   int id=row[slot];return id>=0?doubled[id]:id==ContinuousSlot?0U:id<=-4?nativeContinuous[-4-id]:NoPath;
  }
  public uint PairLength(int pair){return doubled[pair]==MissingAnchor?NoPath:doubled[pair];}
  internal uint PlanningLength(LocalPlanningArc arc,uint[] continuous){
   if(arc==null)return NoPath;
   if(arc.Pair<0)return arc.Pair==ContinuousSlot?0U:continuous[-4-arc.Pair];
   uint length;
   return EvaluatePlanningArc(arc,doubled,out length)==Ready?length:NoPath;
  }
  public uint To(int node,int slot){return Read(outgoing,node,slot);}
  public uint From(int node,int slot){return Read(incoming,node,slot);}
 }

 internal sealed class WalkDistanceGeneration {
  readonly object gate=new object(),world;
  readonly int revision;
  readonly int[][] outgoing,incoming;
  readonly uint[] doubled,nativeContinuous;
  readonly bool[] resolved;
  Dictionary<int,WalkRoadProof> recentAffected;
  Queue<int> priority;
  bool[] prioritized;
  int unresolved;
  WalkPreparation state=WalkPreparation.Pending;
  WalkDistanceSnapshot published;

  internal WalkDistanceGeneration(object world,int revision,int[][] outgoing,int[][] incoming,int pairs,uint[] nativeContinuous){
   this.nativeContinuous=nativeContinuous;this.world=world;this.revision=revision;this.outgoing=outgoing;this.incoming=incoming;
   doubled=new uint[pairs];resolved=new bool[pairs];unresolved=pairs;
  }
  public bool Resolve(int pair,uint physicalLength){
   if(physicalLength>uint.MaxValue/2)throw new ArgumentOutOfRangeException("physicalLength");
   return FinishPair(pair,physicalLength*2);
  }
  public bool Unreachable(int pair){return FinishPair(pair,WalkDistanceSnapshot.NoPath);}
  internal bool NoAnchor(int pair){return FinishPair(pair,WalkDistanceSnapshot.MissingAnchor);}
  bool FinishPair(int pair,uint value){
   lock(gate){
    if(state!=WalkPreparation.Pending)return false;
    if(resolved[pair]){
     if(doubled[pair]!=value)throw new InvalidOperationException("conflicting result in one revision");
     return false;
    }
    if(recentAffected!=null)recentAffected.Remove(pair);
    doubled[pair]=value;resolved[pair]=true;unresolved--;return true;
   }
  }
  internal bool RetainRecentStationDistance(int pair,WalkRoadProof proof,long now){
   lock(gate){
    if(state!=WalkPreparation.Pending || resolved[pair] || !StationProofIsRecent(proof,now))return false;
    if(recentAffected==null)recentAffected=new Dictionary<int,WalkRoadProof>();
    recentAffected[pair]=proof;
    // A read can arrive while the owner is still validating the anchors.
    // Release that wake without resolving the pair, and permit a new wake at expiry.
    if(prioritized!=null)prioritized[pair]=false;
    return true;
   }
  }
  static bool StationProofIsRecent(WalkRoadProof proof,long now){
   return proof.StationVerificationTicks>=0 && now>=proof.StationVerificationTicks &&
    now-proof.StationVerificationTicks<10*TimeSpan.TicksPerMinute;
  }
  bool TryStationValue(int pair,long now,out uint length){
   length=doubled[pair];
   if(resolved[pair])return true;
   WalkRoadProof proof;
   if(recentAffected==null || !recentAffected.TryGetValue(pair,out proof) || !StationProofIsRecent(proof,now))return false;
   length=proof.Unreachable?WalkDistanceSnapshot.NoPath:proof.FixedLength*2;
   return true;
  }
  public bool IsPending{get{lock(gate){return state==WalkPreparation.Pending;}}}
  internal bool HasUnresolvedStationPairs{get{lock(gate){return unresolved!=0;}}}
  internal int UnresolvedStationPairs{get{lock(gate){return unresolved;}}}
  internal int ReadStationSlot(object currentWorld,int currentRevision,int row,int slot,bool reverse,long now,
    out int pair,out uint length){
   pair=-1;length=0;
   lock(gate){
    if(!Object.ReferenceEquals(world,currentWorld) || revision!=currentRevision || state==WalkPreparation.Retired)return Retired;
    if(state==WalkPreparation.Failed)return Failed;
    var rows=reverse?incoming:outgoing;
    if((uint)row>=(uint)rows.Length || (uint)slot>=(uint)rows[row].Length)return Failed;
    int id=rows[row][slot];
    if(id==WalkDistanceSnapshot.ContinuousSlot)return Ready;
    if(id<=-4){length=nativeContinuous[-4-id];return Ready;}
    if(id<0)return ConfirmedStationNoPath;
    pair=id;
    uint value;
    if(!TryStationValue(id,now,out value))return Pending;
    if(value==WalkDistanceSnapshot.NoPath)return ConfirmedStationNoPath;
    if(value==WalkDistanceSnapshot.MissingAnchor)return Failed;
    length=value;return Ready;
   }
  }
  internal int ReadPlanningArc(object currentWorld,int currentRevision,LocalPlanningArc arc,long now,
    out int pair,out uint length){
   pair=-1;length=0;
   lock(gate){
    if(!Object.ReferenceEquals(world,currentWorld) || revision!=currentRevision || state==WalkPreparation.Retired)return Retired;
    if(state==WalkPreparation.Failed || arc==null)return Failed;
    if(arc.Pair<0){length=arc.Pair==WalkDistanceSnapshot.ContinuousSlot?0U:nativeContinuous[-4-arc.Pair];return Ready;}
    uint main;
    if(!TryStationValue(arc.Pair,now,out main)){pair=arc.Pair;return Pending;}
    if(UndoubleLocalDistance(main)>=(uint)Math.Max(arc.Candidate.From.Radius,arc.Candidate.To.Radius))
     return ConfirmedStationNoPath;
    if(CloserPlanningRival(arc.PreviousSource,main,true,now,ref pair) ||
       CloserPlanningRival(arc.NextSource,main,false,now,ref pair) ||
       CloserPlanningRival(arc.PreviousTarget,main,true,now,ref pair) ||
       CloserPlanningRival(arc.NextTarget,main,false,now,ref pair)){
     pair=-1;return ConfirmedStationNoPath;
    }
    if(pair>=0)return Pending;
    length=main;return Ready;
   }
  }
  bool CloserPlanningRival(int rival,uint main,bool preceding,long now,ref int pending){
   if(rival<0)return false;
   uint value;
   if(!TryStationValue(rival,now,out value)){if(pending<0)pending=rival;return false;}
   return value!=WalkDistanceSnapshot.MissingAnchor && (value<main || preceding && value==main);
  }
  internal bool IsStationPairPending(int pair,long now){
   lock(gate){
    uint value;
    return state==WalkPreparation.Pending && (uint)pair<(uint)resolved.Length && !TryStationValue(pair,now,out value);
   }
  }
  internal int ReadStationPair(object currentWorld,int currentRevision,int pair,long now,out uint length){
   length=0;
   lock(gate){
    if(!Object.ReferenceEquals(world,currentWorld) || revision!=currentRevision || state==WalkPreparation.Retired)return Retired;
    if(state==WalkPreparation.Failed || (uint)pair>=(uint)resolved.Length)return Failed;
    uint value;
    if(!TryStationValue(pair,now,out value))return Pending;
    if(value==WalkDistanceSnapshot.NoPath)return ConfirmedStationNoPath;
    if(value==WalkDistanceSnapshot.MissingAnchor)return Failed;
    length=value;return Ready;
   }
  }
  internal bool PrioritizeStationPair(int pair){
   lock(gate){
    if(state!=WalkPreparation.Pending || (uint)pair>=(uint)resolved.Length || resolved[pair])return false;
    if(priority==null){priority=new Queue<int>();prioritized=new bool[resolved.Length];}
    if(!prioritized[pair]){prioritized[pair]=true;priority.Enqueue(pair);}
    return true;
   }
  }
  internal bool TryGetStationPriority(out int pair){
   lock(gate){
    if(state==WalkPreparation.Pending && priority!=null)while(priority.Count!=0){
     pair=priority.Dequeue();if(prioritized[pair] && !resolved[pair])return true;
    }
    pair=-1;return false;
   }
  }
  public bool Publish(){
   lock(gate){
    if(state!=WalkPreparation.Pending || unresolved!=0)return false;
    published=new WalkDistanceSnapshot(outgoing,incoming,doubled,nativeContinuous);
    priority=null;prioritized=null;recentAffected=null;
    state=WalkPreparation.Ready;return true;
   }
  }
  internal bool StationPriorityRequested(int pair){
   lock(gate){return prioritized!=null && prioritized[pair];}
  }
  public WalkPreparation Prepare(object currentWorld,int currentRevision,out WalkDistanceSnapshot snapshot){
   lock(gate){
    snapshot=null;
    if(!Object.ReferenceEquals(world,currentWorld) || revision!=currentRevision)return WalkPreparation.Retired;
    if(state==WalkPreparation.Ready)snapshot=published;
    return state;
   }
  }
  public void Retire(){lock(gate){state=WalkPreparation.Retired;published=null;priority=null;prioritized=null;recentAffected=null;}}
  public void Fail(){lock(gate){if(state==WalkPreparation.Pending){state=WalkPreparation.Failed;priority=null;prioritized=null;recentAffected=null;}}}
 }

 static uint UndoubleLocalDistance(uint value){
  return value==WalkDistanceSnapshot.NoPath || value==WalkDistanceSnapshot.MissingAnchor?uint.MaxValue:value/2;
 }
 static uint DependencyLength(int pair,uint[] lengths){return pair<0?uint.MaxValue:UndoubleLocalDistance(lengths[pair]);}
 static int EvaluatePlanningArc(LocalPlanningArc arc,uint[] lengths,out uint doubled){
  uint raw;
  int status=EvaluateLocalTransfer(arc.Candidate,UndoubleLocalDistance(lengths[arc.Pair]),
    DependencyLength(arc.PreviousSource,lengths),DependencyLength(arc.NextSource,lengths),
    DependencyLength(arc.PreviousTarget,lengths),DependencyLength(arc.NextTarget,lengths),out raw);
  doubled=status==Ready?raw*2:0;
  return status;
 }

 internal sealed class LocalPlanningArc {
  internal readonly TransportPathSegment From,To;
  internal readonly LocalTransferCandidate Candidate;
  internal readonly int Pair,PreviousSource,NextSource,PreviousTarget,NextTarget;
  internal LocalPlanningArc(TransportPathSegment from,TransportPathSegment to,int code){
   From=from;To=to;Pair=code;PreviousSource=NextSource=PreviousTarget=NextTarget=-1;
  }
  internal LocalPlanningArc(LocalTransferCandidate candidate,int pair,int previousSource,int nextSource,
    int previousTarget,int nextTarget){
   Candidate=candidate;From=candidate.From.ArriveSegment;To=candidate.To.DepartSegment;Pair=pair;
   PreviousSource=previousSource;NextSource=nextSource;PreviousTarget=previousTarget;NextTarget=nextTarget;
  }
 }

 internal sealed class LocalPlanningLayout {
  static readonly LocalPlanningArc[] NoEdges=new LocalPlanningArc[0];
  static readonly PathManager.Segment[] NoSegments=new PathManager.Segment[0];
  readonly LocalPlanningArc[][] outgoing,incoming;
  readonly PathManager.Segment[][] forward,reverse;
  internal LocalPlanningLayout(int count){
   outgoing=new LocalPlanningArc[count][];incoming=new LocalPlanningArc[count][];
   forward=new PathManager.Segment[count][];reverse=new PathManager.Segment[count][];
  }
  internal void FreezeRow(int row,bool backward,List<LocalPlanningArc> arcs){
   var rows=backward?incoming:outgoing;var neighbors=backward?reverse:forward;
   if(arcs==null || arcs.Count==0){rows[row]=NoEdges;neighbors[row]=NoSegments;return;}
   rows[row]=arcs.ToArray();
   var links=new PathManager.Segment[arcs.Count];
   for(int i=0;i<arcs.Count;i++)links[i]=backward?arcs[i].From:arcs[i].To;
   neighbors[row]=links;
  }
  internal LocalPlanningArc Arc(int row,int slot,bool backward){
   var rows=backward?incoming:outgoing;
   return (uint)row<(uint)rows.Length && (uint)slot<(uint)rows[row].Length?rows[row][slot]:null;
  }
  internal PathManager.Segment[] Links(int row,bool backward){
   var rows=backward?reverse:forward;
   return (uint)row<(uint)rows.Length?rows[row]:NoSegments;
  }
 }

 // Simulator-owned, incremental mapping of raw native slots to one directed physical pair.
 internal sealed class WalkTopologyPreparation {
  struct Pair : IEquatable<Pair> {
   public IStopData From,To;
   public bool Equals(Pair other){return Object.ReferenceEquals(From,other.From) && Object.ReferenceEquals(To,other.To);}
   public override bool Equals(object other){return other is Pair && Equals((Pair)other);}
   public override int GetHashCode(){return unchecked(RuntimeHelpers.GetHashCode(From)*397^RuntimeHelpers.GetHashCode(To));}
  }
  struct Arc : IEquatable<Arc> {
   public int From,To;
   public bool Equals(Arc other){return From==other.From && To==other.To;}
   public override bool Equals(object other){return other is Arc && Equals((Arc)other);}
   public override int GetHashCode(){return unchecked(From*397^To);}
  }
  public readonly Dictionary<IStopData,int> SameStop=new Dictionary<IStopData,int>();
  public readonly Dictionary<PathManager.Segment,int> Index=new Dictionary<PathManager.Segment,int>();
  struct AccessLeg {public IStopData Board,Alight;public bool Terminal;}
  readonly List<AccessLeg> accessLegs=new List<AccessLeg>();
  internal bool TryAccessStop(PathManager.Segment segment,bool start,out IStopData stop){
   stop=null;int row;
   if(segment==null || !Index.TryGetValue(segment,out row) || (uint)row>=(uint)accessLegs.Count)return false;
   var leg=accessLegs[row];
   // Only a verified last slot has no successor by construction. A missing
   // or mismatched graph row still needs the simulator's normal check.
   if(leg.Terminal)return true;
   if(leg.Board==null || leg.Alight==null)return false;
   stop=start?leg.Board:leg.Alight;return true;
  }
  readonly Dictionary<Arc,int> balance=new Dictionary<Arc,int>();
  readonly Dictionary<Pair,int> physical=new Dictionary<Pair,int>();
  readonly List<uint> continuous=new List<uint>();
  readonly Dictionary<uint,int> continuousSlots=new Dictionary<uint,int>();
  readonly List<IStopData> alight=new List<IStopData>(),board=new List<IStopData>();
  readonly List<TransportPathSegment> nodes=new List<TransportPathSegment>();
  readonly Dictionary<LineData,bool> seen=new Dictionary<LineData,bool>();
  sealed class LineLayout {
   public readonly LineData Line;
   public readonly LineData.Stop[] Slots;
   public readonly IStopData[] Stops;
   public readonly TransportPathSegment[] Segments;
   public readonly LineData[] SegmentLines;
   public readonly int[] SegmentSlots;
   public LineLayout(LineData line,LineData.Stop[] slots){
    Line=line;Slots=slots;
    int length=slots==null?0:slots.Length;Stops=new IStopData[length];Segments=new TransportPathSegment[length];
    SegmentLines=new LineData[length];SegmentSlots=new int[length];
   }
  }
  readonly List<LineLayout> lines=new List<LineLayout>();
  readonly object world;
  readonly int revision;
  LocalTransferLayout localTransfers;
  LocalTransferCursor localCursor;
  LocalTransferPair localPair;
  List<LocalPlanningArc>[] localOutgoing,localIncoming;
  int localSource,localTarget,nativePairCount;
  public LocalPlanningLayout Planning{get;private set;}
  public float LoadingFraction{get{return phase>=3?1f:localCursor==null?0f:localCursor.LoadingFraction;}}
  public int RequiredNativePairs{get{return nativePairCount;}}
  LineData line;int node,slot,phase,side,edge;
  int[][] outgoing,incoming;
  PathManager.Segment[][] forward,reverse;
  uint[] continuousLengths;
  public PathManager.Segment[][] FrozenForward{get{return forward;}}
  public WalkDistanceGeneration Generation{get;private set;}
  public IStopData[] Alight{get;private set;}
  public IStopData[] Board{get;private set;}
  public int NativeSlots{get;private set;}
  public int Steps{get;private set;}
  public bool Failed{get;private set;}
  public WalkTopologyPreparation(GameState state,int revision):this(state,revision,false){}
  internal WalkTopologyPreparation(GameState state,int revision,bool local){
   world=state;this.revision=revision;line=state.m_transportManager.m_firstLine;
   if(local)localTransfers=new LocalTransferLayout(state);
   if(line==null){Next();Next();}
  }
  internal WalkTopologyPreparation(GameState state,int revision,WalkTopologyPreparation previous){
   world=state;this.revision=revision;phase=2;
   SameStop=previous.SameStop;Index=previous.Index;nodes=previous.nodes;lines=previous.lines;accessLegs=previous.accessLegs;
   if(previous.Planning!=null)physical=previous.physical;
   Planning=previous.Planning;nativePairCount=previous.nativePairCount;
   outgoing=previous.outgoing;incoming=previous.incoming;forward=previous.forward;reverse=previous.reverse;
   Alight=previous.Alight;Board=previous.Board;continuousLengths=previous.continuousLengths;
   NativeSlots=previous.NativeSlots;
   Generation=new WalkDistanceGeneration(world,revision,outgoing,incoming,Alight.Length,continuousLengths);
   if(Alight.Length==0)Generation.Publish();
  }
  internal void ReleaseBuildScratch(){
   seen.Clear();balance.Clear();continuousSlots.Clear();
   if(Planning==null)physical.Clear();
  }
  internal bool FindPhysicalPair(IStopData source,IStopData target,out int pair){
   return physical.TryGetValue(new Pair{From=source,To=target},out pair);
  }
  internal uint ReadPlanningLength(WalkDistanceSnapshot snapshot,int row,int slot,bool backward){
   return snapshot.PlanningLength(Planning.Arc(row,slot,backward),continuousLengths);
  }
  int RegisterPhysical(IStopData from,IStopData to){
   if(from==null || to==null)return -1;
   var key=new Pair{From=from,To=to};int id;
   if(!physical.TryGetValue(key,out id)){
    id=alight.Count;alight.Add(from);board.Add(to);physical.Add(key,id);
    if(Object.ReferenceEquals(from,to))SameStop.Add(from,id);
   }
   return id;
  }
  int RegisterDependency(LocalTransferCandidate candidate,int cell){
   var dependency=candidate.Dependency(cell);
   return RegisterPhysical(dependency.From,dependency.To);
  }
  static void AddLocalArc(List<LocalPlanningArc>[] rows,int row,LocalPlanningArc arc){
   if(rows[row]==null)rows[row]=new List<LocalPlanningArc>();
   rows[row].Add(arc);
  }
  void NextLocalTransfer(){
   if(localPair==null){
    if(!localCursor.Step(out localPair)){phase++;node=0;return;}
    localSource=localTarget=0;
    return;
   }
   LocalTransferCandidate candidate;
   bool valid=localPair.TryGetCandidate(localSource,localTarget,out candidate);
   if(++localTarget==localPair.TargetCount){
    localTarget=0;
    if(++localSource==localPair.SourceCount)localPair=null;
   }
   if(!valid)return;
   var from=candidate.From.ArriveSegment;var to=candidate.To.DepartSegment;int source,target;
   if(!Index.TryGetValue(from,out source) || !Index.TryGetValue(to,out target)){Failed=true;return;}
   int pair=RegisterPhysical(candidate.From.Point,candidate.To.Point);
   if(pair<0){Failed=true;return;}
   var arc=new LocalPlanningArc(candidate,pair,RegisterDependency(candidate,0),RegisterDependency(candidate,1),
     RegisterDependency(candidate,2),RegisterDependency(candidate,3));
   AddLocalArc(localOutgoing,source,arc);AddLocalArc(localIncoming,target,arc);
  }
  void CompleteTopology(){
   continuousLengths=continuous.ToArray();
   Generation=new WalkDistanceGeneration(world,revision,outgoing,incoming,alight.Count,continuousLengths);
   if(alight.Count==0)Generation.Publish();
   Alight=alight.ToArray();Board=board.ToArray();
  }
  void Next(){
   if(phase==2){NextLocalTransfer();return;}
   if(phase==3){
    if(node<Index.Count){Planning.FreezeRow(node,false,localOutgoing[node]);Planning.FreezeRow(node,true,localIncoming[node]);node++;return;}
    localTransfers=null;localCursor=null;localOutgoing=null;localIncoming=null;
    CompleteTopology();return;
   }
   if(phase==0){
    if(line==null){
     outgoing=new int[nodes.Count][];incoming=new int[nodes.Count][];
     forward=new PathManager.Segment[nodes.Count][];reverse=new PathManager.Segment[nodes.Count][];
     if(localTransfers!=null){
      Planning=new LocalPlanningLayout(nodes.Count);
      localOutgoing=new List<LocalPlanningArc>[nodes.Count];localIncoming=new List<LocalPlanningArc>[nodes.Count];
     }
     phase++;return;
    }
    var stops=line.m_stops;
    if(slot==0){if(seen.ContainsKey(line)){Failed=true;return;}seen[line]=true;lines.Add(new LineLayout(line,stops));}
    if(stops==null || slot==stops.Length){line=line.m_nextLine;slot=0;return;}
    var saved=lines[lines.Count-1];
    var entry=stops[slot];var n=entry==null?null:entry.m_segment;
    if(!Object.ReferenceEquals(saved.Slots,stops)){Failed=true;return;}
    saved.Segments[slot]=n;saved.Stops[slot]=entry==null?null:entry.m_stop;
    if(n!=null){saved.SegmentLines[slot]=n.m_line;saved.SegmentSlots[slot]=n.m_stopIndex;}
    if(localTransfers!=null)localTransfers.AddSlot(line,slot);
    slot++;
    if(n!=null && !Index.ContainsKey(n)){
     Index.Add(n,nodes.Count);nodes.Add(n);
     var leg=new AccessLeg();
     if(n.m_stopIndex==slot-1 && Object.ReferenceEquals(n.m_line,line)){
      if(slot==stops.Length)leg.Terminal=true;
      else if(stops[slot]!=null){leg.Board=entry.m_stop;leg.Alight=stops[slot].m_stop;}
     }
     accessLegs.Add(leg);
    }
    return;
   }
   if(node==nodes.Count){
    if(balance.Count!=0){Failed=true;return;}
    nativePairCount=alight.Count;
    if(localTransfers!=null && nodes.Count!=0){localCursor=localTransfers.CreateCursor();phase=2;return;}
    CompleteTopology();return;
   }
   var current=nodes[node];var frozen=side==0?forward:reverse;
   var rows=side==0?outgoing:incoming;
   if(rows[node]==null){
    var source=side==0?current.m_connectedTo:current.m_connectedFrom;
    frozen[node]=source==null?new PathManager.Segment[0]:(PathManager.Segment[])source.Clone();
    rows[node]=new int[frozen[node].Length];
   }
   var native=frozen[node];
   if(edge==rows[node].Length){edge=0;if(side==0)side=1;else{side=0;node++;}return;}
   int position=edge++;var other=native[position] as TransportPathSegment;
   if(other==null){rows[node][position]=WalkDistanceSnapshot.UnroutableSlot;return;}
   int otherIndex;if(!Index.TryGetValue(other,out otherIndex)){Failed=true;return;}
   var before=side==0?current:other;var after=side==0?other:current;
   var arc=new Arc{From=side==0?node:otherIndex,To=side==0?otherIndex:node};int count;balance.TryGetValue(arc,out count);
   count+=side==0?1:-1;if(count==0)balance.Remove(arc);else balance[arc]=count;
   if(side==0)NativeSlots++;
   if(before.m_line==after.m_line && before.m_stopIndex+1==after.m_stopIndex){
    uint raw=side==0?current.GetConnectionLengthTo(position):current.GetConnectionLengthFrom(position);
    int code=WalkDistanceSnapshot.ContinuousSlot;
    if(raw!=0 && !continuousSlots.TryGetValue(raw,out code)){
     code=-4-continuous.Count;continuousSlots.Add(raw,code);continuous.Add(raw);
    }
    rows[node][position]=code;
    if(Planning!=null)AddLocalArc(side==0?localOutgoing:localIncoming,node,new LocalPlanningArc(before,after,code));
    return;
   }
   var from=before.m_line.m_stops;var to=after.m_line.m_stops;int i=before.m_stopIndex+1,j=after.m_stopIndex;
   if((uint)i>=(uint)from.Length || (uint)j>=(uint)to.Length || from[i]==null || to[j]==null || from[i].m_stop==null || to[j].m_stop==null){Failed=true;return;}
   rows[node][position]=RegisterPhysical(from[i].m_stop,to[j].m_stop);
  }
  public bool Step(int entries,long deadline){
   while(entries-->0 && Generation==null && !Failed && Stopwatch.GetTimestamp()<deadline){Next();Steps++;}
   return Generation!=null || Failed;
  }
  internal sealed class LayoutCheck {
   readonly WalkTopologyPreparation old;
   readonly TransportManager manager;
   int line,slot,row,side,edge;
   public int Steps{get;private set;}
   public bool Failed{get;private set;}
   public bool Ready{get;private set;}
   public LayoutCheck(WalkTopologyPreparation old,TransportManager manager){this.old=old;this.manager=manager;}
   internal bool Advance(int budget,long deadline){
    while(!Ready && !Failed && budget-->0 && Stopwatch.GetTimestamp()<deadline){Next();Steps++;}
    return Ready || Failed;
   }
   void Next(){
    if(line<old.lines.Count){
     var saved=old.lines[line];var native=saved.Line;
     var head=line==0?manager.m_firstLine:old.lines[line-1].Line.m_nextLine;
     if(!Object.ReferenceEquals(head,native) || !Object.ReferenceEquals(saved.Slots,native.m_stops)){
      Failed=true;return;
     }
     if(slot==saved.Stops.Length){line++;slot=0;return;}
     var entry=saved.Slots[slot];
     var segment=entry==null?null:entry.m_segment;
     if(!Object.ReferenceEquals(saved.Stops[slot],entry==null?null:entry.m_stop) ||
        !Object.ReferenceEquals(saved.Segments[slot],segment) || segment!=null &&
        (!Object.ReferenceEquals(saved.SegmentLines[slot],segment.m_line) || saved.SegmentSlots[slot]!=segment.m_stopIndex))Failed=true;
     slot++;return;
    }
    if(line==old.lines.Count){
     var extra=line==0?manager.m_firstLine:old.lines[line-1].Line.m_nextLine;
     if(extra!=null){Failed=true;return;}
     line++;
    }
    if(row==old.nodes.Count){Ready=true;return;}
    var node=old.nodes[row];var links=side==0?node.m_connectedTo:node.m_connectedFrom;
    var expected=side==0?old.forward[row]:old.reverse[row];
    if((links==null?0:links.Length)!=expected.Length){Failed=true;return;}
    if(edge==expected.Length){edge=0;if(side==0)side=1;else{side=0;row++;}return;}
    if(!Object.ReferenceEquals(links[edge],expected[edge])){Failed=true;return;}
    int code=(side==0?old.outgoing[row]:old.incoming[row])[edge];
    var connected=links[edge] as TransportPathSegment;
    if(connected!=null){
     var prior=side==0?node:connected;var later=side==0?connected:node;
     bool continuous=prior.m_line==later.m_line && prior.m_stopIndex+1==later.m_stopIndex;
     if(continuous!=(code==WalkDistanceSnapshot.ContinuousSlot || code<=-4)){Failed=true;return;}
     if(continuous){
      uint raw=side==0?node.GetConnectionLengthTo(edge):node.GetConnectionLengthFrom(edge);
      if(raw!=(code<=-4?old.continuousLengths[-4-code]:0)){Failed=true;return;}
     }
    }
    edge++;
   }
  }
 }

}
