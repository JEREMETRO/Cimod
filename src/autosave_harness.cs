using System;
using System.IO;
using System.Reflection;
using System.Collections;
using System.Threading;

// Deliberately small native seam: production runtime is compiled unchanged.
public class PlayerData {public int m_index;}
public class PlayerBase {public PlayerData m_playerData=new PlayerData();public bool m_kicked,m_disconnected;}
public class ActionManager {
 public class PlayerAction {public PlayerBase m_player;public int m_frameIndex;}
 public static object NativeGate=new object();public static ManualResetEvent EnteredQueue;
 public ArrayList Queue=new ArrayList();
 public void AddAction(PlayerAction action){if(EnteredQueue!=null)EnteredQueue.Set();lock(NativeGate){Queue.Add(action);}}
}
public class SaveGameAction:ActionManager.PlayerAction {
 public string m_filename;
 public SaveGameAction(string name,PlayerBase p){m_filename=name;m_player=p;}
}
public static class SessionData {public static bool m_editorMode,m_multiPlayer; public static int m_loadingState=100;}
public class GameState {
 public bool m_gameStarted=true,m_saveRequested;
 public object m_loadingThread,m_progressDialog;
 public int m_simulationSpeed=1;
 public DateTime m_simulationTime=new DateTime(2013,5,29,23,58,58);
 public PlayerBase m_localPlayer=new PlayerBase();
 public PlayerBase[] m_players;
 public ActionManager m_actionManager=new ActionManager();
 public string m_lastMapName="original.save",m_saveFileName;
 public string m_originalMapName;
 public int Writes;public DateTime SavedAt;public string Failure;public bool Throw,NoFile,LeaveTemp;
 public string SaveToFile(string path){Writes++;SavedAt=m_simulationTime;m_lastMapName=path;if(LeaveTemp)File.WriteAllText(path+".tmp","partial");if(Throw)throw new IOException("disk failure");if(Failure!=null)return Failure;if(!NoFile)File.WriteAllText(path,"native-save");return null;}
}
namespace UnityEngine {
 public static class Application {public static string persistentDataPath;}
 public struct Vector3 {public float x,y,z;}
 public static class Input {public static bool anyKey;public static Vector3 mousePosition;public static float scroll;public static float GetAxis(string name){return scroll;}}
}
public static class AutosaveTests {
 static int Count;
 static void Check(bool yes,string text){Count++;if(!yes)throw new Exception(text);}
 static void Set(string name,object value){typeof(CIM2AutosaveV1).GetField(name,BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,value);}
 static bool Activity(){return (bool)typeof(CIM2AutosaveV1).GetMethod("Activity",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,null);}
 static SaveGameAction Pop(GameState s){SaveGameAction a=(SaveGameAction)s.m_actionManager.Queue[0];s.m_actionManager.Queue.RemoveAt(0);return a;}
 static void Apply(GameState s,SaveGameAction a){if(CIM2AutosaveV1.Admit(a,s)&&!s.m_saveRequested){s.m_saveRequested=true;s.m_saveFileName=a.m_filename;}}
 static string Finish(GameState s){string name=Path.Combine(UnityEngine.Application.persistentDataPath,s.m_saveFileName);s.m_saveFileName=null;string result=CIM2AutosaveV1.Save(s,name);s.m_saveRequested=false;return result;}
 static GameState Start(bool quick,bool daily,string city,string dir){CIM2AutosaveV1.Reset();Set("quickOverride",quick);Set("dailyOverride",daily);Set("intervalOverride",1);Set("cityOverride",city);Set("directoryOverride",dir);GameState s=new GameState();CIM2AutosaveV1.Step(s,0);return s;}
 public static int Main(string[] args){try{return Run(args);}catch(Exception e){Console.WriteLine("FAIL: "+e.Message+" after "+Count);return 1;}}
 static int Run(string[] args){
  string root=Path.GetFullPath(args[0]);UnityEngine.Application.persistentDataPath=root;Directory.CreateDirectory(Path.Combine(root,"Saves"));
  foreach(string f in Directory.GetFiles(root,"*.save",SearchOption.AllDirectories))File.Delete(f);
  foreach(string f in Directory.GetFiles(root,"CIM2_AUTOSAVE_*.tmp",SearchOption.AllDirectories))File.Delete(f);
  // Overrides are test-only partial definitions, absent from the template build.
  GameState boundary=Start(false,true,"MinuteBoundary","");boundary.m_simulationTime=new DateTime(2013,5,29,23,58,59);CIM2AutosaveV1.Step(boundary,1);Check(boundary.m_actionManager.Queue.Count==0,"daily does not queue before 23:59");
  boundary.m_simulationTime=new DateTime(2013,5,29,23,59,0);CIM2AutosaveV1.Step(boundary,2);Check(boundary.m_actionManager.Queue.Count==1,"daily queues at 23:59:00 before midnight");boundary.m_simulationTime=boundary.m_simulationTime.AddSeconds(1);Apply(boundary,Pop(boundary));Check(Finish(boundary)==null,"23:59 daily native save completes");Check(boundary.SavedAt.Hour==23&&boundary.SavedAt.Minute==59&&boundary.SavedAt.Date==new DateTime(2013,5,29),"one-frame queue delay still saves the current day at 23:59");Check(File.Exists(Path.Combine(root,"Saves/MinuteBoundary_130529_Wed.save")),"23:59 filename uses the saved simulation date");
  boundary.m_simulationTime=new DateTime(2013,5,29,23,59,50);CIM2AutosaveV1.Step(boundary,3);Check(boundary.m_actionManager.Queue.Count==0,"daily cannot repeat later in the same 23:59 minute");boundary.m_simulationTime=new DateTime(2013,5,30,23,58,59);CIM2AutosaveV1.Step(boundary,4);Check(boundary.m_actionManager.Queue.Count==0,"next daily waits until the next 23:59");boundary.m_simulationTime=new DateTime(2013,5,30,23,59,0);CIM2AutosaveV1.Step(boundary,5);Check(boundary.m_actionManager.Queue.Count==1,"next day also queues exactly at 23:59");
  boundary=Start(false,true,"SkippedSecond","");boundary.m_simulationTime=new DateTime(2013,5,29,23,59,10);CIM2AutosaveV1.Step(boundary,1);Check(boundary.m_actionManager.Queue.Count==1,"skipping the exact boundary second still saves within 23:59");
  boundary=Start(false,true,"LoadedLate","");boundary.m_simulationTime=new DateTime(2013,5,29,23,59,30);CIM2AutosaveV1.Reset();CIM2AutosaveV1.Step(boundary,1);Check(boundary.m_actionManager.Queue.Count==1,"loading during 23:59 requests that day's save immediately");
  GameState idle=Start(true,false,"","");Set("intervalOverride",10);idle.m_simulationSpeed=0;CIM2AutosaveV1.Step(idle,0);CIM2AutosaveV1.Step(idle,300000);CIM2AutosaveV1.Step(idle,600000);Check(idle.m_actionManager.Queue.Count==0,"paused idle stops after five minutes");CIM2AutosaveV1.Step(idle,600000,true);CIM2AutosaveV1.Step(idle,899999);Check(idle.m_actionManager.Queue.Count==0,"activity does not retroactively count idle time");CIM2AutosaveV1.Step(idle,900000);Check(idle.m_actionManager.Queue.Count==1,"paused activity resumes timer for five minutes");
  GameState s=Start(true,false,"","");CIM2AutosaveV1.Step(s,30000);s.m_simulationSpeed=0;CIM2AutosaveV1.Step(s,59999);Check(s.m_actionManager.Queue.Count==0,"interval has not elapsed");CIM2AutosaveV1.Step(s,60000);Check(s.m_actionManager.Queue.Count==1,"paused planning still counts real seconds");
  SaveGameAction auto=Pop(s);SaveGameAction manual=new SaveGameAction("Saves/quicksave.save",s.m_localPlayer);Apply(s,manual);Apply(s,auto);Check(s.m_saveRequested&&s.m_saveFileName==manual.m_filename,"manual action wins over stale automatic action");Check(Finish(s)==null,"native manual success");CIM2AutosaveV1.Step(s,90000);Check(s.m_actionManager.Queue.Count==0,"manual resets quick interval");CIM2AutosaveV1.Step(s,120000);Check(s.m_actionManager.Queue.Count==1,"manual full interval later");Apply(s,Pop(s));Check(Finish(s)==null,"automatic quicksave native path");
  s=Start(false,true,"秋山市",Path.Combine(root,"中文 空格,目录"));s.m_simulationTime=new DateTime(2013,5,30,0,0,2);CIM2AutosaveV1.Step(s,1000);Check(s.m_actionManager.Queue.Count==1,"cross-frame midnight detected");Apply(s,Pop(s));Check(Finish(s)==null,"daily save success");string expected=Path.Combine(root,"中文 空格,目录","秋山市_130529_Wed.save");Check(File.Exists(expected),"Unicode custom path and ended-day name");Check(s.m_lastMapName==expected,"last save path tracks final daily file");CIM2AutosaveV1.Step(s,2000);Check(s.m_actionManager.Queue.Count==0,"one daily save only");
  s=Start(false,true,"秋山市",Path.Combine(root,"中文 空格,目录"));s.m_simulationTime=new DateTime(2013,5,29,23,59,59);CIM2AutosaveV1.Step(s,1);Check(s.m_actionManager.Queue.Count==0&&s.Writes==0,"reload collision never overwrites existing day");
  s=Start(false,true,"Retry","");s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,1000);Apply(s,Pop(s));s.Throw=true;Check(Finish(s)!=null,"constructor/close-style exception caught");Check(s.m_lastMapName=="original.save","failure restores original last save path");CIM2AutosaveV1.Step(s,2000);Check(s.m_actionManager.Queue.Count==0,"failure backoff");s.Throw=false;CIM2AutosaveV1.Step(s,12000);Check(s.m_actionManager.Queue.Count==1,"failed day retries");Apply(s,Pop(s));Check(Finish(s)==null,"retry success");Check(File.Exists(Path.Combine(root,"Saves/Retry_130529_Wed.save")),"default game save directory");
  s=Start(true,true,"Busy","");s.m_simulationTime=s.m_simulationTime.AddSeconds(3);s.m_progressDialog=new object();CIM2AutosaveV1.Step(s,60000);Check(s.m_actionManager.Queue.Count==0,"menu save dialog blocks scheduler");s.m_progressDialog=null;CIM2AutosaveV1.Step(s,61000);Check(s.m_actionManager.Queue.Count==1,"daily prioritized after busy");auto=Pop(s);s.m_saveRequested=true;Check(!CIM2AutosaveV1.Admit(auto,s),"busy auto request skipped");s.m_saveRequested=false;CIM2AutosaveV1.Step(s,62000);Check(s.m_actionManager.Queue.Count==1,"busy day retried without loss");
  auto=Pop(s);CIM2AutosaveV1.Reset();Check(!CIM2AutosaveV1.Admit(auto,s),"reset cancels queued own action");
  s=Start(true,false,"","");CIM2AutosaveV1.Step(s,60000);Apply(s,Pop(s));CIM2AutosaveV1.Reset();int writesBefore=s.Writes;Check(Finish(s)==null&&s.Writes==writesBefore,"reset cancels already admitted callback without writing reserved alias");
  File.Delete(Path.Combine(root,"Saves/quicksave.save"));s=Start(true,false,"","");CIM2AutosaveV1.Step(s,60000);auto=Pop(s);Apply(s,auto);s.NoFile=true;Check(Finish(s)!=null,"null result without file is not completion");
  s=Start(true,false,"","");SessionData.m_multiPlayer=true;CIM2AutosaveV1.Step(s,100000);Check(s.m_actionManager.Queue.Count==0,"multiplayer excluded");SessionData.m_multiPlayer=false;CIM2AutosaveV1.Step(s,160000);Check(s.m_actionManager.Queue.Count==0,"return from inactive baseline resets clock");CIM2AutosaveV1.Step(s,220000);Check(s.m_actionManager.Queue.Count==1,"reactivated clock");
  s=Start(false,true,"Skip","");s.m_simulationTime=new DateTime(2013,6,1,0,0,1);for(int i=1;i<=3;i++){CIM2AutosaveV1.Step(s,i*1000);Check(s.m_actionManager.Queue.Count==1,"each crossed game day queued once");Apply(s,Pop(s));Check(Finish(s)==null,"crossed day completion");}CIM2AutosaveV1.Step(s,4000);Check(s.m_actionManager.Queue.Count==0,"all crossed days drained");
  s=Start(false,true,"ManualConflict","");s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,1000);Apply(s,Pop(s));Apply(s,new SaveGameAction("Saves/quicksave.save",s.m_localPlayer));Check(Finish(s)==null,"daily completes while F5 is deferred");CIM2AutosaveV1.Step(s,2000);Check(s.m_actionManager.Queue.Count==1,"F5 during daily save is retained even with quick timer disabled");Apply(s,Pop(s));Check(Finish(s)==null,"deferred F5 completes natively");
  s=Start(false,true,"MenuConflict","");s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,1000);Apply(s,Pop(s));string ownName=s.m_saveFileName;s.m_saveFileName="Saves/menu.save";Check(Finish(s)==null,"intervening menu save is native");CIM2AutosaveV1.Step(s,2000);Check(s.m_actionManager.Queue.Count==1,"intervening menu callback releases displaced automatic reservation");int prior=s.Writes;Check(CIM2AutosaveV1.Save(s,Path.Combine(root,ownName))==null&&s.Writes==prior,"displaced callback cannot write internal alias");
  s=Start(false,true,"Partial","");s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,1000);Apply(s,Pop(s));s.Throw=true;s.LeaveTemp=true;Check(Finish(s)!=null,"native temp failure reported");Check(Directory.GetFiles(Path.Combine(root,"Saves"),"CIM2_AUTOSAVE_*.tmp").Length==0,"failed daily native temp removed");
  s=Start(true,false,"","");CIM2AutosaveV1.Reset();CIM2AutosaveV1.Step(s,Int32.MaxValue-30000);CIM2AutosaveV1.Step(s,unchecked(Int32.MinValue+30000));Check(s.m_actionManager.Queue.Count==1,"monotonic tick signed wrap");
  CIM2AutosaveV1.Reset();Check(!Activity(),"first stationary pointer is not activity");UnityEngine.Input.mousePosition=new UnityEngine.Vector3{x=12,y=8};Check(Activity(),"pointer movement resumes planning timer");Check(!Activity(),"stationary pointer does not extend idle window");UnityEngine.Input.anyKey=true;Check(Activity(),"keyboard or held mouse button is activity");UnityEngine.Input.anyKey=false;UnityEngine.Input.scroll=1;Check(Activity(),"scroll wheel is activity");UnityEngine.Input.scroll=0;
  GameState threaded=Start(true,false,"","");ActionManager.EnteredQueue=new ManualResetEvent(false);ManualResetEvent haveNative=new ManualResetEvent(false);bool admitted=false;
  Thread simulation=new Thread(delegate(){lock(ActionManager.NativeGate){haveNative.Set();if(ActionManager.EnteredQueue.WaitOne(2000,false))admitted=CIM2AutosaveV1.Admit(new SaveGameAction("Saves/quicksave.save",threaded.m_localPlayer),threaded);}});simulation.IsBackground=true;simulation.Start();Check(haveNative.WaitOne(2000,false),"native lock acquired");Thread frame=new Thread(delegate(){CIM2AutosaveV1.Step(threaded,60000);});frame.IsBackground=true;frame.Start();Check(simulation.Join(3000)&&frame.Join(3000)&&admitted,"native frame lock and autosave lock cannot invert");ActionManager.EnteredQueue=null;
  s=Start(false,true,"","");s.m_lastMapName="Saves/秋山市_130529_Wed_130530_Thu.save";CIM2AutosaveV1.Reset();CIM2AutosaveV1.Step(s,0);Check(CIM2AutosaveV1.CurrentCityName(s)=="秋山市","default city strips repeated valid date-weekday suffixes");
  s.m_lastMapName="Saves/quicksave.save";Check(CIM2AutosaveV1.CurrentCityName(s)=="秋山市","quicksave cannot replace session city default");
  CIM2AutosaveV1.Reset();s.m_originalMapName="*原图城.map";CIM2AutosaveV1.Step(s,0);Check(CIM2AutosaveV1.CurrentCityName(s)=="原图城","fresh quicksave uses real original map identity");
  CIM2AutosaveV1.Reset();s.m_originalMapName=null;CIM2AutosaveV1.Step(s,0);Check(CIM2AutosaveV1.CurrentCityName(s)=="","unknown quicksave identity is not fabricated");s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,1000);Check(s.m_actionManager.Queue.Count==0,"unknown city waits for real identity or user override");
  CIM2AutosaveV1.Reset();s.m_lastMapName="秋山市_500529_Sun.save";CIM2AutosaveV1.Step(s,0);Check(CIM2AutosaveV1.CurrentCityName(s)=="秋山市","two-digit future year cannot create repeated suffix due to century ambiguity");
  s=Start(true,true,"Shutdown","");CIM2AutosaveV1.Shutdown(s);s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,60000);Check(s.m_actionManager.Queue.Count==0,"late camera frame cannot rearm shutdown city");CIM2AutosaveV1.Reset();CIM2AutosaveV1.Step(s,61000);CIM2AutosaveV1.Step(s,121000);Check(s.m_actionManager.Queue.Count==1,"explicit load reset permits reused state again");
  s=Start(false,false,"","");manual=new SaveGameAction("Saves/CIM2_AUTOSAVE_Town.save",s.m_localPlayer);Apply(s,manual);Check(s.m_saveRequested,"manual names sharing readable prefix remain valid");Check(Finish(s)==null&&s.Writes==1,"manual prefix name goes through native SaveToFile");
  manual=new SaveGameAction("Saves/CIM2_AUTOSAVE_0123456789abcdef0123456789abcdef.save",s.m_localPlayer);Apply(s,manual);Check(s.m_saveRequested&&Finish(s)==null&&s.Writes==2,"unissued GUID-shaped manual name remains native");
  GameState other=new GameState();other.m_lastMapName="Other City.save";Check(CIM2AutosaveV1.CurrentCityName(other)=="Other","context getter cannot leak previous city cache");
  s=Start(true,false,"","");CIM2AutosaveV1.Step(s,50000);s.m_saveRequested=true;Apply(s,new SaveGameAction("Saves/quicksave.save",s.m_localPlayer));s.m_saveRequested=false;CIM2AutosaveV1.Step(s,60000);Check(s.m_actionManager.Queue.Count==1,"F5 rejected by unrelated native save cannot reset timer as if saved");
  CIM2AutosaveV1.Reset();Set("quickOverride",false);Set("dailyOverride",true);Set("cityOverride","Loading");s=new GameState();s.m_gameStarted=false;s.m_simulationTime=DateTime.MinValue;CIM2AutosaveV1.Step(s,0);s.m_simulationTime=new DateTime(2013,5,29,12,0,0);CIM2AutosaveV1.Step(s,10000);s.m_gameStarted=true;CIM2AutosaveV1.Step(s,20000);Check(s.m_actionManager.Queue.Count==0,"loading placeholder date cannot create thousands of historical daily saves");s.m_simulationTime=new DateTime(2013,5,30,0,0,1);CIM2AutosaveV1.Step(s,21000);Check(s.m_actionManager.Queue.Count==1,"calendar begins on first fully loaded simulation day");
  string[] cityInputs={"广通市1","和政市2","和政市5","和政市8K","和政市8K2","和政市8K2New","和政市8K2New1","和政市8K2OLD","秋山市n","秋山市n2","秋山市n5n","秋山市n6","石胜市（环城快速公交）","石胜市（环城快速公交）R","望春市_Friday","望春市_Friday2","望春市_Saturday","望春市_test_Fri","望春市_test_ruleset_modified","望春市4","望春市_New_Mon","望春市_New1","市原市n6","市场n6","秋山市新区n6","Western City 2","未命名城市之外n6","𠀀市n6"};
  string[] cityExpected={"广通市","和政市","和政市","和政市","和政市","和政市","和政市","和政市","秋山市","秋山市","秋山市","秋山市","石胜市","石胜市","望春市","望春市","望春市","望春市","望春市","望春市","望春市","望春市","市原市","市场n6","秋山市新区n6","Western","未命名城市之外n6","𠀀市n6"};
  for(int i=0;i<cityInputs.Length;i++){s=Start(false,true,"","");s.m_lastMapName=cityInputs[i]+"_261018_Sun.save";CIM2AutosaveV1.Reset();CIM2AutosaveV1.Step(s,0);Check(CIM2AutosaveV1.CurrentCityName(s)==cityExpected[i],"automatic Chinese city prefix: "+cityInputs[i]);}
  s=Start(false,true,"秋山市n6","");Check(CIM2AutosaveV1.CurrentCityName(s)=="秋山市n6","manual city override must keep suffix");s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,1000);Apply(s,Pop(s));Check(Finish(s)==null&&File.Exists(Path.Combine(root,"Saves/秋山市n6_130529_Wed.save")),"manual suffix reaches native daily filename unchanged");
  string[,] splitNames={{"新城_测试2","新城"},{"港湾-2","港湾"},{"Riverside_02","Riverside"},{"City Name_2","City"},{"秋山市-备份3","秋山市"},{"港湾–2","港湾"},{"港湾—2","港湾"},{"港湾(旧)","港湾"},{"港湾（旧）","港湾"},{"Riverside[02]","Riverside"},{"Riverside【02】","Riverside"},{"港湾)旧","港湾"},{"港湾）旧","港湾"},{"港湾]旧","港湾"},{"港湾】旧","港湾"},{"港湾\u30002","港湾"},{"港湾\u00a0old","港湾"},{"港湾\u2003old","港湾"},{"Town\u202fold","Town"},{"_Town-02","_Town-02"},{"-港湾_02","-港湾_02"},{"（港湾）_02","（港湾）_02"},{"【港湾】_02","【港湾】_02"},{"City.Name_02","City.Name"},{"纯中文新城","纯中文新城"}};
  for(int i=0;i<splitNames.GetLength(0);i++){s=Start(false,true,"","");s.m_lastMapName=splitNames[i,0]+".save";CIM2AutosaveV1.Reset();CIM2AutosaveV1.Step(s,0);Check(CIM2AutosaveV1.CurrentCityName(s)==splitNames[i,1],"automatic clear filename separator: "+splitNames[i,0]);}
  s=Start(false,true,"Riverside_02 (Manual)","");Check(CIM2AutosaveV1.CurrentCityName(s)=="Riverside_02 (Manual)","manual separators must stay literal");s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,1000);Apply(s,Pop(s));Check(Finish(s)==null&&File.Exists(Path.Combine(root,"Saves/Riverside_02 (Manual)_130529_Wed.save")),"manual separators reach native daily filename unchanged");
  string[] reservedNames={"CON_backup","con.txt_backup","PRN-02","aux_old","NUL(backup)","COM1_02","COM9_02","LPT1_02","LPT9_02","COM¹_backup","COM²_backup","COM³_backup","LPT¹_backup","LPT²_backup","LPT³_backup"};
  for(int i=0;i<reservedNames.Length;i++){s=Start(false,true,"","");s.m_lastMapName=reservedNames[i]+".save";CIM2AutosaveV1.Reset();CIM2AutosaveV1.Step(s,0);Check(CIM2AutosaveV1.CurrentCityName(s)=="","reserved automatic prefix waits for identity: "+reservedNames[i]);s.m_originalMapName="港湾-2.map";CIM2AutosaveV1.Reset();CIM2AutosaveV1.Step(s,0);Check(CIM2AutosaveV1.CurrentCityName(s)=="港湾","reserved prefix falls back to actual original map: "+reservedNames[i]);}
  s=Start(false,true,"","");s.m_lastMapName="COM10_backup.save";CIM2AutosaveV1.Reset();CIM2AutosaveV1.Step(s,0);Check(CIM2AutosaveV1.CurrentCityName(s)=="COM10","COM10 is not a reserved device prefix");
  MultiplayerCases(root);
  Console.WriteLine("Autosave runtime assertions: "+Count);return 0;
 }
 static GameState Multi(string root,int local){
  Directory.CreateDirectory(Path.Combine(root,"Saves"));UnityEngine.Application.persistentDataPath=root;
  GameState s=Start(true,true,"联机城市","");s.m_players=new PlayerBase[]{new PlayerBase(),new PlayerBase()};
  s.m_players[1].m_playerData.m_index=1;s.m_localPlayer=s.m_players[local];SessionData.m_multiPlayer=true;
  CIM2AutosaveV1.Reset();CIM2AutosaveV1.Step(s,0);return s;
 }
 static void MultiplayerCases(string root){
  string host=Path.Combine(root,"host"),client=Path.Combine(root,"client");
  CIM2MultiplayerSync.Status=1;GameState s=Multi(host,0);s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,1000);
  Check(s.m_actionManager.Queue.Count==1,"multiplayer host queues one native save action");SaveGameAction a=Pop(s);a.m_frameIndex=7;
  string alias=a.m_filename;CIM2MultiplayerSync.Status=0;Apply(s,a);
  Check(s.m_saveRequested&&s.m_saveFileName==null,"multiplayer snapshot waits frozen until its frame receipt");
  CIM2AutosaveV1.Step(s,2000);Check(s.m_saveFileName==null&&s.Writes==0,"waiting frame cannot expose native save callback");
  CIM2MultiplayerSync.Status=1;CIM2AutosaveV1.Step(s,3000);Check(s.m_saveFileName==alias,"confirmed host exposes the synchronized alias");
  Check(Finish(s)==null&&s.Writes==1,"confirmed host writes native snapshot");
  string filename="联机城市_130529_Wed.save";Check(File.Exists(Path.Combine(host,"Saves/"+filename)),"host local daily path");
  s=Multi(client,1);s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,60000);
  Check(s.m_actionManager.Queue.Count==0,"client never issues its own daily or timed request");
  SaveGameAction decoded=new SaveGameAction(alias,s.m_players[0]);decoded.m_frameIndex=7;CIM2MultiplayerSync.Status=0;Apply(s,decoded);
  Check(s.m_saveRequested&&s.m_saveFileName==null,"deserialized host action reserves client save without reference identity");
  CIM2MultiplayerSync.Status=1;CIM2AutosaveV1.Step(s,61000);Check(s.m_saveFileName==alias,"both peers publish the exact same alias");
  Check(Finish(s)==null&&File.Exists(Path.Combine(client,"Saves/"+filename)),"client resolves its own profile directory");
  Check(!CIM2AutosaveV1.Admit(decoded,s)&&s.Writes==1,"duplicate synchronized request cannot write twice");
  s=Multi(Path.Combine(root,"fault"),0);s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,1);a=Pop(s);a.m_frameIndex=8;
  CIM2MultiplayerSync.Status=0;Apply(s,a);CIM2MultiplayerSync.Status=-1;CIM2AutosaveV1.Step(s,2);
  Check(!s.m_saveRequested&&s.Writes==0,"sync fault releases only automatic freeze without writing");
  Check(CIM2AutosaveV1.Save(s,Path.Combine(UnityEngine.Application.persistentDataPath,a.m_filename))==null&&s.Writes==0,"faulted alias never becomes a user filename");
  CIM2MultiplayerSync.Status=1;s=Multi(Path.Combine(root,"queued-fault"),0);s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,1);a=Pop(s);
  CIM2MultiplayerSync.Status=-1;CIM2AutosaveV1.Step(s,2);
  Check(typeof(CIM2AutosaveV1).GetField("pending",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null)==null,"fault cancels automatic request before native admission");
  Check(!CIM2AutosaveV1.Admit(a,s)&&!s.m_saveRequested,"faulted queued action cannot reactivate saving");
  CIM2MultiplayerSync.Status=1;s=Multi(Path.Combine(root,"no-sync"),0);CIM2MultiplayerSync.Status=2;s.m_simulationTime=s.m_simulationTime.AddSeconds(3);CIM2AutosaveV1.Step(s,1);a=Pop(s);Apply(s,a);
  Check(s.m_saveRequested&&s.m_saveFileName==a.m_filename&&Finish(s)==null,"without sync repair multiplayer retains native save timing");
  SessionData.m_multiPlayer=false;CIM2MultiplayerSync.Status=1;CIM2AutosaveV1.Reset();
 }
}
// Optional sync repair seam. 2 models no installed sync repair in this contract host.
public static class CIM2MultiplayerSync {public static int Status=1;public static int AutosaveStatus(object state,int frame){return Status;}}
// These getter seams are replaced only by the test compiler's partial class.
public static partial class CIM2AutosaveV1 {
 public static void Step(GameState state,int time){Step(state,time,false);}
 static bool quickOverride=false,dailyOverride=false;static int intervalOverride=10;static string cityOverride="",directoryOverride="";
 public static bool QuickEnabled(){return quickOverride;}public static bool DailyEnabled(){return dailyOverride;}
 public static int IntervalMinutes(){return intervalOverride;}public static string CityName(){return cityOverride;}public static string DailyDirectory(){return directoryOverride;}
}

