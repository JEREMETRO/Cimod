using System;
using System.Diagnostics;
using S=PathManager.Segment;
class Stop:IStopData { public bool CanStopHere(){return true;} public int GetQuality(){return 100;} }
class StageTests {
 static void Check(bool value,string message){if(!value){Console.WriteLine("FAIL "+message);throw new Exception(message);}}
 static CompanyData company=new CompanyData();static VehicleTypeObject type=new VehicleTypeObject(){m_id="bus"};
 const long Minute=600000000L;
 static void NormalizeAtStop(CitizenData c){
  var before=c.m_transportPath.m_path;CIM2StageTransit.Normalize(c);
  Check(c.m_transportPath.m_path==before,"walking normalization guessed boarding time");
  c.m_timer=0;var first=(TransportPathSegment)c.m_transportPath.m_path[c.m_transportIndex];
  c.SetCurrentStop(first.m_line.m_stops[first.m_stopIndex]);CIM2StageTransit.NormalizeRemaining(c);
 }
 static LineData Line(uint id,IStopData[] points,RoadPathSegment[][] roads){
  var line=new LineData();line.m_objectID=id;line.m_owner=company;line.m_type=type;
  line.m_active=line.m_complete=true;line.m_stops=new LineData.Stop[points.Length];
  for(int i=0;i<points.Length;i++){
   var stop=new LineData.Stop();stop.m_line=line;stop.m_stop=points[i];stop.m_path=roads[i];
   stop.m_segment=new TransportPathSegment();stop.m_segment.m_line=line;stop.m_segment.m_stopIndex=i;
   line.m_stops[i]=stop;
   stop.m_timeOffset=Math.Max(0,i-1)*Minute;
  }
  line.m_timeTables=new LineData.TimeTable[]{new LineData.TimeTable(){m_activeDays=127,m_rows=new LineData.TimeTableRow[7]}};
  for(int i=0;i<7;i++)line.m_timeTables[0].m_rows[i]=new LineData.TimeTableRow(){m_departure=(8*60+i*10)*Minute};
  return line;
 }
 static CitizenData Citizen(GameState state,params S[] path){
  var c=new CitizenData();c.m_gameState=state;c.m_timer=2;
  c.m_character=new CharacterData();c.m_character.m_atDestination=true;
  c.m_transportPath=new CitizenData.PathData();c.m_transportPath.m_path=path;
  c.m_transportPath.m_segmentCost=new long[path.Length];c.m_transportPath.m_pathFindTime=100;
  for(int i=0;i<path.Length;i++)c.m_transportPath.m_segmentCost[i]=i+1;
  return c;
 }
 static LineData.Vehicle Vehicle(LineData line,int i){
  var v=new LineData.Vehicle();v.m_line=line;v.m_vehicle=new VehicleData();v.m_nextStopIndex=i+1;v.m_waitingForPath=i;
  v.m_departure=(line.m_gameState==null?new DateTime(2013,5,28,8,30,0).Ticks:line.m_gameState.m_simulationTime.Ticks)-line.m_stops[i].m_timeOffset;
  return v;
 }
 // Verified native TickWalkTransport reads one quote, then consumes a same-line
 // block with monotonically nondecreasing stop indices (IL_08f2/0b9c..0c04).
 static long[] NativeCharges(CitizenData c){
  var path=c.m_transportPath.m_path;var costs=c.m_transportPath.m_segmentCost;
  var charges=new System.Collections.ArrayList();int i=c.m_transportIndex;
  while(i<path.Length){var first=(TransportPathSegment)path[i];int previous=first.m_stopIndex;
   charges.Add(costs[i++]);
   while(i<path.Length){var next=(TransportPathSegment)path[i];
    if(next.m_line!=first.m_line||next.m_stopIndex<previous)break;previous=next.m_stopIndex;i++;
   }
  }
  return (long[])charges.ToArray(typeof(long));
 }
 static void Main(string[] args){
  Check(IntPtr.Size==4,"must test 32-bit runtime");
  var points=new IStopData[]{new Stop(),new Stop(),new Stop(),new Stop(),new Stop(),new Stop()};
  var roads=new RoadPathSegment[points.Length][];
  for(int i=0;i<roads.Length;i++){var r=new RoadPathSegment();r.m_road=new RoadData();r.m_typeMask=1;roads[i]=new RoadPathSegment[]{r};}
  var main=Line(5,points,roads);var peak=Line(5003,points,roads);var suffix=Line(8,points,roads);
  var state=new GameState();state.m_frameTimeSpan=1000000;state.m_citizenSpeed=100;state.m_transportManager=new TransportManager();state.m_transportManager.m_firstLine=main;
  state.m_simulationTime=new DateTime(2013,5,28,8,30,0);main.m_nextLine=peak;peak.m_nextLine=suffix;
  main.m_gameState=peak.m_gameState=suffix.m_gameState=state;
  var c=Citizen(state,main.m_stops[1].m_segment,peak.m_stops[2].m_segment,main.m_stops[3].m_segment);
  NormalizeAtStop(c);
  Check(c.m_transportPath.m_path[1]==main.m_stops[2].m_segment,"false co-corridor transfer survived");
  Check(c.m_transportPath.m_segmentCost[0]==6&&c.m_transportPath.m_segmentCost[1]==0,"fare quotation changed or duplicate charge");
  var staleFuture=Citizen(state,main.m_stops[1].m_segment,peak.m_stops[2].m_segment,main.m_stops[3].m_segment);
  var stalePath=staleFuture.m_transportPath.m_path;peak.m_lineEditTime=staleFuture.m_transportPath.m_pathFindTime;
  NormalizeAtStop(staleFuture);
  Check(staleFuture.m_transportPath.m_path==stalePath,"normalization erased an edited future line before native revalidation");
  peak.m_lineEditTime=0;
  var transferring=Citizen(state,suffix.m_stops[1].m_segment,main.m_stops[2].m_segment,peak.m_stops[3].m_segment);
  transferring.m_transportIndex=1;transferring.m_currentTransport=Vehicle(suffix,1);
  suffix.m_lineEditTime=transferring.m_transportPath.m_pathFindTime;
  NormalizeAtStop(transferring);
  Check(transferring.m_transportPath.m_path[2]==main.m_stops[3].m_segment,"normalization skipped necessary-transfer stage while releasing old vehicle");
  suffix.m_lineEditTime=0;
  // Different directed road must keep real transfer suffix.
  suffix.m_stops[3].m_path=new RoadPathSegment[]{new RoadPathSegment()};
  c=Citizen(state,main.m_stops[1].m_segment,peak.m_stops[2].m_segment,suffix.m_stops[3].m_segment);
  NormalizeAtStop(c);Check(c.m_transportPath.m_path[2]==suffix.m_stops[3].m_segment,"necessary suffix removed");
  c.m_timer=0;c.SetCurrentStop(main.m_stops[1]);
  // A real ETA advantage makes peak preferable; exact ETA ties are now
  // distributed by passenger identity and spare capacity in the timing suite.
  for(int i=2;i<peak.m_stops.Length;i++)peak.m_stops[i].m_timeOffset--;
  // Empty station builds once; subsequent actual arrivals retain order.
  CIM2StageTransit.Reset();CIM2StageTransit.Choose(c);
  var vp=Vehicle(peak,1);var vm=Vehicle(main,1);
  CIM2StageTransit.SetStoppedVehicle(peak.m_stops[1],vp);
  state.m_simulationTime=state.m_simulationTime.AddSeconds(1);
  CIM2StageTransit.SetStoppedVehicle(main.m_stops[1],vm);
  var savedWaiting=Citizen(state,main.m_stops[1].m_segment,peak.m_stops[2].m_segment,main.m_stops[3].m_segment);
  savedWaiting.m_timer=0;savedWaiting.SetCurrentStop(main.m_stops[1]);CIM2StageTransit.Choose(savedWaiting);
  Check(((TransportPathSegment)savedWaiting.m_transportPath.m_path[1]).m_line==((TransportPathSegment)savedWaiting.m_transportPath.m_path[0]).m_line,"saved waiting citizen kept false transfer");
  int total=main.m_stops[1].m_passengerCount+peak.m_stops[1].m_passengerCount;
  CIM2StageTransit.Choose(c);
  Check(c.m_currentStop==peak.m_stops[1],"did not board first eligible arrived vehicle");
  Check(c.m_transportPath.m_path[0]==peak.m_stops[1].m_segment&&c.m_transportPath.m_path[2]==suffix.m_stops[3].m_segment,"splice lost suffix");
  Check(total==main.m_stops[1].m_passengerCount+peak.m_stops[1].m_passengerCount,"passenger count changed");
  c.m_currentTransport=vp;long replacements=CIM2StageTransit.Replacements;
  for(int i=0;i<100000;i++)CIM2StageTransit.Choose(c);
  Check(c.m_currentStop==peak.m_stops[1]&&CIM2StageTransit.Replacements==replacements,"reserved vehicle reselected");
  c.m_currentTransport=null;vp.m_vehicle.m_passengerCount=40;CIM2StageTransit.Choose(c);
  Check(c.m_currentStop==main.m_stops[1],"full vehicle not rejected");
  // Disembarkation frees capacity without a new arrival event.
  vp.m_vehicle.m_passengerCount=0;CIM2StageTransit.Choose(c);
  Check(c.m_currentStop==peak.m_stops[1],"capacity change ignored");
  c.SetCurrentStop(main.m_stops[1]);CIM2StageTransit.Invalidate();CIM2StageTransit.Choose(c);
  Check(c.m_currentStop==peak.m_stops[1],"unrelated topology edit erased known arrival order");
  peak.m_lineEditTime=100;c.SetCurrentStop(main.m_stops[1]);CIM2StageTransit.Choose(c);
  Check(c.m_currentStop==main.m_stops[1],"edited line selected although commit would fail");peak.m_lineEditTime=0;
  // Reverse lane masks cannot be treated as equivalent.
  var reverse=Line(2,points,roads);reverse.m_stops[1].m_path=new RoadPathSegment[]{new RoadPathSegment()};
  Check(CIM2StageTransit.Match(c.m_transportPath.m_path,0,reverse,1)==0,"reverse/different road accepted");
  // Short line stops before goal and must not attract this passenger.
  var shortPoints=new IStopData[]{points[0],points[1],points[2]};
  var shortLine=Line(1,shortPoints,new RoadPathSegment[][]{roads[0],roads[1],roads[2]});
  Check(CIM2StageTransit.Match(c.m_transportPath.m_path,0,shortLine,1)==1,"short line proof wrong");
  // Activity table tracks current occupancy, not historical arrivals.
  for(int i=0;i<100000;i++){CIM2StageTransit.SetStoppedVehicle(main.m_stops[1],null);CIM2StageTransit.SetStoppedVehicle(main.m_stops[1],vm);}
  Check(CIM2StageTransit.ActiveStops==2&&CIM2StageTransit.ActiveStations==1,"unbounded arrival history");
  CIM2StageTransit.SetStoppedVehicle(main.m_stops[1],null);CIM2StageTransit.SetStoppedVehicle(peak.m_stops[1],null);
  long roadsBefore=CIM2StageTransit.RoadChecks;GC.Collect();long before=GC.GetTotalMemory(true);var timer=Stopwatch.StartNew();
  for(int i=0;i<100000;i++)CIM2StageTransit.Choose(c);
  timer.Stop();long after=GC.GetTotalMemory(true);
  Check(CIM2StageTransit.RoadChecks==roadsBefore,"empty station scanned road graph");
  Check(after-before<1024*1024,"empty station retained memory");
  Console.WriteLine("PASS x86 production runtime: corridor, suffix, arrival order, capacity change, reservation, counters, bounded activity");
  Console.WriteLine("empty_queries=100000 elapsed_ms="+timer.ElapsedMilliseconds+" live_bytes_delta="+(after-before));
  CIM2StageTransit.Reset();Check(CIM2StageTransit.ActiveStops==0&&CIM2StageTransit.ActiveStations==0,"world reset leaked entries");
  var capPoints=new IStopData[CIM2StageTransit.MaxActiveStops+3];
  var capRoads=new RoadPathSegment[capPoints.Length][];
  for(int i=0;i<capPoints.Length;i++){capPoints[i]=points[1];capRoads[i]=roads[1];}
  var cap=Line(99,capPoints,capRoads);cap.m_gameState=state;
  for(int i=1;i<cap.m_stops.Length;i++)cap.m_stops[i].m_stoppedVehicle=Vehicle(cap,i);
  state.m_transportManager.m_firstLine=cap;
  var atLimit=Citizen(state,cap.m_stops[1].m_segment);atLimit.m_timer=0;atLimit.SetCurrentStop(cap.m_stops[1]);
  long overflowBefore=CIM2StageTransit.Overflows;CIM2StageTransit.Choose(atLimit);
  Check(CIM2StageTransit.ActiveStops==CIM2StageTransit.MaxActiveStops&&CIM2StageTransit.Overflows>overflowBefore,"active stop hard limit not enforced");
  CIM2StageTransit.Reset();state.m_transportManager.m_firstLine=main;
  Check(CIM2StageTransit.ActiveStops==0&&CIM2StageTransit.ActiveStations==0,"limit reset retained world references");
  foreach(long invalid in new long[]{-1,Int64.MaxValue}){
   var malformed=Citizen(state,main.m_stops[1].m_segment,peak.m_stops[2].m_segment,main.m_stops[3].m_segment);
   malformed.m_transportPath.m_segmentCost[0]=invalid;
   var originalPath=malformed.m_transportPath.m_path;var originalCost=malformed.m_transportPath.m_segmentCost;
   long allocated=CIM2StageTransit.AllocatedNodes;
   for(int i=0;i<1000;i++)NormalizeAtStop(malformed);
   Check(originalPath==malformed.m_transportPath.m_path&&originalCost==malformed.m_transportPath.m_segmentCost&&allocated==CIM2StageTransit.AllocatedNodes,"invalid fare changed path or allocated replacement slots");
  }
  Console.WriteLine("PASS actual 32768-stop cap, world release, negative/overflow fare retries");
  var shortFare=Line(501,new IStopData[]{points[0],points[1],points[2],points[3]},
    new RoadPathSegment[][]{roads[0],roads[1],roads[2],roads[3]});shortFare.m_gameState=state;
  suffix.m_stops[4].m_path=new RoadPathSegment[]{new RoadPathSegment()};
  var fares=Citizen(state,shortFare.m_stops[1].m_segment,shortFare.m_stops[2].m_segment,main.m_stops[3].m_segment,suffix.m_stops[4].m_segment);
  fares.m_transportPath.m_segmentCost=new long[]{100,0,120,300};fares.m_timer=0;fares.SetCurrentStop(shortFare.m_stops[1]);
  main.m_stops[1].m_stoppedVehicle=vm;CIM2StageTransit.Choose(fares);
  var charged=NativeCharges(fares);
  Check(charged.Length==2&&charged[0]==220&&charged[1]==300,"native charging cursor skipped joined long-line suffix quote");
  Check(fares.m_transportPath.m_path[3]==suffix.m_stops[4].m_segment,"joined fare block swallowed genuine transfer");
  var paid=Citizen(state,suffix.m_stops[0].m_segment,shortFare.m_stops[1].m_segment,shortFare.m_stops[2].m_segment,main.m_stops[3].m_segment,suffix.m_stops[4].m_segment);
  paid.m_transportIndex=1;paid.m_transportPath.m_segmentCost=new long[]{999,100,0,120,300};paid.m_timer=0;paid.SetCurrentStop(shortFare.m_stops[1]);
  CIM2StageTransit.Choose(paid);charged=NativeCharges(paid);
  Check(charged.Length==2&&charged[0]==220&&charged[1]==300&&paid.m_transportPath.m_segmentCost[0]==999,"already paid prefix was charged again");
  CIM2StageTransit.Reset();main.m_stops[1].m_stoppedVehicle=peak.m_stops[1].m_stoppedVehicle=null;
  var gapped=Citizen(state,main.m_stops[1].m_segment,main.m_stops[3].m_segment);
  gapped.m_timer=0;gapped.SetCurrentStop(main.m_stops[1]);var gapPath=gapped.m_transportPath.m_path;
  CIM2StageTransit.Choose(gapped);CIM2StageTransit.SetStoppedVehicle(peak.m_stops[1],vp);
  state.m_simulationTime=state.m_simulationTime.AddSeconds(1);CIM2StageTransit.SetStoppedVehicle(main.m_stops[1],vm);
  CIM2StageTransit.Choose(gapped);
  Check(gapped.m_currentStop==main.m_stops[1]&&gapped.m_transportPath.m_path==gapPath,"gapped native continuous block was shortened and retargeted");
  main.m_stops[1].m_stoppedVehicle=peak.m_stops[1].m_stoppedVehicle=null;CIM2StageTransit.Reset();
  Console.WriteLine("PASS native actual charging-block semantics and conservative gapped paths");
  var partial=Line(601,new IStopData[]{points[0],points[1],points[2],points[3],points[4]},
    new RoadPathSegment[][]{roads[0],roads[1],roads[2],roads[3],roads[4]});partial.m_gameState=state;
  var later=Line(602,points,roads);later.m_gameState=state;partial.m_nextLine=later;
  state.m_transportManager.m_firstLine=partial;
  var boundary=Citizen(state,partial.m_stops[1].m_segment,partial.m_stops[2].m_segment,later.m_stops[3].m_segment,later.m_stops[4].m_segment);
  var boundaryPath=boundary.m_transportPath.m_path;
  NormalizeAtStop(boundary);
  Check(boundary.m_transportPath.m_path==boundaryPath,"canonical partial extension created a new mid-ride transfer");
  boundary.m_timer=0;boundary.SetCurrentStop(partial.m_stops[1]);partial.m_stops[1].m_stoppedVehicle=Vehicle(partial,1);

  Check(CIM2StageTransit.Choose(boundary)&&boundary.m_transportPath.m_path==boundaryPath,"canonical partial extension denied valid basic phase");

 }
}

