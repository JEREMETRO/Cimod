// Frozen full recurrence from shared source 476b0158, before Stage-only linear readiness.
using System;using S=PathManager.Segment;public static partial class CIM2StageTransit { static long OriginalArrival(S[] path,int start,int count,LineData replacement,int index,GameState state,
                           long initial,long departure,bool service,int gap,int buffer){
  if(path==null || start<0 || start>=path.Length || count<0 || start+count>path.Length || state==null)return -1;
  if(count>0 && (replacement==null || replacement.m_stops==null || index<0 || index+count>=replacement.m_stops.Length))return -1;
  long time=initial;TransportPathSegment previous=null;
  for(int p=start;p<path.Length;p++){
   var node=TimingNode(path,start,count,replacement,index,p) as TransportPathSegment;
   if(node==null || !TimingReady(node.m_line,node.m_stopIndex))return -1;
   bool continuing=previous!=null && previous.m_line==node.m_line && previous.m_stopIndex+1==node.m_stopIndex;
   if(previous!=null && !continuing){
    bool linked=false;long walk=0;
    if(node.m_connectedFrom!=null)for(int j=0;j<node.m_connectedFrom.Length;j++)if(node.m_connectedFrom[j]==previous){linked=true;walk=node.GetConnectionLengthFrom(j)/2;break;}
#if STAGE_TIMING
    // A splice preserves the physical transfer point even when its equivalent
    // line has no redundant serialized zero-walk edge to the same platform.
    int end=previous.m_stopIndex+1;
    if(!linked && end<previous.m_line.m_stops.Length && previous.m_line.m_stops[end].m_stop!=null &&
       previous.m_line.m_stops[end].m_stop==node.m_line.m_stops[node.m_stopIndex].m_stop &&
       previous.m_line.m_stops[end].m_stop.CanStopHere())linked=true;
#endif
    if(!linked || !TimingAdd(ref time,TimingWalk(walk,state)))return -1;
   }
   if(!continuing){
    long board;
    if(p==start && departure>=0){
     if(departure<time || (service && TimingBoard(node.m_line,node.m_stopIndex,time,true,gap,buffer)<0))return -1;
     board=departure;
    } else board=TimingBoard(node.m_line,node.m_stopIndex,time,service,gap,buffer);
    if(board<0)return -1;time=board;
   }
   int next=node.m_stopIndex+1;
   if(!TimingReady(node.m_line,next) || !TimingAdd(ref time,node.m_line.m_stops[next].m_timeOffset-node.m_line.m_stops[node.m_stopIndex].m_timeOffset))return -1;
   previous=node;
  }
  return time;
 }}