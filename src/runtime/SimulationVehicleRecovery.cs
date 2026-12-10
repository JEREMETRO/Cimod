using System;

// Runs only at the original simulation-owner boundary. No wall clock, local-ready
// scheduling, retained game references, or nonserialized decision state is used.
public static class CIM2VehicleRecovery {
 public const int Version=1;
 public static long Ticks,Queries,Applied,Rejected; // Diagnostics never feed decisions.
 const uint Checkpoint=1024;
 const int MinimumStop=8000,MaxLines=4096,MaxFleet=8192,MaxStops=4096,MaxBodies=32,MaxCandidates=256,MaxSegments=256;
 const ulong MaxRouteLength=2048000;

 static bool Same(object a,object b){return Object.ReferenceEquals(a,b);}
 static bool Missing(object a){return Object.ReferenceEquals(a,null);}
 static bool Road(RoadData road){return !Missing(road)&&!Missing(road.m_type)&&road.m_type.m_type==RoadType.Type.Road&&road.m_length>0;}
 static bool Lane(RoadData road,int lane){return !Missing(road)&&road.m_lanes!=null&&lane>=0&&lane<road.m_lanes.Length&&!Missing(road.m_lanes[lane]);}
 static int Effective(VehicleData.FrameData f){return f.m_targetLane<0?f.m_laneIndex:f.m_targetLane;}
 static RoadLaneDestination Connection(RoadData road,VehicleData.FrameData f,RoadData next,int nextLane){
  int lane=Effective(f);if(!Lane(road,lane))return null;
  RoadLaneDestination d=road.m_lanes[lane].m_destinations;
  for(int n=0;!Missing(d)&&n<MaxCandidates;n++,d=d.m_next)
   if(Same(d.m_road,next)&&d.m_lane==nextLane&&(d.m_types&RoadLane.Cars)!=0)return d;
  return null;
 }
 static bool Basic(GameState state,LineData line,LineData.Vehicle run){
  if(Missing(run)||Missing(run.m_vehicle)||run.m_waitingForPath!=-1)return false;
  VehicleData v=run.m_vehicle;
  if(!Missing(v.m_leader)||!Same(v.m_gameState,state)||v.m_errorState!=VehicleData.ErrorState.NoError||v.m_stopTimer<MinimumStop||v.m_totalLength<=0)return false;
  if(Missing(line.m_type)||line.m_type.m_trackVehicle||line.m_type.m_trolleyVehicle||line.m_type.m_waterVehicle||line.m_type.m_stopMonorailSide)return false;
  if(line.m_stops==null||line.m_stops.Length>MaxStops||run.m_nextStopIndex<0||run.m_nextStopIndex>=line.m_stops.Length||Missing(line.m_stops[run.m_nextStopIndex])||Missing(line.m_stops[run.m_nextStopIndex].m_stop))return false;
  for(int i=0;i<line.m_stops.Length;i++)if(!Missing(line.m_stops[i])&&Same(line.m_stops[i].m_stoppedVehicle,run))return false;
  RoadPathSegment[] path=v.m_path;VehicleData.FrameData f=v.m_frameData2,a=v.m_frameData1;
  if(path==null||path.Length<2||f.m_segmentIndex<0||f.m_segmentIndex>=path.Length-1||Missing(path[f.m_segmentIndex])||Missing(path[f.m_segmentIndex+1]))return false;
  RoadData road=path[f.m_segmentIndex].m_road;
  if(!Road(road)||road.m_length>=v.m_totalLength||a.m_segmentIndex!=f.m_segmentIndex||a.m_speed!=0||f.m_speed!=0)return false;
  if(!Lane(road,a.m_laneIndex)||!Lane(road,f.m_laneIndex)||!Lane(road,Effective(a))||!Lane(road,Effective(f)))return false;
  return a.m_segmentPos>=0&&f.m_segmentPos>=0&&a.m_segmentPos<=road.m_lanes[a.m_laneIndex].m_length&&f.m_segmentPos<=road.m_lanes[f.m_laneIndex].m_length;
 }
 struct Pick {public LineData Line;public LineData.Vehicle Run;}
 static bool Count(GameState state,out int count){
  count=0;LineData line=state.m_transportManager.m_firstLine;int n=0;
  for(;!Missing(line)&&n<MaxLines;n++,line=line.m_nextLine){
   if(line.m_vehicles==null)continue;if(line.m_vehicles.Length>MaxFleet)return false;
   for(int i=0;i<line.m_vehicles.Length;i++)if(Basic(state,line,line.m_vehicles[i]))count++;
  }
  return Missing(line);
 }
 static bool Select(GameState state,int count,uint epoch,out Pick selected){
  selected=new Pick();Pick[] picks=new Pick[count];ulong[] keys=new ulong[count];int used=0,n=0;
  LineData line=state.m_transportManager.m_firstLine;
  for(;!Missing(line)&&n<MaxLines;n++,line=line.m_nextLine){
   if(line.m_vehicles==null)continue;if(line.m_vehicles.Length>MaxFleet)return false;
   for(int i=0;i<line.m_vehicles.Length;i++)if(Basic(state,line,line.m_vehicles[i])){
    if(used>=count)return false;picks[used]=new Pick{Line=line,Run=line.m_vehicles[i]};keys[used]=((ulong)line.m_objectID<<32)|(uint)i;used++;
   }
  }
  if(!Missing(line)||used!=count)return false;
  Array.Sort((Array)keys,(Array)picks);
  for(int i=1;i<keys.Length;i++)if(keys[i-1]==keys[i])return false;
  selected=picks[(int)(epoch%(uint)count)];return true;
 }
 static bool Candidate(RoadLaneDestination d,RoadData current,RoadData originalNext,int originalLane){
  return !Missing(d)&&Road(d.m_road)&&!Same(d.m_road,current)&&!(Same(d.m_road,originalNext)&&d.m_lane==originalLane)&&Lane(d.m_road,d.m_lane)&&(d.m_types&RoadLane.Cars)!=0;
 }
 static int Compare(RoadLaneDestination a,RoadLaneDestination b){
  if(a.m_road.m_objectID<b.m_road.m_objectID)return -1;if(a.m_road.m_objectID>b.m_road.m_objectID)return 1;
  return a.m_lane<b.m_lane?-1:(a.m_lane>b.m_lane?1:0);
 }
 static RoadLaneDestination Choose(VehicleData v,RoadData road,uint epoch){
  VehicleData.FrameData f=v.m_frameData2;RoadData oldNext=v.m_path[f.m_segmentIndex+1].m_road;
  RoadLaneDestination d=road.m_lanes[Effective(f)].m_destinations;int count=0,n=0;
  for(;!Missing(d)&&n<MaxCandidates;n++,d=d.m_next)if(Candidate(d,road,oldNext,f.m_nextLaneIndex))count++;
  if(!Missing(d)||count==0)return null;
  RoadLaneDestination[] choices=new RoadLaneDestination[count];d=road.m_lanes[Effective(f)].m_destinations;n=0;
  for(;!Missing(d);d=d.m_next)if(Candidate(d,road,oldNext,f.m_nextLaneIndex))choices[n++]=d;
  for(int i=1;i<choices.Length;i++){RoadLaneDestination value=choices[i];int j=i;while(j>0&&Compare(choices[j-1],value)>0){choices[j]=choices[j-1];j--;}choices[j]=value;}
  return choices[(int)(epoch%(uint)choices.Length)];
 }
 static RoadPathSegment Segment(RoadData road,int lane){return (road.m_lanes[lane].m_typeMask&RoadLane.Forward)!=0?road.m_roadSegmentA:road.m_roadSegmentB;}
 static bool Adjacent(PathManager.Segment from,PathManager.Segment to){if(from.m_connectedTo==null)return false;for(int i=0;i<from.m_connectedTo.Length;i++)if(Same(from.m_connectedTo[i],to))return true;return false;}
 static bool FrameFits(VehicleData.FrameData f,RoadPathSegment[] old,int headIndex,RoadData current,RoadLaneDestination chosen){
  if(f.m_segmentIndex<0||f.m_segmentIndex>headIndex||f.m_speed!=0)return false;
  if(f.m_segmentIndex!=headIndex)return true;
  return Lane(current,f.m_laneIndex)&&f.m_segmentPos>=0&&f.m_segmentPos<=current.m_lanes[f.m_laneIndex].m_length&&!Missing(Connection(current,f,chosen.m_road,chosen.m_lane));
 }
 static bool Recover(GameState state,LineData line,LineData.Vehicle run,uint epoch){
  VehicleData head=run.m_vehicle;RoadPathSegment[] old=head.m_path;int at=head.m_frameData2.m_segmentIndex;RoadData current=old[at].m_road;
  RoadLaneDestination chosen=Choose(head,current,epoch);if(Missing(chosen))return false;
  RoadPathSegment start=Segment(chosen.m_road,chosen.m_lane);IStopData stop=line.m_stops[run.m_nextStopIndex].m_stop;
  RoadData endRoad=stop.GetRoad();if(!Road(endRoad))return false;int endLane=stop.GetLaneIndex(endRoad,true),endOffset=stop.GetLanePosition(endRoad,true);
  if(!Lane(endRoad,endLane)||endOffset<0||endOffset>endRoad.m_lanes[endLane].m_length)return false;
  RoadPathSegment end=Segment(endRoad,endLane);
  if(Missing(start)||Missing(end)||!Same(old[old.Length-1],end)||head.m_endLane!=endLane)return false;
  // All potentially occupied body prefixes are checked before even issuing work.
  int bodies=0;VehicleData body=head;
  for(;!Missing(body)&&bodies<MaxBodies;body=body.m_trailer,bodies++)if(!Same(body.m_path,old)||!FrameFits(body.m_frameData1,old,at,current,chosen)||!FrameFits(body.m_frameData2,old,at,current,chosen))return false;
  if(!Missing(body)||bodies==0)return false;
  PathManager.PathFindAction query=new PathManager.PathFindAction(0,102400,10,10,start,0,end,endOffset,0);
  Queries++;state.m_pathManager.AddAction(0,query);query.WaitUntilReady();
  PathManager.Segment[] result=query.m_result;
  if(result==null||result.Length==0||result.Length>MaxSegments||!Same(result[0],start)||!Same(result[result.Length-1],end))return false;
  ulong length=0;
  for(int i=0;i<result.Length;i++){
   RoadPathSegment s=result[i] as RoadPathSegment;if(Missing(s)||!Road(s.m_road)||s.m_length==0)return false;
   length+=(ulong)s.m_length;if(length>MaxRouteLength)return false;
   if(i+1<result.Length&&!Adjacent(s,result[i+1]))return false;
  }
  if(!Basic(state,line,run)||!Same(head.m_path,old))return false;
  RoadPathSegment[] replacement=new RoadPathSegment[at+1+result.Length];Array.Copy(old,0,replacement,0,at+1);
  for(int i=0;i<result.Length;i++)replacement[at+1+i]=(RoadPathSegment)result[i];
  VehicleData[] vehicles=new VehicleData[bodies];VehicleData.FrameData[] before1=new VehicleData.FrameData[bodies],before2=new VehicleData.FrameData[bodies],after1=new VehicleData.FrameData[bodies],after2=new VehicleData.FrameData[bodies];
  body=head;
  for(int i=0;i<bodies;i++,body=body.m_trailer){
   if(Missing(body)||!Same(body.m_path,old)||!FrameFits(body.m_frameData1,old,at,current,chosen)||!FrameFits(body.m_frameData2,old,at,current,chosen))return false;
   vehicles[i]=body;before1[i]=after1[i]=body.m_frameData1;before2[i]=after2[i]=body.m_frameData2;
   if(after1[i].m_segmentIndex==at)after1[i].m_nextLaneIndex=chosen.m_lane;
   if(after2[i].m_segmentIndex==at)after2[i].m_nextLaneIndex=chosen.m_lane;
  }
  if(!Missing(body))return false;
  RoadLaneDestination previous=Connection(current,head.m_frameData2,old[at+1].m_road,head.m_frameData2.m_nextLaneIndex);
  if(Missing(previous))return false;
  VehicleData reservation=previous.m_reserved;RoadData previousEnd=previous.m_road;
  int walk1=current.m_crossWalkState1,walk2=current.m_crossWalkState2,other1=previousEnd.m_crossWalkState1,other2=previousEnd.m_crossWalkState2,oldTimer=head.m_stopTimer;
  try{
   head.RemoveReserved(current,current.m_lanes[head.m_frameData2.m_laneIndex],previous);
   for(int i=0;i<bodies;i++){vehicles[i].m_path=replacement;vehicles[i].m_frameData1=after1[i];vehicles[i].m_frameData2=after2[i];}
   head.m_stopTimer=0;
  }catch{
   for(int i=0;i<bodies;i++){vehicles[i].m_path=old;vehicles[i].m_frameData1=before1[i];vehicles[i].m_frameData2=before2[i];}
   previous.m_reserved=reservation;current.m_crossWalkState1=walk1;current.m_crossWalkState2=walk2;previousEnd.m_crossWalkState1=other1;previousEnd.m_crossWalkState2=other2;head.m_stopTimer=oldTimer;throw;
  }
  return true;
 }
 public static void Tick(GameState state){
  Ticks++;
  if(Missing(state)||Missing(state.m_transportManager)||Missing(state.m_pathManager)||(state.m_simulationFrame%Checkpoint)!=0)return;
  try{
   int count;
   if(!Count(state,out count)){Rejected++;return;}if(count==0)return;
   uint epoch=state.m_simulationFrame/Checkpoint;
   Pick selected;
   if(!Select(state,count,epoch,out selected)||Missing(selected.Run)){Rejected++;return;}
   // Rotate an individual's candidate after a whole vehicle-selection round;
   // epoch%candidateCount alone can permanently alias with epoch%vehicleCount.
   if(Recover(state,selected.Line,selected.Run,epoch/(uint)count))Applied++;else Rejected++;
  }catch{Rejected++;}
 }
}
