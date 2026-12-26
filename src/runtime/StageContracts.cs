// Compile-time shapes only. Never imported into the game.
using System;
public class OwnerBase {}
public class CompanyData:OwnerBase { public int m_overcrowding; }
public interface IDataContainer {}
public class ObjectData:IDataContainer { public GameState m_gameState; public OwnerBase m_owner; public uint m_objectID; }
public class GameState { public object FixtureWalkHandle; public TransportManager m_transportManager; public DateTime m_simulationTime; public int m_frameTimeSpan,m_citizenSpeed; }
public class TransportManager { public LineData m_firstLine; }
public interface IStopData { bool CanStopHere(); int GetQuality(); }
public struct FixedVector3D {public int x,y,z;}
public struct JunctionRoad {public RoadData m_road;}
public class JunctionData {public JunctionRoad[] m_roads;}
public class RoadLane {public static int Sidewalk=65536,Backward=512;public int m_length,m_typeMask,m_offset;}
public class RoadType {public int m_platformWidth;}
public class RoadData:ObjectData {public RoadLane[] m_lanes;public RoadType m_type=new RoadType();public RoadPathSegment m_walkSegmentA,m_walkSegmentB;public JunctionData m_startJunction,m_endJunction;}
public class StopData:IStopData {public RoadData Road;public int Position,Lane;public bool CanStopHere(){return true;}public int GetQuality(){return 100;}public RoadData GetRoad(){return Road;}public int GetWaitingLaneIndex(){return Lane;}public int GetLaneIndex(RoadData road,bool vehicle){return Lane;}public int GetLanePosition(RoadData road,bool vehicle){return Position;}}
public class VehicleTypeObject {public string m_id;}
public class CharacterData {
 public bool m_atDestination;public int m_laneOffset;
 public int GetJunctionPos(RoadData road,int lane,bool end){
  var j=end?road.m_endJunction:road.m_startJunction;if(j==null || j.m_roads==null)return -1;
  for(int i=0;i<j.m_roads.Length;i++)if(j.m_roads[i].m_road==road)
   return i*4+(lane==road.m_lanes.Length-1?(end?3:0):(end?0:3));
  return -1;
 }
 public int GetLaneFromJunctionState(RoadData road,int state){return (state&3)==0?road.m_lanes.Length-1:road.m_lanes.Length-2;}
 public static int GetLaneOffset(RoadLane lane,int offset){return lane.m_offset;}
 public FixedVector3D CalculateJunctionCurve(JunctionData j,int a,int b,int pos,ref int n,ref RoadData road,ref int height){n=2;height=0;return new FixedVector3D();}
}
public class VehicleData {
 public enum ErrorState { None,Other,Broken }
 public ErrorState m_errorState; public int m_passengerCount,m_stopTimer;
 public int GetCapacity(){return 40;} public static int TransferSegmentPos(int p,RoadLane a,RoadLane b){return p;}
}
public class LineData:ObjectData {
 public int[] TestZones;public int GetZone(int i){return TestZones==null?0:TestZones[i];}
 public bool m_active,m_complete; public LineData m_nextLine; public Stop[] m_stops;
 public VehicleTypeObject m_type; public long m_lineEditTime;
 public TimeTable[] m_timeTables;
 public class TimeTable {public int m_activeDays;public TimeTableRow[] m_rows;}
 public struct TimeTableRow {public long m_departure;}
 public class Stop { public LineData m_line; public IStopData m_stop; public RoadPathSegment[] m_path;
  public bool m_pathDirty; public TransportPathSegment m_segment; public Vehicle m_stoppedVehicle;
  public long m_timeOffset; public int m_passengerCount;
 }
 public class Vehicle { public LineData m_line; public VehicleData m_vehicle;
  public int m_waitingForPath,m_nextStopIndex; public long m_nextDeparture,m_departure;
 }
}
public class PathManager { public class Segment { public uint m_typeMask,m_length,m_cost,m_quality; public IDataContainer m_groupObject; public Segment[] m_connectedFrom,m_connectedTo; public virtual uint GetConnectionLengthFrom(int i){return 0;} public virtual uint GetConnectionLengthTo(int i){return 0;} } }
public class RoadPathSegment:PathManager.Segment { public RoadData m_road; public int m_minLane,m_maxLane; }
public class TransportPathSegment:PathManager.Segment { public LineData m_line; public int m_stopIndex; }
public class BuildingData:ObjectData {}
public class CitizenData {
 public GameState m_gameState; public int m_timer,m_transportIndex,m_citizenID;
 public CharacterData m_character; public PathData m_transportPath; public BuildingData m_targetLocation;
 public LineData.Stop m_currentStop; public LineData.Vehicle m_currentTransport;
 public class PathData {
  public uint m_length; public PathManager.Segment[] m_path; public long[] m_segmentCost; public long m_pathFindTime;
  public PathManager.Segment m_startSegment1,m_startSegment2,m_endSegment1,m_endSegment2;
 }
 public void SetCurrentStop(LineData.Stop stop){
  if(m_currentStop==stop)return;
  if(m_currentStop!=null)m_currentStop.m_passengerCount--;
  m_currentStop=stop;if(stop!=null)stop.m_passengerCount++;
 }
}

public static class CIM2WalkTiming {
 public delegate object PublishedStageHandleFixture(GameState state);
 public delegate int PublishedStageTransferFixture(GameState state,TransportPathSegment from,TransportPathSegment to,out long length);
 public delegate int PublishedStageBuildingFixture(GameState state,BuildingData building,int citizenId,IStopData alight,out long length);
 public static PublishedStageHandleFixture TestStagePublishedHandle;
 public static PublishedStageTransferFixture TestStagePublishedTransfer;
 public static PublishedStageBuildingFixture TestStagePublishedBuilding;
 public static object PublishedStageWalkHandle(GameState state){
  return TestStagePublishedHandle==null?null:TestStagePublishedHandle(state);
 }
 public static int TryGetPublishedStageTransferWalk(object handle,GameState state,TransportPathSegment from,
                                                   TransportPathSegment to,out long length){
  if(TestStagePublishedTransfer!=null && handle!=null)return TestStagePublishedTransfer(state,from,to,out length);
  length=-1;return 0;
 }
 public static int TryGetPublishedStageBuildingWalk(object handle,GameState state,BuildingData building,int citizenId,
                                                   IStopData alight,out long length){
  if(TestStagePublishedBuilding!=null && handle!=null)return TestStagePublishedBuilding(state,building,citizenId,alight,out length);
  length=-1;return 0;
 }
 public delegate int NearbyAlightFixture(GameState state,IStopData source,IStopData target,out long length);
 public static NearbyAlightFixture TestNearbyAlightWalk;
 public static int TestNearbyEpoch;
 public static int NearbyAlightEpoch(GameState state){return state==null?-1:TestNearbyEpoch;}
 public static bool TestNearbyPressure;
 public static bool RegisterNearbyAlightWalk(GameState state,IStopData source,IStopData target){
  long ignored;int status=TryGetNearbyAlightWalk(state,source,target,out ignored);
  return status!=0 || !TestNearbyPressure;
 }
 public static int TryGetNearbyAlightWalk(GameState state,IStopData source,IStopData target,out long fixedLength){
  if(TestNearbyAlightWalk!=null)return TestNearbyAlightWalk(state,source,target,out fixedLength);
  fixedLength=-1;return 3;
 }
 public sealed class FixturePlanningLayout {
  public readonly System.Collections.Hashtable Forward=new System.Collections.Hashtable();
 }
 public static FixturePlanningLayout TestPlanningLayout;
 public static object PlanningLayoutKey(object handle){return handle==null?null:TestPlanningLayout;}
 public static PathManager.Segment[] PlanningLinks(object handle,PathManager.Segment node,bool reverse){
  var layout=PlanningLayoutKey(handle) as FixturePlanningLayout;
  return layout==null?(reverse?node.m_connectedFrom:node.m_connectedTo):layout.Forward[node] as PathManager.Segment[];
 }
 public static object GameWalkRoadAccessHandle(GameState state){return GameWalkHandle(state);}
 public static object GameStationReadHandle(GameState state){return GameWalkHandle(state);}
 public static bool PrioritizeStationPair(object handle,GameState state,int pair){return false;}
 public static int StationReadStatus(object handle,GameState state){return InspectStatus(handle,state);}
 public static int StationReadRow(object handle,GameState state,PathManager.Segment node){return Row(handle,node);}
 public static int TryReadStationDistance(object handle,GameState state,int row,int slot,bool reverse,out int pair,out uint distance){
  pair=-1;distance=reverse?From(handle,row,slot):To(handle,row,slot);return distance==uint.MaxValue?4:1;
 }
 public static int TryReadStationTransfer(object handle,GameState state,TransportPathSegment from,TransportPathSegment to,out int pair,out uint distance){
  pair=-1;long value;int status=TryGetDirectedTransferWalk(handle,from,to,out value);distance=(uint)(value*2);return status;
 }
 public static int TryReadStationPlatform(object handle,GameState state,IStopData stop,out int pair,out uint distance){
  pair=-1;long value;int status=TryGetPlatformWalk(handle,stop,state,out value);distance=(uint)(value*2);return status;
 }
 sealed class FixtureWalk {
  public GameState State;
  public System.Collections.Hashtable Index=new System.Collections.Hashtable();
  public System.Collections.ArrayList Nodes=new System.Collections.ArrayList();
 }
 public static object GameWalkHandle(GameState state){if(state==null)return null;return state.FixtureWalkHandle??(state.FixtureWalkHandle=new FixtureWalk{State=state});}
 public static int InspectStatus(object handle,GameState state){var fixture=handle as FixtureWalk;return fixture!=null && fixture.State==state?1:2;}
 public static int Row(object handle,PathManager.Segment node){
  var fixture=(FixtureWalk)handle;
  object index=fixture.Index[node];if(index!=null)return (int)index;
  int row=fixture.Nodes.Add(node);fixture.Index.Add(node,row);return row;
 }
 public static uint To(object handle,int row,int slot){return ((PathManager.Segment)((FixtureWalk)handle).Nodes[row]).GetConnectionLengthTo(slot);}
 public static int TryGetPlatformWalk(object handle,IStopData stop,GameState state,out long length){length=0;return handle!=null && stop!=null?1:0;}
 public static int TryGetDirectedTransferWalk(object handle,TransportPathSegment from,TransportPathSegment to,out long fixedLength){
  fixedLength=0;if(handle==null)return 0;
  if(to.m_connectedFrom!=null)for(int i=0;i<to.m_connectedFrom.Length;i++)if(to.m_connectedFrom[i]==from){fixedLength=to.GetConnectionLengthFrom(i)/2;return 1;}
  return 4;
 }
 public static uint From(object handle,int row,int slot){return ((PathManager.Segment)((FixtureWalk)handle).Nodes[row]).GetConnectionLengthFrom(slot);}
}
