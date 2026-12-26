using System;
using System.Collections;
using S=PathManager.Segment;
#if STAGE_TIMING
public static partial class CIM2StageTransit {
#else
public static partial class CIM2ArrivalMargin {
#endif
 const long TimingMinute=600000000L,TimingDay=864000000000L;
#if STAGE_TIMING
 sealed class TimingPattern {public LineData.TimeTable[] Tables;public long[] Phases;public long Maximum;}
 static readonly Hashtable TimingPatterns=new Hashtable();
 public static long TimingPatternBuilds;
 static void ClearTimingPatterns(){TimingPatterns.Clear();}
 static TimingPattern StagePattern(LineData line){
  var pattern=TimingPatterns[line] as TimingPattern;if(pattern!=null && pattern.Tables==line.m_timeTables)return pattern;
  pattern=new TimingPattern();pattern.Tables=line.m_timeTables;var phases=new ArrayList();long week=7*TimingDay,limit=DateTime.MaxValue.Ticks;
  for(int ti=0;ti<pattern.Tables.Length;ti++){
   var table=pattern.Tables[ti];if(table==null || table.m_rows==null)continue;
   foreach(var row in table.m_rows){long d=row.m_departure;if(d<0 || d>limit-ti)continue;
    for(int day=0;day<7;day++)if((table.m_activeDays&(1<<((day+1)%7)))!=0 && d+ti<=limit-day*TimingDay){long origin=d+ti+day*TimingDay;pattern.Maximum=Math.Max(pattern.Maximum,origin);phases.Add(origin%week);}
   }
  }
  phases.Sort();pattern.Phases=(long[])phases.ToArray(typeof(long));
  if(TimingPatterns.Count>=1024 && !TimingPatterns.ContainsKey(line)){object evict=null;foreach(object key in TimingPatterns.Keys){evict=key;break;}if(evict!=null)TimingPatterns.Remove(evict);}
  TimingPatterns[line]=pattern;TimingPatternBuilds++;return pattern;
 }
 static long StageDepartureAt(TimingPattern pattern,int split,long basis,int position){int count=pattern.Phases.Length,index=split+position;return basis-7*TimingDay+pattern.Phases[index%count]+(index/count)*(7*TimingDay);}
 static long StageBoard(TimingPattern pattern,long arrival,long offset,bool service,int gap,int buffer){
  int count=pattern.Phases.Length,lo=0,hi=count;long week=7*TimingDay,phase=(arrival-offset)%week,basis=arrival-offset-phase+offset;
  while(lo<hi){int mid=lo+(hi-lo)/2;if(pattern.Phases[mid]<=phase)lo=mid+1;else hi=mid;}
  int split=lo;lo=0;hi=count*2;
  while(lo<hi){int mid=lo+(hi-lo)/2;if(StageDepartureAt(pattern,split,basis,mid)<arrival)lo=mid+1;else hi=mid;}
  if(!service)return lo<count*2?StageDepartureAt(pattern,split,basis,lo):-1;
  int next=lo;
  while(next<count*2){
   long board=StageDepartureAt(pattern,split,basis,next);bool starts=next==0 || board-StageDepartureAt(pattern,split,basis,next-1)>(long)gap*TimingMinute;
   if(starts && board-arrival>(long)buffer*TimingMinute)return -1;long last=board;
   while(last-arrival<10*TimingMinute && ++next<count*2){long following=StageDepartureAt(pattern,split,basis,next);if(following-last>(long)gap*TimingMinute)break;last=following;}
   if(last-arrival>=10*TimingMinute)return board;
  }
  return -1;
 }
#endif
 static bool TimingAdd(ref long time,long duration){if(duration<0 || time<0 || time>DateTime.MaxValue.Ticks-duration)return false;time+=duration;return true;}
 static long TimingWalk(long distance,GameState state){
  if(distance<=0)return 0;if(state==null || state.m_frameTimeSpan<=0 || state.m_citizenSpeed<=0)return -1;
  long speed=512L*state.m_citizenSpeed/100,multiplier=16L*state.m_frameTimeSpan;
  if(speed<=0 || distance>(long.MaxValue-speed+1)/multiplier)return -1;
  return (distance*multiplier+speed-1)/speed;
 }
 static bool TimingReady(LineData line,int index){
  if(line==null || line.m_stops==null || index<0 || index>=line.m_stops.Length)return false;
  if(BusHasRoutingSchedule(line))return BusContinuationAllowed(line,index,index) && line.m_stops[index]!=null && line.m_stops[index].m_timeOffset>=0;
  for(int i=index==0?0:1;i<=index;i++){
   var stop=line.m_stops[i];if(stop==null || stop.m_timeOffset<0 || ((i<index || index==0) && stop.m_pathDirty))return false;
  }
  if(index<=1 || line.m_stops[index].m_timeOffset>0)return true;
  for(int i=1;i<index;i++)if(line.m_stops[i].m_stop==null || line.m_stops[i].m_stop.CanStopHere())return false;
  return true;
 }
// Stage runs on the simulation thread. This call has already proved the
 // current stop ready within the same Forecast; a positive next offset needs
 // only its new record and the current stop's formerly exempt dirty bit.
 static bool TimingNextReady(LineData line,int index){
  int next=index+1;
#if STAGE_TIMING
  if(index>0 && next>0 && next<line.m_stops.Length && line.m_stops[next]!=null && line.m_stops[next].m_timeOffset>0)
   return !line.m_stops[index].m_pathDirty;
#else
  if(BusHasRoutingSchedule(line) && line.m_stops[index].m_pathDirty)return false;
#endif
  return TimingReady(line,next);
 }
 static bool PassengerSegmentAllowed(TransportPathSegment node){
  return node!=null && BusContinuationAllowed(node.m_line,node.m_stopIndex,node.m_stopIndex+1);
 }
 static bool PassengerTransitionAllowed(TransportPathSegment from,TransportPathSegment to){
  // Only adjacent segments represent staying on the same vehicle. A walk to
  // an opposing passenger platform is a transfer and gets a new boarding.
  if(from!=null && to!=null && from.m_line==to.m_line && from.m_stopIndex+1==to.m_stopIndex)
   return BusContinuationAllowed(from.m_line,from.m_stopIndex,to.m_stopIndex);
  return (from==null || BusPassengerStopAllowed(from.m_line,from.m_stopIndex+1)) &&
         (to==null || BusPassengerStopAllowed(to.m_line,to.m_stopIndex));
 }
 static long TimingBoard(LineData line,int index,long arrival,bool service,int gap,int buffer){
  long busBoard;if(BusTryNextBoard(line,index,arrival,service?gap:-1,buffer,out busBoard))return busBoard;
#if !STAGE_TIMING
  if(service)return NextBoard(line,index,arrival,gap,buffer);
#endif
  if(!TimingReady(line,index) || line.m_timeTables==null || arrival<0)return -1;
  long offset=line.m_stops[index].m_timeOffset,week=7*TimingDay,limit=DateTime.MaxValue.Ticks;
  if(arrival<offset)return -1;
#if STAGE_TIMING
  var pattern=StagePattern(line);if(pattern.Phases.Length==0)return -1;
  if(offset>=0 && offset<=limit-pattern.Maximum && arrival>=offset+pattern.Maximum && arrival<=limit-week)
   return StageBoard(pattern,arrival,offset,service,gap,buffer);
#endif
  var times=new ArrayList();
  for(int ti=0;ti<line.m_timeTables.Length;ti++){
   var table=line.m_timeTables[ti];if(table==null || table.m_rows==null)continue;
   foreach(var row in table.m_rows){
    long d=row.m_departure;if(d<0 || offset>limit-ti || d>limit-offset-ti)continue;
    long origin=d+offset+ti;
    for(int day=0;day<7;day++){
     if((table.m_activeDays & (1<<((day+1)%7)))==0 || origin>limit-day*TimingDay)continue;
     long first=origin+day*TimingDay,weeks=arrival>=first?(arrival-first)/week:0,t=first+weeks*week;
     times.Add(t);if(t<=limit-week)times.Add(t+week);
    }
   }
  }
  times.Sort();int next=0;while(next<times.Count && (long)times[next]<arrival)next++;
  if(!service)return next<times.Count?(long)times[next]:-1;
  while(next<times.Count){
   long boarding=(long)times[next];bool starts=next==0 || boarding-(long)times[next-1]>(long)gap*TimingMinute;
   if(starts && boarding-arrival>(long)buffer*TimingMinute)return -1;
   long last=boarding;
   while(last-arrival<10*TimingMinute && ++next<times.Count){long following=(long)times[next];if(following-last>(long)gap*TimingMinute)break;last=following;}
   if(last-arrival>=10*TimingMinute)return boarding;
  }
  return -1;
 }
 static S TimingNode(S[] path,int start,int count,LineData line,int index,int position){
  return position<start+count?line.m_stops[index+position-start].m_segment:path[position];
 }
 static object StageWalkHandle(GameState state){return CIM2WalkTiming.GameWalkHandle(state)??CIM2WalkTiming.GameStationReadHandle(state);}
 static int StageTransferDistance(object handle,GameState state,TransportPathSegment from,TransportPathSegment to,out long length){
  if(CIM2WalkTiming.InspectStatus(handle,state)==1)return CIM2WalkTiming.TryGetDirectedTransferWalk(handle,from,to,out length);
  int pair;uint doubled;int result=CIM2WalkTiming.TryReadStationTransfer(handle,state,from,to,out pair,out doubled);
  if(result==0 && pair>=0)CIM2WalkTiming.PrioritizeStationPair(handle,state,pair);
  length=result==1?doubled/2:0;return result;
 }
#if STAGE_TIMING
 static int StagePlatformDistance(object handle,IStopData stop,GameState state,out long length){
  if(CIM2WalkTiming.InspectStatus(handle,state)==1)return CIM2WalkTiming.TryGetPlatformWalk(handle,stop,state,out length);
  int pair;uint doubled;int result=CIM2WalkTiming.TryReadStationPlatform(handle,state,stop,out pair,out doubled);
  if(result==0 && pair>=0)CIM2WalkTiming.PrioritizeStationPair(handle,state,pair);
  length=result==1?doubled/2:0;return result;
 }
#endif
 // Both templates compile this same recurrence, with no inter-helper reference.
 // A negative result means unknown/invalid, never a zero-time winning route.
 static long TimingArrival(S[] path,int start,int count,LineData replacement,int index,GameState state,
                           long initial,long departure,bool service,int gap,int buffer){
#if STAGE_TIMING
  long joined;long result=StageTimingArrival(path,start,count,replacement,index,state,initial,departure,service,gap,buffer,-1,out joined);
  return result<0?-1:result;
 }
 const long StageTimeUnknown=-3,StageWindowClosed=-2;
 // A known boarding at the first unchanged transfer puts both alternatives
 // on the same scheduled service. Retain that evidence if later data is missing.
 static long StageTimingArrival(S[] path,int start,int count,LineData replacement,int index,GameState state,
                                long initial,long departure,bool service,int gap,int buffer,int transfer,out long joined,object publishedWalk=null){
  joined=-1;
#endif
  if(path==null || start<0 || start>=path.Length || count<0 || start+count>path.Length || state==null)return -1;
  if(count>0 && (replacement==null || replacement.m_stops==null || index<0 || index+count>=replacement.m_stops.Length))return -1;
  long time=initial;TransportPathSegment previous=null;
#if STAGE_TIMING
  object walkHandle=publishedWalk??StageWalkHandle(state);
  bool usePublished=publishedWalk!=null || CIM2WalkTiming.PlanningLayoutKey(walkHandle)!=null;
#else
  object walkHandle=StageWalkHandle(state);
#endif
  for(int p=start;p<path.Length;p++){
   var node=TimingNode(path,start,count,replacement,index,p) as TransportPathSegment;
   if(node==null || !PassengerSegmentAllowed(node) || !PassengerTransitionAllowed(previous,node))return -1;
#if STAGE_TIMING
   if(node==null)return -1;
   bool continuing=previous!=null && previous.m_line==node.m_line && previous.m_stopIndex+1==node.m_stopIndex;
   if(!continuing && !TimingReady(node.m_line,node.m_stopIndex))return StageTimeUnknown;
#else
   if(node==null || !TimingReady(node.m_line,node.m_stopIndex))return -1;
   bool continuing=previous!=null && previous.m_line==node.m_line && previous.m_stopIndex+1==node.m_stopIndex;
#endif
   if(previous!=null && !continuing){
    bool linked=false;long walk=0;
#if STAGE_TIMING
    int walkStatus=usePublished?CIM2WalkTiming.TryGetPublishedStageTransferWalk(walkHandle,state,previous,node,out walk):
     StageTransferDistance(walkHandle,state,previous,node,out walk);
#else
    int walkStatus=StageTransferDistance(walkHandle,state,previous,node,out walk);
#endif
    linked=walkStatus==1;
#if STAGE_TIMING
    if(usePublished && !linked)return StageTimeUnknown;
    if(!usePublished){
     if(walkStatus==0 || walkStatus==2)return StageTimeUnknown;
     int end=previous.m_stopIndex+1;
     if(!linked && end<previous.m_line.m_stops.Length){
      var stop=previous.m_line.m_stops[end].m_stop;
      if(stop!=null && stop==node.m_line.m_stops[node.m_stopIndex].m_stop && stop.CanStopHere()){
       int platform=StagePlatformDistance(walkHandle,stop,state,out walk);
       if(platform==0 || platform==2)return StageTimeUnknown;
       linked=platform==1;
      }
     }
     // Only a matched replacement prefix can inherit the planned walk at
     // its first unchanged segment. Nearby alighting evaluates its own walk.
     if(!linked && count>0 && p==start+count)
      linked=InheritTransferWalk(path[p-1] as TransportPathSegment,previous,node,out walk);
    }
#endif
    if(!linked || !TimingAdd(ref time,TimingWalk(walk,state)))return -1;
   }
   if(!continuing){
    long board;
#if STAGE_TIMING
    bool stopped=p==start && departure>=0;
    if(stopped && departure<time)return -1;
    board=stopped && !service?departure:TimingBoard(node.m_line,node.m_stopIndex,time,service,gap,buffer);
    if(board<0){
     if(transfer>=0 && service && TimingBoard(node.m_line,node.m_stopIndex,time,false,gap,buffer)>=0)return StageWindowClosed;
     return StageTimeUnknown;
    }
    time=stopped?departure:board;
    if(p==transfer)joined=time;
#else
    if(p==start && departure>=0){
     if(departure<time || (service && TimingBoard(node.m_line,node.m_stopIndex,time,true,gap,buffer)<0))return -1;
     board=departure;
    } else board=TimingBoard(node.m_line,node.m_stopIndex,time,service,gap,buffer);
    if(board<0)return -1;time=board;
#endif
   }
   int next=node.m_stopIndex+1;
#if STAGE_TIMING
   if(!TimingNextReady(node.m_line,node.m_stopIndex))return StageTimeUnknown;
   if(!TimingAdd(ref time,node.m_line.m_stops[next].m_timeOffset-node.m_line.m_stops[node.m_stopIndex].m_timeOffset))return -1;
#else
   if(!TimingNextReady(node.m_line,node.m_stopIndex) || !TimingAdd(ref time,node.m_line.m_stops[next].m_timeOffset-node.m_line.m_stops[node.m_stopIndex].m_timeOffset))return -1;
#endif
   previous=node;
  }
  return PassengerTransitionAllowed(previous,null)?time:-1;
 }
}
