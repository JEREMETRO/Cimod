using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;

public static partial class CIM2WalkTiming {
 // A pure building edit does not replace the physical graph or station view.
 // These rows belong to the same Preparation until a real network edit.
 static Preparation localBuildingOwner;
 static readonly Dictionary<BuildingData,LocalBuildingResult> localBuildings=new Dictionary<BuildingData,LocalBuildingResult>();
 static readonly LinkedList<LocalBuildingEdit> localBuildingOrder=new LinkedList<LocalBuildingEdit>();
 static readonly Dictionary<BuildingData,LinkedListNode<LocalBuildingEdit>> localBuildingPending=
  new Dictionary<BuildingData,LinkedListNode<LocalBuildingEdit>>();
 static LocalBuildingEdit localBuildingActive;

 sealed class LocalBuildingEdit {
  public BuildingData Building;
  public uint Id;
  public FixedVector3D Position;
  public int Angle;
  public BuildingObject Prefab;
  public bool Superseded;
  public BuildingWalkJob Work;
  public LocalBuildingResult Reuse;
  public bool Matches(GameState state){
   var manager=state.m_objectManager;
   return Id!=0 && !Object.ReferenceEquals(manager,null) && Building.m_objectID==Id &&
    Object.ReferenceEquals(Building.m_gameState,state) &&
    Object.ReferenceEquals(manager.GetObject(Id),Building) && PoseMatches();
  }
  public bool PoseMatches(){
   return Building.m_objectID==Id && Angle==Building.m_angle && Object.ReferenceEquals(Prefab,Building.m_prefabObject) &&
    SamePoint(Position,Building.m_position);
  }
 }
 struct LocalEgressKey:IEquatable<LocalEgressKey> {
  public IStopData Stop;
  public FixedVector3D Door;
  public bool Equals(LocalEgressKey other){return Object.ReferenceEquals(Stop,other.Stop) && SamePoint(Door,other.Door);}
  public override bool Equals(object obj){return obj is LocalEgressKey && Equals((LocalEgressKey)obj);}
  public override int GetHashCode(){
   unchecked{return ((RuntimeHelpers.GetHashCode(Stop)*397^Door.x)*397^Door.y)*397^Door.z;}
  }
 }
 sealed class LocalBuildingResult {
  public LocalBuildingEdit Source;
  public readonly Dictionary<AccessKey,uint> Access=new Dictionary<AccessKey,uint>();
  public readonly Dictionary<LocalEgressKey,uint> Egress=new Dictionary<LocalEgressKey,uint>();
 }

 static bool QueueLocalBuildingEdit(Preparation p,BuildingData building,bool removed){
  if(p==null || p.Offline || p.LoadingOwner || !CanPreparePublishedWalking())return false;
  lock(gate){
   var job=buildingWalk;
   if((job!=null && (!Object.ReferenceEquals(job.World,p) ||
       !Object.ReferenceEquals(job.Roads,p.State.m_pathManager) || !Object.ReferenceEquals(job.Objects,p.State.m_objectManager))) ||
      Object.ReferenceEquals(p.State.m_objectManager,null) || !CanCommitWalk(p,false) || PlanningLayoutKey(p)==null)return false;
   if(localBuildingOwner!=null && !Object.ReferenceEquals(localBuildingOwner,p))return false;
   localBuildingOwner=p;
   if(p.RuntimeRoadDemandOnly){
    p.StageEgressRevision++;
    if(p.StageEgress!=null)p.StageEgress.Drop(building);
   }
   LocalBuildingResult reuse;
   localBuildings.TryGetValue(building,out reuse);
   if(job!=null)job.DropStageBuilding(building);
   localBuildings.Remove(building);
   LinkedListNode<LocalBuildingEdit> existing;
   if(localBuildingPending.TryGetValue(building,out existing)){
    if(reuse==null)reuse=existing.Value.Reuse;
    localBuildingOrder.Remove(existing);localBuildingPending.Remove(building);
   }
   if(localBuildingActive!=null && Object.ReferenceEquals(localBuildingActive.Building,building)){
    if(reuse==null)reuse=localBuildingActive.Reuse;
    localBuildingActive.Superseded=true;
   }
   if(removed)return true;
   var edit=new LocalBuildingEdit{Building=building,Id=building.m_objectID,Position=building.m_position,
    Angle=building.m_angle,Prefab=building.m_prefabObject,Reuse=reuse};
   localBuildingPending.Add(building,localBuildingOrder.AddLast(edit));
   return true;
  }
 }
 static bool HasLocalBuildingWork(Preparation p){
  lock(gate){
   return Object.ReferenceEquals(localBuildingOwner,p) && (localBuildingActive!=null || localBuildingOrder.Count!=0);
  }
 }
 static bool HasReadyLocalBuildingWork(Preparation p){
  var job=buildingWalk;
  if(!HasLocalBuildingWork(p))return false;
  if(p.RuntimeRoadDemandOnly && p.RuntimeRoadPreparationDone && StageWalkStatus(p,p.State)==Ready)return true;
  return job!=null && job.Published && Object.ReferenceEquals(job.World,p);
 }
 static void DiscardActiveLocalBuildingWork(Preparation p){
  LocalBuildingEdit edit;
  lock(gate){
   if(!Object.ReferenceEquals(localBuildingOwner,p))return;
   edit=localBuildingActive;localBuildingActive=null;
  }
  if(edit!=null && edit.Work!=null)edit.Work.Cancel();
 }
 static void ClearLocalBuildingWork(Preparation p){
  LocalBuildingEdit active;
  lock(gate){
   if(!Object.ReferenceEquals(localBuildingOwner,p))return;
   active=localBuildingActive;
   localBuildingOwner=null;localBuildingActive=null;localBuildings.Clear();
   localBuildingPending.Clear();localBuildingOrder.Clear();
  }
  if(active!=null && active.Work!=null)active.Work.Cancel();
 }
 static void AdvanceLocalBuildingWork(Preparation p,long deadline){
  LocalBuildingEdit edit;
  lock(gate){
   if(!Object.ReferenceEquals(localBuildingOwner,p) || !CanCommitWalk(p,false))return;
   if(localBuildingActive==null && localBuildingOrder.Count!=0){
    edit=localBuildingOrder.First.Value;localBuildingOrder.RemoveFirst();
    localBuildingPending.Remove(edit.Building);localBuildingActive=edit;
   }
   edit=localBuildingActive;
  }
  if(edit==null)return;
  if(edit.Superseded || !edit.Matches(p.State)){
   if(edit.Work!=null)edit.Work.Cancel();
   lock(gate){if(Object.ReferenceEquals(localBuildingActive,edit))localBuildingActive=null;}
   return;
  }
  if(edit.Work==null){
   edit.Work=new BuildingWalkJob(p);edit.Work.CollectLocalBuilding(edit.Building);
   if(Stopwatch.GetTimestamp()>=deadline)return;
  }
  var work=edit.Work;
  int status=work.Advance(deadline,false,true);
  if(status==Pending)return;
  var result=status==Ready?work.FreezeLocalBuilding(edit):null;
  edit.Work=null;edit.Reuse=null;
  bool matches=result!=null && edit.Matches(p.State);
  lock(gate){
   if(!Object.ReferenceEquals(localBuildingActive,edit))return;
   localBuildingActive=null;
   if(matches && !edit.Superseded && edit.PoseMatches() && CanCommitWalk(p,false) &&
      Object.ReferenceEquals(localBuildingOwner,p))
    localBuildings[edit.Building]=result;
  }
  if(status!=Ready)work.Cancel();
 }
 static bool ReadLocalBuildingBaseline(Preparation p,AccessKey key,out int status,out uint length){
  status=Pending;length=0;
  var edit=localBuildingActive;uint value;
  if(edit!=null && edit.Reuse!=null && edit.Reuse.Access.TryGetValue(key,out value)){
   status=value==uint.MaxValue?DisconnectedAccess:Ready;length=value==uint.MaxValue?0:value/2;return true;
  }
  var job=buildingWalk;
  return job!=null && Object.ReferenceEquals(job.World,p) && job.Read(key,false,out status,out length);
 }
 static bool ReadLocalBuildingAccess(Preparation p,BuildingData building,AccessKey key,out int status,out uint length){
  status=Pending;length=0;LocalBuildingResult result;
  if(building==null)return false;
  lock(gate){
   if(!Object.ReferenceEquals(localBuildingOwner,p) || !localBuildings.TryGetValue(building,out result))return false;
  }
  uint value;
  if(!result.Source.PoseMatches() || !result.Access.TryGetValue(key,out value))return false;
  status=value==uint.MaxValue?DisconnectedAccess:Ready;length=value==uint.MaxValue?0:value/2;
  return true;
 }
 static int ReadLocalStageEgress(Preparation p,BuildingData building,int citizen,IStopData stop,out long length){
  length=-1;LocalBuildingResult result;
  // The native removal callback clears the ID before our dirty queue runs.
  // Return a handled failure so a removed object cannot reuse the base row.
  if(building==null || building.m_objectID==0)return Failed;
  lock(gate){
   if(!Object.ReferenceEquals(localBuildingOwner,p))return -1;
   if(!localBuildings.TryGetValue(building,out result))
    return localBuildingPending.ContainsKey(building) || localBuildingActive!=null &&
     Object.ReferenceEquals(localBuildingActive.Building,building)?Pending:-1;
  }
  if(!result.Source.PoseMatches())return Failed;
  ulong seed=FixedMath.CalculateSeed(citizen);
  var point=building.GetDoorPosition(ref seed);uint value;
  if(!result.Egress.TryGetValue(new LocalEgressKey{Stop=stop,Door=point},out value))return Failed;
  if(value==uint.MaxValue)return ConfirmedStationNoPath;
  length=value/2;return Ready;
 }

 sealed partial class BuildingWalkJob {
  public void DropStageBuilding(BuildingData building){lock(buildingResultsGate)stageBuildings.Remove(building);}
  bool localPatch;
  public void CollectLocalBuilding(BuildingData building){localPatch=true;scanned=true;CollectBuilding(building);}
  public LocalBuildingResult FreezeLocalBuilding(LocalBuildingEdit edit){
   var result=new LocalBuildingResult{Source=edit};
   var byId=new EndpointKey[anchors.Count];
   foreach(var pair in anchors)byId[pair.Value]=pair.Key;
   foreach(var pair in distances){
    uint value=pair.Value;if(value==BuildingWalkUnknown || value==BuildingWalkFailed)continue;
    var id=pair.Key;
    result.Access.Add(new AccessKey{From=byId[id.From],To=byId[id.To],Seed=id.Seed},value);
   }
   StageBuildingRow row;
   if(!stageBuildings.TryGetValue(edit.Building,out row))return result;
   foreach(var stop in row.Stops){
    StopWalkAnchor anchor;int source;
    if(!alightAnchors.TryGetValue(stop,out anchor) || anchor.End==null ||
       !anchors.TryGetValue(new EndpointKey(anchor.End),out source))continue;
    foreach(var door in row.Doors){
     uint value;
     if(door.Anchor>=0 && distances.TryGetValue(new BuildingRoadKey(source,door.Anchor,anchor.Seed),out value) &&
        value!=BuildingWalkUnknown && value!=BuildingWalkFailed)
      result.Egress.Add(new LocalEgressKey{Stop=stop,Door=door.Position},value);
    }
   }
   return result;
  }
 }
}
