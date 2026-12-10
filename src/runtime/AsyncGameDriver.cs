// Isolated-game diagnostics only; never merged into the shipped game DLL.
using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;

public static class AsyncGameDriver {
 static readonly string Root=Path.GetDirectoryName(typeof(AsyncGameDriver).Assembly.Location)+"/../../";
 static readonly BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static readonly Hashtable Config=ReadConfig();
 public static bool Enabled=File.Exists(Root+"async-config.txt");
 public static bool Frozen;
 public static int RenderFrames;
 static int RenderStart;
 static double LastRenderWall;
 static readonly Hashtable RenderCameras=new Hashtable();
 static DateTime evaluation;
 static object state,manager;
 static Type actionType,itemType,helper,citizenType;
 static ArrayList pairs=new ArrayList(),pending=new ArrayList();
 static StreamWriter rows,frames;
 static bool initialized,submitted,finished,saved,captured;
 static int scenario,next,completed,pollCursor,queueLength;
 static double lastQueueSample;
 static long managedBytes;
 static int gc0,gc1,gc2;
 static long loadedTicks;
 static long waitStarted;
 static bool waitTransit;
 static int transitWaits;
 static double maxTransitWaitMs;
 static double lastFrame,startWall,warmUntil,measureStart,lastStatus;
 static readonly Stopwatch Wall=Stopwatch.StartNew();
 static readonly DateTime[] Times={new DateTime(2013,5,9,3,0,0),new DateTime(2013,5,8,23,30,0),new DateTime(2013,5,9,5,30,0)};
 class Stop {public uint Id;public ArrayList Starts=new ArrayList(),Ends=new ArrayList();}
 class Pair {public Stop O,D;public int Index;}
 class Request {public object Action,Owner,Job;public Pair Pair;public double Started;public bool Done;}
 class StopOrder:IComparer {public int Compare(object a,object b){return ((Stop)a).Id.CompareTo(((Stop)b).Id);}}
 static Hashtable ReadConfig(){var c=new Hashtable();string file=Root+"async-config.txt";if(File.Exists(file))foreach(string line in File.ReadAllLines(file)){int p=line.IndexOf('=');if(p>0)c[line.Substring(0,p).Trim()]=line.Substring(p+1).Trim();}return c;}
 static string Mode{get{return (string)(Config["mode"]??"load");}}
 static int Number(string key,int fallback){return Config.ContainsKey(key)?int.Parse((string)Config[key]):fallback;}
 public static string LoadPath(){return Path.GetFullPath(Root+"profile/Saves/"+(Mode=="reload"?"AsyncRoundtrip.save":"TestCity.save"));}
 static object Get(object o,string n){return MidnightDriver.Field(o,n);}
 static void Put(object o,string n,object v){for(Type t=o.GetType();t!=null;t=t.BaseType){FieldInfo f=t.GetField(n,F);if(f!=null){f.SetValue(o,v);return;}}throw new Exception(n);}
 static object Call(string name,params object[] args){return helper.GetMethod(name,F).Invoke(null,args);}
 static void Log(string s){File.AppendAllText(Root+"async-progress.log",DateTime.UtcNow.ToString("o")+" "+s+"\n");}
 static string Num(double x){return x.ToString("F6",CultureInfo.InvariantCulture);}
 public static DateTime Clock(object s){return Frozen?evaluation:(DateTime)Get(s,"m_simulationTime");}
 public static void RecordRender(){RenderFrames++;LastRenderWall=Wall.Elapsed.TotalSeconds;}
 public static void BeforeWait(object action){waitTransit=Get(action,"CIM2_TransitJob")!=null;waitStarted=Stopwatch.GetTimestamp();}
 public static void AfterWait(){if(waitTransit){transitWaits++;maxTransitWaitMs=Math.Max(maxTransitWaitMs,(Stopwatch.GetTimestamp()-waitStarted)*1000.0/Stopwatch.Frequency);}}
 static Array Entries(ArrayList nodes,int offset){Array result=Array.CreateInstance(itemType,nodes.Count);for(int i=0;i<nodes.Count;i++){object x=Activator.CreateInstance(itemType);Put(x,"m_segment",nodes[i]);Put(x,"m_offset",offset);result.SetValue(x,i);}return result;}
 static object Copy(object o){return o.GetType().GetMethod("MemberwiseClone",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(o,null);}

 static void PrepareFixture() {
  var lines=new ArrayList();var visited=new Hashtable();
  for(object l=Get(Get(state,"m_transportManager"),"m_firstLine");l!=null&&!visited.ContainsKey(l);l=Get(l,"m_nextLine")){visited[l]=true;lines.Add(l);}
  var rng=new Random(20260926);
  for(int i=lines.Count-1;i>0;i--){int j=rng.Next(i+1);object temp=lines[i];lines[i]=lines[j];lines[j]=temp;}
  const long minute=600000000L,day=1440*minute;
  using(var selected=new StreamWriter(Root+"async-lines.csv")) {
   selected.WriteLine("object_id,line_number,return_minutes,rows_before,rows_after");
   for(int i=0;i<lines.Count/2;i++) {
    object line=lines[i];long duration=(long)Get(line,"m_estimatedDuration")-(long)Get(line,"m_departureOffset");duration=((duration+5*minute-1)/(5*minute))*(5*minute);
    Array tables=(Array)Get(line,"m_timeTables"),replacement=Array.CreateInstance(tables.GetType().GetElementType(),tables.Length);int before=0,after=0;
    for(int j=0;j<tables.Length;j++) {
     object table=tables.GetValue(j);if(table==null)continue;object copy=Copy(table);Array old=(Array)Get(table,"m_rows");var kept=new ArrayList();
     foreach(object row in old){before++;long local=(long)Get(row,"m_departure")%day;if(local>=360*minute && local+duration<=day){kept.Add(row);after++;}}
     Array replacementRows=Array.CreateInstance(old.GetType().GetElementType(),kept.Count);for(int k=0;k<kept.Count;k++)replacementRows.SetValue(kept[k],k);Put(copy,"m_rows",replacementRows);replacement.SetValue(copy,j);
    }
    Put(line,"m_timeTables",replacement);selected.WriteLine(Get(line,"m_objectID")+","+Get(line,"m_number")+","+(duration/minute)+","+before+","+after);
   }
  }
  Call("Changed");
  var physical=new Hashtable();
  foreach(object line in lines) {
   Array stops=(Array)Get(line,"m_stops");if(stops==null)continue;
   for(int i=1;i<stops.Length;i++) {
    object stop=stops.GetValue(i),data=Get(stop,"m_stop");if(data==null || !(bool)data.GetType().GetMethod("CanStopHere",F).Invoke(data,null))continue;
    uint id=(uint)Get(data,"m_objectID");var record=physical[id] as Stop;if(record==null){record=new Stop();record.Id=id;physical[id]=record;}
    object origin=Get(stop,"m_segment"),dest=Get(stops.GetValue(i-1),"m_segment");if(origin!=null)record.Starts.Add(origin);if(dest!=null)record.Ends.Add(dest);
   }
  }
  var stations=new ArrayList();foreach(Stop stop in physical.Values)if(stop.Starts.Count>0&&stop.Ends.Count>0)stations.Add(stop);stations.Sort(new StopOrder());
  var used=new Hashtable();
  for(int i=0;i<500;i++) {
   Stop o,d;string key;do{o=(Stop)stations[rng.Next(stations.Count)];d=(Stop)stations[rng.Next(stations.Count)];key=o.Id+":"+d.Id;}while(o==d || used.ContainsKey(key));used[key]=true;
   var pair=new Pair();pair.O=o;pair.D=d;pair.Index=i;pairs.Add(pair);
  }
  Log("FIXTURE lines="+lines.Count+" stations="+stations.Count+" pairs="+pairs.Count+" seed=20260926");
 }
 static void Submit(Pair pair) {
  object a=Activator.CreateInstance(actionType);Put(a,"m_startSegments",Entries(pair.O.Starts,-1));Put(a,"m_endSegments",Entries(pair.D.Ends,0));
  Put(a,"m_groupPenalty",(uint)102400);Put(a,"m_qualityPenalty",(uint)10);Put(a,"m_costPenalty",(uint)10);Put(a,"m_randomSeed",(ulong)(20260926+pair.Index));
  var r=new Request();r.Action=a;r.Pair=pair;r.Started=Wall.Elapsed.TotalSeconds;r.Owner=FormatterServices.GetUninitializedObject(citizenType);Put(r.Owner,"m_pathFindAction",a);
  manager.GetType().GetMethod("AddAction",F).Invoke(manager,new object[]{3,a});Call("Bind",r.Owner);r.Job=Get(a,"CIM2_TransitJob");pending.Add(r);
 }
 static void Collect(Request r) {
  if(r.Done)return;
  if(r.Job!=null) {if(!(bool)Call("Poll",r.Owner))return;}else if(!(bool)Get(r.Action,"m_ready"))return;
  object current=Get(r.Owner,"m_pathFindAction");
  if(!(bool)Get(current,"m_ready"))return;
  Array path=Get(current,"m_result") as Array;bool success=path!=null&&path.Length>0;
  string outcome=r.Job==null?(success?"success":"no_candidate"):(string)Get(r.Job,"Outcome");
  if(current!=r.Action)outcome="timeout";
  int calls=r.Job==null?1:(int)Get(r.Job,"Searches");
  rows.WriteLine((Frozen?evaluation.ToString("HH:mm"):"live")+","+r.Pair.Index+","+r.Pair.O.Id+","+r.Pair.D.Id+","+calls+","+success+","+Num(Wall.Elapsed.TotalSeconds-r.Started)+","+outcome+","+Get(current,"m_ready"));
  r.Done=true;completed++;
  if(completed%25==0)rows.Flush();
 }
 static bool Drained(){foreach(Request r in pending)if(r.Job!=null && ((int)Get(r.Job,"Completed")==0 || !(bool)Get(r.Action,"m_ready")))return false;return true;}
 static void SampleQueue(double now) {
  if(now-lastQueueSample<1)return;lastQueueSample=now;
  object layer=((Array)Get(manager,"m_layers")).GetValue(3),gate=Get(layer,"m_queueLock");
  int count=0;System.Threading.Monitor.Enter(gate);
  try {for(object a=Get(layer,"m_queueFirst");a!=null;a=Get(a,"m_next")){if(++count>100000)throw new Exception("Queue cycle or unreasonable queue length");}}
  finally{System.Threading.Monitor.Exit(gate);}
  queueLength=count;
  managedBytes=GC.GetTotalMemory(false);gc0=GC.CollectionCount(0);gc1=GC.CollectionCount(1);gc2=GC.CollectionCount(2);
 }
 static void WriteFrame(double entered) {
  if(!Frozen)SampleQueue(entered);
  frames.WriteLine(Num(entered-measureStart)+","+Num((entered-lastFrame)*1000)+","+((DateTime)Get(state,"m_simulationTime")).Ticks+","+Get(state,"m_simulationFrame")+","+completed+","+Num((Wall.Elapsed.TotalSeconds-entered)*1000)+","+queueLength+","+managedBytes+","+gc0+","+gc1+","+gc2);
  lastFrame=entered;
 }
 public static void Tick(object s) {
  if(finished)return;
  double entered=Wall.Elapsed.TotalSeconds;
  try {
   var time=(DateTime)Get(s,"m_simulationTime");if(time.Year!=2013 || time.Month!=5)return;
   MidnightDriver.Background();
   // Loading replaces cameras after GameState first acquires the saved date.
   // Attach to newly created scene cameras too, not only the loading cameras.
   foreach(UnityEngine.Camera camera in UnityEngine.Camera.allCameras)
    if(!RenderCameras.ContainsKey(camera)){RenderCameras[camera]=true;camera.gameObject.AddComponent(typeof(ProbeRenderWitness));}
   if(!initialized) {
    initialized=true;loadedTicks=time.Ticks;state=s;manager=Get(s,"m_pathManager");var assembly=s.GetType().Assembly;
    helper=assembly.GetType("CIM2ArrivalMargin");actionType=assembly.GetType("PathManager+PathFindAction");itemType=actionType.GetNestedType("SegmentItem",F);citizenType=assembly.GetType("CitizenData");
    helper.GetField("PruneMode",F).SetValue(null,Number("prune",1));
    Log("LOAD "+time.ToString("o")+" mode="+Mode+" count="+Number("count",500)+" lifetime="+Number("lifetime",10));
    if(Mode!="reload" && Mode!="midnight")PrepareFixture();
    rows=new StreamWriter(Root+"async-results.csv");rows.WriteLine("time,od,origin,destination,native_calls,success,seconds,outcome,ready");
    frames=new StreamWriter(Root+"async-frames.csv");frames.WriteLine("wall_seconds,frame_ms,game_ticks,simulation_frame,completed,driver_ms,queue_length,managed_bytes,gc0,gc1,gc2");
    startWall=entered;warmUntil=entered+Number("warmup",30);lastFrame=entered;
    if(Mode=="sequential"){Frozen=true;evaluation=Times[0];Call("Changed");}else if(Mode!="reload" && Mode!="midnight")Put(s,"m_simulationTime",new DateTime(2013,5,8,23,30,0));
   }
   Put(s,"m_simulationSpeed",Frozen || entered<warmUntil?0:Number("speed",3));
   if(!captured && Number("capture",0)==1 && entered>=warmUntil-5){captured=true;UnityEngine.Application.CaptureScreenshot(Root+"async-render.png");}
   if(entered<warmUntil){lastFrame=entered;return;}
   if(Mode=="reload" || Mode=="midnight") {
    if(!submitted){submitted=true;measureStart=entered;RenderStart=RenderFrames;Log("OBSERVE "+time.ToString("o"));}
    if(Mode=="reload" && entered-measureStart>=20){if(time.Ticks<=loadedTicks)throw new Exception("Reloaded simulation did not advance");Finish("COMPLETE reload time="+time.ToString("o"));}
    if(Mode=="midnight" && time>=new DateTime(2013,5,9,0,10,0))Finish("COMPLETE midnight time="+time.ToString("o"));
    if(!finished)WriteFrame(entered);
    return;
   }
   if(!submitted) {
    submitted=true;measureStart=entered;RenderStart=RenderFrames;
    if(!Frozen)Put(s,"m_simulationTime",new DateTime(2013,5,8,23,30,0));
    if(Frozen)Submit((Pair)pairs[next++]);
    else {
     int count=Number("count",500),hard=Number("hard_od",0);
     Submit((Pair)pairs[hard]);for(int i=0;i<500 && pending.Count<count;i++)if(i!=hard)Submit((Pair)pairs[i]);
    }
    Log("SUBMITTED count="+pending.Count+" clock="+Clock(state).ToString("o"));
   }
   if(Mode=="save" && saved){Finish("COMPLETE save");return;}
   if(Mode=="save" && !saved && entered-measureStart>=1) {
    saved=true;
    int active=0;foreach(Request r in pending)if(r.Job!=null && (int)Get(r.Job,"Completed")==0)active++;
    if(active==0)throw new Exception("Save fixture has no pending requests");
    string path=Path.GetFullPath(Root+"profile/Saves/AsyncRoundtrip.save");
    object error=state.GetType().GetMethod("SaveToFile",F).Invoke(state,new object[]{path});
    if(error!=null)throw new Exception("SaveToFile: "+error);
    foreach(Request r in pending)if(r.Job!=null && ((int)Get(r.Job,"Completed")==0 || !(bool)Get(r.Action,"m_ready")))throw new Exception("Save barrier left an unfinished request");
    Log("SAVE_DRAIN_OK pending="+active+" bytes="+new FileInfo(path).Length);
    return; // Observe rendering on the frame after synchronous SaveToFile.
   }
   if(Frozen)Collect((Request)pending[pending.Count-1]);
   else {
    int visits=Math.Min(pending.Count,32);
    for(int i=0;i<visits;i++){if(pollCursor>=pending.Count)pollCursor=0;Collect((Request)pending[pollCursor++]);}
   }
   if(Frozen && completed==pending.Count) {
    if(next<Number("sample",500))Submit((Pair)pairs[next++]);
    else {
     Log("SCENARIO_COMPLETE "+evaluation.ToString("HH:mm")+" total="+completed);scenario++;
     if(scenario<3){evaluation=Times[scenario];Call("Changed");next=0;Submit((Pair)pairs[next++]);}
     else Finish("COMPLETE sequential "+Number("sample",500)+"x3");
    }
   }else if(!Frozen && completed==pending.Count && Drained() && entered-measureStart>=Number("minimum_seconds",10))Finish("COMPLETE load "+completed+" drained=true");
   if(!finished) {
    if(entered-lastStatus>=5){lastStatus=entered;var r=(Request)pending[pending.Count-1];Log("PROGRESS completed="+completed+" last="+r.Pair.Index+" calls="+(r.Job==null?0:Get(r.Job,"Searches"))+" sets="+(r.Job==null?0:Get(r.Job,"Sets")));}
    WriteFrame(entered);
   }
   if(entered-startWall>1200)Finish("ERROR watchdog");
  }catch(Exception e){Finish("ERROR "+e);}
 }
 static void Finish(string message) {
  finished=true;Frozen=false;Log(message);Log("TRANSIT_WAIT calls="+transitWaits+" max_ms="+Num(maxTransitWaitMs));Log("RENDER frames="+RenderFrames+" device="+UnityEngine.SystemInfo.graphicsDeviceVersion);Log("RENDER_MEASURED frames="+(RenderFrames-RenderStart)+" last_age_ms="+Num((Wall.Elapsed.TotalSeconds-LastRenderWall)*1000));if(rows!=null)rows.Close();if(frames!=null)frames.Close();UnityEngine.Application.Quit();
 }
}
public class ProbeRenderWitness:UnityEngine.MonoBehaviour {
 void OnPostRender(){AsyncGameDriver.RecordRender();}
}
