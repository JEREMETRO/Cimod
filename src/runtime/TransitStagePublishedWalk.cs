using System;
using System.Collections.Generic;

public static partial class CIM2WalkTiming {
 // Retired Stage v1 signatures keep verified existing IL bindable while
 // its owner is replaced. These entry points cannot start any measurement.
 public static int NearbyAlightEpoch(GameState state){return -1;}
 public static bool RegisterNearbyAlightWalk(GameState state,IStopData from,IStopData to){return false;}
 public static int TryGetNearbyAlightWalk(GameState state,IStopData from,IStopData to,out long length){
  length=-1;return Failed;
 }
 // One token binds both tables to the same committed walking generation.
 public static object PublishedStageWalkHandle(GameState state){
  var p=current;
  return StageWalkStatus(p,state)==Ready?p:null;
 }
 static int StageWalkStatus(Preparation p,GameState state){
  if(p==null)return Pending;
  if(p.Offline || WalkMutationPending())return Retired;
  int status=StationReadStatus(p,state);
  return status==Ready && PlanningLayoutKey(p)==null?Pending:status;
 }
 public static int TryGetPublishedStageTransferWalk(object handle,GameState state,TransportPathSegment from,
                                                    TransportPathSegment to,out long length){
  length=-1;var p=handle as Preparation;
  int published=StageWalkStatus(p,state);if(published!=Ready)return published;
  int pair;uint doubled;int status=TryReadLocalTransfer(handle,state,from,to,out pair,out doubled);
  published=StageWalkStatus(p,state);if(published!=Ready)return published;
  if(status!=Ready)return status;
  if(doubled==uint.MaxValue || (doubled&1)!=0)return Failed;
  length=doubled/2;return Ready;
 }
 public static int TryGetPublishedStageBuildingWalk(object handle,GameState state,BuildingData building,
                                                    int citizenId,IStopData alight,out long length){
  length=-1;var p=handle as Preparation;
  lock(gate){
   int published=StageWalkStatus(p,state);if(published!=Ready)return published;
   if(building==null || !Object.ReferenceEquals(building.m_gameState,state) || alight==null)return Failed;
   int status=ReadLocalStageEgress(p,building,citizenId,alight,out length);
   if(status>=0)return status;
   if(p.RuntimeRoadDemandOnly && p.StageEgress!=null){
    status=p.StageEgress.Read(p,building,citizenId,alight,out length);
    if(status>=0)return status;
   }
   var job=buildingWalk;
   return job==null || !Object.ReferenceEquals(job.World,p)?Pending:job.ReadStageEgress(building,citizenId,alight,out length);
  }
 }

 // Only slots in the native destination search can create receipts. Waiting
 // passengers have a read-only view, even after a retained proof expires.
 static void RememberDemandStageEgress(Preparation p,BuildingData building,int citizen,ulong seed,BuildingPose pose,
   BuildingObject prefab,int revision,IStopData stop,Measurement measured){
  if(!p.RuntimeRoadDemandOnly || p.Offline || seed!=BuildingWalkSeed || !StageOwnsWalkFrame() || measured.StageUnverified ||
     (measured.Status!=Ready && measured.Status!=DisconnectedAccess))return;
  var endpoint=measured.Key.To;
  if(!endpoint.HasDoor || pose.Door.x!=endpoint.X || pose.Door.y!=endpoint.Y || pose.Door.z!=endpoint.Z)return;
  lock(gate){
   if(p.StageEgressRevision!=revision || !CanCommitWalk(p,false) ||
      !Object.ReferenceEquals(building.m_gameState,p.State) || building.m_objectID==0 ||
      !Object.ReferenceEquals(prefab,building.m_prefabObject) || !pose.Matches(building,citizen))return;
   if(p.StageEgress==null)p.StageEgress=new DemandStageEgress();
   p.StageEgress.Remember(building,citizen,stop,measured);
  }
 }
 sealed class DemandStageEgress {
  const int BuildingLimit=2048, PerBuildingLimit=128;
  struct ReceiptKey:IEquatable<ReceiptKey> {
   public int Citizen;
   public IStopData Stop;
   public bool Equals(ReceiptKey other){return Citizen==other.Citizen && Object.ReferenceEquals(Stop,other.Stop);}
   public override bool Equals(object other){return other is ReceiptKey && Equals((ReceiptKey)other);}
   public override int GetHashCode(){return Citizen*397^System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Stop);}
  }
  struct Receipt {
   public AccessKey Key;
   public int Status;
   public uint Length;
   public bool Grace;
   public LinkedListNode<ReceiptKey> Order;
  }
  sealed class Row {
   public uint Id;
   public SubjectBuildingPose Pose;
   public LinkedListNode<BuildingData> Order;
   public readonly Dictionary<ReceiptKey,Receipt> Data=new Dictionary<ReceiptKey,Receipt>();
   public readonly LinkedList<ReceiptKey> Recent=new LinkedList<ReceiptKey>();
  }
  readonly Dictionary<BuildingData,Row> rows=new Dictionary<BuildingData,Row>();
  readonly LinkedList<BuildingData> order=new LinkedList<BuildingData>();
  public void Drop(BuildingData building){
   Row row;
   if(rows.TryGetValue(building,out row)){order.Remove(row.Order);rows.Remove(building);}
  }
  public void Remember(BuildingData building,int citizen,IStopData stop,Measurement measured){
   Row row;
   if(rows.TryGetValue(building,out row) && (row.Id!=building.m_objectID || !row.Pose.Matches(building))){
    Drop(building);row=null;
   }
   if(row==null){
    if(rows.Count==BuildingLimit)Drop(order.First.Value);
    row=new Row{Id=building.m_objectID,Pose=new SubjectBuildingPose(building),Order=order.AddLast(building)};
    rows.Add(building,row);
   }else{order.Remove(row.Order);order.AddLast(row.Order);}
   var key=new ReceiptKey{Citizen=citizen,Stop=stop};
   Receipt existing;
   if(row.Data.TryGetValue(key,out existing)){
    row.Recent.Remove(existing.Order);row.Recent.AddLast(existing.Order);
    if(measured.StageGrace && !existing.Grace && existing.Key.Equals(measured.Key))return;
   }else if(row.Data.Count==PerBuildingLimit){
    row.Data.Remove(row.Recent.First.Value);row.Recent.RemoveFirst();
   }
   row.Data[key]=new Receipt{Key=measured.Key,Status=measured.Status,Length=measured.Length,
    Grace=measured.StageGrace,Order=existing.Order??row.Recent.AddLast(key)};
  }
  public int Read(Preparation p,BuildingData building,int citizen,IStopData stop,out long length){
   length=-1;Row row;Receipt receipt;
   if(!rows.TryGetValue(building,out row) || row.Id!=building.m_objectID || !row.Pose.Matches(building) ||
      !row.Data.TryGetValue(new ReceiptKey{Citizen=citizen,Stop=stop},out receipt))return -1;
   ulong seed=FixedMath.CalculateSeed(citizen);
   var door=building.GetDoorPosition(ref seed);var endpoint=receipt.Key.To;
   if(!endpoint.HasDoor || door.x!=endpoint.X || door.y!=endpoint.Y || door.z!=endpoint.Z)return Failed;
   int status=receipt.Status;uint measured=receipt.Length;
   if(receipt.Grace && !ReadRecentBuildingAccess(p,building,receipt.Key,out status,out measured))return Pending;
   if(status==DisconnectedAccess)return ConfirmedStationNoPath;
   if(status!=Ready)return Failed;
   length=measured;return Ready;
  }
 }

 sealed partial class BuildingWalkJob {
  struct StageDoorAnchor {
   public FixedVector3D Position;
   public int Anchor;
  }
  sealed class StageBuildingRow {
   public BuildingObject Prefab;
   public FixedVector3D Position;
   public int Angle;
   public uint RegisteredId;
   public IStopData[] Stops;
   public StageDoorAnchor[] Doors;
  }
  // The collector can publish an individual completed egress while the rest
  // of this building generation is still pending. Reads share its write lock.
  readonly object buildingResultsGate=new object();
  Dictionary<BuildingData,StageBuildingRow> stageBuildings=new Dictionary<BuildingData,StageBuildingRow>();
  void IndexStageBuilding(BuildingData building){
   if((alighting.Count==0 && boarding.Count==0) || doors.Count==0)return;
   var entrances=new List<StageDoorAnchor>(doors.Count);
   foreach(var door in doors){
    int anchor;
    if(door.A==null && door.B==null)
     entrances.Add(new StageDoorAnchor{Position=door.Door,Anchor=-1});
    else if(anchors.TryGetValue(new EndpointKey(door),out anchor))
     entrances.Add(new StageDoorAnchor{Position=door.Door,Anchor=anchor});
   }
   if(entrances.Count==0)return;
   var stops=new IStopData[alighting.Count];alighting.Keys.CopyTo(stops,0);
   var row=new StageBuildingRow{Prefab=building.m_prefabObject,
    Position=building.m_position,Angle=building.m_angle,RegisteredId=building.m_objectID,Stops=stops,Doors=entrances.ToArray()};
   lock(buildingResultsGate)stageBuildings[building]=row;
  }
  bool AccessDoor(BuildingData building,BuildingObject prefab,BuildingPose pose,out int index){
   index=-1;StageBuildingRow row;
   if(pose.RegisteredId==0 || !stageBuildings.TryGetValue(building,out row) ||
      row.RegisteredId!=pose.RegisteredId || row.Angle!=pose.Angle || !Object.ReferenceEquals(prefab,row.Prefab) ||
      !SamePoint(row.Position,pose.Position))return false;
   foreach(var door in row.Doors)if(SamePoint(door.Position,pose.Door)){index=door.Anchor;return true;}
   return false;
  }
  public bool ReadAccessRows(AccessRequest r,AccessSnapshot snapshot){
   int from,to;
   lock(buildingResultsGate){
    return Published && AccessDoor(r.Binding.Origin,snapshot.FromPrefab,snapshot.Origin,out from) &&
     AccessDoor(r.Binding.Destination,snapshot.ToPrefab,snapshot.Destination,out to) &&
     r.ReadDirection(this,true,from) && r.ReadDirection(this,false,to);
   }
  }
  // Called under buildingResultsGate. The station seed belongs to the
  // direction in which the native pedestrian search traversed this pair.
  public Measurement ReadAccessStop(bool start,int door,IStopData stop){
   StopWalkAnchor station;int index;
   if(!(start?boardAnchors:alightAnchors).TryGetValue(stop,out station) || station.End==null || !station.Stable)return null;
   if(door<0)return PublishedAccessMeasurement(start,door,0);
   if(!anchors.TryGetValue(new EndpointKey(station.End),out index))return null;
   var key=start?new BuildingRoadKey(door,index,station.Seed):new BuildingRoadKey(index,door,station.Seed);
   uint doubled;
   return distances.TryGetValue(key,out doubled)?PublishedAccessMeasurement(start,door,doubled):null;
  }
  public int ReadStageEgress(BuildingData building,int citizen,IStopData stop,out long length){
   length=-1;StageBuildingRow row;
   lock(buildingResultsGate)if(!stageBuildings.TryGetValue(building,out row))return Published?Failed:Pending;
   if((row.RegisteredId!=0 && row.RegisteredId!=building.m_objectID) ||
      !Object.ReferenceEquals(row.Prefab,building.m_prefabObject) ||
      row.Angle!=building.m_angle || !SamePoint(row.Position,building.m_position))return Failed;
   bool eligible=false;
   foreach(var near in row.Stops)if(Object.ReferenceEquals(near,stop)){eligible=true;break;}
   if(!eligible)return Failed;
   ulong seed=FixedMath.CalculateSeed(citizen);
   var position=building.GetDoorPosition(ref seed);
   lock(buildingResultsGate){
    StopWalkAnchor from;int origin;
    if(!alightAnchors.TryGetValue(stop,out from) || from.End==null ||
       !anchors.TryGetValue(new EndpointKey(from.End),out origin))return Failed;
    foreach(var door in row.Doors){
     if(door.Anchor<0 || !SamePoint(door.Position,position))continue;
     uint doubled;
     if(!distances.TryGetValue(new BuildingRoadKey(origin,door.Anchor,from.Seed),out doubled) ||
        doubled==BuildingWalkFailed)return Failed;
     if(doubled==BuildingWalkUnknown)return Pending;
     if(doubled==uint.MaxValue)return ConfirmedStationNoPath;
     length=doubled/2;return Ready;
    }
   }
   return Failed;
  }
 }
}
