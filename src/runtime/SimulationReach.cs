using System;
using System.Collections;
using System.Reflection;
using System.Threading;
// Existing per-thread fast slot plus four empty shared spare workspaces.
// Only completed, detached and cleared searches enter the shared pool.
public static class CIM2SimulationReach {
 [ThreadStatic]static object cached;
 [ThreadStatic]static FieldInfo origins,seen,queue,bans;
 static readonly object SharedGate=new object();static readonly object[] Shared=new object[4];static int sharedCount,checkRequests;
 static long hits,misses,returns,rejected,sharedHits,sharedReturns,cleanChecks;
 static void Fields(object value){if(seen!=null)return;Type t=value.GetType();origins=t.GetField("Origins");seen=t.GetField("Seen");queue=t.GetField("Queue");bans=t.GetField("Bans");}
 public static object Take(){
  object value=cached;cached=null;
  if(value==null){lock(SharedGate){if(sharedCount!=0){value=Shared[--sharedCount];Shared[sharedCount]=null;}}
   if(value!=null){
    Interlocked.Increment(ref sharedHits);
    if(Interlocked.Increment(ref checkRequests)<=128){Fields(value);if(((Hashtable)seen.GetValue(value)).Count!=0||((Hashtable)origins.GetValue(value)).Count!=0||((Queue)queue.GetValue(value)).Count!=0||bans.GetValue(value)!=null)throw new InvalidOperationException("Shared reachability workspace retained live state");Interlocked.Increment(ref cleanChecks);}
   }
  }
  if(value==null)Interlocked.Increment(ref misses);else Interlocked.Increment(ref hits);return value;
 }
 public static void Return(object value){
  if(value==null)return;bool spill=cached!=null;
  if(spill)lock(SharedGate){if(sharedCount==Shared.Length){Interlocked.Increment(ref rejected);return;}}
  Fields(value);Hashtable s=(Hashtable)seen.GetValue(value),o=(Hashtable)origins.GetValue(value);Queue q=(Queue)queue.GetValue(value);
  // This bounds retention, never the search or its candidate set.
  if(s.Count>131072||o.Count>1024){Interlocked.Increment(ref rejected);return;}
  s.Clear();o.Clear();q.Clear();bans.SetValue(value,null);
  if(!spill){cached=value;Interlocked.Increment(ref returns);return;}
  // Clearing happens outside SharedGate. A concurrent return may fill the spare slot.
  lock(SharedGate){if(sharedCount==Shared.Length){Interlocked.Increment(ref rejected);return;}Shared[sharedCount++]=value;}
  Interlocked.Increment(ref sharedReturns);Interlocked.Increment(ref returns);
 }
}
