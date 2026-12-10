using System;using System.IO;using System.Reflection;using System.Collections;using System.Runtime.Serialization;using System.Threading;
class MultiplayerNativeHarness {
 static Assembly game,zlib;static BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static Type T(string n){return game.GetType(n,true);} static object New(string n){return FormatterServices.GetUninitializedObject(T(n));}
 static FieldInfo Field(Type t,string n){for(;t!=null;t=t.BaseType){var f=t.GetField(n,F|BindingFlags.DeclaredOnly);if(f!=null)return f;}throw new Exception("field "+n);}
 static void Set(object o,string n,object v){Field(o.GetType(),n).SetValue(o,v);}static object Get(object o,string n){return Field(o.GetType(),n).GetValue(o);}
 static object Call(object o,string n,params object[] a){return o.GetType().GetMethod(n,F).Invoke(o,a);} static object Sync(string n,params object[] a){return T("CIM2MultiplayerSync").GetMethod(n,F).Invoke(null,a);}
 static void Need(bool b,string m){if(!b)throw new Exception(m);}
 static object Peer(out object state,out IDictionary objects){
  state=New("GameState");var manager=New("ObjectManager");objects=(IDictionary)Activator.CreateInstance(Field(T("ObjectManager"),"m_objects").FieldType);
  Set(manager,"m_objects",objects);Set(manager,"m_gameState",state);Set(state,"m_objectManager",manager);Set(state,"m_transportManager",New("TransportManager"));
  var am=New("ActionManager");Set(am,"m_gameState",state);Set(am,"m_frameLock",new object());Set(am,"m_outputFrame",100);Set(state,"m_actionManager",am);
  var remote=New("RemotePlayer");var local=New("LocalPlayer");var array=Array.CreateInstance(T("PlayerBase"),2);array.SetValue(local,0);array.SetValue(remote,1);Set(state,"m_players",array);Set(state,"m_localPlayer",local);
  for(int i=0;i<2;i++){var p=array.GetValue(i);Set(p,"m_gameState",state);var d=New("PlayerData");Set(d,"m_index",i);Set(d,"m_name","p"+i);Set(p,"m_playerData",d);}
  return remote;
 }
 static object Stop(uint id){var s=New("StopData");Set(s,"m_objectID",id);return s;}
 static byte[] Encode(object player){var a=New("SetNameAction");Set(a,"m_player",player);Set(a,"m_frameIndex",100);Set(a,"m_object",Stop(123456));Set(a,"m_subItem",-1);Set(a,"m_number",42);Set(a,"m_name","late reference recovered");
  var g=Activator.CreateInstance(T("ActionManager+PlayerActionGroup"),F,null,new object[]{player},null);Set(g,"m_frameIndex",100);Set(g,"m_firstAction",a);Set(g,"m_lastAction",a);
  var stream=new MemoryStream();T("DataSerializer").GetMethod("Serialize",F).Invoke(null,new object[]{stream,true,128,Field(T("GameState"),"FILE_VERSION").GetValue(null),player,g});return stream.ToArray();
 }
 static object Decode(object player,byte[] bytes){return T("DataSerializer").GetMethod("Deserialize",F).Invoke(null,new object[]{new MemoryStream(bytes),true,128,player});}
 static byte[] Compress(byte[] raw){return (byte[])zlib.GetType("Ionic.Zlib.DeflateStream",true).GetMethod("CompressBuffer",F).Invoke(null,new object[]{raw});}
 static object Context(){return Field(T("CIM2MultiplayerSync"),"Current").GetValue(null);}
 static void WaitingTests(){foreach(string mode in new string[]{"fault","shutdown","shutdown-thread"}){
  object state;IDictionary objects;object peer=Peer(out state,out objects);object manager=Get(state,"m_actionManager");var local=Get(state,"m_localPlayer");
  var group=Activator.CreateInstance(T("ActionManager+PlayerActionGroup"),F,null,new object[]{local},null);Set(Call(local,"get_actionQueue"),"m_currentGroup",group);
  var remoteFrame=Activator.CreateInstance(T("ActionManager+PlayerActionGroup"),F,null,new object[]{peer},null);Set(remoteFrame,"m_frameIndex",100);Call(manager,"AddAction",remoteFrame);
  Set(state,"m_updateCounter",1);Set(state,"m_useSimulationThread",true);Set(state,"m_simulationFrameLock",new object());Set(state,"m_simulationDataLock",new object());
  bool nativeThread=mode=="shutdown-thread";
  if(nativeThread){Sync("BeforeStep",state);Set(Context(),"Identity","native-thread");Sync("OnControl",state,1,1,-1,"native-thread");Set(state,"m_gameStarted",true);Set(state,"m_actionFrameDivider",1);}
  bool result=true;Exception error=null;var waitingManager=manager;var waitingState=state;var waiter=new Thread(delegate(){try{if(nativeThread){Call(waitingState,"SimulationThread");result=false;}else result=(bool)Call(waitingManager,"UpdateFrame",true);}catch(Exception e){error=e;}});
  waiter.IsBackground=true;waiter.Start();bool entered=false;for(int i=0;i<2000;i++){if((int)Get(state,"m_updateCounter")==0){entered=true;break;}Thread.Sleep(1);}
  Need(entered&&waiter.IsAlive,"native UpdateFrame must be inside its missing-frame wait before cancellation");
  if(nativeThread){Set(state,"m_updateCounter",123);bool reset=false;for(int i=0;i<2000;i++){if((int)Get(state,"m_updateCounter")==0){reset=true;break;}Thread.Sleep(1);}Need(reset,"native SimulationThread must reach the inner UpdateFrame wait loop");}
  object frameLock=Get(manager,"m_frameLock");
  if(mode=="fault")Sync("OnControl",state,3,1,100,"cancel native wait");
  else{
   // Hold the lock across shutdown/reset so the original Wait resumes later,
   // overwrites -1 with 0, and must then see the persistent weak tombstone.
   Monitor.Enter(frameLock);try{Call(state,"OnShutdownThreads");Sync("Reset",state);Need(Context()==null,"reset must clear context while native wait is still blocked");}finally{Monitor.Exit(frameLock);}
  }
  Need(waiter.Join(3000),"native UpdateFrame wait must cancel after "+mode);Need(error==null&&!result,"cancelled UpdateFrame must return false without an exception");
  Need(Monitor.TryEnter(frameLock,1000),"cancelled UpdateFrame must release native frameLock in finally");Monitor.Exit(frameLock);Sync("Reset",state);
  if(mode!="fault"){Need(!(bool)Sync("ContinueFrame",manager)&&Context()==null,"shutdown tombstone must block worker continuation without recreating a context");Need((int)Get(state,"m_updateCounter")==-1,"shutdown cancellation must preserve the native worker exit marker");}
  Console.WriteLine("NATIVE_PATCH blocked UpdateFrame(wait=true) exits false after "+mode+"; frameLock finally released");
 }}
 static void Main(string[] args){try{
  Need(IntPtr.Size==4,"x86 required");var unity=Assembly.LoadFrom(args[0]);zlib=Assembly.LoadFrom(Path.Combine(Path.GetDirectoryName(args[0]),"Ionic.Zlib.dll"));AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>e.Name.StartsWith("UnityEngine,")?unity:e.Name.StartsWith("Ionic.Zlib,")?zlib:null;
  game=Assembly.LoadFile(Path.GetFullPath(args[1]));Field(T("SessionData"),"m_multiPlayer").SetValue(null,true);
  if(args[2]=="waiting"){WaitingTests();return;}
  object state;IDictionary objects;var player=Peer(out state,out objects);byte[] raw=Encode(player);
  if(args[2]=="baseline"){
   var broken=Decode(player,raw);Need(!(bool)Call(broken,"CheckAction",state),"baseline missing reference should fail");objects.Add(123456u,Stop(123456));
   Need(!(bool)Call(broken,"CheckAction",state),"baseline late reference remains null");Need((bool)Call(Decode(player,raw),"CheckAction",state),"baseline re-decode should recover");
   Console.WriteLine("NATIVE_BASELINE early_reference_resolution=true late_object_does_not_recover=true redecode_recovers=true");return;
  }
  WaitingTests();
  Call(player,"DataAvailable",0,0,Compress(raw));var c=Context();Need(Get(c,"Fault")==null,"Receive must stop after native frame header: "+Get(c,"Fault"));
  Need(((IDictionary)Get(c,"Packets")).Count==1,"raw packet retained");foreach(string log in (Queue)Get(c,"Logs"))Need(log.IndexOf("\"event\":\"reference\"")<0,"preview parsed reference payload");
  var queued=Get(Call(player,"get_actionQueue"),"m_firstAction");Need(queued!=null&&Get(queued,"m_firstAction")==null,"native queue owns deferred empty wrapper");
  var stop=Stop(123456);objects.Add(123456u,stop);Call(Get(state,"m_actionManager"),"ApplyFrame");
  Need(Get(c,"Fault")==null,"late decode should pass: "+Get(c,"Fault"));Need((string)Get(stop,"m_name")=="late reference recovered","native action must execute after late reference arrives");Need((int)Get(Get(state,"m_actionManager"),"m_outputFrame")==101,"frame increment after success");
  bool reference=false;foreach(string log in (Queue)Get(c,"Logs"))if(log.IndexOf("id=123456 actual=StopData")>=0)reference=true;Need(reference,"native GetObject hook must record resolved type");
  Console.WriteLine("NATIVE_PATCH Receive->DataSerializer->Peek stops before reference payload; native AddAction/PopFrame -> full decode -> native CheckAction/ApplyAction recovered late StopData");
  Sync("Reset",state);player=Peer(out state,out objects);Call(player,"DataAvailable",0,0,Compress(Encode(player)));c=Context();
  // Both harness peers use the native RemotePlayer no-op FrameFinished so this
  // failure test can execute the complete native UpdateFrame without Unity RPC.
  var players=(Array)Get(state,"m_players");var oldLocal=players.GetValue(0);var remoteLocal=New("RemotePlayer");
  Set(remoteLocal,"m_gameState",state);Set(remoteLocal,"m_playerData",Get(oldLocal,"m_playerData"));players.SetValue(remoteLocal,0);Set(state,"m_localPlayer",remoteLocal);
  var empty=Activator.CreateInstance(T("ActionManager+PlayerActionGroup"),F,null,new object[]{remoteLocal},null);Set(empty,"m_frameIndex",100);Call(Get(state,"m_actionManager"),"AddAction",empty);
  Set(c,"Identity","native-review");Sync("OnControl",state,1,1,-1,"native-review");
  Set(state,"m_gameStarted",true);Set(state,"m_actionFrameDivider",1);Set(state,"m_simulationDataLock",new object());
  Call(state,"SimulationStep",false);
  Need(Get(c,"Fault")!=null,"missing reference must fail-stop");Need((int)Get(Get(state,"m_actionManager"),"m_outputFrame")==100,"failed frame must not increment");Need(!(bool)Sync("ContinueStep",state),"simulation must not continue after CheckAction rejection");
  Need((int)Get(state,"m_simulationSpeed")==0,"fault pauses simulation");
  Need((int)Get(state,"m_simulationDataLocked")==0&&!(bool)Get(state,"m_simulationDataNotComplete"),"failed native SimulationStep must run finally and release simulation-data ownership");
  Need((uint)Get(state,"m_simulationFrame")==0,"failure must skip simulation ticks");
  Console.WriteLine("NATIVE_PATCH unresolved reference -> native SimulationStep/UpdateFrame/ApplyFrame fail-stop; finally released data ownership; no simulation tick");
  Set(state,"m_useSimulationThread",true);Set(state,"m_simulationFrameLock",new object());Set(state,"m_updateCounter",0);
  object gate=Get(c,"Gate");Exception destroyError=null;object closingState=state;
  Monitor.Enter(gate);Thread worker=new Thread(delegate(){try{Call(closingState,"OnDestroy");}catch(Exception e){destroyError=e;}});
  bool shutdownFirst=false;
  try{worker.Start();for(int i=0;i<1000;i++){if((int)Get(state,"m_updateCounter")==-1){shutdownFirst=true;break;}Thread.Sleep(1);}}
  finally{Monitor.Exit(gate);}
  Need(worker.Join(5000),"native OnDestroy must leave the shutdown barrier");
  Need(shutdownFirst,"native worker shutdown must happen before Reset takes the context gate");Need(Context()==null,"native OnDestroy must release the old context after shutdown");
  // The harness has no Console singleton; its native cleanup can fail after
  // our verified shutdown/reset prefix, without stubbing any lifecycle method.
  Need(destroyError==null||(destroyError is TargetInvocationException&&destroyError.InnerException is NullReferenceException),"unexpected native OnDestroy prefix failure: "+destroyError);
  Console.WriteLine("NATIVE_PATCH OnDestroy executes native shutdown before Reset; no retained old context");
 }catch(Exception e){Console.Error.WriteLine(e);Environment.Exit(1);}}
}

