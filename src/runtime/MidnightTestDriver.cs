using System;
using System.IO;
using System.Reflection;
using System.Threading;
public static class MidnightDriver {
 static readonly string Root=Path.GetDirectoryName(typeof(MidnightDriver).Assembly.Location)+"/../../";
 static readonly BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static readonly object Gate=new object();
 static DateTime boot=DateTime.UtcNow,last=DateTime.MinValue;
 static bool loaded=false,done=false;
 static int failures=0,boards=0,retries=0;
 public static void Background(){UnityEngine.Application.runInBackground=true;}
 public static object Field(object obj,string name) {
  if(obj==null)return null;
  for(Type t=obj.GetType();t!=null;t=t.BaseType){FieldInfo f=t.GetField(name,Flags);if(f!=null)return f.GetValue(obj);}
  return null;
 }
 static void Log(string text) {lock(Gate)File.AppendAllText(Root+"trace.log",DateTime.UtcNow.ToString("o")+" "+text+"\n");}
 public static void Menu(object menu) {try {
  Background();
  if(loaded || Field(menu,"m_mainMenu")==null || (DateTime.UtcNow-boot).TotalSeconds<3)return;
  loaded=true;Log("LOAD_BEGIN");
  menu.GetType().GetMethod("OnLoadGame",Flags).Invoke(menu,new object[]{AsyncGameDriver.Enabled?AsyncGameDriver.LoadPath():Path.GetFullPath(Root+"profile/Saves/TestCity.save")});
 }catch(Exception e){Log("MENU_ERROR "+e);}}
 public static void Tick(object state) {try {
  if(AsyncGameDriver.Enabled){AsyncGameDriver.Tick(state);return;}
  DateTime now=(DateTime)Field(state,"m_simulationTime");
  if(now.Year==2013)state.GetType().GetField("m_simulationSpeed",Flags).SetValue(state,3);
  if((DateTime.UtcNow-last).TotalSeconds>=1){last=DateTime.UtcNow;Log("TICK "+now.ToString("o")+" frame="+Field(state,"m_simulationFrame")+" failed="+failures+" boards="+boards+" retries="+retries);}
  if(!done && now>=new DateTime(2013,5,9,0,10,0)){done=true;Log("PASSED_MIDNIGHT "+now.ToString("o"));UnityEngine.Application.Quit();}
 }catch(Exception e){Log("TICK_ERROR "+e);}}
 public static void Board(long result,object line,int index,long arrival) {try {
  if(OdBenchmarkDriver.Running || result>=0)return;
  int n=Interlocked.Increment(ref boards);if(n>12 && n%10000!=0)return;
  Array stops=(Array)Field(line,"m_stops");object stop=stops==null?null:stops.GetValue(index);
  Log("BOARD_REJECT n="+n+" line="+Field(line,"m_number")+" id="+Field(line,"m_objectID")+" index="+index+" arrival="+new DateTime(arrival).ToString("o")+" offset="+Field(stop,"m_timeOffset")+" dirty="+Field(stop,"m_pathDirty")+" pending="+(Field(stop,"m_pathFind")!=null));
  if(n<=3 && stops!=null)for(int j=0;j<=index;j++){
   object p=stops.GetValue(j);Log("PREFIX j="+j+" offset="+Field(p,"m_timeOffset")+" dirty="+Field(p,"m_pathDirty")+" pending="+(Field(p,"m_pathFind")!=null)+" ready="+Field(Field(p,"m_pathFind"),"m_ready")+" waypoint="+Field(Field(Field(p,"m_stop"),"m_prefabObject"),"m_waypoint"));
  }

 }catch(Exception e){Log("BOARD_ERROR "+e);}}
 public static void Failure(int result,object action) {try {
  if(OdBenchmarkDriver.Running || result<0)return;int n=Interlocked.Increment(ref failures);if(n>12 && n%10000!=0)return;
  Array path=(Array)Field(action,"m_result");object node=path==null?null:path.GetValue(result);object line=Field(node,"m_line");
  Log("PATH_REJECT n="+n+" pathIndex="+result+" pathLength="+(path==null?0:path.Length)+" line="+Field(line,"m_number")+" stop="+Field(node,"m_stopIndex"));
 }catch(Exception e){Log("FAILURE_ERROR "+e);}}
 public static void Retry(){if(OdBenchmarkDriver.Running)return;int n=Interlocked.Increment(ref retries);if(n<=8 || n%10000==0)Log("RETRY "+n);}
}
