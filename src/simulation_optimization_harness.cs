// Test executable only. Never merged into the game or shipped with the product.
using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
public static class SimulationOptimizationHarness {
 static Assembly Game;static BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
 static Type Segment,Action,Item,Layer,Arrival;
 static object New(Type t){return FormatterServices.GetUninitializedObject(t);}
 static FieldInfo Field(Type t,string name){while(t!=null){FieldInfo f=t.GetField(name,Flags);if(f!=null)return f;t=t.BaseType;}throw new Exception("Field missing: "+name);}
 static object Get(object o,string name){return Field(o.GetType(),name).GetValue(o);}
 static void Set(object o,string name,object value){Field(o.GetType(),name).SetValue(o,value);}
 static Array ArrayOf(Type t,object[] values){Array result=Array.CreateInstance(t,values.Length);for(int i=0;i<values.Length;i++)result.SetValue(values[i],i);return result;}
 static object Entries(object node,int offset){object item=New(Item);Set(item,"m_segment",node);Set(item,"m_offset",offset);return ArrayOf(Item,new object[]{item});}
 static object Request(object start,object end,ulong seed,int offset){
  object action=New(Action);Set(action,"m_startSegments",Entries(start,offset));Set(action,"m_endSegments",Entries(end,100));
  Set(action,"m_randomSeed",seed);Set(action,"m_qualityPenalty",(uint)17);Set(action,"m_costPenalty",(uint)31);Set(action,"m_groupPenalty",(uint)11);return action;
 }
 static object Context(){object layer=New(Layer);Set(layer,"m_priorityBuffer",Array.CreateInstance(Segment,1024));Set(layer,"m_queueLock",new object());return layer;}
 static void Equal(object expected,object actual,string label){
  Array a=(Array)Get(expected,"m_result"),b=(Array)Get(actual,"m_result");
  if((a==null)!=(b==null)||!Object.Equals(Get(expected,"m_length"),Get(actual,"m_length"))||!Object.Equals(Get(expected,"m_randomSeed"),Get(actual,"m_randomSeed")))throw new Exception(label+" result/length/final RNG mismatch");
  if(a!=null){if(a.Length!=b.Length)throw new Exception(label+" path length mismatch");for(int i=0;i<a.Length;i++)if(!Object.ReferenceEquals(a.GetValue(i),b.GetValue(i)))throw new Exception(label+" path identity mismatch");}
 }
 static MethodInfo OriginalCore(){foreach(MethodInfo m in Action.GetMethods(Flags))if(m.Name.StartsWith("CIM2_SimOriginal_")&&m.ReturnType==typeof(void)&&m.GetParameters().Length==2)return m;throw new Exception("Reference kernel not found");}
 static void Kernels(){
  MethodInfo reference=OriginalCore();int compared=0;Random r=new Random(97531);
  for(int test=0;test<48;test++){
   object[] nodes=new object[10];for(int i=0;i<nodes.Length;i++){nodes[i]=New(Segment);Set(nodes[i],"m_length",(uint)r.Next(1,120));Set(nodes[i],"m_quality",(uint)r.Next(1,20));Set(nodes[i],"m_cost",(uint)r.Next(1,20));Set(nodes[i],"m_startOffset",i==4?7:0);}
   Set(nodes[0],"m_connectedFrom",ArrayOf(Segment,new object[0]));
   for(int i=1;i<nodes.Length;i++)Set(nodes[i],"m_connectedFrom",ArrayOf(Segment,i==1?new object[]{nodes[0]}:new object[]{nodes[i-1],nodes[r.Next(i)]}));
   ulong seed=unchecked((ulong)(test+1)*6364136223846793005UL+1442695040888963407UL);int offset=test%3==0?-11:10;
   object layer=Context(),expected=Request(nodes[0],nodes[9],seed,offset);reference.Invoke(expected,new object[]{layer,null});
   foreach(string name in new string[]{"CIM2_ExecuteArrivalSearch","CIM2_ExecuteArrivalSearchP0","CIM2_ExecuteArrivalSearchP1"}){
    Set(nodes[0],"m_startOffset",offset);object actual=Request(nodes[0],nodes[9],seed,offset);Action.GetMethod(name,Flags).Invoke(actual,new object[]{layer,null});Equal(expected,actual,name);compared++;
   }
  }
  Console.WriteLine("Original vs optimized and both private kernels: "+compared+" exact path identity/length/final RNG comparisons");
 }
 static object MakeLine(int activeDays,long[] minutes){
  Type line=Game.GetType("LineData"),table=Game.GetType("LineData+TimeTable"),row=Game.GetType("LineData+TimeTableRow");object result=New(line),tt=New(table);object[] rows=new object[minutes.Length];
  for(int i=0;i<rows.Length;i++){rows[i]=New(row);Set(rows[i],"m_departure",minutes[i]*600000000L);}Set(tt,"m_activeDays",activeDays);Set(tt,"m_rows",ArrayOf(row,rows));Set(result,"m_timeTables",ArrayOf(table,new object[]{tt}));return result;
 }
 static void Windows(){
  Type view=Game.GetType("CIM2SimulationWindow"),line=Game.GetType("LineData");MethodInfo open=view.GetMethod("Open"),count=view.GetMethod("Count"),at=view.GetMethod("At"),departures=Arrival.GetMethod("Departures",Flags);
  MethodInfo original=null;foreach(MethodInfo m in Arrival.GetMethods(Flags))if(m.Name.StartsWith("CIM2_SimOriginal_")&&m.ReturnType==typeof(bool)&&m.GetParameters().Length==4&&m.GetParameters()[0].ParameterType==line)original=m;
  if(original==null)throw new Exception("Original window missing");
  int comparisons=0;long week=6048000000000L;
  foreach(object timetable in new object[]{MakeLine(127,new long[]{0,60,60,23*60,25*60}),MakeLine(1,new long[]{23*60+50,26*60}),MakeLine(0,new long[0])})
   foreach(long tick in new long[]{0,1,week-1,week,week+1,new DateTime(2026,10,26,8,0,0).Ticks,DateTime.MaxValue.Ticks-week,DateTime.MaxValue.Ticks}){
    object v=open.Invoke(null,new object[]{timetable,tick,0L});ArrayList expected=(ArrayList)departures.Invoke(null,new object[]{timetable,tick,0L});object[] args=new object[]{v};int length=(int)count.Invoke(null,args);v=args[0];
    if(length!=expected.Count)throw new Exception("Window length mismatch");for(int i=0;i<length;i++)if((long)at.Invoke(null,new object[]{v,i})!=(long)expected[i])throw new Exception("Window sequence mismatch");
    foreach(int gap in new int[]{0,90,180})foreach(int buffer in new int[]{0,25,60}){
     object[] input=new object[]{timetable,tick,gap,buffer};bool a=(bool)original.Invoke(null,input),b=(bool)Arrival.GetMethod("WindowActive",Flags).Invoke(null,input);if(a!=b)throw new Exception("Window predicate mismatch");comparisons++;
    }
   }
  Console.WriteLine("Departure sequence and window boundary checks: "+comparisons);
 }
 static void Pool(){
  Type pool=Game.GetType("CIM2SimulationReach"),reach=Game.GetType("CIM2ArrivalMargin+Reachability");object value=Activator.CreateInstance(reach,true);
  ((Hashtable)Get(value,"Seen"))[new object()]=true;((Hashtable)Get(value,"Origins"))[new object()]=true;((Queue)Get(value,"Queue")).Enqueue(new object());Set(value,"Bans",New(Game.GetType("CIM2ArrivalMargin+Exclusion")));
  pool.GetMethod("Return").Invoke(null,new object[]{value});object result=pool.GetMethod("Take").Invoke(null,null);
  if(!Object.ReferenceEquals(value,result)||((Hashtable)Get(result,"Seen")).Count!=0||((Hashtable)Get(result,"Origins")).Count!=0||((Queue)Get(result,"Queue")).Count!=0||Get(result,"Bans")!=null)throw new Exception("Reach workspace retained live state");
  Console.WriteLine("Detached reach workspace reuse cleared all graph references");
 }
 static void Scheduler(){
  Type parallel=Game.GetType("CIM2SimulationParallel"),controller=Game.GetType("CIM2SimulationParallel+Controller"),work=Game.GetType("CIM2SimulationParallel+Work"),job=Game.GetType("CIM2ArrivalMargin+TransitJob");
  object layer=Context(),c=Activator.CreateInstance(controller,Flags,null,new object[]{layer,2},null);Array workers=(Array)Get(c,"Workers");
  object one=New(Action),two=New(Action);Set(one,"CIM2_TransitJob",Activator.CreateInstance(job));Set(two,"CIM2_TransitJob",Activator.CreateInstance(job));
  controller.GetMethod("Dispatch",Flags).Invoke(c,new object[]{one});controller.GetMethod("Dispatch",Flags).Invoke(c,new object[]{two});
  object first=Get(workers.GetValue(0),"Assigned"),second=Get(workers.GetValue(1),"Assigned"),pending=Get(c,"Pending");
  if((int)pending.GetType().GetProperty("Count").GetValue(pending,null)!=2)throw new Exception("Pending bound mismatch");
  work.GetMethod("AddEffect",Flags).Invoke(first,new object[]{true,one});work.GetMethod("AddEffect",Flags).Invoke(second,new object[]{true,two});
  Set(second,"Done",true);controller.GetMethod("Flush",Flags).Invoke(c,new object[]{false});
  if((bool)Get(one,"m_ready")||(bool)Get(two,"m_ready"))throw new Exception("Out-of-order publication");
  Set(first,"Done",true);controller.GetMethod("Flush",Flags).Invoke(c,new object[]{false});
  if(!(bool)Get(one,"m_ready")||!(bool)Get(two,"m_ready")||(long)Get(c,"NextCommit")!=3||Get(first,"Action")!=null||Get(second,"Job")!=null)throw new Exception("FIFO publication/reuse cleanup mismatch");
  // Check the historical read and generation guard with the actual private kernel.
  object start=New(Segment),middle=New(Segment),end=New(Segment);
  foreach(object node in new object[]{start,middle,end}){Set(node,"m_length",100U);Set(node,"m_connectedFrom",ArrayOf(Segment,new object[0]));}
  Set(end,"m_connectedFrom",ArrayOf(Segment,new object[]{middle}));Set(middle,"m_connectedFrom",ArrayOf(Segment,new object[]{start}));Set(middle,"m_startOffset",7);
  object expected=Request(start,end,123456789UL,10);OriginalCore().Invoke(expected,new object[]{layer,null});
  object w=Activator.CreateInstance(work,true),worker=workers.GetValue(0),actual=Request(start,end,123456789UL,10);Set(w,"Action",actual);Set(w,"Worker",worker);Set(w,"Sequence",1L);
  FieldInfo localWorker=parallel.GetField("localWorker",Flags),localWork=parallel.GetField("localWork",Flags);localWorker.SetValue(null,worker);localWork.SetValue(null,w);
  try{
   Exception threadError=null;System.Threading.Thread probe=new System.Threading.Thread(delegate(){try{if(localWorker.GetValue(null)!=null||localWork.GetValue(null)!=null)throw new Exception("Worker context is not thread static");}catch(Exception e){threadError=e;}});probe.Start();probe.Join();if(threadError!=null)throw threadError;
   parallel.GetMethod("PrepareNative",Flags).Invoke(null,new object[]{actual,null});Set(middle,"CIM2_PreviousOffset",7);Set(middle,"CIM2_OffsetSequence",2L);Set(middle,"m_startOffset",57);
   if((int)parallel.GetMethod("StartOffset").Invoke(null,new object[]{middle})!=7)throw new Exception("Historical offset read mismatch");
   Action.GetMethod("CIM2_ExecuteArrivalSearchP0",Flags).Invoke(actual,new object[]{layer,null});Equal(expected,actual,"historical offset");
   object previous=Activator.CreateInstance(work,true),next=Activator.CreateInstance(work,true);Set(previous,"Sequence",12L);Set(previous,"OffsetDone",false);Set(next,"Previous",previous);Set(next,"PreviousSequence",10L);Set(next,"Action",New(Action));Set(next,"Worker",worker);Set(next,"Sequence",11L);localWork.SetValue(null,next);
   parallel.GetMethod("PrepareNative",Flags).Invoke(null,new object[]{Get(next,"Action"),null});if(!(bool)Get(next,"OffsetDone"))throw new Exception("Recycled predecessor blocked");
  }finally{localWork.SetValue(null,null);localWorker.SetValue(null,null);controller.GetMethod("Finish",Flags).Invoke(c,null);}
  Type key=Game.GetType("CIM2SimulationParallel+BoardKey"),memo=Game.GetType("CIM2SimulationParallel+LineMemo");object cache=Activator.CreateInstance(memo,true);long t=123456789012345L;
  object ka=Activator.CreateInstance(key,new object[]{3,t}),kb=Activator.CreateInstance(key,new object[]{3,t^0x100000001L});memo.GetMethod("Store",Flags).Invoke(cache,new object[]{ka,-1L});memo.GetMethod("Store",Flags).Invoke(cache,new object[]{kb,17L});
  object[] aa=new object[]{ka,0L},bb=new object[]{kb,0L};if(ka.GetHashCode()!=kb.GetHashCode()||!(bool)memo.GetMethod("TryGet",Flags).Invoke(cache,aa)||!(bool)memo.GetMethod("TryGet",Flags).Invoke(cache,bb)||(long)aa[1]!=-1L||(long)bb[1]!=17L)throw new Exception("Full-tick cache equality mismatch");
  Console.WriteLine("Two-slot bound, FIFO commit, cleared reuse, thread isolation, historical offsets, predecessor generation and full-tick cache collision passed");
 }
 static void Jit(Type owner){foreach(MethodInfo m in owner.GetMethods(Flags))if(m.DeclaringType==owner&&!m.ContainsGenericParameters)RuntimeHelpers.PrepareMethod(m.MethodHandle);foreach(Type child in owner.GetNestedTypes(Flags))Jit(child);}
 static void CorrectedWorkers(){
  Type controller=Game.GetType("CIM2SimulationParallel+Controller"),parallel=Game.GetType("CIM2SimulationParallel");
  object state=New(Game.GetType("GameState")),line=New(Game.GetType("LineData"));Set(state,"m_simulationTime",new DateTime(2013,6,5,8,0,0));Set(state,"m_frameTimeSpan",1000000);Set(state,"m_citizenSpeed",100);Set(line,"m_gameState",state);Set(line,"m_objectID",9U);Set(line,"m_active",true);Set(line,"m_complete",true);
  Type transport=Game.GetType("TransportPathSegment");object[] nodes=new object[200];
  for(int i=0;i<nodes.Length;i++){nodes[i]=New(transport);Set(nodes[i],"m_line",line);Set(nodes[i],"m_groupObject",line);Set(nodes[i],"m_stopIndex",i);Set(nodes[i],"m_length",10000U);Set(nodes[i],"m_startOffset",7000+i);Set(nodes[i],"m_connectedFrom",ArrayOf(Segment,i==0?new object[0]:new object[]{nodes[i-1]}));Set(nodes[i],"m_cLenFrom",i==0?new uint[0]:new uint[]{0});}
  Type stopType=Game.GetType("LineData+Stop");Array stops=Array.CreateInstance(stopType,201);
  for(int i=0;i<201;i++){object stop=New(stopType);Set(stop,"m_timeOffset",i*10000000L);if(i<200){Set(stop,"m_segment",nodes[i]);Set(nodes[i],"m_connectedTo",ArrayOf(Segment,i==199?new object[0]:new object[]{nodes[i+1]}));Set(nodes[i],"m_cLenTo",i==199?new uint[0]:new uint[]{0});}stops.SetValue(stop,i);}Set(line,"m_stops",stops);
  object manager=New(Game.GetType("TransportManager"));Set(manager,"m_firstLine",line);Set(state,"m_transportManager",manager);
  object service=MakeLine(127,new long[]{480,490,500});Set(line,"m_timeTables",Get(service,"m_timeTables"));
  object layer=Context(),c=Activator.CreateInstance(controller,Flags,null,new object[]{layer,2},null);Array workers=(Array)Get(c,"Workers");
  foreach(object worker in workers)worker.GetType().GetMethod("Start",Flags).Invoke(worker,null);
  try{
   for(int iteration=0;iteration<24;iteration++){
    object one=Request(nodes[0],nodes[199],123456789UL,-5001),two=Request(nodes[0],nodes[199],123456789UL,-17001);
    foreach(object action in new object[]{one,two})Arrival.GetMethod("Enroll",Flags).Invoke(null,new object[]{3,action,1,180,45});
    controller.GetMethod("Dispatch",Flags).Invoke(c,new object[]{one});controller.GetMethod("Dispatch",Flags).Invoke(c,new object[]{two});controller.GetMethod("Flush",Flags).Invoke(c,new object[]{true});
    if(iteration==0){
     // GameState.SimulationStep prepares the walking graph and wakes parked passengers before advancing the clock.
     Type walk=Game.GetType("CIM2WalkTiming");
     foreach(object action in new object[]{one,two})
      if(!(bool)Get(Get(action,"CIM2_TransitJob"),"WaitingForWalk") || (bool)Get(action,"m_ready"))
       throw new Exception("Worker did not park while its walk graph was pending");
     if(Get(layer,"m_queueFirst")!=null)throw new Exception("Parked worker unexpectedly busy-requeued");
     int frames=0;
     while(walk.GetMethod("GameWalkHandle",Flags).Invoke(null,new object[]{state})==null && frames<64){
      walk.GetMethod("Frame",Flags).Invoke(null,new object[]{state});
      Arrival.GetMethod("WakeWalkRequests",Flags).Invoke(null,new object[]{state});
      frames++;
     }
     if(walk.GetMethod("GameWalkHandle",Flags).Invoke(null,new object[]{state})==null)
      throw new Exception("Synthetic line did not publish its walk graph");
     foreach(object action in new object[]{one,two})
      if((bool)Get(Get(action,"CIM2_TransitJob"),"WaitingForWalk"))throw new Exception("Ready graph did not wake parked worker");
     Console.WriteLine("Both production workers parked, then woke through the simulation frame hooks after "+frames+" frames");
    }
    // The real layer drains requeued continuation batches on later turns.
    // A 200-node query now shares its pop budget with reverse guidance.
    for(int turn=0;turn<16&&(!(bool)Get(one,"m_ready")||!(bool)Get(two,"m_ready"));turn++){
     ArrayList batch=new ArrayList();object queued=Get(layer,"m_queueFirst");
     Set(layer,"m_queueFirst",null);Set(layer,"m_queueLast",null);
     while(queued!=null){object next=Get(queued,"m_next");Set(queued,"m_next",null);
      if(!Object.ReferenceEquals(queued,one)&&!Object.ReferenceEquals(queued,two))throw new Exception("Foreign continuation in owned layer queue");
      batch.Add(queued);queued=next;
     }
     if(batch.Count==0)throw new Exception("Corrected worker lost its continuation queue");
     foreach(object continuation in batch)controller.GetMethod("Dispatch",Flags).Invoke(c,new object[]{continuation});
     controller.GetMethod("Flush",Flags).Invoke(c,new object[]{true});
    }
    if(!(bool)Get(one,"m_ready") || !(bool)Get(two,"m_ready") || (uint)Get(one,"m_length")!=2005100U || (uint)Get(two,"m_length")!=2017100U)throw new Exception("Corrected workers shared request state or published wrong endpoints");
    if(Get(nodes[0],"m_tempPathNext")!=null || (int)Get(nodes[100],"m_startOffset")!=7100)throw new Exception("Corrected worker wrote graph scratch");
   }
   object cancelled=Request(nodes[0],nodes[199],123UL,-1);Arrival.GetMethod("Enroll",Flags).Invoke(null,new object[]{3,cancelled,1,180,45});Arrival.GetMethod("Cancel",Flags).Invoke(null,new object[]{cancelled});controller.GetMethod("Dispatch",Flags).Invoke(c,new object[]{cancelled});controller.GetMethod("Flush",Flags).Invoke(c,new object[]{true});
   if(!(bool)Get(cancelled,"m_ready") || Get(cancelled,"m_result")!=null)throw new Exception("Corrected cancellation published a path");
   object poolGate=Arrival.GetField("TimedPoolGate",Flags).GetValue(null);
   lock(poolGate){
    Queue pool=(Queue)Arrival.GetField("TimedWorkPool",Flags).GetValue(null);
    if(pool.Count==0||pool.Count>4)throw new Exception("Timed workspace pool was not reused or exceeded its bound");
    foreach(object workspace in pool){
     foreach(string name in new string[]{"Action","State","Bans","Best","UnknownTerminal","Topology","TopologyBuild"})if(Get(workspace,name)!=null)throw new Exception("Pooled workspace retained "+name);
     foreach(string name in new string[]{"Labels","Timing","Ends","Origins","Potentials"}){IDictionary values=Get(workspace,name) as IDictionary;if(values!=null&&values.Count!=0)throw new Exception("Pooled workspace retained graph keys in "+name);}
     foreach(string name in new string[]{"Labels","Potentials"}){object values=Get(workspace,name);if(values!=null&&!(values is IDictionary)){if((int)Get(values,"Count")!=0)throw new Exception("Pooled map not empty: "+name);foreach(object value in (IEnumerable)Get(values,"Entries"))if(value!=null)throw new Exception("Pooled map retained label: "+name);}}
     if((int)Get(workspace,"UsedLabels")!=0)throw new Exception("Pooled label cursor not cleared");
     foreach(object label in (IEnumerable)Get(workspace,"LabelStorage"))foreach(string name in new string[]{"Node","Next","Peer","FirstGroup"})if(Get(label,name)!=null)throw new Exception("Pooled label retained "+name);
    }
   }
   Console.WriteLine("Corrected actual worker threads: 48 shared-graph requests, own offsets, FIFO and cancellation; max_active="+parallel.GetField("maxActive",Flags).GetValue(null));
  }finally{controller.GetMethod("Finish",Flags).Invoke(c,null);}
 }
 public static int Main(string[] args){try{
  AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs request){string name=new AssemblyName(request.Name).Name;if(name=="Assembly-CSharp")return Game;string path=System.IO.Path.Combine(args[1],name+".dll");return System.IO.File.Exists(path)?Assembly.LoadFrom(path):null;};
  Assembly.LoadFrom(System.IO.Path.Combine(args[1],"UnityEngine.dll"));Game=Assembly.LoadFile(System.IO.Path.GetFullPath(args[0]));Segment=Game.GetType("PathManager+Segment");Action=Game.GetType("PathManager+PathFindAction");Item=Game.GetType("PathManager+PathFindAction+SegmentItem");Layer=Game.GetType("PathManager+Layer");Arrival=Game.GetType("CIM2ArrivalMargin");
  foreach(string name in new string[]{"CIM2SimulationParallel","CIM2SimulationWindow","CIM2SimulationReach"})Jit(Game.GetType(name));
  Kernels();Windows();Pool();Scheduler();CorrectedWorkers();Console.WriteLine("Simulation optimization CLR harness passed ("+(IntPtr.Size*8)+" bit)");return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
