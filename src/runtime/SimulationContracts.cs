// Compile-only contracts. No type in this file is merged into the game.
using System;
using System.Collections;
public class LineData {}
public class PathManager {
 public class Segment { public int m_startOffset,CIM2_PreviousOffset; public long CIM2_OffsetSequence; }
 public class Action { public Action m_next; public virtual void Execute(Layer layer) {} }
 public class Layer {
  public object m_queueLock,CIM2_ParallelController; public bool m_destroyed;
  public Action m_queueFirst,m_queueLast; public Segment[] m_priorityBuffer;
  public static bool CIM2_ParallelShouldStop(){return false;}
  public static bool CIM2_ParallelMultiplayer(){return false;}
  public void CIM2_SerialThreadFunction(){}
 }
 public class PathFindAction:Action {
  public struct SegmentItem {public Segment m_segment;public int m_offset;}
  public SegmentItem[] m_startSegments,m_endSegments;public Segment[] m_result;public uint m_length;public object CIM2_TransitJob;
  public void CIM2_ExecuteArrivalSearch(Layer layer,CIM2ArrivalMargin.Exclusion bans){}
  public void CIM2_ExecuteArrivalSearchP0(Layer layer,CIM2ArrivalMargin.Exclusion bans){}
  public void CIM2_ExecuteArrivalSearchP1(Layer layer,CIM2ArrivalMargin.Exclusion bans){}
  public static void CIM2_ParallelPublish(Action action,Layer layer){}
 }
}
public static class CIM2WalkTiming {
 public static int ReserveTimedRuntimeWorkers(int requested){return 0;}
 public static void ReleaseTimedRuntimeWorkers(int held){}
 public static void EnterTimedRuntimeWork(){}
 public static void ExitTimedRuntimeWork(){}
}
public class CIM2ArrivalMargin {
 public class TransitJob {public Hashtable BoardMemo;public PathManager.PathFindAction Action;public bool ServiceEnabled;}
 public class Exclusion {}
 public class DeparturePattern {public ArrayList Phases;public long Maximum;}
 public static bool TryBatch(PathManager.PathFindAction action,PathManager.Layer layer){return false;}
 public static bool PinTimedSlice(TransitJob job){return false;}
 public static bool ComputeTimedSlice(TransitJob job){return false;}
 public static void ResumeTimedSlice(TransitJob job,bool finished,bool retry){}
 public static void Requeue(TransitJob job){}
 public static void Cancel(PathManager.PathFindAction action){}
 public static void Complete(TransitJob job,bool success){}
 public static bool Allowed(Exclusion bans,PathManager.Segment from,PathManager.Segment to){return false;}
 public static long NextBoard(LineData line,int index,long arrival,int gap,int buffer){return 0;}
 public static long CIM2_SimBoardFor(PathManager.PathFindAction action,LineData line,int index,long arrival,int gap,int buffer){return 0;}
 public static DeparturePattern GetPattern(LineData line){return null;}
 public static ArrayList Departures(LineData line,long arrival,long offset){return null;}
 public static int LowerBound(ArrayList data,long value){return 0;}
 public static long DepartureAt(DeparturePattern pattern,int split,long basis,int index){return 0;}
 public static bool CIM2_SimWindowStream(LineData line,long time,int gap,int buffer){return false;}
}
