using System;
using System.Runtime.InteropServices;
using UnityEngine;

// Visual fullscreen uses the current desktop pixels, never an exclusive device.
public static partial class CIM2HiDpiV1
{
    private static bool WindowInitialized,WindowFullscreen,WindowDirty=true,WindowHaveStyle,WindowRequestPending;
    private static int WindowStyle,WindowPoll,WindowScreenW,WindowScreenH,WindowRefresh;
    private static int WindowRequestedW,WindowRequestedH;
    private static int WindowRequestFrame,WindowReplyW,WindowReplyH,WindowReplySince,WindowReplySamples,WindowReplyFrame;
    private static int WindowFitW,WindowFitH,WindowFrameW,WindowFrameH,WindowCorrections;
    private static int WindowMonitorL,WindowMonitorT,WindowMonitorR,WindowMonitorB;
    private static int WindowWorkL,WindowWorkT,WindowWorkR,WindowWorkB;
    private static IntPtr WindowOwner;

    internal static bool WindowConstrain(ref int x,ref int y,ref int w,ref int h,
        int left,int top,int right,int bottom,int frameWidth,int frameHeight)
    {
        long availableW=(long)right-left-Math.Max(0,frameWidth),availableH=(long)bottom-top-Math.Max(0,frameHeight);
        if(availableW<1||availableH<1||w<1||h<1)return false;
        w=(int)Math.Min(w,availableW);h=(int)Math.Min(h,availableH);
        x=(int)Math.Max(left,Math.Min((long)x,(long)right-w-Math.Max(0,frameWidth)));
        y=(int)Math.Max(top,Math.Min((long)y,(long)bottom-h-Math.Max(0,frameHeight)));
        return true;
    }

    public static bool DisplayFullscreen(){return WindowInitialized?WindowFullscreen:Screen.fullScreen;}
    public static void DisplayInitialize()
    {
        Application.runInBackground=true;
        if(WindowInitialized)return;
        DisplaySetResolution(Screen.width,Screen.height,Screen.fullScreen,0);
    }
    public static void WindowInvalidate(){WindowDirty=true;}
    private static void WindowSettings()
    {
        // These setters only update DeviceSettings fields; native Apply owns
        // persistence. Early startup may precede creation of DeviceSettings.
        try{SettingsManager.screenWidth=WindowRequestedW;SettingsManager.screenHeight=WindowRequestedH;}catch(NullReferenceException){}
    }
    private static void WindowSubmit(int width,int height)
    {
        bool replacePending=WindowRequestPending;
        WindowRequestedW=Math.Max(1,width);WindowRequestedH=Math.Max(1,height);
        WindowSettings();WindowDirty=true;
        // Screen dimensions are the render backbuffer, independent of HWND's
        // client rectangle. The old player completes this request asynchronously.
        WindowRequestPending=replacePending||Screen.fullScreen||Screen.width!=WindowRequestedW||Screen.height!=WindowRequestedH;
        if(!WindowRequestPending)return;
        WindowScreenW=Screen.width;WindowScreenH=Screen.height;
        WindowRequestFrame=Time.frameCount;WindowReplySamples=0;
        Screen.SetResolution(WindowRequestedW,WindowRequestedH,false,WindowRefresh);
    }

    // The player can cap a windowed backbuffer without ever acknowledging
    // the requested size. Never interpret the unchanged pre-request frame,
    // a minimized window or several calls in one frame as an acknowledgement.
    private static bool WindowSmallerReply(int now)
    {
        int width=Screen.width,height=Screen.height,frame=Time.frameCount;
        if(WindowFullscreen||width<=0||height<=0||width>WindowRequestedW||height>WindowRequestedH||
            (width==WindowScreenW&&height==WindowScreenH)){WindowReplySamples=0;return false;}
        if(WindowReplySamples==0||width!=WindowReplyW||height!=WindowReplyH)
        {WindowReplySince=now;WindowReplyW=width;WindowReplyH=height;WindowReplySamples=0;}
        if(WindowReplySamples==0||frame!=WindowReplyFrame){WindowReplySamples++;WindowReplyFrame=frame;}
        return WindowReplySamples>=3&&unchecked((uint)(now-WindowReplySince))>=500;
    }

    private static bool WindowSameArea(int l,int t,int r,int b,int ml,int mt,int mr,int mb)
    {
        return l==WindowWorkL&&t==WindowWorkT&&r==WindowWorkR&&b==WindowWorkB&&
            ml==WindowMonitorL&&mt==WindowMonitorT&&mr==WindowMonitorR&&mb==WindowMonitorB;
    }

    private static IntPtr WindowFind()
    {
        IntPtr value=GetActiveWindow();
        if(!HiDpiOwnWindow(value))value=WindowOwner;
        if(!HiDpiOwnWindow(value))value=HiDpiLastWindow;
        return HiDpiOwnWindow(value)?value:IntPtr.Zero;
    }

    public static void DisplaySetResolution(int width,int height,bool fullscreen,int refresh)
    {
        bool sameMode=WindowInitialized&&WindowFullscreen==fullscreen&&WindowRefresh==refresh;
        bool reuse=sameMode&&!fullscreen&&!WindowRequestPending;
        Application.runInBackground=true;WindowInitialized=true;WindowFullscreen=fullscreen;WindowRefresh=refresh;WindowDirty=true;
        WindowCorrections=0;
        IntPtr window=WindowFind();
        int x,y,w,h,cw,ch,l,t,r,b,ml,mt,mr,mb;
        if(window!=IntPtr.Zero&&!IsIconic(window))
        {
            WindowCaptureStyle(window);
            if(!fullscreen&&WindowHaveStyle)
            {
                int current;
                if(WindowStyleRead(window,out current)&&current!=WindowStyle&&
                    WindowRead(window,out x,out y,out w,out h,out cw,out ch,out l,out t,out r,out b,out ml,out mt,out mr,out mb)&&
                    WindowStyleWrite(window,WindowStyle))WindowPosition(window,x,y,w,h);
            }
            if(WindowRead(window,out x,out y,out w,out h,out cw,out ch,out l,out t,out r,out b,out ml,out mt,out mr,out mb))
            {
                if(fullscreen){width=mr-ml;height=mb-mt;}
                else if(WindowConstrain(ref x,ref y,ref width,ref height,l,t,r,b,Math.Max(0,w-cw),Math.Max(0,h-ch)))
                {
                    // Reapplying the same fitted choice should not reset the device
                    // when the last negotiation settled on a slightly smaller size.
                    bool same=reuse&&width==WindowFitW&&height==WindowFitH&&WindowSameArea(l,t,r,b,ml,mt,mr,mb)&&
                        w-cw==WindowFrameW&&h-ch==WindowFrameH&&Screen.width==WindowRequestedW&&Screen.height==WindowRequestedH;
                    WindowFitW=width;WindowFitH=height;
                    if(same){width=WindowRequestedW;height=WindowRequestedH;}
                }
            }
        }
        if(sameMode&&WindowRequestPending&&width==WindowRequestedW&&height==WindowRequestedH)return;
        WindowSubmit(width,height);
    }

    private static void WindowCaptureStyle(IntPtr window)
    {
        if(WindowOwner!=window){WindowOwner=window;WindowHaveStyle=false;WindowDirty=true;WindowFitW=0;WindowCorrections=0;}
        if(!WindowHaveStyle)
        {
            WindowHaveStyle=WindowStyleRead(window,out WindowStyle);
            // A player first seen in exclusive mode has no ordinary frame to
            // restore. Use the game's nonresizable caption/system/minimize frame.
            if(WindowHaveStyle&&(WindowStyle&0x00c00000)==0)
                WindowStyle=(WindowStyle&~unchecked((int)0x80000000))|0x00ca0000;
        }
    }

    public static void WindowTick()
    {
        if(!WindowInitialized)return;
        int now=Environment.TickCount;
        if(WindowRequestPending)
        {
            if(Time.frameCount==WindowRequestFrame||Screen.fullScreen)return;
            if(Screen.width!=WindowRequestedW||Screen.height!=WindowRequestedH)
            {
                if(!WindowSmallerReply(now))return;
                IntPtr owner=WindowFind();
                if(owner==IntPtr.Zero||IsIconic(owner)){WindowReplySamples=0;return;}
                WindowRequestedW=Screen.width;WindowRequestedH=Screen.height;
            }
            WindowRequestPending=false;WindowDirty=true;
        }
        if(!WindowDirty&&WindowScreenW==Screen.width&&WindowScreenH==Screen.height&&unchecked((uint)(now-WindowPoll))<500)return;
        WindowPoll=now;
        try
        {
            IntPtr window=WindowFind();if(window==IntPtr.Zero||IsIconic(window))return;
            WindowCaptureStyle(window);if(!WindowHaveStyle)return;
            int x,y,w,h,cw,ch,l,t,r,b,ml,mt,mr,mb;
            if(!WindowRead(window,out x,out y,out w,out h,out cw,out ch,out l,out t,out r,out b,out ml,out mt,out mr,out mb))return;
            // Native shortcuts/intermediate state never express a change of the
            // saved visual checkbox. Reassert windowed using the current intent.
            if(Screen.fullScreen){WindowSubmit(WindowRequestedW,WindowRequestedH);return;}
            bool areaChanged=!WindowSameArea(l,t,r,b,ml,mt,mr,mb);
            bool geometryChanged=cw!=Screen.width||ch!=Screen.height||
                (WindowFullscreen?(x!=ml||y!=mt||w!=mr-ml||h!=mb-mt):(x<l||y<t||(long)x+w>r||(long)y+h>b));
            bool changed=WindowDirty||areaChanged||geometryChanged||WindowScreenW!=Screen.width||WindowScreenH!=Screen.height;
            if(!changed)return;
            if(areaChanged)
            {
                WindowCorrections=0;
                WindowMonitorL=ml;WindowMonitorT=mt;WindowMonitorR=mr;WindowMonitorB=mb;
                WindowWorkL=l;WindowWorkT=t;WindowWorkR=r;WindowWorkB=b;
            }
            if(WindowFullscreen)
            {
                if(mr<=ml||mb<=mt)return;
                // A new desktop mode/monitor needs one render resize. Focus restore
                // alone must not recreate the device or submit another resolution.
                if(WindowRequestedW!=mr-ml||WindowRequestedH!=mb-mt)
                {WindowSubmit(mr-ml,mb-mt);return;}
                int popup=(WindowStyle&~0x00cf0000)|unchecked((int)0x80000000);
                int current;if(!WindowStyleRead(window,out current))return;
                if(current!=popup&&!WindowStyleWrite(window,popup))return;
                if(!WindowPosition(window,ml,mt,mr-ml,mb-mt))return;
            }
            else
            {
                int current;if(!WindowStyleRead(window,out current))return;
                if(current!=WindowStyle)
                {
                    if(!WindowStyleWrite(window,WindowStyle)||!WindowPosition(window,x,y,w,h))return;
                    if(!WindowRead(window,out x,out y,out w,out h,out cw,out ch,out l,out t,out r,out b,out ml,out mt,out mr,out mb))return;
                }
                int nx=x,ny=y,nw=WindowRequestedW,nh=WindowRequestedH,fw=Math.Max(0,w-cw),fh=Math.Max(0,h-ch);
                if(!WindowConstrain(ref nx,ref ny,ref nw,ref nh,l,t,r,b,fw,fh))return;
                // A fit changes the render target first. Only after Unity has
                // acknowledged it may HWND be sized to that CLIENT + frame.
                if(nw!=WindowRequestedW||nh!=WindowRequestedH){WindowSubmit(nw,nh);return;}
                if(WindowCorrections>2&&(cw!=nw||ch!=nh)){WindowDirty=false;return;}
                // Win32 may also update Screen itself. If a previously aligned
                // edge has grown since the last poll, handle that reply below
                // before issuing another identical size at the same edge.
                bool grew=!areaChanged&&WindowScreenW==nw&&WindowScreenH==nh&&
                    ((cw>nw&&nw+fw==r-l)||(ch>nh&&nh+fh==b-t));
                if(nw==cw&&nh==ch)
                {
                    if((nx!=x||ny!=y)&&!WindowMove(window,nx,ny))return;
                }
                else if(!grew&&!WindowPosition(window,nx,ny,nw+fw,nh+fh))return;
            }
            if(!WindowRead(window,out x,out y,out w,out h,out cw,out ch,out l,out t,out r,out b,out ml,out mt,out mr,out mb))return;
            if(cw!=Screen.width||ch!=Screen.height||
                (!WindowFullscreen&&(cw!=WindowRequestedW||ch!=WindowRequestedH)))
            {
                if(!WindowFullscreen)
                {
                    // A rounded-up frame at the work-area edge cannot be used
                    // as the next target: the next fit would undo the resize.
                    // Back off only the measured excess on the affected axis.
                    if(++WindowCorrections>2){WindowDirty=false;WindowScreenW=Screen.width;WindowScreenH=Screen.height;return;}
                    if(cw>WindowRequestedW&&w>r-l)cw=Math.Max(1,WindowRequestedW-(w-(r-l)));
                    if(ch>WindowRequestedH&&h>b-t)ch=Math.Max(1,WindowRequestedH-(h-(b-t)));
                }
                WindowSubmit(cw,ch);return;
            }
            WindowCorrections=0;WindowFrameW=w-cw;WindowFrameH=h-ch;
            WindowSettings();
            WindowScreenW=Screen.width;WindowScreenH=Screen.height;WindowDirty=false;
        }
        catch {WindowDirty=true;}
    }

#if !HIDPI_WINDOW_TEST
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll",SetLastError=true)] private static extern bool GetWindowRect(IntPtr window,IntPtr rect);
    [DllImport("user32.dll",EntryPoint="GetWindowLongW",SetLastError=true)] private static extern int WindowGetLong(IntPtr window,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)] private static extern int WindowSetLong(IntPtr window,int index,int value);
    [DllImport("kernel32.dll",EntryPoint="SetLastError")] private static extern void WindowClearError(uint error);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
    private static bool WindowStyleRead(IntPtr window,out int style)
    {WindowClearError(0);style=WindowGetLong(window,-16);return style!=0||Marshal.GetLastWin32Error()==0;}
    private static bool WindowStyleWrite(IntPtr window,int style)
    {WindowClearError(0);int old=WindowSetLong(window,-16,style);return old!=0||Marshal.GetLastWin32Error()==0;}
    private static bool WindowPosition(IntPtr window,int x,int y,int w,int h)
    {return SetWindowPos(window,IntPtr.Zero,x,y,w,h,0x0034);}// NOZORDER|NOACTIVATE|FRAMECHANGED.
    private static bool WindowMove(IntPtr window,int x,int y)
    {return SetWindowPos(window,IntPtr.Zero,x,y,0,0,0x0015);}// NOSIZE|NOZORDER|NOACTIVATE.
    private static bool WindowRead(IntPtr window,out int x,out int y,out int w,out int h,out int cw,out int ch,
        out int l,out int t,out int r,out int b,out int ml,out int mt,out int mr,out int mb)
    {
        x=y=w=h=cw=ch=l=t=r=b=ml=mt=mr=mb=0;
        if(IsIconic(window))return false;
        IntPtr rect=HiDpiBuffer(16),client=HiDpiBuffer(16),info=HiDpiBuffer(104);
        try
        {
            IntPtr monitor=MonitorFromWindow(window,2);Marshal.WriteInt32(info,104);
            if(monitor==IntPtr.Zero||!GetWindowRect(window,rect)||!GetClientRect(window,client)||!GetMonitorInfoW(monitor,info))return false;
            x=Marshal.ReadInt32(rect,0);y=Marshal.ReadInt32(rect,4);w=Marshal.ReadInt32(rect,8)-x;h=Marshal.ReadInt32(rect,12)-y;
            cw=Marshal.ReadInt32(client,8);ch=Marshal.ReadInt32(client,12);
            ml=Marshal.ReadInt32(info,4);mt=Marshal.ReadInt32(info,8);mr=Marshal.ReadInt32(info,12);mb=Marshal.ReadInt32(info,16);
            l=Marshal.ReadInt32(info,20);t=Marshal.ReadInt32(info,24);r=Marshal.ReadInt32(info,28);b=Marshal.ReadInt32(info,32);
            return w>0&&h>0&&cw>0&&ch>0&&r>l&&b>t;
        }
        finally{Marshal.FreeHGlobal(rect);Marshal.FreeHGlobal(client);Marshal.FreeHGlobal(info);}
    }
#endif
}
