using System;
using System.Collections.Generic;
using System.Reflection;

public static partial class CIM2WalkTiming {
 const int NativeBuildingWalkRadius=30720,NativeAnchorHalfHeight=102400;
 const string NativeAnchorCapabilityField="CIM2_WalkNativeAnchorBoundsVerified";
 static readonly bool NativeAnchorShadowVerified=HasNativeAnchorShadowCapability();
 sealed class PublishedAnchorSpatial {
  public readonly GameState World;
  public readonly int Epoch;
  public readonly WalkAnchorSpatialIndex Index;
  public PublishedAnchorSpatial(Preparation owner,WalkAnchorSpatialIndex index){
   World=owner.State;Epoch=owner.Epoch;Index=index;
  }
 }
 static PublishedAnchorSpatial publishedAnchorSpatial;
 static int lastAnchorEpoch=-1,lastAnchorQueryCount,lastAnchorFailure,lastAnchorKind=-1,lastAnchorDetail;
 static uint lastAnchorSubject;
 static long lastAnchorBytes;
 static bool lastAnchorComplete;
 static readonly Dictionary<Type,bool> nativeDoorTypes=new Dictionary<Type,bool>();
 static readonly Type[] doorSeedType={typeof(ulong).MakeByRefType()};

 static bool HasNativeAnchorShadowCapability(){
  try{
   var capability=typeof(CIM2WalkTiming).GetField(NativeAnchorCapabilityField,BindingFlags.NonPublic|BindingFlags.Static);
   return capability!=null && capability.IsLiteral && capability.FieldType==typeof(bool) &&
    (bool)capability.GetRawConstantValue();
  }catch(Exception){return false;}
 }
 static bool NativeDoorMethodMatches(PlacementData placement,Type declaring){
  var type=placement.GetType();
  lock(gate){
   bool known;
   if(nativeDoorTypes.TryGetValue(type,out known))return known;
   var method=type.GetMethod("GetDoorPosition",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,
    null,doorSeedType,null);
   known=method!=null && Object.ReferenceEquals(method.DeclaringType,declaring);
   nativeDoorTypes.Add(type,known);return known;
  }
 }
 static void ObserveNativeAnchorRange(WalkAnchorSpatialIndex index,WalkAnchorSpatialIndex.QueryKey key,
    FixedVector3D door,int radius,uint directRoad){
  // The stock walk=true branch passes these bounds to GetLargeObjects. Reject
  // inputs for which its Int32 box arithmetic cannot be reproduced exactly.
  if(radius<=0 || (long)door.x-radius<int.MinValue || (long)door.x+radius>int.MaxValue ||
     (long)door.z-radius<int.MinValue || (long)door.z+radius>int.MaxValue ||
     (long)door.y-NativeAnchorHalfHeight<int.MinValue || (long)door.y+NativeAnchorHalfHeight>int.MaxValue){
   index.Invalidate(key.Subject,key.Kind,WalkAnchorSpatialIndex.FailureDetail.InvalidBounds);return;
  }
  index.Add(key,true,door.x-radius,door.x+radius,door.z-radius,door.z+radius,directRoad);
 }
 static void ObserveNativeBuildingBounds(WalkAnchorSpatialIndex index,BuildingData building,FixedVector3D door){
  try{
   if(!NativeDoorMethodMatches(building,typeof(BuildingData))){
    index.Invalidate(building.m_objectID,WalkAnchorSpatialIndex.QueryKind.Entrance,WalkAnchorSpatialIndex.FailureDetail.DoorDispatch);return;
   }
   var key=new WalkAnchorSpatialIndex.QueryKey{Subject=building.m_objectID,X=door.x,Y=door.y,Z=door.z,
    Kind=WalkAnchorSpatialIndex.QueryKind.Entrance};
   ObserveNativeAnchorRange(index,key,door,NativeBuildingWalkRadius,0);
  }catch(Exception){index.Invalidate(building.m_objectID,WalkAnchorSpatialIndex.QueryKind.Entrance,WalkAnchorSpatialIndex.FailureDetail.ObservationError);}
 }
 static void ObserveNativeStationBounds(WalkAnchorSpatialIndex index,StopData stop,bool boarding,int citizen,bool dedicated,RoadData road){
  var kind=boarding?WalkAnchorSpatialIndex.QueryKind.StationBoard:WalkAnchorSpatialIndex.QueryKind.StationAlight;
  try{
   var position=stop.m_position;
   var key=new WalkAnchorSpatialIndex.QueryKey{Subject=stop.m_objectID,X=position.x,Y=position.y,Z=position.z,
    Kind=kind};
   if(dedicated){
    if(road==null || road.m_objectID==0){index.Invalidate(stop.m_objectID,kind,WalkAnchorSpatialIndex.FailureDetail.RoadIdentity);return;}
    index.Add(key,false,0,0,0,0,road.m_objectID);return;
   }
   if(!NativeDoorMethodMatches(stop,typeof(PlacementData))){
    index.Invalidate(stop.m_objectID,kind,WalkAnchorSpatialIndex.FailureDetail.DoorDispatch);return;
   }
   if(stop.m_prefabObject==null){index.Invalidate(stop.m_objectID,kind,WalkAnchorSpatialIndex.FailureDetail.StationPrefab);return;}
   if(road!=null && road.m_objectID==0){index.Invalidate(stop.m_objectID,kind,WalkAnchorSpatialIndex.FailureDetail.RoadIdentity);return;}
   ulong localSeed=FixedMath.CalculateSeed(citizen);
   var door=stop.GetDoorPosition(ref localSeed);
   ObserveNativeAnchorRange(index,key,door,stop.m_prefabObject.GetCatchmentArea(),road==null?0U:road.m_objectID);
  }catch(Exception){index.Invalidate(stop.m_objectID,kind,WalkAnchorSpatialIndex.FailureDetail.ObservationError);}
 }
 // Called from the same owner lock that publishes the full building table.
 static void PublishAnchorSpatial(Preparation owner,WalkAnchorSpatialIndex index){
  lastAnchorEpoch=owner.Epoch;
  lastAnchorComplete=index!=null && index.Seal();
  lastAnchorQueryCount=index==null?0:index.QueryCount;
  lastAnchorBytes=index==null?0:index.Bytes;
  lastAnchorFailure=(int)(index==null?WalkAnchorSpatialIndex.IndexFailure.NotCaptured:index.Failure);
  lastAnchorSubject=index==null?0U:index.FailureSubject;
  lastAnchorKind=lastAnchorSubject==0?-1:(int)index.FailureKind;
  lastAnchorDetail=index==null?0:(int)index.Detail;
  publishedAnchorSpatial=lastAnchorComplete?new PublishedAnchorSpatial(owner,index):null;
 }
 // Capability, attempted publication epoch, failure, keys, bytes, complete,
 // then the first failure's persistent subject ID, query kind and detail.
 public static long[] GetWalkAnchorSpatialDiagnostics(){
  lock(gate)return new long[]{NativeAnchorShadowVerified?1:0,lastAnchorEpoch,lastAnchorFailure,
   lastAnchorQueryCount,lastAnchorBytes,lastAnchorComplete?1:0,lastAnchorSubject,lastAnchorKind,lastAnchorDetail};
 }
 internal static bool TryGetFrozenWalkAnchorIndex(GameState state,int sourceEpoch,out WalkAnchorSpatialIndex index){
  lock(gate){
   var snapshot=publishedAnchorSpatial;
   index=snapshot!=null && snapshot.Epoch==sourceEpoch && Object.ReferenceEquals(snapshot.World,state)?snapshot.Index:null;
   return index!=null;
  }
 }
 static void ClearAnchorSpatial(GameState state){
  lock(gate)if(publishedAnchorSpatial!=null && Object.ReferenceEquals(publishedAnchorSpatial.World,state))
   publishedAnchorSpatial=null;
 }
 // Pass the current owner-observed branch and binding, not the old road
 // ID. A missing key or unproved current binding requires a native query.
 internal static bool MatchesFrozenWalkAnchorBinding(GameState state,int sourceEpoch,
    WalkAnchorSpatialIndex.QueryKey key,bool spatial,uint directRoad){
  lock(gate){
   var snapshot=publishedAnchorSpatial;
   return snapshot!=null && snapshot.Epoch==sourceEpoch && Object.ReferenceEquals(snapshot.World,state) &&
    snapshot.Index.MatchesBinding(key,spatial,directRoad);
  }
 }
 internal static bool TryCopyAffectedWalkAnchors(GameState state,int sourceEpoch,
    int[] oldCells,int[] newCells,uint[] oldRoads,uint[] newRoads,List<WalkAnchorSpatialIndex.QueryKey> output){
  if(output==null)return false;
  PublishedAnchorSpatial snapshot;
  lock(gate){
   snapshot=publishedAnchorSpatial;
   if(snapshot==null || snapshot.Epoch!=sourceEpoch || !Object.ReferenceEquals(snapshot.World,state))return false;
  }
  var matches=new List<WalkAnchorSpatialIndex.QueryKey>();
  if(!snapshot.Index.CopyAffected(oldCells,newCells,oldRoads,newRoads,matches))return false;
  lock(gate){
   if(!Object.ReferenceEquals(publishedAnchorSpatial,snapshot))return false;
   output.AddRange(matches);return true;
  }
 }
}
