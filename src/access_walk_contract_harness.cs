using System;
using System.Reflection;
using System.Runtime.Serialization;

// Test executable only. When testing templates separately, supply Walk.dll and Arrival.dll after Managed.
public static class AccessWalkContractHarness {
 static readonly BindingFlags F=BindingFlags.Static|BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
 static Assembly game;
 static Type walk,arrival;
 static void Check(bool ok,string message){if(!ok)throw new Exception(message);}
 static object New(string type){return FormatterServices.GetUninitializedObject(game.GetType(type,true));}
 static MethodInfo AccessFactory(Type driver){
  Type end=driver.GetNestedType("End",F);
  var method=driver.GetMethod("AccessTicket",F,null,new Type[]{end,end,typeof(ulong),typeof(bool)},null);
  Check(method!=null,"Missing four-argument endpoint ticket");return method;
 }
 static FieldInfo Field(object obj,string name){for(Type t=obj.GetType();t!=null;t=t.BaseType){var f=t.GetField(name,F);if(f!=null)return f;}throw new Exception(name);}
 static void Set(object obj,string field,object value){Field(obj,field).SetValue(obj,value);}
 static object Call(Type t,string method,params object[] args){var m=t.GetMethod(method,F);Check(m!=null,"Missing "+t.Name+"."+method);return m.Invoke(null,args);}
 static object NewWorld(){
  var state=New("GameState");Set(state,"m_transportManager",New("TransportManager"));
  Set(state,"m_frameTimeSpan",300000);Set(state,"m_citizenSpeed",100);return state;
 }
 static object Building(object state){var b=New("BuildingData");Set(b,"m_gameState",state);Set(b,"m_prefabObject",New("BuildingObject"));return b;}
 static object Action(){
  var a=New("PathManager+PathFindAction");foreach(string n in new[]{"m_startSegments","m_endSegments"})
   Set(a,n,Array.CreateInstance(Field(a,n).FieldType.GetElementType(),0));return a;
 }
 static object PendingHeapRequest(long order){
  var binding=FormatterServices.GetUninitializedObject(walk.GetNestedType("AccessBinding",F));
  var request=FormatterServices.GetUninitializedObject(walk.GetNestedType("AccessRequest",F));
  Set(binding,"QueueOrder",order);Set(request,"Binding",binding);Set(request,"PendingIndex",-1);
  return request;
 }
 static void PendingHeapOrder(){
  const int count=769;
  var requests=new object[count+1];
  var heap=(System.Collections.IList)walk.GetField("pendingAccess",F).GetValue(null);
  Check(heap.Count==0,"Pending heap fixture must start empty");
  for(int order=count;order>0;order--){
   requests[order]=PendingHeapRequest(order);Call(walk,"AddPending",requests[order]);
  }
  for(int order=3;order<count;order+=3){
   var retired=requests[order];Call(walk,"RemovePending",retired);
   Check((int)Field(retired,"PendingIndex").GetValue(retired)==-1,"Retired request retained heap index");
   var replacement=PendingHeapRequest(order);requests[order]=replacement;Call(walk,"AddPending",replacement);
   // Simulate a stale reference to the slot now held by the newer generation.
   Set(retired,"PendingIndex",Field(replacement,"PendingIndex").GetValue(replacement));
   Call(walk,"RemovePending",retired);
   Check(heap.Count==count,"Closing a stale request removed its replacement");
  }
  for(int order=1;order<=count;order++){
   Check(Object.ReferenceEquals(heap[0],requests[order]),"Pending requests lost their original order");
   Call(walk,"RemovePending",requests[order]);
   Check(heap.Count==count-order,"Pending heap count diverged while draining");
  }
 }
 static void SynchronousAccessBudget(object state){
  var driverType=walk.GetNestedType("NativeLayerWalkDriver",F);
  var driver=FormatterServices.GetUninitializedObject(driverType);
  var end=FormatterServices.GetUninitializedObject(driverType.GetNestedType("End",F));
  var door=Field(end,"Door").GetValue(end);Set(door,"x",1024);Set(end,"Door",door);Set(end,"HasDoor",true);
  var factory=AccessFactory(driverType);
  var ticket=factory.Invoke(driver,new object[]{end,end,1337UL,false});
  var offline=factory.Invoke(driver,new object[]{end,end,1337UL,true});
  var transfer=driverType.GetMethod("Submit",F).Invoke(driver,new object[]{0});
  Check((bool)Field(ticket,"BlockAccess").GetValue(ticket) && !(bool)Field(offline,"BlockAccess").GetValue(offline) && !(bool)Field(transfer,"BlockAccess").GetValue(transfer),"Clock blocks must apply only to game access");
  var pointList=(System.Collections.IList)Activator.CreateInstance(Field(offline,"Points").FieldType);
  Set(ticket,"Points",pointList);Set(ticket,"Phase",6);
  var walker=New("CharacterData");Set(walker,"m_atDestination",true);Set(ticket,"Walker",walker);
  var advance=driverType.GetMethod("Advance",F);
  object[] step={ticket,256,0,0U};
  Set(driver,"deadline",0L);
  Check(advance.Invoke(driver,step).ToString()=="Integrating" && pointList.Count==0,"Expired visit appended the terminal door");
  Set(driver,"deadline",Int64.MaxValue);
  for(int i=0;i<2;i++){
   Check(advance.Invoke(driver,step).ToString()=="Reached" && (int)step[2]==0 && (uint)step[3]==1024U,"Terminal door distance or waypoint count changed");
   Check(pointList.Count==1,"Terminal door was added more than once");
  }
 }
 static void Timing(object state,bool split){
  // Separate Arrival template uses fixture GameState. Installed assemblies use the actual world.
  if(split){state=FormatterServices.GetUninitializedObject(arrival.Assembly.GetType("GameState"));Set(state,"m_frameTimeSpan",300000);Set(state,"m_citizenSpeed",100);}
  var direct=(long)Call(arrival,"TimingWalk",250L*1024,state);
  var measured=(long)Call(arrival,"TimingWalk",4030L*1024,state);
  Console.WriteLine("Controlled 250m vs 4030m at n7 speed: "+direct/600000000.0+" vs "+measured/600000000.0+" min");
  Check(direct==2400000000L && measured==38688000000L,"Controlled walking durations differ");
 }
 static Array Items(Type type,params object[] values){var r=Array.CreateInstance(type,values.Length);for(int i=0;i<values.Length;i++)r.SetValue(values[i],i);return r;}
 static void BoardWindow(){
  var assembly=arrival.Assembly;
  var line=FormatterServices.GetUninitializedObject(assembly.GetType("LineData"));
  var row=assembly.GetType("LineData+TimeTableRow");var table=assembly.GetType("LineData+TimeTable");
  var stop=assembly.GetType("LineData+Stop");
  object tt=FormatterServices.GetUninitializedObject(table);Set(tt,"m_activeDays",127);
  object[] rows=new object[8];const long minute=600000000;
  for(int i=0;i<rows.Length;i++){rows[i]=FormatterServices.GetUninitializedObject(row);Set(rows[i],"m_departure",(12*60L+10L+i*10L)*minute);}
  Set(tt,"m_rows",Items(row,rows));Set(line,"m_timeTables",Items(table,tt));
  Set(line,"m_stops",Items(stop,FormatterServices.GetUninitializedObject(stop)));
  long noon=new DateTime(2013,6,18,12,0,0).Ticks;
  long first=(long)Call(arrival,"NextBoard",line,0,noon+4*minute,180,30);
  long later=(long)Call(arrival,"NextBoard",line,0,noon+38688000000L,180,30);
  Check(first==noon+10*minute && later==noon+70*minute,"Physical ingress should miss 12:10 and board 13:10");
  long afterWait=(long)Call(arrival,"NextBoard",line,0,noon+21*minute,180,30);
  long nearLast=(long)Call(arrival,"NextBoard",line,0,noon+65*minute,180,30);
  long afterLast=(long)Call(arrival,"NextBoard",line,0,noon+80*minute,180,30);
  long noOriginalService=(long)Call(arrival,"NextBoard",line,0,noon-45*minute,180,30);
  Check(afterWait==noon+30*minute && nearLast==noon+70*minute && afterLast<0 && noOriginalService<0,
        "Later readiness did not revalidate crossing the first or last service window");
 }
 static void ResolvedOffsets(object state){
  // Isolate the publication boundary from terrain probing. Real-city tests populate these measurements through layer 2.
  var h=Call(walk,"BeginOfflineWalkTiming",state);var action=Action();var b=Building(state);
  var r=Call(walk,"BeginOfflineAccessWalk",h,action,b,b,0,1337UL);
  var ready=FormatterServices.GetUninitializedObject(walk.GetNestedType("Measurement",F));Set(ready,"Status",1);Set(ready,"Length",4030U*1024);
  var exhausted=FormatterServices.GetUninitializedObject(ready.GetType());Set(exhausted,"Status",4);
  var node=New("TransportPathSegment");var blocked=New("TransportPathSegment");
  var item=FormatterServices.GetUninitializedObject(game.GetType("PathManager+PathFindAction+SegmentItem"));
  Set(item,"m_segment",node);var add=r.GetType().GetMethod("AddMeasured",F);
  add.Invoke(r,new object[]{true,node,item,ready});add.Invoke(r,new object[]{false,node,item,ready});
  Set(item,"m_segment",blocked);add.Invoke(r,new object[]{false,blocked,item,exhausted});
  Check((int)Call(walk,"StepOfflineAccessWalk",r,32,100000)==1,"Could not publish measured view");
  object[] view={h,r,action,null,null};Check((int)Call(walk,"AccessView",view)==1,"Measured view missing");
  var starts=(Array)view[3];var ends=(Array)view[4];int twice=2*4030*1024;
  Check(starts.Length==1 && ends.Length==1 && (int)Field(starts.GetValue(0),"m_offset").GetValue(starts.GetValue(0))==-1-twice &&
    (int)Field(ends.GetValue(0),"m_offset").GetValue(ends.GetValue(0))==twice,"Measured start/end encoding or certified disconnection differs");
  object[] trace={r,false,blocked,(uint)0,null};
  Check((int)Call(walk,"GetAccessWalkTrace",trace)==6,"Certified exhaustion lost");
  trace[2]=New("TransportPathSegment");Check((int)Call(walk,"GetAccessWalkTrace",trace)==4,"Non-candidate confused with exhausted endpoint");
  var position=Field(b,"m_position").GetValue(b);Set(position,"x",123);Set(b,"m_position",position);
  Check((int)Call(walk,"AccessView",view)==2,"Moved building reused stale offsets");
  Call(walk,"EndOfflineAccessWalk",r);Call(walk,"EndOfflineWalkTiming",h);
 }
 static void BuildingAnchorReuse(object state){
  var handle=Call(walk,"BeginOfflineWalkTiming",state);
  var line=New("LineData");Set(line,"m_gameState",state);
  var stops=Array.CreateInstance(game.GetType("LineData+Stop"),3);
  var itemType=game.GetType("PathManager+PathFindAction+SegmentItem");
  var candidates=Array.CreateInstance(itemType,2);
  for(int i=0;i<stops.Length;i++){
   var stop=New("LineData+Stop");Set(stop,"m_stop",New("StopData"));stops.SetValue(stop,i);
   if(i==candidates.Length)continue;
   var leg=New("TransportPathSegment");Set(leg,"m_line",line);Set(leg,"m_stopIndex",i);
   Set(stop,"m_segment",leg);stops.SetValue(stop,i);
   var item=Activator.CreateInstance(itemType);Set(item,"m_segment",leg);candidates.SetValue(item,i);
  }
  Set(line,"m_stops",stops);
  var probes=walk.GetNestedType("NativeLayerWalkDriver",F).GetField("FixtureBuildingProbes",F);
  var home=Building(state);var destination=Building(state);
  for(int i=1;i<=2;i++){
   var action=Action();Set(action,"m_startSegments",candidates);Set(action,"m_endSegments",candidates);
   var request=Call(walk,"BeginOfflineAccessWalk",handle,action,home,destination,0,1337UL);
   Check((int)Call(walk,"StepOfflineAccessWalk",request,32,1000000)==1,"Missing anchors prevented completion");
   Check((int)probes.GetValue(null)==2*i,"Repeated building probe in one request, or a probe shared across requests");
   object[] view={handle,request,action,null,null};
   Check((int)Call(walk,"AccessView",view)==1 && ((Array)view[3]).Length==0 &&
    ((Array)view[4]).Length==2,"Missing anchors changed access eligibility");
   foreach(object item in candidates){
    var leg=Field(item,"m_segment").GetValue(item);
    object[] start={request,true,leg,0,0,0L,null};object[] end={request,false,leg,0,0,0L,null};
    Check((int)Call(walk,"GetAccessSegmentV4",start)==9 && (int)start[4]==1 &&
     (int)Call(walk,"GetAccessSegmentV4",end)==1 && (int)end[3]==2 && (int)end[4]==1,
     "Missing anchor status or reason changed");
   }
   Call(walk,"EndOfflineAccessWalk",request);
  }
  Call(walk,"EndOfflineWalkTiming",handle);
 }
 static void GameWake(object state){
  var a=Action();var b=Building(state);Call(walk,"BindAccessEndpoints",a,b,b,0,1337UL);
  object h=null;for(int i=0;i<64 && h==null;i++){Call(walk,"Frame",state);h=Call(walk,"GameWalkHandle",state);}
  object[] view={h,a,null,null};Check((int)Call(walk,"GameAccessView",view)==0,"Cold game request did not park");
  object[] notification={state,false};
  Check(Call(walk,"TakeWake",notification)==null,"Game request woke before measurement");
  for(int n=0;n<40;n++){
   Call(walk,"Frame",state);
   object w=Call(walk,"TakeWake",notification);
   if(w!=null){Check(Object.ReferenceEquals(w,a) && (bool)notification[1],"Woke foreign request");break;}
   Check(n<39,"Did not wake completed game request");
  }
  Check((int)Call(walk,"GameAccessView",view)==1,"Completed game job reparked");
  Check(Call(walk,"TakeWake",notification)==null,"Duplicate game wake");
  Call(walk,"ForgetAccess",a);Call(walk,"WorldEnded",state);
 }
 static void GameAccessBurst(object state){
  object h=null;
  for(int i=0;i<64 && h==null;i++){Call(walk,"Frame",state);h=Call(walk,"GameWalkHandle",state);}
  Check(h!=null,"Game preparation did not become ready");
  var lease=walk.GetField("gameQueue",F).GetValue(null);
  Check((int)Field(lease,"ceiling").GetValue(lease)==12,"Access throughput changed native road concurrency");
  object[] notification={state,false};
  Call(walk,"Frame",state);
  Check(Call(walk,"TakeWake",notification)==null,"Empty queue produced a wake");
  int largestFirstSlice=0;
  // Repeated warmed cohorts let the actual deadline yield on a busy host.
  for(int trial=0;trial<4;trial++){
   var actions=new object[trial==3?150:24];
   var building=Building(state);
   for(int i=0;i<actions.Length;i++){
    var action=actions[i]=Action();Call(walk,"BindAccessEndpoints",action,building,building,0,1337UL);
    Check((int)Call(walk,"GameAccessView",h,action,null,null)==0,"Cold endpoint request did not queue");
   }
   int visited=0;
   for(int frame=0;frame<150 && visited<actions.Length;frame++){
    int before=visited;Call(walk,"Frame",state);
    object awake;
    while((awake=Call(walk,"TakeWake",notification))!=null){
     Check(visited<actions.Length && Object.ReferenceEquals(actions[visited++],awake) &&
      (bool)notification[1],"Access woke a request twice or outside FIFO order");
    }
    Check(visited-before<=128,"One frame exceeded its access visit ceiling");
    if(frame==0 && trial<3)largestFirstSlice=Math.Max(largestFirstSlice,visited);
   }
   Check(visited==actions.Length,"Queued access requests did not finish");
   foreach(var a in actions)Call(walk,"ForgetAccess",a);
  }
  Check(largestFirstSlice>12,"Ready queue could not use frame time beyond the road lease count");
  Call(walk,"WorldEnded",state);
 }
 static void RetainedFrame(object state){
  object h=null;
  for(int i=0;i<64 && h==null;i++){Call(walk,"Frame",state);h=Call(walk,"GameWalkHandle",state);}
  Check(h!=null,"Game preparation did not become ready");
  var actions=new[]{Action(),Action(),Action()};
  var requests=new object[actions.Length];var b=Building(state);
  for(int i=0;i<actions.Length;i++){
   Call(walk,"BindAccessEndpoints",actions[i],b,b,0,1337UL);
   Check((int)Call(walk,"GameAccessView",h,actions[i],null,null)==0,"Retained fixture did not queue");
   var binding=Field(actions[i],"CIM2_AccessWalk").GetValue(actions[i]);
   requests[i]=Field(binding,"Request").GetValue(binding);
  }
  // Warm the real frame dispatcher, leaving every synthetic request pending.
  for(int frame=0;frame<64 && (int)Field(requests[2],"FixtureVisits").GetValue(requests[2])==0;frame++)Call(walk,"Frame",state);
  var queue=walk.GetField("activeAccess",F).GetValue(null);
  var before=(Array)queue.GetType().GetMethod("ToArray",F).Invoke(queue,null);
  Check(before.Length==actions.Length,"Retained fixture lost pending work");
  foreach(var r in before)Set(r,"FixtureVisits",0);
  Call(walk,"Frame",state);
  foreach(var r in before){
   int visits=(int)Field(r,"FixtureVisits").GetValue(r);
   Check(visits<=1,"A retained request was revisited in its starting frame");
   int micros=(int)Field(r,"FixtureMicros").GetValue(r);
   Check((int)Field(r,"FixtureWaypoints").GetValue(r)==256 && micros>0 && micros<=750,"Access step received an invalid budget");
  }
  var head=(Array)queue.GetType().GetMethod("ToArray",F).Invoke(queue,null);
  foreach(var r in head)Set(r,"FixtureVisits",0);
  Set(head.GetValue(0),"FixtureDelay",true);
  for(int frame=0;frame<64 && (int)Field(head.GetValue(0),"FixtureVisits").GetValue(head.GetValue(0))==0;frame++)Call(walk,"Frame",state);
  Check((int)Field(head.GetValue(0),"FixtureVisits").GetValue(head.GetValue(0))==1,"Slow FIFO head was not visited");
  Check((int)Field(head.GetValue(1),"FixtureVisits").GetValue(head.GetValue(1))==0 &&
   (int)Field(head.GetValue(2),"FixtureVisits").GetValue(head.GetValue(2))==0,"Access frame started another request after its deadline");
  Call(walk,"WorldEnded",state);
 }
 static object EnrolledAccess(object state,object home,bool bound,out object action){
  action=Action();var owner=New("CitizenData");Set(owner,"m_gameState",state);Set(owner,"m_sourceLocation",home);Set(owner,"m_targetLocation",home);Set(owner,"m_pathFindAction",action);
  var line=New("LineData");Set(line,"m_gameState",state);var leg=New("TransportPathSegment");Set(leg,"m_line",line);
  var item=FormatterServices.GetUninitializedObject(game.GetType("PathManager+PathFindAction+SegmentItem"));Set(item,"m_segment",leg);
  Set(action,"m_startSegments",Items(item.GetType(),item));Set(action,"m_endSegments",Items(item.GetType(),item));
  if(bound)Call(walk,"BindAccessEndpoints",action,home,home,0,1337UL);
  Call(arrival,"Enroll",3,action,1,180,30);Call(arrival,"Bind",owner);
  Check(Field(action,"CIM2_TransitJob").GetValue(action)!=null,"Could not enroll native transit fixture");
  return owner;
 }
 static void AccessPhaseKeepsOwner(object state){
  var start=new DateTime(2013,6,18,12,0,0);var home=Building(state);Set(state,"m_simulationTime",start);
  object physical,legacy;var owner=EnrolledAccess(state,home,true,out physical);var oldOwner=EnrolledAccess(state,home,false,out legacy);
  var job=Field(physical,"CIM2_TransitJob").GetValue(physical);
  Set(state,"m_simulationTime",start.AddMinutes(11));
  Check(!(bool)Call(arrival,"Poll",owner) && Object.ReferenceEquals(Field(owner,"m_pathFindAction").GetValue(owner),physical),"Preparing physical access was detached at the old job deadline");
  Check((long)Field(job,"Created").GetValue(job)==start.Ticks,"Preparation overwrote original job Created");
  Check((bool)Call(arrival,"Poll",oldOwner) && !Object.ReferenceEquals(Field(oldOwner,"m_pathFindAction").GetValue(oldOwner),legacy),"Unbound transit action did not keep its former time limit");
  Set(owner,"m_targetLocation",Building(state));
  Check((bool)Call(arrival,"Poll",owner) && !Object.ReferenceEquals(Field(owner,"m_pathFindAction").GetValue(owner),physical),"Preparing access ignored a new target");
 }
 static object WarmWalk(object state){
  object handle=null;
  for(int frame=0;frame<64 && handle==null;frame++){Call(walk,"Frame",state);handle=Call(walk,"GameWalkHandle",state);}
  Check(handle!=null,"Walk preparation did not become ready");return handle;
 }
 static void StageReadyAndFiniteFlow(object state){
  var start=new DateTime(2013,6,18,12,0,0);Set(state,"m_simulationTime",start);var home=Building(state);WarmWalk(state);
  var layer=New("PathManager+Layer");var actions=new object[320];var requests=new object[actions.Length];
  for(int i=0;i<actions.Length;i++){
   EnrolledAccess(state,home,true,out actions[i]);
   Check((bool)Call(arrival,"TryBatch",actions[i],layer),"Native fixture did not accept the physical transit job");
   requests[i]=AccessRequestOf(actions[i]);Check(requests[i]!=null,"Transit did not queue its first access view");
   Check((long)Field(requests[i],"Deadline").GetValue(requests[i])==Int64.MaxValue,"Access used a search deadline before it was ready");
   Set(requests[i],"FixtureFinish",true);
   Set(requests[i],"ReadyStarts",Field(actions[i],"m_startSegments").GetValue(actions[i]));
   Set(requests[i],"ReadyEnds",Field(actions[i],"m_endSegments").GetValue(actions[i]));
  }
  var readyAt=start.AddMinutes(17);Set(state,"m_simulationTime",readyAt);
  int finished=0,maxVisits=0;
  for(int frame=0;frame<192 && finished<actions.Length;frame++){
   int before=finished;Call(walk,"Frame",state);finished=0;
   foreach(var r in requests)if((int)Field(r,"Status").GetValue(r)==1)finished++;
   maxVisits=Math.Max(maxVisits,finished-before);
  }
  Check(finished==actions.Length && maxVisits<=128,"Finite physical flow did not drain across the initial job lifetime");
  var action=actions[0];var job=Field(action,"CIM2_TransitJob").GetValue(action);
  Set(job,"WaitingForWalk",false); // The real layer wake normally clears this bit before handing the ready ticket back.
  Call(arrival,"TryBatch",action,layer);
  long limit=readyAt.AddMinutes(10).Ticks;
  Check((long)Field(job,"SearchDeadline").GetValue(job)==limit && (long)Field(job,"Created").GetValue(job)==start.Ticks,"Exact access readiness did not start a single fresh search deadline");
  Check((string)Field(job,"Outcome").GetValue(job)!="timeout","Ready physical result reused the old creation deadline");
  for(int i=1;i<actions.Length;i++){
   var next=Field(actions[i],"CIM2_TransitJob").GetValue(actions[i]);Set(next,"WaitingForWalk",false);
   Call(arrival,"TryBatch",actions[i],layer);
   Check((bool)Field(actions[i],"m_ready").GetValue(actions[i]) && (int)Field(next,"Completed").GetValue(next)==1,
         "A finite stage fixture never published its native result");
  }
  Set(state,"m_simulationTime",readyAt.AddMinutes(6));Call(arrival,"ResetSearch",job);
  Call(arrival,"StartSearchDeadline",job);
  Check((long)Field(job,"SearchDeadline").GetValue(job)==limit,"Bucket reset or another readiness extended search lifetime");
  Set(state,"m_simulationTime",readyAt.AddMinutes(10));
  Check((bool)Call(arrival,"DeadlineReached",job),"Started search did not keep its normal ten-minute limit");
  object failed;EnrolledAccess(state,home,true,out failed);Call(arrival,"TryBatch",failed,layer);
  var failedJob=Field(failed,"CIM2_TransitJob").GetValue(failed);Set(AccessRequestOf(failed),"Status",3);Set(failedJob,"WaitingForWalk",false);
  Call(arrival,"TryBatch",failed,layer);
  Check((string)Field(failedJob,"Outcome").GetValue(failedJob)=="access_measurement_failed" && (int)Field(failedJob,"Searches").GetValue(failedJob)==0,
        "An irrecoverable technical access failure looked like a disconnected graph or search timeout");
  Call(walk,"WorldEnded",state);
  Call(arrival,"BeginDrain");Call(arrival,"EndDrain");
  Console.WriteLine("Finite access queue crossed the old deadline and drained 320 requests");
 }
 static void FailedWalkPreparationWakesTransit(object state){
  Set(state,"m_simulationTime",new DateTime(2013,6,18,12,0,0));var home=Building(state);var handle=WarmWalk(state);
  Set(handle,"Status",0);
  object action;EnrolledAccess(state,home,true,out action);var job=Field(action,"CIM2_TransitJob").GetValue(action);
  Call(arrival,"TryBatch",action,New("PathManager+Layer"));
  Check((bool)Field(job,"WaitingForWalk").GetValue(job),"Transit did not park for shared transfer preparation");
  Set(handle,"Status",3);Call(arrival,"WakeWalkRequests",state);
  Check((bool)Field(action,"m_ready").GetValue(action) && (string)Field(job,"Outcome").GetValue(job)=="access_measurement_failed",
        "Shared transfer infrastructure failure was not published as a terminal technical error");
  Call(walk,"WorldEnded",state);
 }
 static void ReadyAtDeadlineChecksPose(object state,bool moved,bool missedService){
  var start=new DateTime(2013,6,18,14,0,0);Set(state,"m_simulationTime",start);var home=Building(state);var handle=WarmWalk(state);
  object action;var owner=EnrolledAccess(state,home,true,out action);var job=Field(action,"CIM2_TransitJob").GetValue(action);var layer=New("PathManager+Layer");
  Call(arrival,"TryBatch",action,layer);
  var r=AccessRequestOf(action);Set(r,"FixtureFinish",true);
  for(int i=0;i<64 && (int)Field(r,"Status").GetValue(r)==0;i++)Call(walk,"Frame",state);
  Check((int)Field(r,"Status").GetValue(r)==1,"Expected an exact access view before delivery");
  var pose=Field(r,"Origin").FieldType.GetConstructors(F)[0].Invoke(new object[]{home,0});
  Set(r,"Origin",pose);Set(r,"Destination",pose);Set(r,"PosesCaptured",true);
  Set(job,"WaitingForWalk",false);Set(job,"ServiceEnabled",missedService);Call(arrival,"ResetSearch",job);Call(arrival,"StartSearchDeadline",job);
  var item=((Array)Field(action,"m_startSegments").GetValue(action)).GetValue(0);var node=Field(item,"m_segment").GetValue(item);
  if(missedService){
   var line=Field(node,"m_line").GetValue(node);var row=game.GetType("LineData+TimeTableRow");
   var tt=New("LineData+TimeTable");Set(tt,"m_activeDays",127);
   var first=FormatterServices.GetUninitializedObject(row);Set(first,"m_departure",(14L*60+5)*600000000L);
   var last=FormatterServices.GetUninitializedObject(row);Set(last,"m_departure",(14L*60+10)*600000000L);
   Set(tt,"m_rows",Items(row,first,last));Set(line,"m_timeTables",Items(tt.GetType(),tt));
   var stop=New("LineData+Stop");Set(line,"m_stops",Items(stop.GetType(),stop));
  }
  Set(action,"m_ready",true);var path=Items(game.GetType("PathManager+Segment"),node);Set(action,"m_result",path);
  if(missedService)Check((int)Call(arrival,"FailureOnSimulationThread",action,180,30)<0,"Controlled original departure should have had service");
  Set(state,"m_simulationTime",start.AddMinutes(11));
  if(missedService){
   Call(arrival,"ResetSearch",job); // Separate timetable rejection from the old timetable bucket.
   Check((int)Call(arrival,"FailureOnSimulationThread",action,180,30)>=0,"Current time unexpectedly retained an already departed service");
  }
  if(moved){var pos=Field(home,"m_position").GetValue(home);Set(pos,"x",42);Set(home,"m_position",pos);}
  Check((bool)Call(arrival,"Poll",owner) && Object.ReferenceEquals(Field(owner,"m_pathFindAction").GetValue(owner),action),
        "An already ready result was detached before checking its input");
  Check((moved || missedService)?Field(action,"m_result").GetValue(action)==null:Object.ReferenceEquals(Field(action,"m_result").GetValue(action),path),
        "Ready result was not retained exactly when its building pose remained current");
  Call(walk,"WorldEnded",state);Call(arrival,"BeginDrain");Call(arrival,"EndDrain");
 }
 static void AccessExpiryAndEpoch(object state){
  Set(state,"m_simulationTime",new DateTime(2013,6,18,12,0,0));
  object h=null;
  for(int i=0;i<64 && h==null;i++){Call(walk,"Frame",state);h=Call(walk,"GameWalkHandle",state);}
  var active=Action();var waiting=Action();var b=Building(state);
  var expires=new DateTime(2013,6,18,12,10,0);
  Call(walk,"BindAccessEndpoints",active,b,b,0,1337UL);
  Check((int)Call(walk,"GameAccessViewWithDeadline",h,active,expires.Ticks,null,null)==0,"Live request did not queue");
  var first=AccessRequestOf(active);
  for(int i=0;i<16 && FixtureVisits(first)==0;i++)Call(walk,"Frame",state);
  int prior=FixtureVisits(first);Check(prior>0,"First request was never admitted");
  Call(walk,"BindAccessEndpoints",waiting,b,b,0,1337UL);
  Check((int)Call(walk,"GameAccessViewWithDeadline",h,waiting,expires.Ticks,null,null)==0,"Waiter did not queue");
  var second=AccessRequestOf(waiting);
  Set(state,"m_simulationTime",expires);
  for(int i=0;i<16 && ((int)Field(first,"Status").GetValue(first)==0 || (int)Field(second,"Status").GetValue(second)==0);i++)
   Call(walk,"Frame",state);
  Check(FixtureVisits(first)==prior && FixtureVisits(second)==0 &&
   (int)Field(first,"Status").GetValue(first)==2 && (int)Field(second,"Status").GetValue(second)==2,"Expiry let waiting or active work advance");
  var retired=Action();Call(walk,"BindAccessEndpoints",retired,b,b,0,1337UL);
  Check((int)Call(walk,"GameAccessView",h,retired,null,null)==0,"Epoch fixture did not queue");
  var old=AccessRequestOf(retired);
  for(int i=0;i<16 && FixtureVisits(old)==0;i++)Call(walk,"Frame",state);
  prior=FixtureVisits(old);Check(prior>0,"Epoch fixture never became active");
  Call(walk,"InvalidateWalkRoads");
  for(int i=0;i<16 && (int)Field(old,"Status").GetValue(old)==0;i++)Call(walk,"Frame",state);
  Check(FixtureVisits(old)==prior && (int)Field(old,"Status").GetValue(old)==2,"An obsolete active ticket advanced after road epoch changed");
  Call(walk,"WorldEnded",state);
 }
 static object AccessRequestOf(object action){
  var binding=Field(action,"CIM2_AccessWalk").GetValue(action);
  return Field(binding,"Request").GetValue(binding);
 }
 static int FixtureVisits(object request){return (int)Field(request,"FixtureVisits").GetValue(request);}
 static void ActiveBeforeExpiredWaiters(object state,int count){
  var now=new DateTime(2013,6,18,12,0,0);Set(state,"m_simulationTime",now);
  object h=null;
  for(int i=0;i<64 && h==null;i++){Call(walk,"Frame",state);h=Call(walk,"GameWalkHandle",state);}
  var b=Building(state);var running=new object[count];
  for(int i=0;i<count;i++){
   var a=Action();Call(walk,"BindAccessEndpoints",a,b,b,0,1337UL);
   Call(walk,"GameAccessView",h,a,null,null);running[i]=AccessRequestOf(a);
  }
  for(int i=0;i<16 && FixtureVisits(running[count-1])==0;i++)Call(walk,"Frame",state);
  Check(FixtureVisits(running[count-1])>0,"Live cohort never started");
  var expires=now.AddMinutes(5);
  for(int i=0;i<384;i++){
   var a=Action();Call(walk,"BindAccessEndpoints",a,b,b,0,1337UL);
   Call(walk,"GameAccessViewWithDeadline",h,a,expires.Ticks,null,null);
  }
  Set(state,"m_simulationTime",expires);
  int prior=0;foreach(var r in running)prior+=FixtureVisits(r);
  Call(walk,"Frame",state);
  int after=0;foreach(var r in running)after+=FixtureVisits(r);
  Check(after>prior,"Expired waiters consumed all visit opportunities for an active cohort");
  Call(walk,"WorldEnded",state);
 }
 static void LiveRefillWithBusyFrame(object state){
  object h=null;
  for(int i=0;i<64 && h==null;i++){Call(walk,"Frame",state);h=Call(walk,"GameWalkHandle",state);}
  var b=Building(state);var a=Action();
  Call(walk,"BindAccessEndpoints",a,b,b,0,1337UL);Call(walk,"GameAccessView",h,a,null,null);
  var existing=AccessRequestOf(a);
  for(int i=0;i<16 && FixtureVisits(existing)==0;i++)Call(walk,"Frame",state);
  var waiter=Action();Call(walk,"BindAccessEndpoints",waiter,b,b,0,1337UL);
  Call(walk,"GameAccessView",h,waiter,null,null);
  var next=AccessRequestOf(waiter);Set(existing,"FixtureDelay",true);
  int before=FixtureVisits(existing);
  Call(walk,"Frame",state);
  var queue=walk.GetField("activeAccess",F).GetValue(null);
  var active=(Array)queue.GetType().GetMethod("ToArray",F).Invoke(queue,null);
  bool admitted=false;foreach(var r in active)if(Object.ReferenceEquals(r,next))admitted=true;
  Check(admitted && FixtureVisits(existing)==before+1 && FixtureVisits(next)==0,
   "An active visit using the full deadline prevented live FIFO admission");
  Call(walk,"WorldEnded",state);
 }
 static void ActiveAccessCohort(object state){
  object h=null;
  for(int i=0;i<64 && h==null;i++){Call(walk,"Frame",state);h=Call(walk,"GameWalkHandle",state);}
  var b=Building(state);var actions=new object[259];var requests=new object[259];
  for(int i=0;i<actions.Length;i++){
   var a=actions[i]=Action();Call(walk,"BindAccessEndpoints",a,b,b,0,1337UL);
   Check((int)Call(walk,"GameAccessView",h,a,null,null)==0,"Active cohort fixture did not enqueue");
   requests[i]=AccessRequestOf(a);
  }
  for(int i=0;i<24;i++)Call(walk,"Frame",state);
  Check(FixtureVisits(requests[255])>0 && FixtureVisits(requests[256])==0 &&
   FixtureVisits(requests[257])==0 && FixtureVisits(requests[258])==0,"Requests outside the active set received partial work");
  Call(walk,"ForgetAccess",actions[257]); // Waiter cancellation leaves the next FIFO admission available.
  Set(requests[0],"FixtureFinish",true);
  for(int frame=0;frame<16 && FixtureVisits(requests[256])==0;frame++)Call(walk,"Frame",state);
  Check(FixtureVisits(requests[256])>0 && FixtureVisits(requests[257])==0 &&
   FixtureVisits(requests[258])==0,"A released slot did not admit just the oldest waiting request");
  Call(walk,"ForgetAccess",actions[1]);
  for(int frame=0;frame<16 && FixtureVisits(requests[258])==0;frame++)Call(walk,"Frame",state);
  Check(FixtureVisits(requests[258])>0,"Cancelling an active request did not make room for the next waiter");
  Call(walk,"WorldEnded",state);
 }
 static void TerminalOffsets(object state){
  var h=Call(walk,"BeginOfflineWalkTiming",state);var action=Action();var building=Building(state);
  var r=Call(walk,"BeginOfflineAccessWalk",h,action,building,building,0,1337UL);
  var type=walk.GetNestedType("Measurement",F);
  var physical=FormatterServices.GetUninitializedObject(type);Set(physical,"Status",1);Set(physical,"Length",4030U*1024);
  var completion=FormatterServices.GetUninitializedObject(type);Set(completion,"Status",7);
  var reason=type.GetField("Reason",F);if(reason!=null)reason.SetValue(completion,1);
  var road=New("TransportPathSegment");var terminal=New("TransportPathSegment");
  var item=Activator.CreateInstance(game.GetType("PathManager+PathFindAction+SegmentItem"));Set(item,"m_offset",850000);
  var add=r.GetType().GetMethod("AddMeasured",F);
  Set(item,"m_segment",road);add.Invoke(r,new object[]{true,road,item,physical});add.Invoke(r,new object[]{false,road,item,physical});
  Set(item,"m_segment",terminal);add.Invoke(r,new object[]{true,terminal,item,completion});add.Invoke(r,new object[]{false,terminal,item,completion});
  Check((int)Call(walk,"StepOfflineAccessWalk",r,32,100000)==1,"Mixed access preparation did not become ready");
  object[] view={h,r,action,null,null};Check((int)Call(walk,"AccessView",view)==1,"Mixed access view missing");
  var ends=(Array)view[4];
  Check(((Array)view[3]).Length==1 && ends.Length==2,"Native terminal completion was rejected or admitted as a start");
  Check((int)Field(ends.GetValue(1),"m_offset").GetValue(ends.GetValue(1))==0,"Terminal completion kept a nonzero estimate");
  object[] trace={r,false,terminal,(uint)0,null};Check((int)Call(walk,"GetAccessWalkTrace",trace)==8,"Legacy reader received a completion as walking");
  object[] segment={r,false,terminal,0,0,0L,null};
  Check((int)Call(walk,"GetAccessSegmentV4",segment)==1 && (int)segment[3]==2 && (int)segment[4]==1 && (long)segment[5]==-1 && segment[6]==null,"Terminal completion did not preserve kind, reason and missing distance");
  object[] inspect={h,r,action,0,180,30,5,null,null,null,null,null};
  Check((int)Call(arrival,"InspectTimedChoicesV3",inspect)==8,"Legacy inspection accepted a pool with a terminal completion");
  Call(walk,"EndOfflineAccessWalk",r);Call(walk,"EndOfflineWalkTiming",h);
 }
 static void Lifecycle(object state){
  var handle=Call(walk,"BeginOfflineWalkTiming",state);var a=Action();var b=Building(state);
  var req=Call(walk,"BeginOfflineAccessWalk",handle,a,b,b,0,1337UL);
  object[] view={handle,req,a,null,null};
  Check((int)Call(walk,"AccessView",view)==0,"Unprepared measurement exposed offsets");
  Check((int)Call(walk,"StepOfflineAccessWalk",req,32,100000)==1,"Empty candidate set failed");
  Check((int)Call(walk,"AccessView",view)==1 && ((Array)view[3]).Length==0 && ((Array)view[4]).Length==0,"Ready empty measurement misclassified");
  view[2]=Action();Check((int)Call(walk,"AccessView",view)==3,"Cross-action measurement accepted");
  var invalid=Call(walk,"BeginOfflineAccessWalk",handle,a,null,b,0,1337UL);
  Check((int)Call(walk,"StepOfflineAccessWalk",invalid,32,100000)==3,"Unresolved origin was treated as disconnected");
  Call(walk,"EndOfflineAccessWalk",invalid);
  var cancelled=Call(walk,"BeginOfflineAccessWalk",handle,a,b,b,0,1337UL);
  Call(walk,"EndOfflineAccessWalk",cancelled);
  Check((int)Call(walk,"StepOfflineAccessWalk",cancelled,32,100000)==2,"Cancelled request was reused");
  Call(walk,"InvalidateWalkRoads");view[2]=a;
  Check((int)Call(walk,"AccessView",view)==2,"Old offsets survived road edit");
  Call(walk,"EndOfflineAccessWalk",req);Call(walk,"EndOfflineWalkTiming",handle);
 }
 static void NativeLeaseProgress(object state){
  var leaseType=walk.GetNestedType("WalkQueueLease",F);var lease=Activator.CreateInstance(leaseType,new object[]{12,false});
  var manager=New("PathManager");var layer=New("PathManager+Layer");Set(layer,"m_queueLock",new object());
  var layers=Array.CreateInstance(layer.GetType(),3);layers.SetValue(layer,2);Set(manager,"m_layers",layers);Set(state,"m_pathManager",manager);
  var held=(System.Collections.IList)Field(lease,"inflight").GetValue(lease);
  for(int i=0;i<12;i++)held.Add(Action());
  var kind=walk.GetNestedType("NativeLayerWalkDriver",F);var stops=Array.CreateInstance(game.GetType("IStopData",true),0);
  var driver=Activator.CreateInstance(kind,new object[]{state,stops,stops,lease,20});
  var factory=AccessFactory(kind);var advance=kind.GetMethod("Advance",F);var tick=kind.GetMethod("BeginTick",F);
  var stalled=factory.Invoke(driver,new object[]{null,null,1337UL,false});Set(stalled,"Action",Action());object[] step={stalled,32,0,0U};
  tick.Invoke(driver,new object[]{100000});Check(advance.Invoke(driver,step).ToString()=="WaitingForRoad","Initially filled native lease did not wait");
  System.Threading.Thread.Sleep(65);
  tick.Invoke(driver,new object[]{100000});Check(advance.Invoke(driver,step).ToString()=="Failed" && held.Count==12,"No native completion left wait unbounded or released a native-owned lease");
  var transfer=kind.GetMethod("Submit",F).Invoke(driver,new object[]{0});Set(transfer,"Phase",2);Set(transfer,"Action",Action());step[0]=transfer;
  tick.Invoke(driver,new object[]{100000});Check(advance.Invoke(driver,step).ToString()=="WaitingForRoad","Full lease did not wait during shared transfer preparation");
  System.Threading.Thread.Sleep(65);
  tick.Invoke(driver,new object[]{100000});Check(advance.Invoke(driver,step).ToString()=="Failed" && held.Count==12,"Shared transfer preparation could stall every access request indefinitely");
  var busy=factory.Invoke(driver,new object[]{null,null,1337UL,false});Set(busy,"Action",Action());step[0]=busy;
  tick.Invoke(driver,new object[]{100000});Check(advance.Invoke(driver,step).ToString()=="WaitingForRoad","Live queue did not wait while full");
  System.Threading.Thread.Sleep(65);
  Set(held[0],"m_ready",true);tick.Invoke(driver,new object[]{100000});held.Add(Action());
  Check(held.Count==12 && advance.Invoke(driver,step).ToString()=="WaitingForRoad","A completed lease did not reset admission observation");
  var result=factory.Invoke(driver,new object[]{null,null,1337UL,false});var finished=Action();Set(result,"Action",finished);
  var part=New("RoadPathSegment");Set(part,"m_road",New("RoadData"));Set(finished,"m_result",Items(game.GetType("PathManager+Segment"),part));Set(finished,"m_ready",true);
  Set(result,"Phase",3);Set(result,"SubmittedAt",0L);step[0]=result;step[1]=1;
  tick.Invoke(driver,new object[]{100000});Check(advance.Invoke(driver,step).ToString()=="Integrating" && (int)step[2]==1,"An already ready native result was discarded because the owner read it late");
 }
 static void LeaseTimeout(object state){
  var leaseType=walk.GetNestedType("WalkQueueLease",F);
  var lease=Activator.CreateInstance(leaseType,new object[]{12,true});
  var first=Action();var submit=leaseType.GetMethod("Submit",F);
  for(int i=0;i<12;i++)Check((int)submit.Invoke(lease,new object[]{null,i==0?first:Action()})==1,"Could not fill lease");
  var type=walk.GetNestedType("NativeLayerWalkDriver",F);
  var stops=Array.CreateInstance(game.GetType("IStopData",true),1);
  var driver=Activator.CreateInstance(type,new object[]{state,stops,stops,lease,20});
  var ticket=AccessFactory(type).Invoke(driver,new object[]{null,null,1337UL,false});
  Set(ticket,"Action",Action());var advance=type.GetMethod("Advance",F);
  var tick=type.GetMethod("BeginTick",F);
  object[] step={ticket,32,0,(uint)0};
  tick.Invoke(driver,new object[]{100000});Check(advance.Invoke(driver,step).ToString()=="WaitingForRoad","Should wait at capacity");
  System.Threading.Thread.Sleep(60);
  tick.Invoke(driver,new object[]{100000});Check(advance.Invoke(driver,step).ToString()=="WaitingForRoad","Unsubmitted road work expired at capacity");
  Set(first,"m_ready",true);tick.Invoke(driver,new object[]{100000});
  Check(advance.Invoke(driver,step).ToString()=="WaitingForRoad" && (int)Field(ticket,"Phase").GetValue(ticket)==3,"Released lease did not admit ticket");
  System.Threading.Thread.Sleep(60);tick.Invoke(driver,new object[]{100000});
  Check(advance.Invoke(driver,step).ToString()=="Failed","Submitted and unready road work did not expire");
 }
 static void ColdAccessFrames(object state){
  // The first action may exhaust its slice compiling the CLR path. Check
  // cold delivery separately before measuring the order of ready work.
  object h=null;
  for(int i=0;i<64 && h==null;i++){Call(walk,"Frame",state);h=Call(walk,"GameWalkHandle",state);}
  Check(h!=null,"Cold world did not become ready");
  var actions=new object[32];var done=new bool[actions.Length];var b=Building(state);
  for(int i=0;i<actions.Length;i++){
   var a=actions[i]=Action();Call(walk,"BindAccessEndpoints",a,b,b,0,1337UL);
   Check((int)Call(walk,"GameAccessView",h,a,null,null)==0,"Cold request did not queue");
  }
  int count=0,first=-1;object[] wake={state,false};
  for(int frame=0;frame<64 && count<actions.Length;frame++){
   Call(walk,"Frame",state);
   object a;
   while((a=Call(walk,"TakeWake",wake))!=null){
    int i=Array.IndexOf(actions,a);
    Check(i>=0 && !done[i] && (bool)wake[1],"Cold request duplicated or invalid");
    Check((int)Call(walk,"GameAccessView",h,a,null,null)==1,"Cold request woke before completion");
    if(count==0)first=i;
    done[i]=true;count++;
   }
  }
  Check(count==actions.Length,"Lost a request in the cold cohort");
  Call(walk,"Frame",state);
  Check(Call(walk,"TakeWake",wake)==null,"Cold request redelivered after draining");
  foreach(var a in actions)Call(walk,"ForgetAccess",a);
  Console.WriteLine("Cold access first index={0}, ready exactly once={1}",first,count);
 }
 static void AccessWaitingFrames(object state,bool optimized){
  Check((bool)walk.GetField("OptimizeAccessWait",F).GetValue(null)==optimized,"Access wait toggle did not follow the installed helper");
  ColdAccessFrames(state);
  object preparation=null;
  for(int frame=0;frame<64 && preparation==null;frame++){
   Call(walk,"Frame",state);preparation=Call(walk,"GameWalkHandle",state);
  }
  Check(preparation!=null,"Access wait fixture could not prepare the world");
  var lease=Field(preparation,"Queue").GetValue(preparation);
  var polls=lease.GetType().GetField("FixturePolls",F);
  var requests=new object[32];var building=Building(state);
  for(int i=0;i<requests.Length;i++){
   requests[i]=Action();Call(walk,"BindAccessEndpoints",requests[i],building,building,0,1337UL);
   Check((int)Call(walk,"GameAccessView",preparation,requests[i],null,null)==0,"Access wait fixture could not queue");
  }
  int completed=0;bool multiple=false;
  for(int frame=0;frame<64 && completed<requests.Length;frame++){
   int before=(int)polls.GetValue(null),oldCompleted=completed;
   Call(walk,"Frame",state);
   object awake;object[] wake={state,false};
   while((awake=Call(walk,"TakeWake",wake))!=null){
    Check(completed<requests.Length && Object.ReferenceEquals(awake,requests[completed]) && (bool)wake[1],
     "Access delivery mismatch at frame "+frame+" expected="+completed+" actual="+Array.IndexOf(requests,awake)+" valid="+wake[1]);
    completed++;
   }
   int count=(int)polls.GetValue(null)-before,finished=completed-oldCompleted;
   if(optimized)Check(count<=1 && (finished==0 || count==1),"Bookkeeping was not shared within the access frame");
   else Check(count>=finished,"The disabled access path skipped an original lease sweep");
   multiple|=finished>1;
  }
  Check(completed==requests.Length && multiple,"No access frame handled multiple requests");
  foreach(var request in requests)Call(walk,"ForgetAccess",request);

  var cache=walk.GetNestedType("AccessStore",F);var measurement=walk.GetNestedType("Measurement",F);
  var touch=cache.GetMethod("Cache",F);
  var offline=Call(walk,"BeginOfflineWalkTiming",state);
  foreach(object handle in new[]{preparation,offline}){
   var store=Activator.CreateInstance(cache,new[]{handle});
   var first=Activator.CreateInstance(measurement,true);var second=Activator.CreateInstance(measurement,true);
   Set(first,"Trace",Array.CreateInstance(game.GetType("FixedVector3D",true),2));
   touch.Invoke(store,new[]{first});touch.Invoke(store,new[]{second});
   var node=Field(first,"Cached").GetValue(first);
   touch.Invoke(store,new[]{first});var last=Field(first,"Cached").GetValue(first);
   var recent=Field(store,"Recent").GetValue(store);
   Check(Object.ReferenceEquals(node,last)==(optimized && Object.ReferenceEquals(handle,preparation)) &&
    Object.ReferenceEquals(recent.GetType().GetProperty("Last").GetValue(recent,null),last) &&
    (int)Field(store,"TracePoints").GetValue(store)==2,"Walk cache promotion changed node policy, order or trace accounting");
  }
  Call(walk,"EndOfflineWalkTiming",offline);
  if(optimized) NativeAccessReadiness(state,lease,polls);
  Call(walk,"WorldEnded",state);
 }
 static void NativeAccessReadiness(object state,object lease,FieldInfo polls){
  var type=walk.GetNestedType("NativeLayerWalkDriver",F);
  var stops=Array.CreateInstance(game.GetType("IStopData",true),0);
  var driver=Activator.CreateInstance(type,new object[]{state,stops,stops,lease,30000});
  var start=lease.GetType().GetMethod("StartAccessFrame",F);var tick=type.GetMethod("BeginAccessTick",F);
  var factory=AccessFactory(type);var advance=type.GetMethod("Advance",F);
  var action=Action();var held=(System.Collections.IList)Field(lease,"inflight").GetValue(lease);held.Add(action);
  var part=New("RoadPathSegment");Set(part,"m_road",New("RoadData"));
  Set(action,"m_result",Items(game.GetType("PathManager+Segment"),part));
  var ticket=factory.Invoke(driver,new object[]{null,null,1337UL,false});
  Set(ticket,"Action",action);Set(ticket,"Phase",3);Set(ticket,"SubmittedAt",System.Diagnostics.Stopwatch.GetTimestamp());
  object[] args={ticket,1,0,0U};int before=(int)polls.GetValue(null);
  using(var entered=new System.Threading.ManualResetEvent(false))
  using(var release=new System.Threading.ManualResetEvent(false)){
   var owner=new System.Threading.Thread(delegate(){lock(action){entered.Set();release.WaitOne();Set(action,"m_ready",true);}});
   owner.Start();
   try{
    Check(entered.WaitOne(5000),"Native readiness contention fixture did not start");
    start.Invoke(lease,null);tick.Invoke(driver,new object[]{100000});
    Check(advance.Invoke(driver,args).ToString()=="WaitingForRoad" && held.Count==1,
     "A locked native action was consumed or released");
   }finally{release.Set();owner.Join();}
  }
  // The completion arrives after this frame's sweep. The direct ready test still wins over expiry.
  Set(ticket,"SubmittedAt",System.Diagnostics.Stopwatch.GetTimestamp()-31L*System.Diagnostics.Stopwatch.Frequency);
  tick.Invoke(driver,new object[]{100000});
  Check(advance.Invoke(driver,args).ToString()=="Integrating" && (int)args[2]==1 &&
   (int)polls.GetValue(null)==before+1 && held.Count==1,"Same-frame native readiness or its deadline precedence changed");
  start.Invoke(lease,null);tick.Invoke(driver,new object[]{100000});
  Check(held.Count==0 && (int)polls.GetValue(null)==before+2,"A completed road lease survived the next frame");
  var manager=New("PathManager");var layer=New("PathManager+Layer");Set(layer,"m_queueLock",new object());
  var layers=Array.CreateInstance(layer.GetType(),3);layers.SetValue(layer,2);Set(manager,"m_layers",layers);Set(state,"m_pathManager",manager);
  int ceiling=(int)Field(lease,"ceiling").GetValue(lease);
  for(int i=0;i<ceiling;i++)held.Add(Action());
  var blocked=factory.Invoke(driver,new object[]{null,null,1337UL,false});Set(blocked,"Action",Action());args[0]=blocked;
  Check(advance.Invoke(driver,args).ToString()=="WaitingForRoad" && held.Count==ceiling &&
   (int)polls.GetValue(null)==before+3,"At-capacity submission lost its native rescan or changed the road ceiling");
 }
 static object TimedWork(object state,int pops){
  var work=Activator.CreateInstance(arrival.GetNestedType("TimedSearchWork",F),true);
  Set(work,"State",state);Set(work,"Action",Action());Set(work,"Pops",pops);
  Set(work,"PotentialStarted",true);Set(work,"PotentialFinished",true);
  Set(work,"Labels",Activator.CreateInstance(arrival.GetNestedType("SearchLabelMap",F),true));
  Set(work,"Heap",Activator.CreateInstance(arrival.GetNestedType("SearchHeap",F),true));
  Set(work,"Ends",new System.Collections.Hashtable());
  return work;
 }
 static object QueueTimedLabel(object work){
  var label=Activator.CreateInstance(arrival.GetNestedType("SearchLabel",F),true);
  var heap=Field(work,"Heap").GetValue(work);
  heap.GetType().GetMethod("Update",F).Invoke(heap,new[]{label});
  return label;
 }
 static void TimedBudget(object state){
  var work=TimedWork(state,8192);QueueTimedLabel(work);
  Check(!(bool)Call(arrival,"StepTimedSearch",work,0) &&
    (bool)Field(work,"RecoveringEmpty").GetValue(work),"Live empty search did not continue on its existing work");
  work=TimedWork(state,8192);var best=QueueTimedLabel(work);Set(work,"Best",best);
  Check((bool)Call(arrival,"StepTimedSearch",work,0) &&
    !(bool)Field(work,"RecoveringEmpty").GetValue(work),"Pop recovery perturbed an existing candidate pool");
  work=TimedWork(state,8192);var obsolete=QueueTimedLabel(work);Call(arrival,"ObsoleteTimedLabel",work,obsolete);
  Check((bool)Call(arrival,"StepTimedSearch",work,0) && !(bool)Field(work,"RecoveringEmpty").GetValue(work) &&
    !(bool)Field(work,"BudgetIncomplete").GetValue(work),"Obsolete queue entries were treated as live work");
  work=TimedWork(state,16384);QueueTimedLabel(work);Set(work,"RecoveringEmpty",true);
  Check((bool)Call(arrival,"StepTimedSearch",work,0) &&
    (bool)Field(work,"BudgetIncomplete").GetValue(work),"Second pop limit erased an incomplete frontier");
  work=TimedWork(state,100);Set(work,"Allocated",16384);
  Check((bool)Call(arrival,"StepTimedSearch",work,0) &&
    !(bool)Field(work,"BudgetIncomplete").GetValue(work),"Allocation count alone made a completed search incomplete");
  work=TimedWork(state,100);Set(work,"Allocated",16384);
  object[] relax={work,New("TransportPathSegment"),null,0L,0UL,0UL,1,0UL,16384};
  Call(arrival,"TimedRelax",relax);
  Check((int)relax[8]==16384 && (bool)Call(arrival,"StepTimedSearch",work,0) &&
    (bool)Field(work,"BudgetIncomplete").GetValue(work),"Omitted expansion was lost or recovery increased the allocation limit");
  work=TimedWork(state,8192);QueueTimedLabel(work);Set(work,"RecoveringEmpty",true);
  var task=Activator.CreateInstance(arrival.GetNestedType("TransitJob",F),true);
  var action=Field(work,"Action").GetValue(work);
  Set(task,"Action",action);Set(task,"State",state);Set(task,"Cancelled",1);Set(task,"NativeNodes",255);
  Set(action,"CIM2_TransitJob",task);
  Check((bool)Call(arrival,"StepTimedSearch",work,256) && (bool)Field(work,"Cancelled").GetValue(work) &&
    !(bool)Field(work,"BudgetIncomplete").GetValue(work),"Cancelled recovery appeared as an incomplete road search");
 }
 public static int Main(string[] args){
  try{
   AppDomain.CurrentDomain.AssemblyResolve+=delegate(object sender,ResolveEventArgs e){
    var path=System.IO.Path.Combine(args[1],new AssemblyName(e.Name).Name+".dll");return System.IO.File.Exists(path)?Assembly.LoadFrom(path):null;};
   game=Assembly.LoadFrom(args[0]);bool split=args.Length==4;
   walk=(split?Assembly.LoadFrom(args[2]):game).GetType("CIM2WalkTiming",true);
   arrival=(split?Assembly.LoadFrom(args[3]):game).GetType("CIM2ArrivalMargin",true);
   var state=NewWorld();
   if(args.Length==3 && args[2]=="--anchor-cache"){BuildingAnchorReuse(state);Console.WriteLine("Building anchors reused within each request");return 0;}
   if(args.Length==3 && args[2].StartsWith("--access-wait-")){AccessWaitingFrames(state,args[2]=="--access-wait-on");Console.WriteLine("Access lease sweeps, native readiness and cache reuse passed");return 0;}
   if(args.Length==3 && args[2]=="--retained"){PendingHeapOrder();RetainedFrame(state);ActiveAccessCohort(state);AccessExpiryAndEpoch(state);ActiveBeforeExpiredWaiters(state,1);ActiveBeforeExpiredWaiters(state,128);LiveRefillWithBusyFrame(state);SynchronousAccessBudget(state);Console.WriteLine("Retained FIFO queue, admission, expiry and epoch lifecycle passed");return 0;}
   if(args.Length==3 && args[2]=="--access-phases"){AccessPhaseKeepsOwner(state);StageReadyAndFiniteFlow(state);ReadyAtDeadlineChecksPose(state,false,false);ReadyAtDeadlineChecksPose(state,true,false);ReadyAtDeadlineChecksPose(state,false,true);NativeLeaseProgress(state);FailedWalkPreparationWakesTransit(state);Console.WriteLine("Stage-aware access lifetime passed");return 0;}
   Timing(state,split);
   Check(walk.GetMethod("BeginOfflineAccessWalk",F)!=null && arrival.GetMethod("InspectTimedChoicesV3",F)!=null,"No endpoint-specific physical walk contract before candidate search");
   LeaseTimeout(state);Lifecycle(state);ResolvedOffsets(state);TerminalOffsets(state);BoardWindow();GameWake(state);GameAccessBurst(state);TimedBudget(state);Console.WriteLine("Endpoint lifecycle, FIFO access bursts, cancellation, stale epoch and timed budget passed");return 0;
  }catch(Exception e){while(e.InnerException!=null)e=e.InnerException;Console.Error.WriteLine(e.Message);Console.Error.WriteLine(e.StackTrace);return 1;}
 }
}
