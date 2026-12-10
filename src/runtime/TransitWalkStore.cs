using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;

public static partial class CIM2WalkTiming {
 internal enum WalkPreparation { Pending, Ready, Retired, Failed }

 internal sealed class WalkDistanceSnapshot {
  internal const int ContinuousSlot=-2,UnroutableSlot=-3;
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
  public uint PairLength(int pair){return doubled[pair];}
  public uint To(int node,int slot){return Read(outgoing,node,slot);}
  public uint From(int node,int slot){return Read(incoming,node,slot);}
 }

 internal sealed class WalkDistanceGeneration {
  readonly object gate=new object(),world;
  readonly int revision;
  readonly int[][] outgoing,incoming;
  readonly uint[] doubled,nativeContinuous;
  readonly bool[] resolved;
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
  bool FinishPair(int pair,uint value){
   lock(gate){
    if(state!=WalkPreparation.Pending)return false;
    if(resolved[pair]){
     if(doubled[pair]!=value)throw new InvalidOperationException("conflicting result in one revision");
     return false;
    }
    doubled[pair]=value;resolved[pair]=true;unresolved--;return true;
   }
  }
  public bool IsPending{get{lock(gate){return state==WalkPreparation.Pending;}}}
  public bool Publish(){
   lock(gate){
    if(state!=WalkPreparation.Pending || unresolved!=0)return false;
    published=new WalkDistanceSnapshot(outgoing,incoming,doubled,nativeContinuous);
    state=WalkPreparation.Ready;return true;
   }
  }
  public WalkPreparation Prepare(object currentWorld,int currentRevision,out WalkDistanceSnapshot snapshot){
   lock(gate){
    snapshot=null;
    if(!Object.ReferenceEquals(world,currentWorld) || revision!=currentRevision)return WalkPreparation.Retired;
    if(state==WalkPreparation.Ready)snapshot=published;
    return state;
   }
  }
  public void Retire(){lock(gate){state=WalkPreparation.Retired;published=null;}}
  public void Fail(){lock(gate){if(state==WalkPreparation.Pending)state=WalkPreparation.Failed;}}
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
  readonly Dictionary<Arc,int> balance=new Dictionary<Arc,int>();
  readonly Dictionary<Pair,int> physical=new Dictionary<Pair,int>();
  readonly List<uint> continuous=new List<uint>();
  readonly Dictionary<uint,int> continuousSlots=new Dictionary<uint,int>();
  readonly List<IStopData> alight=new List<IStopData>(),board=new List<IStopData>();
  readonly List<TransportPathSegment> nodes=new List<TransportPathSegment>();
  readonly Dictionary<LineData,bool> seen=new Dictionary<LineData,bool>();
  readonly object world;
  readonly int revision;
  LineData line;int node,slot,phase,side,edge;
  int[][] outgoing,incoming;
  public WalkDistanceGeneration Generation{get;private set;}
  public IStopData[] Alight{get;private set;}
  public IStopData[] Board{get;private set;}
  public int NativeSlots{get;private set;}
  public bool Failed{get;private set;}
  public WalkTopologyPreparation(GameState state,int revision){
   world=state;this.revision=revision;line=state.m_transportManager.m_firstLine;
   if(line==null){Next();Next();}
  }
  void Next(){
   if(phase==0){
    if(line==null){outgoing=new int[nodes.Count][];incoming=new int[nodes.Count][];phase++;return;}
    if(slot==0){if(seen.ContainsKey(line)){Failed=true;return;}seen[line]=true;}
    var stops=line.m_stops;
    if(stops==null || slot==stops.Length){line=line.m_nextLine;slot=0;return;}
    var entry=stops[slot++];var n=entry==null?null:entry.m_segment;
    if(n!=null && !Index.ContainsKey(n)){Index.Add(n,nodes.Count);nodes.Add(n);}
    return;
   }
   if(node==nodes.Count){
    if(balance.Count!=0){Failed=true;return;}
    // Known structural zero and non-transit slots are kept separate from routable physical pairs.
    Generation=new WalkDistanceGeneration(world,revision,outgoing,incoming,alight.Count,continuous.ToArray());
    if(alight.Count==0)Generation.Publish();
    Alight=alight.ToArray();Board=board.ToArray();phase++;return;
   }
   var current=nodes[node];var native=side==0?current.m_connectedTo:current.m_connectedFrom;
   var rows=side==0?outgoing:incoming;
   if(rows[node]==null)rows[node]=new int[native==null?0:native.Length];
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
    if(raw==0){rows[node][position]=WalkDistanceSnapshot.ContinuousSlot;return;}
    int code;
    if(!continuousSlots.TryGetValue(raw,out code)){code=-4-continuous.Count;continuousSlots.Add(raw,code);continuous.Add(raw);}
    rows[node][position]=code;return;
   }
   var from=before.m_line.m_stops;var to=after.m_line.m_stops;int i=before.m_stopIndex+1,j=after.m_stopIndex;
   if((uint)i>=(uint)from.Length || (uint)j>=(uint)to.Length || from[i]==null || to[j]==null || from[i].m_stop==null || to[j].m_stop==null){Failed=true;return;}
   var key=new Pair{From=from[i].m_stop,To=to[j].m_stop};int id;
   if(!physical.TryGetValue(key,out id)){id=alight.Count;alight.Add(key.From);board.Add(key.To);physical.Add(key,id);if(Object.ReferenceEquals(key.From,key.To))SameStop.Add(key.From,id);}
   rows[node][position]=id;
  }
  public bool Step(int entries,long deadline){
   while(entries-->0 && Generation==null && !Failed && Stopwatch.GetTimestamp()<deadline)Next();
   return Generation!=null || Failed;
  }
 }

}
