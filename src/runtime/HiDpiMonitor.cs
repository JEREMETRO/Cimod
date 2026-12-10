using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// Raw buffers keep this helper independent of struct/custom-attribute imports.
// All operating-system queries are read-only; DPI awareness is never changed.
public static partial class CIM2HiDpiV1
{
    internal static string HiDpiSource = "unavailable:not-sampled";
    internal static int HiDpiLastTick;
    internal static bool HiDpiSampled;
    internal static float HiDpiLastScale = 1;
    internal static IntPtr HiDpiLastWindow=IntPtr.Zero;
    internal static int HiDpiLastRenderWidth,HiDpiLastRenderHeight;
    internal static bool HiDpiLastFullscreen;

    [DllImport("user32.dll")] internal static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] internal static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern bool GetMonitorInfoW(IntPtr monitor, IntPtr info);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern bool EnumDisplaySettingsW(string device, int mode, IntPtr info);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] internal static extern bool EnumDisplayDevicesW(string device, uint index, IntPtr info, uint flags);
    [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr window, IntPtr rect);
    [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr window, IntPtr point);
    [DllImport("user32.dll")] internal static extern bool LogicalToPhysicalPointForPerMonitorDPI(IntPtr window, IntPtr point);
    [DllImport("shcore.dll")] internal static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint x, out uint y);

    public static float ScaleFromDpi(float dpi)
    {
        if (Single.IsNaN(dpi) || Single.IsInfinity(dpi) || dpi <= 0) return 1;
        return Math.Max(1, Math.Min(3, dpi / 96));
    }

    internal static int HiDpiValidatePreference(int value)
    {
        return value >= -6 && value <= 6 && value != 0 ? value : 1;
    }

    internal static float HiDpiSelectedScale(int preference,float detected,bool hud)
    {
        preference=HiDpiValidatePreference(preference);
        if(preference<0)return 1;
        if(preference>1)return 1+(preference-2)*0.25f;
        if(Single.IsNaN(detected) || Single.IsInfinity(detected) || detected<1)return 1;
        return hud ? detected : 1+(detected-1)*0.65f;
    }

    internal static float HiDpiMenuFitScale(int width,int height,float scale)
    {
        // Leave room for the native 580 x 466 settings window and its buttons.
        float maximum=Math.Max(1,Math.Min(width/640.0f,height/520.0f));
        return Math.Min(scale,maximum);
    }

    public static float PhysicalScale(int pixelWidth, int pixelHeight, int widthMm, int heightMm)
    {
        if (pixelWidth <= 0 || pixelHeight <= 0 || !HiDpiValidMm(widthMm,heightMm)) return 1;
        // Text size follows the physical vertical axis, including a rotated panel.
        // A diagonal average would change text height in a non-native aspect mode.
        int verticalMm = (pixelWidth>=pixelHeight)==(widthMm>=heightMm) ? heightMm : widthMm;
        return ScaleFromDpi((float)(25.4*pixelHeight/verticalMm));
    }

    public static string MonitorSource() { return HiDpiSource; }

    internal static int FramePacingRefreshRate()
    {
        IntPtr window=GetActiveWindow();
        if(!HiDpiOwnWindow(window))window=HiDpiLastWindow;
        if(!HiDpiOwnWindow(window))
            using(Process process=Process.GetCurrentProcess()){window=process.MainWindowHandle;}
        return HiDpiWindowRefreshRate(window);
    }

    internal static int HiDpiWindowRefreshRate(IntPtr window)
    {
        if(!HiDpiOwnWindow(window))return 0;
        IntPtr info=IntPtr.Zero,mode=IntPtr.Zero;
        try
        {
            IntPtr monitor=MonitorFromWindow(window,2);
            if(monitor==IntPtr.Zero)return 0;
            info=HiDpiBuffer(104);Marshal.WriteInt32(info,104);
            if(!GetMonitorInfoW(monitor,info))return 0;
            string device=Marshal.PtrToStringUni(new IntPtr(info.ToInt64()+40),32).TrimEnd('\0');
            if(device.Length==0)return 0;
            mode=HiDpiBuffer(220);Marshal.WriteInt16(mode,68,220);
            if(!EnumDisplaySettingsW(device,-1,mode))return 0;
            int hz=Marshal.ReadInt32(mode,184);
            return hz>1 && hz<=1000 ? hz : 0;
        }
        finally
        {
            if(mode!=IntPtr.Zero)Marshal.FreeHGlobal(mode);
            if(info!=IntPtr.Zero)Marshal.FreeHGlobal(info);
        }
    }

    public static float DetectScale(int renderWidth, int renderHeight, bool fullscreen)
    {
        int now = Environment.TickCount;
        if (HiDpiSampled && renderWidth==HiDpiLastRenderWidth && renderHeight==HiDpiLastRenderHeight &&
            fullscreen==HiDpiLastFullscreen && unchecked((uint)(now-HiDpiLastTick)) < 1000) return HiDpiLastScale;
        HiDpiSampled=true; HiDpiLastTick=now;
        HiDpiLastRenderWidth=renderWidth;HiDpiLastRenderHeight=renderHeight;HiDpiLastFullscreen=fullscreen;
        IntPtr window=IntPtr.Zero;
        try
        {
            window=GetActiveWindow();
            if (!HiDpiOwnWindow(window))
            {
                // Mono's MainWindowHandle is unavailable on some Unity builds.
                // Keep a verified game window usable while the game is in background.
                window=HiDpiLastWindow;
                if (!HiDpiOwnWindow(window))
                    using (Process process=Process.GetCurrentProcess()) { window=process.MainWindowHandle; }
            }
            if (HiDpiOwnWindow(window)) HiDpiLastWindow=window;
            HiDpiLastScale=HiDpiRefresh(window,renderWidth,renderHeight,fullscreen);
        }
        catch { HiDpiSource="unavailable:window-query"; HiDpiLastScale=1; }
        return HiDpiLastScale;
    }

    internal static bool HiDpiOwnWindow(IntPtr window)
    {
        if (window==IntPtr.Zero) return false;
        uint pid;
        if (GetWindowThreadProcessId(window,out pid)==0) return false;
        using (Process process=Process.GetCurrentProcess()) { return pid==(uint)process.Id; }
    }

    internal static IntPtr HiDpiBuffer(int size)
    {
        IntPtr buffer=Marshal.AllocHGlobal(size);
        try { Marshal.Copy(new byte[size],0,buffer,size); return buffer; }
        catch { Marshal.FreeHGlobal(buffer); throw; }
    }

    internal static bool HiDpiValidMm(int w,int h) { return w>=20 && h>=20 && w<=10000 && h<=10000; }

    internal static bool HiDpiEdidSize(byte[] bytes,out int w,out int h)
    {
        w=0; h=0;
        if (bytes==null || bytes.Length<128 || bytes[0]!=0 || bytes[7]!=0) return false;
        for (int i=1;i<7;i++) if (bytes[i]!=255) return false;
        int sum=0;
        for (int i=0;i<128;i++) sum+=bytes[i];
        if ((sum&255)!=0) return false;
        for (int i=54;i<=108;i+=18)
        {
            if (bytes[i]==0 && bytes[i+1]==0) continue;
            int x=bytes[i+12]+((bytes[i+14]&240)<<4);
            int y=bytes[i+13]+((bytes[i+14]&15)<<8);
            if (HiDpiValidMm(x,y)) { w=x; h=y; return true; }
        }
        int bw=bytes[21]*10, bh=bytes[22]*10;
        // EDID 1.4 encodes aspect ratio if only one basic-size byte is zero.
        if (!HiDpiValidMm(bw,bh)) return false;
        w=bw; h=bh; return true;
    }

    internal static string HiDpiEdidPath(string id)
    {
        if (id==null || !id.StartsWith("\\\\?\\")) return null;
        string[] parts=id.Substring(4).Split('#');
        if (parts.Length!=4 || !String.Equals(parts[0],"DISPLAY",StringComparison.OrdinalIgnoreCase)) return null;
        for (int i=1;i<=2;i++)
            if (parts[i].Length==0 || parts[i].IndexOf('\\')>=0 || parts[i].IndexOf('/')>=0 || parts[i].IndexOf('.')>=0) return null;
        return "SYSTEM\\CurrentControlSet\\Enum\\DISPLAY\\"+parts[1]+"\\"+parts[2]+"\\Device Parameters";
    }

    internal static bool HiDpiReadEdid(string device,out int w,out int h)
    {
        w=0; h=0;
        IntPtr display=HiDpiBuffer(840); // DISPLAY_DEVICEW: 4+64+256+4+256+256.
        try
        {
            for (uint index=0;index<32;index++)
            {
                Marshal.WriteInt32(display,840);
                if (!EnumDisplayDevicesW(device,index,display,1)) break; // EDD_GET_DEVICE_INTERFACE_NAME.
                if ((Marshal.ReadInt32(display,324)&1)==0) continue; // DISPLAY_DEVICE_ACTIVE.
                string path=HiDpiEdidPath(Marshal.PtrToStringUni(new IntPtr(display.ToInt64()+328),128).TrimEnd('\0'));
                if (path==null) continue;
                RegistryKey key=null;
                try
                {
                    key=Registry.LocalMachine.OpenSubKey(path,false);
                    byte[] edid=key==null ? null : key.GetValue("EDID") as byte[];
                    if (HiDpiEdidSize(edid,out w,out h)) return true;
                }
                catch { /* A denied/stale exact instance falls through to raw DPI. */ }
                finally { if (key!=null) key.Close(); }
            }
        }
        finally { Marshal.FreeHGlobal(display); }
        return false;
    }

    internal static float HiDpiRenderScale(float physical,int rw,int rh,int pw,int ph)
    {
        if (rw<=0 || rh<=0 || pw<=0 || ph<=0) return 1;
        float mapping=Math.Min((float)rw/pw,(float)rh/ph);
        return ScaleFromDpi(physical*mapping*96);
    }

    internal static bool HiDpiClientPixels(IntPtr window,out int w,out int h)
    {
        w=0; h=0;
        IntPtr rect=HiDpiBuffer(16), a=IntPtr.Zero, b=IntPtr.Zero;
        try
        {
            if (!GetClientRect(window,rect)) return false;
            int cw=Marshal.ReadInt32(rect,8), ch=Marshal.ReadInt32(rect,12);
            if (cw<=1 || ch<=1) return false;
            a=HiDpiBuffer(8); b=HiDpiBuffer(8);
            Marshal.WriteInt32(b,0,cw); Marshal.WriteInt32(b,4,ch);
            if (!ClientToScreen(window,a) || !ClientToScreen(window,b)) return false;
            try
            {
                if (!LogicalToPhysicalPointForPerMonitorDPI(window,a) || !LogicalToPhysicalPointForPerMonitorDPI(window,b)) return false;
            }
            catch (EntryPointNotFoundException) { /* Pre-8.1: use available client coordinates. */ }
            w=Marshal.ReadInt32(b,0)-Marshal.ReadInt32(a,0);
            h=Marshal.ReadInt32(b,4)-Marshal.ReadInt32(a,4);
            return w>0 && h>0;
        }
        finally
        {
            if (b!=IntPtr.Zero) Marshal.FreeHGlobal(b);
            if (a!=IntPtr.Zero) Marshal.FreeHGlobal(a);
            Marshal.FreeHGlobal(rect);
        }
    }

    internal static float HiDpiRefresh(IntPtr window,int rw,int rh,bool fullscreen)
    {
        HiDpiSource="unavailable:no-game-window";
        if (!HiDpiOwnWindow(window)) return 1;
        IntPtr info=IntPtr.Zero, mode=IntPtr.Zero;
        try
        {
            IntPtr monitor=MonitorFromWindow(window,2); // MONITOR_DEFAULTTONEAREST.
            if (monitor==IntPtr.Zero) return 1;
            info=HiDpiBuffer(104); Marshal.WriteInt32(info,104);
            if (!GetMonitorInfoW(monitor,info)) return 1;
            string device=Marshal.PtrToStringUni(new IntPtr(info.ToInt64()+40),32).TrimEnd('\0');
            mode=HiDpiBuffer(220); Marshal.WriteInt16(mode,68,220);
            bool modeOk=EnumDisplaySettingsW(device,-1,mode); // ENUM_CURRENT_SETTINGS, physical pixels.
            int pw=modeOk ? Marshal.ReadInt32(mode,172) : 0;
            int ph=modeOk ? Marshal.ReadInt32(mode,176) : 0;
            int mmw,mmh;
            float physical=1;
            string source="unavailable";
            if (pw>0 && ph>0 && HiDpiReadEdid(device,out mmw,out mmh))
            {
                physical=PhysicalScale(pw,ph,mmw,mmh);
                source="edid:"+mmw+"x"+mmh+"mm";
            }
            else
            {
                uint dx,dy;
                try
                {
                    if (GetDpiForMonitor(monitor,2,out dx,out dy)==0 && dx>0 && dy>0)
                    { physical=ScaleFromDpi((dx+dy)/2.0f); source="raw-dpi:"+dx+"x"+dy; }
                    else if (GetDpiForMonitor(monitor,0,out dx,out dy)==0 && dx>0 && dy>0)
                    { physical=ScaleFromDpi((dx+dy)/2.0f); source="effective-dpi:"+dx+"x"+dy; }
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
            }
            int mappedW=pw,mappedH=ph;
            if (!fullscreen && !HiDpiClientPixels(window,out mappedW,out mappedH))
            { HiDpiSource=device+" "+source+" unavailable:client-pixels"; return 1; }
            HiDpiSource=device+" "+source+" mode="+pw+"x"+ph+" target="+mappedW+"x"+mappedH+" render="+rw+"x"+rh;
            if (source=="unavailable") return 1;
            return HiDpiRenderScale(physical,rw,rh,mappedW,mappedH);
        }
        catch { HiDpiSource="unavailable:monitor-query"; return 1; }
        finally
        {
            if (mode!=IntPtr.Zero) Marshal.FreeHGlobal(mode);
            if (info!=IntPtr.Zero) Marshal.FreeHGlobal(info);
        }
    }
}
