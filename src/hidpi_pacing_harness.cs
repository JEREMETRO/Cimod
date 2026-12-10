using System;
namespace UnityEngine {
 public static class Application { static int value=-1;public static bool fail;public static int writes;public static int targetFrameRate {get{return value;}set{if(fail)throw new Exception("device target");Application.value=value;writes++;}} }
 public static class QualitySettings { static int sync=1;public static bool fail;public static int writes;public static int vSyncCount{get{return sync;}set{if(fail || value<0 || value>2)throw new Exception("unsupported sync");sync=value;writes++;}} public static int quality=3; public static float shadowDistance=333;public static int aa=4; }
 public struct Resolution { public int refreshRate; }
 public static class Screen { public static Resolution currentResolution;public static int width=2880,height=1920; }
 public static class SystemInfo { public static int graphicsDeviceVendorID=0x8086;public static string graphicsDeviceName="Intel(R) Arc(TM) 130V GPU (16GB)"; }
}
public static partial class CIM2HiDpiV1 { internal static bool PacingEnabled=true;internal static int MonitorHz=120,MonitorReads;internal static bool MonitorFail;internal static bool HiDpiActive(){return PacingEnabled;} internal static int FramePacingRefreshRate(){MonitorReads++;if(MonitorFail)throw new Exception("monitor read");return MonitorHz;} }
class PacingChecks {
 static int checks;
 static void Check(string name,bool good){checks++;if(!good){Console.WriteLine("FAIL "+name);Environment.Exit(1);}}
 static void Step(bool active,int refresh,ref int vs,ref int fps){CIM2HiDpiV1.FramePacingStep(active,0x8086,"Intel(R) Arc(TM) 130V GPU (16GB)",refresh,ref vs,ref fps);}
 public static int Main(){
  Check("observed Intel130V",CIM2HiDpiV1.FramePacingIntegrated(0x8086,"Intel(R) Arc(TM) 130V GPU (16GB)"));
  Check("Intel140V",CIM2HiDpiV1.FramePacingIntegrated(0x8086,"Intel Arc 140V"));
  Check("Iris and UHD",CIM2HiDpiV1.FramePacingIntegrated(0x8086,"Intel Iris Xe Graphics")&&CIM2HiDpiV1.FramePacingIntegrated(0x8086,"Intel UHD Graphics 620"));
  Check("discreteIntel unchanged",!CIM2HiDpiV1.FramePacingIntegrated(0x8086,"Intel Arc A770 Graphics"));
  Check("discreteIrisMAX unchanged",!CIM2HiDpiV1.FramePacingIntegrated(0x8086,"Intel Iris Xe MAX Graphics"));
  Check("other vendor unchanged",!CIM2HiDpiV1.FramePacingIntegrated(0x10de,"NVIDIA RTX4070"));
  int[] refreshes={60,120};
  foreach(int hz in refreshes){
   int vs=1,fps=-1;Step(true,hz,ref vs,ref fps);
   Check("60 cadence "+hz,vs==hz/60&&fps==-1);
   Step(false,hz,ref vs,ref fps);Check("nativevsync restored "+hz,vs==1&&fps==-1);
  }
  foreach(int hz in new int[]{90,144,165,180,240}){int vs=1,fps=-1;Step(true,hz,ref vs,ref fps);Check("old engine unsupported cadence preserved "+hz,vs==1&&fps==-1);Step(false,hz,ref vs,ref fps);}
  int count=1,target=-1;Step(true,144,ref count,ref target);Check("noninteger ratio preserves synchronization",count==1&&target==-1);Step(false,144,ref count,ref target);
  Step(true,0,ref count,ref target);Check("unknown refresh keeps native",count==1&&target==-1);Step(false,0,ref count,ref target);
  count=2;target=-1;Step(true,60,ref count,ref target);Check("native stricter cadence retained",count==2);Step(false,60,ref count,ref target);
  count=0;target=-1;Step(true,120,ref count,ref target);Check("nativevsync-off uses60software",count==0&&target==60);Step(false,120,ref count,ref target);Check("software target restored",count==0&&target==-1);
  count=0;target=30;Step(true,120,ref count,ref target);Check("existing stricter target retained",target==30);Step(false,120,ref count,ref target);
  count=1;target=-1;Step(true,120,ref count,ref target);count=0;Step(true,120,ref count,ref target);Check("native settings applied while active",count==0&&target==60);Step(false,120,ref count,ref target);Check("restore new native intent",count==0&&target==-1);
  count=1;target=-1;Step(true,120,ref count,ref target);count=4;target=45;Step(false,120,ref count,ref target);Check("external changes survive release",count==4&&target==45);
  count=1;target=-1;Step(true,120,ref count,ref target);CIM2HiDpiV1.FramePacingStep(true,0x10de,"NVIDIA",120,ref count,ref target);Check("adapter change releases only owned cadence",count==1&&target==-1);
  Check("image sentinels unchanged",UnityEngine.QualitySettings.quality==3&&UnityEngine.QualitySettings.shadowDistance==333&&UnityEngine.QualitySettings.aa==4&&UnityEngine.Screen.width==2880&&UnityEngine.Screen.height==1920);
  CIM2HiDpiV1.FramePacingTickAt(1000);Check("actual Tick selects native120Hz cadence",UnityEngine.QualitySettings.vSyncCount==2);
  int reads=CIM2HiDpiV1.MonitorReads,writes=UnityEngine.QualitySettings.writes;
  CIM2HiDpiV1.FramePacingTickAt(1100);Check("stable Tick avoids native polling and writes",reads==CIM2HiDpiV1.MonitorReads&&writes==UnityEngine.QualitySettings.writes);
  CIM2HiDpiV1.PacingEnabled=false;CIM2HiDpiV1.FramePacingTickAt(1101);Check("disable restores immediately inside poll interval",UnityEngine.QualitySettings.vSyncCount==1&&reads==CIM2HiDpiV1.MonitorReads);
  CIM2HiDpiV1.PacingEnabled=true;UnityEngine.QualitySettings.fail=true;CIM2HiDpiV1.FramePacingTickAt(2000);Check("failed native write preserves actual state",UnityEngine.QualitySettings.vSyncCount==1);
  UnityEngine.QualitySettings.fail=false;CIM2HiDpiV1.FramePacingTickAt(2600);Check("failed cadence write can retry",UnityEngine.QualitySettings.vSyncCount==2);
  CIM2HiDpiV1.MonitorHz=60;CIM2HiDpiV1.FramePacingTickAt(3200);Check("window monitor120to60 avoids30fps",UnityEngine.QualitySettings.vSyncCount==1);
  CIM2HiDpiV1.MonitorHz=120;CIM2HiDpiV1.FramePacingTickAt(3800);UnityEngine.QualitySettings.vSyncCount=0;
  CIM2HiDpiV1.FramePacingTickAt(4400);Check("live software cap",UnityEngine.Application.targetFrameRate==60&&UnityEngine.QualitySettings.vSyncCount==0);
  UnityEngine.QualitySettings.vSyncCount=1;UnityEngine.Application.fail=true;CIM2HiDpiV1.FramePacingTickAt(5000);
  Check("partial apply keeps successful sync and failed target",UnityEngine.QualitySettings.vSyncCount==2&&UnityEngine.Application.targetFrameRate==60);
  UnityEngine.Application.fail=false;CIM2HiDpiV1.PacingEnabled=false;CIM2HiDpiV1.FramePacingTickAt(5001);
  Check("partial apply ownership restores both",UnityEngine.QualitySettings.vSyncCount==1&&UnityEngine.Application.targetFrameRate==-1);
  CIM2HiDpiV1.PacingEnabled=true;CIM2HiDpiV1.MonitorFail=true;CIM2HiDpiV1.FramePacingTickAt(5600);Check("failed monitor read preserves state",UnityEngine.QualitySettings.vSyncCount==1);
  CIM2HiDpiV1.MonitorFail=false;CIM2HiDpiV1.FramePacingTickAt(6200);Check("monitor read retries",UnityEngine.QualitySettings.vSyncCount==2);
  CIM2HiDpiV1.FramePacingTickAt(Int32.MaxValue-1);reads=CIM2HiDpiV1.MonitorReads;CIM2HiDpiV1.FramePacingTickAt(Int32.MinValue+10);Check("tick wrap remains bounded",reads==CIM2HiDpiV1.MonitorReads);
  CIM2HiDpiV1.PacingEnabled=false;CIM2HiDpiV1.FramePacingTickAt(Int32.MinValue+11);
  Console.WriteLine("PASS image-preserving pacing "+checks);return 0;
 }
}
