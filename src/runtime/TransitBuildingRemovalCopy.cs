
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

public static partial class CIM2WalkTiming {
 // Kept only between retirement of the ready baseline and admission of its successor.
 static BuildingWalkJob removalCopySource;
 public static long[] GetBuildingRemovalCopyDiagnostics(){
  var job=buildingWalk;
  return job==null?new long[11]:job.GetRemovalCopyDiagnostics();
 }

 static void RetainBuildingRemovalSource(Preparation owner,BuildingWalkJob job){
  removalCopySource=job!=null && job.Published && job.HasRemovalBaseline && owner.RoadEditRevision!=roadEditRevision &&
   (localBuildingOwner!=owner || localBuildings.Count==0 && localBuildingPending.Count==0 && localBuildingActive==null)
   ?job:null;
 }

 sealed partial class BuildingWalkJob {
  static readonly long AnchorGridByteLimit=(IntPtr.Size==4?32L:128L)*1024*1024;
  const int AnchorGridSlice=8192;
  bool removalGridFinished;
  Dictionary<uint,bool> retainedBuildingCatalog;
  Dictionary<uint,bool> CompleteBuildingCatalog{get{return retainedBuildingCatalog??visited;}}
  long removalCopyStatus,removalGridStatus,removalDirtyBuildings,removalEligibility,removalWorkerStep;
  long removalFailureCell=-1,removalLastRoadId,removalGridBytes,removalGridTicks,removalGridSlices,removalGridRoads;

  public long[] GetRemovalCopyDiagnostics(){
   return new long[]{removalCopyStatus,removalGridStatus,removalDirtyBuildings,removalFailureCell,removalLastRoadId,
    removalGridBytes,removalGridTicks,removalGridSlices,removalGridRoads,removalEligibility,removalWorkerStep};
  }
  void RememberRemovalGrid(WalkAnchorGridCapture capture){
   removalGridStatus=capture.Snapshot==null?-(long)capture.Failure:1;
   removalFailureCell=capture.FailureCell;removalLastRoadId=capture.LastRoadId;removalGridBytes=capture.RetainedBytes;
   removalGridTicks=capture.OwnerTicks;removalGridSlices=capture.Slices;removalGridRoads=capture.CapturedRoads;
  }
  WalkAnchorGridCapture removalGridCapture;
  WalkAnchorGridSnapshot removalGrid;
  RemovalCopy removalCopy;
  List<BuildingData> removalBuildings;
  int removalBuildingCursor;
  bool removalCopyDecided;

  public bool HasRemovalBaseline{get{return removalGrid!=null && NativeFailures==0 && MissingDoors==0;}}

  bool AdvanceRemovalGrid(long deadline){
   if(removalGrid!=null || removalGridFinished)return true;
   if(removalGridCapture==null)removalGridCapture=new WalkAnchorGridCapture(World.State,World.Epoch,AnchorGridByteLimit);
   int before=removalGridCapture.CapturedCells+removalGridCapture.CapturedRoads;
   bool done=removalGridCapture.Advance(AnchorGridSlice,deadline);
   Progress+=removalGridCapture.CapturedCells+removalGridCapture.CapturedRoads-before;
   if(!done)return false;
   removalGrid=removalGridCapture.Snapshot;
   RememberRemovalGrid(removalGridCapture);
   removalGridCapture=null;removalGridFinished=true;
   return true;
  }

  long CheckRemovalEligibility(BuildingWalkJob source,BuildingAccessABuild access){
   long missing=0;
   if(!NativeAnchorShadowVerified || ForceNativeAccessFull(World))missing|=1;
   if(!World.RuntimeRoadEdited || !World.RuntimeRoadFencePassed || World.RuntimeRoadClassification!=1 ||
      !World.ReusedStationLayout || World.InheritedActiveRoadEdit || World.InheritedUnpublishedStationRoadEdit ||
      World.RuntimeSubjectEdited!=0)missing|=2;
   if(access==null || !Object.ReferenceEquals(access.Owner,World) || !access.Prepared || access.Previous==null ||
      access.Delta==null || access.Delta.PureAddition || access.Patch==null)missing|=4;
   else if(!access.Previous.UserIndexComplete)missing|=8;
   if(source==null || !source.HasRemovalBaseline)missing|=16;
   else{
    if(!Object.ReferenceEquals(source.World.State,World.State) || !Object.ReferenceEquals(source.Objects,Objects) ||
       !Object.ReferenceEquals(source.Roads,Roads) || source.World.TopologyRevision!=World.TopologyRevision ||
       source.World.RoadEditRevision==World.RoadEditRevision || (source.rows==null)!=(rows==null))missing|=32;
    if((missing&4)==0 && (access.Previous.Graph.EpochAtCapture!=source.World.Epoch ||
       access.Previous.UserCount!=source.Ingress+source.Egress))missing|=64;
   }
   return missing;
  }

  bool AdvanceRemovalCopy(long deadline){
   if(removalCopyDecided)return true;
   if(removalCopy==null){
    var source=removalCopySource;
    removalCopySource=null;
    var access=pendingBuildingAccessA;
    removalEligibility=CheckRemovalEligibility(source,access);
    if(removalEligibility!=0){removalCopyStatus=-1;removalCopyDecided=true;return true;}
    removalCopy=new RemovalCopy(this,source,access);
   }
   var work=removalCopy;
   bool finished;
   try{finished=work.Advance(deadline);}
   catch(Exception){removalCopyStatus=-8;finished=true;}
   if(!finished)return false;
   work.Cancel();
   removalCopy=null;
   removalCopyDecided=true;
   return true;
  }

  void ScanRemovalBuildings(){
   if(removalBuildingCursor==removalBuildings.Count){scanned=true;removalBuildings=null;return;}
   CollectBuilding(removalBuildings[removalBuildingCursor++]);
  }

  sealed class RemovalCopy {
   readonly BuildingWalkJob target,source;
   readonly BuildingAccessABuild access;
   readonly WalkAnchorGridCapture capture;
   readonly BuildingAccessAIndex retainedAccess;
   BuildingAccessAIndex.RetainedEndpointBinding endpointBindings;
   IEnumerator<KeyValuePair<EndpointKey,int>> anchors;
   IEnumerator<KeyValuePair<BuildingData,StageBuildingRow>> stage;
   IEnumerator<KeyValuePair<IStopData,StopWalkAnchor>> board,alight,checkBoard,checkAlight;
   bool checkedBoard,checkedAlight;
   readonly Dictionary<uint,byte> changedBindings=new Dictionary<uint,byte>();
   IEnumerator<KeyValuePair<uint,bool>> visited;
   int bindingPhase;
   bool endpointsDone;
   int[] oldCells,newCells;
   uint[] oldRoads,newRoads;
   WalkAnchorSpatialIndex spatial;
   WalkAnchorGridDifference difference;
   RemovalNumericWork work;
   bool queued;
   long queuedSince;
   readonly Dictionary<EndpointKey,int> retainedAnchors=new Dictionary<EndpointKey,int>();
   readonly Dictionary<BuildingData,StageBuildingRow> retainedStage=new Dictionary<BuildingData,StageBuildingRow>();
   readonly Dictionary<IStopData,StopWalkAnchor> retainedBoard=new Dictionary<IStopData,StopWalkAnchor>();
   readonly Dictionary<IStopData,StopWalkAnchor> retainedAlight=new Dictionary<IStopData,StopWalkAnchor>();
   readonly List<BuildingData> dirtyBuildings=new List<BuildingData>();

   public RemovalCopy(BuildingWalkJob target,BuildingWalkJob source,BuildingAccessABuild access){
    this.target=target;this.source=source;this.access=access;
    capture=new WalkAnchorGridCapture(target.World.State,target.World.Epoch,AnchorGridByteLimit);
    retainedAccess=new BuildingAccessAIndex(target.World,target.World.ProofGraph);
    anchors=((IEnumerable<KeyValuePair<EndpointKey,int>>)source.anchors).GetEnumerator();stage=((IEnumerable<KeyValuePair<BuildingData,StageBuildingRow>>)source.stageBuildings).GetEnumerator();
    board=((IEnumerable<KeyValuePair<IStopData,StopWalkAnchor>>)source.boardAnchors).GetEnumerator();
    alight=((IEnumerable<KeyValuePair<IStopData,StopWalkAnchor>>)source.alightAnchors).GetEnumerator();
    visited=((IEnumerable<KeyValuePair<uint,bool>>)source.CompleteBuildingCatalog).GetEnumerator();
    checkBoard=((IEnumerable<KeyValuePair<IStopData,StopWalkAnchor>>)source.boardAnchors).GetEnumerator();checkAlight=((IEnumerable<KeyValuePair<IStopData,StopWalkAnchor>>)source.alightAnchors).GetEnumerator();
   }

   public void Cancel(){
    if(work!=null)work.Cancel();
   }

   bool Fallback(long reason){
    target.removalCopyStatus=reason;
    return true;
   }

   public bool Advance(long deadline){
    if(work==null){
     if(difference==null){
      if(!capture.Advance(AnchorGridSlice,deadline))return false;
      target.RememberRemovalGrid(capture);
      if(capture.Snapshot==null)return Fallback(-2);
      difference=new WalkAnchorGridDifference(source.removalGrid,capture.Snapshot);
     }
     if(spatial==null){
      if(!difference.Advance(AnchorGridSlice,deadline))return false;
      // An ordinary whole-road removal can also rebuild its junctions.
      // Accept inserted road objects only when the completed spatial diff
      // proves a removal. Graph proof reuse separately checks the ordered
      // adjacency read by every retained OD, even an old no-path.
      if(!difference.TryGetChanges(out oldCells,out newCells,out oldRoads,out newRoads) ||
         (difference.HasInsertion && !difference.HasRemoval))return Fallback(-3);
      if(!TryGetFrozenWalkAnchorIndex(target.World.State,source.World.Epoch,out spatial))return Fallback(-4);
     }
     if(!checkedBoard || !checkedAlight){
      bool usable;
      if(!CheckStationBindings(deadline,out usable))return false;
      if(!usable)return Fallback(-7);
     }
     work=new RemovalNumericWork(target.World.Epoch,access.Patch,access.Previous,retainedAccess,source.distances,
      source.rows,spatial,oldCells,newCells,oldRoads,newRoads,changedBindings,source.CompleteBuildingCatalog.Count);
     queuedSince=Stopwatch.GetTimestamp();
    }
    if(!queued && work.Result==0)queued=TrySubmitRuntimeWork(target.World.Epoch,2,work.Run,work.Cancel);
    long waited=Stopwatch.GetTimestamp()-queuedSince;
    if(!queued && waited>=Stopwatch.Frequency/2 || queued && !work.Started && waited>=2*Stopwatch.Frequency)work.Cancel();
    if(work.Result==0)return false;
    target.removalWorkerStep=work.Step;
    if(work.Result!=1)return Fallback(-6);
    if(!endpointsDone){
     if(endpointBindings==null)endpointBindings=new BuildingAccessAIndex.RetainedEndpointBinding(retainedAccess,access.Previous,work.Ids);
     if(!endpointBindings.Advance(deadline))return false;
     if(!endpointBindings.Complete)return Fallback(-5);
     endpointsDone=true;
    }
    bool complete;
    if(!BindSourceRows(deadline,out complete))return false;
    if(!complete)return Fallback(-7);
    lock(gate){
     if(!CanCommitBuildingProof(target.World) || !Object.ReferenceEquals(access,pendingBuildingAccessA))return Fallback(-9);
     access.Index=retainedAccess;
     lock(target.buildingResultsGate){
      target.anchors=retainedAnchors;
      target.distances=work.Distances;
      target.stageBuildings=retainedStage;
      target.boardAnchors=retainedBoard;
      target.alightAnchors=retainedAlight;
      target.rows=work.Rows;
     }
     target.anchorSpatial=work.Spatial;
     target.removalGrid=capture.Snapshot;
     target.removalBuildings=dirtyBuildings;
     // A subject edit would invalidate this path. The completed numeric
     // catalog is immutable and includes buildings with no access rows.
     target.retainedBuildingCatalog=source.CompleteBuildingCatalog;
     target.removalCopyDecided=true;
     target.removalCopyStatus=1;
     target.removalDirtyBuildings=dirtyBuildings.Count;
     target.Ingress=work.Totals[0];target.Egress=work.Totals[1];
     target.DoorAnchorExclusions=work.Totals[2];target.StationAnchorExclusions=work.Totals[3];
     target.Excluded=work.Totals[2]+work.Totals[3];
     target.NoRoad=work.Totals[4];target.Reached=work.Totals[5];
     Interlocked.Add(ref buildingAccessAReused,target.Reached+target.NoRoad);
    }
    return true;
   }

   bool CheckStationBindings(long deadline,out bool usable){
    usable=false;
    while(Stopwatch.GetTimestamp()<deadline){
     IStopData stop;
     bool boarding=!checkedBoard;
     if(boarding){
      if(!checkBoard.MoveNext()){checkedBoard=true;continue;}
      stop=checkBoard.Current.Key;
     }else{
      if(!checkAlight.MoveNext()){checkedAlight=true;usable=true;return true;}
      stop=checkAlight.Current.Key;
     }
     var physical=stop as ObjectData;
     if(physical==null || physical.m_objectID==0)return true;
     WalkAnchorSpatialIndex.QueryKey key;bool usesGrid;uint directRoad;
     if(!TryReadCurrentStationAnchorBinding(stop,boarding,out key,out usesGrid,out directRoad) ||
        !spatial.MatchesBinding(key,usesGrid,directRoad))changedBindings[physical.m_objectID]=0;
    }
    return false;
   }

   bool BindSourceRows(long deadline,out bool complete){
    // Only this portion runs on the simulator and touches native references.
    complete=false;
    while(Stopwatch.GetTimestamp()<deadline){
     if(bindingPhase==0){
      if(!stage.MoveNext()){bindingPhase++;continue;}
      var pair=stage.Current;
      var row=pair.Value;
      if(work.DirtyBuildings.ContainsKey(row.RegisteredId))continue;
      var doors=new StageDoorAnchor[row.Doors.Length];
      for(int i=0;i<doors.Length;i++){
       // A stage door can have a known anchor shared by a different
       // building even when this building has no proved origin OD.
       doors[i]=row.Doors[i];
       if(doors[i].Anchor>=0)doors[i].Anchor=work.Ids.Walk.Include(doors[i].Anchor);
      }
      retainedStage.Add(pair.Key,new StageBuildingRow{Prefab=row.Prefab,Position=row.Position,Angle=row.Angle,
       RegisteredId=row.RegisteredId,Stops=row.Stops,Doors=doors});
     }else if(bindingPhase==1){
      if(!anchors.MoveNext()){
       if(retainedAnchors.Count!=work.Ids.Walk.Count)return true;
       bindingPhase++;continue;
      }
      var pair=anchors.Current;
      int id;
      if(work.Ids.Walk.Find(pair.Value,out id))retainedAnchors.Add(pair.Key,id);
     }else if(bindingPhase==2 || bindingPhase==3){
      var stationRows=bindingPhase==2?board:alight;
      if(!stationRows.MoveNext()){bindingPhase++;continue;}
      var pair=stationRows.Current;
      var station=pair.Key as ObjectData;
      if(station==null || station.m_objectID==0)return true;
      if(!work.DirtyStations.ContainsKey(station.m_objectID)){
       var retained=bindingPhase==2?retainedBoard:retainedAlight;
       retained.Add(pair.Key,pair.Value);
      }
     }else{
      if(!visited.MoveNext()){
       complete=dirtyBuildings.Count==work.DirtyBuildings.Count;
       return true;
      }
      uint id=visited.Current.Key;
      if(!work.DirtyBuildings.ContainsKey(id))continue;
      var building=target.Objects.GetObject(id) as BuildingData;
      if(building==null || building.m_objectID!=id || !Object.ReferenceEquals(building.m_gameState,target.World.State))return true;
      dirtyBuildings.Add(building);
     }
    }
    return false;
   }
  }

  sealed class RemovalNumericWork {
   readonly int epoch;
   readonly BuildingAccessAIndex.BuildingAPatch patch;
   readonly BuildingAccessAIndex oldAccess,retainedAccess;
   readonly Dictionary<BuildingRoadKey,uint> previousDistances;
   readonly List<BuildingWalkRow> previousRows;
   readonly WalkAnchorSpatialIndex oldSpatial;
   readonly int[] oldCells,newCells;
   readonly uint[] oldRoads,newRoads;
   readonly long buildingCount;
   public readonly Dictionary<BuildingRoadKey,uint> Distances=new Dictionary<BuildingRoadKey,uint>();
   public readonly Dictionary<uint,byte> DirtyBuildings=new Dictionary<uint,byte>(),DirtyStations;
   public readonly BuildingAccessAIndex.RetainedNumericIds Ids=new BuildingAccessAIndex.RetainedNumericIds();
   public readonly long[] Totals=new long[6];
   public List<BuildingWalkRow> Rows;
   public WalkAnchorSpatialIndex Spatial;
   public volatile bool Started;
   public volatile int Result,Step;
   public RemovalNumericWork(int epoch,BuildingAccessAIndex.BuildingAPatch patch,BuildingAccessAIndex oldAccess,
      BuildingAccessAIndex retainedAccess,Dictionary<BuildingRoadKey,uint> previousDistances,
      List<BuildingWalkRow> previousRows,WalkAnchorSpatialIndex oldSpatial,int[] oldCells,int[] newCells,
      uint[] oldRoads,uint[] newRoads,Dictionary<uint,byte> changedBindings,long buildingCount){
    this.epoch=epoch;this.patch=patch;this.oldAccess=oldAccess;this.retainedAccess=retainedAccess;
    this.previousDistances=previousDistances;this.previousRows=previousRows;this.oldSpatial=oldSpatial;
    this.oldCells=oldCells;this.newCells=newCells;this.oldRoads=oldRoads;this.newRoads=newRoads;
    DirtyStations=changedBindings;this.buildingCount=buildingCount;
   }
   public void Cancel(){Interlocked.CompareExchange(ref Result,2,0);}
   bool Active(){return Result==0 && Epoch()==epoch;}
   public void Run(){
    try{
     if(!Active())return;
     Started=true;Step=1;
     var affected=new List<WalkAnchorSpatialIndex.QueryKey>();
     if(!oldSpatial.CopyAffected(oldCells,newCells,oldRoads,newRoads,affected))return;
     Step=2;
     var users=new List<BuildingAccessAIndex.DirtyUser>();
     if(!patch.CopyDirtyUsers(true,false,users))return;
     foreach(var user in users)DirtyBuildings[user.Building]=0;
     foreach(var key in affected){
      if(key.Kind==WalkAnchorSpatialIndex.QueryKind.Entrance)DirtyBuildings[key.Subject]=0;
      else DirtyStations[key.Subject]=0;
     }
     Step=3;
     if(!patch.AddStationBuildings(DirtyStations,DirtyBuildings,Active) || DirtyBuildings.Count>=buildingCount)return;
     Step=4;
     if(!patch.CopyRetained(oldAccess,retainedAccess,previousDistances,DirtyBuildings,Distances,Ids,Totals,Active))return;
     Step=5;
     if(previousRows!=null){
      Rows=new List<BuildingWalkRow>(previousRows.Count);
      foreach(var row in previousRows){
       if(!Active())return;
       var retainedRow=row;
       if(DirtyBuildings.ContainsKey(row.Building))continue;
       if(row.MissingAnchor==0){
        int from,to;
        if(!Ids.Walk.Find(row.Key.From,out from) || !Ids.Walk.Find(row.Key.To,out to))return;
        retainedRow.Key=new BuildingRoadKey(from,to,row.Key.Seed);
        if(!Distances.ContainsKey(retainedRow.Key))return;
       }
       Rows.Add(retainedRow);
      }
     }
     Step=6;
     Spatial=oldSpatial.CopyRetained(DirtyBuildings,DirtyStations,Active);
     if(Spatial!=null && Active()){Step=7;Interlocked.CompareExchange(ref Result,1,0);}
    }catch(Exception){}
    finally{Cancel();}
   }
  }
 }
}

