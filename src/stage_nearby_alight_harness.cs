using System;
class NearbyTests {
 const long Min=600000000;
 static int pairStatus=1,reverseStatus=4,nearbyRequests;
 static long pairDistance,reverseDistance;
 static IStopData pairSource,pairTarget;
 static void Pair(IStopData source,IStopData target,long length,int status=1,long reverse=-1){
  pairSource=source;pairTarget=target;pairDistance=length;pairStatus=status;
  reverseStatus=reverse>=0?1:4;reverseDistance=reverse;
  CIM2WalkTiming.TestNearbyAlightWalk=ReadPair;
 }
 static int ReadPair(GameState world,IStopData source,IStopData target,out long length){
  length=-1;if(!Object.ReferenceEquals(world,state))return 2;
  if(Object.ReferenceEquals(source,pairSource) && Object.ReferenceEquals(target,pairTarget)){
   nearbyRequests++;length=pairDistance;return pairStatus;
  }
  if(Object.ReferenceEquals(source,pairTarget) && Object.ReferenceEquals(target,pairSource)){
   length=reverseDistance;return reverseStatus;
  }
  return 4;
 }
 sealed class MeasuredSegment:TransportPathSegment{
  public uint To,From,AnotherFrom;
  public override uint GetConnectionLengthTo(int i){return To;}
  public override uint GetConnectionLengthFrom(int i){return i==0?From:AnotherFrom;}
 }
 static MeasuredSegment Measured(LineData line,int slot){
  var old=line.m_stops[slot].m_segment;
  var value=new MeasuredSegment{m_line=line,m_stopIndex=slot,m_length=old.m_length,
     m_connectedFrom=old.m_connectedFrom,m_connectedTo=old.m_connectedTo};
  line.m_stops[slot].m_segment=value;
  if(slot>1)line.m_stops[slot-1].m_segment.m_connectedTo=new PathManager.Segment[]{value};
  return value;
 }
 static GameState state;static CompanyData company=new CompanyData();static VehicleTypeObject type=new VehicleTypeObject(){m_id="bus"};
 static StopData Point(RoadData r,int metres){return new StopData(){Road=r,Position=metres*1024,Lane=1};}
 static LineData Line(uint id,IStopData board,IStopData goal){
  var l=new LineData(){m_objectID=id,m_owner=company,m_type=type,m_gameState=state,m_active=true,m_complete=true,m_stops=new LineData.Stop[5],m_timeTables=new LineData.TimeTable[]{new LineData.TimeTable(){m_activeDays=127,m_rows=new LineData.TimeTableRow[]{new LineData.TimeTableRow(){m_departure=state.m_simulationTime.TimeOfDay.Ticks+20*Min}}}}};
  for(int i=0;i<5;i++){l.m_stops[i]=new LineData.Stop(){m_line=l,m_stop=i==1?board:i==3?goal:board,m_timeOffset=i*Min};l.m_stops[i].m_segment=new TransportPathSegment(){m_line=l,m_stopIndex=i,m_length=1024};}
  for(int i=1;i<3;i++)l.m_stops[i].m_segment.m_connectedTo=new PathManager.Segment[]{l.m_stops[i+1].m_segment};return l;
 }
 static void Run(int metres,bool crossRoad,bool full,bool late,bool extraZone,bool worseQuality,bool edited,
                 bool expect,int variant=0,long fixedLength=-1,int provider=1,long reverse=-1,bool retry=false){
  CIM2StageTransit.Reset();state=new GameState(){m_simulationTime=new DateTime(2013,6,10,7,0,0),m_frameTimeSpan=300000,m_citizenSpeed=100,m_transportManager=new TransportManager()};
  var road=new RoadData();
  var board=Point(new RoadData(),10);var goal=Point(road,100);
  var near=Point(crossRoad?new RoadData():road,100+metres);
  Pair(near,goal,fixedLength>=0?fixedLength:metres*1024L,provider,reverse);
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
  if(retry){
   pairStatus=2;CIM2StageTransit.Choose(c);
   if(c.m_transportPath.m_path!=original)throw new Exception("Retired measurement rewrote the plan");
   pairStatus=1;CIM2StageTransit.Choose(c);
   if(c.m_transportPath.m_path==original)throw new Exception("The same pending candidate did not use fresh road evidence");
   c.m_transportPath.m_path=original;c.m_transportPath.m_length=2048;c.m_currentStop=old.m_stops[1];
   pairStatus=2;CIM2StageTransit.Choose(c);
   if(c.m_transportPath.m_path!=original)throw new Exception("Stage reused an expired certificate");
  }
 }
 static void Transfer(int metres,bool expect,bool foreignReturn=false,bool once=false,bool unknownOriginal=false){
  CIM2StageTransit.Reset();state=new GameState(){m_simulationTime=new DateTime(2013,6,10,7,0,0),m_frameTimeSpan=300000,m_citizenSpeed=100,m_transportManager=new TransportManager()};
  var road=new RoadData(){m_gameState=state,m_lanes=new RoadLane[]{new RoadLane(),new RoadLane(){m_typeMask=RoadLane.Sidewalk,m_length=1000*1024},new RoadLane(){m_typeMask=RoadLane.Sidewalk|RoadLane.Backward,m_length=1000*1024}},m_walkSegmentA=new RoadPathSegment(),m_walkSegmentB=new RoadPathSegment()};
  var board=Point(new RoadData(),0);var goal=Point(road,100);var near=Point(road,100+metres);var old=Line(1,board,goal);var other=Line(2,board,near);var tail=Line(3,goal,board);
  Pair(near,goal,metres*1024L);
  var oldLast=Measured(old,2);var alternativeLast=Measured(other,2);var onward=Measured(tail,1);
  onward.From=once?30U*2048U:0U;
  oldLast.To=unknownOriginal?4U*2048U:onward.From;
  onward.AnotherFrom=(uint)metres*2048U;
  alternativeLast.To=once?8U*2048U:onward.AnotherFrom;
  long origin=state.m_simulationTime.TimeOfDay.Ticks;
  tail.m_timeTables[0].m_rows=new[]{new LineData.TimeTableRow(){m_departure=origin+(once?Min*17/6:Min*3/2)},new LineData.TimeTableRow(){m_departure=origin+20*Min}};
  old.m_nextLine=other;other.m_nextLine=tail;state.m_transportManager.m_firstLine=old;
  old.m_stops[2].m_segment.m_connectedTo=new PathManager.Segment[]{tail.m_stops[1].m_segment};other.m_stops[2].m_segment.m_connectedTo=new PathManager.Segment[]{tail.m_stops[1].m_segment};tail.m_stops[1].m_segment.m_connectedFrom=new PathManager.Segment[]{old.m_stops[2].m_segment,other.m_stops[2].m_segment};
  foreach(var line in new LineData[]{old,other})line.m_stops[1].m_stoppedVehicle=new LineData.Vehicle(){m_line=line,m_vehicle=new VehicleData(),m_nextStopIndex=2,m_departure=state.m_simulationTime.Ticks-Min};
  var c=new CitizenData(){m_gameState=state,m_currentStop=old.m_stops[1],m_character=new CharacterData(){m_atDestination=true},m_transportPath=new CitizenData.PathData(){m_path=new PathManager.Segment[]{old.m_stops[1].m_segment,old.m_stops[2].m_segment,tail.m_stops[1].m_segment},m_segmentCost=new long[]{50,0,50},m_length=3072+onward.From,m_pathFindTime=state.m_simulationTime.Ticks-1}};
  if(foreignReturn){tail.m_owner=new CompanyData();c.m_transportPath.m_path=new PathManager.Segment[]{old.m_stops[1].m_segment,old.m_stops[2].m_segment,tail.m_stops[1].m_segment,old.m_stops[3].m_segment};c.m_transportPath.m_segmentCost=new long[]{50,0,50,0};c.m_transportPath.m_length=4096;}
  var original=c.m_transportPath.m_path;CIM2StageTransit.Choose(c);if((original!=c.m_transportPath.m_path)!=expect)throw new Exception("transfer/fare decision differs: metres="+metres+" foreign return="+foreignReturn+" expected="+expect);
  if(expect && (c.m_transportPath.m_segmentCost[2]!=50 || c.m_transportPath.m_path[2]!=tail.m_stops[1].m_segment))throw new Exception("future transfer or fare lost");
  if(expect && c.m_transportPath.m_length!=3072+(unknownOriginal?onward.From:onward.AnotherFrom))throw new Exception("Native transfer length must replace the old edge once");
  if(once && !expect)throw new Exception("The only valid connection was missed by counting the former platform again");

 }
 static void Balance(bool crowded){
  CIM2StageTransit.Reset();state=new GameState(){m_simulationTime=new DateTime(2013,6,10,7,0,0),m_frameTimeSpan=300000,m_citizenSpeed=100,m_transportManager=new TransportManager()};
  var road=new RoadData(){m_gameState=state,m_lanes=new RoadLane[]{new RoadLane(),new RoadLane(){m_typeMask=RoadLane.Sidewalk,m_length=1000*1024},new RoadLane(){m_typeMask=RoadLane.Sidewalk|RoadLane.Backward,m_length=1000*1024}},m_walkSegmentA=new RoadPathSegment(),m_walkSegmentB=new RoadPathSegment()};
  var board=Point(new RoadData(),0);var goal=Point(road,100);var near=Point(road,200);var old=Line(1,board,goal);var a=Line(2,board,near);var b=Line(3,board,near);Pair(near,goal,100*1024);old.m_nextLine=a;a.m_nextLine=b;state.m_transportManager.m_firstLine=old;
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
  Pair(other.m_stops[3].m_stop,goal,metres*1024L,metres==0?3:1);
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
   if(args.Length==1 && args[0]=="same-alight-transfer-once"){Transfer(100,true,once:true);return;}
   if(args.Length==1 && args[0]=="candidate-service-diagnostic"){UnavailablePlan(0,true,false,false);return;}
   if(args.Length==1 && args[0]=="nearby-unavailable-diagnostic"){UnavailablePlan(200,false,true,true);return;}
   if(args.Length==1 && args[0]=="exact-unknown-original"){UnavailablePlan(0,false,true,true,true);return;}
   if(args.Length==1 && args[0]=="same-onward-unknown-terminal"){SharedTransfer(true,false,false,true);return;}
   RunAll();
   UnavailablePlans();
  }catch(Exception e){Console.WriteLine("FAIL "+e.Message);Environment.Exit(1);}
 }
 static void PrimeOnce(){
  CIM2StageTransit.Reset();
  state=new GameState(){m_simulationTime=new DateTime(2013,6,10,7,0,0),m_frameTimeSpan=300000,
    m_citizenSpeed=100,m_transportManager=new TransportManager()};
  var board=Point(new RoadData(),5);var goal=Point(new RoadData(),100);var near=Point(new RoadData(),140);
  var original=Line(1,board,goal);var alternate=Line(2,board,near);
  state.m_transportManager.m_firstLine=original;original.m_nextLine=alternate;
  var person=new CitizenData{m_gameState=state,m_timer=2,m_currentStop=original.m_stops[1],
   m_character=new CharacterData{m_atDestination=true},m_transportPath=new CitizenData.PathData{
    m_path=new PathManager.Segment[]{original.m_stops[1].m_segment,original.m_stops[2].m_segment},
    m_segmentCost=new long[]{50,0},m_length=2048,m_pathFindTime=state.m_simulationTime.Ticks-1}};
  Pair(near,goal,140*1024,0);nearbyRequests=0;CIM2WalkTiming.TestNearbyPressure=true;
  CIM2StageTransit.Normalize(person);CIM2StageTransit.Normalize(person);
  if(nearbyRequests!=1 || alternate.m_stops[1].m_stoppedVehicle!=null)
   throw new Exception("The chosen physical pair was not requested once before a vehicle existed");
  CIM2StageTransit.AdvanceNearbyAlightHints(state);
  if(nearbyRequests!=2)throw new Exception("A full Walking queue lost the in-progress physical key");
  CIM2WalkTiming.TestNearbyPressure=false;
  CIM2StageTransit.AdvanceNearbyAlightHints(state);
  CIM2StageTransit.AdvanceNearbyAlightHints(state);
  if(nearbyRequests!=3)throw new Exception("Accepted warm work did not resume from the saved candidate cursor");
  CIM2WalkTiming.TestNearbyEpoch++;
  CIM2StageTransit.Normalize(person);
  if(nearbyRequests!=4)throw new Exception("A changed road epoch kept the old prime stamp");
  pairStatus=1;person.m_timer=0;
  CIM2StageTransit.SetStoppedVehicle(alternate.m_stops[1],new LineData.Vehicle{m_line=alternate,m_vehicle=new VehicleData(),
   m_nextStopIndex=2,m_departure=state.m_simulationTime.Ticks-Min});
  CIM2StageTransit.Choose(person);
  if(person.m_currentStop!=alternate.m_stops[1])throw new Exception("The first eligible vehicle could not use its ready certificate");
 } static void RunAll(){
  Run(199,false,false,false,false,false,false,true);
  Run(200,false,false,false,false,false,false,true);
  Run(200,false,false,false,false,false,false,false,fixedLength:200L*1024+1);
  Run(25,true,false,false,false,false,false,true,fixedLength:177L*1024,reverse:260L*1024);
  Run(25,true,false,false,false,false,false,false,fixedLength:260L*1024,reverse:177L*1024);
  Run(20,true,false,false,false,false,false,false,provider:4,reverse:80L*1024);
  Run(20,true,false,false,false,false,false,false,provider:0,retry:true);
  Run(20,true,false,false,false,false,false,false,provider:3);
  Run(20,false,true,false,false,false,false,false);
  Run(20,false,false,true,false,false,false,false);
  Run(20,false,false,false,true,false,false,false);
  Run(20,false,false,false,false,true,false,false);
  Run(20,false,false,false,false,false,true,false);
  Run(100,false,false,false,false,false,false,false,variant:3);
  Transfer(10,true);Transfer(100,false);Transfer(100,true,once:true);Transfer(100,true,once:true,unknownOriginal:true);Transfer(10,false,true);
  Balance(false);Balance(true);PrimeOnce();
  Console.WriteLine("PASS directional exact fixed 199m/200m/200m+1, detour, disconnection, pending/retired evidence, native transfers and fare/capacity guards");
 }
 static void UnavailablePlans(){
  bool service=(CIM2StageTransit.TimingOptions()&1)!=0;
  UnavailablePlan(0,false,true,true);UnavailablePlan(200,false,true,true);UnavailablePlan(201,false,true,false);
  UnavailablePlan(0,true,true,!service);UnavailablePlan(200,true,true,!service);
  UnavailablePlan(0,false,true,true,true);UnavailablePlan(200,false,true,false,true);
  UnavailablePlan(0,false,false,true,false,true);
  UnavailablePlan(0,false,false,true,false,false,true);
  UnavailablePlan(0,false,false,false,false,false,true,true);
  UnavailablePlan(0,true,false,!service);UnavailablePlan(200,true,false,!service);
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
