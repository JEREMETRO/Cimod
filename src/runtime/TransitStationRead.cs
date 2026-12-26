using System;
using System.Threading;
using A=PathManager.PathFindAction;
using S=PathManager.Segment;

public static partial class CIM2ArrivalMargin {
 sealed class StationReadUnavailable:Exception {
  public readonly int Status,Pair;
  public StationReadUnavailable(int status,int pair){Status=status;Pair=pair;}
 }
 static long earlyAccessWaits,stationPairWaits,stationPairRetries,partialRoutesDelivered;
 public static long[] GetPartialTransitWalkDiagnostics(){
  return new long[]{Interlocked.Read(ref earlyAccessWaits),Interlocked.Read(ref stationPairWaits),
   Interlocked.Read(ref stationPairRetries),Interlocked.Read(ref partialRoutesDelivered)};
 }

 static int PlanningStationStatus(TransitJob job,object handle,GameState state){
  return job!=null && job.PartialWalk?CIM2WalkTiming.StationReadStatus(handle,state):CIM2WalkTiming.InspectStatus(handle,state);
 }
 static int PlanningStationRow(A action,object handle,S node){
  var job=action.CIM2_TransitJob as TransitJob;
  return handle!=null && job!=null && job.PartialWalk && Object.ReferenceEquals(handle,job.WalkHandle)?CIM2WalkTiming.StationReadRow(handle,job.State,node):CIM2WalkTiming.Row(handle,node);
 }
 static uint PlanningStationEdge(A action,object handle,int row,int slot,bool reverse){
  var job=action.CIM2_TransitJob as TransitJob;
  if(handle==null || job==null || !job.PartialWalk || !Object.ReferenceEquals(handle,job.WalkHandle))
   return reverse?CIM2WalkTiming.From(handle,row,slot):CIM2WalkTiming.To(handle,row,slot);
  int pair;uint distance;
  int status=CIM2WalkTiming.TryReadStationDistance(handle,job.State,row,slot,reverse,out pair,out distance);
  return ReadKnownStationEdge(status,pair,distance);
 }
 static int PlanningDirectedDistance(A action,object handle,TransportPathSegment from,TransportPathSegment to,out long distance){
  var job=action.CIM2_TransitJob as TransitJob;
  if(job==null || !job.PartialWalk)return CIM2WalkTiming.TryGetDirectedTransferWalk(handle,from,to,out distance);
  int pair;uint doubled;
  int status=CIM2WalkTiming.TryReadStationTransfer(handle,job.State,from,to,out pair,out doubled);
  uint value=ReadKnownStationEdge(status,pair,doubled);
  distance=value==uint.MaxValue?0:value/2;return status;
 }
 static uint ReadKnownStationEdge(int status,int pair,uint distance){
  if(status==1)return distance;
  if(status==4)return uint.MaxValue;
  throw new StationReadUnavailable(status,pair);
 }
 static void WaitForActualStationPair(TransitJob job,StationReadUnavailable unavailable){
  if(unavailable.Status==3){job.Outcome="walk_rebuild_failed";Complete(job,false);return;}
  // A partial attempt never publishes or consumes a search alternative. The
  // continuation uses the original seed, exclusion chain, and departure tick.
  if(job.Searches>0)job.Searches--;
  DropTimedWork(job);job.TimedRetryOrigin=job.AttemptOrigin;job.Selected=true;
  job.ResumeAfterStationReach=true;
  job.TimedSlices=job.TimedSlicePops=0;
  job.Action.m_result=null;job.Action.m_length=0;
  if(unavailable.Status==0 && unavailable.Pair>=0){
   lock(JobGate){
    if(IsCancelled(job)){Complete(job,false);return;}
    if(ActiveTransitSaves!=0 && HoldForTransitSave(job,true))return;
    if(CIM2WalkTiming.HoldForStationPair(job.WalkHandle,job.State,job.Action,unavailable.Pair)){
     Interlocked.Increment(ref stationPairWaits);job.WaitingForWalk=true;return;
    }
   }
  }
  Interlocked.Increment(ref stationPairRetries);Requeue(job);
 }
}
