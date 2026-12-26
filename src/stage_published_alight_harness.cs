using System;

class StagePublishedAlightTests {
 const long Minute=600000000L, Metre=1024L;
 static GameState world;
 static BuildingData destination;
 static readonly CompanyData company=new CompanyData();
 static readonly VehicleTypeObject bus=new VehicleTypeObject{m_id="bus"};
 static IStopData boarding,originalStop,alternateStop,transferStop;
 static TransportPathSegment originalLast,alternateLast,nextBoard;
 static long oldWalk,newWalk;
 static int oldStatus,newStatus;
 static bool buildingJourney;
 static int publicationReads,wrongReads;

 static int ReadTransfer(GameState state,TransportPathSegment from,TransportPathSegment to,out long walk){
  walk=-1;
  if(state!=world || buildingJourney || to!=nextBoard){wrongReads++;return 3;}
  if(from==originalLast){walk=oldWalk;return oldStatus;}
  if(from==alternateLast){walk=newWalk;return newStatus;}
  return 3;
 }
 static int ReadBuilding(GameState state,BuildingData building,int citizen,IStopData from,out long walk){
  walk=-1;
  if(state!=world || !buildingJourney || building!=destination || citizen!=41){wrongReads++;return 3;}
  if(from==originalStop){walk=oldWalk;return oldStatus;}
  if(from==alternateStop){walk=newWalk;return newStatus;}
  return 3;
 }
 static LineData Line(uint id,IStopData board,IStopData alight,int rideMinutes){
  var line=new LineData{m_objectID=id,m_owner=company,m_type=bus,m_gameState=world,m_active=true,m_complete=true,
   m_stops=new LineData.Stop[4]};
  for(int i=0;i<line.m_stops.Length;i++){
   line.m_stops[i]=new LineData.Stop{m_line=line,m_stop=i==3?alight:board,
    m_timeOffset=(i==3?rideMinutes+1:i)*Minute,
    m_segment=new TransportPathSegment{m_line=line,m_stopIndex=i,m_length=1024}};
  }
  var departure=world.m_simulationTime.TimeOfDay.Ticks-Minute;
  line.m_timeTables=new[]{new LineData.TimeTable{m_activeDays=127,
   m_rows=new[]{new LineData.TimeTableRow{m_departure=departure}}}};
  return line;
 }
 static void VehicleAt(LineData line,bool full){
  line.m_stops[1].m_stoppedVehicle=new LineData.Vehicle{m_line=line,
   m_vehicle=new VehicleData{m_passengerCount=full?40:0},m_nextStopIndex=2,
   m_departure=world.m_simulationTime.Ticks-Minute};
 }
 static void Reset(bool transfer,long originalDistance,long alternateDistance,int originalResult,int alternateResult,bool present,bool retireOnCommit){
  CIM2StageTransit.Reset();
  CIM2WalkTiming.TestPlanningLayout=null;
  world=new GameState{m_simulationTime=new DateTime(2013,6,10,7,0,0),m_frameTimeSpan=300000,
   m_citizenSpeed=100,m_transportManager=new TransportManager()};
  destination=new BuildingData{m_gameState=world};boarding=new StopData();originalStop=new StopData();
  alternateStop=new StopData();transferStop=new StopData();
  buildingJourney=!transfer;publicationReads=wrongReads=0;
  oldWalk=originalDistance;newWalk=alternateDistance;oldStatus=originalResult;newStatus=alternateResult;
  CIM2WalkTiming.TestStagePublishedHandle=state=>{publicationReads++;return present&&state==world&&(!retireOnCommit||publicationReads==1)?world:null;};
  CIM2WalkTiming.TestStagePublishedTransfer=ReadTransfer;
  CIM2WalkTiming.TestStagePublishedBuilding=ReadBuilding;
  CIM2WalkTiming.TestNearbyAlightWalk=delegate(GameState state,IStopData from,IStopData to,out long walk){
   throw new Exception("A boarding decision tried to warm or measure a stop-to-stop hint");
  };
 }
 static void Run(string label,bool transfer,long originalDistance,long alternateDistance,bool expect,
                 int originalResult=1,int alternateResult=1,bool present=true,bool full=false,
                 int oldRide=4,int newRide=2,bool retireOnCommit=false){
  Reset(transfer,originalDistance,alternateDistance,originalResult,alternateResult,present,retireOnCommit);
  var original=Line(1,boarding,originalStop,oldRide);var alternative=Line(2,boarding,alternateStop,newRide);
  originalLast=original.m_stops[2].m_segment;alternateLast=alternative.m_stops[2].m_segment;
  var tail=Line(3,transferStop,new StopData(),2);nextBoard=tail.m_stops[1].m_segment;
  var clock=world.m_simulationTime.TimeOfDay.Ticks;
  tail.m_timeTables[0].m_rows=new[]{new LineData.TimeTableRow{m_departure=clock+7*Minute},
                                  new LineData.TimeTableRow{m_departure=clock+19*Minute}};
  // TickInitTransport obtains the real walk endpoints from these path nodes.
  // The published local graph can certify a pair absent from the old topology.
  world.m_transportManager.m_firstLine=original;original.m_nextLine=alternative;alternative.m_nextLine=tail;
  VehicleAt(original,false);VehicleAt(alternative,full);
  var path=transfer?
    new PathManager.Segment[]{original.m_stops[1].m_segment,originalLast,nextBoard,tail.m_stops[2].m_segment}:
    new PathManager.Segment[]{original.m_stops[1].m_segment,originalLast};
  long[] quotes=transfer?new long[]{37,0,50,0}:new long[]{37,0};
  uint length=(uint)(path.Length*1024+oldWalk*2+9000);
  var citizen=new CitizenData{m_gameState=world,m_citizenID=41,m_targetLocation=destination,m_currentStop=original.m_stops[1],
   m_character=new CharacterData{m_atDestination=true},
   m_transportPath=new CitizenData.PathData{m_path=path,m_segmentCost=quotes,m_length=length,
    m_pathFindTime=world.m_simulationTime.Ticks-1,m_startSegment1=path[0],m_endSegment1=path[path.Length-1]}};
  long noPath=CIM2StageTransit.NearbyNoPath;
  CIM2StageTransit.Choose(citizen);
  var result=citizen.m_transportPath;
  if(expect!=(result.m_path!=path) || wrongReads!=0)throw new Exception(label+": unexpected rewrite or walk endpoint");
  if(!expect){
   if(result.m_length!=length || result.m_segmentCost!=quotes || citizen.m_currentStop!=original.m_stops[1])
    throw new Exception(label+": rejected trip was changed");
   if((alternateResult==0 || alternateResult==2 || alternateResult==3 || transfer) && CIM2StageTransit.NearbyNoPath!=noPath)
    throw new Exception(label+": unavailable or ineligible table entry was reported as no pedestrian path");
   if(retireOnCommit && publicationReads!=2)throw new Exception(label+": generation was not rechecked at commit");
   if(!transfer && alternateResult==4 && CIM2StageTransit.NearbyNoPath!=noPath+1)
    throw new Exception(label+": confirmed no-path count lost");
   return;
  }
  if(result.m_path.Length!=path.Length || result.m_path[1]!=alternateLast ||
     result.m_path[1]==originalLast || result.m_segmentCost[0]!=37 || result.m_segmentCost[1]!=0 ||
     result.m_length!=length+2*(newWalk-oldWalk) || citizen.m_currentStop!=alternative.m_stops[1] ||
     result.m_startSegment1!=alternative.m_stops[1].m_segment || publicationReads<2)
   throw new Exception(label+": ride, fare, published generation, or exact one-walk delta was lost");
  if(transfer && (result.m_path[2]!=nextBoard || result.m_segmentCost[2]!=50 || result.m_endSegment1!=path[3]))
   throw new Exception(label+": published directed edge did not retain the real onward ride");
  if(!transfer && result.m_endSegment1!=alternateLast)
   throw new Exception(label+": terminal path still points at the former alighting station");
 }
 static void SameStopExactMatchWithoutPublication(){
  Reset(false,0,0,3,3,false,false);
  var original=Line(1,boarding,originalStop,4);var alternative=Line(2,boarding,originalStop,2);
  world.m_transportManager.m_firstLine=original;original.m_nextLine=alternative;
  var road=new RoadData();
  for(int i=1;i<3;i++){
   var shared=new RoadPathSegment{m_road=road,m_typeMask=1};
   original.m_stops[i].m_path=alternative.m_stops[i].m_path=new[]{shared};
  }
  VehicleAt(original,false);VehicleAt(alternative,false);
  var path=new PathManager.Segment[]{original.m_stops[1].m_segment,original.m_stops[2].m_segment};
  var citizen=new CitizenData{m_gameState=world,m_currentStop=original.m_stops[1],m_character=new CharacterData{m_atDestination=true},
   m_transportPath=new CitizenData.PathData{m_path=path,m_segmentCost=new long[]{37,0},
    m_length=2048,m_pathFindTime=world.m_simulationTime.Ticks-1}};
  CIM2StageTransit.Choose(citizen);
  if(citizen.m_currentStop!=alternative.m_stops[1])throw new Exception("identical physical ride lost without a published table");
 }
 static void FixedTransferSlotsFollowPublishedLayout(){
  Reset(true,0,0,3,3,true,false);
  var source=Line(1,boarding,originalStop,4);var onward=Line(2,transferStop,new StopData(),2);
  var from=source.m_stops[2].m_segment;var earlier=onward.m_stops[1].m_segment;var selected=onward.m_stops[2].m_segment;
  from.m_connectedTo=new PathManager.Segment[]{selected,earlier};
  earlier.m_connectedTo=new PathManager.Segment[]{selected};
  var layout=new CIM2WalkTiming.FixturePlanningLayout();
  layout.Forward[from]=new PathManager.Segment[]{earlier,selected};
  CIM2WalkTiming.TestPlanningLayout=layout;
  CIM2WalkTiming.TestStagePublishedTransfer=delegate(GameState state,TransportPathSegment start,TransportPathSegment target,out long walk){
   walk=-1;
   if(state!=world || start!=from)throw new Exception("normalization read from the wrong source segment");
   if(target==selected){walk=80*Metre;return 1;}
   if(target==earlier){walk=15*Metre;return 1;}
   throw new Exception("normalization read a mismatched target slot");
  };
  onward.m_timeTables[0].m_rows[0].m_departure=world.m_simulationTime.TimeOfDay.Ticks+10*Minute;
  var segmentPath=new PathManager.Segment[]{from,selected};
  var citizen=new CitizenData{m_gameState=world,m_currentTransport=new LineData.Vehicle{m_line=source},
   m_transportIndex=1,m_timer=2,m_transportPath=new CitizenData.PathData{m_path=segmentPath,
    m_pathFindTime=world.m_simulationTime.Ticks-1,m_segmentCost=new long[]{15,30},m_length=164864}};
  if(!CIM2StageTransit.NormalizeTransfer(citizen) ||
     citizen.m_transportPath.m_path.Length!=3 || citizen.m_transportPath.m_path[1]!=earlier ||
     citizen.m_transportPath.m_path[2]!=selected || citizen.m_transportPath.m_segmentCost[1]!=30 ||
     citizen.m_transportPath.m_segmentCost[2]!=0 || citizen.m_transportPath.m_length!=32768)
   throw new Exception("normalized transfer used a slot from the native graph instead of the published graph");
 }
 static void PublishedExclusionBlocksNativeSameStopInheritance(){
  Reset(true,0,0,3,3,true,false);
  var original=Line(1,boarding,originalStop,4);var other=Line(2,boarding,originalStop,2);
  var onward=Line(3,originalStop,new StopData(),2);
  var from=original.m_stops[2].m_segment;var alternate=other.m_stops[2].m_segment;var target=onward.m_stops[1].m_segment;
  var layout=new CIM2WalkTiming.FixturePlanningLayout();
  layout.Forward[from]=new PathManager.Segment[]{target};layout.Forward[alternate]=new PathManager.Segment[0];
  CIM2WalkTiming.TestPlanningLayout=layout;
  CIM2WalkTiming.TestStagePublishedTransfer=delegate(GameState state,TransportPathSegment begin,TransportPathSegment end,out long walk){
   walk=-1;
   if(state==world && begin==from && end==target){walk=0;return 1;}
   return 4;
  };
  from.m_connectedTo=new PathManager.Segment[]{target};target.m_connectedFrom=new PathManager.Segment[]{from};
  var road=new RoadData();
  for(int i=1;i<3;i++){
   var roads=new[]{new RoadPathSegment{m_road=road,m_typeMask=1}};
   original.m_stops[i].m_path=other.m_stops[i].m_path=roads;
  }
  world.m_transportManager.m_firstLine=original;original.m_nextLine=other;other.m_nextLine=onward;
  VehicleAt(original,false);VehicleAt(other,false);
  onward.m_timeTables[0].m_rows[0].m_departure=world.m_simulationTime.TimeOfDay.Ticks+4*Minute;
  var path=new PathManager.Segment[]{original.m_stops[1].m_segment,from,target,onward.m_stops[2].m_segment};
  var citizen=new CitizenData{m_gameState=world,m_citizenID=41,m_targetLocation=destination,m_currentStop=original.m_stops[1],
   m_character=new CharacterData{m_atDestination=true},m_transportPath=new CitizenData.PathData{m_path=path,
    m_segmentCost=new long[]{37,0,15,0},m_length=4096,m_pathFindTime=world.m_simulationTime.Ticks-1}};
  CIM2StageTransit.Choose(citizen);
  if(citizen.m_currentStop!=original.m_stops[1] || citizen.m_transportPath.m_path!=path)
   throw new Exception("an excluded transfer escaped through native same-stop inheritance");
 }
 static void Main(){
  Run("terminal exact additional-walk limit",false,250*Metre,350*Metre,true);
  Run("terminal one unit above the limit",false,250*Metre,350*Metre+1,false);
  Run("terminal shorter egress above the old absolute limit",false,450*Metre,400*Metre,true);
  Run("terminal ETA accounts for original and alternate egress",false,250*Metre,350*Metre,false,oldRide:3,newRide:2);
  Run("terminal pending measurement",false,250*Metre,251*Metre,false,alternateResult:0);
  Run("terminal retired evidence",false,250*Metre,251*Metre,false,alternateResult:2);
  Run("terminal missing same building entrance",false,250*Metre,251*Metre,false,alternateResult:3);
  Run("terminal confirmed no road path",false,250*Metre,251*Metre,false,alternateResult:4);
  Run("terminal whole table unpublished",false,250*Metre,251*Metre,false,present:false);
  Run("terminal generation retires before the swap",false,250*Metre,251*Metre,false,retireOnCommit:true);
  Run("terminal keeps capacity",false,250*Metre,251*Metre,false,full:true);
  Run("transfer exact additional-walk limit and 08-minute connection",true,250*Metre,350*Metre,true);
  Run("transfer one unit above the limit",true,250*Metre,350*Metre+1,false);
  Run("transfer original direction unavailable",true,250*Metre,251*Metre,false,originalResult:4);
  Run("transfer alternate direction ineligible",true,250*Metre,251*Metre,false,alternateResult:4);
  Run("transfer misses its onward service",true,250*Metre,350*Metre,false,oldRide:4,newRide:3);
  SameStopExactMatchWithoutPublication();
  FixedTransferSlotsFollowPublishedLayout();
  PublishedExclusionBlocksNativeSameStopInheritance();
  Console.WriteLine("Published Stage alighting cases passed.");
 }
}
