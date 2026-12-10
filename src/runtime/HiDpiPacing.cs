using System;
using UnityEngine;

// Presentation cadence only. Native image-quality settings and simulation
// schedules remain owned by CIM2. All owned runtime values are reversible.
public static partial class CIM2HiDpiV1
{
    private static bool HiDpiPacingOwnVSync,HiDpiPacingOwnTarget,HiDpiPacingPolled;
    private static int HiDpiPacingSavedVSync,HiDpiPacingAppliedVSync;
    private static int HiDpiPacingSavedTarget,HiDpiPacingAppliedTarget,HiDpiPacingPoll;

    internal static bool FramePacingIntegrated(int vendor,string device)
    {
        if(vendor!=0x8086 || String.IsNullOrEmpty(device))return false;
        string name=device.ToUpperInvariant();
        if(name.IndexOf("XE MAX")>=0)return false;
        return name.IndexOf("130V")>=0 || name.IndexOf("140V")>=0 ||
            name.IndexOf("IRIS")>=0 || name.IndexOf("UHD")>=0 ||
            name.IndexOf("HD GRAPHICS")>=0 || name.IndexOf("ARC(TM) GRAPHICS")>=0;
    }

    internal static void FramePacingStep(bool enabled,int vendor,string device,int refresh,ref int vSync,ref int target)
    {
        // A native setting or another owner supersedes this helper's last write.
        if(HiDpiPacingOwnVSync && vSync!=HiDpiPacingAppliedVSync)HiDpiPacingOwnVSync=false;
        if(HiDpiPacingOwnTarget && target!=HiDpiPacingAppliedTarget)HiDpiPacingOwnTarget=false;
        int nativeVSync=HiDpiPacingOwnVSync?HiDpiPacingSavedVSync:vSync;
        int nativeTarget=HiDpiPacingOwnTarget?HiDpiPacingSavedTarget:target;
        int desiredVSync=nativeVSync,desiredTarget=nativeTarget;
        if(enabled && FramePacingIntegrated(vendor,device))
        {
            if(nativeVSync==0)
                desiredTarget=nativeTarget>0 && nativeTarget<60 ? nativeTarget : 60;
            else if(nativeVSync>0 && refresh>=60 && refresh<=120 && refresh%60==0)
                desiredVSync=Math.Max(nativeVSync,refresh/60);
        }
        HiDpiPacingSavedVSync=nativeVSync;HiDpiPacingSavedTarget=nativeTarget;
        HiDpiPacingAppliedVSync=desiredVSync;HiDpiPacingAppliedTarget=desiredTarget;
        HiDpiPacingOwnVSync=desiredVSync!=nativeVSync;
        HiDpiPacingOwnTarget=desiredTarget!=nativeTarget;
        vSync=desiredVSync;target=desiredTarget;
    }

    internal static void FramePacingTick()
    { FramePacingTickAt(Environment.TickCount); }

    internal static void FramePacingTickAt(int now)
    {
        bool active=HiDpiActive();
        if(!active && !HiDpiPacingOwnVSync && !HiDpiPacingOwnTarget)return;
        if(active && HiDpiPacingPolled && unchecked((uint)(now-HiDpiPacingPoll))<500)return;
        HiDpiPacingPoll=now;HiDpiPacingPolled=true;
        try
        {
            int oldVSync=QualitySettings.vSyncCount,oldTarget=Application.targetFrameRate;
            int desiredVSync=oldVSync,desiredTarget=oldTarget;
            bool ownedVSync=HiDpiPacingOwnVSync,ownedTarget=HiDpiPacingOwnTarget;
            int savedVSync=HiDpiPacingSavedVSync,appliedVSync=HiDpiPacingAppliedVSync;
            int savedTarget=HiDpiPacingSavedTarget,appliedTarget=HiDpiPacingAppliedTarget;
            FramePacingStep(active,active?SystemInfo.graphicsDeviceVendorID:0,
                active?SystemInfo.graphicsDeviceName:null,active?FramePacingRefreshRate():0,
                ref desiredVSync,ref desiredTarget);
            try
            {
                if(desiredVSync!=oldVSync)QualitySettings.vSyncCount=desiredVSync;
            }
            catch
            {
                HiDpiPacingOwnVSync=ownedVSync;HiDpiPacingSavedVSync=savedVSync;HiDpiPacingAppliedVSync=appliedVSync;
                HiDpiPacingOwnTarget=ownedTarget;HiDpiPacingSavedTarget=savedTarget;HiDpiPacingAppliedTarget=appliedTarget;
                throw;
            }
            try
            {
                if(desiredTarget!=oldTarget)Application.targetFrameRate=desiredTarget;
            }
            catch
            {
                HiDpiPacingOwnTarget=ownedTarget;HiDpiPacingSavedTarget=savedTarget;HiDpiPacingAppliedTarget=appliedTarget;
                throw;
            }
        }
        catch { /* A lost device is retried after the next bounded poll. */ }
    }
}
