using System;
using System.Collections.Generic;
using System.Threading;
using RoadAction=PathManager.PathFindAction;
using Segment=PathManager.Segment;

public static partial class CIM2WalkTiming {
 internal enum WalkAdvance { WaitingForRoad, Integrating, Reached, NoPedestrianPath, Failed }
 internal interface IWalkTimedDriver { bool HasTime{get;} }
 internal interface IWalkBuildDriver {
  // Submit only to the existing pedestrian layer. Never run a native search on the transit worker.
  object Submit(int pair);
  WalkAdvance Advance(object ticket,int waypointBudget,out int advances,out uint fixedLength);
  void Release(object ticket);
 }
 internal sealed class WalkBuildPump {
  sealed class Entry { public int Pair;public object Ticket; }
  readonly Queue<Entry> active=new Queue<Entry>();
  readonly WalkDistanceGeneration generation;
  readonly IWalkBuildDriver driver;
  readonly int pairs,capacity;
  int next;
  public bool Finished{get;private set;}
  public int Submitted{get;private set;}
  public int Waypoints{get;private set;}
  public int FailedPair{get;private set;}
  public WalkBuildPump(WalkDistanceGeneration generation,IWalkBuildDriver driver,int pairs,int capacity){
   if(pairs<0 || capacity<1)throw new ArgumentOutOfRangeException();
   this.generation=generation;this.driver=driver;this.pairs=pairs;this.capacity=capacity;FailedPair=-1;
  }
  // Simulator-owned pump. Each waiting ticket is inspected at most once per tick;
  // unfinished waypoint integration retains its scratch walker for the next slice.
  public void Tick(int submissions,int inspections,int waypointBudget){
   if(submissions<0 || inspections<0 || waypointBudget<0)throw new ArgumentOutOfRangeException();
   if(Finished)return;
   if(!generation.IsPending){Finished=true;Clear();return;}
   try{
    var timed=driver as IWalkTimedDriver;
    int visits=Math.Min(active.Count,inspections);
    while(visits-->0 && waypointBudget>0 && (timed==null || timed.HasTime)){
     inspections--;
     if(!Visit(active.Dequeue(),ref waypointBudget))return;
    }
    // Refill freed native slots in the same callback. Old waiting requests are
    // never polled twice, and both phases share the single wall-clock budget.
    while(next<pairs && submissions>0 && inspections>0 && active.Count<capacity &&
          waypointBudget>0 && (timed==null || timed.HasTime)){
     object ticket=driver.Submit(next);if(ticket==null){Abort(next);return;}
     var entry=new Entry{Pair=next++,Ticket=ticket};submissions--;inspections--;Submitted++;
     if(!Visit(entry,ref waypointBudget))return;
    }
    if(next==pairs && active.Count==0){Finished=true;if(!generation.Publish() && generation.IsPending)generation.Fail();}
   }catch{if(!Finished)Abort(next);throw;}
  }
  bool Visit(Entry entry,ref int waypointBudget){
   int used;uint distance;WalkAdvance step;
   try{step=driver.Advance(entry.Ticket,waypointBudget,out used,out distance);}
   catch{driver.Release(entry.Ticket);Abort(entry.Pair);throw;}
   if(used<0 || used>waypointBudget){driver.Release(entry.Ticket);Abort(entry.Pair);throw new InvalidOperationException("waypoint budget exceeded");}
   waypointBudget-=used;Waypoints+=used;
   if(step==WalkAdvance.WaitingForRoad || step==WalkAdvance.Integrating){active.Enqueue(entry);return true;}
   driver.Release(entry.Ticket);
   if(step==WalkAdvance.Reached)generation.Resolve(entry.Pair,distance);
   else if(step==WalkAdvance.NoPedestrianPath)generation.Unreachable(entry.Pair);
   else{Abort(entry.Pair);return false;}
   return true;
  }
  void Clear(){while(active.Count>0)driver.Release(active.Dequeue().Ticket);}
  void Abort(int pair){FailedPair=pair;Finished=true;generation.Fail();Clear();}
  public void Cancel(){if(Finished)return;Finished=true;generation.Retire();Clear();}
 }

 // One instance per world's layer, shared across retired and current generations.
 internal sealed class WalkQueueLease {
  readonly int ceiling;
  readonly List<RoadAction> inflight=new List<RoadAction>();
  public int Peak,LockMisses,SkippedAtCapacity;
  public int CompletedRoads{get;private set;}
  public bool NativeCapacityBlocked{get{return offlineWork==null && inflight.Count>=ceiling;}}
  public int Count{get{return inflight.Count;}}
  readonly Queue<RoadAction> offlineWork;
  public WalkQueueLease(int ceiling,bool offline){
   if(ceiling<1)throw new ArgumentOutOfRangeException();
   this.ceiling=ceiling;
   if(offline)offlineWork=new Queue<RoadAction>();
  }
  public RoadAction TakeOffline(){return offlineWork!=null && offlineWork.Count!=0?offlineWork.Dequeue():null;}
  public static bool Ready(RoadAction action){
   if(!Monitor.TryEnter(action,0))return false;
   try{return action.IsReady();}finally{Monitor.Exit(action);}
  }
  public void Poll(){
   for(int i=inflight.Count-1;i>=0;i--)if(Ready(inflight[i])){inflight.RemoveAt(i);CompletedRoads++;}
  }
  // Call only after the native layer shutdown has completed. Retirement alone does not cancel queued native work.
  public void AfterLayerStopped(){inflight.Clear();if(offlineWork!=null)offlineWork.Clear();}
  public int Submit(PathManager manager,RoadAction action){
   if(offlineWork!=null){
    if(inflight.Count>=ceiling){Poll();if(inflight.Count>=ceiling)return 0;}
    PathManager.CIM2_TagWalkRequest(2,action);
    offlineWork.Enqueue(action);inflight.Add(action);Peak=Math.Max(Peak,inflight.Count);return 1;
   }
   if(Object.ReferenceEquals(manager,null))return -1;
   var gate=manager.CIM2_WalkQueueGate();if(gate==null)return -1;
   if(inflight.Count>=ceiling){Poll();if(inflight.Count>=ceiling){SkippedAtCapacity++;return 0;}}
   if(!Monitor.TryEnter(gate,0)){LockMisses++;return 0;}
   try{
    if(!Object.ReferenceEquals(gate,manager.CIM2_WalkQueueGate()))return -1;
    manager.AddAction(2,action);inflight.Add(action);Peak=Math.Max(Peak,inflight.Count);return 1;
   }finally{Monitor.Exit(gate);}
  }
 }

 internal sealed class NativeLayerWalkDriver : IWalkBuildDriver,IWalkTimedDriver {
  internal sealed class End {
   public Segment A,B;public int OffsetA,OffsetB,LaneA,LaneB;
   public bool HasDoor;public FixedVector3D Door;
  }
  sealed class Ticket {
   public RoadAction Action;public End From,To;
   public bool BlockAccess;
   public List<FixedVector3D> Points;public CharacterData Walker;public FixedVector3D Last;
   public int Pair,Phase,Copied,AdmissionProgress;public long SubmittedAt,AdmissionWaitSince;public RoadPathSegment[] Path;public ulong Seed;public double Length;
  }
  readonly GameState world;
  readonly IStopData[] from,to;
  readonly WalkQueueLease queue;
  readonly long roadTimeout;
  long deadline;
  public int PeakInitMicros,ExpiredPair=-1;
  public NativeLayerWalkDriver(GameState world,IStopData[] from,IStopData[] to,WalkQueueLease queue,int timeoutMillis){
   if(Object.ReferenceEquals(world,null) || from.Length!=to.Length || timeoutMillis<1)throw new ArgumentException();
   this.world=world;this.from=from;this.to=to;this.queue=queue;
   roadTimeout=checked((long)timeoutMillis*System.Diagnostics.Stopwatch.Frequency/1000);
  }
  static long Now(){return System.Diagnostics.Stopwatch.GetTimestamp();}
  public void BeginTick(int micros){deadline=Now()+Math.Max(1,(long)micros*System.Diagnostics.Stopwatch.Frequency/1000000);queue.Poll();}
  public bool HasTime{get{return Now()<deadline;}}
  internal End Anchor(IStopData stop,bool boarding,ref ulong seed){return Anchor(stop,boarding,0,ref seed);}
  internal End Anchor(IStopData stop,bool boarding,int citizen,ref ulong seed){
   bool noRoadAnchor;return Anchor(stop,boarding,citizen,ref seed,out noRoadAnchor);
  }
  internal End Anchor(IStopData stop,bool boarding,int citizen,ref ulong seed,out bool noRoadAnchor){
   noRoadAnchor=false;
   var point=stop as StopData;if(point==null)return null;
   var road=stop.GetRoad();bool dedicated;
   if(boarding)dedicated=road!=null && road.m_type!=null && (int)road.m_type.m_type==0;
   else{
    var location=new FixedVector3D();var direction=new FixedVector3D();
    dedicated=!stop.GetCharacterPosition(out location,out direction,ref seed);
   }
   var end=new End();
   if(!dedicated){
    noRoadAnchor=!CitizenData.FindRoadPosition(world,citizen,ref seed,point,out end.A,out end.B,out end.OffsetA,out end.OffsetB,out end.LaneA,out end.LaneB,true);
    return noRoadAnchor?null:end;
   }
   if(road==null || road.m_lanes==null || road.m_walkSegmentA==null || road.m_walkSegmentB==null)return null;
   int pos=point.GetRandomPos(ref seed),walk=point.GetWaitingLaneIndex(),source=point.GetLaneIndex(road,boarding);
   if((uint)walk>=(uint)road.m_lanes.Length || (uint)source>=(uint)road.m_lanes.Length)return null;
   var lane=road.m_lanes[walk];var service=road.m_lanes[source];if(lane==null || service==null)return null;
   int offset=VehicleData.TransferSegmentPos(pos,service,lane);
   if((lane.m_typeMask&RoadLane.Backward)!=0)offset=lane.m_length-offset;
   end.A=road.m_walkSegmentA;end.B=road.m_walkSegmentB;end.OffsetA=offset;end.OffsetB=lane.m_length-offset;
   end.LaneA=end.LaneB=walk;return end;
  }
  internal End BuildingAnchor(BuildingData building,int citizen,ref ulong seed){
   if(building==null)return null;
   var e=new End();ulong doorSeed=FixedMath.CalculateSeed(citizen);
   e.HasDoor=true;e.Door=building.GetDoorPosition(ref doorSeed);
   return CitizenData.FindRoadPosition(world,citizen,ref seed,building,out e.A,out e.B,out e.OffsetA,out e.OffsetB,out e.LaneA,out e.LaneB,true)?e:null;
  }
  internal object AccessTicket(End a,End b,ulong seed,bool trace){
   return new Ticket{From=a,To=b,Seed=seed,Phase=2,BlockAccess=!trace,Points=trace?new List<FixedVector3D>():null};
  }
  internal FixedVector3D[] Trace(object ticket){var points=((Ticket)ticket).Points;return points==null?null:points.ToArray();}
  static void AddTarget(Ticket t,FixedVector3D pos){
   double x=(double)pos.x-t.Last.x,y=(double)pos.y-t.Last.y,z=(double)pos.z-t.Last.z;
   if(x!=0 || y!=0 || z!=0){t.Length+=Math.Sqrt(x*x+y*y+z*z);if(t.Points!=null)t.Points.Add(pos);}
   t.Last=pos;
  }
  public object Submit(int pair){return new Ticket{Pair=pair,Seed=1337};}
  public WalkAdvance Advance(object handle,int budget,out int used,out uint fixedLength){
   var t=(Ticket)handle;used=0;fixedLength=0;
   if(!HasTime)return WalkAdvance.Integrating;
   if(t.Phase==0){t.To=Anchor(to[t.Pair],true,ref t.Seed);if(t.To==null)return WalkAdvance.Failed;t.Phase++;if(!HasTime)return WalkAdvance.Integrating;}
   if(t.Phase==1){t.From=Anchor(from[t.Pair],false,ref t.Seed);if(t.From==null)return WalkAdvance.Failed;t.Phase++;if(!HasTime)return WalkAdvance.Integrating;}
   if(t.Phase==2){
    if(t.Action==null){var a=t.From;var b=t.To;t.Action=new RoadAction(0,102400,10,10,a.A,a.OffsetA,b.A,b.OffsetA,a.B,a.OffsetB,b.B,b.OffsetB,t.Seed);}
    int queued=queue.Submit(world.m_pathManager,t.Action);
    if(queued<0)return WalkAdvance.Failed;
    if(queued>0){t.Phase++;t.SubmittedAt=Now();}
    else if(queue.NativeCapacityBlocked){
     // Normal queueing can outlast a single road execution while other leases finish.
     long now=Now();int progress=queue.CompletedRoads;
     if(t.AdmissionWaitSince==0 || progress!=t.AdmissionProgress){t.AdmissionWaitSince=now;t.AdmissionProgress=progress;}
     else if(now-t.AdmissionWaitSince>roadTimeout){ExpiredPair=t.Pair;return WalkAdvance.Failed;}
    }
    return WalkAdvance.WaitingForRoad;
   }
   if(t.Phase==3){
    if(!WalkQueueLease.Ready(t.Action)){
     if(Now()-t.SubmittedAt>roadTimeout){ExpiredPair=t.Pair;return WalkAdvance.Failed;}
     return WalkAdvance.WaitingForRoad;
    }
    var found=t.Action.m_result;if(found==null || found.Length==0)return t.Action.CIM2_ConfirmedNoWalk()?WalkAdvance.NoPedestrianPath:WalkAdvance.Failed;
    t.Path=new RoadPathSegment[found.Length];t.Phase++;if(!HasTime)return WalkAdvance.Integrating;
   }
   if(t.Phase==4){
    var found=t.Action.m_result;
    while(t.Copied<found.Length && used<budget && HasTime){
     var part=found[t.Copied] as RoadPathSegment;if(part==null || part.m_road==null)return WalkAdvance.Failed;
     t.Path[t.Copied++]=part;used++;
    }
    if(t.Copied!=found.Length)return WalkAdvance.Integrating;
    t.Phase++;if(!HasTime || used>=budget)return WalkAdvance.Integrating;
   }
   if(t.Phase==5){
    long start=Now();var walker=new CharacterData();walker.m_gameState=world;
    if(!walker.CIM2_MeasureAddPath(t.Path,t.From.LaneA,t.From.OffsetA,t.To.LaneA,t.To.OffsetA))return WalkAdvance.Failed;
    t.Walker=walker;t.Last=t.From.HasDoor?t.From.Door:walker.m_target;
    if(t.Points!=null)t.Points.Add(t.Last);AddTarget(t,walker.m_target);t.Seed=1337;t.Phase++;
    PeakInitMicros=Math.Max(PeakInitMicros,(int)((Now()-start)*1000000/System.Diagnostics.Stopwatch.Frequency));
   }
   if(t.BlockAccess){
    while(!t.Walker.m_atDestination && used<budget && HasTime){
     int until=used+Math.Min(8,budget-used),segment=t.Walker.CIM2_GetWalkSegmentIndex();
     do{
      t.Walker.CIM2_MeasureUpdateTargetPosition(ref t.Seed);
      AddTarget(t,t.Walker.m_target);used++;
     }while(used<until && !t.Walker.m_atDestination && t.Walker.CIM2_GetWalkSegmentIndex()==segment);
    }
   }else{
    while(!t.Walker.m_atDestination && used<budget && HasTime){
     t.Walker.CIM2_MeasureUpdateTargetPosition(ref t.Seed);
     AddTarget(t,t.Walker.m_target);used++;
    }
   }
   // Finish at the building door only after confirming that this visit still has time.
   if(!t.Walker.m_atDestination || (t.BlockAccess && !HasTime))return WalkAdvance.Integrating;
   if(t.To.HasDoor)AddTarget(t,t.To.Door);
   if(t.Length>uint.MaxValue/2 || Double.IsNaN(t.Length))return WalkAdvance.Failed;
   fixedLength=(uint)Math.Round(t.Length);return WalkAdvance.Reached;
  }
  public void Release(object handle){
   var t=(Ticket)handle;t.Walker=null;t.Action=null;t.Path=null;t.From=t.To=null;
  }
 }
}
