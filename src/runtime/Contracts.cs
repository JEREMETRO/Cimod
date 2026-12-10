// Compile-time contracts only. These types are NEVER merged into the game.
using System;
public class GameState { public object FixtureWalkHandle; public TransportManager m_transportManager; public DateTime m_simulationTime; public int m_frameTimeSpan, m_citizenSpeed; }
public class TransportManager { public LineData m_firstLine; }
public class ObjectData : IDataContainer { public GameState m_gameState; public uint m_objectID; }
public interface IDataContainer {}
public interface IStopData { bool CanStopHere(); int GetQuality(); }
public class LineData : ObjectData {
 public int GetZone(int stopIndex){return 0;}
 public bool m_active, m_complete; public long m_estimatedDuration,m_departureOffset; public LineData m_nextLine;
 public Stop[] m_stops; public TimeTable[] m_timeTables;
 public class Stop { public IStopData m_stop; public long m_timeOffset; public bool m_pathDirty; public PathManager.PathFindAction m_pathFind; public TransportPathSegment m_segment; }
 public class TimeTable { public int m_activeDays; public TimeTableRow[] m_rows; }
 public struct TimeTableRow { public long m_departure; }
}
public class PathManager {
 public class Segment { public uint m_length,m_typeMask,m_quality,m_cost; public IDataContainer m_groupObject; public Segment[] m_connectedFrom,m_connectedTo; public virtual uint GetConnectionLengthFrom(int i) { return 0; } public virtual uint GetConnectionLengthTo(int i){return 0;} }
 public class Action { public bool m_ready; public void Execute(Layer layer) {} }
 public class Layer { public object CIM2_WalkQueueGate(){return this;} public bool CIM2_TransitLayer; public void AddAction(Action action) {} }
 public class PathFindAction : Action {
  public struct SegmentItem { public Segment m_segment; public int m_offset; }
  public object CIM2_TransitSnapshot, CIM2_TransitJob, CIM2_AccessWalk; internal int CIM2_TransitTaste; public uint m_requiredMask,m_qualityPenalty,m_costPenalty,m_groupPenalty; public SegmentItem[] m_endSegments;
  public SegmentItem[] m_startSegments; public Segment[] m_result; public uint m_length; public ulong m_randomSeed;
 }
}
public class TransportPathSegment : PathManager.Segment { public LineData m_line; public int m_stopIndex; }

public class BuildingData : ObjectData {}
public class CitizenData { public GameState m_gameState;public int m_citizenID; public PathManager.PathFindAction m_pathFindAction; public BuildingData m_sourceLocation,m_targetLocation; }

// Compile-time native contract. The importer binds these calls to the independently
// installed walk helper. Standalone fixture tests use their supplied edge lengths.
public static class CIM2WalkTiming {
 public static void BindAccessEndpoints(PathManager.PathFindAction a,BuildingData o,BuildingData d,int citizen,ulong seed){}
 public static int GameAccessView(object h,PathManager.PathFindAction a,out PathManager.PathFindAction.SegmentItem[] starts,out PathManager.PathFindAction.SegmentItem[] ends){starts=a.m_startSegments;ends=a.m_endSegments;return 1;}
 public static int GameAccessViewWithDeadline(object h,PathManager.PathFindAction a,long deadline,out PathManager.PathFindAction.SegmentItem[] starts,out PathManager.PathFindAction.SegmentItem[] ends){return GameAccessView(h,a,out starts,out ends);}
 public static int AccessView(object h,object r,PathManager.PathFindAction a,out PathManager.PathFindAction.SegmentItem[] starts,out PathManager.PathFindAction.SegmentItem[] ends){starts=ends=null;return 3;}
 public static bool AccessHasCompletion(object access,PathManager.Segment terminal){return false;}
 public static bool GameAccessCurrent(PathManager.PathFindAction a){return true;}
 public static void ForgetAccess(PathManager.PathFindAction a){}
 sealed class FixtureWalk {
  public GameState State;
  public System.Collections.Hashtable Index=new System.Collections.Hashtable();
  public System.Collections.ArrayList Nodes=new System.Collections.ArrayList();
 }
 public static object GameWalkHandle(GameState state){if(state==null)return null;return state.FixtureWalkHandle??(state.FixtureWalkHandle=new FixtureWalk{State=state});}
 public static bool Hold(GameState state,PathManager.PathFindAction action,out object handle){handle=GameWalkHandle(state);return false;}
 public static PathManager.PathFindAction TakeWake(GameState state,out bool valid){valid=false;return null;}
 public static void InvalidateWalkRoads(){}
 public static void Forget(PathManager.PathFindAction action){}
 public static void DeferWake(GameState state,PathManager.PathFindAction action){}
 public static int InspectStatus(object handle,GameState state){var fixture=handle as FixtureWalk;return fixture!=null && fixture.State==state?1:2;}
 public static int Row(object handle,PathManager.Segment node){
  var fixture=(FixtureWalk)handle;
  object index=fixture.Index[node];if(index!=null)return (int)index;
  int row=fixture.Nodes.Add(node);fixture.Index.Add(node,row);return row;
 }
 public static uint To(object handle,int row,int slot){return ((PathManager.Segment)((FixtureWalk)handle).Nodes[row]).GetConnectionLengthTo(slot);}
 public static int TryGetDirectedTransferWalk(object handle,TransportPathSegment from,TransportPathSegment to,out long fixedLength){
  fixedLength=0;if(handle==null)return 0;
  if(to.m_connectedFrom!=null)for(int i=0;i<to.m_connectedFrom.Length;i++)if(to.m_connectedFrom[i]==from){fixedLength=to.GetConnectionLengthFrom(i)/2;return 1;}
  return 4;
 }
 public static uint From(object handle,int row,int slot){return ((PathManager.Segment)((FixtureWalk)handle).Nodes[row]).GetConnectionLengthFrom(slot);}
}
