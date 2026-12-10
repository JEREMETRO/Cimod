using System;
using System.IO;
using System.Globalization;
using System.Reflection;
using System.Collections;
using System.Text;

// No game types or save fields are added. All state belongs to the current session.
public static partial class CIM2AutosaveV1 {
 private const string Alias="Saves/CIM2_AUTOSAVE_";
 private static readonly object Gate=new object();
 // Retain only the random string identities of cancelled requests until their
 // queued action/callback is observed. Never reserve arbitrary user filenames.
 private static readonly Hashtable issuedAliases=new Hashtable();
 private static readonly Hashtable multiplayerAliases=new Hashtable();
 private static GameState owner;
 private static GameState stoppedState;
 private static SaveGameAction pending;
 private static bool accepted,dailyRequest,previousEligible,previousBusy,previousPaused,deferredQuick;
 private static bool multiplayerRequest;
 private static int requestFrame;
 private static uint lastClock,lastActivity;
 private static long elapsed,activeClock,dailyRetry,quickRetry;
 private static DateTime nextDay,lastGame,requestDay;
 private static string destination;
 private static string derivedCity;
 private static bool haveMouse;
 private static float mouseX,mouseY;

 private static bool Activity(){
  UnityEngine.Vector3 p=UnityEngine.Input.mousePosition;
  bool moved=haveMouse&&(p.x!=mouseX||p.y!=mouseY);
  haveMouse=true;mouseX=p.x;mouseY=p.y;
  return moved||UnityEngine.Input.anyKey||UnityEngine.Input.GetAxis("Mouse ScrollWheel")!=0;
 }
 public static void Tick(GameState state){
  try{Step(state,Environment.TickCount,Activity());}
  catch(Exception){/* An input/scene transition must never break native controls. */}
 }
 private static void Clear(){
  if(multiplayerRequest&&accepted&&owner!=null&&(owner.m_saveFileName==null||(pending!=null&&owner.m_saveFileName==pending.m_filename))){owner.m_saveRequested=false;owner.m_saveFileName=null;}
  owner=null;pending=null;accepted=false;deferredQuick=false;previousEligible=false;
  multiplayerRequest=false;requestFrame=-1;multiplayerAliases.Clear();
  elapsed=activeClock=dailyRetry=quickRetry=0;destination=null;derivedCity=null;haveMouse=false;
 }
 public static void Reset(){lock(Gate){Clear();stoppedState=null;}}
 public static void Shutdown(GameState state){lock(Gate){Clear();stoppedState=state;}}
 private static string NameFromPath(string path){
  if(String.IsNullOrEmpty(path))return "";
  if(path[0]=='!'||path[0]=='*')path=path.Substring(1);
  string name=Path.GetFileNameWithoutExtension(path).Trim();
  while(name.Length>=11){
   int start=name.Length-11;DateTime date;
   if(name[start]!='_'||name[start+7]!='_'||!DateTime.TryParseExact("20"+name.Substring(start+1,6),"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))break;
   // Two-digit years do not encode a century; validate the weekday token
   // rather than interpreting it using a platform-specific century cutoff.
   string weekdays="Sun Mon Tue Wed Thu Fri Sat";bool weekday=false;
   for(int i=0;i<7;i++)if(String.Equals(name.Substring(start+8),weekdays.Substring(i*4,3),StringComparison.OrdinalIgnoreCase))weekday=true;
   if(!weekday)break;
   name=name.Substring(0,start);
  }
  int boundary=-1;
  // Explicit Unicode White_Space keeps the CLR 2 and modifier rules identical.
  for(int i=0;i<name.Length;i++){char c=name[i];bool space=(c>='\u0009'&&c<='\u000d')||c=='\u0020'||c=='\u0085'||c=='\u00a0'||c=='\u1680'||(c>='\u2000'&&c<='\u200a')||c=='\u2028'||c=='\u2029'||c=='\u202f'||c=='\u205f'||c=='\u3000';if(space||"_-–—()（）[]【】".IndexOf(c)>=0){boundary=i;break;}}
  if(boundary>0)name=name.Substring(0,boundary);
  int prefix=0;
  while(prefix<name.Length){char c=name[prefix];if(!((c>='\u3400'&&c<='\u4dbf')||(c>='\u4e00'&&c<='\u9fff')||(c>='\uf900'&&c<='\ufaff')))break;prefix++;}
  if(prefix>0&&name[prefix-1]=='市')name=name.Substring(0,prefix);
  if(String.Equals(name,"quicksave",StringComparison.OrdinalIgnoreCase))return "";
  int dot=name.IndexOf('.');string device=(dot<0?name:name.Substring(0,dot)).ToUpperInvariant();
  if(device=="CON"||device=="PRN"||device=="AUX"||device=="NUL"||(device.Length==4&&(device.Substring(0,3)=="COM"||device.Substring(0,3)=="LPT")&&"123456789¹²³".IndexOf(device[3])>=0))return "";
  if(name.Length==0||name.Length>239||name.EndsWith(".")||name.EndsWith(" "))return "";
  for(int i=0;i<name.Length;i++){
   char c=name[i];if(c<32||"<>:\"/\\|?*".IndexOf(c)>=0)return "";
   if(Char.IsHighSurrogate(c)){if(i+1>=name.Length||!Char.IsLowSurrogate(name[++i]))return "";}
   else if(Char.IsLowSurrogate(c))return "";
  }
  return name;
 }
 private static string CandidateCity(GameState state){
  string name=NameFromPath(state.m_lastMapName);
  if(String.IsNullOrEmpty(name)){
   FieldInfo original=state.GetType().GetField("m_originalMapName",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
   if(original!=null)name=NameFromPath(original.GetValue(state) as string);
  }
  return name==null?"":name;
 }
 private static string ResolveCity(GameState state){
  string configured=CityName();if(!String.IsNullOrEmpty(configured))return configured;
  if(!Object.ReferenceEquals(state,owner))return CandidateCity(state);
  if(String.IsNullOrEmpty(derivedCity))derivedCity=CandidateCity(state);
  return derivedCity;
 }
 public static string CurrentCityName(GameState state){lock(Gate){return state==null?"":ResolveCity(state);}}
 private static bool Eligible(GameState state){
  return state!=null&&!Object.ReferenceEquals(state,stoppedState)&&state.m_gameStarted&&state.m_loadingThread==null&&SessionData.m_loadingState>=15&&
   !SessionData.m_editorMode&&state.m_localPlayer!=null&&state.m_actionManager!=null&&(!SessionData.m_multiPlayer||MultiplayerValid(state));
 }
 private static bool MultiplayerValid(GameState state){
  return state.m_players!=null&&state.m_players.Length>1&&state.m_players[0]!=null&&!state.m_players[0].m_kicked&&!state.m_players[0].m_disconnected&&
   state.m_players[0].m_playerData!=null&&state.m_players[0].m_playerData.m_index==0;
 }
 // Optional repair: 2 = native multiplayer, 1 = confirmed, 0 = waiting, -1 = unsafe.
 private static int SyncStatus(GameState state,int frame){
  try{
   Type sync=state.GetType().Assembly.GetType("CIM2MultiplayerSync");if(sync==null)return 2;
   MethodInfo status=sync.GetMethod("AutosaveStatus",BindingFlags.Public|BindingFlags.Static);
   return status==null?-1:(int)status.Invoke(null,new object[]{state,frame});
  }catch(Exception){return -1;}
 }
 private static string DailyPath(string city,DateTime day){
  string folder=DailyDirectory();if(String.IsNullOrEmpty(folder))folder=Path.Combine(UnityEngine.Application.persistentDataPath,"Saves");
  return Path.Combine(folder,city+"_"+day.ToString("yyMMdd_ddd",CultureInfo.InvariantCulture)+".save");
 }
 private static bool ParseMultiplayer(string alias,out bool daily,out DateTime day,out string city){
  daily=false;day=DateTime.MinValue;city=null;string prefix=Alias+"MP1_";
  if(alias==null||!alias.StartsWith(prefix,StringComparison.Ordinal)||!alias.EndsWith(".save",StringComparison.Ordinal))return false;
  string token=alias.Substring(prefix.Length,alias.Length-prefix.Length-5);
  if(token.Length<44||token[1]!='_'||token[10]!='_'||token[43]!='_'||(token[0]!='D'&&token[0]!='Q'))return false;
  if(!DateTime.TryParseExact(token.Substring(2,8),"yyyyMMdd",CultureInfo.InvariantCulture,DateTimeStyles.None,out day)||day==DateTime.MaxValue.Date)return false;
  for(int i=11;i<43;i++)if("0123456789abcdef".IndexOf(token[i])<0)return false;
  daily=token[0]=='D';string encoded=token.Substring(44);
  if(!daily){city="";return encoded.Length==0;}
  try{string base64=encoded.Replace('-','+').Replace('_','/');while(base64.Length%4!=0)base64+="=";city=Encoding.UTF8.GetString(Convert.FromBase64String(base64));if(EncodeCity(city)!=encoded)return false;}catch(Exception){return false;}
  if(city.Length==0||city.Length>239||city.EndsWith(".")||city.EndsWith(" "))return false;
  for(int i=0;i<city.Length;i++)if(city[i]<32||"<>:\"/\\|?*".IndexOf(city[i])>=0)return false;
  return true;
 }
 private static string EncodeCity(string city){return Convert.ToBase64String(Encoding.UTF8.GetBytes(city)).TrimEnd('=').Replace('+','-').Replace('/','_');}
 private static void ReleaseMultiplayer(GameState state){
  if(accepted&&(state.m_saveFileName==null||(pending!=null&&state.m_saveFileName==pending.m_filename))){state.m_saveFileName=null;state.m_saveRequested=false;}
  pending=null;accepted=false;multiplayerRequest=false;
 }
 private static bool Busy(GameState state){return state.m_saveRequested||state.m_progressDialog!=null;}
 // Milliseconds use unsigned subtraction so Environment.TickCount wrapping is harmless.
 public static void Step(GameState state,int milliseconds,bool activity){
  SaveGameAction queue=null;ActionManager manager=null;
  lock(Gate){
   uint now=unchecked((uint)milliseconds);bool eligible=Eligible(state);
   if(!Object.ReferenceEquals(owner,state)){
    Clear();owner=state;lastClock=lastActivity=now;
    if(state!=null){nextDay=state.m_simulationTime.Date;lastGame=state.m_simulationTime;}
   }
   // The camera can tick before the loading thread has populated the calendar.
   // Initialize the due day from the first playable snapshot, never year-one
   // placeholder data (or a previous city's date) sampled during loading.
   if(eligible&&!previousEligible){nextDay=state.m_simulationTime.Date;lastGame=state.m_simulationTime;}
   bool busy=eligible&&Busy(state),paused=eligible&&state.m_simulationSpeed==0;
   uint delta=unchecked(now-lastClock);
   if(eligible&&previousEligible&&!busy&&!previousBusy){
    long counted=delta;
    if(previousPaused){long left=300000L-unchecked(lastClock-lastActivity);counted=Math.Min(counted,Math.Max(0,left));}
    elapsed+=counted;activeClock+=counted;
   }
   lastClock=now;if(activity||!paused)lastActivity=now;
   previousEligible=eligible;previousBusy=busy;previousPaused=paused;
   if(multiplayerRequest&&pending!=null){
    int status=eligible?SyncStatus(state,accepted?requestFrame:-1):-1;
    if(status<0){ReleaseMultiplayer(state);return;}
    if(accepted&&status>0&&state.m_saveFileName==null&&state.m_progressDialog==null)state.m_saveFileName=pending.m_filename;
   }
   if(!eligible){elapsed=0;return;}
   if(SessionData.m_multiPlayer&&(!Object.ReferenceEquals(state.m_localPlayer,state.m_players[0])||SyncStatus(state,-1)<=0))return;
   string city=ResolveCity(state);
   DateTime game=state.m_simulationTime;
   if(game<lastGame&&pending==null)nextDay=game.Date;
   lastGame=game;
   if(busy||pending!=null)return;
   // Reserve the final game minute for the native action queue and save dialog.
   bool daily=DailyEnabled()&&!String.IsNullOrEmpty(city)&&nextDay<DateTime.MaxValue.Date&&game>=nextDay.AddDays(1).AddMinutes(-1)&&activeClock>=dailyRetry;
   bool quick=(QuickEnabled()&&elapsed>=IntervalMinutes()*60000L&&activeClock>=quickRetry)||deferredQuick;
   if(!daily&&!quick)return;
   if(daily){
    destination=DailyPath(city,nextDay);
    if(!SessionData.m_multiPlayer&&File.Exists(destination)){nextDay=nextDay.AddDays(1);return;}
   }else destination=Path.Combine(UnityEngine.Application.persistentDataPath,"Saves/quicksave.save");
   string alias=SessionData.m_multiPlayer?Alias+"MP1_"+(daily?"D":"Q")+"_"+nextDay.ToString("yyyyMMdd",CultureInfo.InvariantCulture)+"_"+Guid.NewGuid().ToString("N")+"_"+(daily?EncodeCity(city):"")+".save":Alias+Guid.NewGuid().ToString("N")+".save";
   pending=new SaveGameAction(alias,state.m_localPlayer);
   multiplayerRequest=SessionData.m_multiPlayer;requestFrame=-1;
   issuedAliases[pending.m_filename]=true;
   queue=pending;manager=state.m_actionManager;accepted=false;dailyRequest=daily;requestDay=nextDay;
   if(!daily)deferredQuick=false;
  }
  // Never hold Gate while taking the native action-frame lock.
  try{manager.AddAction(queue);}
  catch(Exception){lock(Gate){issuedAliases.Remove(queue.m_filename);if(Object.ReferenceEquals(pending,queue)){pending=null;Retry();}}}
 }
 private static void Retry(){if(dailyRequest)dailyRetry=activeClock+10000;else quickRetry=activeClock+10000;}
 // Runs on the simulation thread before native ApplyAction. Manual actions keep native behavior.
 public static bool Admit(SaveGameAction action,GameState state){
  lock(Gate){
   bool mpDaily;DateTime mpDay;string mpCity;
   if(action!=null&&ParseMultiplayer(action.m_filename,out mpDaily,out mpDay,out mpCity)){
    if(!SessionData.m_multiPlayer||!Eligible(state)||!Object.ReferenceEquals(owner,state)||!Object.ReferenceEquals(action.m_player,state.m_players[0])||multiplayerAliases.ContainsKey(action.m_filename))return false;
    multiplayerAliases[action.m_filename]=true;issuedAliases[action.m_filename]=true;
    if(Busy(state)||SyncStatus(state,action.m_frameIndex)<0){if(pending!=null&&pending.m_filename==action.m_filename){pending=null;accepted=false;}return false;}
    if(pending!=null&&pending.m_filename!=action.m_filename)return false;
    pending=action;dailyRequest=mpDaily;requestDay=mpDay;requestFrame=action.m_frameIndex;multiplayerRequest=true;
    destination=mpDaily?DailyPath(mpCity,mpDay):Path.Combine(UnityEngine.Application.persistentDataPath,"Saves/quicksave.save");
    accepted=true;state.m_saveRequested=true;state.m_saveFileName=SyncStatus(state,requestFrame)>0?action.m_filename:null;
    return false; // Native Update still owns progress, serialization and failure dialogs.
   }
   bool own=action!=null&&action.m_filename!=null&&issuedAliases.ContainsKey(action.m_filename);
   if(own){
    if(!Object.ReferenceEquals(owner,state)||!Object.ReferenceEquals(action,pending)){issuedAliases.Remove(action.m_filename);return false;}
    if(!Eligible(state)||Busy(state)){issuedAliases.Remove(action.m_filename);pending=null;accepted=false;return false;}
    accepted=true;return true;
   }
   if(Object.ReferenceEquals(owner,state)&&action!=null&&action.m_filename=="Saves/quicksave.save"&&
     (!state.m_saveRequested||(pending!=null&&accepted))){
    elapsed=0;quickRetry=0;lastActivity=lastClock;
    if(pending!=null&&accepted){if(dailyRequest)deferredQuick=true;}
    else{pending=null;accepted=false;}
   }
   return true;
  }
 }
 // Only this bridge invokes the real native function, preserving native serialization and dialogs.
 private static string NativeSave(GameState state,string path){return state.SaveToFile(path);}
 public static string Save(GameState state,string nativePath){
  SaveGameAction request;string final;bool daily;DateTime day;
  lock(Gate){
   request=pending;daily=dailyRequest;day=requestDay;final=destination;
   if(!Object.ReferenceEquals(owner,state)||!accepted||request==null||
     Path.GetFileName(nativePath)!=Path.GetFileName(request.m_filename))request=null;
  }
  if(request==null){
   bool ignoredDaily;DateTime ignoredDay;string ignoredCity;
   if(ParseMultiplayer("Saves/"+Path.GetFileName(nativePath),out ignoredDaily,out ignoredDay,out ignoredCity))return null;
   // A load/shutdown can invalidate an action after the native dialog accepted it.
   // Never turn its internal queue alias into an actual user save.
   lock(Gate){
    string alias="Saves/"+Path.GetFileName(nativePath);
    if(issuedAliases.ContainsKey(alias)){issuedAliases.Remove(alias);return null;}
    if(Object.ReferenceEquals(owner,state)&&accepted){pending=null;accepted=false;}
   }
   return NativeSave(state,nativePath);
  }
  string old=state.m_lastMapName,temp=null,result=null;bool success=false;
  try{
   if(multiplayerRequest&&(!Eligible(state)||SyncStatus(state,requestFrame)<=0))return null;
   string folder=Path.GetDirectoryName(final);Directory.CreateDirectory(folder);
   if(daily&&File.Exists(final)){success=true;return null;}
   temp=daily?Path.Combine(folder,"CIM2_AUTOSAVE_"+Guid.NewGuid().ToString("N")+".save"):final;
   result=NativeSave(state,temp);
   if(result!=null)return result;
   if(!File.Exists(temp)||new FileInfo(temp).Length==0)throw new IOException();
   if(daily)File.Move(temp,final);
   state.m_lastMapName=final;success=true;return null;
  }catch(Exception e){result=e.Message;return result;}
  finally{
   if(!success)state.m_lastMapName=old;
   if(daily&&temp!=null){
    try{if(File.Exists(temp))File.Delete(temp);}catch(Exception){}
    try{if(File.Exists(temp+".tmp"))File.Delete(temp+".tmp");}catch(Exception){}
   }
   lock(Gate){
    issuedAliases.Remove(request.m_filename);
    if(Object.ReferenceEquals(owner,state)&&Object.ReferenceEquals(pending,request)){
     pending=null;accepted=false;multiplayerRequest=false;previousBusy=true;
     if(success){if(daily)nextDay=day.AddDays(1);else elapsed=0;}
     else Retry();
    }
   }
  }
 }
}
