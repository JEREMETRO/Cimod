using System;
using System.Collections;
using S=PathManager.Segment;
using A=PathManager.PathFindAction;

namespace CIM2.Bus {
 public static class BusDualDispatch {
  public static bool HasRoutingSchedule(LineData line){return line!=null && line.m_objectID>=10;}
  const long M=600000000L;
  public static bool TryNextBoard(LineData line,int index,long arrival,int gap,int buffer,out long departure){
   departure=-1;if(line==null || line.m_objectID<10)return false;
   if(index<0 || arrival<0)return true;
   if(!IsPassengerStop(line,index))return true;
   int first=index>=4?4:1;
   long local=line.m_stops[index].m_timeOffset-line.m_stops[first].m_timeOffset;
   var date=new DateTime(arrival).Date;
   long basis=date.Ticks+(line.m_objectID==11?326:index>=4?329:328)*M+local;
   while(basis<arrival)basis+=3*M;
   departure=basis;return true;
  }
  public static bool IsContinuationAllowed(LineData line,int from,int to){
   if(line==null || line.m_objectID<10 || line.m_objectID==11)return true;
   return from>0 && to>0 && from!=3 && to!=3 && from<7 && to<7 && (from<3)==(to<3);
  }
  public static bool IsPassengerStop(LineData line,int index){return line==null || line.m_objectID<10 || (index>0 && index<7 && index!=3 && index!=6);}
 }
}

public static partial class CIM2ArrivalMargin {
 public static long FixtureMemoBoard(LineData line,int index,long now){return TimedBoard(TimedLine(new Hashtable(),line),index,now,180,30);}
 public static ulong FixtureScore(A action,S[] path,long now,out long arrival,out long[][] events){
  events=new long[path.Length+1][];ulong preference;
  return MeasureTimedPath(CIM2WalkTiming.GameWalkHandle(RequestState(action)),action,path,RequestState(action),now,180,30,out arrival,out preference,events,false);
 }
}
class DirectionStop:IStopData {public bool CanStopHere(){return true;}public int GetQuality(){return 100;}}
class DirectionTests {
 const long M=600000000L;
 static void Equal(long actual,long expected,string name){if(actual!=expected)throw new Exception(name+": expected "+expected+", got "+actual);Console.WriteLine("PASS "+name);}
 static LineData Line(uint id,GameState state){
  var line=new LineData{m_objectID=id,m_gameState=state,m_active=true,m_complete=true,m_estimatedDuration=20*M};
  line.m_stops=new LineData.Stop[7];long[] offsets={0,0,2*M,3*M,5*M,7*M,8*M};
  for(int i=0;i<7;i++){var node=new TransportPathSegment{m_line=line,m_stopIndex=i,m_length=1024};line.m_stops[i]=new LineData.Stop{m_stop=new DirectionStop(),m_timeOffset=offsets[i],m_segment=node};}
  var rows=new LineData.TimeTableRow[10];for(int i=0;i<10;i++)rows[i].m_departure=(id<10?328:300)*M+i*3*M;
  line.m_timeTables=new[]{new LineData.TimeTable{m_activeDays=127,m_rows=rows}};return line;
 }
 static int Main(){try{Run();return 0;}catch(Exception error){Console.WriteLine("FAIL "+error.Message);return 1;}}
 static void Run(){
  long now=new DateTime(2014,6,18,5,27,0).Ticks,day=new DateTime(now).Date.Ticks;
  var state=new GameState{m_simulationTime=new DateTime(now),m_frameTimeSpan=300000,m_citizenSpeed=100,m_transportManager=new TransportManager()};
  var dual=Line(10,state);state.m_transportManager.m_firstLine=dual;
  Equal(CIM2ArrivalMargin.NextBoard(dual,1,now,180,30),day+328*M,"down native board");
  Equal(CIM2ArrivalMargin.FixtureMemoBoard(dual,4,now),day+329*M,"up cached search board");
  var ring=Line(11,state);Equal(CIM2ArrivalMargin.FixtureMemoBoard(ring,1,now),day+329*M,"single ring precise timetable");
  var ordinary=Line(1,state);Equal(CIM2ArrivalMargin.FixtureMemoBoard(ordinary,1,now),day+328*M,"ordinary table unchanged");
  var node=dual.m_stops[4].m_segment;
  var action=new A{m_startSegments=new[]{new A.SegmentItem{m_segment=node,m_offset=-1}},m_endSegments=new[]{new A.SegmentItem{m_segment=node,m_offset=0}}};
  long arrival;long[][] events;
  ulong score=CIM2ArrivalMargin.FixtureScore(action,new S[]{node},now,out arrival,out events);
  if(score==ulong.MaxValue)throw new Exception("valid up path rejected");
  Equal(events[0][4],day+329*M,"saved path score uses up board");Equal(arrival,day+331*M,"saved path alight");
  node=dual.m_stops[2].m_segment;action.m_startSegments[0]=new A.SegmentItem{m_segment=node,m_offset=-1};action.m_endSegments[0]=new A.SegmentItem{m_segment=node,m_offset=0};
  if(CIM2ArrivalMargin.FixtureScore(action,new S[]{node},now,out arrival,out events)!=ulong.MaxValue)throw new Exception("cross depot path accepted");
  Console.WriteLine("PASS reject cross depot");
  if(!CIM2ArrivalMargin.Allowed(null,dual.m_stops[1].m_segment,dual.m_stops[4].m_segment))throw new Exception("legal opposing-platform walk transfer rejected");
  Console.WriteLine("PASS legal opposing-platform walk transfer");
  var getter=typeof(CIM2ArrivalMargin).GetMethod("RoutingDirectionalTimetableVersion");
  if(getter==null || (int)getter.Invoke(null,null)!=1)throw new Exception("missing directional V4 capability");
  Console.WriteLine("PASS directional V4 capability");
 }
}
