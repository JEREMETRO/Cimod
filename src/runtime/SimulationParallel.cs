// Bounded two-worker transit scheduler; only enrolled Layer3 steps run here.
using System;
using System.Collections.Generic;
using System.Diagnostics;


using System.Threading;
using A=PathManager.PathFindAction;
using S=PathManager.Segment;
using L=PathManager.Layer;
using J=CIM2ArrivalMargin.TransitJob;
using E=CIM2ArrivalMargin.Exclusion;
public static class CIM2SimulationParallel {
 struct BoardKey:IEquatable<BoardKey>{
  public int Index;public long Arrival;
  public BoardKey(int index,long arrival){Index=index;Arrival=arrival;}
  public bool Equals(BoardKey other){return Index==other.Index&&Arrival==other.Arrival;}
  public override bool Equals(object other){return other is BoardKey&&Equals((BoardKey)other);}
  public override int GetHashCode(){unchecked{return Index*397^(int)Arrival^(int)(Arrival>>32);}}
 }
 sealed class LineMemo {
  public bool HasFirst;public BoardKey First;public long FirstValue;public Dictionary<BoardKey,long> More;
  public bool TryGet(BoardKey key,out long value){if(More!=null)return More.TryGetValue(key,out value);if(HasFirst&&First.Equals(key)){value=FirstValue;return true;}value=0;return false;}
  public void Store(BoardKey key,long value){
   if(More!=null){if(More.Count>=512)More.Clear();More[key]=value;return;}
   if(!HasFirst){First=key;FirstValue=value;HasFirst=true;return;}
   More=new Dictionary<BoardKey,long>();More[First]=FirstValue;More[key]=value;
  }
 }
 sealed class Effect {public bool Ready;public PathManager.Action Action;}
 sealed class Work {
  public A Action;public J Job;public Worker Worker;public Work Previous;
  public long Sequence,Epoch,PreviousSequence;public volatile bool Done,OffsetDone;
  public bool NativeStarted;public Exception Error;
  public readonly List<Effect> Effects=new List<Effect>();
  public int EffectCount;
  public void AddEffect(bool ready,PathManager.Action action){Effect effect;if(EffectCount==Effects.Count){effect=new Effect();Effects.Add(effect);}else effect=Effects[EffectCount];effect.Ready=ready;effect.Action=action;EffectCount++;}
  public void ClearEffects(){for(int i=0;i<EffectCount;i++)Effects[i].Action=null;EffectCount=0;}
 }
 sealed class Worker {
  public readonly Controller Owner;public readonly int Slot;
  public readonly S[] Priority=new S[1024];public readonly AutoResetEvent Wake=new AutoResetEvent(false);
  public readonly Work Reusable=new Work();
  public volatile Work Assigned;public bool InUse;public volatile bool Exit;
  public Thread Thread;public long Steps,BusyTicks,OffsetWaitTicks,NativeCalls;
  public Worker(Controller c,int slot){Owner=c;Slot=slot;}
  public void Start(){Thread=new Thread(Run);Thread.IsBackground=true;Thread.Name="CIM2 transit "+Slot;Thread.Start();}
  void Run(){
   localWorker=this;
   
   while(true){Wake.WaitOne();if(Exit)break;Work w=Assigned;if(w==null)continue;localWork=w;
    int n=Interlocked.Increment(ref active);Maximum(ref maxActive,n);long start=Stopwatch.GetTimestamp();
    try{if(!CIM2ArrivalMargin.TryBatch(w.Action,Owner.Layer))throw new InvalidOperationException("Enrolled worker fell through to legacy Execute");}
    catch(Exception e){w.Error=e;Interlocked.Increment(ref errors);}
    finally{
     BusyTicks+=Stopwatch.GetTimestamp()-start;Steps++;
     lock(Owner.OffsetGate){w.Previous=null;w.OffsetDone=true;Monitor.PulseAll(Owner.OffsetGate);}
     localWork=null;Interlocked.Decrement(ref active);w.Done=true;Owner.Changed.Set();
     lock(Owner.Layer.m_queueLock)Monitor.PulseAll(Owner.Layer.m_queueLock);
    }
   }
   localWork=null;localWorker=null;
  }
 }
 sealed class Controller {
  public readonly L Layer;public readonly Worker[] Workers;public readonly object OffsetGate=new object();
  public readonly AutoResetEvent Changed=new AutoResetEvent(false);public readonly ManualResetEvent Stopped=new ManualResetEvent(false);
  public readonly Queue<Work> Pending=new Queue<Work>();public volatile bool StopRequested,Ended;
  public long NextSequence,NextCommit=1,Epoch,NextStopPoll;public Work Last;public int ManagedId;public PathManager.Action Taken;public bool LegacyStarted;
  public Controller(L layer,int count){Layer=layer;Workers=new Worker[count];for(int i=0;i<count;i++)Workers[i]=new Worker(this,i);}
  public void Flush(bool wait){
   while(Pending.Count!=0){Work w=Pending.Peek();if(!w.Done){if(!wait)return;Changed.WaitOne(20);CheckStop();continue;}
    Exception issue=w.Error;
    try{
     if(w.Sequence!=NextCommit++||w.Epoch!=Epoch){Interlocked.Increment(ref orderErrors);throw new InvalidOperationException("FIFO/graph epoch violation");}
     if(issue!=null)throw new InvalidOperationException("Parallel transit worker failed",issue);
     // No queue lock held. Requeue rechecks Draining/IsCancelled under original JobGate.
     for(int i=0;i<w.EffectCount;i++){Effect effect=w.Effects[i];if(effect.Ready)A.CIM2_ParallelPublish(effect.Action,Layer);else CIM2ArrivalMargin.Requeue(w.Job);}
    }catch(Exception e){issue=e;CIM2ArrivalMargin.Cancel(w.Action);try{CIM2ArrivalMargin.Complete(w.Job,false);}finally{w.Action.m_result=null;w.Action.m_length=0;A.CIM2_ParallelPublish(w.Action,Layer);}}
    finally{Pending.Dequeue();w.ClearEffects();w.Previous=null;w.Action=null;w.Job=null;w.Worker.InUse=false;w.Worker.Assigned=null;Interlocked.Increment(ref committed);}
    if(issue!=null)throw new InvalidOperationException("Parallel transit commit failed",issue);
   }
  }
  public void Dispatch(A action){
   while(Pending.Count>=Workers.Length)FlushOne();
   foreach(Work p in Pending)if(System.Object.ReferenceEquals(p.Action,action)){Flush(true);break;}
   Worker worker=null;foreach(Worker candidate in Workers)if(!candidate.InUse){worker=candidate;break;}
   if(worker==null)throw new InvalidOperationException("No private worker slot");
   Work w=worker.Reusable;
   lock(OffsetGate){Work previous=Last;long previousSequence=previous==null?0:previous.Sequence;
    w.Action=action;w.Job=(J)action.CIM2_TransitJob;w.Worker=worker;w.Sequence=++NextSequence;w.Epoch=Epoch;w.Previous=previous;w.PreviousSequence=previousSequence;w.Done=false;w.OffsetDone=false;w.NativeStarted=false;w.Error=null;Last=w;
   }
   worker.InUse=true;Pending.Enqueue(w);Taken=null;worker.Assigned=w;Interlocked.Increment(ref dispatched);Maximum(ref maxPending,Pending.Count);worker.Wake.Set();
  }
  void FlushOne(){
   while(Pending.Count!=0&&!Pending.Peek().Done){Changed.WaitOne(20);CheckStop();}
   Flush(false);
  }
  public void CancelActive(){foreach(Worker worker in Workers){Work w=worker.Assigned;if(w!=null)CIM2ArrivalMargin.Cancel(w.Action);}}
  public bool CheckStop(){long now=Stopwatch.GetTimestamp();if(now>=NextStopPoll){NextStopPoll=now+Stopwatch.Frequency/50;if(L.CIM2_ParallelShouldStop()){StopRequested=true;CancelActive();}}return StopRequested;}
  public void Finish(){
   
   StopRequested=true;CancelActive();try{while(Pending.Count!=0){try{Flush(true);}catch(Exception e){failed=true;UnityEngine.Debug.LogError(e);}}}finally{
    
    foreach(Worker worker in Workers){worker.Exit=true;if(worker.Thread!=null)worker.Wake.Set();}
    foreach(Worker worker in Workers){if(worker.Thread!=null)worker.Thread.Join();worker.Wake.Close();}
    Changed.Close();Last=null;Ended=true;Stopped.Set();
   }
  }
 }
 [ThreadStatic]static Worker localWorker;[ThreadStatic]static Work localWork;
 static Controller latest;static long dispatched,committed,barriers,requeues,ready,errors,orderErrors,historicReads,nativeOverlaps,boardHits,boardMisses,boardPromotions;
 static int active,maxActive,maxPending,nativeActive,maxNativeActive;static volatile bool failed;
 public static readonly int Count=2;
 static void Maximum(ref int target,int value){int old=target;while(value>old){int actual=Interlocked.CompareExchange(ref target,value,old);if(actual==old)return;old=actual;}}
 public static int Outstanding {get{long d=Interlocked.Read(ref dispatched),c=Interlocked.Read(ref committed);long n=d-c;if(n<0)n=0;if(n>2)n=2;Controller value=latest;return (int)n+(value!=null&&value.Taken!=null?1:0);}}
 public static bool Failed {get{return failed;}}
 public static long BoardCached(A action,LineData line,int index,long arrival,int gap,int buffer){
  if(Count==0)return CIM2ArrivalMargin.CIM2_SimBoardFor(action,line,index,arrival,gap,buffer);
  J job=action.CIM2_TransitJob as J;if(job==null)return CIM2ArrivalMargin.NextBoard(line,index,arrival,gap,buffer);
  LineMemo cache=job.BoardMemo[line] as LineMemo;
  if(cache==null){if(job.BoardMemo.Count>=256)job.BoardMemo.Clear();cache=new LineMemo();job.BoardMemo[line]=cache;}
  BoardKey key=new BoardKey(index,arrival);long value;
  if(cache.TryGet(key,out value)){Interlocked.Increment(ref boardHits);return value;}
  Interlocked.Increment(ref boardMisses);value=CIM2ArrivalMargin.NextBoard(line,index,arrival,gap,buffer);
  bool promote=cache.More==null&&cache.HasFirst;cache.Store(key,value);if(promote)Interlocked.Increment(ref boardPromotions);return value;
 }
 public static bool TryDeferEnqueue(L layer,PathManager.Action action){
  Work w=localWork;if(w==null)return false;
  if(!System.Object.ReferenceEquals(layer,w.Worker.Owner.Layer)||!System.Object.ReferenceEquals(action,w.Action))throw new InvalidOperationException("Unexpected worker enqueue");
  w.AddEffect(false,action);Interlocked.Increment(ref requeues);return true;
 }
 public static bool TryDeferReady(PathManager.Action action,L layer){
  Work w=localWork;if(w==null)return false;
  if(!System.Object.ReferenceEquals(action,w.Action)||!System.Object.ReferenceEquals(layer,w.Worker.Owner.Layer))throw new InvalidOperationException("Unexpected worker publication");
  w.AddEffect(true,action);Interlocked.Increment(ref ready);return true;
 }
 public static S[] Priority(L layer){return localWorker==null?layer.m_priorityBuffer:localWorker.Priority;}
 public static int StartOffset(S segment){
  Work w=localWork;if(w==null)return segment.m_startOffset;
  lock(w.Worker.Owner.OffsetGate){if(segment.CIM2_OffsetSequence>w.Sequence){Interlocked.Increment(ref historicReads);return segment.CIM2_PreviousOffset;}return segment.m_startOffset;}
 }
 static void PrepareNative(A action,E bans){
  Work w=localWork;if(w==null)return;if(w.NativeStarted)throw new InvalidOperationException("Multiple native searches in one enrolled step");
  Controller c=w.Worker.Owner;long begin=Stopwatch.GetTimestamp();
  lock(c.OffsetGate){
   while(w.Previous!=null&&w.Previous.Sequence==w.PreviousSequence&&!w.Previous.OffsetDone)Monitor.Wait(c.OffsetGate);
   w.Previous=null;
   if(action.m_startSegments!=null)foreach(A.SegmentItem item in action.m_startSegments){S s=item.m_segment;if(s==null||!CIM2ArrivalMargin.Allowed(bans,null,s))continue;
    if(s.CIM2_OffsetSequence!=w.Sequence){s.CIM2_PreviousOffset=s.m_startOffset;s.CIM2_OffsetSequence=w.Sequence;}
    s.m_startOffset=item.m_offset;
   }
   w.NativeStarted=true;w.OffsetDone=true;Monitor.PulseAll(c.OffsetGate);
  }
  w.Worker.OffsetWaitTicks+=Stopwatch.GetTimestamp()-begin;
 }
 public static void Native(A action,L layer,E bans){
  if(localWork==null){action.CIM2_ExecuteArrivalSearch(layer,bans);return;}
  PrepareNative(action,bans);localWorker.NativeCalls++;
  int n=Interlocked.Increment(ref nativeActive);Maximum(ref maxNativeActive,n);if(n>1)Interlocked.Increment(ref nativeOverlaps);
  try{if(localWorker.Slot==0)action.CIM2_ExecuteArrivalSearchP0(layer,bans);else action.CIM2_ExecuteArrivalSearchP1(layer,bans);}
  finally{Interlocked.Decrement(ref nativeActive);}
 }
 public static void Run(L layer){
  Controller c=new Controller(layer,Count);layer.CIM2_ParallelController=c;latest=c;c.ManagedId=Thread.CurrentThread.ManagedThreadId;
  bool recover=false;try{
   foreach(Worker worker in c.Workers)worker.Start();
   while(!c.StopRequested&&!layer.m_destroyed){
    if(c.CheckStop())break;
    c.Flush(false);PathManager.Action action=null;
    lock(layer.m_queueLock){
     if(layer.m_queueFirst==null&&!c.StopRequested&&!layer.m_destroyed)Monitor.Wait(layer.m_queueLock,1);
     if(layer.m_queueFirst!=null){action=layer.m_queueFirst;layer.m_queueFirst=action.m_next;if(layer.m_queueFirst==null)layer.m_queueLast=null;action.m_next=null;c.Taken=action;c.LegacyStarted=false;}
    }
    if(action==null)continue;
    A path=action as A;
    if(path!=null&&path.CIM2_TransitJob is J)c.Dispatch(path);
    else {c.Flush(true);Interlocked.Increment(ref barriers);c.Epoch++;c.LegacyStarted=true;action.Execute(layer);c.Taken=null;c.LegacyStarted=false;}
   }
  }catch(Exception e){recover=!c.StopRequested&&!layer.m_destroyed&&!L.CIM2_ParallelShouldStop();failed=true;UnityEngine.Debug.LogError(e);
   // An invoked legacy action must not be replayed after a partial mutation.
   if(c.LegacyStarted&&c.Taken!=null){try{A.CIM2_ParallelPublish(c.Taken,layer);}finally{c.Taken=null;}}
  }
  finally{
   try{c.Finish();}catch(Exception e){failed=true;UnityEngine.Debug.LogError(e);c.Ended=true;c.Stopped.Set();}
   if(System.Object.ReferenceEquals(latest,c))latest=null;
  }
  // Stopped is signalled before serial recovery, so OnDestroy cannot deadlock.
  if(recover&&!layer.m_destroyed&&!L.CIM2_ParallelShouldStop()){
   if(c.Taken!=null)lock(layer.m_queueLock){if(!layer.m_destroyed){c.Taken.m_next=layer.m_queueFirst;layer.m_queueFirst=c.Taken;if(layer.m_queueLast==null)layer.m_queueLast=c.Taken;Monitor.PulseAll(layer.m_queueLock);}c.Taken=null;}
   layer.CIM2_SerialThreadFunction();
  }
 }
 public static void Stop(L layer){
  Controller c=layer.CIM2_ParallelController as Controller;if(c==null)return;
  
  c.StopRequested=true;c.CancelActive();lock(layer.m_queueLock)Monitor.PulseAll(layer.m_queueLock);
  if(Thread.CurrentThread.ManagedThreadId!=c.ManagedId)c.Stopped.WaitOne();layer.CIM2_ParallelController=null;
 }
 public static void StopAll(){Controller c=latest;if(c!=null)Stop(c.Layer);}
}
