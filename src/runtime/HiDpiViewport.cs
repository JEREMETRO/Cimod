using System;
using System.Reflection;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    private const BindingFlags HiDpiViewportFlags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    private static readonly MethodInfo HiDpiViewportRootUpdate=typeof(UIRoot).GetMethod("Update",HiDpiViewportFlags);
    private static readonly MethodInfo HiDpiViewportCameraUpdate=typeof(UIOrthoCamera).GetMethod("Update",HiDpiViewportFlags);
    private static readonly FieldInfo HiDpiViewportMatrixTime=typeof(UIPanel).GetField("mMatrixTime",HiDpiViewportFlags);
    private static readonly FieldInfo HiDpiViewportRebuildAll=typeof(UIPanel).GetField("mRebuildAll",HiDpiViewportFlags);
    private static bool HiDpiViewportKnown,HiDpiViewportRefreshing,HiDpiViewportFullscreen;
    private static int HiDpiViewportWidth,HiDpiViewportHeight,HiDpiViewportPreference;
    private static float HiDpiViewportMenuScale,HiDpiViewportHudScale;
    internal static int HiDpiViewportGeneration;
    internal static void FontDisplayRestored()
    {
        WindowInvalidate();
        HiDpiViewportKnown=false;HiDpiSampled=false;
        FontInvalidateCameraCache();
    }

    private static void FontViewportWarning(Exception error)
    {
        TargetInvocationException invocation=error as TargetInvocationException;
        if(invocation!=null && invocation.InnerException!=null)error=invocation.InnerException;
        Debug.LogWarning("CIM2 HiDPI viewport refresh: "+error.GetType().Name+": "+error.Message);
    }

    private static bool FontViewportUpdate(Type type,MethodInfo update)
    {
        if(update==null)
        {
            FontViewportWarning(new MissingMethodException(type.FullName,"Update"));
            return false;
        }
        bool success=true;
        UnityEngine.Object[] owners=Resources.FindObjectsOfTypeAll(type);
        for(int i=0;i<owners.Length;i++)
        {
            Behaviour owner=owners[i] as Behaviour;
            if(owner==null || !owner.enabled || !owner.gameObject.activeInHierarchy)continue;
            try{update.Invoke(owner,null);}
            catch(Exception error){success=false;FontViewportWarning(error);}
        }
        return success;
    }

    // UICamera.Update may run before the native roots/cameras. Reuse their
    // patched Update bodies before measuring text, including the first panel.
    // Only an observed viewport/scale change scans scene projection owners.
    internal static void FontRefreshViewport()
    {
        FontRefreshViewport(false);
    }

    private static bool FontViewportUpdateOwner(Behaviour owner,Type type,MethodInfo update)
    {
        if(owner==null || !owner.enabled || !owner.gameObject.activeInHierarchy)return true;
        if(update==null)
        {
            FontViewportWarning(new MissingMethodException(type.FullName,"Update"));
            return false;
        }
        try{update.Invoke(owner,null);return true;}
        catch(Exception error){FontViewportWarning(error);return false;}
    }

    // A new panel needs only its own projection owners when the viewport is
    // stable. Roots still precede cameras and use their patched native Update.
    internal static void FontRefreshPanelViewport(UIPanel panel)
    {
        FontRefreshViewport();
        if(panel==null || HiDpiViewportRefreshing)return;
        HiDpiViewportRefreshing=true;
        bool success=true;
        try
        {
            System.Collections.ArrayList roots=new System.Collections.ArrayList();
            for(Transform transform=panel.transform;transform!=null;transform=transform.parent)
            {
                UIRoot root=transform.GetComponent(typeof(UIRoot)) as UIRoot;
                if(root!=null)roots.Add(root);
            }
            for(int i=roots.Count-1;i>=0;i--)
                if(!FontViewportUpdateOwner((UIRoot)roots[i],typeof(UIRoot),HiDpiViewportRootUpdate))success=false;
            Camera camera=FontCameraForLayer(panel.gameObject.layer);
            UIOrthoCamera ortho=camera==null ? null : camera.GetComponent(typeof(UIOrthoCamera)) as UIOrthoCamera;
            if(!FontViewportUpdateOwner(ortho,typeof(UIOrthoCamera),HiDpiViewportCameraUpdate))success=false;
        }
        catch(Exception error){success=false;FontViewportWarning(error);}
        finally
        {
            if(!success)HiDpiViewportKnown=false;
            HiDpiViewportRefreshing=false;
        }
    }

    // A screen panel created after UICamera.Update may introduce fresh roots
    // or cameras even when the viewport itself has not changed this frame.
    internal static void FontRefreshViewport(bool force)
    {
        if(HiDpiViewportRefreshing)return;
        int width=Screen.width,height=Screen.height,preference=HiDpiCurrentPreference();
        bool fullscreen=Screen.fullScreen;
        float menuScale=Scale(),hudScale=HudScale();
        bool changed=!(HiDpiViewportKnown && width==HiDpiViewportWidth && height==HiDpiViewportHeight &&
            fullscreen==HiDpiViewportFullscreen && preference==HiDpiViewportPreference &&
            menuScale.Equals(HiDpiViewportMenuScale) && hudScale.Equals(HiDpiViewportHudScale));
        if(!force && !changed)return;
        if(changed)HiDpiViewportGeneration++;

        HiDpiViewportKnown=false;HiDpiViewportWidth=width;HiDpiViewportHeight=height;
        HiDpiViewportFullscreen=fullscreen;HiDpiViewportPreference=preference;
        HiDpiViewportMenuScale=menuScale;HiDpiViewportHudScale=hudScale;
        HiDpiViewportRefreshing=true;
        try
        {
            // Cameras consume their parent root scale, so finish every root
            // first. Disabled owners retain their native activation lifecycle.
            if(changed)FontInvalidateCameraCache();
            bool roots=FontViewportUpdate(typeof(UIRoot),HiDpiViewportRootUpdate);
            bool cameras=FontViewportUpdate(typeof(UIOrthoCamera),HiDpiViewportCameraUpdate);
            HiDpiViewportKnown=roots&&cameras;
            if(!changed)return;
            for(int i=0;i<HiDpiFontLabelCount;i++)
            {
                FontLabelUse use=HiDpiFontLabels[i];
                if(use==null)continue;
                use.prepared=false;use.layoutVersion=0;
                UILabel label=use.label;
                // Native UILabel.MarkAsChanged only sets dirty flags. Hidden
                // labels must also discard wrapping before their next enable.
                if(label!=null)label.MarkAsChanged();
            }
            for(int i=0;i<HiDpiPanels.Count;i++)
            {
                FontPanel state=(FontPanel)HiDpiPanels[i];UIPanel panel=state.panel;
                if(!state.screen || panel==null || !panel.enabled || !panel.gameObject.activeInHierarchy)continue;
                if(HiDpiViewportMatrixTime==null || HiDpiViewportRebuildAll==null)
                    throw new MissingFieldException("UIPanel viewport cache fields are absent");
                HiDpiViewportMatrixTime.SetValue(panel,0.0f);
                HiDpiViewportRebuildAll.SetValue(panel,true);
                state.prepared=false;
            }
        }
        catch(Exception error){FontViewportWarning(error);}
        finally
        {
            if(changed)
            {
                HiDpiFontWarmPending=true;
                HiDpiLayoutRefreshPending=true;HiDpiFontDirty=true;
                HiDpiHudScaleFrame=-1;HiDpiOrderDirty=true;
            }
            HiDpiViewportRefreshing=false;
        }
    }
}
