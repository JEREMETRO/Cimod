using System;
using System.Runtime.InteropServices;
public static class SettingsManager {public static int screenWidth,screenHeight;}
namespace UnityEngine {
 public static class Application {public static bool runInBackground;}
 public static class Time {public static int frameCount;}
 public static class Screen {
  public static int width=1280,height=720,calls,requestW,requestH;public static bool fullScreen,pending;
  public static void SetResolution(int w,int h,bool full,int refresh){requestW=w;requestH=h;pending=true;calls++;}
  public static void Complete(){if(!pending)return;width=requestW;height=requestH;fullScreen=false;pending=false;CIM2HiDpiV1.TestUnityNative(width,height);}
 }
}
public static partial class CIM2HiDpiV1 {
 static int style=0x14ca0000,x=100,y=100,w=1296,h=759,positions,workW=2880,workH=1760,frameW=16,frameH=39;
 static bool reads=true,iconic;static IntPtr handle=new IntPtr(42);
 static bool IsIconic(IntPtr window){return iconic;}
 internal static IntPtr HiDpiLastWindow;
 internal static IntPtr GetActiveWindow(){return handle;}
 internal static bool HiDpiOwnWindow(IntPtr value){return value==handle;}
 internal static IntPtr HiDpiBuffer(int n){IntPtr p=Marshal.AllocHGlobal(n);Marshal.Copy(new byte[n],0,p,n);return p;}
 static bool WindowRead(IntPtr window,out int ox,out int oy,out int ow,out int oh,out int cw,out int ch,out int l,out int t,out int r,out int b,out int ml,out int mt,out int mr,out int mb){ox=iconic?-32000:x;oy=iconic?-32000:y;ow=w;oh=h;l=0;t=0;r=workW;b=workH;ml=0;mt=0;mr=2880;mb=1920;bool popup=(style&0x00c00000)==0;cw=w-(popup?0:frameW);ch=h-(popup?0:frameH);return reads;}
 static bool WindowStyleRead(IntPtr window,out int value){value=style;return reads;}
 static bool WindowStyleWrite(IntPtr window,int value){style=value;return reads;}
 internal static int TestExtraW,TestExtraH;
 internal static bool TestFollow;
 internal static int TestMoves;
 static bool WindowMove(IntPtr window,int px,int py){
  if(!reads)return false;
  x=px;y=py;TestMoves++;return true;
 }
 static bool WindowPosition(IntPtr window,int px,int py,int pw,int ph){
  if(!reads)return false;
  x=px;y=py;w=pw+(pw==workW?TestExtraW:0);h=ph+(ph==workH?TestExtraH:0);
  if(TestFollow && !TestPopup()){UnityEngine.Screen.width=w-frameW;UnityEngine.Screen.height=h-frameH;}
  positions++;return true;
 }
 // Model the observed old player: SetResolution can leave OUTER=request,
 // and completing a windowed request overwrites a previously applied popup.
 internal static void TestUnityNative(int rw,int rh){style=0x14ca0000;w=rw;h=rh;}
 internal static bool TestAligned(){bool popup=(style&0x00c00000)==0;return UnityEngine.Screen.width==w-(popup?0:frameW)&&UnityEngine.Screen.height==h-(popup?0:frameH);}
 internal static bool TestPopup(){return (style&0x00c00000)==0;}
 internal static int TestPositions(){return positions;}
 internal static void TestReadFailure(bool value){reads=!value;}
 internal static void TestIconic(bool value){iconic=value;}
 internal static void TestWork(int width,int height){workW=width;workH=height;}
 internal static void TestFrame(int width,int height){frameW=width;frameH=height;}
}
internal static class HiDpiWindowHarness {
 static int checks;static void Check(string name,bool condition){checks++;if(!condition){Console.WriteLine("FAIL "+name);Environment.Exit(1);}}
 static void Tick(){UnityEngine.Time.frameCount++;CIM2HiDpiV1.WindowTick();}
 static void Complete(){UnityEngine.Screen.Complete();Tick();Tick();}
 public static int Main(){
  int x=-3,y=-25,w=2880,h=1920;
  Check("desktop-sized client leaves title reachable",CIM2HiDpiV1.WindowConstrain(ref x,ref y,ref w,ref h,0,0,2880,1880,16,39)&&x==0&&y==0&&w==2864&&h==1841);
  x=100;y=100;w=800;h=600;CIM2HiDpiV1.WindowConstrain(ref x,ref y,ref w,ref h,0,0,3840,2080,32,78);Check("small window stays put at DPI200",x==100&&y==100&&w==800&&h==600);
  x=0;y=-80;w=3840;h=2160;CIM2HiDpiV1.WindowConstrain(ref x,ref y,ref w,ref h,0,0,3840,2080,32,78);Check("4K DPI200 uses actual frame",x==0&&y==0&&w==3808&&h==2002);
  x=-5000;y=20;w=700;h=500;CIM2HiDpiV1.WindowConstrain(ref x,ref y,ref w,ref h,-1920,0,0,1040,16,39);Check("negative monitor coordinates",x==-1920&&y==20&&w==700&&h==500);
  Check("invalid read preserves request",!CIM2HiDpiV1.WindowConstrain(ref x,ref y,ref w,ref h,0,0,0,0,16,39)&&w==700);
  CIM2HiDpiV1.DisplaySetResolution(2880,1760,false,60);Complete();
  Check("constrained client matches independent Unity backbuffer",CIM2HiDpiV1.TestAligned());
  Check("settings contain fitted client pixels",SettingsManager.screenWidth==2864&&SettingsManager.screenHeight==1721);
  int calls=UnityEngine.Screen.calls,positions=CIM2HiDpiV1.TestPositions();Tick();Tick();Check("settled ordinary window never resubmits or repositions",calls==UnityEngine.Screen.calls&&positions==CIM2HiDpiV1.TestPositions());
  CIM2HiDpiV1.DisplaySetResolution(800,600,false,60);positions=CIM2HiDpiV1.TestPositions();Tick();Tick();
  Check("uncompleted Unity request preserves current native geometry",positions==CIM2HiDpiV1.TestPositions());Complete();Check("small client and backbuffer remain equal",CIM2HiDpiV1.TestAligned()&&UnityEngine.Screen.width==800&&UnityEngine.Screen.height==600);
  CIM2HiDpiV1.DisplaySetResolution(1024,768,true,60);calls=UnityEngine.Screen.calls;positions=CIM2HiDpiV1.TestPositions();Tick();Tick();
  Check("popup waits for async windowed completion",!CIM2HiDpiV1.TestPopup()&&positions==CIM2HiDpiV1.TestPositions()&&calls==UnityEngine.Screen.calls);
  CIM2HiDpiV1.DisplayInitialize();Check("initialize preserves pending fullscreen",CIM2HiDpiV1.DisplayFullscreen()&&calls==UnityEngine.Screen.calls);
  Complete();Check("completed visual fullscreen is native size nonexclusive and aligned",CIM2HiDpiV1.TestPopup()&&CIM2HiDpiV1.TestAligned()&&!UnityEngine.Screen.fullScreen&&UnityEngine.Screen.width==2880&&UnityEngine.Screen.height==1920);
  calls=UnityEngine.Screen.calls;CIM2HiDpiV1.WindowInvalidate();Tick();Tick();Check("focus restore never repeats completed resolution",calls==UnityEngine.Screen.calls);
  positions=CIM2HiDpiV1.TestPositions();CIM2HiDpiV1.TestIconic(true);CIM2HiDpiV1.WindowInvalidate();Tick();Check("minimize never restores or moves native window",positions==CIM2HiDpiV1.TestPositions()&&calls==UnityEngine.Screen.calls);CIM2HiDpiV1.TestIconic(false);Tick();
  CIM2HiDpiV1.DisplaySetResolution(800,600,false,60);Complete();Check("roundtrip restores caption and aligned small client",!CIM2HiDpiV1.TestPopup()&&CIM2HiDpiV1.TestAligned());
  CIM2HiDpiV1.TestWork(700,500);CIM2HiDpiV1.WindowInvalidate();Tick();Check("work-area shrink submits one fitted backbuffer request",UnityEngine.Screen.pending&&UnityEngine.Screen.requestW==684&&UnityEngine.Screen.requestH==461);calls=UnityEngine.Screen.calls;Tick();Check("pending fit never repeats resolution",calls==UnityEngine.Screen.calls);Complete();Check("work-area fitted geometry remains aligned",CIM2HiDpiV1.TestAligned()&&SettingsManager.screenWidth==684&&SettingsManager.screenHeight==461);
  positions=CIM2HiDpiV1.TestPositions();calls=UnityEngine.Screen.calls;CIM2HiDpiV1.TestReadFailure(true);CIM2HiDpiV1.WindowInvalidate();Tick();Check("failed read never changes geometry or resolution",positions==CIM2HiDpiV1.TestPositions()&&calls==UnityEngine.Screen.calls);CIM2HiDpiV1.TestReadFailure(false);
  bool intent=CIM2HiDpiV1.DisplayFullscreen();UnityEngine.Screen.fullScreen=true;Tick();Check("native fullscreen observation never flips visual intent",CIM2HiDpiV1.DisplayFullscreen()==intent);
  Complete();CIM2HiDpiV1.TestWork(2880,1760);CIM2HiDpiV1.TestFrame(6,51);CIM2HiDpiV1.DisplaySetResolution(2880,1760,false,60);Complete();
  Check("observed 6 by 51 frame has aligned buffer and reachable client",CIM2HiDpiV1.TestAligned()&&UnityEngine.Screen.width==2874&&UnityEngine.Screen.height==1709);
  int actualW=UnityEngine.Screen.width,actualH=UnityEngine.Screen.height;CIM2HiDpiV1.DisplaySetResolution(900,700,false,60);calls=UnityEngine.Screen.calls;CIM2HiDpiV1.DisplaySetResolution(actualW,actualH,false,60);
  Check("request matching current buffer still supersedes older pending target",UnityEngine.Screen.calls==calls+1&&UnityEngine.Screen.requestW==actualW&&UnityEngine.Screen.requestH==actualH);Complete();Check("superseded request settles without changing chosen client",CIM2HiDpiV1.TestAligned()&&UnityEngine.Screen.width==actualW&&UnityEngine.Screen.height==actualH);
  Console.WriteLine("PASS independent window/backbuffer state "+checks);return 0;
 }
}
