// Compile-only native surface and controllable queue for the CLR contract harness.
// No contract type is merged into the game; the helper's references bind to originals.
using System;
public static class SessionData { public static bool m_multiPlayer; }
public class GameState { public uint m_simulationFrame; public TransportManager m_transportManager; public PathManager m_pathManager; }
public class TransportManager { public LineData m_firstLine; }
public class VehicleTypeObject { public bool m_trackVehicle,m_trolleyVehicle,m_waterVehicle,m_stopMonorailSide; }
public class ObjectData { public uint m_objectID; }
public class LineData:ObjectData {
 public LineData m_nextLine; public Vehicle[] m_vehicles; public Stop[] m_stops; public VehicleTypeObject m_type;
 public long m_lineEditTime; public bool m_active;
 public class Vehicle { public LineData m_line; public VehicleData m_vehicle; public long m_departure,m_nextDeparture; public int m_nextStopIndex,m_waitingForPath=-1; }
 public class Stop { public IStopData m_stop; public Vehicle m_stoppedVehicle; }
}
public interface IStopData { RoadData GetRoad(); int GetLaneIndex(RoadData road,bool end); int GetLanePosition(RoadData road,bool end); }
public class RoadType { public enum Type {AnyRoadType=-1,Road=0,Track=1,Tram=2,Trolley=3,Monorail=4} public Type m_type; }
public class RoadData:ObjectData { public int m_length,m_crossWalkState1,m_crossWalkState2; public RoadType m_type; public RoadLane[] m_lanes; public RoadPathSegment m_roadSegmentA,m_roadSegmentB; }
public class RoadLane { public static int Forward=256,Backward=512,Cars=16777216; public int m_length,m_typeMask; public RoadLaneDestination m_destinations; }
public class RoadLaneDestination { public RoadData m_road; public int m_lane,m_types; public RoadLaneDestination m_next; public VehicleData m_reserved; }
public class PathManager {
 public static RoadPathSegment[] NextResult; public static System.Action<PathFindAction> OnQuery;
 public int Calls,LastLayer=-1; public PathFindAction Last;
 internal class Layer { internal object m_queueLock=new object();internal bool m_destroyed; }
 internal Layer[] m_layers=new Layer[]{new Layer()};
 public class Segment { public uint m_length; public Segment[] m_connectedTo; }
 public class Action { public bool m_ready; internal virtual void Execute(Layer layer){m_ready=true;} }
 public class AddSegmentAction:Action {}
 public class RemoveSegmentAction:Action {}
 public class UpdateSegmentAction:Action {}
 public class PathFindAction:Action {
  public struct SegmentItem {public Segment m_segment;public int m_offset;}
  public SegmentItem[] m_startSegments,m_endSegments; public Segment[] m_result; public uint m_length,m_requiredMask,m_groupPenalty,m_qualityPenalty,m_costPenalty; public ulong m_randomSeed;
  internal override void Execute(Layer layer){
   if(OnQuery!=null)OnQuery(this);else m_result=NextResult;
   base.Execute(layer);
  }
  public PathFindAction(uint mask,uint group,uint quality,uint cost,Segment start,int startOffset,Segment end,int endOffset,ulong seed){m_requiredMask=mask;m_groupPenalty=group;m_qualityPenalty=quality;m_costPenalty=cost;m_randomSeed=seed;m_startSegments=new SegmentItem[]{new SegmentItem{m_segment=start,m_offset=startOffset}};m_endSegments=new SegmentItem[]{new SegmentItem{m_segment=end,m_offset=endOffset}};}
 }
 public void AddAction(int layer,Action request){Calls++;LastLayer=layer;Last=(PathFindAction)request;}
 public void Complete(){Last.Execute(m_layers[0]);}
}
public class RoadPathSegment:PathManager.Segment { public RoadData m_road; public int m_minLane,m_maxLane; }
public class VehicleData {
 public enum ErrorState {NoError=0,WaitingSpace=1,FatalError=2,PathObsolete=3,Stopped=4,Parked=5,Deleted=6}
 public struct FrameData { public int m_segmentIndex,m_segmentPos,m_prevLaneIndex,m_laneIndex,m_targetLane,m_nextLaneIndex,m_speed,m_acceleration,m_laneChange,m_direction; }
 public static bool ThrowDuringRelease;
 public GameState m_gameState; public VehicleData m_leader,m_trailer; public RoadPathSegment[] m_path; public FrameData m_frameData1,m_frameData2; public ErrorState m_errorState; public int m_totalLength,m_stopTimer,m_endLane,m_endPos,m_passengerCount,m_distance; public LineData.Vehicle m_lineVehicle;
 public void RemoveReserved(RoadData road,RoadLane lane,RoadLaneDestination dest){if(dest==null||!Object.ReferenceEquals(dest.m_reserved,this))return;if((lane.m_typeMask&RoadLane.Forward)!=0){if(road.m_crossWalkState2<0)road.m_crossWalkState2+=2;}else if(road.m_crossWalkState1<0)road.m_crossWalkState1+=2;RoadLane other=dest.m_road.m_lanes[dest.m_lane];if((other.m_typeMask&RoadLane.Forward)!=0){if(dest.m_road.m_crossWalkState1<0)dest.m_road.m_crossWalkState1+=2;}else if(dest.m_road.m_crossWalkState2<0)dest.m_road.m_crossWalkState2+=2;dest.m_reserved=null;if(ThrowDuringRelease)throw new InvalidOperationException("Injected after native reservation side effects");}
}
