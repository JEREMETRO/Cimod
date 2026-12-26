using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

public static partial class CIM2WalkTiming {
 const int RoadRuntimeKind=1, PlanRuntimeKind=2, TimedRuntimeKind=3;
 static readonly int runtimeProcessorCount=Environment.ProcessorCount;
 // Reserve at least half of the logical processors for the game and OS.
 // The loading pool has its own lifetime and is not subject to this ceiling.
 static int RuntimeBudgetFor(int processors){return Math.Max(0,processors/2);}
 static int TimedLimitFor(int budget){return Math.Min(4,budget/2);}
 static readonly int runtimeWorkerBudget=RuntimeBudgetFor(runtimeProcessorCount);
 static readonly int[] runtimeActiveByKind=new int[4],runtimePeakByKind=new int[4];
 const int RuntimePlanSlot=1<<16;
 static int runtimeReservations,runtimeWorkerPeak,runtimeActive,runtimeActivePeak,runtimePlanPending;
 static long runtimeAdmissionsRejected,runtimePlanStale,runtimePlanFailed,runtimeUnlistedExecutions;

 sealed class RuntimeWorkerStats {
  public readonly int Kind,ThreadId;
  public long Start,Completed,BusyTicks;
  public RuntimeWorkerStats(int kind,int threadId){Kind=kind;ThreadId=threadId;}
 }
 static readonly object runtimeStatsGate=new object();
 static readonly List<RuntimeWorkerStats> runtimeStats=new List<RuntimeWorkerStats>();
 [ThreadStatic] static RuntimeWorkerStats runtimeThreadStats;

 static void UpdateRuntimePeak(ref int peak,int value){
  int old=Interlocked.CompareExchange(ref peak,0,0);
  while(value>old){
   int seen=Interlocked.CompareExchange(ref peak,value,old);
   if(seen==old)return;
   old=seen;
  }
 }
 static int RuntimeWorkerCount(int state){return (state&(RuntimePlanSlot-1))+(state>>16);}
 static int ReserveRuntimeWorkers(int requested,int ceiling,bool plan){
  if(requested<=0 || ceiling<=0)return 0;
  int old=Interlocked.CompareExchange(ref runtimeReservations,0,0);
  while(true){
   int nonPlan=old&(RuntimePlanSlot-1);
   int spare=Math.Min(runtimeWorkerBudget-RuntimeWorkerCount(old),ceiling-nonPlan);
   if(spare<=0 || plan && old>=RuntimePlanSlot)break;
   int count=Math.Min(requested,spare),updated=old+(plan?RuntimePlanSlot:count);
   int seen=Interlocked.CompareExchange(ref runtimeReservations,updated,old);
   if(seen==old){UpdateRuntimePeak(ref runtimeWorkerPeak,RuntimeWorkerCount(updated));return count;}
   old=seen;
  }
  Interlocked.Increment(ref runtimeAdmissionsRejected);return 0;
 }
 // Keep a slot for the pure-data work that makes a graph safe to consume.
 // With a single slot either domain can take it; the timed pool uses none.
 static int NonPlanRuntimeCeiling(){return runtimeWorkerBudget>1?runtimeWorkerBudget-1:runtimeWorkerBudget;}
 internal static int TryReserveWalkRuntimeWorkers(int requested){
  return ReserveRuntimeWorkers(Math.Min(4,requested),NonPlanRuntimeCeiling(),false);
 }
 public static int ReserveTimedRuntimeWorkers(int requested){
  int maximum=TimedLimitFor(runtimeWorkerBudget);
  return ReserveRuntimeWorkers(Math.Min(requested,maximum),NonPlanRuntimeCeiling(),false);
 }
 internal static void ReleaseWalkRuntimeWorkers(int held){
  if(held>0)Interlocked.Add(ref runtimeReservations,-held);
 }
 public static void ReleaseTimedRuntimeWorkers(int held){ReleaseWalkRuntimeWorkers(held);}
 public static void EnterTimedRuntimeWork(){EnterRuntimeWork(TimedRuntimeKind);}
 public static void ExitTimedRuntimeWork(){ExitRuntimeWork(TimedRuntimeKind);}

 internal static void EnterRuntimeWork(int kind){
  UpdateRuntimePeak(ref runtimeActivePeak,Interlocked.Increment(ref runtimeActive));
  UpdateRuntimePeak(ref runtimePeakByKind[kind],Interlocked.Increment(ref runtimeActiveByKind[kind]));
  int id=Thread.CurrentThread.ManagedThreadId;
  var row=runtimeThreadStats;
  if(row==null || row.Kind!=kind || row.ThreadId!=id){
   lock(runtimeStatsGate){
    row=null;
    foreach(var worker in runtimeStats)if(worker.Kind==kind && worker.ThreadId==id){row=worker;break;}
    if(row==null && runtimeStats.Count<128){row=new RuntimeWorkerStats(kind,id);runtimeStats.Add(row);}
   }
   runtimeThreadStats=row;
  }
  if(row!=null)row.Start=Stopwatch.GetTimestamp();
 }
 internal static void ExitRuntimeWork(int kind){
  var row=runtimeThreadStats;
  if(row!=null && row.Kind==kind && row.ThreadId==Thread.CurrentThread.ManagedThreadId){
   Interlocked.Add(ref row.BusyTicks,Stopwatch.GetTimestamp()-row.Start);
   Interlocked.Increment(ref row.Completed);
  }else Interlocked.Increment(ref runtimeUnlistedExecutions);
  Interlocked.Decrement(ref runtimeActiveByKind[kind]);Interlocked.Decrement(ref runtimeActive);
 }
 public static long[][] GetWalkRuntimeWorkerDiagnostics(){
  lock(runtimeStatsGate){
   var result=new long[1+runtimeStats.Count][];
   result[0]=new long[]{runtimeProcessorCount,runtimeWorkerBudget,RuntimeWorkerCount(Interlocked.CompareExchange(ref runtimeReservations,0,0)),runtimeWorkerPeak,runtimeActive,runtimeActivePeak,
    runtimeActiveByKind[1],runtimePeakByKind[1],runtimeActiveByKind[2],runtimePeakByKind[2],runtimeActiveByKind[3],runtimePeakByKind[3],
    Interlocked.Read(ref runtimeAdmissionsRejected),Interlocked.Read(ref runtimePlanStale),Interlocked.Read(ref runtimePlanFailed),
    Interlocked.Read(ref runtimeUnlistedExecutions),Stopwatch.Frequency};
   for(int i=0;i<runtimeStats.Count;i++){
    var row=runtimeStats[i];
    result[i+1]=new long[]{row.Kind,row.ThreadId,Interlocked.Read(ref row.Completed),Interlocked.Read(ref row.BusyTicks)};
   }
   return result;
  }
 }

 sealed class RuntimePlan {
  public readonly int Epoch,Kind;public readonly ThreadStart Run,Cancel;
  public RuntimePlan(int epoch,int kind,ThreadStart run,ThreadStart cancel){Epoch=epoch;Kind=kind;Run=run;Cancel=cancel;}
  void CancelSafely(){
   if(Cancel==null)return;
   try{Cancel();}catch(Exception){Interlocked.Increment(ref runtimePlanFailed);}
  }
  public void Execute(object state){
   try{
    if(CIM2WalkTiming.Epoch()!=Epoch){Interlocked.Increment(ref runtimePlanStale);CancelSafely();return;}
    EnterRuntimeWork(Kind);
    try{Run();}
    finally{ExitRuntimeWork(Kind);}
   }catch(Exception){Interlocked.Increment(ref runtimePlanFailed);CancelSafely();}
   finally{ReleaseRuntimePlan();}
  }
 }
 // Accepted items execute, or notify their owner when cancelled. Rejected
 // submissions leave the owner in charge of retrying or falling back.
 internal static bool TrySubmitRuntimeWork(int epoch,int kind,ThreadStart run,ThreadStart cancel){
  if(epoch!=Epoch() || kind!=PlanRuntimeKind || run==null)return false;
  if(Interlocked.CompareExchange(ref runtimePlanPending,1,0)!=0)return false;
  if(ReserveRuntimeWorkers(1,runtimeWorkerBudget,true)==0){Interlocked.Exchange(ref runtimePlanPending,0);return false;}
  bool queued=false;
  try{
   var job=new RuntimePlan(epoch,kind,run,cancel);
   queued=ThreadPool.QueueUserWorkItem(job.Execute);return queued;
  }catch(Exception){Interlocked.Increment(ref runtimePlanFailed);return false;}
  finally{if(!queued)ReleaseRuntimePlan();}
 }
 static void ReleaseRuntimePlan(){
  Interlocked.Add(ref runtimeReservations,-RuntimePlanSlot);Interlocked.Exchange(ref runtimePlanPending,0);
 }
}
