using System;
using System.Runtime.InteropServices;
using System.Threading;

internal static class HiDpiMonitorHarness
{
    private static int checks;
    private static void Near(string name, float actual, float expected, float tolerance)
    {
        checks++;
        if (Single.IsNaN(actual) || Math.Abs(actual - expected) > tolerance)
        {
            Console.WriteLine("FAIL " + name + ": expected " + expected + ", got " + actual);
            Environment.Exit(1);
        }
    }
    private static void Check(string name, bool condition)
    {
        checks++;
        if (!condition) { Console.WriteLine("FAIL " + name); Environment.Exit(1); }
    }
    private static byte[] Edid(int width, int height)
    {
        byte[] b = new byte[128];
        for (int i = 1; i < 7; i++) b[i] = 255;
        b[18] = 1; b[19] = 4; b[21] = 60; b[22] = 34;
        b[54] = 1; b[66] = (byte)width; b[67] = (byte)height;
        b[68] = (byte)(((width >> 8) << 4) | (height >> 8));
        Checksum(b);
        return b;
    }
    private static void Checksum(byte[] b)
    {
        int sum = 0;
        for (int i = 0; i < 127; i++) sum += b[i];
        b[127] = (byte)(-sum);
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(int ex, string cls, string title, int style,
        int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] private static extern IntPtr SetActiveWindow(IntPtr window);

    public static int Main()
    {
        Near("auto menu softens extra DPI", CIM2HiDpiV1.HiDpiSelectedScale(1,2,false),1.65f,0.00001f);
        Near("auto HUD retains detected DPI", CIM2HiDpiV1.HiDpiSelectedScale(1,2,true),2,0);
        Near("fixed preference overrides monitor", CIM2HiDpiV1.HiDpiSelectedScale(4,2,false),1.5f,0);
        Near("off restores native scale", CIM2HiDpiV1.HiDpiSelectedScale(-4,2,false),1,0);
        Near("invalid preference restores auto", CIM2HiDpiV1.HiDpiSelectedScale(Int32.MinValue,2,false),1.65f,0.00001f);
        Near("4K keeps the selected menu scale", CIM2HiDpiV1.HiDpiMenuFitScale(3840,2160,2),2,0);
        Near("small viewport keeps settings buttons reachable", CIM2HiDpiV1.HiDpiMenuFitScale(1024,720,2),720f/520f,0);
        // A 580.6 x 326.6 mm 4K panel has approximately 168 dpi: 175%.
        Near("4K 175 percent physical", CIM2HiDpiV1.PhysicalScale(3840,2160,581,327),1.75f,0.003f);
        Near("168 dpi", CIM2HiDpiV1.ScaleFromDpi(168),1.75f,0.00001f);
        Near("27 inch 4K continuous", CIM2HiDpiV1.PhysicalScale(3840,2160,598,336),1.6997f,0.002f);
        Near("27 inch 1440p", CIM2HiDpiV1.PhysicalScale(2560,1440,598,336),1.1331f,0.002f);
        Near("physical text height at nonnative aspect", CIM2HiDpiV1.PhysicalScale(2560,1600,598,336),1600f*25.4f/336f/96f,0.00001f);
        Near("24 inch 1080p lower bound", CIM2HiDpiV1.PhysicalScale(1920,1080,531,299),1,0);
        Near("portrait pixels", CIM2HiDpiV1.PhysicalScale(2160,3840,598,336),1.6997f,0.002f);
        Near("portrait dimensions", CIM2HiDpiV1.PhysicalScale(2160,3840,336,598),1.6997f,0.002f);
        Near("missing dimensions", CIM2HiDpiV1.PhysicalScale(3840,2160,0,336),1,0);
        Near("invalid dimensions", CIM2HiDpiV1.PhysicalScale(3840,2160,1,1),1,0);
        Near("missing pixels", CIM2HiDpiV1.PhysicalScale(0,2160,598,336),1,0);
        Near("nonfinite dpi", CIM2HiDpiV1.ScaleFromDpi(Single.NaN),1,0);
        Near("infinite dpi", CIM2HiDpiV1.ScaleFromDpi(Single.PositiveInfinity),1,0);
        Near("upper bound", CIM2HiDpiV1.ScaleFromDpi(600),3,0);
        Near("negative dpi", CIM2HiDpiV1.ScaleFromDpi(-96),1,0);
        int w,h;
        byte[] edid = Edid(598,336);
        Check("EDID detailed timing preferred", CIM2HiDpiV1.HiDpiEdidSize(edid,out w,out h) && w==598 && h==336);
        edid[54]=0; Checksum(edid);
        Check("EDID basic centimeters", CIM2HiDpiV1.HiDpiEdidSize(edid,out w,out h) && w==600 && h==340);
        edid[21]=0; Checksum(edid);
        Check("EDID aspect-only rejected", !CIM2HiDpiV1.HiDpiEdidSize(edid,out w,out h));
        edid=Edid(598,336); edid[8]++;
        Check("EDID checksum rejected", !CIM2HiDpiV1.HiDpiEdidSize(edid,out w,out h));
        edid=Edid(598,336); edid[0]=1; Checksum(edid);
        Check("EDID header rejected", !CIM2HiDpiV1.HiDpiEdidSize(edid,out w,out h));
        Check("EDID missing rejected", !CIM2HiDpiV1.HiDpiEdidSize(null,out w,out h));
        Check("exact monitor instance", CIM2HiDpiV1.HiDpiEdidPath("\\\\?\\DISPLAY#DEL1234#5&abcd&0&UID1#{guid}")=="SYSTEM\\CurrentControlSet\\Enum\\DISPLAY\\DEL1234\\5&abcd&0&UID1\\Device Parameters");
        Check("invalid monitor instance rejected", CIM2HiDpiV1.HiDpiEdidPath("\\\\?\\DISPLAY#DEL1234#..\\other#{guid}")==null);
        Check("missing monitor instance rejected", CIM2HiDpiV1.HiDpiEdidPath(null)==null);
        Near("full render mapping", CIM2HiDpiV1.HiDpiRenderScale(1.75f,3840,2160,3840,2160),1.75f,0.00001f);
        Near("half render avoids double scale", CIM2HiDpiV1.HiDpiRenderScale(1.75f,1920,1080,3840,2160),1,0);
        Near("window render mapping", CIM2HiDpiV1.HiDpiRenderScale(2,1600,900,2000,1125),1.6f,0.00001f);
        Check("foreign window rejected", !CIM2HiDpiV1.HiDpiOwnWindow(GetDesktopWindow()));
        Check("foreign window cannot supply pacing rate",CIM2HiDpiV1.HiDpiWindowRefreshRate(GetDesktopWindow())==0);
        Near("foreign window cannot supply monitor", CIM2HiDpiV1.HiDpiRefresh(GetDesktopWindow(),3840,2160,true),1,0);
        Check("foreign window fallback diagnosed", CIM2HiDpiV1.MonitorSource()=="unavailable:no-game-window");
        IntPtr window=CreateWindowExW(0,"STATIC","CIM2 HiDpi invisible probe",0,50,50,1280,720,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        Check("invisible probe window created", window!=IntPtr.Zero);
        try
        {
            Check("own window accepted", CIM2HiDpiV1.HiDpiOwnWindow(window));
            int refresh=CIM2HiDpiV1.HiDpiWindowRefreshRate(window);
            Check("own monitor pacing rate valid or unavailable",refresh==0 || (refresh>1 && refresh<=1000));
            Console.WriteLine("NATIVE window monitor refresh="+refresh);
            float scale=CIM2HiDpiV1.HiDpiRefresh(window,1280,720,false);
            Check("native scale finite and bounded", scale>=1 && scale<=3);
            Console.WriteLine("NATIVE scale="+scale.ToString("F5")+" source="+CIM2HiDpiV1.MonitorSource());
            SetActiveWindow(window);
            Check("invisible own thread window selected", CIM2HiDpiV1.GetActiveWindow()==window);
            float first=CIM2HiDpiV1.DetectScale(Int32.MaxValue,Int32.MaxValue,false);
            Near("native public detector result",first,3,0);
            Near("detector caches unchanged render mapping",CIM2HiDpiV1.DetectScale(Int32.MaxValue,Int32.MaxValue,false),first,0);
            Near("resolution change invalidates cache immediately",CIM2HiDpiV1.DetectScale(1,1,false),1,0);
            SetActiveWindow(IntPtr.Zero);
            CIM2HiDpiV1.HiDpiLastTick=unchecked(Environment.TickCount-1001);
            CIM2HiDpiV1.DetectScale(1280,720,false);
            Check("background keeps verified own window",CIM2HiDpiV1.HiDpiLastWindow==window && !CIM2HiDpiV1.MonitorSource().StartsWith("unavailable:"));
            float refreshed=CIM2HiDpiV1.DetectScale(1,1,false);
            Near("detector refreshes changed render mapping",refreshed,1,0);
            Console.WriteLine("NATIVE cached="+first.ToString("F5")+" refreshed="+refreshed.ToString("F5")+" source="+CIM2HiDpiV1.MonitorSource());
        }
        finally { DestroyWindow(window); }
        Console.WriteLine("PASS hidpi monitor checks="+checks);
        return 0;
    }
}
