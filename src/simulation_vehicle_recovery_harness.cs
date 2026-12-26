// CLR tests of the actual recovery helper. Queue completion is an explicit native
// boundary double; native PFA geometry and real-game movement are tested separately.
using System;
using System.Threading;
public static class SimulationVehicleRecoveryHarness {
 static int checks;
 sealed class Stop:IStopData {public RoadData Road; public int Lane,Pos; public RoadData GetRoad(){return Road;}public int GetLaneIndex(RoadData r,bool end){return Lane;}public int GetLanePosition(RoadData r,bool end){return Pos;}}
 sealed class Fixture {
  public GameState Game; public VehicleData Head,Tail; public LineData Line; public RoadData Current,Exit,End; public RoadLaneDestination Old,Alternative; public RoadPathSegment[] Original,Result;
 }
 static void Check(bool value,string text){checks++;if(!value)throw new Exception(text);}
 static void Frame(GameState game){
#if BEFORE_FIX
  // Original SimulationStep has no recovery callback.
#else
  CIM2VehicleRecovery.Tick(game);
#endif
 }
 static void Next(GameState game){game.m_simulationFrame++;Frame(game);}
 static void Tick(GameState game){
  int calls=game.m_pathManager.Calls;
  Frame(game);
  if(game.m_pathManager.Calls==calls)return;
  game.m_pathManager.Complete();
  Next(game);
 }
 static RoadData Road(uint id,int length){RoadData r=new RoadData{m_objectID=id,m_length=length,m_type=new RoadType(),m_lanes=new RoadLane[8]};for(int i=0;i<8;i++)r.m_lanes[i]=new RoadLane{m_length=length,m_typeMask=RoadLane.Cars|RoadLane.Forward};r.m_roadSegmentA=new RoadPathSegment{m_road=r,m_minLane=0,m_maxLane=7,m_length=(uint)length};r.m_roadSegmentB=new RoadPathSegment{m_road=r,m_minLane=0,m_maxLane=7,m_length=(uint)length};return r;}
 static Fixture Make(){
  PathManager.OnQuery=null;VehicleData.ThrowDuringRelease=false;SessionData.m_multiPlayer=false;
  Fixture x=new Fixture();x.Game=new GameState{m_simulationFrame=1024,m_pathManager=new PathManager(),m_transportManager=new TransportManager()};
  x.Current=Road(102822,7556);x.Exit=Road(121953,80624);x.End=Road(122508,156827);
  x.Old=new RoadLaneDestination{m_road=x.End,m_lane=0,m_types=RoadLane.Cars};x.Alternative=new RoadLaneDestination{m_road=x.Exit,m_lane=3,m_types=RoadLane.Cars,m_next=x.Old};x.Current.m_lanes[5].m_destinations=x.Alternative;
  x.Original=new RoadPathSegment[]{Road(653130,70000).m_roadSegmentA,Road(653140,50000).m_roadSegmentA,Road(61650,50000).m_roadSegmentA,Road(61645,7951).m_roadSegmentA,x.Current.m_roadSegmentA,x.End.m_roadSegmentA};
  x.Result=new RoadPathSegment[]{x.Exit.m_roadSegmentA,Road(140922,80000).m_roadSegmentA,Road(140931,80000).m_roadSegmentA,Road(122135,80000).m_roadSegmentA,Road(142581,80000).m_roadSegmentA,Road(121967,80000).m_roadSegmentB,x.Exit.m_roadSegmentB,x.End.m_roadSegmentA};
  for(int i=0;i<x.Result.Length-1;i++)x.Result[i].m_connectedTo=new PathManager.Segment[]{x.Result[i+1]};
  x.Head=new VehicleData{m_gameState=x.Game,m_path=x.Original,m_totalLength=19647,m_stopTimer=118656,m_endLane=0,m_endPos=32238,m_passengerCount=3};
  x.Head.m_frameData1=x.Head.m_frameData2=new VehicleData.FrameData{m_segmentIndex=4,m_segmentPos=7159,m_laneIndex=5,m_targetLane=-1,m_nextLaneIndex=0,m_prevLaneIndex=1};
  x.Tail=new VehicleData{m_gameState=x.Game,m_path=x.Original,m_leader=x.Head,m_totalLength=9412};x.Head.m_trailer=x.Tail;x.Tail.m_frameData1=x.Tail.m_frameData2=new VehicleData.FrameData{m_segmentIndex=3,m_segmentPos=54553,m_laneIndex=1,m_targetLane=-1,m_nextLaneIndex=5};
  LineData.Vehicle run=new LineData.Vehicle{m_vehicle=x.Head,m_nextStopIndex=14};x.Head.m_lineVehicle=run;
  x.Line=new LineData{m_objectID=838068,m_type=new VehicleTypeObject(),m_vehicles=new LineData.Vehicle[]{run},m_stops=new LineData.Stop[15]};x.Line.m_stops[14]=new LineData.Stop{m_stop=new Stop{Road=x.End,Lane=0,Pos=22415}};run.m_line=x.Line;x.Game.m_transportManager.m_firstLine=x.Line;PathManager.NextResult=x.Result;return x;
 }
 static void NativeMissingRecovery(){Fixture x=Make();Tick(x.Game);Check(x.Game.m_pathManager.Calls==1,"Expected one ordinary road query at checkpoint; unpatched native leaves343 stalled");Check(x.Head.m_path.Length==13,"Expected a verified detour suffix");}
 static void Preserve(){Fixture x=Make();Tick(x.Game);Check(x.Head.m_path.Length==13,"adoption");for(int i=0;i<5;i++)Check(Object.ReferenceEquals(x.Head.m_path[i],x.Original[i]),"occupied prefix");Check(Object.ReferenceEquals(x.Head.m_path,x.Tail.m_path),"all-body path");Check(x.Head.m_frameData1.m_nextLaneIndex==3&&x.Head.m_frameData2.m_nextLaneIndex==3,"both head frames");Check(x.Tail.m_frameData2.m_nextLaneIndex==5&&x.Tail.m_frameData2.m_segmentPos==54553,"trailer prefix coordinates");Check(x.Head.m_frameData2.m_segmentPos==7159&&x.Head.m_endPos==32238&&x.Head.m_endLane==0,"position and endpoint");Check(x.Head.m_passengerCount==3&&x.Head.m_lineVehicle.m_nextStopIndex==14,"passengers and stop");Check(x.Head.m_stopTimer==0,"serialized recovery interval");Check(x.Game.m_pathManager.LastLayer==0&&x.Game.m_pathManager.Last.m_randomSeed==0,"ordinary deterministic query");}
 static void NoOpCases(){Fixture x=Make();x.Game.m_simulationFrame=1025;Tick(x.Game);Check(x.Game.m_pathManager.Calls==0,"fixed checkpoint");x=Make();x.Head.m_stopTimer=7999;Tick(x.Game);Check(x.Game.m_pathManager.Calls==0,"long stop threshold");x=Make();x.Head.m_errorState=VehicleData.ErrorState.Stopped;Tick(x.Game);Check(x.Game.m_pathManager.Calls==0,"confirmed stop");x=Make();x.Head.m_lineVehicle.m_waitingForPath=0;Tick(x.Game);Check(x.Game.m_pathManager.Calls==0,"pending ordinary path");x=Make();x.Current.m_length=30000;Tick(x.Game);Check(x.Game.m_pathManager.Calls==0,"long current road");x=Make();x.Line.m_type.m_trackVehicle=true;Tick(x.Game);Check(x.Game.m_pathManager.Calls==0,"track vehicle");}
 static void TargetLane(){Fixture x=Make();VehicleData.FrameData f=x.Head.m_frameData2;f.m_laneIndex=7;f.m_targetLane=5;f.m_laneChange=2048;x.Head.m_frameData1=x.Head.m_frameData2=f;Tick(x.Game);Check(x.Head.m_path.Length==13,"effective target lane");Check(x.Head.m_frameData2.m_targetLane==5&&x.Head.m_frameData2.m_laneChange==2048&&x.Head.m_frameData2.m_laneIndex==7,"lane movement preserved");x=Make();x.Line.m_stops[2]=new LineData.Stop{m_stop=x.Line.m_stops[14].m_stop,m_stoppedVehicle=x.Head.m_lineVehicle};Tick(x.Game);Check(x.Game.m_pathManager.Calls==0,"NoError but registered at a stop must not recover");}
 static void RejectResults(){Fixture x=Make();PathManager.NextResult=null;Tick(x.Game);Check(Object.ReferenceEquals(x.Head.m_path,x.Original)&&x.Head.m_stopTimer==118656,"no route no mutation");x=Make();x.Result[2].m_connectedTo=null;Tick(x.Game);Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"disconnected result");x=Make();x.Result[2].m_length=3000000;Tick(x.Game);Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"oversize route");x=Make();x.Result[x.Result.Length-1]=Road(122508,156827).m_roadSegmentA;Tick(x.Game);Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"same-ID different endpoint reference");}
 static void Rollback(){Fixture x=Make();x.Old.m_reserved=x.Head;x.Current.m_crossWalkState2=-3;x.End.m_crossWalkState1=-5;VehicleData.ThrowDuringRelease=true;Tick(x.Game);Check(Object.ReferenceEquals(x.Head.m_path,x.Original)&&Object.ReferenceEquals(x.Tail.m_path,x.Original),"rollback paths");Check(x.Head.m_frameData1.m_nextLaneIndex==0&&x.Head.m_frameData2.m_nextLaneIndex==0,"rollback frames");Check(Object.ReferenceEquals(x.Old.m_reserved,x.Head)&&x.Current.m_crossWalkState2==-3&&x.End.m_crossWalkState1==-5,"rollback native side effects");Check(x.Head.m_stopTimer==118656,"rollback timer");VehicleData.ThrowDuringRelease=false;}
 static void Cycles(){Fixture x=Make();x.Tail.m_trailer=x.Head;Tick(x.Game);Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"bounded invalid body chain");x=Make();x.Line.m_nextLine=x.Line;Tick(x.Game);Check(x.Game.m_pathManager.Calls==0,"bounded invalid line chain");}
 static void Rotation(){Fixture x=Make();VehicleData second=new VehicleData{m_gameState=x.Game,m_path=x.Original,m_totalLength=19647,m_stopTimer=9000,m_endPos=32238};second.m_frameData1=second.m_frameData2=x.Head.m_frameData2;LineData.Vehicle run=new LineData.Vehicle{m_line=x.Line,m_vehicle=second,m_nextStopIndex=14};second.m_lineVehicle=run;x.Line.m_vehicles=new LineData.Vehicle[]{x.Head.m_lineVehicle,run};x.Game.m_simulationFrame=2048;PathManager.NextResult=null;Tick(x.Game);Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"first unreachable unchanged");x.Game.m_simulationFrame=3072;PathManager.NextResult=x.Result;Tick(x.Game);Check(second.m_path.Length==13&&x.Head.m_path.Length==6,"epoch rotation reaches second");}
 static void ReverseLines(){Fixture x=Make(),y=Make();x.Line.m_objectID=200;y.Line.m_objectID=100;y.Exit.m_objectID=121954;y.Head.m_gameState=x.Game;y.Tail.m_gameState=x.Game;x.Line.m_nextLine=y.Line;x.Game.m_transportManager.m_firstLine=x.Line;PathManager.NextResult=null;Tick(x.Game);Check(Object.ReferenceEquals(x.Game.m_pathManager.Last.m_startSegments[0].m_segment,x.Exit.m_roadSegmentA),"stable line-ID order must choose line200 at epoch1");x.Line.m_nextLine=null;y.Line.m_nextLine=x.Line;x.Game.m_transportManager.m_firstLine=y.Line;x.Game.m_simulationFrame=3072;Tick(x.Game);Check(Object.ReferenceEquals(x.Game.m_pathManager.Last.m_startSegments[0].m_segment,x.Exit.m_roadSegmentA),"reversed line chain must choose the same vehicle");}
 static void CandidateRotation(){Fixture x=Make();VehicleData other=new VehicleData{m_gameState=x.Game,m_path=x.Original,m_totalLength=19647,m_stopTimer=9000,m_endPos=32238};other.m_frameData1=other.m_frameData2=x.Head.m_frameData2;LineData.Vehicle run=new LineData.Vehicle{m_line=x.Line,m_vehicle=other,m_nextStopIndex=14};other.m_lineVehicle=run;x.Line.m_vehicles=new LineData.Vehicle[]{x.Head.m_lineVehicle,run};RoadData extra=Road(250000,80000);x.Current.m_lanes[5].m_destinations=new RoadLaneDestination{m_road=extra,m_lane=3,m_types=RoadLane.Cars,m_next=x.Alternative};PathManager.NextResult=null;x.Game.m_simulationFrame=2048;Tick(x.Game);Check(Object.ReferenceEquals(x.Game.m_pathManager.Last.m_startSegments[0].m_segment,extra.m_roadSegmentA),"two vehicles/two candidates must not lock each vehicle to one candidate");x.Game.m_simulationFrame=4096;Tick(x.Game);Check(Object.ReferenceEquals(x.Game.m_pathManager.Last.m_startSegments[0].m_segment,x.Exit.m_roadSegmentA),"same vehicle rotates to its other candidate");}
 static void DeferredAndMovement(){
  Fixture x=Make();
  long resumed=CIM2VehicleRecovery.Resumed;
  Frame(x.Game);
  Check(x.Game.m_pathManager.Calls==1&&Object.ReferenceEquals(x.Head.m_path,x.Original),"native query enqueue returns without waiting or writing");
  Next(x.Game);
  Check(Object.ReferenceEquals(x.Head.m_path,x.Original)&&x.Game.m_pathManager.Calls==1,"unready query is polled without writing or reissuing");
  x.Game.m_pathManager.Complete();
  Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"worker completion cannot mutate the vehicle");
  Next(x.Game);
  Check(x.Head.m_path.Length==13&&CIM2VehicleRecovery.Resumed==resumed,"owner applies only after completion and records adoption separately");
  var f=x.Head.m_frameData2;
  f.m_speed=2;
  x.Head.m_frameData2=f;
  Next(x.Game);
  Check(CIM2VehicleRecovery.Resumed==resumed+1,"movement detection after owner adoption");
 }
 static void Expiry(){
  Fixture x=Make();
  long expired=CIM2VehicleRecovery.Expired;
  Frame(x.Game);
  for(int i=0;i<128;i++)Next(x.Game);
  Check(CIM2VehicleRecovery.Expired==expired+1,"finite query polling window");
  var first=x.Game.m_pathManager.Last;
  x.Game.m_simulationFrame=2048;
  Frame(x.Game);
  Check(x.Game.m_pathManager.Calls==1,"no second in-flight query even after the first expires");
  x.Game.m_pathManager.Complete();
  Check(!first.m_ready&&Object.ReferenceEquals(x.Head.m_path,x.Original),"retired queue item skips native compute when finally drained");
  x.Game.m_simulationFrame=3072;
  Frame(x.Game);
  Check(x.Game.m_pathManager.Calls==2,"later checkpoint can submit after a retired ticket drains");
  first.Execute(x.Game.m_pathManager.m_layers[0]);
  x.Game.m_simulationFrame=4096;
  Frame(x.Game);
  Check(x.Game.m_pathManager.Calls==2,"old ticket callback cannot release a newer ticket");
  x.Game.m_pathManager.Complete();
 }
 static void ChangedDuringQuery(){
  Fixture x=Make();
  Frame(x.Game);x.Game.m_pathManager.Complete();
  x.Head.m_lineVehicle.m_departure++;
  Next(x.Game);
  Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"changed departure invalidates ready detour");
  x=Make();
  Frame(x.Game);x.Game.m_pathManager.Complete();
  var f=x.Head.m_frameData2;
  f.m_segmentPos++;
  x.Head.m_frameData2=f;
  Next(x.Game);
  Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"moved vehicle invalidates ready detour");
  x=Make();
  Frame(x.Game);x.Game.m_pathManager.Complete();
  x.Alternative.m_reserved=new VehicleData();
  Next(x.Game);
  Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"new alternate reservation invalidates ready detour");
  x=Make();
  Frame(x.Game);x.Game.m_pathManager.Complete();
  x.Line.m_vehicles[0]=new LineData.Vehicle{m_line=x.Line,m_vehicle=x.Head,m_nextStopIndex=14};
  Next(x.Game);
  Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"different run in the same vehicle slot invalidates ready detour");
  x=Make();
  Frame(x.Game);x.Game.m_pathManager.Complete();
  x.Head.m_trailer=null;
  Next(x.Game);
  Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"changed trailer composition invalidates ready detour");
 }
 static void Lifecycle(){
  Fixture x=Make();
  Frame(x.Game);x.Game.m_pathManager.Complete();
  CIM2VehicleRecovery.Invalidate();
  Next(x.Game);
  Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"save/load epoch rejects completed but unapplied result");
  x=Make();
  Frame(x.Game);x.Game.m_pathManager.Complete();
  CIM2VehicleRecovery.RoadEdit(0,new PathManager.RemoveSegmentAction());
  Next(x.Game);
  Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"layer-zero road edit expires ready result");
  x=Make();
  Frame(x.Game);x.Game.m_pathManager.Complete();
  CIM2VehicleRecovery.RoadEdit(2,new PathManager.RemoveSegmentAction());
  Next(x.Game);
  Check(x.Head.m_path.Length==13,"unrelated layer change does not retire driving queries");
  x=Make();
  Frame(x.Game);
  x.Game.m_pathManager.m_layers[0].m_destroyed=true;
  Fixture replacement=Make();
  Frame(replacement.Game);
  Check(replacement.Game.m_pathManager.Calls==1,"stopped old world releases an abandoned queued query");
  x.Game.m_pathManager.Complete();
  Check(Object.ReferenceEquals(x.Head.m_path,x.Original),"old world cannot alter its old vehicle or release the new ticket");
  replacement.Game.m_pathManager.Complete();
  Next(replacement.Game);
  Check(replacement.Head.m_path.Length==13,"new world owns its own detour");
  x=Make();
  SessionData.m_multiPlayer=true;
  Frame(x.Game);
  Check(x.Game.m_pathManager.Calls==0,"lockstep session keeps native vehicle behavior");
  SessionData.m_multiPlayer=false;
 }
 static void CollectedInSlices(){
  Fixture x=Make();
  var run=x.Line.m_vehicles[0];
  x.Line.m_vehicles=new LineData.Vehicle[240];
  x.Line.m_vehicles[239]=run;
  Frame(x.Game);
  Check(x.Game.m_pathManager.Calls==0,"large fleet scan yields at the checkpoint");
  for(int i=0;i<4&&x.Game.m_pathManager.Calls==0;i++)Next(x.Game);
  Check(x.Game.m_pathManager.Calls==1,"deferred fleet slot eventually issues one query");
  x.Game.m_pathManager.Complete();
  Next(x.Game);
  Check(x.Head.m_path.Length==13,"deferred fleet candidate is adopted");
 }
 static void Contention(){
  Fixture x=Make();
  object queue=x.Game.m_pathManager.m_layers[0].m_queueLock;
  using(var held=new ManualResetEvent(false))
  using(var release=new ManualResetEvent(false)){
   var owner=new Thread(delegate(){lock(queue){held.Set();release.WaitOne(2000,false);}});
   owner.Start();
   Check(held.WaitOne(2000,false),"queue worker owns monitor");
   try{
    Frame(x.Game);
    Check(x.Game.m_pathManager.Calls==0,"busy queue monitor does not block or enqueue");
   }finally{release.Set();owner.Join();}
  }
  Next(x.Game);
  Check(x.Game.m_pathManager.Calls==1,"still-current selection retries enqueue when the native lock is available");
  x.Game.m_pathManager.Complete();
  Next(x.Game);
  Check(x.Head.m_path.Length==13,"queue contention preserves the exact native detour");
 }
 public static int Main(string[] args){try{
  if(args.Length>0&&args[0]=="reverse-lines"){ReverseLines();Console.WriteLine("PASS reverse-line CLR checks="+checks);return 0;}
  if(args.Length>0&&args[0]=="candidate-rotation"){CandidateRotation();Console.WriteLine("PASS candidate rotation CLR checks="+checks);return 0;}
  NativeMissingRecovery();
#if !BEFORE_FIX
  Preserve();NoOpCases();TargetLane();RejectResults();Rollback();Cycles();Rotation();ReverseLines();CandidateRotation();
  DeferredAndMovement();Expiry();ChangedDuringQuery();Lifecycle();CollectedInSlices();Contention();
#endif
  Console.WriteLine("PASS recovery CLR checks="+checks);return 0;
 }catch(Exception e){Console.WriteLine("FAIL "+e.Message);return 1;}}
}
