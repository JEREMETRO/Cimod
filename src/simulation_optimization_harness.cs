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
    MethodInfo method=Action.GetMethod(name,Flags);if(method==null)continue;
    Set(nodes[0],"m_startOffset",offset);object actual=Request(nodes[0],nodes[9],seed,offset);method.Invoke(actual,new object[]{layer,null});Equal(expected,actual,name);compared++;
   }
  }
  Console.WriteLine("Original vs installed kernels: "+compared+" exact path identity/length/final RNG comparisons");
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
 static object PendingWork(object c,object worker,object layer){
  object state=New(Game.GetType("GameState")),action=New(Action);
  object job=Activator.CreateInstance(Game.GetType("CIM2ArrivalMargin+TransitJob"),true);
  Set(action,"CIM2_TransitJob",job);Set(job,"State",state);Set(job,"Action",action);
  Set(job,"Layer",layer);Set(job,"Cancelled",1);
  object pool=Get(c,"free"),work=pool.GetType().GetMethod("Pop").Invoke(pool,null);
  Set(work,"Job",job);Set(work,"Epoch",Get(c,"Epoch"));Set(work,"Done",false);
  Set(worker,"Assigned",work);
  return action;
 }
 static void DefaultParallel(){
  Type parallel=Game.GetType("CIM2SimulationParallel"),walk=Game.GetType("CIM2WalkTiming");
  string key="CIM2_SIM_TIMED_WORKERS",prior=Environment.GetEnvironmentVariable(key);
  MethodInfo enabled=parallel.GetMethod("Enabled",Flags);
  try{
   Environment.SetEnvironmentVariable(key,null);
   if(!(bool)enabled.Invoke(null,null))throw new Exception("Ordinary optimized launches leave the passenger worker pool off");
   Environment.SetEnvironmentVariable(key,"0");
   if((bool)enabled.Invoke(null,null))throw new Exception("The serial comparison did not disable workers");
  }finally{Environment.SetEnvironmentVariable(key,prior);}
  MethodInfo budget=walk.GetMethod("RuntimeBudgetFor",Flags),timed=walk.GetMethod("TimedLimitFor",Flags);
  if(budget==null || timed==null)throw new Exception("The installed runtime omits the CPU reservation policy");
  for(int cpu=1;cpu<=128;cpu++){
   int total=(int)budget.Invoke(null,new object[]{cpu});
   int seats=(int)timed.Invoke(null,new object[]{total});
   if(total<0 || total>cpu/2 || seats<0 || seats>total ||
      (cpu>=4 && seats<1) || (cpu>=8 && seats<2) || (cpu>=6 && total-seats<2))
    throw new Exception("Insufficient or excessive live reservations on "+cpu+" processors");
  }
  Type ctl=parallel.GetNestedType("Controller",BindingFlags.NonPublic);
  object layer=Context(),c=Activator.CreateInstance(ctl,Flags,null,new object[]{layer,1},null);
  object slot=((Array)Get(c,"Workers")).GetValue(0);
  PendingWork(c,slot,layer);
  object job=Activator.CreateInstance(Game.GetType("CIM2ArrivalMargin+TransitJob"),true);
  Set(job,"Action",New(Action)); Set(job,"Layer",layer);
  Exception failure=null;
  bool accepted=true;
  var caller=new System.Threading.Thread(delegate(){
   try{accepted=(bool)ctl.GetMethod("Dispatch",Flags).Invoke(c,new object[]{job});}
   catch(Exception e){failure=e;}
  });
  caller.IsBackground=true;
  try{
   caller.Start();
   if(!caller.Join(1000))throw new Exception("Queue owner waited for a saturated worker instead of making progress locally");
   if(failure!=null)throw failure;
   if(accepted || Get(slot,"Assigned")==null)throw new Exception("An occupied slot was reused");
  }finally{
   Set(Get(slot,"Assigned"),"Done",true);
   ((System.Threading.AutoResetEvent)Get(c,"Changed")).Set();
   caller.Join(3000);
   ctl.GetMethod("Finish",Flags).Invoke(c,null);
  }
  Console.WriteLine("Default workers, CPU budgets 1-128 and nonblocking admission passed");
 }
 static void Scheduler(){
  Type parallel=Game.GetType("CIM2SimulationParallel"),controller=Game.GetType("CIM2SimulationParallel+Controller");
  object layer=Context(),c=Activator.CreateInstance(controller,Flags,null,new object[]{layer,2},null);
  Array workers=(Array)Get(c,"Workers");object first=workers.GetValue(0),second=workers.GetValue(1);
  try{
   object one=PendingWork(c,first,layer);long tick=System.Diagnostics.Stopwatch.Frequency;
   MethodInfo observe=controller.GetMethod("ObservePressure",Flags),collect=controller.GetMethod("Collect",Flags);
   observe.Invoke(c,new object[]{tick,true});observe.Invoke(c,new object[]{tick+Math.Max(1,tick/100),true});
   if((int)Get(c,"Target")!=2)throw new Exception("A blocked burst below one sample window did not increase concurrency");
   observe.Invoke(c,new object[]{tick+Math.Max(2,tick/90),false});
   object two=PendingWork(c,second,layer);
   if(!(bool)controller.GetMethod("Owns",Flags).Invoke(c,new object[]{two}))throw new Exception("Worker ownership missing");
   Set(Get(second,"Assigned"),"Done",true);collect.Invoke(c,null);
   if(Get(second,"Assigned")!=null || (bool)Get(two,"m_ready"))throw new Exception("Completed work retained its compute slot or published from a worker");
   object three=PendingWork(c,second,layer);
   controller.GetMethod("Flush",Flags).Invoke(c,new object[]{false});
   if((bool)Get(one,"m_ready") || !(bool)Get(two,"m_ready") || (bool)Get(three,"m_ready"))throw new Exception("Slow head blocked independent publication");
   observe.Invoke(c,new object[]{tick*3,false});
   if((int)Get(c,"Target")!=1 || Get(second,"Assigned")==null)throw new Exception("Reduced concurrency lost active work");
   Set(Get(first,"Assigned"),"Done",true);Set(Get(second,"Assigned"),"Done",true);
   controller.GetMethod("Flush",Flags).Invoke(c,new object[]{true});
   if(!(bool)Get(one,"m_ready") || !(bool)Get(three,"m_ready") || (bool)controller.GetMethod("HasWork",Flags).Invoke(c,null))throw new Exception("Completed work was lost during the fence");
  }finally{controller.GetMethod("Finish",Flags).Invoke(c,null);}
  parallel.GetField("committed",Flags).SetValue(null,0L);
  Console.WriteLine("Bounded scale up/down, detached completion slots and independent publication passed");
 }
 static void StartupFallback(){
  Type parallel=Game.GetType("CIM2SimulationParallel"),nativeAction=Game.GetType("PathManager+Action");
  MethodInfo thread=Layer.GetMethod("ThreadFunction",Flags),add=Layer.GetMethod("AddAction",Flags);
  FieldInfo fault=parallel.GetField("startupFailureAt",Flags),failures=parallel.GetField("startupFailures",Flags);
  string prior=Environment.GetEnvironmentVariable("CIM2_SIM_TIMED_WORKERS");
  Environment.SetEnvironmentVariable("CIM2_SIM_TIMED_WORKERS","1");
  try{
   int limit=(int)parallel.GetField("workerLimit",Flags).GetValue(null);
   for(int slot=0;slot<Math.Min(2,limit);slot++){
    object layer=Context(),ordinary=New(nativeAction),fence=New(nativeAction);
    Set(layer,"CIM2_ParallelIndex",3);
    add.Invoke(layer,new object[]{ordinary});add.Invoke(layer,new object[]{fence});
    long before=(long)failures.GetValue(null);fault.SetValue(null,slot);
    Exception error=null;
    var owner=new System.Threading.Thread(delegate(){try{thread.Invoke(layer,null);}catch(Exception e){error=e;}});
    owner.IsBackground=true;owner.Start();
    try{
     Await(delegate{return (bool)Get(ordinary,"m_ready") && (bool)Get(fence,"m_ready");},"Startup failure stranded the original layer queue");
     if((long)failures.GetValue(null)!=before+1 || Get(layer,"CIM2_ParallelController")!=null ||
        (int)parallel.GetField("residentWorkers",Flags).GetValue(null)!=0)
      throw new Exception("Fallback did not close all started workers before native publication");
    }finally{
     object gate=Get(layer,"m_queueLock");
     lock(gate){Set(layer,"m_destroyed",true);System.Threading.Monitor.PulseAll(gate);}
     if(!owner.Join(5000))throw new Exception("Native fallback did not stop");
    }
    if(error!=null)throw error;
   }
  }finally{
   fault.SetValue(null,-1);parallel.GetField("failed",Flags).SetValue(null,false);
   Environment.SetEnvironmentVariable("CIM2_SIM_TIMED_WORKERS",prior);
  }
  Console.WriteLine("Injected startup failure restored the original native layer and drained queued actions");
 }
 static void SerialMemo(){
  Type key=Game.GetType("CIM2SimulationWindow+BoardKey"),memo=Game.GetType("CIM2SimulationWindow+LineMemo");object cache=Activator.CreateInstance(memo,true);long t=123456789012345L;
  object ka=Activator.CreateInstance(key,new object[]{3,t}),kb=Activator.CreateInstance(key,new object[]{3,t^0x100000001L});memo.GetMethod("Store",Flags).Invoke(cache,new object[]{ka,-1L});memo.GetMethod("Store",Flags).Invoke(cache,new object[]{kb,17L});
  object[] aa=new object[]{ka,0L},bb=new object[]{kb,0L};if(ka.GetHashCode()!=kb.GetHashCode()||!(bool)memo.GetMethod("TryGet",Flags).Invoke(cache,aa)||!(bool)memo.GetMethod("TryGet",Flags).Invoke(cache,bb)||(long)aa[1]!=-1L||(long)bb[1]!=17L)throw new Exception("Full-tick cache equality mismatch");
  for(int i=2;i<=512;i++)memo.GetMethod("Store",Flags).Invoke(cache,new object[]{Activator.CreateInstance(key,new object[]{4,t+i}),(long)i});
  if((bool)memo.GetMethod("TryGet",Flags).Invoke(cache,aa))throw new Exception("Memo eviction mismatch");
  object a=New(Action),job=Activator.CreateInstance(Game.GetType("CIM2ArrivalMargin+TransitJob"),true);
  Set(a,"CIM2_TransitJob",job);
  object line=MakeLine(127,new long[]{480,490,500});
  Type stop=Game.GetType("LineData+Stop");Set(line,"m_stops",ArrayOf(stop,new object[]{New(stop),New(stop)}));
  long when=new DateTime(2013,6,5,7,55,0).Ticks;
  foreach(long tick in new long[]{when,when+1,when,when+10000000000L}){
   long expected=(long)Arrival.GetMethod("NextBoard",Flags).Invoke(null,new object[]{line,1,tick,180,45});
   long actual=(long)Arrival.GetMethod("BoardFor",Flags).Invoke(null,new object[]{a,line,1,tick,180,45});
   if(tick==when && expected<0)throw new Exception("Expected valid service");
   if(expected!=actual)throw new Exception("Serial boarding differs");
  }
  if(((IDictionary)Get(job,"BoardMemo"))[line].GetType()!=memo)throw new Exception("Memo not active");
 }
 static void Jit(Type owner){foreach(MethodInfo m in owner.GetMethods(Flags))if(m.DeclaringType==owner&&!m.ContainsGenericParameters)RuntimeHelpers.PrepareMethod(m.MethodHandle);foreach(Type child in owner.GetNestedTypes(Flags))Jit(child);}
 static void WalkingStartup(){
  Type walk=Game.GetType("CIM2WalkTiming"),managerType=Game.GetType("PathManager");
  object state=New(Game.GetType("GameState")),manager=New(managerType);
  object road=Context(),transit=Context();
  Set(manager,"m_layers",ArrayOf(Layer,new object[]{Context(),Context(),road,transit}));
  Set(state,"m_pathManager",manager);Set(state,"m_transportManager",New(Game.GetType("TransportManager")));
  MethodInfo begin=walk.GetMethod("BeginBeforeGameStart",Flags),prime=walk.GetMethod("PrimeBeforeGameStart",Flags),
             current=walk.GetMethod("GameWalkHandle",Flags),finish=walk.GetMethod("LayerStopped",Flags),
             counters=walk.GetMethod("GetWalkPreparationDiagnostics",Flags);
  long[] initial=(long[])counters.Invoke(null,null);
  begin.Invoke(null,new object[]{state});
  object roadFence=Get(road,"m_queueFirst"),transitFence=Get(transit,"m_queueFirst");
  if(roadFence==null || transitFence==null || !(bool)Get(transit,"CIM2_TransitLayer"))throw new Exception("Missing native warm-up fences");
  prime.Invoke(null,new object[]{state});
  if(current.Invoke(null,new object[]{state})!=null)throw new Exception("Published walking before the native fences completed");
  roadFence.GetType().GetMethod("Execute",Flags).Invoke(roadFence,new object[]{road});
  transitFence.GetType().GetMethod("Execute",Flags).Invoke(transitFence,new object[]{transit});
  // The real loader polls once per frame. A cold JIT can spend the entire
  // first frame constructing the topology even for the empty test world.
  MethodInfo advance=walk.GetMethod("AdvanceBeforeGameStart",Flags);
  var deadline=System.Diagnostics.Stopwatch.StartNew();
  while(!(bool)advance.Invoke(null,new object[]{state})){
   if(deadline.ElapsedMilliseconds>5000)throw new Exception("Empty world loader did not finish");
   System.Threading.Thread.Sleep(1);
  }
  long[] final=(long[])counters.Invoke(null,null);
  if(current.Invoke(null,new object[]{state})==null || final[0]!=initial[0]+1 || final[1]!=initial[1]+1 ||
     final[2]!=initial[2]+1 || final[8]<=initial[8])throw new Exception("Empty world did not publish after loader completion: "+String.Join(",",Array.ConvertAll(final,n=>n.ToString())));
  finish.Invoke(null,new object[]{manager});
  if(current.Invoke(null,new object[]{state})!=null)throw new Exception("Stopped path layer retained the old world");
  Set(road,"m_queueFirst",null);Set(road,"m_queueLast",null);Set(transit,"m_queueFirst",null);Set(transit,"m_queueLast",null);
  begin.Invoke(null,new object[]{state});finish.Invoke(null,new object[]{manager});
  if(walk.GetField("queuedWarmStart",Flags).GetValue(null)!=null)throw new Exception("Stopped layer retained an unused startup marker");
  FieldInfo multiplayer=Field(Game.GetType("SessionData"),"m_multiPlayer");
  object previous=multiplayer.GetValue(null);
  Set(road,"m_queueFirst",null);Set(road,"m_queueLast",null);Set(transit,"m_queueFirst",null);Set(transit,"m_queueLast",null);
  try{
   multiplayer.SetValue(null,true);begin.Invoke(null,new object[]{state});
   if(Get(road,"m_queueFirst")!=null || Get(transit,"m_queueFirst")!=null)throw new Exception("Multiplayer used the optional startup path");
  }finally{multiplayer.SetValue(null,previous);}
  Console.WriteLine("Walking startup honors both native fences, world retirement and multiplayer");
 }
 static void CorrectedWorkers(){
  Type parallel=Game.GetType("CIM2SimulationParallel");
  object state=New(Game.GetType("GameState")),line=New(Game.GetType("LineData"));Set(state,"m_simulationTime",new DateTime(2013,6,5,8,0,0));Set(state,"m_frameTimeSpan",1000000);Set(state,"m_citizenSpeed",100);Set(line,"m_gameState",state);Set(line,"m_objectID",9U);Set(line,"m_active",true);Set(line,"m_complete",true);
  Type transport=Game.GetType("TransportPathSegment");object[] nodes=new object[200];
  for(int i=0;i<nodes.Length;i++){nodes[i]=New(transport);Set(nodes[i],"m_line",line);Set(nodes[i],"m_groupObject",line);Set(nodes[i],"m_stopIndex",i);Set(nodes[i],"m_length",10000U);Set(nodes[i],"m_startOffset",7000+i);Set(nodes[i],"m_connectedFrom",ArrayOf(Segment,i==0?new object[0]:new object[]{nodes[i-1]}));Set(nodes[i],"m_cLenFrom",i==0?new uint[0]:new uint[]{0});}
  Type stopType=Game.GetType("LineData+Stop");Array stops=Array.CreateInstance(stopType,201);
  for(int i=0;i<201;i++){object stop=New(stopType);Set(stop,"m_timeOffset",i*10000000L);if(i<200){Set(stop,"m_segment",nodes[i]);Set(nodes[i],"m_connectedTo",ArrayOf(Segment,i==199?new object[0]:new object[]{nodes[i+1]}));Set(nodes[i],"m_cLenTo",i==199?new uint[0]:new uint[]{0});}stops.SetValue(stop,i);}Set(line,"m_stops",stops);
  object manager=New(Game.GetType("TransportManager"));Set(manager,"m_firstLine",line);Set(state,"m_transportManager",manager);
  object service=MakeLine(127,new long[]{480,490,500});Set(line,"m_timeTables",Get(service,"m_timeTables"));
  object layer=Context();Exception workerError=null;
  Type nativeAction=Game.GetType("PathManager+Action"),walk=Game.GetType("CIM2WalkTiming");
  MethodInfo run=parallel.GetMethod("TryRun",Flags),add=Layer.GetMethod("AddAction",Flags);
  System.Threading.Thread owner=new System.Threading.Thread(delegate(){try{run.Invoke(null,new object[]{layer});}catch(Exception e){workerError=e;}});
  owner.IsBackground=true;owner.Start();
  try{
   for(int iteration=0;iteration<24;iteration++){
    object one=Request(nodes[0],nodes[199],123456789UL,-5001),two=Request(nodes[0],nodes[199],123456789UL,-17001);
    lock(Get(layer,"m_queueLock")){
     foreach(object action in new object[]{one,two}){
      Arrival.GetMethod("Enroll",Flags).Invoke(null,new object[]{3,action,1,180,45});
      add.Invoke(layer,new object[]{action});
     }
    }
    if(iteration==0){
     Await(delegate{return (bool)Get(Get(one,"CIM2_TransitJob"),"WaitingForWalk") && (bool)Get(Get(two,"CIM2_TransitJob"),"WaitingForWalk");},"Layer3 did not park the pair for walk preparation");
     if(Get(layer,"m_queueFirst")!=null)throw new Exception("Parked job unexpectedly busy-requeued");
     for(int frames=0;frames<64;frames++){
      walk.GetMethod("Frame",Flags).Invoke(null,new object[]{state});
      Arrival.GetMethod("WakeWalkRequests",Flags).Invoke(null,new object[]{state});
      if(walk.GetMethod("GameWalkHandle",Flags).Invoke(null,new object[]{state})!=null)break;
     }
    }
    object fence=New(nativeAction);add.Invoke(layer,new object[]{fence});
    Await(delegate{return (bool)Get(fence,"m_ready");},"Native readiness fence did not return");
    Await(delegate{return (bool)Get(one,"m_ready") && (bool)Get(two,"m_ready");},"Timed request did not publish");
    if((uint)Get(one,"m_length")!=2005100U || (uint)Get(two,"m_length")!=2017100U)throw new Exception("Workers shared request state or published wrong endpoints");
    if(Get(nodes[0],"m_tempPathNext")!=null || (int)Get(nodes[100],"m_startOffset")!=7100)throw new Exception("Timed workers wrote native graph scratch");
   }
   object cancelled=Request(nodes[0],nodes[199],123UL,-1);
   Arrival.GetMethod("Enroll",Flags).Invoke(null,new object[]{3,cancelled,1,180,45});
   Arrival.GetMethod("Cancel",Flags).Invoke(null,new object[]{cancelled});add.Invoke(layer,new object[]{cancelled});
   Await(delegate{return (bool)Get(cancelled,"m_ready");},"Cancellation did not publish");
   if(Get(cancelled,"m_result")!=null)throw new Exception("Cancellation published a path");
   if((long)parallel.GetField("dispatched",Flags).GetValue(null)==0 || (long)parallel.GetField("barriers",Flags).GetValue(null)==0)
    throw new Exception("Fixture did not exercise dispatch and a native fence");
   FieldInfo dispatched=parallel.GetField("dispatched",Flags),inline=parallel.GetField("inlineSlices",Flags);
   long workerBefore=(long)dispatched.GetValue(null),inlineBefore=(long)inline.GetValue(null);
   object alone=Request(nodes[0],nodes[199],123456789UL,-5001);
   Arrival.GetMethod("Enroll",Flags).Invoke(null,new object[]{3,alone,1,180,45});add.Invoke(layer,new object[]{alone});
   Await(delegate{return (bool)Get(alone,"m_ready");},"Light-load request did not publish");
   if((long)dispatched.GetValue(null)!=workerBefore || (long)inline.GetValue(null)<=inlineBefore ||
      (uint)Get(alone,"m_length")!=2005100U)throw new Exception("Light-load search did not use the unchanged inline calculation");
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
   Console.WriteLine("48 native queued requests, preserved offsets, native barriers and cancellation; max_active="+parallel.GetField("maxActive",Flags).GetValue(null));
  }finally{
   parallel.GetMethod("Stop",Flags).Invoke(null,new object[]{layer});
   if(!owner.Join(5000))throw new Exception("Layer coordinator did not stop");
  }
  if(workerError!=null)throw workerError;
 }
 delegate bool FixtureCondition();
 static void Await(FixtureCondition condition,string message){
  DateTime limit=DateTime.UtcNow.AddSeconds(5);
  while(!condition()){
   if(DateTime.UtcNow>=limit)throw new Exception(message);
   System.Threading.Thread.Sleep(1);
  }
 }
 public static int Main(string[] args){try{
  AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs request){string name=new AssemblyName(request.Name).Name;if(name=="Assembly-CSharp")return Game;string path=System.IO.Path.Combine(args[1],name+".dll");return System.IO.File.Exists(path)?Assembly.LoadFrom(path):null;};
  Assembly.LoadFrom(System.IO.Path.Combine(args[1],"UnityEngine.dll"));Game=Assembly.LoadFile(System.IO.Path.GetFullPath(args[0]));Segment=Game.GetType("PathManager+Segment");Action=Game.GetType("PathManager+PathFindAction");Item=Game.GetType("PathManager+PathFindAction+SegmentItem");Layer=Game.GetType("PathManager+Layer");Arrival=Game.GetType("CIM2ArrivalMargin");
  foreach(string name in new string[]{"CIM2SimulationWindow","CIM2SimulationReach"})Jit(Game.GetType(name));
  Kernels();Windows();Pool();SerialMemo();
  Type legacy=Game.GetType("CIM2SimulationParallel");if(legacy!=null){Jit(legacy);DefaultParallel();StartupFallback();Scheduler();WalkingStartup();CorrectedWorkers();}
  Console.WriteLine("Simulation optimization CLR harness passed ("+(IntPtr.Size*8)+" bit)");return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
