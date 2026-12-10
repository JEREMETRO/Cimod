using System;
using UnityEngine;

public static partial class CIM2HiDpiV1 {
    private const string HiDpiPreferenceKey="CIM2.Modifier.HiDpi";
    private static int HiDpiPreference,HiDpiPendingPreference;

    internal static int HiDpiCurrentPreference()
    {
        if(HiDpiPreference==0)
            HiDpiPreference=HiDpiValidatePreference(PlayerPrefs.GetInt(HiDpiPreferenceKey,1));
        return HiDpiPreference;
    }

    internal static bool HiDpiActive() { return HiDpiCurrentPreference()>0; }
    public static bool WindowFlash(bool requested) { return requested && !HiDpiActive(); }

    internal static void HiDpiSavePreference(int value)
    {
        if(value==HiDpiCurrentPreference() && HiDpiPendingPreference==0)return;
        PlayerPrefs.SetInt(HiDpiPreferenceKey,value);
        PlayerPrefs.Save();
        HiDpiPendingPreference=value;
    }

    internal static void HiDpiApplyPreference()
    {
        HiDpiConsumePreference();
        FramePacingTick();
    }

    private static void HiDpiConsumePreference()
    {
        if(HiDpiPendingPreference==0)return;
        int old=HiDpiCurrentPreference();
        HiDpiPreference=HiDpiPendingPreference;
        HiDpiPendingPreference=0;
        if(old==HiDpiPreference)return;
        HiDpiLayoutRefreshPending=true;
        HiDpiFontDirty=true;
        HiDpiHudScaleFrame=-1;
        if(old>0 && HiDpiPreference<0)
        {
            HudRestore();
            FontRestoreProviders();
        }
        else if(old<0 && HiDpiPreference>0)
        {
            HudResume();
            HiDpiFontScanned=false;
        }
    }

    private static float HiDpiScaleFor(bool hud)
    {
        int preference=HiDpiCurrentPreference();
        float detected=preference==1 ? DetectScale(Screen.width,Screen.height,Screen.fullScreen) : 1;
        float scale=HiDpiSelectedScale(preference,detected,hud);
        return hud ? scale : HiDpiMenuFitScale(Screen.width,Screen.height,scale);
    }

    public static float Scale() { return HiDpiScaleFor(false); }
    internal static float HudScale() { return HiDpiScaleFor(true); }
    public static int LogicalSize(int pixels, float scale) {
        if (Single.IsNaN(scale) || Single.IsInfinity(scale) || scale < 1) scale = 1;
        return Math.Max(2, (int)Math.Round(pixels / (double)scale));
    }
    public static int Width() { return LogicalSize(Screen.width, Scale()); }
    public static int Height() { return LogicalSize(Screen.height, Scale()); }
    public static Vector3 Mouse() {
        Vector3 p = Input.mousePosition;
        float scale = Scale();
        return new Vector3(p.x / scale, p.y / scale, p.z);
    }
    public static float CameraWidth(Camera camera) { return camera.pixelWidth / Scale(); }
    public static float CameraHeight(Camera camera) { return camera.pixelHeight / Scale(); }
    public static int PanelWidth(UIPanel panel) { return IsScreenPanel(panel) ? Width() : Screen.width; }
    public static int PanelHeight(UIPanel panel) { return IsScreenPanel(panel) ? Height() : Screen.height; }
    public static float PanelCameraWidth(Camera camera,UIPanel panel) { return IsScreenPanel(panel) ? CameraWidth(camera) : camera.pixelWidth; }
    public static float PanelCameraHeight(Camera camera,UIPanel panel) { return IsScreenPanel(panel) ? CameraHeight(camera) : camera.pixelHeight; }
}
