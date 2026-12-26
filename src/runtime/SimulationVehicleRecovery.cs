using System;
using System.Collections;
using System.Threading;

// The simulation owner is the only writer of vehicle state. The road worker
// executes an ordinary layer-zero path action and only publishes completion.
public static class CIM2VehicleRecovery {
 public const int Version=2;
 public static long Ticks,Checks,Candidates,Queries,Applied,Expired,Rejected,Rollbacks,Resumed;
 const uint Checkpoint=1024,QueryFrames=128,MovementFrames=256;
 const int ScanWork=128,MinimumStop=8000,MaxLines=4096,MaxFleet=8192,MaxStops=4096,MaxBodies=32,MaxCandidates=256,MaxSegments=256;
 const ulong MaxRouteLength=2048000;

 static int generation;
 static object querySlot;
 static Scan scan;
 static Attempt pending;
 static Movement movement;
 static WeakReference checkpointWorld;
 static uint checkpointFrame;

 sealed class Pick {
  internal LineData Line;
  internal LineData.Vehicle Run;
  internal int Slot;
  internal ulong Key;
 }
 sealed class Scan {
  internal GameState World;
  internal PathManager Manager;
  internal PathManager.Layer Layer;
  internal uint Frame;
  internal int Generation,Lines,Slot;
  internal LineData Line;
  internal LineData.Vehicle[] Fleet;
  internal Attempt Prepared;
  internal readonly ArrayList Picks=new ArrayList();
  internal readonly Hashtable Keys=new Hashtable();
  internal int Shift=56,Rank,Cursor;
  internal ulong Prefix,Mask;
  internal readonly int[] Buckets=new int[256];
 }
 sealed class Body {
  internal VehicleData Vehicle,Leader;
  internal VehicleData.FrameData First,Second;
  internal RoadPathSegment FirstSegment,SecondSegment;
 }
 sealed class Attempt {
  internal GameState World;
  internal PathManager Manager;
  internal Pick Pick;
  internal Query Action;
  internal int Generation,NextStop,EndLane,EndOffset,EndPos,TotalLength,Timer,Distance,Index;
  internal uint Frame;
  internal long Departure,NextDeparture,LineEdit;
  internal bool LineActive;
  internal RoadPathSegment[] OldPath;
  internal RoadPathSegment Start,End,OldNext;
  internal RoadData Current,NextRoad,EndRoad;
  internal RoadLane CurrentLane,EffectiveLane,NextLane,StopLane;
  internal RoadLaneDestination Chosen,Previous;
  internal VehicleData Reservation;
  internal IStopData Stop;
  internal Body[] Bodies;
 }
 sealed class Movement {
  internal Attempt Attempt;
  internal RoadPathSegment[] Replacement;
  internal uint Frame;
 }
 sealed class Query : PathManager.PathFindAction {
  internal const int Queued=0,Running=1,Ready=2,Failed=3,Abandoned=4;
  internal readonly PathManager.Layer Layer;
  internal int Status;
  internal Query(PathManager.Layer layer,RoadPathSegment start,RoadPathSegment end,int offset):
   base(0,102400,10,10,start,0,end,offset,0){Layer=layer;}
  internal override void Execute(PathManager.Layer layer){
   if(Interlocked.CompareExchange(ref Status,Running,Queued)!=Queued){Release(this);return;}
   try{
    base.Execute(layer);
    Interlocked.Exchange(ref Status,Ready);
   }finally{
    Interlocked.CompareExchange(ref Status,Failed,Running);
    Release(this);
   }
  }
  internal void Abandon(){Interlocked.CompareExchange(ref Status,Abandoned,Queued);}
 }

 static bool Same(object a,object b){return Object.ReferenceEquals(a,b);}
 static bool Missing(object a){return Object.ReferenceEquals(a,null);}
 static int Generation(){return Interlocked.CompareExchange(ref generation,0,0);}
 public static void Invalidate(){Interlocked.Increment(ref generation);}
 public static void RoadEdit(int layer,PathManager.Action action){
  if(layer==0&&(action is PathManager.AddSegmentAction||action is PathManager.RemoveSegmentAction||action is PathManager.UpdateSegmentAction))Invalidate();
 }
 static Query Active(){return Interlocked.CompareExchange(ref querySlot,null,null) as Query;}
 static void Release(Query query){Interlocked.CompareExchange(ref querySlot,null,query);}
 static PathManager.Layer RoadLayer(PathManager manager){
  var layers=manager.m_layers;
  return layers==null||layers.Length==0?null:layers[0];
 }
 static void ReleaseStoppedLayer(Query query,PathManager.Layer current){
  if(query==null||Same(query.Layer,current)||!Monitor.TryEnter(query.Layer.m_queueLock))return;
  try{
   if(!query.Layer.m_destroyed)return;
   // Already-running work still owns the slot. A dequeued action that has
   // not started either wins its status transition or becomes a no-op.
   query.Abandon();
   if(Interlocked.CompareExchange(ref query.Status,0,0)==Query.Abandoned)Release(query);
  }finally{Monitor.Exit(query.Layer.m_queueLock);}
 }
 static bool Road(RoadData road){return !Missing(road)&&!Missing(road.m_type)&&road.m_type.m_type==RoadType.Type.Road&&road.m_length>0;}
 static bool Lane(RoadData road,int lane){return !Missing(road)&&road.m_lanes!=null&&lane>=0&&lane<road.m_lanes.Length&&!Missing(road.m_lanes[lane]);}
 static int Effective(VehicleData.FrameData f){return f.m_targetLane<0?f.m_laneIndex:f.m_targetLane;}
 static RoadLaneDestination Connection(RoadData road,VehicleData.FrameData f,RoadData next,int nextLane){
  int lane=Effective(f);
  if(!Lane(road,lane))return null;
  RoadLaneDestination d=road.m_lanes[lane].m_destinations;
  for(int n=0;!Missing(d)&&n<MaxCandidates;n++,d=d.m_next)
   if(Same(d.m_road,next)&&d.m_lane==nextLane&&(d.m_types&RoadLane.Cars)!=0)return d;
  return null;
 }
 static bool Basic(GameState world,LineData line,LineData.Vehicle run){
  if(Missing(run)||Missing(run.m_vehicle)||run.m_waitingForPath!=-1)return false;
  VehicleData v=run.m_vehicle;
  if(!Missing(v.m_leader)||!Same(v.m_gameState,world)||v.m_errorState!=VehicleData.ErrorState.NoError||v.m_stopTimer<MinimumStop||v.m_totalLength<=0)return false;
  if(Missing(line.m_type)||line.m_type.m_trackVehicle||line.m_type.m_trolleyVehicle||line.m_type.m_waterVehicle||line.m_type.m_stopMonorailSide)return false;
  if(line.m_stops==null||line.m_stops.Length>MaxStops||run.m_nextStopIndex<0||run.m_nextStopIndex>=line.m_stops.Length||Missing(line.m_stops[run.m_nextStopIndex])||Missing(line.m_stops[run.m_nextStopIndex].m_stop))return false;
  RoadPathSegment[] path=v.m_path;
  VehicleData.FrameData f=v.m_frameData2,a=v.m_frameData1;
  if(path==null||path.Length<2||f.m_segmentIndex<0||f.m_segmentIndex>=path.Length-1||Missing(path[f.m_segmentIndex])||Missing(path[f.m_segmentIndex+1]))return false;
  RoadData road=path[f.m_segmentIndex].m_road;
  if(!Road(road)||road.m_length>=v.m_totalLength||a.m_segmentIndex!=f.m_segmentIndex||a.m_speed!=0||f.m_speed!=0)return false;
  if(!Lane(road,a.m_laneIndex)||!Lane(road,f.m_laneIndex)||!Lane(road,Effective(a))||!Lane(road,Effective(f)))return false;
  return a.m_segmentPos>=0&&f.m_segmentPos>=0&&a.m_segmentPos<=road.m_lanes[a.m_laneIndex].m_length&&f.m_segmentPos<=road.m_lanes[f.m_laneIndex].m_length;
 }
 static bool AtStop(LineData line,LineData.Vehicle run){
  for(int i=0;i<line.m_stops.Length;i++)
   if(!Missing(line.m_stops[i])&&Same(line.m_stops[i].m_stoppedVehicle,run))return true;
  return false;
 }
 static bool Collect(Scan work,ref int budget){
  while(!Missing(work.Line)&&budget>0){
   if(work.Fleet==null){
    if(work.Lines==MaxLines)throw new InvalidOperationException();
    work.Lines++;
    budget--;
    work.Fleet=work.Line.m_vehicles;
    if(work.Fleet!=null&&work.Fleet.Length>MaxFleet)throw new InvalidOperationException();
   }
   if(work.Fleet==null||work.Slot==work.Fleet.Length){
    work.Line=work.Line.m_nextLine;
    work.Fleet=null;
    work.Slot=0;
    continue;
   }
   if(budget==0)break;
   int slot=work.Slot++;
   LineData.Vehicle run=work.Fleet[slot];
   budget--;
   if(!Basic(work.World,work.Line,run))continue;
   budget=Math.Max(0,budget-work.Line.m_stops.Length);
   if(AtStop(work.Line,run))continue;
   ulong key=((ulong)work.Line.m_objectID<<32)|(uint)slot;
   if(work.Keys.ContainsKey(key))throw new InvalidOperationException();
   var pick=new Pick{Line=work.Line,Run=run,Slot=slot,Key=key};
   work.Keys.Add(key,pick);
   work.Picks.Add(pick);
   Candidates++;
  }
  return Missing(work.Line);
 }
 // Select the same order statistic as sorting (line ID, fleet slot) without
 // making the checkpoint frame do an unbounded sort of the citywide list.
 static Pick Select(Scan work,int budget){
  while(budget>0){
   while(work.Cursor<work.Picks.Count&&budget>0){
    Pick pick=(Pick)work.Picks[work.Cursor++];
    budget--;
    if((pick.Key&work.Mask)!=work.Prefix)continue;
    work.Buckets[(int)((pick.Key>>work.Shift)&255)]++;
   }
   if(work.Cursor<work.Picks.Count)return null;
   int bucket=0;
   while(work.Rank>=work.Buckets[bucket])work.Rank-=work.Buckets[bucket++];
   work.Prefix|=(ulong)bucket<<work.Shift;
   work.Mask|=255UL<<work.Shift;
   if(work.Shift==0){
    // The unique full key is still in the collection; look it up directly.
    return (Pick)work.Keys[work.Prefix];
   }
   work.Cursor=0;
   work.Shift-=8;
   Array.Clear(work.Buckets,0,work.Buckets.Length);
  }
  return null;
 }
 static bool Candidate(RoadLaneDestination d,RoadData current,RoadData originalNext,int originalLane){
  return !Missing(d)&&Road(d.m_road)&&!Same(d.m_road,current)&&!(Same(d.m_road,originalNext)&&d.m_lane==originalLane)&&Lane(d.m_road,d.m_lane)&&(d.m_types&RoadLane.Cars)!=0;
 }
 static int Compare(RoadLaneDestination a,RoadLaneDestination b){
  if(a.m_road.m_objectID<b.m_road.m_objectID)return -1;
  if(a.m_road.m_objectID>b.m_road.m_objectID)return 1;
  return a.m_lane.CompareTo(b.m_lane);
 }
 static RoadLaneDestination Choose(VehicleData v,RoadData road,uint epoch){
  VehicleData.FrameData f=v.m_frameData2;
  RoadData oldNext=v.m_path[f.m_segmentIndex+1].m_road;
  RoadLaneDestination d=road.m_lanes[Effective(f)].m_destinations;
  RoadLaneDestination[] choices=new RoadLaneDestination[MaxCandidates];
  int count=0,n=0;
  for(;!Missing(d)&&n<MaxCandidates;n++,d=d.m_next)
   if(Candidate(d,road,oldNext,f.m_nextLaneIndex)){
    int j=count++;
    while(j>0&&Compare(choices[j-1],d)>0){choices[j]=choices[j-1];j--;}
    choices[j]=d;
   }
  return !Missing(d)||count==0?null:choices[(int)(epoch%(uint)count)];
 }
 static RoadPathSegment Segment(RoadData road,int lane){return (road.m_lanes[lane].m_typeMask&RoadLane.Forward)!=0?road.m_roadSegmentA:road.m_roadSegmentB;}
 static bool Adjacent(PathManager.Segment from,PathManager.Segment to){
  if(from.m_connectedTo==null)return false;
  for(int i=0;i<from.m_connectedTo.Length;i++)if(Same(from.m_connectedTo[i],to))return true;
  return false;
 }
 static bool FrameFits(VehicleData.FrameData f,int headIndex,RoadData current,RoadLaneDestination chosen){
  if(f.m_segmentIndex<0||f.m_segmentIndex>headIndex||f.m_speed!=0)return false;
  if(f.m_segmentIndex!=headIndex)return true;
  return Lane(current,f.m_laneIndex)&&f.m_segmentPos>=0&&f.m_segmentPos<=current.m_lanes[f.m_laneIndex].m_length&&!Missing(Connection(current,f,chosen.m_road,chosen.m_lane));
 }
 static bool FrameSame(VehicleData.FrameData a,VehicleData.FrameData b){
  return a.m_segmentIndex==b.m_segmentIndex&&a.m_segmentPos==b.m_segmentPos&&
   a.m_laneIndex==b.m_laneIndex&&a.m_targetLane==b.m_targetLane&&a.m_nextLaneIndex==b.m_nextLaneIndex&&
   a.m_prevLaneIndex==b.m_prevLaneIndex&&a.m_laneChange==b.m_laneChange&&a.m_direction==b.m_direction&&b.m_speed==0;
 }
 static bool CurrentPick(GameState world,Pick pick){
  var fleet=pick.Line.m_vehicles;
  return fleet!=null&&pick.Slot<fleet.Length&&Same(fleet[pick.Slot],pick.Run)&&
   Same(pick.Run.m_line,pick.Line)&&!Missing(pick.Run.m_vehicle)&&
   Same(pick.Run.m_vehicle.m_lineVehicle,pick.Run)&&Basic(world,pick.Line,pick.Run)&&!AtStop(pick.Line,pick.Run);
 }
 static Attempt Prepare(Scan work,Pick pick,uint candidateEpoch,uint frame){
  if(!CurrentPick(work.World,pick))return null;
  VehicleData head=pick.Run.m_vehicle;
  RoadPathSegment[] old=head.m_path;
  VehicleData.FrameData f=head.m_frameData2;
  int at=f.m_segmentIndex;
  RoadData current=old[at].m_road;
  RoadLaneDestination chosen=Choose(head,current,candidateEpoch);
  if(Missing(chosen)||!Missing(chosen.m_reserved)&&!Same(chosen.m_reserved,head))return null;
  RoadPathSegment start=Segment(chosen.m_road,chosen.m_lane);
  IStopData stop=pick.Line.m_stops[pick.Run.m_nextStopIndex].m_stop;
  RoadData endRoad=stop.GetRoad();
  if(!Road(endRoad))return null;
  int endLane=stop.GetLaneIndex(endRoad,true),endOffset=stop.GetLanePosition(endRoad,true);
  if(!Lane(endRoad,endLane)||endOffset<0||endOffset>endRoad.m_lanes[endLane].m_length)return null;
  RoadPathSegment end=Segment(endRoad,endLane);
  if(Missing(start)||Missing(end)||!Same(old[old.Length-1],end)||head.m_endLane!=endLane)return null;
  RoadLaneDestination previous=Connection(current,f,old[at+1].m_road,f.m_nextLaneIndex);
  if(Missing(previous))return null;
  var bodies=new Body[MaxBodies];
  int count=0;
  VehicleData body=head;
  for(;!Missing(body)&&count<MaxBodies;body=body.m_trailer,count++){
   var a=body.m_frameData1;
   var b=body.m_frameData2;
   if(!Same(body.m_gameState,work.World)||!Same(body.m_path,old)||!FrameFits(a,at,current,chosen)||!FrameFits(b,at,current,chosen))return null;
   bodies[count]=new Body{Vehicle=body,Leader=body.m_leader,First=a,Second=b,
    FirstSegment=old[a.m_segmentIndex],SecondSegment=old[b.m_segmentIndex]};
  }
  if(!Missing(body)||count==0)return null;
  var members=new Body[count];
  Array.Copy(bodies,members,count);
  return new Attempt{World=work.World,Manager=work.Manager,Pick=pick,Generation=work.Generation,Frame=frame,
   NextStop=pick.Run.m_nextStopIndex,Departure=pick.Run.m_departure,NextDeparture=pick.Run.m_nextDeparture,
   LineEdit=pick.Line.m_lineEditTime,LineActive=pick.Line.m_active,Stop=stop,EndLane=endLane,EndOffset=endOffset,
   EndPos=head.m_endPos,TotalLength=head.m_totalLength,Timer=head.m_stopTimer,Distance=head.m_distance,Index=at,
   OldPath=old,Start=start,End=end,OldNext=old[at+1],Current=current,NextRoad=chosen.m_road,EndRoad=endRoad,
   Chosen=chosen,Previous=previous,Reservation=previous.m_reserved,Bodies=members,
   CurrentLane=current.m_lanes[f.m_laneIndex],EffectiveLane=current.m_lanes[Effective(f)],
   NextLane=chosen.m_road.m_lanes[chosen.m_lane],StopLane=endRoad.m_lanes[endLane],
   Action=new Query(work.Layer,start,end,endOffset)};
 }
 static bool Valid(Attempt a){
  LineData.Vehicle run=a.Pick.Run;
  LineData line=a.Pick.Line;
  if(a.Generation!=Generation()||!CurrentPick(a.World,a.Pick)||line.m_lineEditTime!=a.LineEdit||
     line.m_active!=a.LineActive||run.m_departure!=a.Departure||run.m_nextDeparture!=a.NextDeparture||
     run.m_nextStopIndex!=a.NextStop||!Same(line.m_stops[a.NextStop].m_stop,a.Stop))return false;
  VehicleData head=run.m_vehicle,body=head;
  var old=a.OldPath;
  var f=head.m_frameData2;
  var chosen=a.Chosen;
  if(!Same(head.m_path,old)||head.m_totalLength!=a.TotalLength||head.m_endLane!=a.EndLane||head.m_endPos!=a.EndPos||
     head.m_stopTimer<a.Timer||head.m_distance!=a.Distance||f.m_segmentIndex!=a.Index||
     !Same(old[a.Index].m_road,a.Current)||!Same(old[a.Index+1],a.OldNext)||!Same(old[old.Length-1],a.End)||
     !Same(a.CurrentLane,a.Current.m_lanes[f.m_laneIndex])||!Same(a.EffectiveLane,a.Current.m_lanes[Effective(f)])||
     !Same(a.Previous,Connection(a.Current,f,a.OldNext.m_road,f.m_nextLaneIndex))||
     !Same(a.Reservation,a.Previous.m_reserved)||
     !Candidate(chosen,a.Current,a.OldNext.m_road,f.m_nextLaneIndex)||!Same(chosen.m_road,a.NextRoad)||
     !Same(chosen,Connection(a.Current,f,a.NextRoad,chosen.m_lane))||
     !Same(a.NextLane,a.NextRoad.m_lanes[chosen.m_lane])||!Same(a.Start,Segment(a.NextRoad,chosen.m_lane))||
     !Missing(chosen.m_reserved)&&!Same(chosen.m_reserved,head))return false;
  RoadData endRoad=a.Stop.GetRoad();
  if(!Same(endRoad,a.EndRoad)||!Road(endRoad)||!Lane(endRoad,a.EndLane)||
     !Same(a.StopLane,endRoad.m_lanes[a.EndLane])||!Same(a.End,Segment(endRoad,a.EndLane))||
     a.Stop.GetLaneIndex(endRoad,true)!=a.EndLane||a.Stop.GetLanePosition(endRoad,true)!=a.EndOffset||
     a.EndOffset>endRoad.m_lanes[a.EndLane].m_length)return false;
  foreach(Body b in a.Bodies){
   if(!Same(body,b.Vehicle)||!Same(body.m_gameState,a.World)||!Same(body.m_leader,b.Leader)||!Same(body.m_path,old)||
      !Same(old[b.First.m_segmentIndex],b.FirstSegment)||!Same(old[b.Second.m_segmentIndex],b.SecondSegment)||
      !FrameSame(b.First,body.m_frameData1)||!FrameSame(b.Second,body.m_frameData2)||
      !FrameFits(body.m_frameData1,a.Index,a.Current,chosen)||!FrameFits(body.m_frameData2,a.Index,a.Current,chosen))return false;
   body=body.m_trailer;
  }
  return Missing(body);
 }
 static bool Apply(Attempt a,uint frame){
  PathManager.Segment[] result=a.Action.m_result;
  if(result==null||result.Length==0||result.Length>MaxSegments||!Same(result[0],a.Start)||!Same(result[result.Length-1],a.End))return false;
  ulong length=0;
  for(int i=0;i<result.Length;i++){
   RoadPathSegment s=result[i] as RoadPathSegment;
   if(Missing(s)||!Road(s.m_road)||s.m_length==0)return false;
   length+=(ulong)s.m_length;
   if(length>MaxRouteLength||i+1<result.Length&&!Adjacent(s,result[i+1]))return false;
  }
  RoadPathSegment[] replacement=new RoadPathSegment[a.Index+1+result.Length];
  Array.Copy(a.OldPath,0,replacement,0,a.Index+1);
  for(int i=0;i<result.Length;i++)replacement[a.Index+1+i]=(RoadPathSegment)result[i];
  var before1=new VehicleData.FrameData[a.Bodies.Length];
  var before2=new VehicleData.FrameData[a.Bodies.Length];
  for(int i=0;i<a.Bodies.Length;i++){before1[i]=a.Bodies[i].Vehicle.m_frameData1;before2[i]=a.Bodies[i].Vehicle.m_frameData2;}
  var watch=new Movement{Attempt=a,Replacement=replacement,Frame=frame};
  var head=a.Bodies[0].Vehicle;
  RoadData current=a.Current,previousEnd=a.Previous.m_road;
  int walk1=current.m_crossWalkState1,walk2=current.m_crossWalkState2,other1=previousEnd.m_crossWalkState1,other2=previousEnd.m_crossWalkState2,oldTimer=head.m_stopTimer;
  if(a.Generation!=Generation())return false;
  try{
   head.RemoveReserved(current,a.CurrentLane,a.Previous);
   for(int i=0;i<a.Bodies.Length;i++){
    var vehicle=a.Bodies[i].Vehicle;
    var f1=before1[i];
    var f2=before2[i];
    if(f1.m_segmentIndex==a.Index)f1.m_nextLaneIndex=a.Chosen.m_lane;
    if(f2.m_segmentIndex==a.Index)f2.m_nextLaneIndex=a.Chosen.m_lane;
    vehicle.m_path=replacement;
    vehicle.m_frameData1=f1;
    vehicle.m_frameData2=f2;
   }
   head.m_stopTimer=0;
  }catch{
   for(int i=0;i<a.Bodies.Length;i++){
    var vehicle=a.Bodies[i].Vehicle;
    vehicle.m_path=a.OldPath;
    vehicle.m_frameData1=before1[i];
    vehicle.m_frameData2=before2[i];
   }
   a.Previous.m_reserved=a.Reservation;
   current.m_crossWalkState1=walk1;
   current.m_crossWalkState2=walk2;
   previousEnd.m_crossWalkState1=other1;
   previousEnd.m_crossWalkState2=other2;
   head.m_stopTimer=oldTimer;
   Rollbacks++;
   throw;
  }
  movement=watch;
  return true;
 }
 static void Watch(GameState world,uint frame){
  if(movement==null)return;
  var m=movement;
  var a=m.Attempt;
  var head=a.Bodies[0].Vehicle;
  if(!Same(a.World,world)||a.Generation!=Generation()||unchecked(frame-m.Frame)>=MovementFrames||
     !Same(head.m_lineVehicle,a.Pick.Run)||!Same(head.m_path,m.Replacement)){movement=null;return;}
  var f=head.m_frameData2;
  if(f.m_speed!=0||f.m_segmentIndex!=a.Index||f.m_segmentPos!=a.Bodies[0].Second.m_segmentPos){
   Resumed++;
   movement=null;
  }
 }
 static void Discard(){
  scan=null;
  movement=null;
  if(pending==null)return;
  pending.Action.Abandon();
  pending=null;
  Expired++;
 }
 static void Poll(GameState world,PathManager.Layer layer,uint frame){
  var a=pending;
  if(!Same(a.World,world)||!Same(a.Manager,world.m_pathManager)||!Same(a.Action.Layer,layer)||a.Generation!=Generation()||unchecked(frame-a.Frame)>=QueryFrames){
   a.Action.Abandon();
   pending=null;
   Expired++;
   return;
  }
  int status=Interlocked.CompareExchange(ref a.Action.Status,0,0);
  if(status==Query.Queued||status==Query.Running)return;
  pending=null;
  if(status==Query.Ready&&Valid(a)&&Apply(a,frame))Applied++;
  else Rejected++;
 }
 static bool Submit(Attempt a,PathManager manager,uint frame){
  var layer=a.Action.Layer;
  if(!Monitor.TryEnter(layer.m_queueLock))return false;
  try{
   if(layer.m_destroyed||!Same(RoadLayer(manager),layer)||a.Generation!=Generation())return false;
   if(Interlocked.CompareExchange(ref querySlot,a.Action,null)!=null)return false;
   a.Frame=frame;
   pending=a;
   try{
    manager.AddAction(0,a.Action); // Original queue, with its reentrant lock already held.
    Queries++;
   }catch{
    pending=null;
    a.Action.Abandon();
    // AddAction can fail before or after linking. A disposed layer will be
    // reclaimed on the next world; otherwise let the native worker drain it.
    throw;
   }
   return true;
  }finally{Monitor.Exit(layer.m_queueLock);}
 }
 static void Advance(GameState world,PathManager manager,PathManager.Layer layer,uint frame){
  if(scan!=null&&(!Same(scan.World,world)||!Same(scan.Manager,manager)||!Same(scan.Layer,layer)||
                  scan.Generation!=Generation()||unchecked(frame-scan.Frame)>=Checkpoint)){
   scan=null;
   Expired++;
  }
  if(frame%Checkpoint==0&&(checkpointWorld==null||!Same(checkpointWorld.Target,world)||checkpointFrame!=frame)){
   checkpointWorld=new WeakReference(world);
   checkpointFrame=frame;
   Checks++;
   if(Active()==null&&pending==null)
    scan=new Scan{World=world,Manager=manager,Layer=layer,Frame=frame,Generation=Generation(),Line=world.m_transportManager.m_firstLine};
  }
  var work=scan;
  if(work==null)return;
  if(work.Prepared!=null){
   if(!Valid(work.Prepared)){scan=null;Rejected++;}
   else if(Submit(work.Prepared,manager,frame))scan=null;
   return;
  }
  int budget=ScanWork;
  if(!Collect(work,ref budget))return;
  uint epoch=work.Frame/Checkpoint;
  if(work.Picks.Count==0){scan=null;return;}
  if(work.Mask==0&&work.Cursor==0)work.Rank=(int)(epoch%(uint)work.Picks.Count);
  Pick pick=Select(work,budget);
  if(pick==null)return;
  Attempt a=Prepare(work,pick,epoch/(uint)work.Picks.Count,frame);
  if(a==null){scan=null;Rejected++;}
  else if(Submit(a,manager,frame))scan=null;
  else work.Prepared=a;
 }
 public static void Tick(GameState world){
  Ticks++;
  try{
   if(Missing(world)||Missing(world.m_transportManager)||Missing(world.m_pathManager)||SessionData.m_multiPlayer){Discard();return;}
   PathManager manager=world.m_pathManager;
   PathManager.Layer layer=RoadLayer(manager);
   ReleaseStoppedLayer(Active(),layer);
   if(Missing(layer)||Missing(layer.m_queueLock)){Discard();return;}
   uint frame=world.m_simulationFrame;
   Watch(world,frame);
   if(pending!=null)Poll(world,layer,frame);
   Advance(world,manager,layer,frame);
  }catch{
   scan=null;
   Rejected++;
  }
 }
}
