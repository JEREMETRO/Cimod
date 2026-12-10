using System;
using System.IO;
using System.Reflection;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
public static class OdBenchmarkDriver {
 static readonly BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static readonly string Root=Path.GetDirectoryName(typeof(OdBenchmarkDriver).Assembly.Location)+"/../../";
 public static bool Running=false,Done=false;
 static int calls;static bool reachable;static DateTime clock;
 static object Get(object o,string n){return MidnightDriver.Field(o,n);}
 static void Put(object o,string n,object v){for(Type t=o.GetType();t!=null;t=t.BaseType){FieldInfo f=t.GetField(n,F);if(f!=null){f.SetValue(o,v);return;}}throw new Exception(n);}
 static object Copy(object o){return typeof(object).GetMethod("MemberwiseClone",F).Invoke(o,null);}
 static void Log(string s){File.AppendAllText(Root+"benchmark-progress.log",DateTime.UtcNow.ToString("o")+" "+s+"\n");}
 public static DateTime GameTime(object state){return Running?clock:(DateTime)Get(state,"m_simulationTime");}
 public static void Prepared(bool result,object action){if(Running){reachable=result;if(!result)calls=0;}}
 public static void Retry(){if(Running)calls++;}
 class Stop {public uint Id; public ArrayList Starts=new ArrayList(),Ends=new ArrayList();}
 static Array Entries(Type item,ArrayList segments,int offset) {
  Array result=Array.CreateInstance(item,segments.Count);
  for(int i=0;i<segments.Count;i++){object x=Activator.CreateInstance(item);Put(x,"m_segment",segments[i]);Put(x,"m_offset",offset);result.SetValue(x,i);}return result;
 }
 public static void Before(object action,object layer) {
  if(Running||Done||!File.Exists(Root+"benchmark.flag"))return;
  Array start=Get(action,"m_startSegments") as Array;if(start==null)return;
  object state=null;
  foreach(object entry in start){object line=Get(Get(entry,"m_segment"),"m_line");if(line!=null){state=Get(line,"m_gameState");break;}}
  if(state==null || (DateTime)Get(state,"m_simulationTime")<new DateTime(2013,5,9,0,0,0))return;
  Running=true;clock=new DateTime(2013,5,9,3,0,0);
  try {
   Type at=action.GetType(),helper=at.Assembly.GetType("CIM2ArrivalMargin"),itemType=at.GetNestedType("SegmentItem",F);
   ArrayList lines=new ArrayList();Hashtable visited=new Hashtable();
   for(object l=Get(Get(state,"m_transportManager"),"m_firstLine");l!=null&&!visited.ContainsKey(l);l=Get(l,"m_nextLine")){visited.Add(l,true);lines.Add(l);}
   Random rng=new Random(20260926);
   for(int i=lines.Count-1;i>0;i--){int j=rng.Next(i+1);object temp=lines[i];lines[i]=lines[j];lines[j]=temp;}
   long minute=600000000L,day=1440*minute;
   using(StreamWriter selected=new StreamWriter(Root+"benchmark-lines.csv")) {
    selected.WriteLine("object_id,line_number,return_minutes,rows_before,rows_after");
    for(int i=0;i<lines.Count/2;i++) {
     object line=lines[i];long duration=(long)Get(line,"m_estimatedDuration")-(long)Get(line,"m_departureOffset");duration=((duration+5*minute-1)/(5*minute))*(5*minute);
     Array tables=(Array)Get(line,"m_timeTables");Array replacement=Array.CreateInstance(tables.GetType().GetElementType(),tables.Length);int before=0,after=0;
     for(int j=0;j<tables.Length;j++) {
      object table=tables.GetValue(j);if(table==null)continue;object copy=Copy(table);Array rows=(Array)Get(table,"m_rows");ArrayList kept=new ArrayList();
      foreach(object row in rows){before++;long dep=(long)Get(row,"m_departure"),local=dep%day;if(local>=360*minute && local+duration<=day){kept.Add(row);after++;}}
      Array array=Array.CreateInstance(rows.GetType().GetElementType(),kept.Count);for(int k=0;k<kept.Count;k++)array.SetValue(kept[k],k);Put(copy,"m_rows",array);replacement.SetValue(copy,j);
     }
     Put(line,"m_timeTables",replacement);
     selected.WriteLine(Get(line,"m_objectID")+","+Get(line,"m_number")+","+(duration/minute)+","+before+","+after);
    }
   }
   helper.GetMethod("ResetWindowCache",F).Invoke(null,null);
   Hashtable physical=new Hashtable();
   foreach(object line in lines) {
    Array stops=(Array)Get(line,"m_stops");if(stops==null)continue;
    for(int i=1;i<stops.Length;i++) {
     object stop=stops.GetValue(i),data=Get(stop,"m_stop");if(data==null || !(bool)data.GetType().GetMethod("CanStopHere",F).Invoke(data,null))continue;
     uint id=(uint)Get(data,"m_objectID");Stop record=physical[id] as Stop;if(record==null){record=new Stop();record.Id=id;physical.Add(id,record);}
     object origin=Get(stop,"m_segment"),dest=Get(stops.GetValue(i-1),"m_segment");if(origin!=null)record.Starts.Add(origin);if(dest!=null)record.Ends.Add(dest);
    }
   }
   ArrayList stations=new ArrayList();foreach(Stop station in physical.Values)if(station.Starts.Count>0&&station.Ends.Count>0)stations.Add(station);
   stations.Sort(new StopOrder());Hashtable pairs=new Hashtable();
   Log("BEGIN lines="+lines.Count+" closed="+(lines.Count/2)+" stations="+stations.Count+" seed=20260926 time="+clock.ToString("o"));
   using(StreamWriter result=new StreamWriter(Root+"benchmark-od.csv")) {
    result.WriteLine("time,od,origin,destination,preflight,native_calls,success,seconds,ready,request_cleared");result.Flush();
    foreach(DateTime testTime in new DateTime[]{new DateTime(2013,5,9,3,0,0),new DateTime(2013,5,8,23,30,0),new DateTime(2013,5,9,5,30,0)}) {
     clock=testTime;helper.GetMethod("ResetWindowCache",F).Invoke(null,null);
     object snapshot=helper.GetMethod("GetWindow",F).Invoke(null,new object[]{state,180,30});
     if((long)Get(snapshot,"Bucket")!=clock.Ticks/(5*minute))throw new Exception("Benchmark clock mismatch");
     Log("SCENARIO "+clock.ToString("o")+" active="+((Hashtable)Get(snapshot,"Lines")).Count);
     rng=new Random(20260926);for(int k=lines.Count-1;k>0;k--)rng.Next(k+1);pairs.Clear();
    for(int i=0;i<500;i++) {
     Stop o,d;string key;
     do{o=(Stop)stations[rng.Next(stations.Count)];d=(Stop)stations[rng.Next(stations.Count)];key=o.Id+":"+d.Id;}while(o==d || pairs.ContainsKey(key));pairs.Add(key,true);
     object task=Activator.CreateInstance(at);Put(task,"m_startSegments",Entries(itemType,o.Starts,-1));Put(task,"m_endSegments",Entries(itemType,d.Ends,0));Put(task,"m_groupPenalty",(uint)102400);Put(task,"m_qualityPenalty",(uint)10);Put(task,"m_costPenalty",(uint)10);Put(task,"m_randomSeed",(ulong)(20260926+i));
     calls=1;reachable=true;Stopwatch watch=Stopwatch.StartNew();at.GetMethod("Execute",F).Invoke(task,new object[]{layer});watch.Stop();
     Array path=Get(task,"m_result") as Array;bool success=path!=null&&path.Length>0,ready=(bool)Get(task,"m_ready"),cleared=Get(task,"m_startSegments")==null&&Get(task,"m_endSegments")==null;
     if(!ready||!cleared)throw new Exception("Request cleanup failed at OD "+i);
     result.WriteLine(clock.ToString("HH:mm")+","+i+","+o.Id+","+d.Id+","+reachable+","+calls+","+success+","+watch.Elapsed.TotalSeconds.ToString("F6",CultureInfo.InvariantCulture)+","+ready+","+cleared);result.Flush();
     if(i%25==0)Log("OD "+i+" calls="+calls+" success="+success+" seconds="+watch.Elapsed.TotalSeconds.ToString("F3",CultureInfo.InvariantCulture));
    }
   }
   }
   Log("COMPLETE 500 OD x 3 times");
  } catch(Exception e){Log("ERROR "+e);}
  finally {Running=false;Done=true;UnityEngine.Application.Quit();}
 }
 class StopOrder:IComparer {public int Compare(object a,object b){return ((Stop)a).Id.CompareTo(((Stop)b).Id);}}
}
