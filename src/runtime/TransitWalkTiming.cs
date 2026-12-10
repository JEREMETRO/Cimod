using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using A=PathManager.PathFindAction;
using S=PathManager.Segment;

public static partial class CIM2WalkTiming {
 const int Pending=0,Ready=1,Retired=2,Failed=3;
 sealed class Preparation {
  public GameState State;
  public int Epoch,Status;
  public bool Offline;
  public WalkQueueLease Queue;
  public WalkTopologyPreparation Topology;
  public WalkDistanceSnapshot Snapshot;
  public Dictionary<S,int> Rows;public Dictionary<IStopData,int> SameStop;
  public AccessStore Access;public WalkBuildPump Pump;
  public NativeLayerWalkDriver Driver;
 }
 static int roadEpoch;
 static volatile Preparation current;
 static readonly object gate=new object();
 static readonly Dictionary<A,GameState> awaiting=new Dictionary<A,GameState>();
 static readonly LinkedList<A> notifications=new LinkedList<A>();
 static readonly Dictionary<A,LinkedListNode<A>> notificationNodes=new Dictionary<A,LinkedListNode<A>>();
 static WalkQueueLease gameQueue;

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
  InvalidateWalkRoads();
 }
 public static void FinishStop(StopData stop,FixedVector3D position,int angle,BuildingData entrance){
  if(current!=null && (position.x!=stop.m_position.x || position.y!=stop.m_position.y || position.z!=stop.m_position.z ||
    angle!=stop.m_angle || !Object.ReferenceEquals(entrance,stop.m_entrance)))InvalidateWalkRoads();
 }
 static readonly Dictionary<PathManager.Action,PathManager> roadEdits=new Dictionary<PathManager.Action,PathManager>();
 public static void TrackRoadEdit(PathManager manager,PathManager.Action action){
  lock(gate){roadEdits[action]=manager;InvalidateWalkRoads();}
 }
 public static void EndRoadEdit(PathManager.Action action){
  lock(gate){if(roadEdits.Remove(action))InvalidateWalkRoads();}
 }
 static int Epoch(){return Interlocked.CompareExchange(ref roadEpoch,0,0);}
 public static int RoutingWalkTimingVersion(){return 2;}
 public static void InvalidateWalkRoads(){Interlocked.Increment(ref roadEpoch);}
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
  if(!Object.ReferenceEquals(p.State,state) || p.Epoch!=Epoch() || (!p.Offline && !Object.ReferenceEquals(current,p)))return Retired;
  return Interlocked.CompareExchange(ref p.Status,0,0);
 }
 static int Advance(Preparation p,int entries,int requests,int waypoints,int micros){
  int status=InspectStatus(p,p.State);if(status!=Pending)return status;
  long started=Stopwatch.GetTimestamp(),deadline=unchecked(started+Math.Max(1,(long)micros*Stopwatch.Frequency/1000000));
  if(p.Driver==null){
   if(!p.Topology.Step(entries,deadline))return Pending;
   if(p.Topology.Failed){Interlocked.Exchange(ref p.Status,Failed);return Failed;}
   var graph=p.Topology;
   if(graph.Alight.Length>0){
    p.Driver=new NativeLayerWalkDriver(p.State,graph.Alight,graph.Board,p.Queue,30000);
    p.Pump=new WalkBuildPump(graph.Generation,p.Driver,graph.Alight.Length,12);
   }
  }
  if(p.Pump!=null){
   long left=unchecked(deadline-Stopwatch.GetTimestamp());if(left<=0)return Pending;
   p.Driver.BeginTick((int)Math.Max(1,Math.Min((long)micros,left*1000000/Stopwatch.Frequency)));
   p.Pump.Tick(requests,24,waypoints);if(!p.Pump.Finished)return Pending;
  }
  WalkDistanceSnapshot snapshot;
  var ready=p.Topology.Generation.Prepare(p.State,p.Epoch,out snapshot);
  if(ready!=WalkPreparation.Ready){Interlocked.Exchange(ref p.Status,Failed);return Failed;}
  lock(gate){
   if(p.Epoch!=Epoch() || !p.Offline && !Object.ReferenceEquals(current,p))return Retired;
   p.SameStop=p.Topology.SameStop;p.Rows=p.Topology.Index;p.Snapshot=snapshot;
   p.Driver=null;p.Pump=null;p.Topology=null;
   Interlocked.Exchange(ref p.Status,Ready);
  }
  return Ready;
 }
 static void Retire(Preparation p){
  if(p==null)return;Interlocked.Exchange(ref p.Status,Retired);
  if(p.Pump!=null)p.Pump.Cancel();
  if(p.Topology!=null && p.Topology.Generation!=null)p.Topology.Generation.Retire();
 }
 public static object GameWalkHandle(GameState state){
  var p=current;return InspectStatus(p,state)==Ready?p:null;
 }
 // The simulation owns physical anchor creation, including vanilla spatial queries.
 // GameState.SimulationStep reaches this point before its paused/running branch.
 public static void Frame(GameState state){
  if(Object.ReferenceEquals(state,null) || Object.ReferenceEquals(state.m_transportManager,null))return;
  lock(gate){if(roadEdits.Count!=0)return;}
  var p=current;
  if(p==null || !Object.ReferenceEquals(p.State,state) || p.Epoch!=Epoch()){
   lock(gate){
    p=current;
    if(p!=null)Retire(p);
    if(gameQueue==null || p==null || !Object.ReferenceEquals(p.State,state))gameQueue=new WalkQueueLease(12,false);
    int epoch=Epoch();
    current=p=new Preparation{State=state,Epoch=epoch,Queue=gameQueue,Topology=new WalkTopologyPreparation(state,epoch)};
   }
  }
  if(p.Status==Pending){
   if(activeAccess.Count==0){Advance(p,512,12,4096,750);return;}
   long until=AccessDeadline();AccessFrame(p,until,false);
   long left=until-Stopwatch.GetTimestamp();
   if(left>0)Advance(p,512,12,4096,(int)Math.Max(1,Math.Min(750,left*1000000/Stopwatch.Frequency)));
  }
  else AccessFrame(p);
 }
 public static A TakeWake(GameState state,out bool valid){
  lock(gate){
   valid=false;var p=current;int status=InspectStatus(p,state);
   if(status!=Ready && status!=Failed || notifications.Count==0)return null;
   A action=notifications.First.Value;GameState expected=awaiting[action];
   notifications.RemoveFirst();notificationNodes.Remove(action);awaiting.Remove(action);
   valid=status==Ready && Object.ReferenceEquals(state,expected);return action;
  }
 }
 public static void LayerStopped(PathManager manager){
  lock(gate){
   var dead=new List<PathManager.Action>();
   foreach(var item in roadEdits)if(Object.ReferenceEquals(item.Value,manager))dead.Add(item.Key);
   foreach(var item in dead)roadEdits.Remove(item);
   var p=current;if(p!=null && Object.ReferenceEquals(p.State.m_pathManager,manager))WorldEnded(p.State);
  }
 }
 public static void WorldEnded(GameState world){
  lock(gate){
   var p=current;if(p==null || !Object.ReferenceEquals(p.State,world))return;
   Retire(p);current=null;if(gameQueue!=null)gameQueue.AfterLayerStopped();gameQueue=null;
   awaiting.Clear();notificationNodes.Clear();notifications.Clear();ClearGameAccess();
  }
 }
 public static bool Hold(GameState state,A action,out object handle){
  lock(gate){
   var p=current;if(InspectStatus(p,state)==Ready){handle=p;return false;}
   handle=null;
   if(!awaiting.ContainsKey(action)){awaiting.Add(action,state);notificationNodes.Add(action,notifications.AddLast(action));}
   return true;
  }
 }
 public static void DeferWake(GameState state,A action){
  lock(gate){if(!awaiting.ContainsKey(action)){awaiting.Add(action,state);notificationNodes.Add(action,notifications.AddLast(action));}}
 }
 public static void Forget(A action){lock(gate){LinkedListNode<A> node;if(notificationNodes.TryGetValue(action,out node)){notifications.Remove(node);notificationNodes.Remove(action);awaiting.Remove(action);}}}
 public static int Row(object handle,S node){
  var p=handle as Preparation;int row;return p==null || p.Snapshot==null || !p.Rows.TryGetValue(node,out row)?-1:row;
 }
 public static uint From(object handle,int row,int slot){var p=handle as Preparation;return row<0 || p==null || p.Snapshot==null?uint.MaxValue:p.Snapshot.From(row,slot);}
 public static uint To(object handle,int row,int slot){var p=handle as Preparation;return row<0 || p==null || p.Snapshot==null?uint.MaxValue:p.Snapshot.To(row,slot);}
 public static int TryGetPlatformWalk(object handle,IStopData stop,GameState state,out long fixedLength){
  fixedLength=0;var p=handle as Preparation;int status=InspectStatus(p,state);
  if(status!=Ready || stop==null)return status==Ready?4:status;
  int pair;if(!p.SameStop.TryGetValue(stop,out pair))return 4;
  uint value=p.Snapshot.PairLength(pair);if(value==uint.MaxValue)return 4;
  status=InspectStatus(p,state);if(status==Ready)fixedLength=value/2;return status;
 }
 public static int TryGetDirectedTransferWalk(object handle,TransportPathSegment from,TransportPathSegment to,out long fixedLength){
  fixedLength=0;var p=handle as Preparation;if(p==null)return Pending;if(from==null || to==null || from.m_line==null || to.m_line==null)return Failed;
  int status=InspectStatus(p,from.m_line.m_gameState);if(status!=Ready)return status;
  int row=Row(p,from);var links=from.m_connectedTo;
  if(row<0 || links==null)return 4;
  for(int i=0;i<links.Length;i++)if(links[i]==to){
   uint value=To(p,row,i);if(value==uint.MaxValue)return 4;status=InspectStatus(p,from.m_line.m_gameState);if(status==Ready)fixedLength=value/2;return status;
  }
  return 4;
 }
}
