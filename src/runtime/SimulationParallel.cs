using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using A=PathManager.PathFindAction;
using L=PathManager.Layer;
using J=CIM2ArrivalMargin.TransitJob;

// Workers only advance a prepared timed search. The native layer owner
// prepares requests, processes graph actions, and publishes every result.
public static class CIM2SimulationParallel {
 sealed class Work {
  public J Job;
  public long Epoch;
  public volatile bool Done;
  public bool Finished;
  public Exception Error;
 }
 sealed class Worker {
  readonly Controller owner;
  readonly AutoResetEvent wake=new AutoResetEvent(false);
  public volatile Work Assigned;
  volatile bool exit;
  Thread thread;
  public long Steps,BusyTicks;

  public Worker(Controller owner){this.owner=owner;}
  public void Start(int slot){
   if(slot==startupFailureAt)throw new InvalidOperationException("Forced transit worker startup failure");
   var created=new Thread(Run);created.IsBackground=true;created.Name="CIM2 transit "+slot;
   created.Start();thread=created;
  }
  public void Begin(Work item){Assigned=item;wake.Set();}
  public void Shutdown(){if(thread!=null){exit=true;wake.Set();}}
  public void Join(){if(thread!=null)thread.Join();wake.Close();}
  void Run(){
   Interlocked.Increment(ref residentWorkers);
   try{RunSlices();}finally{Interlocked.Decrement(ref residentWorkers);}
  }
  void RunSlices(){
   while(true){
    wake.WaitOne();
    if(exit)return;
    Work item=Assigned;
    Maximum(ref maxActive,Interlocked.Increment(ref active));
    long start=Stopwatch.GetTimestamp();
    try{
     CIM2WalkTiming.EnterTimedRuntimeWork();
     try{item.Finished=CIM2ArrivalMargin.ComputeTimedSlice(item.Job);}
     finally{CIM2WalkTiming.ExitTimedRuntimeWork();}
    }
    catch(Exception e){item.Error=e;Interlocked.Increment(ref errors);}
    finally{
     BusyTicks+=Stopwatch.GetTimestamp()-start;Steps++;
     Interlocked.Decrement(ref active);item.Done=true;
     owner.Changed.Set();
    }
   }
  }
 }

 sealed class Controller {
  public readonly L Layer;
  public readonly Worker[] Workers;
  public readonly AutoResetEvent Changed;
  public readonly ManualResetEvent Stopped;
  public readonly Queue<Work> Ready=new Queue<Work>();
  readonly Stack<Work> free=new Stack<Work>();
  public volatile bool StopRequested;
  public bool Faulted;
  public PathManager.Action Executing;
  public int ManagedId,Target=1;
  public long Epoch;
  long pressureWindow,lastSample,lastPressure,blockedTicks;
  int blockedSlices;
  bool measuring,wasBlocked;

  public Controller(L layer,int count){
   Layer=layer;Workers=new Worker[count];
   try{
    Changed=new AutoResetEvent(false);Stopped=new ManualResetEvent(false);
    for(int i=0;i<count;i++){Workers[i]=new Worker(this);free.Push(new Work());free.Push(new Work());}
   }catch{
    foreach(Worker worker in Workers)if(worker!=null)worker.Join();
    if(Changed!=null)Changed.Close();
    if(Stopped!=null)Stopped.Close();
    throw;
   }
  }
  public bool Owns(A action){
   foreach(Worker worker in Workers)
    if(worker.Assigned!=null && Object.ReferenceEquals(worker.Assigned.Job.Action,action))return true;
   foreach(Work item in Ready)
    if(Object.ReferenceEquals(item.Job.Action,action))return true;
   return false;
  }
  public void Collect(){
   foreach(Worker worker in Workers){
    Work item=worker.Assigned;
    if(item==null || !item.Done)continue;
    worker.Assigned=null;Ready.Enqueue(item);
   }
  }
  int Busy(){
   int count=0;
   foreach(Worker worker in Workers)if(worker.Assigned!=null)count++;
   return count;
  }
  public bool HasWork(){return Ready.Count>0 || Busy()>0;}
  public void ObservePressure(long now,bool blocked){
   if(!measuring){measuring=true;pressureWindow=lastSample=lastPressure=now;}
   if(now-pressureWindow>=Stopwatch.Frequency/4){pressureWindow=now;blockedTicks=0;blockedSlices=0;}
   if(wasBlocked){
    long elapsed=now-lastSample;
    blockedTicks+=elapsed;
   }
   if(blocked && !wasBlocked)blockedSlices++;
   if(blocked || wasBlocked)lastPressure=now;
   lastSample=now;wasBlocked=blocked;
   // One short burst can use the second slot before a periodic sample.
   // More slots require sustained work on the queue owner in the window.
   int next=Target;
   if(Target<Workers.Length && blocked){
    if(Target==1 && (blockedTicks>=Math.Max(1,Stopwatch.Frequency/500) || blockedSlices>=4))next++;
    if(Target>1 && blockedTicks>=Math.Max(1,Stopwatch.Frequency/50) && blockedSlices>=6)next++;
   }
   if(!blocked && Target>1 && now-lastPressure>=Stopwatch.Frequency+Stopwatch.Frequency/2)next--;
   if(next==Target)return;
   Target=next;pressureWindow=lastPressure=now;blockedTicks=0;blockedSlices=0;
   Interlocked.Exchange(ref workerTarget,next);Interlocked.Increment(ref workerTargetChanges);
  }
  bool HasPassengerBacklog(){
   if(!Monitor.TryEnter(Layer.m_queueLock,0))return false;
   try{
    var next=Layer.m_queueFirst as A;
    var job=next==null?null:next.CIM2_TransitJob as J;
    return job!=null && job.ServiceEnabled;
   }finally{Monitor.Exit(Layer.m_queueLock);}
  }
  public bool Dispatch(J job){
   if(StopRequested || Faulted || Owns(job.Action))return false;
   Collect();
   if(Busy()==0 && !HasPassengerBacklog()){
    Interlocked.Increment(ref inlineSlices);return false;
   }
   if(Busy()>=Target || free.Count==0){
    // The layer owner is a productive executor too. It still flushes every
    // worker before native graph mutation, but never parks for a free slot.
    ObservePressure(Stopwatch.GetTimestamp(),true);
    if(Busy()>=Target || free.Count==0){
     Interlocked.Increment(ref ownerAssists);
     Interlocked.Increment(ref inlineSlices);return false;
    }
   }
   foreach(Worker worker in Workers){
    if(worker.Assigned!=null)continue;
    if(!CIM2ArrivalMargin.PinTimedSlice(job))return false;
    Work item=free.Pop();
    item.Job=job;item.Epoch=Epoch;item.Done=item.Finished=false;item.Error=null;
    Interlocked.Increment(ref dispatched);Maximum(ref maxPending,Workers.Length*2-free.Count);
    worker.Begin(item);return true;
   }
   return false;
  }
  void CancelPending(){
   foreach(Worker worker in Workers)
    if(worker.Assigned!=null)CIM2ArrivalMargin.Cancel(worker.Assigned.Job.Action);
   foreach(Work item in Ready)CIM2ArrivalMargin.Cancel(item.Job.Action);
  }
  void Publish(){
   while(Ready.Count>0){
    Work item=Ready.Dequeue();
    try{
     if(item.Epoch!=Epoch){Interlocked.Increment(ref orderErrors);Faulted=failed=true;}
     if(item.Error!=null){Faulted=failed=true;UnityEngine.Debug.LogError(item.Error);}
     if(StopRequested || Layer.m_destroyed)CIM2ArrivalMargin.Cancel(item.Job.Action);
     CIM2ArrivalMargin.ResumeTimedSlice(item.Job,item.Finished,Faulted || L.CIM2_ParallelMultiplayer());
    }catch(Exception e){Faulted=failed=true;Interlocked.Increment(ref errors);UnityEngine.Debug.LogError(e);}
    finally{item.Job=null;item.Error=null;free.Push(item);Interlocked.Increment(ref committed);}
   }
  }
  public void Flush(bool wait){
   do{
    Collect();Publish();
    if(!wait || !HasWork())return;
    if(StopRequested || Layer.m_destroyed || L.CIM2_ParallelShouldStop())CancelPending();
    Changed.WaitOne(20);
   }while(true);
  }
  public void EndAdmission(){if(wasBlocked)ObservePressure(Stopwatch.GetTimestamp(),false);}
  public PathManager.Action Take(){
   lock(Layer.m_queueLock){
    if(StopRequested || Layer.m_destroyed)return null;
    PathManager.Action action=Layer.m_queueFirst;
    if(action==null){
     if(!HasWork())Monitor.Wait(Layer.m_queueLock,1);
     return null;
    }
    Layer.m_queueFirst=action.m_next;
    if(Layer.m_queueFirst==null)Layer.m_queueLast=null;
    action.m_next=null;return action;
   }
  }
  public void RequestStop(){
   StopRequested=true;
   lock(Layer.m_queueLock)Monitor.PulseAll(Layer.m_queueLock);
  }
  public void Finish(){
   StopRequested=true;
   try{CancelPending();Flush(true);}
   finally{CloseWorkers();}
  }
  public void CloseWorkers(){
   foreach(Worker worker in Workers)worker.Shutdown();
   foreach(Worker worker in Workers)worker.Join();
   Changed.Close();Stopped.Set();
  }
 }

 [ThreadStatic]static Controller current;
 static readonly object controllersGate=new object();
 static readonly List<Controller> controllers=new List<Controller>();
 static readonly int workerLimit=Math.Min(4,Math.Max(1,Environment.ProcessorCount-2));
 static int workerTarget,workerTargetChanges;
 static long dispatched,committed,barriers,errors,orderErrors,nativeOverlaps;
 static long inlineSlices,ownerAssists,startupFailures;
 // The CLR fixture is the only caller that sets a nonnegative fault slot.
 static int startupFailureAt=-1,residentWorkers;
 static int active,maxActive,maxPending;
 static volatile bool failed;

 static void Maximum(ref int target,int value){
  int old=target;
  while(value>old){
   int actual=Interlocked.CompareExchange(ref target,value,old);
   if(actual==old)return;
   old=actual;
  }
 }
 public static int Outstanding {
  get{return (int)Math.Max(0,Interlocked.Read(ref dispatched)-Interlocked.Read(ref committed));}
 }
 public static bool Failed {get{return failed;}}
 public static bool Enabled(){
  return Environment.GetEnvironmentVariable("CIM2_SIM_TIMED_WORKERS")!="0";
 }
 public static bool TrySchedule(J job,L layer){
  Controller c=current;
  return c!=null && c.Layer==layer && c.Executing==job.Action && !c.StopRequested && !c.Faulted &&
         !L.CIM2_ParallelMultiplayer() && c.Dispatch(job);
 }
 public static bool TryRun(L layer){
  int workers=CIM2WalkTiming.ReserveTimedRuntimeWorkers(workerLimit);
  if(workers==0)return false;
  Controller c=null;
  bool entered=false;
  try{
   c=new Controller(layer,workers);
   c.ManagedId=Thread.CurrentThread.ManagedThreadId;
   lock(controllersGate){controllers.Add(c);layer.CIM2_ParallelController=c;}
   for(int i=0;i<c.Workers.Length && !c.StopRequested && !layer.m_destroyed;i++)c.Workers[i].Start(i);
   entered=true;
   current=c;Interlocked.Exchange(ref workerTarget,c.Target);
   Run(c);
  }catch(Exception){
   if(entered)throw;
   // No action has been removed from the native queue. The injected entry
   // returns to the original Layer.ThreadFunction after cleanup.
   Interlocked.Increment(ref startupFailures);failed=true;
  }finally{
   try{
    if(c!=null){
     try{if(entered)c.Finish();else c.CloseWorkers();}
     finally{
      current=null;
      lock(controllersGate){layer.CIM2_ParallelController=null;controllers.Remove(c);}
     }
    }
   }finally{CIM2WalkTiming.ReleaseTimedRuntimeWorkers(workers);}
  }
  return entered || (c!=null && c.StopRequested) || layer.m_destroyed || L.CIM2_ParallelShouldStop();
 }
 static void Run(Controller c){
  L layer=c.Layer;
  while(!c.StopRequested && !layer.m_destroyed && !L.CIM2_ParallelShouldStop()){
   if(c.Faulted || L.CIM2_ParallelMultiplayer())c.Flush(true);
   if(c.Target>1)c.ObservePressure(Stopwatch.GetTimestamp(),false);
   var action=c.Take();
   if(action==null){c.Flush(false);if(c.HasWork())c.Changed.WaitOne(1);continue;}
   var path=action as A;
   if(path!=null && path.CIM2_TransitJob is J){
    if(c.Owns(path)){Interlocked.Increment(ref orderErrors);c.Faulted=failed=true;continue;}
   }else{
    // Native readiness sentinels and graph actions follow all active slices.
    c.Flush(true);Interlocked.Increment(ref barriers);c.Epoch++;
   }
   try{c.Executing=action;action.Execute(layer);}
   catch(Exception e){failed=true;Interlocked.Increment(ref errors);UnityEngine.Debug.LogError(e);}
   finally{c.Executing=null;c.EndAdmission();}
   c.Flush(false);
  }
 }
 public static void Stop(L layer){
  var c=layer.CIM2_ParallelController as Controller;
  if(c==null)return;
  c.RequestStop();
  if(Thread.CurrentThread.ManagedThreadId!=c.ManagedId)c.Stopped.WaitOne();
 }
 public static void StopAll(){
  Controller[] snapshot;
  lock(controllersGate)snapshot=controllers.ToArray();
  foreach(Controller c in snapshot)c.RequestStop();
  foreach(Controller c in snapshot)if(Thread.CurrentThread.ManagedThreadId!=c.ManagedId)c.Stopped.WaitOne();
 }
}
