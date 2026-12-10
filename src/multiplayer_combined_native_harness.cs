using System;using System.Reflection;using System.Threading;
// Adds a real emitted-autosave gate contention check to the native multiplayer
// harness. Neither component's scheduler, shutdown or synchronization is stubbed.
class MultiplayerCombinedLifecycle {
 static readonly BindingFlags F=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
 static Assembly game;static Type T(string n){return game.GetType(n,true);}
 static FieldInfo Field(Type t,string n){for(;t!=null;t=t.BaseType){var f=t.GetField(n,F|BindingFlags.DeclaredOnly);if(f!=null)return f;}throw new Exception(n);}
 static object Get(object o,string n){return Field(o.GetType(),n).GetValue(o);}static void Set(object o,string n,object v){Field(o.GetType(),n).SetValue(o,v);}
 static object Sync(string n,params object[] a){return T("CIM2MultiplayerSync").GetMethod(n,F).Invoke(null,a);}
 static object Context(){return Field(T("CIM2MultiplayerSync"),"Current").GetValue(null);}
 static void Need(bool b,string label){if(!b)throw new Exception(label);}
 static int Main(string[] args){try{
  typeof(MultiplayerNativeHarness).GetMethod("Main",F).Invoke(null,new object[]{args});
  game=(Assembly)typeof(MultiplayerNativeHarness).GetField("game",F).GetValue(null);
  object[] peerArgs=new object[]{null,null};typeof(MultiplayerNativeHarness).GetMethod("Peer",F).Invoke(null,peerArgs);object state=peerArgs[0];
  Set(state,"m_useSimulationThread",true);Set(state,"m_updateCounter",1);Set(state,"m_simulationFrameLock",new object());Set(state,"m_simulationDataLock",new object());
  Sync("BeforeStep",state);Need(Context()!=null,"combined state must have an active context");
  object gate=Field(T("CIM2AutosaveV1"),"Gate").GetValue(null);Exception shutdownError=null;object closingState=state;
  var worker=new Thread(delegate(){try{T("GameState").GetMethod("OnShutdownThreads",F).Invoke(closingState,null);}catch(Exception e){shutdownError=e;}});worker.IsBackground=true;
  bool latched=false;Monitor.Enter(gate);
  try{
   worker.Start();for(int i=0;i<2000;i++){if((bool)T("CIM2MultiplayerSync").GetMethod("IsClosing",F).Invoke(null,new object[]{state})){latched=true;break;}Thread.Sleep(1);}
   Need(latched,"multiplayer tombstone must latch before autosave shutdown can wait on its gate");Need((int)Get(state,"m_updateCounter")==1,"native shutdown must still be waiting behind autosave gate");
   Need(!(bool)Sync("BeforeStep",state),"closing must block simulation even while autosave gate is held");Sync("Reset",state);
   Need(!(bool)Sync("ContinueFrame",Get(state,"m_actionManager"))&&Context()==null,"combined shutdown must not resurrect an old multiplayer context");
  }finally{Monitor.Exit(gate);}
  Need(worker.Join(3000)&&shutdownError==null,"autosave shutdown must complete once its gate is released: "+shutdownError);
  Need(Context()==null,"completed combined teardown must retain no multiplayer context");
  Console.WriteLine("COMBINED_NATIVE multiplayer close latches before contended autosave gate; native shutdown completes; old context remains released");return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
