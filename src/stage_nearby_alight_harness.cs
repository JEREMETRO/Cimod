using System;
class NearbyTests {
 const long Min=600000000;
 static GameState state;static CompanyData company=new CompanyData();static VehicleTypeObject type=new VehicleTypeObject(){m_id="bus"};
 static StopData Point(RoadData r,int metres){return new StopData(){Road=r,Position=metres*1024,Lane=1};}
 static LineData Line(uint id,IStopData board,IStopData goal){
  var l=new LineData(){m_objectID=id,m_owner=company,m_type=type,m_gameState=state,m_active=true,m_complete=true,m_stops=new LineData.Stop[5],m_timeTables=new LineData.TimeTable[]{new LineData.TimeTable(){m_activeDays=127,m_rows=new LineData.TimeTableRow[]{new LineData.TimeTableRow(){m_departure=state.m_simulationTime.TimeOfDay.Ticks+20*Min}}}}};
  for(int i=0;i<5;i++){l.m_stops[i]=new LineData.Stop(){m_line=l,m_stop=i==1?board:i==3?goal:board,m_timeOffset=i*Min};l.m_stops[i].m_segment=new TransportPathSegment(){m_line=l,m_stopIndex=i,m_length=1024};}
  for(int i=1;i<3;i++)l.m_stops[i].m_segment.m_connectedTo=new PathManager.Segment[]{l.m_stops[i+1].m_segment};return l;
 }
 static void Run(int metres,bool crossRoad,bool full,bool late,bool extraZone,bool worseQuality,bool edited,bool expect,bool adjacent=false,int variant=0){
  CIM2StageTransit.Reset();state=new GameState(){m_simulationTime=new DateTime(2013,6,10,7,0,0),m_frameTimeSpan=300000,m_citizenSpeed=100,m_transportManager=new TransportManager()};
  var road=new RoadData(){m_gameState=state,m_lanes=new RoadLane[]{new RoadLane(),new RoadLane(){m_typeMask=RoadLane.Sidewalk,m_length=1000*1024},new RoadLane(){m_typeMask=RoadLane.Sidewalk|RoadLane.Backward,m_length=1000*1024}},m_walkSegmentA=new RoadPathSegment(),m_walkSegmentB=new RoadPathSegment()};
  var board=Point(new RoadData(),10);var goal=Point(road,100);var near=Point(road,100+metres);if(crossRoad)near.Road=new RoadData();
  if(adjacent){var junction=new JunctionData();near.Road=new RoadData(){m_lanes=new RoadLane[]{new RoadLane(),new RoadLane(){m_typeMask=RoadLane.Sidewalk,m_length=150*1024},new RoadLane(){m_typeMask=RoadLane.Sidewalk|RoadLane.Backward,m_length=150*1024}},m_walkSegmentA=new RoadPathSegment(),m_walkSegmentB=new RoadPathSegment(),m_endJunction=junction};near.Position=metres*1024;road.m_startJunction=junction;junction.m_roads=new JunctionRoad[]{new JunctionRoad(){m_road=near.Road},new JunctionRoad(){m_road=road}};near.Road.m_walkSegmentA.m_connectedTo=new PathManager.Segment[]{road.m_walkSegmentA};
   if(variant==1){near.Road.m_walkSegmentA.m_connectedTo=null;road.m_walkSegmentA.m_connectedTo=new PathManager.Segment[]{near.Road.m_walkSegmentA};}
   if(variant==2)junction.m_roads=new JunctionRoad[]{new JunctionRoad(){m_road=near.Road},new JunctionRoad(){m_road=road},new JunctionRoad()};
   if(variant==4){near.Lane=goal.Lane=2;near.Road.m_endJunction=null;near.Road.m_startJunction=junction;road.m_startJunction=null;road.m_endJunction=junction;near.Road.m_walkSegmentA.m_connectedTo=null;near.Road.m_walkSegmentB.m_connectedTo=new PathManager.Segment[]{road.m_walkSegmentB};}
   // Keep the real A -> A pedestrian edge while using the opposite physical sidewalk.
   if(variant==8){near.Lane=goal.Lane=2;near.Position=near.Road.m_lanes[2].m_length-near.Position;goal.Position=road.m_lanes[2].m_length-goal.Position;}
  }
  var old=Line(1,board,goal);var other=Line(2,board,near);state.m_transportManager.m_firstLine=old;old.m_nextLine=other;
  var waiting=variant==3?Point(new RoadData(),20):board;if(variant==3)other.m_stops[1].m_stop=waiting;
  if(late)other.m_stops[3].m_timeOffset=60*Min;if(extraZone)other.TestZones=new int[]{0,0,1,1,1};if(worseQuality)other.m_stops[1].m_segment.m_quality=99;
  var c=new CitizenData(){m_gameState=state,m_currentStop=old.m_stops[1],m_character=new CharacterData(){m_atDestination=true},m_transportPath=new CitizenData.PathData(){m_path=new PathManager.Segment[]{old.m_stops[1].m_segment,old.m_stops[2].m_segment},m_segmentCost=new long[]{50,0},m_length=2048,m_pathFindTime=state.m_simulationTime.Ticks-1}};
  if(variant==3)c.m_currentStop=new LineData.Stop(){m_line=old,m_stop=waiting};
  if(edited)other.m_lineEditTime=c.m_transportPath.m_pathFindTime;
  var v=new LineData.Vehicle(){m_line=other,m_vehicle=new VehicleData(){m_passengerCount=full?40:0},m_nextStopIndex=2,m_departure=state.m_simulationTime.Ticks-Min};
  other.m_stops[1].m_stoppedVehicle=v;
  var original=c.m_transportPath.m_path;CIM2StageTransit.Choose(c);bool changed=c.m_transportPath.m_path!=original;
  if(changed!=expect)throw new Exception("nearby selection differs: metres="+metres+" crossRoad="+crossRoad+" full="+full+" late="+late+" extraZone="+extraZone+" worse="+worseQuality+" edited="+edited+" expected="+expect);
  if(changed && (c.m_currentStop!=other.m_stops[1] || c.m_transportPath.m_segmentCost[0]!=50 || c.m_transportPath.m_pathFindTime!=state.m_simulationTime.Ticks-1))throw new Exception("native plan identity/quote/current stop lost");
 }
 static void Transfer(int metres,bool expect,bool foreignReturn=false){
  CIM2StageTransit.Reset();state=new GameState(){m_simulationTime=new DateTime(2013,6,10,7,0,0),m_frameTimeSpan=300000,m_citizenSpeed=100,m_transportManager=new TransportManager()};
  var road=new RoadData(){m_gameState=state,m_lanes=new RoadLane[]{new RoadLane(),new RoadLane(){m_typeMask=RoadLane.Sidewalk,m_length=1000*1024},new RoadLane(){m_typeMask=RoadLane.Sidewalk|RoadLane.Backward,m_length=1000*1024}},m_walkSegmentA=new RoadPathSegment(),m_walkSegmentB=new RoadPathSegment()};
  var board=Point(new RoadData(),0);var goal=Point(road,100);var near=Point(road,100+metres);var old=Line(1,board,goal);var other=Line(2,board,near);var tail=Line(3,goal,board);
  long origin=state.m_simulationTime.TimeOfDay.Ticks;
  tail.m_timeTables[0].m_rows=new[]{new LineData.TimeTableRow(){m_departure=origin+Min*3/2},new LineData.TimeTableRow(){m_departure=origin+20*Min}};
  old.m_nextLine=other;other.m_nextLine=tail;state.m_transportManager.m_firstLine=old;
  old.m_stops[2].m_segment.m_connectedTo=new PathManager.Segment[]{tail.m_stops[1].m_segment};other.m_stops[2].m_segment.m_connectedTo=new PathManager.Segment[]{tail.m_stops[1].m_segment};tail.m_stops[1].m_segment.m_connectedFrom=new PathManager.Segment[]{old.m_stops[2].m_segment,other.m_stops[2].m_segment};
  foreach(var line in new LineData[]{old,other})line.m_stops[1].m_stoppedVehicle=new LineData.Vehicle(){m_line=line,m_vehicle=new VehicleData(),m_nextStopIndex=2,m_departure=state.m_simulationTime.Ticks-Min};
  var c=new CitizenData(){m_gameState=state,m_currentStop=old.m_stops[1],m_character=new CharacterData(){m_atDestination=true},m_transportPath=new CitizenData.PathData(){m_path=new PathManager.Segment[]{old.m_stops[1].m_segment,old.m_stops[2].m_segment,tail.m_stops[1].m_segment},m_segmentCost=new long[]{50,0,50},m_length=3072,m_pathFindTime=state.m_simulationTime.Ticks-1}};
  if(foreignReturn){tail.m_owner=new CompanyData();c.m_transportPath.m_path=new PathManager.Segment[]{old.m_stops[1].m_segment,old.m_stops[2].m_segment,tail.m_stops[1].m_segment,old.m_stops[3].m_segment};c.m_transportPath.m_segmentCost=new long[]{50,0,50,0};c.m_transportPath.m_length=4096;}
  var original=c.m_transportPath.m_path;CIM2StageTransit.Choose(c);if((original!=c.m_transportPath.m_path)!=expect)throw new Exception("transfer/fare decision differs: metres="+metres+" foreign return="+foreignReturn+" expected="+expect);
  if(expect && (c.m_transportPath.m_segmentCost[2]!=50 || c.m_transportPath.m_path[2]!=tail.m_stops[1].m_segment))throw new Exception("future transfer or fare lost");
 }
 static void Balance(bool crowded){
  CIM2StageTransit.Reset();state=new GameState(){m_simulationTime=new DateTime(2013,6,10,7,0,0),m_frameTimeSpan=300000,m_citizenSpeed=100,m_transportManager=new TransportManager()};
  var road=new RoadData(){m_gameState=state,m_lanes=new RoadLane[]{new RoadLane(),new RoadLane(){m_typeMask=RoadLane.Sidewalk,m_length=1000*1024},new RoadLane(){m_typeMask=RoadLane.Sidewalk|RoadLane.Backward,m_length=1000*1024}},m_walkSegmentA=new RoadPathSegment(),m_walkSegmentB=new RoadPathSegment()};
  var board=Point(new RoadData(),0);var goal=Point(road,100);var near=Point(road,200);var old=Line(1,board,goal);var a=Line(2,board,near);var b=Line(3,board,near);old.m_nextLine=a;a.m_nextLine=b;state.m_transportManager.m_firstLine=old;
  foreach(var line in new LineData[]{a,b})line.m_stops[1].m_stoppedVehicle=new LineData.Vehicle(){m_line=line,m_vehicle=new VehicleData(),m_nextStopIndex=2,m_departure=state.m_simulationTime.Ticks-Min};
  if(crowded)a.m_stops[1].m_stoppedVehicle.m_vehicle.m_passengerCount=30;
  int first=0,second=0;
  for(int seed=0;seed<500;seed++){
   var c=new CitizenData(){m_citizenID=seed,m_gameState=state,m_currentStop=old.m_stops[1],m_character=new CharacterData(){m_atDestination=true},m_transportPath=new CitizenData.PathData(){m_path=new PathManager.Segment[]{old.m_stops[1].m_segment,old.m_stops[2].m_segment},m_segmentCost=new long[]{50,0},m_length=2048,m_pathFindTime=state.m_simulationTime.Ticks-1}};
   CIM2StageTransit.Choose(c);if(c.m_currentStop==a.m_stops[1])first++;else if(c.m_currentStop==b.m_stops[1])second++;else throw new Exception("equal-ETA alternatives lost");
  }
  if(crowded?second<=first*2:first<150||second<150)throw new Exception("nearby equal-ETA load balance missing: "+first+"/"+second+" crowded="+crowded);
  Console.WriteLine("nearby boarding split "+first+"/"+second+" crowded="+crowded);
 }
 static void UnavailablePlan(int metres,bool candidateOutsideService,bool plannedOutsideService,bool expect,bool unknownPlan=false,bool unknownCandidate=false,bool slowerCandidate=false,bool worseQuality=false,bool missingBoardTable=false){
  CIM2StageTransit.Reset();state=new GameState(){m_simulationTime=new DateTime(2013,6,10,7,0,0),m_frameTimeSpan=300000,m_citizenSpeed=100,m_transportManager=new TransportManager()};
  var road=new RoadData(){m_lanes=new[]{new RoadLane(),new RoadLane(){m_typeMask=RoadLane.Sidewalk,m_length=1000*1024}},m_walkSegmentA=new RoadPathSegment(),m_walkSegmentB=new RoadPathSegment()};
  var board=Point(road,700);var goal=Point(road,100);
  var old=Line(1,board,goal);var other=Line(2,board,metres==0?goal:Point(road,100+metres));
  state.m_transportManager.m_firstLine=old;old.m_nextLine=other;
  var sharedPath=new[]{new RoadPathSegment(){m_road=road,m_typeMask=1}};
  for(int i=1;i<3;i++){old.m_stops[i].m_path=sharedPath;other.m_stops[i].m_path=sharedPath;}
  if(plannedOutsideService)old.m_timeTables[0].m_rows[0].m_departure=state.m_simulationTime.TimeOfDay.Ticks+60*Min;
  if(unknownPlan)old.m_stops[3].m_timeOffset=-1;
  if(unknownCandidate)other.m_stops[3].m_timeOffset=-1;
  if(slowerCandidate)other.m_stops[3].m_timeOffset=70*Min;
  if(worseQuality)other.m_stops[1].m_segment.m_quality=99;
  if(candidateOutsideService)other.m_timeTables[0].m_rows[0].m_departure=state.m_simulationTime.TimeOfDay.Ticks+60*Min;
  if(missingBoardTable)other.m_timeTables=null;
  other.m_stops[1].m_stoppedVehicle=new LineData.Vehicle(){m_line=other,m_vehicle=new VehicleData(),m_nextStopIndex=2,m_departure=state.m_simulationTime.Ticks-Min};
  // Exercise exact matching independently when no nearby path rewrite can be certified.
  uint length=metres==0 && plannedOutsideService?0U:2048U;
  var c=new CitizenData(){m_gameState=state,m_currentStop=old.m_stops[1],m_character=new CharacterData(){m_atDestination=true},
   m_transportPath=new CitizenData.PathData(){m_path=new PathManager.Segment[]{old.m_stops[1].m_segment,old.m_stops[2].m_segment},m_segmentCost=new long[]{50,0},m_length=length,m_pathFindTime=state.m_simulationTime.Ticks-1}};
  var before=c.m_transportPath.m_path;long checks=CIM2StageTransit.CandidateChecks;
  CIM2StageTransit.Choose(c);
  bool selected=c.m_currentStop==other.m_stops[1] && c.m_transportPath.m_path[0]==other.m_stops[1].m_segment;
  if(CIM2StageTransit.CandidateChecks-checks!=1 || selected!=expect || (!expect && c.m_transportPath.m_path!=before))
   throw new Exception("unavailable plan selection differs: service="+(CIM2StageTransit.TimingOptions()&1)+" alight metres="+metres+" candidate outside service="+candidateOutsideService+" planned outside service="+plannedOutsideService+" unknown original timing="+unknownPlan+" expected="+expect);
  if(selected && c.m_transportPath.m_segmentCost[0]!=50)throw new Exception("unavailable plan replacement changed fare");
 }
 static void Main(string[] args){
  try{
   if(args.Length==1 && args[0]=="candidate-service-diagnostic"){UnavailablePlan(0,true,false,false);return;}
   if(args.Length==1 && args[0]=="nearby-unavailable-diagnostic"){UnavailablePlan(150,false,true,true);return;}
   if(args.Length==1 && args[0]=="exact-unknown-original"){UnavailablePlan(0,false,true,true,true);return;}
   if(args.Length==1 && args[0]=="same-onward-unknown-terminal"){SharedTransfer(true,false,false,true);return;}
   RunAll();
   UnavailablePlans();
  }catch(Exception e){Console.WriteLine("FAIL "+e.Message);Environment.Exit(1);}
 }
 static void RunAll(){
  Run(100,false,false,false,false,false,false,true);Run(150,false,false,false,false,false,false,true);Run(151,false,false,false,false,false,false,false);
  Run(20,true,false,false,false,false,false,false);Run(20,false,true,false,false,false,false,false);Run(20,false,false,true,false,false,false,false);
  Run(20,false,false,false,true,false,false,false);Run(20,false,false,false,false,true,false,false);Run(20,false,false,false,false,false,true,false);
  Run(130,true,false,false,false,false,false,true,true);Run(106,true,false,false,false,false,false,true,true);Run(105,true,false,false,false,false,false,false,true);Run(130,true,false,false,false,false,false,false,true,1);Run(130,true,false,false,false,false,false,false,true,2);
  Run(106,true,false,false,false,false,false,true,true,4);Run(105,true,false,false,false,false,false,false,true,4);
  Run(106,true,false,false,false,false,false,true,true,8);Run(105,true,false,false,false,false,false,false,true,8);
  Transfer(10,true);Transfer(100,false);
  Run(100,false,false,false,false,false,false,false,false,3);Transfer(10,false,true);
  Balance(false);Balance(true);
  Console.WriteLine("PASS nearby alight 100/150m, crossing-inclusive 150m, >150m, disconnected/reversed edge, invalid geometry, capacity/fare/quality/edit guards and catching/missing a future departure");
 }
 static void UnavailablePlans(){
  bool service=(CIM2StageTransit.TimingOptions()&1)!=0;
  UnavailablePlan(0,false,true,true);UnavailablePlan(150,false,true,true);UnavailablePlan(151,false,true,false);
  UnavailablePlan(0,true,true,!service);UnavailablePlan(150,true,true,!service);
  UnavailablePlan(0,false,true,true,true);UnavailablePlan(150,false,true,false,true);
  UnavailablePlan(0,false,false,true,false,true);
  UnavailablePlan(0,false,false,true,false,false,true);
  UnavailablePlan(0,false,false,false,false,false,true,true);
  UnavailablePlan(0,true,false,!service);UnavailablePlan(150,true,false,!service);
  UnavailablePlan(0,false,false,true,missingBoardTable:true);
  SharedTransfer(true,false,false,true);
  SharedTransfer(false,false,false,false);
  SharedTransfer(true,true,false,!service);
  SharedTransfer(true,false,true,true);
  Console.WriteLine("PASS unavailable original service with positive exact and nearby candidates, distance limit and candidate service guards");
 }
 static void SharedTransfer(bool sameDeparture,bool lateClosure,bool originalUnknown,bool expect){
  CIM2StageTransit.Reset();state=new GameState(){m_simulationTime=new DateTime(2013,6,10,7,0,0),m_frameTimeSpan=300000,m_citizenSpeed=100,m_transportManager=new TransportManager()};
  var board=Point(new RoadData(),0);var change=Point(new RoadData(),0);var end=Point(new RoadData(),0);
  var a=Line(1,board,change);var b=Line(2,board,change);var c=Line(3,change,end);var d=Line(4,end,board);
  var roads=new[]{new RoadPathSegment(){m_road=new RoadData()}};
  a.m_stops[1].m_path=b.m_stops[1].m_path=roads;a.m_stops[2].m_path=b.m_stops[2].m_path=roads;
  a.m_nextLine=b;b.m_nextLine=c;c.m_nextLine=d;state.m_transportManager.m_firstLine=a;
  long now=state.m_simulationTime.TimeOfDay.Ticks;
  c.m_timeTables[0].m_rows=new[]{new LineData.TimeTableRow(){m_departure=now+(sameDeparture?30:5)*Min},new LineData.TimeTableRow(){m_departure=now+40*Min},new LineData.TimeTableRow(){m_departure=now+50*Min}};
  var path=new PathManager.Segment[lateClosure?4:3];path[0]=a.m_stops[1].m_segment;path[1]=a.m_stops[2].m_segment;path[2]=c.m_stops[1].m_segment;
  c.m_stops[1].m_segment.m_connectedFrom=new[]{a.m_stops[2].m_segment,b.m_stops[2].m_segment};
  if(lateClosure){path[3]=d.m_stops[1].m_segment;d.m_stops[1].m_segment.m_connectedFrom=new[]{c.m_stops[1].m_segment};
   d.m_timeTables[0].m_rows[0].m_departure=now+175*Min;d.m_stops[2].m_timeOffset=-1;
  }else if(!originalUnknown)c.m_stops[2].m_timeOffset=-1;
  if(originalUnknown)a.m_stops[3].m_timeOffset=-1;
  b.m_stops[1].m_stoppedVehicle=new LineData.Vehicle(){m_line=b,m_vehicle=new VehicleData(),m_nextStopIndex=2,m_departure=state.m_simulationTime.Ticks-Min};
  var person=new CitizenData(){m_gameState=state,m_currentStop=a.m_stops[1],m_character=new CharacterData(){m_atDestination=true},
   m_transportPath=new CitizenData.PathData(){m_path=path,m_segmentCost=new long[path.Length],m_pathFindTime=state.m_simulationTime.Ticks-1}};
  CIM2StageTransit.Choose(person);
  if((person.m_currentStop==b.m_stops[1])!=expect)throw new Exception("shared onward service: same="+sameDeparture+" later closure="+lateClosure+" unknown A="+originalUnknown+" expected="+expect);
 }
}
