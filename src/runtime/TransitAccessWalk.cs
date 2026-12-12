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
 // Created before enqueue. The original arrays are immutable input, even across an epoch retry.
 sealed class AccessBinding {
  public BuildingData Origin,Destination; public int Citizen; public ulong Seed;
  public Item[] Starts,Ends; public AccessRequest Request;
 }
 struct BuildingPose {
  public FixedVector3D Position,Door; public int Angle;
  public BuildingPose(BuildingData b,int citizen){
   Position=b.m_position;Angle=b.m_angle;
   ulong seed=FixedMath.CalculateSeed(citizen);Door=b.GetDoorPosition(ref seed);
  }
  public bool Matches(BuildingData b,int citizen){
   if(b==null || b.m_angle!=Angle || !SamePoint(Position,b.m_position))return false;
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
 }
 sealed class AccessStore {
  public readonly Dictionary<AccessKey,Measurement> Pairs=new Dictionary<AccessKey,Measurement>();
  public readonly LinkedList<Measurement> Recent=new LinkedList<Measurement>();
  public NativeLayerWalkDriver Driver;public int TracePoints;
  public AccessStore(Preparation p){Driver=new NativeLayerWalkDriver(p.State,new IStopData[0],new IStopData[0],p.Queue,30000);}
  public void Release(Measurement m){
   if(m==null)return;
   if(--m.Consumers==0 && m.Ticket!=null){Driver.Release(m.Ticket);m.Ticket=null;Pairs.Remove(m.Key);}
  }
  public void Cache(Measurement m){
   if(m.Cached!=null)Recent.Remove(m.Cached);
   else TracePoints+=m.Trace==null?0:m.Trace.Length;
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
  public Item[] ReadyStarts,ReadyEnds;public int Index,Phase; public volatile int Status;
  public volatile bool Closed;public bool PosesCaptured,HasCompletion;public BuildingPose Origin,Destination;
  public IStopData Stop;public NativeLayerWalkDriver.End To,From;public ulong Seed;public Measurement Active;
  bool originAnchorKnown,destinationAnchorKnown;
  NativeLayerWalkDriver.End originAnchor,destinationAnchor;
  public AccessRequest(Preparation p,A a,AccessBinding b,long deadline){World=p;Action=a;Binding=b;Deadline=deadline;}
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
   if(!PosesCaptured){Origin=new BuildingPose(b.Origin,b.Citizen);Destination=new BuildingPose(b.Destination,b.Citizen);PosesCaptured=true;}
   if(World.Access==null)World.Access=new AccessStore(World);
   var store=World.Access;var driver=store.Driver;driver.BeginTick(micros);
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
     From=start?ResolveBuildingAnchor(driver,b.Origin,Origin,ref originAnchorKnown,ref originAnchor):
      driver.Anchor(Stop,false,b.Citizen,ref Seed);
     if(From==null){
      if(!start){Status=Failed;return;}
      CompleteSlot(true,node,item,new Measurement{Status=NoOriginAnchor,Reason=BuildingNoAnchor});continue;
     }
     var key=new AccessKey{From=new EndpointKey(From),To=new EndpointKey(To),Seed=Seed};
     Measurement m;
     if(!store.Pairs.TryGetValue(key,out m)){
      m=new Measurement{Key=key,Ticket=driver.AccessTicket(From,To,Seed,World.Offline)};store.Pairs.Add(key,m);
     }else if(m.Cached!=null)store.Cache(m);
     m.Consumers++;Active=m;Phase=2;
    }
    if(Active.Status==Pending){
     int used;uint length;var progress=driver.Advance(Active.Ticket,waypoints,out used,out length);
     waypoints-=used;
     if(progress==WalkAdvance.WaitingForRoad || progress==WalkAdvance.Integrating)return;
     Active.Length=length;
     Active.Status=progress==WalkAdvance.NoPedestrianPath?DisconnectedAccess:progress==WalkAdvance.Reached && length<=int.MaxValue/2?Ready:Failed;
     if(Active.Status==Ready)Active.Trace=driver.Trace(Active.Ticket);
     driver.Release(Active.Ticket);Active.Ticket=null;
     if(Active.Status!=Failed)store.Cache(Active);else store.Pairs.Remove(Active.Key);
    }
    if(Active.Status==Failed){Status=Failed;Drop();return;}
    // Cache the raw directed road result. Its interpretation depends on whether this is ingress or egress.
    var measured=Active;
    if(!start && measured.Status==DisconnectedAccess)measured=new Measurement{Status=NativeTerminalCompletion,Reason=ConfirmedNoWalk};
    CompleteSlot(start,node,item,measured);
   }
  }
 }
 static LinkedList<AccessRequest> pendingAccess=new LinkedList<AccessRequest>();
 static Dictionary<AccessRequest,LinkedListNode<AccessRequest>> pendingAccessNodes=new Dictionary<AccessRequest,LinkedListNode<AccessRequest>>();
 static readonly Queue<AccessRequest> activeAccess=new Queue<AccessRequest>();
 const int AccessVisitsPerFrame=128, ActiveAccessLimit=256, AccessRefillBeforeVisits=16;
 static volatile int pendingAccessCount;
 public static void BindAccessEndpoints(A action,BuildingData origin,BuildingData destination,int citizen,ulong seed){
  if(action==null)return;
  action.CIM2_AccessWalk=new AccessBinding{Origin=origin,Destination=destination,Citizen=citizen,Seed=seed,Starts=action.m_startSegments,Ends=action.m_endSegments};
 }
 public static object BeginOfflineAccessWalk(object walk,A action,BuildingData origin,BuildingData destination,int citizen,ulong seed){
  var p=walk as Preparation;if(p==null || !p.Offline || action==null)return null;
  var binding=new AccessBinding{Origin=origin,Destination=destination,Citizen=citizen,Seed=seed,Starts=action.m_startSegments,Ends=action.m_endSegments};
  return new AccessRequest(p,action,binding,long.MaxValue);
 }
 static int AccessState(AccessRequest r){
  if(r==null)return Failed;
  if(r.Closed)return Retired;var status=InspectStatus(r.World,r.World.State);return status==Ready?r.Status:status;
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
   if(InspectStatus(p,p.State)!=Ready)return Retired;
   var r=b.Request;
   if(r==null || r.Closed || !Object.ReferenceEquals(r.World,p) || r.Status==Retired){
    CloseGameAccess(r);
    r=b.Request=new AccessRequest(p,action,b,deadline);
    pendingAccessNodes.Add(r,pendingAccess.AddLast(r));pendingAccessCount=pendingAccess.Count;
   }
   return AccessView(p,r,action,out starts,out ends);
  }
 }
 public static bool GameAccessCurrent(A action){
  var b=action.CIM2_AccessWalk as AccessBinding;if(b==null)return true;
  var r=b.Request;if(AccessState(r)!=Ready)return false;
  if(r.PoseValid())return true;r.Status=Retired;return false;
 }
 public static void ForgetAccess(A action){
  if(action==null)return;
  lock(gate){var b=action.CIM2_AccessWalk as AccessBinding;if(b!=null)CloseGameAccess(b.Request);action.CIM2_AccessWalk=null;}
 }
 static void CloseGameAccess(AccessRequest r){
  if(r==null)return;r.Closed=true;
  LinkedListNode<AccessRequest> node;
  if(pendingAccessNodes.TryGetValue(r,out node)){
   pendingAccess.Remove(node);pendingAccessNodes.Remove(r);pendingAccessCount=pendingAccess.Count;
  }
 }
 static void NotifyAccess(AccessRequest r){
  if(!r.Closed && !awaiting.ContainsKey(r.Action)){
   awaiting.Add(r.Action,r.World.State);notificationNodes.Add(r.Action,notifications.AddLast(r.Action));
  }
 }
 static bool AccessExpired(AccessRequest r,Preparation p,long ticks){
  return r.Closed || !Object.ReferenceEquals(r.World,p) || p.Status!=Ready || ticks>=r.Deadline;
 }
 // Called after native layers have stopped. Waiters have never acquired a ticket.
 static void ClearGameAccess(){
  pendingAccess=new LinkedList<AccessRequest>();
  pendingAccessNodes=new Dictionary<AccessRequest,LinkedListNode<AccessRequest>>();pendingAccessCount=0;
  while(activeAccess.Count!=0){var r=activeAccess.Dequeue();r.Closed=true;r.Drop();r.Status=Retired;}
 }
 static long AccessDeadline(){return Stopwatch.GetTimestamp()+Math.Max(1,Stopwatch.Frequency*750/1000000);}
 static void AccessFrame(Preparation p){
  if(pendingAccessCount!=0 || activeAccess.Count!=0)AccessFrame(p,AccessDeadline(),true);
 }
 static int AdmitAccess(Preparation p,long until,long ticks,int limit,bool retire,ref int visits){
  int processed=0;
  while(processed<limit && pendingAccessCount!=0 && Stopwatch.GetTimestamp()<until){
   lock(gate){
    if(activeAccess.Count>=ActiveAccessLimit || pendingAccess.Count==0)break;
    var r=pendingAccess.First.Value;bool expired=AccessExpired(r,p,ticks);
    if(expired && (!retire || visits==0))break;
    pendingAccess.RemoveFirst();pendingAccessNodes.Remove(r);pendingAccessCount=pendingAccess.Count;processed++;
    if(expired){r.Status=Retired;NotifyAccess(r);visits--;}
    else activeAccess.Enqueue(r);
   }
  }
  return processed;
 }
 static void AccessFrame(Preparation p,long until,bool admit){
  int visits=AccessVisitsPerFrame, admissions=AccessVisitsPerFrame;long ticks=p.State.m_simulationTime.Ticks;
  if(admit){
   // Refill live slots even when visits consume the entire deadline. A backlog
   // of expired waiters can only use time left after existing active work.
   bool starting=activeAccess.Count==0;
   admissions-=AdmitAccess(p,until,ticks,starting?admissions:AccessRefillBeforeVisits,starting,ref visits);
  }
  // Active requests stay on the owner thread. A requeued request cannot be visited twice.
  int snapshot;lock(gate){snapshot=Math.Min(visits,activeAccess.Count);}
  while(snapshot-->0){
   long left=until-Stopwatch.GetTimestamp();if(left<=0)return;
   AccessRequest r;lock(gate){if(activeAccess.Count==0)return;r=activeAccess.Dequeue();}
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
 }
}
