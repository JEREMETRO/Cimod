using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

public static partial class CIM2WalkTiming {
 static readonly ulong BuildingWalkSeed=1337UL;
 static readonly uint BuildingWalkUnknown=uint.MaxValue-1;
 static readonly uint BuildingWalkFailed=uint.MaxValue-2;
 const int MissingDoorAnchor=2,MissingStationAnchor=3,NativeRoadFailure=4,NotCalculated=5;
 static volatile bool observeBuildingWalk;
 static BuildingWalkJob buildingWalk,previousSubjectBuildingWalk;
 static GameState buildingRebuildWorld;
 static readonly System.Reflection.FieldInfo stageNativeMultiplayer=FindStageNativeMultiplayer();
 static System.Reflection.FieldInfo FindStageNativeMultiplayer(){
  var session=typeof(GameState).Assembly.GetType("SessionData",false);
  var field=session==null?null:session.GetField("m_multiPlayer",
   System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
  return field!=null && field.FieldType==typeof(bool)?field:null;
 }
 static bool CanPreparePublishedWalking(){
  if(WalkIsMultiplayer!=null)return CanOptimizeWalkOnline();
  if(stageNativeMultiplayer==null || !StageOwnsWalkFrame())return false;
  try{return !(bool)stageNativeMultiplayer.GetValue(null);}
  catch(Exception){return false;}
 }
 static long buildingWalkHits;
 static long buildingProactivePlanned,buildingProactiveNative,buildingProactiveBeforeDemand,buildingProactivePrioritized;

 struct BuildingRoadKey:IEquatable<BuildingRoadKey> {
  public readonly int From,To;
  public readonly ulong Seed;
  public BuildingRoadKey(int from,int to,ulong seed){From=from;To=to;Seed=seed;}
  public bool Equals(BuildingRoadKey other){return From==other.From && To==other.To && Seed==other.Seed;}
  public override bool Equals(object other){return other is BuildingRoadKey && Equals((BuildingRoadKey)other);}
  public override int GetHashCode(){unchecked{return (From*397^To)*397^Seed.GetHashCode();}}
 }
 struct BuildingWalkRow {
  public uint Building,Stop;
  public FixedVector3D Door;
  public bool LeavingStop;
  public BuildingRoadKey Key;
  public int MissingAnchor;
 }
 sealed partial class BuildingWalkJob {
  sealed class Candidate {
   public BuildingRoadKey Key;
   public AccessKey ExactKey;
   public NativeLayerWalkDriver.End From,To;
   public object Ticket;
   public Measurement Measurement;
   public int Attempts;
  }
  struct StopWalkAnchor {
   public bool Stable;
   public NativeLayerWalkDriver.End End;
   public ulong Seed;
  }
  public readonly Preparation World;
  public readonly PathManager Roads;
  public readonly ObjectManager Objects;
  readonly NativeLayerWalkDriver driver;
  Dictionary<EndpointKey,int> anchors=new Dictionary<EndpointKey,int>();
  Dictionary<BuildingRoadKey,uint> distances=new Dictionary<BuildingRoadKey,uint>();
  Dictionary<IStopData,StopWalkAnchor> boardAnchors=new Dictionary<IStopData,StopWalkAnchor>();
  Dictionary<IStopData,StopWalkAnchor> alightAnchors=new Dictionary<IStopData,StopWalkAnchor>();
  readonly Dictionary<int,int[]> doorWitnesses=new Dictionary<int,int[]>();
  readonly Dictionary<uint,bool> visited=new Dictionary<uint,bool>();
  readonly Queue<Candidate> pending=new Queue<Candidate>(),active=new Queue<Candidate>();
  readonly Dictionary<IStopData,bool> boarding=new Dictionary<IStopData,bool>(),alighting=new Dictionary<IStopData,bool>();
  readonly List<NativeLayerWalkDriver.End> doors=new List<NativeLayerWalkDriver.End>();
  List<BuildingWalkRow> rows;
  int cell,slot;
  public float LoadingFraction{get{return (float)cell/Math.Max(1,Objects.m_divisions.Length);}}
  public bool LoadingScanDrained{get{return scanned && pending.Count==0 && active.Count==0;}}
  bool scanned;
  WalkAnchorSpatialIndex anchorSpatial;
  public volatile bool Published;
  public long PublishedTicks=-1;
  public long Buildings,Doors,Ingress,Egress,Tickets,Reached,NoRoad,Excluded,Progress;
  public long MissingDoors,DoorAnchorExclusions,StationAnchorExclusions;
  public long NativeFailures;

  public BuildingWalkJob(Preparation world){
   World=world;Roads=world.State.m_pathManager;Objects=world.State.m_objectManager;
   driver=new NativeLayerWalkDriver(world.State,new IStopData[0],new IStopData[0],world.Queue,30000);
   if(observeBuildingWalk)rows=new List<BuildingWalkRow>();
  }
  int Intern(NativeLayerWalkDriver.End end){
   var key=new EndpointKey(end);int index;
   if(anchors.TryGetValue(key,out index))return index;
   lock(buildingResultsGate){index=anchors.Count;anchors.Add(key,index);return index;}
  }
  void RecordDistance(BuildingRoadKey key,uint doubled){
   lock(buildingResultsGate)distances[key]=doubled;
  }
  public bool Read(AccessKey key,bool allowPartial,out int status,out uint length){
   length=0;status=Pending;
   int from,to;uint raw;
   lock(buildingResultsGate)if((!Published && !allowPartial) || !anchors.TryGetValue(key.From,out from) || !anchors.TryGetValue(key.To,out to) ||
      !distances.TryGetValue(new BuildingRoadKey(from,to,key.Seed),out raw) || raw==BuildingWalkUnknown || raw==BuildingWalkFailed)return false;
   status=raw==uint.MaxValue?DisconnectedAccess:Ready;
   length=raw==uint.MaxValue?0:raw/2;
   return true;
  }
  public int MissReason(AccessKey key){
   int from,to;uint known;
   if(!Published)return 0;
   if(!anchors.TryGetValue(key.From,out from))return 1;
   if(!anchors.TryGetValue(key.To,out to))return 2;
   if(!distances.TryGetValue(new BuildingRoadKey(from,to,key.Seed),out known))return 3;
   if(known==BuildingWalkFailed)return 4;
   return known==BuildingWalkUnknown?5:0;
  }
  public long[] CopyRows(int first,int count){
   if(!Published || rows==null || first<0 || first>rows.Count || count<1 || count>4096)return null;
   int n=Math.Min(rows.Count-first,count);
   var data=new long[n*9];
   for(int i=0;i<n;i++){
    var row=rows[first+i];int offset=i*9;uint distance;
    data[offset]=row.Building;data[offset+1]=row.Door.x;data[offset+2]=row.Door.y;data[offset+3]=row.Door.z;
    data[offset+4]=row.Stop;data[offset+5]=row.LeavingStop?1:0;data[offset+6]=unchecked((long)row.Key.Seed);
    int disposition=row.MissingAnchor;
    data[offset+7]=-1;
    if(disposition==0){
     if(!distances.TryGetValue(row.Key,out distance) || distance==BuildingWalkUnknown)disposition=NotCalculated;
     else if(distance==BuildingWalkFailed)disposition=NativeRoadFailure;
     else{data[offset+7]=distance;disposition=distance==uint.MaxValue?1:0;}
    }
    data[offset+8]=disposition;
   }
   return data;
  }
  // Each index is witnessed by the original citizen seed transformation.
  // No game RNG is touched, and an unrepresented index remains unavailable.
  int[] Witnesses(int count){
   int[] result;
   if(doorWitnesses.TryGetValue(count,out result))return result;
   result=new int[count];for(int i=0;i<count;i++)result[i]=-1;
   int missing=count;
   for(int citizen=0;citizen<65536 && missing!=0;citizen++){
    ulong random=FixedMath.CalculateSeed(citizen);int choice=FixedMath.Random(ref random,(uint)count);
    if(result[choice]>=0)continue;
    result[choice]=citizen;missing--;
   }
   doorWitnesses.Add(count,result);return result;
  }
  void CollectStops(BuildingData building){
   boarding.Clear();alighting.Clear();
   int count;
   var row=World.State.m_transportManager.GetStops(building.m_position,0,out count);
   while(row!=null){
    var stop=row.m_stop;var line=row.m_line;var node=row.m_segment;
    var next=row.m_tempNext;row.m_tempNext=null;
    if(stop!=null && line!=null && line.m_stops!=null){
     var slots=line.m_stops;
     if(node!=null && ValidLeg(node,slots))boarding[stop]=true;
    int index=0;
    while(index<slots.Length && !Object.ReferenceEquals(slots[index],row))index++;
    if(index>0 && index<slots.Length && slots[index-1]!=null && ValidLeg(slots[index-1].m_segment,slots))alighting[stop]=true;
    }
    row=next;
   }
  }
  static bool ValidLeg(TransportPathSegment node,LineData.Stop[] slots){
   if(node==null)return false;
   int index=node.m_stopIndex;
   return index>=0 && index<slots.Length-1 && slots[index]!=null && slots[index].m_segment==node &&
       slots[index].m_stop!=null && slots[index+1]!=null && slots[index+1].m_stop!=null;
  }
  StopWalkAnchor StationAnchor(IStopData stop,bool leavingStop){
   var table=leavingStop?alightAnchors:boardAnchors;
   StopWalkAnchor anchor;
   if(table.TryGetValue(stop,out anchor))return anchor;
   ulong seed=BuildingWalkSeed;
   var end=driver.AnchorWithSpatial(stop,!leavingStop,ref seed,anchorSpatial);
   var placement=stop as StopData;
   anchor=new StopWalkAnchor{End=end,Seed=seed,
    Stable=placement!=null && NativeDoorMethodMatches(placement,typeof(PlacementData))};
   lock(buildingResultsGate)table.Add(stop,anchor);
   return anchor;
  }
  void AddPair(BuildingData building,FixedVector3D point,NativeLayerWalkDriver.End door,IStopData stop,bool leavingStop){
   if(leavingStop)Egress++;else Ingress++;
   var station=StationAnchor(stop,leavingStop);
   var key=new BuildingRoadKey(-1,-1,station.Seed);
   int missing=0;
   var physical=stop as ObjectData;
   if(door!=null && station.End!=null){
    var from=leavingStop?station.End:door;var to=leavingStop?door:station.End;
    key=new BuildingRoadKey(Intern(from),Intern(to),station.Seed);
    var exact=new AccessKey{From=new EndpointKey(from),To=new EndpointKey(to),Seed=station.Seed};
    RememberBuildingAccessUser(World,exact,0,building,physical,point,leavingStop,station.Seed,key);
    if(!distances.ContainsKey(key)){
     WalkRoadProof proof;int retainedStatus;uint retainedLength;
     if(BuildingAccessAEnabled() && !ForceNativeAccessFull(World) &&
        TryReuseBuildingAccessA(World,exact,from,to,out proof)){
      RecordDistance(key,proof.Unreachable?uint.MaxValue:checked(proof.FixedLength*2));
      if(proof.Unreachable)NoRoad++;else Reached++;
      RememberBuildingAccessA(World,exact,proof,true);
     }else if(!ForceNativeAccessFull(World) &&
       (localPatch && ReadLocalBuildingBaseline(World,exact,out retainedStatus,out retainedLength) ||
        ReadPreviousSubjectBuildingDistance(World,exact,out retainedStatus,out retainedLength))){
      RecordDistance(key,retainedStatus==DisconnectedAccess?uint.MaxValue:checked(retainedLength*2));
      if(retainedStatus==DisconnectedAccess)NoRoad++;else Reached++;
     }else{
      RecordDistance(key,BuildingWalkUnknown);
      pending.Enqueue(new Candidate{Key=key,ExactKey=exact,From=from,To=to});
      if((World.RuntimeSubjectEdited!=0 || World.RuntimeRoadEdited && !World.RuntimeRoadDemandOnly) && BuildingAccessAEnabled())
       Interlocked.Increment(ref buildingProactivePlanned);
     }
    }
   }else{
    Excluded++;
    if(door==null){DoorAnchorExclusions++;missing=MissingDoorAnchor;}
    else{StationAnchorExclusions++;missing=MissingStationAnchor;}
    RememberBuildingAccessUser(World,default(AccessKey),missing,building,physical,point,leavingStop,station.Seed);
   }
   if(rows!=null && physical!=null)
    rows.Add(new BuildingWalkRow{Building=building.m_objectID,Door=point,Stop=physical.m_objectID,LeavingStop=leavingStop,Key=key,MissingAnchor=missing});
  }
  void CollectBuilding(BuildingData building){
   RememberBuildingPose(World.State,building);
   Buildings++;CollectStops(building);
   var prefab=building.m_prefabObject;
   if(prefab==null){if(anchorSpatial!=null)anchorSpatial.Invalidate();MissingDoors++;return;}
   var coordinates=prefab.m_doorPositions;
   if(coordinates!=null && coordinates.Length%3!=0){if(anchorSpatial!=null)anchorSpatial.Invalidate();MissingDoors++;return;}
   int count=coordinates==null?0:coordinates.Length/3;
   if(count>256){if(anchorSpatial!=null)anchorSpatial.Invalidate();MissingDoors+=count;return;}
   int[] indices=Witnesses(Math.Max(1,count));
   doors.Clear();
   foreach(int citizen in indices){
    if(citizen<0){if(anchorSpatial!=null)anchorSpatial.Invalidate();MissingDoors++;continue;}
    ulong seed=FixedMath.CalculateSeed(citizen);
    var point=building.GetDoorPosition(ref seed);
    bool duplicate=false;
    foreach(var earlier in doors)if(SamePoint(earlier.Door,point)){duplicate=true;break;}
    if(duplicate)continue;
    seed=BuildingWalkSeed;
    var anchor=boarding.Count==0 && alighting.Count==0?null:driver.BuildingAnchorWithSpatial(building,citizen,ref seed,anchorSpatial);
    doors.Add(anchor??new NativeLayerWalkDriver.End{HasDoor=true,Door=point});
    Doors++;
    foreach(var stop in boarding.Keys)AddPair(building,point,anchor,stop,false);
    foreach(var stop in alighting.Keys)AddPair(building,point,anchor,stop,true);
   }
   IndexStageBuilding(building);
  }
  void Scan(){
   if(removalBuildings!=null){ScanRemovalBuildings();return;}
   var divisions=World.State.m_objectManager.m_divisions;
   int width=divisions.GetLength(1);
   if(cell>=divisions.Length){scanned=true;return;}
   var division=divisions[cell/width,cell%width];
   var objects=division==null?null:division.m_largeObjects;
   if(objects==null || slot>=objects.Length || slot>=division.m_largeObjectNum){
    slot=0;cell++;
    return;
   }
   var building=objects[slot++] as BuildingData;
   if(building!=null && building.m_objectID!=0 && !visited.ContainsKey(building.m_objectID)){
    visited.Add(building.m_objectID,true);
    CollectBuilding(building);
   }
  }
  public int Advance(long deadline,bool loading,bool local=false){
   if(!loading && !local && World.RuntimeRoadEdited && !AdvanceRemovalCopy(deadline))return Pending;
   long left=deadline-Stopwatch.GetTimestamp();
   if(left<=0)return Pending;
   int micros=(int)Math.Max(1,left*1000000/Stopwatch.Frequency);
   if(!local && (loading || World.RuntimeRoadEdited) && anchorSpatial==null && NativeAnchorShadowVerified && !ForceNativeAccessFull(World)){
    anchorSpatial=new WalkAnchorSpatialIndex((IntPtr.Size==4?8L:24L)*1024*1024);
    if(Progress!=0)anchorSpatial.Invalidate();
   }
   if(local)driver.SetRuntimeRoad(World.RuntimeRoad);
   driver.BeginTick(micros);
   if(World.Access!=null)World.Access.Driver.BeginTickUntil(deadline);
   bool proactive=!loading && (local || World.RuntimeRoadEdited || World.RuntimeSubjectEdited!=0) && BuildingAccessAEnabled();
   int capacity=World.RuntimeRoad==null?0:World.RuntimeRoad.Capacity;
   int remaining=loading?Math.Max(12,World.Queue.LoadingSubmissionCapacity):Math.Max(2,capacity),visits=active.Count;
   while(driver.HasTime && visits-->0)Visit(active.Dequeue());
   while(driver.HasTime && active.Count<remaining){
    if(pending.Count==0){
     if(scanned)break;
     Scan();Progress++;continue;
    }
    var candidate=pending.Dequeue();
    if(proactive){
     if(World.Access==null){World.Access=new AccessStore(World);World.Access.Driver.BeginTickUntil(deadline);}
     candidate.Attempts++;
     candidate.Measurement=World.Access.AcquireProactive(candidate.ExactKey,candidate.From,candidate.To,candidate.Key.Seed);
     if(candidate.Measurement.Ticket!=null)Tickets++;
    }else{
     candidate.Ticket=driver.LoadingBuildingTicket(candidate.From,candidate.To,candidate.Key.Seed);
     Tickets++;
    }
    Visit(candidate);
   }
   if(!scanned || pending.Count!=0 || active.Count!=0)return Pending;
   if(local)return Ready;
   if(BuildingAccessAEnabled() && NativeFailures==0 && !FinishBuildingAccessADependencies(World))return Pending;
   if(anchorSpatial!=null && !AdvanceRemovalGrid(deadline))return Pending;
   lock(gate){
    if(!CanCommitWalk(World,false) || World.RuntimeSubjectEdited!=0 && !BuildingSubjectEditReady(World))return Retired;
    PublishedTicks=World.State.m_simulationTime.Ticks;
    if(BuildingAccessAEnabled() && NativeFailures==0){
     CompleteBuildingAccessA(World);
     World.BuildingRepairComplete=true;
    }
    PublishAnchorSpatial(World,anchorSpatial);
    Published=true;
    if(previousSubjectBuildingWalk!=null && Object.ReferenceEquals(previousSubjectBuildingWalk.World.State,World.State))
     previousSubjectBuildingWalk=null;
    buildingRebuildWorld=null;return Ready;
   }
  }
  void Visit(Candidate candidate){
   if(candidate.Measurement!=null){VisitShared(candidate);return;}
   int used;uint length;
   WalkAdvance result;
   try{result=driver.Advance(candidate.Ticket,4096,out used,out length);}
   catch{driver.Release(candidate.Ticket);throw;}
   Progress+=used;
   if(result==WalkAdvance.WaitingForRoad || result==WalkAdvance.Integrating){active.Enqueue(candidate);return;}
   try{
    if(BuildingAccessAEnabled() && (result==WalkAdvance.Reached && length<=int.MaxValue/2 || result==WalkAdvance.NoPedestrianPath))
     RememberBuildingAccessA(World,candidate.ExactKey,driver.GetRoadProof(candidate.Ticket));
   }finally{driver.Release(candidate.Ticket);}
   Progress++;
   if(result==WalkAdvance.Reached && length<=int.MaxValue/2){RecordDistance(candidate.Key,length*2);Reached++;}
   else if(result==WalkAdvance.NoPedestrianPath){RecordDistance(candidate.Key,uint.MaxValue);NoRoad++;}
   else{RecordDistance(candidate.Key,BuildingWalkFailed);Excluded++;NativeFailures++;}
  }
  void VisitShared(Candidate candidate){
   var store=World.Access;var m=candidate.Measurement;
   if(m.Status==Pending){
    int used;uint length;WalkAdvance terminal;
    try{terminal=store.Driver.Advance(m.Ticket,4096,out used,out length);}
    catch{store.Release(m);throw;}
    Progress+=used;
    if(terminal==WalkAdvance.WaitingForRoad || terminal==WalkAdvance.Integrating){active.Enqueue(candidate);return;}
    m.Length=length;
    m.Status=terminal==WalkAdvance.Reached && length<=int.MaxValue/2?Ready:
      terminal==WalkAdvance.NoPedestrianPath?DisconnectedAccess:Failed;
    try{
     lock(gate){
      bool valid=CanCommitWalk(World,false);
      if(valid && m.Status!=Failed){
       RememberBuildingAccessA(World,m.Key,store.Driver.GetRoadProof(m.Ticket));
       if(m.ProactiveBuilding && !m.RealBuildingDemand)
        Interlocked.Increment(ref buildingProactiveBeforeDemand);
      }
      store.Complete(m,valid);
     }
    }finally{store.Driver.Release(m.Ticket);m.Ticket=null;}
   }
   try{
    if(m.Status==Ready){RecordDistance(candidate.Key,m.Length*2);Reached++;}
    else if(m.Status==DisconnectedAccess){RecordDistance(candidate.Key,uint.MaxValue);NoRoad++;}
    else{
     bool retry;
     lock(gate)retry=candidate.Attempts<3 && CanCommitWalk(World,false);
     if(retry){candidate.Measurement=null;pending.Enqueue(candidate);Progress++;return;}
     RecordDistance(candidate.Key,BuildingWalkFailed);Excluded++;NativeFailures++;
    }
    Progress++;
   }finally{store.Release(m);}
  }
  public void Cancel(){
   if(removalCopy!=null){removalCopy.Cancel();removalCopy=null;}
   removalGridCapture=null;
   anchorSpatial=null;
   while(active.Count!=0){
    var request=active.Dequeue();
    if(request.Measurement==null)driver.Release(request.Ticket);
    else World.Access.Release(request.Measurement);
   }
   pending.Clear();
  }
 }

 static int AdvanceLoadingBuildings(Preparation p,long deadline){
  return AdvanceBuildingWalk(p,deadline,true);
 }
 static bool BuildingSubjectEditReady(Preparation p){
  return p!=null && p.RuntimeSubjectEdited!=0 &&
   (!p.RuntimeTransportEdited || p.RuntimeTransportFencePassed) &&
   (!p.RuntimeRoadEdited || p.RuntimeRoadFencePassed && p.RuntimeRoadClassification!=0);
 }
 static bool CanCommitBuildingProof(Preparation p){
  return p!=null && (p.RuntimeSubjectEdited==0 || BuildingSubjectEditReady(p)) &&
   CanCommitWalk(p,!p.RuntimeRoadFencePassed && !BuildingSubjectEditReady(p));
 }
 static bool ReadPreviousSubjectBuildingDistance(Preparation p,AccessKey key,out int status,out uint length){
  status=Pending;length=0;var old=previousSubjectBuildingWalk;
  // Resolve all new members and anchors first. A prior distance remains
  // exact only with the same physical query and unmodified roads.
  return old!=null && BuildingSubjectEditReady(p) && !p.RuntimeRoadEdited &&
   (p.RuntimeSubjectEdited&8)==0 && old.World.RoadEditRevision==p.RoadEditRevision &&
   Object.ReferenceEquals(old.World.State,p.State) && Object.ReferenceEquals(old.Roads,p.State.m_pathManager) &&
   Object.ReferenceEquals(old.Objects,p.State.m_objectManager) && old.Read(key,false,out status,out length);
 }
 static int AdvanceBuildingWalk(Preparation p,long deadline,bool loading){
  if(p==null || p.Offline || !CanPreparePublishedWalking())return Failed;
  bool subject=BuildingSubjectEditReady(p);
  lock(gate){
   if((p.RuntimeSubjectEdited!=0 && !subject) || !CanCommitWalk(p,loading || (!subject && !BuildingAccessAEnabled())))return Failed;
  }
  if(buildingWalk==null){
   if(Object.ReferenceEquals(p.State.m_objectManager,null) || p.State.m_objectManager.m_divisions==null)return Failed;
   if(BuildingAccessAEnabled() && !PrepareBuildingAccessA(p,512,deadline))return Pending;
   if(!Object.ReferenceEquals(buildingRebuildWorld,p.State))buildingRebuildWorld=null;
   buildingWalk=new BuildingWalkJob(p);
  }
  if(!Object.ReferenceEquals(buildingWalk.World,p))return Failed;
  return buildingWalk.Published?Ready:buildingWalk.Advance(deadline,loading);
 }
 static Preparation cancelledBuildingRebuild;
 static bool HasBuildingWalkRebuild(Preparation p){
  if(DisableActiveBuildingRebuild())return false;
  if(HasReadyLocalBuildingWork(p) || p.Status==Ready && HasLocalBuildingWork(p))return true;
  if(p.RuntimeRoadDemandOnly && p.RuntimeSubjectEdited==0 || Object.ReferenceEquals(cancelledBuildingRebuild,p))return false;
  var job=buildingWalk;
  if(job!=null && Object.ReferenceEquals(job.World,p) && job.Published)return false;
  if(p.RuntimeSubjectEdited!=0)return BuildingSubjectEditReady(p);
  if(p.RuntimeRoadEdited && BuildingAccessAEnabled())
   return p.RuntimeRoadFencePassed && p.RuntimeRoadClassification!=0 && !p.BuildingRepairComplete &&
      (p.Status==Ready || p.Status==Pending);
  return p.Status==Ready && (Object.ReferenceEquals(buildingRebuildWorld,p.State) ||
   StageOwnsWalkFrame() && PlanningLayoutKey(p)!=null);
 }
 static void AdvanceBuildingWalkFromFrame(Preparation p,long frameDeadline){
  if(!CanPreparePublishedWalking()){
   if(buildingWalk!=null || buildingRebuildWorld!=null){
    RetireBuildingWalk(p);ClearBuildingWalk(p.State);
   }
   return;
  }
  long now=Stopwatch.GetTimestamp();
  long deadline=Math.Min(frameDeadline,now+Math.Max(1,Stopwatch.Frequency/(p.RuntimeRoadEdited || p.RuntimeSubjectEdited!=0?1000:4000)));
  if(now>=deadline)return;
  if(!DisableActiveBuildingRebuild() && HasReadyLocalBuildingWork(p)){
   if(!PrepareRuntimeWalkRoads(p,256,deadline,true))return;
   if(p.Queue.Count<4 || p.RuntimeRoad!=null && p.RuntimeRoad.Capacity!=0){
    try{AdvanceLocalBuildingWork(p,deadline);}
    catch(Exception){DiscardActiveLocalBuildingWork(p);}
   }
   return;
  }
  if(p.RuntimeRoadEdited && BuildingAccessAEnabled() && (!p.RuntimeRoadFencePassed || p.RuntimeRoadClassification==0))return;
  if(p.RuntimeSubjectEdited!=0 && !BuildingSubjectEditReady(p))return;
  if(p.RuntimeRoadDemandOnly && p.RuntimeSubjectEdited==0 && p.RuntimeRoadEdited && BuildingAccessAEnabled()){
   PrepareBuildingAccessA(p,256,deadline); // facts/changed frontier only, no OD tickets
   return;
  }
  if(!HasBuildingWalkRebuild(p) || p.Queue.Count>=4 && (p.RuntimeRoad==null || p.RuntimeRoad.Capacity==0))return;
  try{
   int state=AdvanceBuildingWalk(p,deadline,false);
   if(state==Failed || state==Retired){cancelledBuildingRebuild=p;RetireBuildingWalk(p);}
  }catch(Exception){
   cancelledBuildingRebuild=p;RetireBuildingWalk(p);
  }
 }
 static long GetLoadingBuildingProgress(Preparation p){
  var job=buildingWalk;
  if(job!=null && Object.ReferenceEquals(job.World,p))return job.Progress;
  return BuildingAccessAEnabled()?GetBuildingAccessAPrepareProgress(p):0;
 }
 static void RetireBuildingWalk(Preparation p){
  var retiring=buildingWalk;
  if(retiring!=null && Object.ReferenceEquals(retiring.World,p))RetainBuildingRemovalSource(p,retiring);
  ClearLocalBuildingWork(p);
  RememberNativeAccessVersionChange(p);
  if(BuildingAccessAEnabled())RetireBuildingAccessA(p);
  var job=buildingWalk;
  if(job!=null && Object.ReferenceEquals(job.World,p)){
   buildingWalk=null;job.Cancel();
   if(job.Published){
    buildingRebuildWorld=p.State;
    previousSubjectBuildingWalk=p.RoadEditRevision==roadEditRevision?job:null;
   }
  }
 }
 static void ClearBuildingWalk(GameState state){
  if(removalCopySource!=null && Object.ReferenceEquals(removalCopySource.World.State,state))removalCopySource=null;
  ClearAnchorSpatial(state);
  ClearNativeAccessUpdate(state);
  if(BuildingAccessAEnabled())ClearBuildingAccessA(state);
  if(Object.ReferenceEquals(buildingRebuildWorld,state))buildingRebuildWorld=null;
  if(previousSubjectBuildingWalk!=null && Object.ReferenceEquals(previousSubjectBuildingWalk.World.State,state))
   previousSubjectBuildingWalk=null;
  var cancelled=cancelledBuildingRebuild;
  if(cancelled!=null && Object.ReferenceEquals(cancelled.State,state))cancelledBuildingRebuild=null;
 }
 static bool ReadBuildingWalk(Preparation p,AccessKey key,out int status,out uint length){
  if(!PeekBuildingWalk(p,key,out status,out length))return false;
  Interlocked.Increment(ref buildingWalkHits);return true;
 }
 static long GetBuildingWalkPublishedTicks(Preparation p){
  var job=buildingWalk;
  return job!=null && job.Published && Object.ReferenceEquals(job.World,p)?job.PublishedTicks:-1;
 }
 static bool PeekBuildingWalk(Preparation p,AccessKey key,out int status,out uint length){
  status=Pending;length=0;
  var job=buildingWalk;
  if(p==null || !CanOptimizeWalkOnline() || !BuildingWalkReadable(p))return false;
  bool found=job!=null && Object.ReferenceEquals(job.World,p) &&
   job.Read(key,BuildingAccessAEnabled() || BuildingSubjectEditReady(p),out status,out length);
  return (found || ReadPreviousSubjectBuildingDistance(p,key,out status,out length)) && BuildingWalkReadable(p);
 }
 static bool BuildingWalkReadable(Preparation p){
  if(p.RuntimeSubjectEdited!=0)
   return BuildingSubjectEditReady(p) && StationReadStatus(p,p.State)==Ready;
  return InspectStatus(p,p.State)==Ready;
 }
 static bool TryReadProvenBuildingAccess(Preparation p,AccessKey key,NativeLayerWalkDriver.End from,
      NativeLayerWalkDriver.End to,out int status,out uint length){
  status=Pending;length=0;
  WalkRoadProof proof;
  if(!BuildingAccessAEnabled() || !TryReuseBuildingAccessA(p,key,from,to,out proof))return false;
  status=proof.Unreachable?DisconnectedAccess:Ready;length=proof.FixedLength;
  RememberBuildingAccessA(p,key,proof,true);
  return true;
 }
 public static long[] GetBuildingProactiveDiagnostics(){
  return new long[]{Interlocked.Read(ref buildingProactivePlanned),Interlocked.Read(ref buildingProactiveNative),Interlocked.Read(ref buildingProactiveBeforeDemand),
   Interlocked.Read(ref buildingProactivePrioritized),buildingWalk==null?0:buildingWalk.NativeFailures};
 }
 static int ExplainBuildingWalkMiss(Preparation p,AccessKey key){
  var job=buildingWalk;
  return job==null || !Object.ReferenceEquals(job.World,p) || InspectStatus(p,p.State)!=Ready?0:job.MissReason(key);
 }
 public static void EnableBuildingWalkDiagnostics(){observeBuildingWalk=true;}
 public static long[] GetBuildingWalkPreparationDiagnostics(){
  var job=buildingWalk;
  return job==null?new long[20]:new long[]{job.Buildings,job.Doors,job.Ingress,job.Egress,job.Tickets,job.Reached,job.NoRoad,job.Excluded,
   job.Published?job.Reached+job.NoRoad:0,Interlocked.Read(ref buildingWalkHits),0,job.Tickets,0,0,
   job.MissingDoors,job.DoorAnchorExclusions,job.StationAnchorExclusions,job.Reached+job.NoRoad,0,0};
 }
 public static long[] ReadBuildingWalkEntries(object handle,GameState state,int first,int count){
  var p=handle as Preparation;var job=buildingWalk;
  if(job==null || !Object.ReferenceEquals(job.World,p) || InspectStatus(p,state)!=Ready)return null;
  var data=job.CopyRows(first,count);
  return InspectStatus(p,state)==Ready?data:null;
 }
}
