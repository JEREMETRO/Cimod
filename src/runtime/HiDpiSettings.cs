using System;
using System.Collections;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    private sealed class HiDpiSettingsControls
    {
        internal Checkbox check;
        internal DropdownBox scale;
        internal UILabel title;
        internal Button arrow;
        internal BoxCollider scaleHit,arrowHit;
        internal Color titleColor,valueColor,arrowColor;
        internal bool available=true;
    }

    private static readonly Hashtable HiDpiDialogs=new Hashtable();

    public static FloatingWindow SettingsWindow(FloatingWindow source,FloatingWindow window)
    {
        SettingsDialog dialog=window as SettingsDialog;
        if(dialog!=null)SettingsAttach(dialog);
        return window;
    }

    private static void HiDpiRegisterControls(GameObject root)
    {
        // Native UIWidget.Start normally registers a cloned widget next frame.
        // Register these controls after parenting, before the first panel fill.
        foreach(UIWidget widget in root.GetComponentsInChildren(typeof(UIWidget)))
        {
            if(!widget.enabled || !widget.gameObject.activeInHierarchy)continue;
            UILabel label=widget as UILabel;
            if(label!=null)FontBindLabel(label);
            UIPanel panel=widget.panel;
            widget.MarkAsChanged();
        }
    }

    private static GameObject HiDpiCloneControl(Transform source, float y)
    {
        GameObject clone=(GameObject)UnityEngine.Object.Instantiate(source.gameObject);
        Transform transform=clone.transform;
        transform.parent=source.parent;
        transform.localRotation=source.localRotation;
        transform.localScale=source.localScale;
        Vector3 position=source.localPosition;
        transform.localPosition=new Vector3(position.x,y,position.z);
        return clone;
    }

    private static void HiDpiSetStaticText(UILabel label,string text)
    {
        UILocalize translation=label.GetComponent(typeof(UILocalize)) as UILocalize;
        if(translation!=null)
        {
            translation.enabled=false;
            UnityEngine.Object.Destroy(translation);
        }
        label.text=text;
    }

    public static void SettingsAttach(SettingsDialog dialog)
    {
        if(HiDpiDialogs.ContainsKey(dialog))return;
        GameObject checkbox=null,dropdown=null,caption=null;
        try
        {
            DropdownBox resolution=dialog.m_resolutionDropdown;
            Transform page=resolution.transform.parent;
            Transform fullScreen=page.Find("Fullscreen Checkbox");
            Transform resolutionLabel=page.Find("Resolution Label");
            float row=fullScreen.localPosition.y;
            checkbox=HiDpiCloneControl(fullScreen,row-26);
            checkbox.name="CIM2 HiDPI Checkbox";
            dropdown=HiDpiCloneControl(resolution.transform,row-74);
            dropdown.name="CIM2 HiDPI Scale Input";
            caption=HiDpiCloneControl(resolutionLabel,row-52);
            caption.name="CIM2 HiDPI Scale Label";
            Checkbox check=checkbox.GetComponentInChildren(typeof(Checkbox)) as Checkbox;
            if(check==null)
                check=checkbox.transform.Find("Active Box").GetComponent(typeof(Checkbox)) as Checkbox;
            UILabel checkLabel=checkbox.transform.Find("Label").GetComponent(typeof(UILabel)) as UILabel;
            DropdownBox scale=dropdown.GetComponent(typeof(DropdownBox)) as DropdownBox;
            Button arrow=dropdown.transform.Find("Down Button").GetComponent(typeof(Button)) as Button;
            UILabel title=caption.GetComponent(typeof(UILabel)) as UILabel;
            int preference=HiDpiCurrentPreference();
            check.functionName=String.Empty;
            check.eventReceiver=null;
            check.startsChecked=preference>0;
            check.ForceChecked(preference>0);
            scale.m_target=null;
            scale.m_listObject=null;
            scale.m_options=new string[]{"自动","100%","125%","150%","175%","200%"};
            scale.SetValue(Math.Abs(preference)-1);
            HiDpiSetStaticText(checkLabel,"高分屏适配");
            HiDpiSetStaticText(title,"界面缩放");
            HiDpiSettingsControls controls=new HiDpiSettingsControls();
            controls.check=check;controls.scale=scale;controls.title=title;controls.arrow=arrow;
            controls.scaleHit=dropdown.GetComponent(typeof(BoxCollider)) as BoxCollider;
            controls.arrowHit=arrow.GetComponent(typeof(BoxCollider)) as BoxCollider;
            controls.titleColor=title.color;controls.valueColor=scale.m_label.color;
            controls.arrowColor=arrow.spriteObject.color;
            HiDpiDialogs.Add(dialog,controls);
            SettingsUpdate(dialog);
            HiDpiRegisterControls(checkbox);
            HiDpiRegisterControls(dropdown);
            HiDpiRegisterControls(caption);
        }
        catch(Exception error)
        {
            HiDpiDialogs.Remove(dialog);
            if(checkbox!=null)UnityEngine.Object.Destroy(checkbox);
            if(dropdown!=null)UnityEngine.Object.Destroy(dropdown);
            if(caption!=null)UnityEngine.Object.Destroy(caption);
            Debug.LogWarning("CIM2 HiDPI settings: "+error);
        }
    }

    private static Color HiDpiControlColor(Color color,bool enabled)
    {
        if(!enabled)color.a*=0.4f;
        return color;
    }

    public static void SettingsUpdate(SettingsDialog dialog)
    {
        HiDpiSettingsControls controls=HiDpiDialogs[dialog] as HiDpiSettingsControls;
        if(controls==null || controls.available==controls.check.isChecked)return;
        bool enabled=controls.check.isChecked;
        controls.available=enabled;
        controls.arrow.Enabled=enabled;
        if(controls.scaleHit!=null)controls.scaleHit.enabled=enabled;
        if(controls.arrowHit!=null)controls.arrowHit.enabled=enabled;
        controls.title.color=HiDpiControlColor(controls.titleColor,enabled);
        controls.scale.m_label.color=HiDpiControlColor(controls.valueColor,enabled);
        controls.arrow.spriteObject.color=HiDpiControlColor(controls.arrowColor,enabled);
        if(!enabled && controls.scale.m_listObject!=null)
        {
            UnityEngine.Object.Destroy(controls.scale.m_listObject.gameObject);
            controls.scale.m_listObject=null;
        }
    }

    public static void SettingsCommit(SettingsDialog dialog)
    {
        HiDpiSettingsControls controls=HiDpiDialogs[dialog] as HiDpiSettingsControls;
        if(controls==null)return;
        int preference=controls.scale.m_selected+1;
        try { HiDpiSavePreference(controls.check.isChecked ? preference : -preference); }
        catch(Exception error) { Debug.LogWarning("CIM2 HiDPI settings save: "+error); }
    }

    public static void SettingsDetach(SettingsDialog dialog)
    {
        HiDpiDialogs.Remove(dialog);
    }
}
