// Compile-time contracts only. These types are NEVER merged into the game.
using System;
public class GameState { public TransportManager m_transportManager; public DateTime m_simulationTime; public int m_frameTimeSpan, m_citizenSpeed; }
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
 public class Layer { public bool CIM2_TransitLayer; public void AddAction(Action action) {} }
 public class PathFindAction : Action {
  public struct SegmentItem { public Segment m_segment; public int m_offset; }
  public object CIM2_TransitSnapshot, CIM2_TransitJob; public uint m_requiredMask,m_qualityPenalty,m_costPenalty,m_groupPenalty; public SegmentItem[] m_endSegments;
  public SegmentItem[] m_startSegments; public Segment[] m_result; public uint m_length; public ulong m_randomSeed;
 }
}
public class TransportPathSegment : PathManager.Segment { public LineData m_line; public int m_stopIndex; }

public class BuildingData : ObjectData {}
public class CitizenData { public GameState m_gameState;public int m_citizenID; public PathManager.PathFindAction m_pathFindAction; public BuildingData m_sourceLocation,m_targetLocation; }
