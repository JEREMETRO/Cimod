using System;
using System.Collections;
using UnityEngine;

// Model the two native Update bodies and their private visibility. No Unity
// process or installed game assets are needed to exercise the real helper.
namespace UnityEngine
{
    public class Object { public static void DontDestroyOnLoad(Object owner){} }
    public enum HideFlags {HideAndDontSave}
    public class GameObject:Object
    {
        public bool activeInHierarchy=true;public HideFlags hideFlags;public int layer;
        public Transform transform;public ArrayList components=new ArrayList();
        public GameObject(){transform=new Transform();transform.gameObject=this;}
        public GameObject(string name):this(){}
        public Object AddComponent(Type type)
        {
            Object value=(Object)Activator.CreateInstance(type,true);Behaviour component=value as Behaviour;
            if(component!=null)component.gameObject=this;
            components.Add(value);return value;
        }
        public Object GetComponent(Type type)
        {foreach(Object value in components)if(type.IsInstanceOfType(value))return value;return null;}
    }
    public class Transform:Object
    {
        public Transform parent;public GameObject gameObject;
        public Object GetComponent(Type type){return gameObject.GetComponent(type);}
    }
    public class Behaviour : Object
    {
        public bool enabled=true;
        public GameObject gameObject=new GameObject();
        public Behaviour(){gameObject.components.Add(this);}
        public Transform transform {get{return gameObject.transform;}}
        public Object GetComponent(Type type){return gameObject.GetComponent(type);}
    }
    public class Camera:Behaviour {}
    public class MonoBehaviour:Behaviour {}
    public static class Screen
    {
        public static int width=3840,height=2160;
        public static bool fullScreen;
    }
    public static class Resources
    {
        public static ArrayList objects=new ArrayList();
        public static int scans;
        public static Object[] FindObjectsOfTypeAll(Type type)
        {
            scans++;
            ArrayList found=new ArrayList();
            foreach(Object item in objects)if(type.IsInstanceOfType(item))found.Add(item);
            return (Object[])found.ToArray(typeof(Object));
        }
    }
    public static class Debug
    {
        public static int warnings;
        public static void LogWarning(object message){warnings++;}
    }
}

public class UIRoot : Behaviour
{
    public string traceName="root";
    public bool automatic=true,reenter,fail;
    public int manualHeight=720,updates;
    public float scale=2f/720;
    private void Update()
    {
        updates++;
        ViewportHarness.calls.Add(traceName);
        if(reenter)CIM2HiDpiV1.FontRefreshViewport();
        if(fail)throw new InvalidOperationException("root update failed");
        manualHeight=Math.Max(2,automatic?CIM2HiDpiV1.Height():manualHeight);
        scale=2f/manualHeight;
    }
}

public class UIOrthoCamera : Behaviour
{
    public UIRoot root;
    public int updates;
    public float orthographicSize=1;
    private void Update()
    {
        updates++;
        ViewportHarness.calls.Add("camera");
        orthographicSize=CIM2HiDpiV1.Height()*.5f*root.scale;
    }
    public float LabelPixels(float localHeight)
    {
        return Screen.height*localHeight*root.scale/(2*orthographicSize);
    }
}

public class UILabel : Behaviour
{
    public int changes;
    public void MarkAsChanged(){changes++;}
}

public class UIPanel : Behaviour
{
    private float mMatrixTime=123;
    private bool mRebuildAll;
    public float MatrixTime { get { return mMatrixTime; } }
    public bool RebuildAll { get { return mRebuildAll; } }
    public void Clean(){mMatrixTime=123;mRebuildAll=false;}
}

public static partial class CIM2HiDpiV1
{
    internal static void WindowInvalidate(){}

    internal sealed class FontLabelUse
    {
        internal UILabel label;
        internal bool prepared=true;
        internal int layoutVersion=7;
    }
    internal sealed class FontPanel
    {
        internal UIPanel panel;
        internal bool prepared=true,screen;
    }
    internal static FontLabelUse[] HiDpiFontLabels=new FontLabelUse[3];
    internal static int HiDpiFontLabelCount;
    internal static ArrayList HiDpiPanels=new ArrayList();
    internal static bool HiDpiLayoutRefreshPending,HiDpiFontDirty,HiDpiOrderDirty;
    internal static int HiDpiHudScaleFrame=90;
    internal static bool HiDpiSampled;
    internal static bool HiDpiFontWarmPending;
    internal static void FontInvalidateCameraCache(){}
    internal static Camera localCamera;
    internal static Camera FontCameraForLayer(int layer){return localCamera;}
    internal static int preference=5;
    internal static float menuScale=1.75f,hudScale=1.75f;
    internal static int HiDpiCurrentPreference(){return preference;}
    public static float Scale(){return menuScale;}
    internal static float HudScale(){return hudScale;}
    public static int Height(){return Math.Max(2,(int)Math.Round(Screen.height/(double)Scale()));}
}

public class ViewportHarness
{
    internal static ArrayList calls=new ArrayList();
    static int checks,failures;
    static void Check(string name,bool value)
    {
        checks++;
        if(!value){failures++;System.Console.WriteLine("FAIL "+name);}
    }
    static bool Near(float a,float b){return Math.Abs(a-b)<.03f;}
    static void Refresh(){calls.Clear();CIM2HiDpiV1.FontRefreshViewport();}
    static void ForceRefresh()
    {
        calls.Clear();
        CIM2HiDpiV1.FontRefreshViewport(true);
    }
    static bool RootsBeforeCameras()
    {
        bool camera=false;
        foreach(string call in calls)
        {
            if(call=="camera")camera=true;
            else if(camera)return false;
        }
        return camera;
    }
    static CIM2HiDpiV1.FontPanel Panel(bool screen,bool enabled,bool active)
    {
        CIM2HiDpiV1.FontPanel state=new CIM2HiDpiV1.FontPanel();
        state.screen=screen;state.panel=new UIPanel();
        state.panel.enabled=enabled;state.panel.gameObject.activeInHierarchy=active;
        CIM2HiDpiV1.HiDpiPanels.Add(state);return state;
    }
    static void Arm(CIM2HiDpiV1.FontLabelUse use)
    {
        use.prepared=true;use.layoutVersion=7;use.label.changes=0;
        CIM2HiDpiV1.HiDpiFontDirty=false;CIM2HiDpiV1.HiDpiLayoutRefreshPending=false;
        CIM2HiDpiV1.HiDpiOrderDirty=false;CIM2HiDpiV1.HiDpiHudScaleFrame=90;
    }
    public static int Main()
    {
        UIRoot root=new UIRoot();UIOrthoCamera camera=new UIOrthoCamera();camera.root=root;
        UIRoot fixedRoot=new UIRoot();fixedRoot.automatic=false;fixedRoot.manualHeight=600;
        UIOrthoCamera fixedCamera=new UIOrthoCamera();fixedCamera.root=fixedRoot;
        UIRoot inactive=new UIRoot(),disabled=new UIRoot();
        inactive.gameObject.activeInHierarchy=false;disabled.enabled=false;
        UIOrthoCamera inactiveCamera=new UIOrthoCamera(),disabledCamera=new UIOrthoCamera();
        inactiveCamera.root=root;inactiveCamera.gameObject.activeInHierarchy=false;
        disabledCamera.root=root;disabledCamera.enabled=false;
        Resources.objects.Add(root);Resources.objects.Add(camera);
        Resources.objects.Add(fixedRoot);Resources.objects.Add(fixedCamera);
        Resources.objects.Add(inactive);Resources.objects.Add(disabled);
        Resources.objects.Add(inactiveCamera);Resources.objects.Add(disabledCamera);

        // The first window has not registered a screen panel yet.
        Refresh();
        Check("first enable synchronizes automatic root to 1234 logical pixels",root.manualHeight==1234);
        Check("first label samples 175 percent projection",Near(camera.LabelPixels(16),28));
        Check("roots update before cameras",RootsBeforeCameras());
        Check("manual roots retain native height while their camera follows viewport",fixedRoot.manualHeight==600&&Near(fixedCamera.orthographicSize,2.056667f)&&Near(fixedCamera.LabelPixels(16),28));
        Check("disabled and inactive projection owners are untouched",inactive.updates==0&&disabled.updates==0&&inactiveCamera.updates==0&&disabledCamera.updates==0);

        CIM2HiDpiV1.FontLabelUse label=new CIM2HiDpiV1.FontLabelUse();label.label=new UILabel();
        CIM2HiDpiV1.FontLabelUse hidden=new CIM2HiDpiV1.FontLabelUse();hidden.label=new UILabel();hidden.label.gameObject.activeInHierarchy=false;
        CIM2HiDpiV1.FontLabelUse disabledLabel=new CIM2HiDpiV1.FontLabelUse();disabledLabel.label=new UILabel();disabledLabel.label.enabled=false;
        CIM2HiDpiV1.HiDpiFontLabels[0]=label;CIM2HiDpiV1.HiDpiFontLabels[1]=hidden;CIM2HiDpiV1.HiDpiFontLabels[2]=disabledLabel;CIM2HiDpiV1.HiDpiFontLabelCount=3;
        CIM2HiDpiV1.FontPanel screen=Panel(true,true,true),hud=Panel(false,true,true);
        CIM2HiDpiV1.FontPanel hiddenPanel=Panel(true,true,false),disabledPanel=Panel(true,false,true);
        Arm(label);Screen.width=2560;Screen.height=1440;Refresh();
        Check("fixed 175 percent resolution change uses 823 logical pixels",root.manualHeight==823);
        Check("resolution change samples 175 percent without Apply",Near(camera.LabelPixels(16),28));
        Check("old label preparation and layout are invalidated",!label.prepared&&label.layoutVersion==0&&label.label.changes==1);
        Check("hidden label wrapping is dirty before reactivation",!hidden.prepared&&hidden.layoutVersion==0&&hidden.label.changes==1);
        Check("disabled label wrapping is dirty before reactivation",!disabledLabel.prepared&&disabledLabel.layoutVersion==0&&disabledLabel.label.changes==1);
        Check("screen panel matrices and geometry are invalidated",screen.panel.MatrixTime==0&&screen.panel.RebuildAll&&!screen.prepared);
        Check("HUD and inactive screen panels retain matrix caches",hud.panel.MatrixTime==123&&!hud.panel.RebuildAll&&hiddenPanel.panel.MatrixTime==123&&!hiddenPanel.panel.RebuildAll&&disabledPanel.panel.MatrixTime==123&&!disabledPanel.panel.RebuildAll);
        Check("viewport invalidates glyph layout HUD scale and ordering",CIM2HiDpiV1.HiDpiFontDirty&&CIM2HiDpiV1.HiDpiLayoutRefreshPending&&CIM2HiDpiV1.HiDpiHudScaleFrame==-1&&CIM2HiDpiV1.HiDpiOrderDirty);

        int scans=Resources.scans,updates=root.updates;Arm(label);screen.panel.Clean();screen.prepared=true;
        for(int i=0;i<100;i++)Refresh();
        Check("stable frames do not repeat resource scans",Resources.scans==scans);
        Check("stable frames do not refresh transforms or invalidate text",root.updates==updates&&label.prepared&&label.layoutVersion==7&&label.label.changes==0&&screen.prepared&&screen.panel.MatrixTime==123);

        UIRoot newRoot=new UIRoot();UIOrthoCamera newCamera=new UIOrthoCamera();newCamera.root=newRoot;
        Resources.objects.Add(newRoot);Resources.objects.Add(newCamera);Refresh();
        Check("new window alone does not trigger repeated global scans",Resources.scans==scans&&newRoot.updates==0&&newCamera.updates==0);
        ForceRefresh();
        Check("first new panel can synchronize projection in the same viewport",newRoot.manualHeight==823&&Near(newCamera.LabelPixels(16),28));
        Check("forced first-panel synchronization preserves root-camera order",RootsBeforeCameras());
        scans=Resources.scans;updates=newRoot.updates;
        for(int i=0;i<100;i++)Refresh();
        Check("stable frames after forced refresh do not scan again",Resources.scans==scans&&newRoot.updates==updates);

        Arm(label);
        CIM2HiDpiV1.preference=4;CIM2HiDpiV1.menuScale=1.5f;CIM2HiDpiV1.hudScale=1.5f;Refresh();
        Check("preference 150 percent updates projection immediately",root.manualHeight==960&&Near(camera.LabelPixels(16),24));
        Check("preference change invalidates existing labels",!label.prepared&&label.label.changes==1);

        Arm(label);updates=root.updates;Screen.fullScreen=true;Refresh();
        Check("same-size full-screen change refreshes projection",root.updates==updates+1&&!label.prepared);
        Arm(label);updates=root.updates;Screen.width=2559;Refresh();
        Check("width-only change refreshes projection",root.updates==updates+1&&!label.prepared);
        Arm(label);updates=root.updates;CIM2HiDpiV1.preference=3;Refresh();
        Check("preference identity change refreshes even at same scale",root.updates==updates+1&&!label.prepared);

        Arm(label);CIM2HiDpiV1.hudScale=2;Refresh();
        Check("automatic HUD-only scale changes invalidate labels and HUD cache",!label.prepared&&CIM2HiDpiV1.HiDpiHudScaleFrame==-1);
        Arm(label);CIM2HiDpiV1.menuScale=1.25f;Refresh();
        Check("automatic menu scale changes refresh logical projection",root.manualHeight==1152&&Near(camera.LabelPixels(16),20)&&!label.prepared);

        root.reenter=true;Arm(label);CIM2HiDpiV1.preference=-1;CIM2HiDpiV1.menuScale=1;CIM2HiDpiV1.hudScale=1;
        updates=root.updates;Refresh();
        Check("turning HiDPI off restores native 100 percent projection",root.manualHeight==1440&&Near(camera.LabelPixels(16),16));
        Check("recursive native update does not duplicate synchronization",root.updates==updates+1);
        Check("turning HiDPI off invalidates cached text",!label.prepared&&label.label.changes==1);

        root.reenter=false;root.fail=true;Arm(label);Screen.height=1400;
        int fixedUpdates=fixedRoot.updates,cameraUpdates=camera.updates;Refresh();
        Check("native synchronization errors are reported",Debug.warnings>0);
        Check("failed owner does not prevent label invalidation",!label.prepared&&label.label.changes==1);
        Check("failed root does not prevent other owners synchronizing",fixedRoot.updates==fixedUpdates+1&&camera.updates==cameraUpdates+1);
        root.fail=false;updates=root.updates;Refresh();
        Check("failed projection retries at identical viewport",root.updates==updates+1);
        Screen.height=1440;Refresh();
        Check("synchronization guard is released after an error",root.manualHeight==1440&&Near(camera.LabelPixels(16),16));
        int generation=CIM2HiDpiV1.HiDpiViewportGeneration;ForceRefresh();
        Check("same-viewport force does not invalidate other panel generations",generation==CIM2HiDpiV1.HiDpiViewportGeneration);
        Arm(label);ForceRefresh();
        Check("new same-viewport panel retains existing label caches",label.prepared&&label.label.changes==0);
        updates=root.updates;CIM2HiDpiV1.FontDisplayRestored();Refresh();
        Check("same-size display restore refreshes native projection",root.updates==updates+1&&!label.prepared);
        Resources.objects.Clear();UIRoot rootOnly=new UIRoot();
        UIOrthoCamera disabledChild=new UIOrthoCamera();disabledChild.root=rootOnly;disabledChild.enabled=false;
        Resources.objects.Add(rootOnly);Resources.objects.Add(disabledChild);
        CIM2HiDpiV1.preference=5;CIM2HiDpiV1.menuScale=1.75f;CIM2HiDpiV1.hudScale=1.75f;Refresh();
        Check("native root-only setup retains its disabled child camera",rootOnly.manualHeight==823&&disabledChild.updates==0&&Near(disabledChild.LabelPixels(16),28));
        Resources.objects.Clear();UIOrthoCamera cameraOnly=new UIOrthoCamera();cameraOnly.root=new UIRoot();cameraOnly.root.scale=1;
        Resources.objects.Add(cameraOnly);ForceRefresh();
        Check("native orthographic-camera-only setup scales without a root",cameraOnly.updates==1&&Near(cameraOnly.LabelPixels(16),28));
        // Newly introduced owners use the panel path while global viewport
        // inputs remain unchanged. A resource scan here would touch unrelated UI.
        UIRoot outer=new UIRoot{traceName="outer"},inner=new UIRoot{traceName="inner"};
        inner.transform.parent=outer.transform;
        UIPanel localPanel=new UIPanel();localPanel.transform.parent=inner.transform;
        Camera localRenderCamera=new Camera();UIOrthoCamera localCamera=new UIOrthoCamera{root=inner};
        localCamera.gameObject=localRenderCamera.gameObject;localRenderCamera.gameObject.components.Add(localCamera);
        CIM2HiDpiV1.localCamera=localRenderCamera;
        Resources.objects.Add(outer);Resources.objects.Add(inner);Resources.objects.Add(localCamera);
        scans=Resources.scans;int unrelatedUpdates=cameraOnly.updates;calls.Clear();
        CIM2HiDpiV1.FontRefreshPanelViewport(localPanel);
        Check("new panel updates ancestor roots from outermost to innermost before its camera",calls.Count==3&&(string)calls[0]=="outer"&&(string)calls[1]=="inner"&&(string)calls[2]=="camera");
        Check("local panel synchronizes its projection in the current frame",outer.manualHeight==823&&inner.manualHeight==823&&localCamera.updates==1&&Near(localCamera.LabelPixels(16),28));
        Check("local panel update neither scans resources nor touches unrelated owners",Resources.scans==scans&&cameraOnly.updates==unrelatedUpdates);
        inner.fail=true;int warnings=Debug.warnings;
        CIM2HiDpiV1.FontRefreshPanelViewport(localPanel);
        Check("local owner failure is reported without escaping",Debug.warnings==warnings+1);
        inner.fail=false;updates=inner.updates;scans=Resources.scans;Refresh();
        Check("failed local projection retries at the next unchanged viewport check",inner.updates==updates+1&&Resources.scans==scans+2);
        inner.enabled=false;localCamera.enabled=false;updates=inner.updates;cameraUpdates=localCamera.updates;scans=Resources.scans;
        CIM2HiDpiV1.FontRefreshPanelViewport(localPanel);
        Check("local refresh retains inactive owner lifecycle",inner.updates==updates&&localCamera.updates==cameraUpdates&&Resources.scans==scans);
        System.Console.WriteLine("Viewport checks="+checks+" failures="+failures);
        return failures==0?0:1;
    }
}
