using System;
using System.IO;
using System.Reflection;
using System.Collections;
using System.Runtime.Serialization;

// Runs helper IL emitted into the real isolated game assembly, against actual
// native field and action layouts. Disk serializer and queue are explicit seams.
public static class AutosaveInstalledProbe {
 public static ArrayList Queue=new ArrayList();public static int Writes;public static DateTime SavedAt;
 public static string Profile;
 public static string PersistentPath(){return Profile;}
 public static void Enqueue(object value){Queue.Add(value);}
 public static string Write(object state,string file){Writes++;SavedAt=(DateTime)Get(state,"m_simulationTime");Set(state,"m_lastMapName",file);File.WriteAllText(file,"isolated-native-seam");return null;}
 static readonly BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
 static FieldInfo Field(Type type,string name){for(;type!=null;type=type.BaseType){FieldInfo f=type.GetField(name,F|BindingFlags.DeclaredOnly);if(f!=null)return f;}throw new MissingFieldException(name);}
 static void Set(object value,string name,object field){Field(value.GetType(),name).SetValue(value,field);}
 static object Get(object value,string name){return Field(value.GetType(),name).GetValue(value);}
 static object New(Assembly a,string type){return FormatterServices.GetUninitializedObject(a.GetType(type,true));}
 static object Call(Type type,string method,params object[] args){return type.GetMethod(method,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);}
 static void Check(bool yes,string label){if(!yes)throw new Exception(label);}
 public static int Main(string[] args){try{return Run(args);}catch(Exception e){while(e.InnerException!=null)e=e.InnerException;Console.WriteLine("FAIL: "+e.GetType().Name+": "+e.Message);return 1;}}
 static int Run(string[] args){
  Assembly a=Assembly.LoadFrom(Path.Combine(args[0],"Assembly-CSharp.dll"));Type helper=a.GetType("CIM2AutosaveV1",true);
  Profile=Path.Combine(args[0],"profile");
  if(args.Length>1&&args[1]!="single")return Multiplayer(a,helper,args[0],args[1]=="sync-mp");
  object state=New(a,"GameState"),player=New(a,"LocalPlayer"),manager=New(a,"ActionManager");
  object playerData=New(a,"PlayerData");Set(playerData,"m_name","isolated-probe");Set(player,"m_playerData",playerData);
  Set(state,"m_localPlayer",player);Set(state,"m_actionManager",manager);Set(state,"m_gameStarted",true);Set(state,"m_simulationSpeed",1);Set(state,"m_simulationTime",new DateTime(2013,5,29,23,58,59));
  a.GetType("SessionData").GetField("m_loadingState").SetValue(null,100);
  Call(helper,"Step",state,0,false);Check(Queue.Count==0,"installed scheduler queued before 23:59");Set(state,"m_simulationTime",new DateTime(2013,5,29,23,59,0));Call(helper,"Step",state,1000,false);
  Check(Queue.Count==1,"installed scheduler did not queue day-end action");object action=Queue[0];Queue.Clear();
  Set(state,"m_simulationTime",new DateTime(2013,5,29,23,59,1));MethodInfo apply=a.GetType("SaveGameAction").GetMethod("ApplyAction");apply.Invoke(action,new object[]{state});
  Check((bool)Get(state,"m_saveRequested"),"installed admission hook did not reach native save assignment");
  string alias=(string)Get(state,"m_saveFileName");string result=(string)Call(helper,"Save",state,Path.Combine(args[0],"profile",alias));
  Check(result==null&&Writes==1,"installed helper did not invoke bound native SaveToFile seam");
  Check(SavedAt==new DateTime(2013,5,29,23,59,1),"installed daily save slipped beyond the 23:59 minute");
  string target=Path.GetFullPath(Path.Combine(args[0],"profile/Saves/秋山市_130529_Wed.save"));Check(File.Exists(target),"installed Unicode/default daily destination mismatch");Check(Path.GetFullPath((string)Get(state,"m_lastMapName"))==target,"installed last save path stale");Set(state,"m_saveRequested",false);Set(state,"m_saveFileName",null);
  Call(helper,"Step",state,2000,false);Check(Queue.Count==0,"installed helper duplicated game day");
  Call(helper,"Step",state,62000,false);Check(Queue.Count==1,"installed quick timer not persisted");action=Queue[0];Queue.Clear();apply.Invoke(action,new object[]{state});alias=(string)Get(state,"m_saveFileName");result=(string)Call(helper,"Save",state,Path.Combine(args[0],"profile",alias));Check(result==null&&Writes==2&&File.Exists(Path.Combine(args[0],"profile/Saves/quicksave.save")),"installed quicksave did not bind native path");
  Set(state,"m_saveRequested",false);Set(state,"m_saveFileName",null);Call(helper,"Step",state,63000,false);Call(helper,"Step",state,123000,false);Check(Queue.Count==1,"installed next interval request missing");action=Queue[0];Queue.Clear();Call(helper,"Reset");Check(!(bool)Call(helper,"Admit",action,state),"installed reset failed to cancel stale queued own action");
  Console.WriteLine("Installed real-game-layout helper, native ApplyAction assignment, native SaveToFile binding, Unicode day name, quicksave and reset passed (isolated queue/disk seams; no rendered game)");return 0;
 }
 static object State(Assembly a,Type helper,string profile,int local){
  Call(helper,"Reset");Profile=profile;Directory.CreateDirectory(Path.Combine(Profile,"Saves"));Queue.Clear();
  object state=New(a,"GameState"),manager=New(a,"ActionManager");Array players=Array.CreateInstance(a.GetType("PlayerBase",true),2);
  for(int i=0;i<2;i++){object p=New(a,i==local?"LocalPlayer":"RemotePlayer"),data=New(a,"PlayerData");Set(data,"m_index",i);Set(data,"m_name",i==0?"host":"client");Set(p,"m_playerData",data);Set(p,"m_gameState",state);players.SetValue(p,i);}
  Set(state,"m_players",players);Set(state,"m_localPlayer",players.GetValue(local));Set(state,"m_actionManager",manager);Set(manager,"m_gameState",state);
  Set(state,"m_gameStarted",true);Set(state,"m_simulationSpeed",1);Set(state,"m_simulationTime",new DateTime(2013,5,29,23,58,59));Set(state,"m_lastMapName","Saves/秋山市_测试.save");
  a.GetType("SessionData").GetField("m_multiPlayer").SetValue(null,true);a.GetType("SessionData").GetField("m_loadingState").SetValue(null,100);
  Type sync=a.GetType("CIM2MultiplayerSync");
  if(sync!=null){Check((int)Call(sync,"AutosaveStatus",state,-1)==0,"sync cannot schedule before handshake");object context=Field(sync,"Current").GetValue(null);Set(context,"Identity","native-save-wire");Call(sync,"OnControl",state,1,1-local,-1,"native-save-wire");Check((int)Call(sync,"AutosaveStatus",state,-1)==1,"matching actual sync handshake permits native request");}
  Call(helper,"Step",state,0,false);return state;
 }
 static byte[] Encode(Assembly a,object action,object player,int frame){
  Set(action,"m_frameIndex",frame);MemoryStream stream=new MemoryStream();
  a.GetType("DataSerializer",true).GetMethod("Serialize",F).Invoke(null,new object[]{stream,true,128,Field(a.GetType("GameState"),"FILE_VERSION").GetValue(null),player,action});return stream.ToArray();
 }
 static object Decode(Assembly a,byte[] raw,object player){return a.GetType("DataSerializer",true).GetMethod("Deserialize",F).Invoke(null,new object[]{new MemoryStream(raw,false),true,128,player});}
 static string Finish(Assembly a,Type helper,object state,object action,int frame,bool sync,int time){
  a.GetType("SaveGameAction").GetMethod("ApplyAction",F).Invoke(action,new object[]{state});
  string alias=(string)Get(action,"m_filename");Check((bool)Get(state,"m_saveRequested"),"native MP admission freezes simulation");
  if(sync){
   Check(Get(state,"m_saveFileName")==null,"actual installed helper waits before native filename publication");Call(helper,"Step",state,time-1,false);Check(Get(state,"m_saveFileName")==null,"unconfirmed MP1 action cannot expose a native save callback");
   Type repair=a.GetType("CIM2MultiplayerSync");object context=Field(repair,"Current").GetValue(null);Set(context,"WaitingFrame",frame);Set(context,"WaitingDigest","save-wire-receipt");
   int local=(int)Get(Get(Get(state,"m_localPlayer"),"m_playerData"),"m_index");Call(repair,"OnControl",state,2,1-local,frame,"save-wire-receipt");
   Check((int)Call(repair,"AutosaveStatus",state,frame)==1,"actual receipt comparison confirms the exact MP1 frame");Call(helper,"Step",state,time,false);
  }
  Check((string)Get(state,"m_saveFileName")==alias,"native MP chain publishes the serialized alias");
  int before=Writes;string result=(string)Call(helper,"Save",state,Path.Combine(Profile,alias));Check(result==null&&Writes==before+1,"MP1 request reaches native SaveToFile disk seam");
  Set(state,"m_saveRequested",false);Set(state,"m_saveFileName",null);return (string)Get(state,"m_lastMapName");
 }
 static int Multiplayer(Assembly a,Type helper,string root,bool sync){
  Check(IntPtr.Size==4,"native MP serializer probe must run x86");Check((a.GetType("CIM2MultiplayerSync")!=null)==sync,"probe mode matches installed sync repair");
  string hostProfile=Path.Combine(root,"host-profile"),clientProfile=Path.Combine(root,"client-profile");
  object host=State(a,helper,hostProfile,0);Set(host,"m_simulationTime",new DateTime(2013,5,29,23,59,1));Call(helper,"Step",host,1000,false);
  Check(Queue.Count==1,"actual installed MP host emits exactly one daily request");object daily=Queue[0];Queue.Clear();string dailyAlias=(string)Get(daily,"m_filename");
  Check(dailyAlias.StartsWith("Saves/CIM2_AUTOSAVE_MP1_D_20130529_",StringComparison.Ordinal),"daily MP1 request includes the authoritative calendar date");
  byte[] dailyWire=Encode(a,daily,Get(host,"m_localPlayer"),23);string hostDaily=Finish(a,helper,host,daily,23,sync,1600);
  Check(Path.GetFullPath(hostDaily)==Path.GetFullPath(Path.Combine(hostProfile,"Saves/秋山市_130529_Wed.save")),"host resolves daily destination inside its own profile");
  Call(helper,"Step",host,2000,false);Call(helper,"Step",host,62000,false);Check(Queue.Count==1,"actual installed MP host emits one timed quick request");object quick=Queue[0];Queue.Clear();string quickAlias=(string)Get(quick,"m_filename");
  byte[] quickWire=Encode(a,quick,Get(host,"m_localPlayer"),24);string hostQuick=Finish(a,helper,host,quick,24,sync,63000);
  Check(Path.GetFullPath(hostQuick)==Path.GetFullPath(Path.Combine(hostProfile,"Saves/quicksave.save")),"host quicksave destination is local");
  object client=State(a,helper,clientProfile,1);Set(client,"m_simulationTime",new DateTime(2013,5,29,23,59,1));Call(helper,"Step",client,60000,false);Check(Queue.Count==0,"actual installed client does not issue duplicate automatic requests");
  object remoteHost=((Array)Get(client,"m_players")).GetValue(0),decoded=Decode(a,dailyWire,remoteHost);
  Check(decoded.GetType()==a.GetType("SaveGameAction")&&!Object.ReferenceEquals(decoded,daily),"native DataSerializer creates a new SaveGameAction");
  Check((int)Get(decoded,"m_frameIndex")==23&&Object.ReferenceEquals(Get(decoded,"m_player"),remoteHost)&&(string)Get(decoded,"m_filename")==dailyAlias,"native daily roundtrip preserves frame, receiving player identity and exact MP1 filename");
  string clientDaily=Finish(a,helper,client,decoded,23,sync,61000);Check(Path.GetFullPath(clientDaily)==Path.GetFullPath(Path.Combine(clientProfile,"Saves/秋山市_130529_Wed.save")),"deserialized request resolves a different client profile destination");
  Check(!Object.Equals(hostDaily,clientDaily)&&File.Exists(hostDaily)&&File.Exists(clientDaily),"both peer-local daily outputs exist at distinct paths");
  decoded=Decode(a,quickWire,remoteHost);Check((int)Get(decoded,"m_frameIndex")==24&&Object.ReferenceEquals(Get(decoded,"m_player"),remoteHost)&&(string)Get(decoded,"m_filename")==quickAlias,"native quick roundtrip preserves frame, player and exact MP1 filename");
  string clientQuick=Finish(a,helper,client,decoded,24,sync,62000);Check(Path.GetFullPath(clientQuick)==Path.GetFullPath(Path.Combine(clientProfile,"Saves/quicksave.save"))&&File.Exists(hostQuick)&&File.Exists(clientQuick),"received quick request writes both independent local profiles");
  Console.WriteLine("NATIVE_MP1_ROUNDTRIP sync="+sync+" serializer=original frame_player_filename=preserved daily_bytes="+dailyWire.Length+" quick_bytes="+quickWire.Length+" host_daily="+hostDaily+" client_daily="+clientDaily+" native_save_disk_seam=true actual_world_serialization=false");return 0;
 }
}
