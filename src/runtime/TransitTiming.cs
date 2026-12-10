using System;
using S=PathManager.Segment;
using A=PathManager.PathFindAction;

public static partial class CIM2ArrivalMargin {
 // Full destination arrival, as opposed to Failure's boarding feasibility.
 // Unknown terminal timing/egress is explicit and cannot win ETA comparisons.
 public static long CompleteArrival(A action,int gap,int buffer) {
  S[] path=action.m_result;if(path==null || path.Length==0)return -1;
  GameState state=RequestState(action);if(state==null)return -1;
  long time=state.m_simulationTime.Ticks;
  int offset=RequestStartOffset(action,path[0]);
  if(offset<0 && !TimingAdd(ref time,TimingWalk((-(long)offset-1)/2,state)))return -1;
  time=TimingArrival(path,0,0,null,0,state,time,-1,true,gap,buffer);if(time<0)return -1;
  long egress=long.MaxValue;
  if(action.m_endSegments!=null)foreach(var item in action.m_endSegments)
   if(item.m_segment==path[path.Length-1] && item.m_offset>=0)egress=Math.Min(egress,item.m_offset/2);
  if(egress==long.MaxValue || !TimingAdd(ref time,TimingWalk(egress,state)))return -1;
  return time;
 }
}
