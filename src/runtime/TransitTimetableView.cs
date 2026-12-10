using System;
using System.Collections;
using System.Threading;
public static partial class CIM2ArrivalMargin {
 sealed class TimedLineBin {public TimedLineView Head;}
 sealed class TimedLineMemo:Hashtable {
  readonly Hashtable Bins=new Hashtable();public int FreeCount,FreeSlots;
  public TimedLineView Rent(int count){
   var bin=Bins[count] as TimedLineBin;
   if(bin==null && Bins.Count<256){bin=new TimedLineBin();Bins[count]=bin;}
   if(bin!=null && bin.Head!=null){var reused=bin.Head;bin.Head=reused.FreeNext;reused.FreeNext=null;FreeCount--;FreeSlots-=count;return reused;}
   var view=new TimedLineView();view.OwnerBin=bin;view.Offsets=new long[count];view.Ready=new bool[count];return view;
  }
  public override void Clear(){
   var iterator=GetEnumerator();
   while(iterator.MoveNext()){
    var view=iterator.Value as TimedLineView;if(view==null)continue;
    view.Line=null;view.Stops=null;view.Pattern=null;
    view.BoardMask=0;view.BoardClosedValid=false;view.BoardGap=view.BoardBuffer=0;view.FreeNext=null;
    if(view.OwnerBin!=null && FreeCount<256 && view.Offsets.Length<=65536-FreeSlots){
     view.FreeNext=view.OwnerBin.Head;view.OwnerBin.Head=view;FreeCount++;FreeSlots+=view.Offsets.Length;
    }
   }
   base.Clear();
  }
 }
 sealed class TimedLineView {
  public TimedLineBin OwnerBin;public TimedLineView FreeNext;
  public bool IndependentDirections;public LineData Line;public LineData.Stop[] Stops;public long[] Offsets;public bool[] Ready;public DeparturePattern Pattern;
  public long[] BoardQueries=new long[16],BoardAnswers=new long[16];public int BoardMask,BoardGap,BoardBuffer;
  public bool BoardClosedValid;public long BoardClosedStart,BoardClosedEnd;
 }
 static TimedLineView TimedLine(Hashtable memo,LineData line){
  var stops=line==null?null:line.m_stops;if(stops==null)return null;
  var view=memo[line] as TimedLineView;if(view!=null)return view;
  int count=stops.Length;var pool=memo as TimedLineMemo;
  view=pool==null?new TimedLineView():pool.Rent(count);view.Line=line;view.Stops=stops;
  view.IndependentDirections=BusHasRoutingSchedule(line);view.Pattern=view.IndependentDirections?null:GetPattern(line);
  if(pool==null){view.Offsets=new long[count];view.Ready=new bool[count];}
  bool prefix=true,passenger=false;
  for(int i=0;i<count;i++){
   var stop=stops[i];long offset=stop==null?-1:Interlocked.Read(ref stop.m_timeOffset);view.Offsets[i]=offset;
   if(view.IndependentDirections){view.Ready[i]=stop!=null && offset>=0 && BusContinuationAllowed(line,i,i);continue;}
   if(i==0){view.Ready[0]=stop!=null && offset>=0 && !stop.m_pathDirty;continue;}
   prefix=prefix && stop!=null && offset>=0;
   view.Ready[i]=prefix && (i<=1 || offset>0 || !passenger);
   passenger=passenger || stop==null || stop.m_stop==null || stop.m_stop.CanStopHere();
   prefix=prefix && stop!=null && !stop.m_pathDirty;
  }
  memo[line]=view;return view;
 }
 static long TimedBoard(TimedLineView view,int index,long arrival,int gap,int buffer){
  long busBoard;if(view!=null && view.IndependentDirections && BusTryNextBoard(view.Line,index,arrival,gap,buffer,out busBoard))return busBoard;
  if(view==null || index<0 || index>=view.Ready.Length || !view.Ready[index] || view.Pattern==null || arrival<0)return -1;
  long offset=view.Offsets[index];var pattern=view.Pattern;
  if(arrival<offset || pattern.Phases.Count==0)return -1;
  long week=7*Day,limit=DateTime.MaxValue.Ticks;
  if(offset<0 || offset>limit-pattern.Maximum || arrival<offset+pattern.Maximum || arrival>limit-week)
   return ExpandedNextBoard(view.Line,index,arrival,gap,buffer);
  long relative=arrival-offset;
  if(view.BoardGap!=gap || view.BoardBuffer!=buffer){view.BoardMask=0;view.BoardClosedValid=false;view.BoardGap=gap;view.BoardBuffer=buffer;}
  if(view.BoardClosedValid && relative>=view.BoardClosedStart && relative<=view.BoardClosedEnd)return -1;
  uint hash=(uint)relative^(uint)(relative>>32);hash^=hash>>16;hash^=hash>>8;int memo=(int)(hash&15),bit=1<<memo;
  if((view.BoardMask&bit)!=0 && view.BoardQueries[memo]==relative){long answer=view.BoardAnswers[memo];return answer<0?-1:answer+offset;}
  long phase=relative%week,basis=relative-phase+offset;
  var values=pattern.Values;int lo=0,hi=values.Length;
  while(lo<hi){int mid=lo+(hi-lo)/2;if(values[mid]<=phase)lo=mid+1;else hi=mid;}
  int split=lo,count=2*values.Length;
  // The rotated first week contains n-e departures before arrival, where e
  // counts exact matches. No second search over virtual occurrences is needed.
  int next=values.Length-(split>0 && values[split-1]==phase?pattern.EqualRuns[split-1]:0),initialNext=next;long gapTicks=(long)gap*Minute;
  while(next<count){
   long boarding=TimedDepartureAt(values,split,basis,next);
   long previous=next==0?0:TimedDepartureAt(values,split,basis,next-1);
   bool starts=next==0 || boarding-previous>gapTicks;
   if(starts && boarding-arrival>(long)buffer*Minute){
    // Without a skipped short block, every query strictly after the previous
    // departure has this same first candidate. Otherwise only later queries
    // share the rejection. Never include the service-opening boundary.
    if(buffer>=0){view.BoardClosedStart=next==initialNext && next>0?previous-offset+1:relative;view.BoardClosedEnd=boarding-offset-(long)buffer*Minute-1;view.BoardClosedValid=true;}
    return RememberTimedBoard(view,memo,relative,offset,-1);
   }
   long last=boarding;
   while(last-arrival<10*Minute && ++next<count){long following=TimedDepartureAt(values,split,basis,next);if(following-last>gapTicks)break;last=following;}
   if(last-arrival>=10*Minute)return RememberTimedBoard(view,memo,relative,offset,boarding);
  }
  return RememberTimedBoard(view,memo,relative,offset,-1);
 }
 static bool TimedRideReady(TimedLineView view,int index){
  return view!=null && index>=0 && index<view.Ready.Length-1 && view.Ready[index] && view.Ready[index+1] &&
         (!view.IndependentDirections || !view.Stops[index].m_pathDirty);
 }
 static long RememberTimedBoard(TimedLineView view,int memo,long relative,long offset,long answer){view.BoardQueries[memo]=relative;view.BoardAnswers[memo]=answer<0?-1:answer-offset;view.BoardMask|=1<<memo;return answer;}
 static long TimedDepartureAt(long[] phases,int split,long basis,int position){int index=split+position;return basis-7*Day+phases[index%phases.Length]+(index/phases.Length)*(7*Day);}
}
