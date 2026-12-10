using System;
using S=PathManager.Segment;
class TimingStop:IStopData {public bool CanStopHere(){return true;}public int GetQuality(){return 100;}}
class StageTimingTests {
 const long Minute=600000000L;
 static GameState state;
 static CompanyData company=new CompanyData();static VehicleTypeObject type=new VehicleTypeObject(){m_id="bus"};
 static void Check(bool value,string message){if(!value){Console.WriteLine("FAIL "+message);throw new Exception(message);}}
 static LineData Line(uint id,IStopData[] points,RoadPathSegment road,int minutes){
  var l=new LineData();l.m_objectID=id;l.m_gameState=state;l.m_owner=company;l.m_type=type;l.m_active=l.m_complete=true;l.m_stops=new LineData.Stop[3];
  for(int i=0;i<3;i++){l.m_stops[i]=new LineData.Stop(){m_line=l,m_stop=points[i],m_timeOffset=i==2?minutes*Minute:0,m_path=new RoadPathSegment[]{road}};l.m_stops[i].m_segment=new TransportPathSegment(){m_line=l,m_stopIndex=i};}
  l.m_timeTables=new LineData.TimeTable[]{new LineData.TimeTable(){m_activeDays=127,m_rows=new LineData.TimeTableRow[]{new LineData.TimeTableRow(){m_departure=8*60*Minute},new LineData.TimeTableRow(){m_departure=9*60*Minute}}}};
  return l;
 }
 static CitizenData Citizen(params S[] path){return new CitizenData(){m_gameState=state,m_timer=0,m_character=new CharacterData(){m_atDestination=true},m_transportPath=new CitizenData.PathData(){m_path=path,m_segmentCost=new long[path.Length],m_pathFindTime=100}};}
 static LineData.Vehicle Bus(LineData l,int minute){return new LineData.Vehicle(){m_line=l,m_vehicle=new VehicleData(),m_nextStopIndex=2,m_nextDeparture=new DateTime(2013,6,5,8,minute,0).Ticks};}
 static void RetainedTransfer(bool originalEdge){
  var points=new IStopData[]{new TimingStop(),new TimingStop(),new TimingStop()};
  var road=new RoadPathSegment(){m_road=new RoadData()};
  var a=Line(31,points,road,2);var b=Line(32,points,road,2);
  var onward=Line(33,new IStopData[]{new TimingStop(),new TimingStop(),new TimingStop()},road,3);
  var planned=a.m_stops[1].m_segment;var next=onward.m_stops[1].m_segment;
  if(originalEdge){planned.m_connectedTo=new S[]{next};next.m_connectedFrom=new S[]{planned};}
  state.m_transportManager.m_firstLine=a;a.m_nextLine=b;b.m_nextLine=onward;
  b.m_stops[1].m_stoppedVehicle=Bus(b,2);CIM2StageTransit.Reset();
  var citizen=Citizen(planned,next);citizen.SetCurrentStop(a.m_stops[1]);citizen.m_transportPath.m_segmentCost[0]=25;
  CIM2StageTransit.Choose(citizen);
  Check((citizen.m_currentStop==b.m_stops[1])==originalEdge,"same physical alighting stop requires the retained directed transfer");
  Check(citizen.m_transportPath.m_path[1]==next && citizen.m_transportPath.m_segmentCost[0]==25,"published transfer changed destination or fare");
 }
 static void Main(){
  state=new GameState(){m_simulationTime=new DateTime(2013,6,5,8,0,0),m_frameTimeSpan=1000000,m_citizenSpeed=100,m_transportManager=new TransportManager()};
  var points=new IStopData[]{new TimingStop(),new TimingStop(),new TimingStop()};var road=new RoadPathSegment(){m_road=new RoadData()};
  var slow=Line(1,points,road,2);var fast=Line(2,points,road,2);slow.m_nextLine=fast;state.m_transportManager.m_firstLine=slow;
  var c=Citizen(slow.m_stops[1].m_segment);c.SetCurrentStop(slow.m_stops[1]);c.m_transportPath.m_segmentCost[0]=20;
  CIM2StageTransit.Reset();CIM2StageTransit.Choose(c);
  CIM2StageTransit.SetStoppedVehicle(slow.m_stops[1],Bus(slow,12));state.m_simulationTime=state.m_simulationTime.AddMinutes(1);CIM2StageTransit.SetStoppedVehicle(fast.m_stops[1],Bus(fast,5));
  CIM2StageTransit.Choose(c);
  Check(c.m_currentStop==fast.m_stops[1],"earlier arrival must not beat earlier complete journey");
  Check(c.m_transportPath.m_segmentCost[0]==20,"preserve original quote");
  // A later departing co-corridor vehicle misses the complete downstream leg.
  var tailPoints=new IStopData[]{new TimingStop(),points[2],new TimingStop()};var tail=Line(3,tailPoints,new RoadPathSegment(){m_road=new RoadData()},2);fast.m_nextLine=tail;
  tail.m_timeTables[0].m_rows=new LineData.TimeTableRow[]{new LineData.TimeTableRow(){m_departure=(8*60+11)*Minute}};
  c=Citizen(fast.m_stops[1].m_segment,tail.m_stops[1].m_segment);c.SetCurrentStop(fast.m_stops[1]);CIM2StageTransit.Invalidate();CIM2StageTransit.Choose(c);
  Check(c.m_currentStop==fast.m_stops[1],"co-corridor replacement missed the downstream last bus");
  long builds=CIM2StageTransit.TimingPatternBuilds;
  for(int i=0;i<2000;i++)CIM2StageTransit.Choose(c);
  Check(CIM2StageTransit.TimingPatternBuilds==builds,"warm Stage forecasts rebuilt/sorted timetable occurrences");
  fast.m_stops[2].m_timeOffset=0;
  c=Citizen(fast.m_stops[1].m_segment);c.SetCurrentStop(fast.m_stops[1]);CIM2StageTransit.Choose(c);
  Check(c.m_currentStop==slow.m_stops[1],"two stopped direct vehicles should use the available terminal ETA when one estimate is unknown");
  var equalA=Line(11,points,road,2);var equalB=Line(12,points,road,2);equalA.m_nextLine=equalB;state.m_transportManager.m_firstLine=equalA;
  var busA=Bus(equalA,2);var busB=Bus(equalB,2);CIM2StageTransit.Reset();
  CIM2StageTransit.SetStoppedVehicle(equalA.m_stops[1],busA);CIM2StageTransit.SetStoppedVehicle(equalB.m_stops[1],busB);
  int first=0,second=0;
  for(int id=1;id<=2000;id++){
   c=Citizen(equalA.m_stops[1].m_segment);c.m_citizenID=id;c.m_transportPath.m_segmentCost[0]=20;c.SetCurrentStop(equalA.m_stops[1]);
   CIM2StageTransit.Choose(c);if(c.m_currentStop==equalA.m_stops[1])first++;else second++;
   Check(c.m_transportPath.m_segmentCost[0]==20,"equivalent boarding changed fare quote");c.SetCurrentStop(null);
  }
  Check(first>900&&first<1100&&second>900&&second<1100,"equivalent vehicles concentrated on arrival/line identity");
  Console.WriteLine("Equal ETA vehicle distribution: "+first+"/"+second);
  busA.m_vehicle.m_passengerCount=30;second=0;
  for(int id=1;id<=2000;id++){
   c=Citizen(equalA.m_stops[1].m_segment);c.m_citizenID=id;c.SetCurrentStop(equalA.m_stops[1]);CIM2StageTransit.Choose(c);
   if(c.m_currentStop==equalB.m_stops[1])second++;c.SetCurrentStop(null);
  }
  Check(second>1400&&second<1800,"equivalent vehicle choices ignored available space");
  Console.WriteLine("Free-space 10/40 vehicle distribution: "+(2000-second)+"/"+second);
  RetainedTransfer(false);RetainedTransfer(true);
  Console.WriteLine("PASS actual departure, complete suffix/terminal ETA, last bus, unknown timing and original quote");
 }
}
