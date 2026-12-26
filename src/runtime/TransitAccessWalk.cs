using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using A=PathManager.PathFindAction;
using S=PathManager.Segment;
using Item=PathManager.PathFindAction.SegmentItem;

public static partial class CIM2WalkTiming {
 const int DisconnectedAccess=4, NativeTerminalCompletion=7, UnsupportedAccess=8, NoOriginAnchor=9;
 const int BuildingNoAnchor=1, ConfirmedNoWalk=2;
 static readonly bool OptimizeAccessWait=typeof(PathManager).Assembly.GetType("CIM2SimulationParallel",false)!=null;
 delegate bool WalkMultiplayerGate();
 static readonly WalkMultiplayerGate WalkIsMultiplayer=FindWalkMultiplayerGate();
 static WalkMultiplayerGate FindWalkMultiplayerGate(){
  // A signed walk-only installation supplies the same session gate without timed workers.
  var layer=typeof(PathManager).Assembly.GetType("PathManager+Layer",false);
  var method=layer==null?null:layer.GetMethod("CIM2_ParallelMultiplayer",
   System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic);
  return method==null?null:(WalkMultiplayerGate)Delegate.CreateDelegate(typeof(WalkMultiplayerGate),method,false);
 }
 static bool CanOptimizeWalkOnline(){return WalkIsMultiplayer!=null && !WalkIsMultiplayer();}
 // Created before enqueue. The original arrays are immutable input, even across an epoch retry.
 sealed class AccessBinding {
  public BuildingData Origin,Destination; public int Citizen; public ulong Seed;
  public Item[] Starts,Ends; public AccessRequest Request;
  public AccessSnapshot Snapshot;
  public long QueueOrder,FirstQueuedTicks,Deadline=long.MaxValue;
 }
 // TickIdle owns live door selection. The routing worker sees only frozen
 // positions, normalized stop slots and the committed distance tables.
 sealed class AccessSnapshot {
  public BuildingWalkJob Table;
  public BuildingPose Origin,Destination;
  public BuildingObject FromPrefab,ToPrefab;
 }
 static bool CanReadPublishedAccess(BuildingWalkJob table,Preparation p){
  return table!=null && table.Published && p!=null && Object.ReferenceEquals(table.World,p) &&
   Object.ReferenceEquals(table,buildingWalk) && !p.Offline && !p.LoadingOwner && !p.RuntimeRoadDemandOnly &&
   p.PlanningTopology!=null && BuildingAccessAEnabled() && !ForceNativeAccessFull(p) &&
   !WalkMutationPending() && InspectStatus(p,p.State)==Ready && !IsBuildingAccessAProofPending(p);
 }
 static AccessSnapshot CapturePublishedAccess(AccessBinding b){
  var p=current;var table=buildingWalk;
  if(b.Seed!=BuildingWalkSeed || b.Starts==null || b.Ends==null ||
     b.Starts.Length>256 || b.Ends.Length>256-b.Starts.Length ||
     !CanReadPublishedAccess(table,p) || !NativeAnchorShadowVerified ||
     b.Origin==null || b.Destination==null ||
     !Object.ReferenceEquals(b.Origin.m_gameState,p.State) || !Object.ReferenceEquals(b.Destination.m_gameState,p.State) ||
     !NativeDoorMethodMatches(b.Origin,typeof(BuildingData)) ||
     !NativeDoorMethodMatches(b.Destination,typeof(BuildingData)))return null;
  return new AccessSnapshot{Table=table,Origin=new BuildingPose(b.Origin,b.Citizen),
   Destination=new BuildingPose(b.Destination,b.Citizen),
   FromPrefab=b.Origin.m_prefabObject,ToPrefab=b.Destination.m_prefabObject};
 }
 // A negative anchor records a native door lookup which actually failed.
 // Unfinished or unsupported measurements always take the ordinary queue.
 static Measurement PublishedAccessMeasurement(bool start,int door,uint doubled){
  if(door<0)return new Measurement{Status=start?NoOriginAnchor:NativeTerminalCompletion,Reason=BuildingNoAnchor};
  if(doubled==uint.MaxValue)return start?new Measurement{Status=DisconnectedAccess}:
   new Measurement{Status=NativeTerminalCompletion,Reason=ConfirmedNoWalk};
  if(doubled>int.MaxValue || (doubled&1)!=0)return null;
  return new Measurement{Status=Ready,Length=doubled/2};
 }
 struct BuildingPose {
  public FixedVector3D Position,Door; public int Angle; public uint RegisteredId;
  public BuildingPose(BuildingData b,int citizen){
   Position=b.m_position;Angle=b.m_angle;RegisteredId=b.m_objectID;
   ulong seed=FixedMath.CalculateSeed(citizen);Door=b.GetDoorPosition(ref seed);
  }
  public bool Matches(BuildingData b,int citizen){
   if(b==null || (RegisteredId!=0 && b.m_objectID!=RegisteredId) ||
      b.m_angle!=Angle || !SamePoint(Position,b.m_position))return false;
   ulong seed=FixedMath.CalculateSeed(citizen);return SamePoint(Door,b.GetDoorPosition(ref seed));
  }
 }
 static bool SamePoint(FixedVector3D a,FixedVector3D b){return a.x==b.x && a.y==b.y && a.z==b.z;}
 struct EndpointKey:IEquatable<EndpointKey> {
  public S A,B;public int OffsetA,OffsetB,LaneA,LaneB,X,Y,Z;public bool HasDoor;
  public EndpointKey(NativeLayerWalkDriver.End e){
   A=e.A;B=e.B;OffsetA=e.OffsetA;OffsetB=e.OffsetB;LaneA=e.LaneA;LaneB=e.LaneB;HasDoor=e.HasDoor;
   X=e.Door.x;Y=e.Door.y;Z=e.Door.z;
  }
  public bool Equals(EndpointKey other){
   return Object.ReferenceEquals(A,other.A) && Object.ReferenceEquals(B,other.B) && OffsetA==other.OffsetA && OffsetB==other.OffsetB &&
    LaneA==other.LaneA && LaneB==other.LaneB && HasDoor==other.HasDoor && X==other.X && Y==other.Y && Z==other.Z;
  }
  public override bool Equals(object o){return o is EndpointKey && Equals((EndpointKey)o);}
  public override int GetHashCode(){unchecked{
   int hash=A==null?0:System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(A);
   hash=hash*397^(B==null?0:System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(B));
   return ((((((hash*397^OffsetA)*397^OffsetB)*397^LaneA)*397^LaneB)*397^X)*397^Y)*397^Z;
  }}
 }
 struct AccessKey:IEquatable<AccessKey> {
  public EndpointKey From,To;public ulong Seed;
  public bool Equals(AccessKey other){return Seed==other.Seed && From.Equals(other.From) && To.Equals(other.To);}
  public override bool Equals(object value){return value is AccessKey && Equals((AccessKey)value);}
  public override int GetHashCode(){unchecked{return (From.GetHashCode()*397^To.GetHashCode())*397^Seed.GetHashCode();}}
 }
 sealed class Measurement {
  public AccessKey Key;public object Ticket;public int Status,Reason,Consumers;public uint Length;
  public FixedVector3D[] Trace;public LinkedListNode<Measurement> Cached;
  public bool SparseTicket,ProactiveBuilding,RealBuildingDemand,StageGrace,StageUnverified;
  public int BuildingMissSample=-1;
 }
 // Only the simulator owns page mutations. Allocate pages and bucket slots on demand.
 // Four slots per bucket bound lookup, growth and replacement work on a single visit.
 sealed class SparseAccessDistances {
  const int Ways=4, BucketCount=65536, BucketsPerPage=256;
  const int SlotBytes=128, ArrayBytes=32;
  const int PageBytes=BucketsPerPage*8+ArrayBytes, DirectoryBytes=BucketCount/BucketsPerPage*8+64;
  struct Slot {
   public AccessKey Key;public long LastUsed;public int Status;public uint Length;
  }
  readonly Slot[][][] pages=new Slot[BucketCount/BucketsPerPage][][];
  long clock;
  public volatile int Count,Bytes=DirectoryBytes;
  static int Bucket(AccessKey key){unchecked{
   uint hash=(uint)key.GetHashCode();hash^=hash>>16;hash*=0x7feb352dU;hash^=hash>>15;
   return (int)(hash&(BucketCount-1));
  }}
  public bool Find(AccessKey key,out int status,out uint length){
   int bucket=Bucket(key);var page=pages[bucket/BucketsPerPage];
   var slots=page==null?null:page[bucket%BucketsPerPage];
   if(slots!=null)for(int i=0;i<slots.Length;i++){
    if(!slots[i].Key.Equals(key))continue;
    slots[i].LastUsed=++clock;status=slots[i].Status;length=slots[i].Length;return true;
   }
   status=0;length=0;return false;
  }
  public bool Save(AccessKey key,int status,uint length){
   int bucket=Bucket(key),pageIndex=bucket/BucketsPerPage,bucketIndex=bucket%BucketsPerPage;
   var page=pages[pageIndex];
   if(page==null){pages[pageIndex]=page=new Slot[BucketsPerPage][];Bytes+=PageBytes;}
   var slots=page[bucketIndex];
   var entry=new Slot{Key=key,Status=status,Length=length,LastUsed=++clock};
   if(slots==null){
    page[bucketIndex]=new Slot[]{entry};Bytes+=ArrayBytes+SlotBytes;Count++;return false;
   }
   int oldest=0;
   for(int i=0;i<slots.Length;i++){
    if(slots[i].Key.Equals(key)){slots[i]=entry;return false;}
    if(slots[i].LastUsed<slots[oldest].LastUsed)oldest=i;
   }
   if(slots.Length==Ways){slots[oldest]=entry;return true;}
   var growing=new Slot[slots.Length+1];
   Array.Copy(slots,growing,slots.Length);growing[slots.Length]=entry;
   page[bucketIndex]=growing;Bytes+=SlotBytes;Count++;return false;
  }
 }
 static long accessDistanceLookups,accessDistanceHits,accessDistanceJoins,accessDistanceMisses;
 static long accessDistanceCompleted,accessDistanceNoPath,accessDistanceFailed,accessDistanceEvicted;
 static long accessDistanceRetired,accessDistanceDiscarded,accessDistancePeakBytes,accessDistanceAbandoned;
 sealed class AccessStore {
  public readonly Dictionary<AccessKey,Measurement> Pairs=new Dictionary<AccessKey,Measurement>();
  public readonly LinkedList<Measurement> Recent=new LinkedList<Measurement>();
  readonly bool reuseCacheNodes;
  readonly Preparation world;
  NativeAccessVersionCache updates;
  readonly bool forceFull;
  public volatile SparseAccessDistances Distances;
  public NativeLayerWalkDriver Driver;public int TracePoints;
  public AccessStore(Preparation p){
   world=p;
   forceFull=ForceNativeAccessFull(p);
   if(UseNativeAccessUpdate(p))updates=new NativeAccessVersionCache(p);
   Driver=new NativeLayerWalkDriver(p.State,new IStopData[0],new IStopData[0],p.Queue,30000);
   Driver.SetRuntimeRoad(p.RuntimeRoad);
   reuseCacheNodes=!p.Offline && OptimizeAccessWait;
   if(!p.Offline && !forceFull && updates==null && CanOptimizeWalkOnline())Distances=new SparseAccessDistances();
  }
  public void RetireDistances(){
   updates=null;
   var distances=Distances;if(distances==null)return;
   Distances=null;Interlocked.Add(ref accessDistanceRetired,distances.Count);
  }
  public Measurement Acquire(AccessKey key,NativeLayerWalkDriver.End from,NativeLayerWalkDriver.End to,ulong seed,bool offline){
   return AcquireWithContext(key,from,to,seed,offline,null,null,false);
  }
  public Measurement AcquireWithContext(AccessKey key,NativeLayerWalkDriver.End from,NativeLayerWalkDriver.End to,ulong seed,bool offline,BuildingData building,IStopData stop,bool leaving){
   return AcquireBuildingMeasurement(key,from,to,seed,offline,building,stop,leaving,false);
  }
  public Measurement AcquireProactive(AccessKey key,NativeLayerWalkDriver.End from,NativeLayerWalkDriver.End to,ulong seed){
   return AcquireBuildingMeasurement(key,from,to,seed,false,null,null,false,true);
  }
  Measurement AcquireBuildingMeasurement(AccessKey key,NativeLayerWalkDriver.End from,NativeLayerWalkDriver.End to,ulong seed,bool offline,
    BuildingData building,IStopData stop,bool leaving,bool proactive){
   Driver.SetRuntimeRoad(world.RuntimeRoad);
   if(forceFull){
    Interlocked.Increment(ref nativeAccessForceQueries);
    return new Measurement{Key=key,Ticket=Driver.AccessTicket(from,to,seed,offline),Consumers=1};
   }
   var distances=Distances;var update=updates;Measurement m;
   if(update!=null)Interlocked.Increment(ref nativeAccessLookups);
   if(distances!=null)Interlocked.Increment(ref accessDistanceLookups);
   if(Pairs.TryGetValue(key,out m)){
    if(!proactive && !m.RealBuildingDemand){
     m.RealBuildingDemand=true;
     if(m.ProactiveBuilding && m.Ticket!=null){
      Driver.PrioritizeRuntimeTicket(m.Ticket);Interlocked.Increment(ref buildingProactivePrioritized);
     }
    }
    if(update!=null)Interlocked.Increment(ref nativeAccessJoined);
    if(m.Cached!=null)Cache(m);
    if(distances!=null){
     if(m.Cached==null)Interlocked.Increment(ref accessDistanceJoins);
     else Interlocked.Increment(ref accessDistanceHits);
    }
   }else{
    int status=Pending;uint length=0;bool grace=false;
    if(ReadLocalBuildingAccess(world,building,key,out status,out length) ||
       (update!=null?update.TryRead(key,out status,out length):
        distances!=null && (ReadBuildingWalk(world,key,out status,out length) || distances.Find(key,out status,out length) ||
         !proactive && (TryReadProvenBuildingAccess(world,key,from,to,out status,out length) ||
          (grace=ReadRecentBuildingAccess(world,building,key,out status,out length)))))){
     if(update==null)Interlocked.Increment(ref accessDistanceHits);
     m=new Measurement{Key=key,Status=status,Length=length,StageGrace=grace,StageUnverified=update!=null};
    }else{
     if(update!=null)Interlocked.Increment(ref nativeAccessFirstNative);
     if(distances!=null)Interlocked.Increment(ref accessDistanceMisses);
     m=new Measurement{Key=key,Ticket=Driver.AccessTicket(from,to,seed,offline,true,!proactive),
      SparseTicket=distances!=null || update!=null,ProactiveBuilding=proactive,RealBuildingDemand=!proactive};
     if(!offline && BuildingAccessAEnabled())Driver.EnableBuildingProofReceipt(m.Ticket);
     if(proactive)Interlocked.Increment(ref buildingProactiveNative);
     if(building!=null && (distances!=null || update!=null))
      m.BuildingMissSample=NoteBuildingWalkMiss(world,key,building,stop,leaving,update!=null && update.AgeRejected?6:ExplainBuildingWalkMiss(world,key));
     Pairs.Add(key,m);
    }
   }
   m.Consumers++;return m;
  }
  public void Complete(Measurement m,bool publish){
   FinishBuildingWalkMiss(world,m.BuildingMissSample,publish?m.Status:Retired);
   if(forceFull)return;
   var update=updates;
   if(update!=null){Pairs.Remove(m.Key);update.Save(m,publish);return;}
   var distances=Distances;
   if(!m.SparseTicket){if(m.Status!=Failed)Cache(m);else Pairs.Remove(m.Key);return;}
   Pairs.Remove(m.Key);
   Interlocked.Increment(ref accessDistanceCompleted);
   if(m.Status==Failed){Interlocked.Increment(ref accessDistanceFailed);return;}
   if(m.Status==DisconnectedAccess)Interlocked.Increment(ref accessDistanceNoPath);
   if(!publish || distances==null){Interlocked.Increment(ref accessDistanceDiscarded);return;}
   if(distances.Save(m.Key,m.Status,m.Length))Interlocked.Increment(ref accessDistanceEvicted);
   if(distances.Bytes>Interlocked.Read(ref accessDistancePeakBytes))
    Interlocked.Exchange(ref accessDistancePeakBytes,distances.Bytes);
  }
  public void Release(Measurement m){
   if(m==null)return;
   if(--m.Consumers==0 && m.Ticket!=null){
    if(m.SparseTicket)Interlocked.Increment(ref accessDistanceAbandoned);
    FinishBuildingWalkMiss(world,m.BuildingMissSample,Retired);
    Driver.Release(m.Ticket);m.Ticket=null;Pairs.Remove(m.Key);
   }
  }
  public void Cache(Measurement m){
   if(m.Cached!=null){
    Recent.Remove(m.Cached);
    if(reuseCacheNodes){Recent.AddLast(m.Cached);return;}
   }else TracePoints+=m.Trace==null?0:m.Trace.Length;
   m.Cached=Recent.AddLast(m);
   while(Recent.Count>2048 || TracePoints>131072){
    var first=Recent.First.Value;Recent.RemoveFirst();first.Cached=null;Pairs.Remove(first.Key);
    TracePoints-=first.Trace==null?0:first.Trace.Length;
   }
  }
 }
 sealed class AccessRequest {
  public readonly Preparation World;public readonly AccessBinding Binding;public readonly A Action;public readonly long Deadline;
  public readonly List<Item> Starts=new List<Item>(),Ends=new List<Item>();
  public readonly Dictionary<S,Measurement> StartResults=new Dictionary<S,Measurement>(),EndResults=new Dictionary<S,Measurement>();
  public readonly Dictionary<IStopData,Measurement> Boarded=new Dictionary<IStopData,Measurement>(),Alighted=new Dictionary<IStopData,Measurement>();
  public Item[] ReadyStarts,ReadyEnds;public int Index,Phase,PendingIndex=-1; public volatile int Status;
  public volatile bool Closed;public bool PosesCaptured,HasCompletion;public BuildingPose Origin,Destination;
  public IStopData Stop;public NativeLayerWalkDriver.End To,From;public ulong Seed;public Measurement Active;
  bool originAnchorKnown,destinationAnchorKnown;
  int stageEgressRevision;
  BuildingObject destinationPrefab;
  NativeLayerWalkDriver.End originAnchor,destinationAnchor;
  public AccessRequest(Preparation p,A a,AccessBinding b,long deadline){World=p;Action=a;Binding=b;Deadline=deadline;}
  // Called once before admission. Never expose partially populated offsets.
  public bool ReadPublished(AccessSnapshot snapshot){
   if(!CanReadPublishedAccess(snapshot.Table,World))return false;
   Origin=snapshot.Origin;Destination=snapshot.Destination;
   if(!snapshot.Table.ReadAccessRows(this,snapshot) || !CanReadPublishedAccess(snapshot.Table,World))return false;
   PosesCaptured=true;PublishedHit=true;
   ReadyStarts=Starts.ToArray();ReadyEnds=Ends.ToArray();
   int count=Boarded.Count+Alighted.Count;
   Interlocked.Add(ref buildingWalkHits,count);Interlocked.Add(ref accessDistanceLookups,count);
   Interlocked.Add(ref accessDistanceHits,count);
   Status=Ready;return true;
  }
  public bool ReadDirection(BuildingWalkJob table,bool start,int door){
   var slots=start?Binding.Starts:Binding.Ends;
   var measured=start?Boarded:Alighted;
   foreach(var item in slots){
    var node=item.m_segment;
    if(node==null)continue;
    IStopData stop;
    if(!World.PlanningTopology.TryAccessStop(node,start,out stop))return false;
    if(stop==null)continue; // Same no-successor slot that Advance skips.
    Measurement m;
    if(!measured.TryGetValue(stop,out m)){
     m=table.ReadAccessStop(start,door,stop);
     if(m==null)return false;
     measured.Add(stop,m);
    }
    AddMeasured(start,node,item,m);
   }
   return true;
  }
  public bool PublishedHit;
  public bool PoseValid(){return PosesCaptured && Origin.Matches(Binding.Origin,Binding.Citizen) && Destination.Matches(Binding.Destination,Binding.Citizen);}
  public void Drop(){if(Active!=null){World.Access.Release(Active);Active=null;}}
  void AddMeasured(bool start,S node,Item item,Measurement m){
   if(m.Status==NativeTerminalCompletion && start)return;
   (start?StartResults:EndResults)[node]=m;
   if(m.Status==NativeTerminalCompletion){item.m_offset=0;HasCompletion=true;}
   else{
    if(m.Status!=Ready)return;
    int twice=checked((int)m.Length*2);item.m_offset=start?-1-twice:twice;
   }
   (start?Starts:Ends).Add(item);
  }
  void CompleteSlot(bool start,S node,Item item,Measurement measurement){
   (start?Boarded:Alighted)[Stop]=measurement;AddMeasured(start,node,item,measurement);
   NextSlot();
  }
  void NextSlot(){
   Drop();Phase=0;From=To=null;Stop=null;Index++;
  }
  NativeLayerWalkDriver.End ResolveBuildingAnchor(NativeLayerWalkDriver driver,BuildingData building,
    BuildingPose pose,ref bool known,ref NativeLayerWalkDriver.End anchor){
   // The native walking lookup seeds the door from the citizen and leaves Seed untouched.
   // A moved building still takes the original lookup path until pose validation retires the request.
   if(World.Epoch!=Epoch() || !pose.Matches(building,Binding.Citizen))
    return driver.BuildingAnchor(building,Binding.Citizen,ref Seed);
   if(!known){
    anchor=driver.BuildingAnchor(building,Binding.Citizen,ref Seed);
    known=true;
   }
   return anchor;
  }
  public void Advance(int waypoints,int micros){
   if(Closed || World.Epoch!=Epoch()){Drop();Status=Retired;return;}
   if(Status!=Pending)return;
   var b=Binding;
   if(b.Origin==null || b.Destination==null || b.Starts==null || b.Ends==null ||
      !Object.ReferenceEquals(b.Origin.m_gameState,World.State) || !Object.ReferenceEquals(b.Destination.m_gameState,World.State)){Status=Failed;return;}
   if(!PosesCaptured){
    Origin=new BuildingPose(b.Origin,b.Citizen);Destination=new BuildingPose(b.Destination,b.Citizen);
    if(World.RuntimeRoadDemandOnly){
     destinationPrefab=b.Destination.m_prefabObject;stageEgressRevision=World.StageEgressRevision;
    }
    PosesCaptured=true;
   }
   if(World.Access==null)World.Access=new AccessStore(World);
   var store=World.Access;var driver=store.Driver;
   if(!World.Offline && OptimizeAccessWait)driver.BeginAccessTick(micros);
   else driver.BeginTick(micros);
   while(driver.HasTime && waypoints>0){
    bool start=Index<b.Starts.Length;int slot=start?Index:Index-b.Starts.Length;
    if(!start && slot==b.Ends.Length){
     if(!PoseValid()){Status=Retired;return;}
     ReadyStarts=Starts.ToArray();ReadyEnds=Ends.ToArray();Status=Ready;return;
    }
    Item item=start?b.Starts[slot]:b.Ends[slot];var node=item.m_segment as TransportPathSegment;
    if(node==null || node.m_line==null){NextSlot();continue;}
    if(!Object.ReferenceEquals(node.m_line.m_gameState,World.State)){Status=Failed;Drop();return;}
    var stops=node.m_line.m_stops;int leg=node.m_stopIndex;
    if(stops==null || leg<0 || leg>=stops.Length-1 || stops[leg]==null || stops[leg].m_stop==null ||
       stops[leg].m_segment!=node || stops[leg+1]==null || stops[leg+1].m_stop==null){NextSlot();continue;}
    if(Phase==0){
     int i=leg+(start?0:1);
     if(stops[i].m_stop==null){NextSlot();continue;}
     Stop=stops[i].m_stop;Seed=b.Seed;
     Measurement known;
     if((start?Boarded:Alighted).TryGetValue(Stop,out known)){
      AddMeasured(start,node,item,known);NextSlot();continue;
     }
     bool noStopAnchor=false;
     To=start?driver.Anchor(Stop,true,b.Citizen,ref Seed,out noStopAnchor):
      ResolveBuildingAnchor(driver,b.Destination,Destination,ref destinationAnchorKnown,ref destinationAnchor);
     if(To==null){
      if(noStopAnchor){NextSlot();continue;}
      if(start){Status=Failed;return;}
      CompleteSlot(false,node,item,new Measurement{Status=NativeTerminalCompletion,Reason=BuildingNoAnchor});continue;
     }
     Phase=1;if(!driver.HasTime)return;
    }
    if(Phase==1){
     if(!World.Offline && BuildingAccessAEnabled() && IsBuildingAccessAProofPending(World))return;
     From=start?ResolveBuildingAnchor(driver,b.Origin,Origin,ref originAnchorKnown,ref originAnchor):
      driver.Anchor(Stop,false,b.Citizen,ref Seed);
     if(From==null){
      if(!start){Status=Failed;return;}
      CompleteSlot(true,node,item,new Measurement{Status=NoOriginAnchor,Reason=BuildingNoAnchor});continue;
     }
     var key=new AccessKey{From=new EndpointKey(From),To=new EndpointKey(To),Seed=Seed};
     Active=store.AcquireWithContext(key,From,To,Seed,World.Offline,start?b.Origin:b.Destination,Stop,!start);Phase=2;
    }
    if(Active.Status==Pending){
     int used;uint length;var progress=driver.Advance(Active.Ticket,waypoints,out used,out length);
     waypoints-=used;
     if(progress==WalkAdvance.WaitingForRoad || progress==WalkAdvance.Integrating)return;
     Active.Length=length;
     Active.Status=progress==WalkAdvance.NoPedestrianPath?DisconnectedAccess:progress==WalkAdvance.Reached && length<=int.MaxValue/2?Ready:Failed;
     if(Active.Status==Ready)Active.Trace=driver.Trace(Active.Ticket);
     bool publish=!Active.SparseTicket || (!Closed && World.Epoch==Epoch() &&
      Object.ReferenceEquals(World,current) && (start?Origin.Matches(b.Origin,b.Citizen):Destination.Matches(b.Destination,b.Citizen)));
     try{
      if(publish && !World.Offline && BuildingAccessAEnabled() &&
         (Active.Status==Ready || Active.Status==DisconnectedAccess))
       RememberBuildingAccessA(World,Active.Key,driver.GetRoadProof(Active.Ticket));
     }finally{driver.Release(Active.Ticket);Active.Ticket=null;}
     store.Complete(Active,publish);
     if(!publish){Status=Retired;Drop();return;}
    }
    if(Active.Status==Failed){Status=Failed;Drop();return;}
    // Cache the raw directed road result. Its interpretation depends on whether this is ingress or egress.
    var measured=Active;
    if(!start){
     if(World.RuntimeRoadDemandOnly)
      RememberDemandStageEgress(World,b.Destination,b.Citizen,b.Seed,Destination,destinationPrefab,stageEgressRevision,Stop,measured);
     if(measured.Status==DisconnectedAccess)measured=new Measurement{Status=NativeTerminalCompletion,Reason=ConfirmedNoWalk};
    }
    CompleteSlot(start,node,item,measured);
   }
  }
 }
 static void RetireAccessDistances(Preparation p){RetireBuildingWalk(p);if(p.Access!=null)p.Access.RetireDistances();}
 public static long[] GetAccessDistanceDiagnostics(){
  int epoch=Epoch();var p=current;var store=p==null || p.Epoch!=epoch?null:p.Access;
  var distances=store==null?null:store.Distances;
  return new long[]{epoch,Interlocked.Read(ref accessDistanceLookups),Interlocked.Read(ref accessDistanceHits),
   Interlocked.Read(ref accessDistanceJoins),Interlocked.Read(ref accessDistanceMisses),
   Interlocked.Read(ref accessDistanceCompleted),Interlocked.Read(ref accessDistanceNoPath),
   Interlocked.Read(ref accessDistanceFailed),Interlocked.Read(ref accessDistanceEvicted),
   Interlocked.Read(ref accessDistanceRetired),Interlocked.Read(ref accessDistanceDiscarded),
   distances==null?0:distances.Count,distances==null?0:distances.Bytes,Interlocked.Read(ref accessDistancePeakBytes),
   Interlocked.Read(ref accessDistanceAbandoned)};
 }
 static List<AccessRequest> pendingAccess=new List<AccessRequest>();
 // All heap mutations are under gate. A request may retain its sequence after a graph rebuild.
 static void PlacePending(int index,AccessRequest request){
  pendingAccess[index]=request;request.PendingIndex=index;
 }
 static void RepositionPending(int index,AccessRequest request){
  long order=request.Binding.QueueOrder;
  while(index>0){
   int parent=(index-1)/2;if(pendingAccess[parent].Binding.QueueOrder<=order)break;
   PlacePending(index,pendingAccess[parent]);index=parent;
  }
  while(index<pendingAccess.Count/2){
   int child=index*2+1;
   if(child+1<pendingAccess.Count && pendingAccess[child+1].Binding.QueueOrder<pendingAccess[child].Binding.QueueOrder)child++;
   if(pendingAccess[child].Binding.QueueOrder>=order)break;
   PlacePending(index,pendingAccess[child]);index=child;
  }
  PlacePending(index,request);
 }
 static void AddPending(AccessRequest request){
  int index=pendingAccess.Count;pendingAccess.Add(request);RepositionPending(index,request);
  pendingAccessCount=pendingAccess.Count;
 }
 static void RemovePending(AccessRequest request){
  int index=request.PendingIndex,last=pendingAccess.Count-1;
  if(index<0 || index>last || !Object.ReferenceEquals(request,pendingAccess[index]))return;
  var tail=pendingAccess[last];pendingAccess.RemoveAt(last);request.PendingIndex=-1;
  if(index<last)RepositionPending(index,tail);
  pendingAccessCount=pendingAccess.Count;
 }
 static long nextAccessOrder;
 static readonly Queue<AccessRequest> activeAccess=new Queue<AccessRequest>();
 const int AccessVisitsPerFrame=128, ActiveAccessLimit=256, AccessRefillBeforeVisits=16;
 static volatile int pendingAccessCount;
 public static void BindAccessEndpoints(A action,BuildingData origin,BuildingData destination,int citizen,ulong seed){
  if(action==null)return;
  var b=new AccessBinding{Origin=origin,Destination=destination,Citizen=citizen,Seed=seed,Starts=action.m_startSegments,Ends=action.m_endSegments};
  action.CIM2_AccessWalk=b;
  b.Snapshot=CapturePublishedAccess(b);
 }
 public static object BeginOfflineAccessWalk(object walk,A action,BuildingData origin,BuildingData destination,int citizen,ulong seed){
  var p=walk as Preparation;if(p==null || !p.Offline || action==null)return null;
  var binding=new AccessBinding{Origin=origin,Destination=destination,Citizen=citizen,Seed=seed,Starts=action.m_startSegments,Ends=action.m_endSegments};
  return new AccessRequest(p,action,binding,long.MaxValue);
 }
 static int AccessState(AccessRequest r){
  if(r==null)return Failed;
  if(r.Closed)return Retired;var status=RoadAccessStatus(r.World);return status==Ready?r.Status:status;
 }
 public static int StepOfflineAccessWalk(object access,int waypoints,int microseconds){
  var r=access as AccessRequest;if(r==null || !r.World.Offline || waypoints<1 || microseconds<1)return Failed;
  if(AccessState(r)==Pending && InspectStatus(r.World,r.World.State)==Ready)StepAccess(r,waypoints,microseconds);
  return AccessState(r);
 }
 static void StepAccess(AccessRequest r,int waypoints,int micros){
  try{r.Advance(waypoints,micros);}catch{r.Drop();r.Status=Failed;}
 }
 public static void EndOfflineAccessWalk(object access){var r=access as AccessRequest;if(r!=null && r.World.Offline){r.Closed=true;r.Drop();}}
 public static int GetAccessWalkTrace(object access,bool start,S node,out uint distance,out FixedVector3D[] points){
  distance=0;int kind,reason;long length;
  int status=GetAccessSegmentV4(access,start,node,out kind,out reason,out length,out points);
  if(status==NoOriginAnchor)return 4;
  if(status!=Ready)return status;
  if(kind==2)return UnsupportedAccess;
  distance=(uint)length;return Ready;
 }
 public static int GetAccessSegmentV4(object access,bool start,S node,out int kind,out int reason,out long distance,out FixedVector3D[] points){
  kind=reason=0;distance=-1;points=null;var r=access as AccessRequest;int status=AccessState(r);if(status!=Ready)return status;
  if(!r.World.Offline || !r.PoseValid())return Retired;
  Measurement m;if(node==null || !(start?r.StartResults:r.EndResults).TryGetValue(node,out m))return 4;
  if(m.Status==NativeTerminalCompletion){kind=2;reason=m.Reason;return Ready;}
  if(m.Status==NoOriginAnchor){reason=m.Reason;return NoOriginAnchor;}
  if(m.Status!=Ready)return m.Status==DisconnectedAccess?6:Failed;
  kind=1;distance=m.Length;points=m.Trace==null?null:(FixedVector3D[])m.Trace.Clone();return Ready;
 }
 public static bool AccessHasCompletion(object access,S terminal){
  var r=access as AccessRequest;
  if(r==null || !r.HasCompletion)return false;
  if(terminal==null)return true;
  Measurement m;return r.EndResults.TryGetValue(terminal,out m) && m.Status==NativeTerminalCompletion;
 }
 public static int AccessView(object walk,object access,A action,out Item[] starts,out Item[] ends){
  starts=ends=null;var r=access as AccessRequest;
  if(r==null || !Object.ReferenceEquals(r.World,walk) || !Object.ReferenceEquals(r.Action,action))return Failed;
  int status=AccessState(r);if(status!=Ready)return status;
  if(r.World.Offline && !r.PoseValid())return Retired;
  starts=r.ReadyStarts;ends=r.ReadyEnds;return Ready;
 }
 // The worker never takes anchors or executes a pedestrian request. Only the simulation frame advances it.
 public static int GameAccessView(object walk,A action,out Item[] starts,out Item[] ends){
  return GameAccessViewWithDeadline(walk,action,long.MaxValue,out starts,out ends);
 }
 public static int GameAccessViewWithDeadline(object walk,A action,long deadline,out Item[] starts,out Item[] ends){
  starts=ends=null;var b=action.CIM2_AccessWalk as AccessBinding;
  if(b==null){starts=action.m_startSegments;ends=action.m_endSegments;return Ready;} // Old caller explicitly supplied offsets.
  var p=walk as Preparation;if(p==null || p.Offline)return Failed;
  lock(gate){
   if(RoadAccessStatus(p)!=Ready)return Retired;
   var r=b.Request;
   if(r==null || r.Closed || !Object.ReferenceEquals(r.World,p) || r.Status==Retired){
    CloseGameAccess(r);
    if(b.QueueOrder==0){
     b.QueueOrder=++nextAccessOrder;b.FirstQueuedTicks=p.State.m_simulationTime.Ticks;
    }
    b.Deadline=Math.Min(b.Deadline,deadline);
    var snapshot=b.Snapshot;b.Snapshot=null;
    r=new AccessRequest(p,action,b,b.Deadline);
    if(snapshot!=null && r.ReadPublished(snapshot)){
     b.Request=r;
     return AccessView(p,r,action,out starts,out ends);
    }
    if(snapshot!=null)r=new AccessRequest(p,action,b,b.Deadline);
    b.Request=r;AddPending(r);
   }
   return AccessView(p,r,action,out starts,out ends);
  }
 }
 public static bool GameAccessCurrent(A action){
  var b=action.CIM2_AccessWalk as AccessBinding;if(b==null)return true;
  var r=b.Request;if(AccessState(r)!=Ready)return false;
  if(r.PoseValid())return true;r.Status=Retired;return false;
 }
 public static object CaptureGameAccessReceipt(A action){
  return action==null?null:action.CIM2_AccessWalk as AccessBinding;
 }
 public static bool GameAccessReceiptCurrent(object receipt,BuildingData origin,BuildingData destination){
  if(receipt==null)return true;
  var binding=receipt as AccessBinding;
  if(binding==null || !Object.ReferenceEquals(binding.Origin,origin) ||
     !Object.ReferenceEquals(binding.Destination,destination))return false;
  var request=binding.Request;
  return request==null || !request.PosesCaptured || request.PoseValid();
 }
 public static void ForgetAccess(A action){
  if(action==null)return;
  lock(gate){var b=action.CIM2_AccessWalk as AccessBinding;if(b!=null)CloseGameAccess(b.Request);action.CIM2_AccessWalk=null;}
 }
 static void CloseGameAccess(AccessRequest r){
  if(r==null)return;r.Closed=true;
  RemovePending(r);
 }
 static void NotifyAccess(AccessRequest r){
  if(!r.Closed)QueueAccessWake(r.World.State,r.Action,false);
 }
 static bool AccessExpired(AccessRequest r,Preparation p,long ticks){
  return r.Closed || !Object.ReferenceEquals(r.World,p) || RoadAccessStatus(p)!=Ready || ticks>=r.Deadline;
 }
 // Called after native layers have stopped. Waiters have never acquired a ticket.
 static void ClearGameAccess(){
  pendingAccess=new List<AccessRequest>();pendingAccessCount=0;nextAccessOrder=0;
  while(activeAccess.Count!=0){var r=activeAccess.Dequeue();r.Closed=true;r.Drop();r.Status=Retired;}
  accessFrameWorld=null;accessCredits=0;Interlocked.Exchange(ref accessSliceLimitHits,0);
 }
 static long AccessDeadline(){return Stopwatch.GetTimestamp()+Math.Max(1,Stopwatch.Frequency*750/1000000);}
 // One slice keeps the original wall-clock cap. Simulation steps replenish work,
 // so faster game clocks do not impose the former one-frame visit ceiling.
 const int AccessCreditLimit=AccessVisitsPerFrame*8;
 static uint lastAccessFrame;
 static GameState accessFrameWorld;
 static int accessCredits;
 static long accessSliceLimitHits;
 public static int AccessVisitCredit {get{return accessCredits;}}
 public static long AccessSliceLimitHits {get{return Interlocked.Read(ref accessSliceLimitHits);}}
 public static long AccessOldestQueuedTicks(){
  lock(gate){
   return pendingAccess.Count==0?0:pendingAccess[0].Binding.FirstQueuedTicks;
  }
 }
 static void RecordAccessSteps(GameState state){
  uint frame=state.m_simulationFrame;
  uint elapsed=Object.ReferenceEquals(state,accessFrameWorld)?unchecked(frame-lastAccessFrame):1;
  accessFrameWorld=state;lastAccessFrame=frame;
  if(pendingAccessCount==0 && activeAccess.Count==0){accessCredits=AccessVisitsPerFrame;return;}
  int added=(int)Math.Min(8U,elapsed)*AccessVisitsPerFrame;
  accessCredits=Math.Min(AccessCreditLimit,accessCredits+added);
 }
 static void AccessFrame(Preparation p,bool rebuildTurn){
  if(pendingAccessCount==0 && activeAccess.Count==0){
   AdvanceBuildingWalkFromFrame(p,AccessDeadline());return;
  }
  // While paused, keep the original preparation slice without banking credit.
  int budget=Math.Max(AccessVisitsPerFrame,accessCredits);
  long until=AccessDeadline();
  // A small periodic share prevents graph maintenance from waiting forever
  // behind a busy live queue. Existing native road leases keep priority.
  if(rebuildTurn)AdvanceBuildingWalkFromFrame(p,until-Math.Max(1,Stopwatch.Frequency*550/1000000));
  int spent=AccessFrame(p,until,true,budget);
  accessCredits=Math.Max(0,accessCredits-spent);
  if(Stopwatch.GetTimestamp()>=until && (pendingAccessCount!=0 || activeAccess.Count!=0))
   Interlocked.Increment(ref accessSliceLimitHits);
  if(pendingAccessCount==0 && !rebuildTurn)AdvanceBuildingWalkFromFrame(p,until);
 }
 static int AdmitAccess(Preparation p,long until,long ticks,int limit,bool retire,ref int visits){
  int processed=0;
  while(processed<limit && pendingAccessCount!=0 && Stopwatch.GetTimestamp()<until){
   lock(gate){
    if(activeAccess.Count>=ActiveAccessLimit || pendingAccess.Count==0)break;
    var r=pendingAccess[0];bool expired=AccessExpired(r,p,ticks);
    if(expired && (!retire || visits==0))break;
    RemovePending(r);processed++;
    if(expired){r.Status=Retired;NotifyAccess(r);visits--;}
    else activeAccess.Enqueue(r);
   }
  }
  return processed;
 }
 static int AccessFrame(Preparation p,long until,bool admit,int budget){
  int visits=budget,admissions=budget;long ticks=p.State.m_simulationTime.Ticks;
  if(p.Access!=null && p.Access.Distances!=null && !CanOptimizeWalkOnline())RetireAccessDistances(p);
  // The simulator owns this lease. Defer the sweep to the first live visit.
  if(OptimizeAccessWait && RoadAccessStatus(p)==Ready)p.Queue.StartAccessFrame();
  if(admit){
   // Refill live slots even when visits consume the entire deadline. A backlog
   // of expired waiters can only use time left after existing active work.
   bool starting=activeAccess.Count==0;
   admissions-=AdmitAccess(p,until,ticks,starting?admissions:AccessRefillBeforeVisits,starting,ref visits);
  }
  // Active requests stay on the owner thread. A requeued request cannot be visited twice.
  int snapshot;lock(gate){snapshot=Math.Min(visits,activeAccess.Count);}
  while(snapshot-->0){
   long left=until-Stopwatch.GetTimestamp();if(left<=0)break;
   AccessRequest r;lock(gate){if(activeAccess.Count==0)break;r=activeAccess.Dequeue();}
   visits--;
   if(AccessExpired(r,p,ticks)){r.Drop();r.Status=Retired;}
   else StepAccess(r,256,(int)Math.Max(1,Math.Min(750,left*1000000/Stopwatch.Frequency)));
   bool requeued;
   lock(gate){
    requeued=r.Status==Pending && !r.Closed && Object.ReferenceEquals(p,current);
    if(requeued)activeAccess.Enqueue(r);
    else if(Object.ReferenceEquals(p,current))NotifyAccess(r);
   }
   if(!requeued)r.Drop();
  }
  if(admit)AdmitAccess(p,until,ticks,admissions,true,ref visits);
  return budget-visits;
 }
}
