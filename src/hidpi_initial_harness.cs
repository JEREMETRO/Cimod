using System;
using System.Collections;
using UnityEngine;

namespace UnityEngine
{
    public class Object
    {
        public static bool operator ==(Object a,Object b){return System.Object.ReferenceEquals(a,b);}
        public static bool operator !=(Object a,Object b){return !System.Object.ReferenceEquals(a,b);}
        public override bool Equals(object value){return System.Object.ReferenceEquals(this,value);}
        public override int GetHashCode(){return base.GetHashCode();}
    }
    public class Texture:Object{}
    public class Shader:Object{public string name{get;set;} public Shader(){name="Unlit/Transparent Colored";}}
    public class Material:Object{public Texture mainTexture{get;set;} public Shader shader{get;set;} public Material(){shader=new Shader();}}
    public class Transform:Object{}
    public class GameObject:Object{public bool active{get;set;} public GameObject(){active=true;}}
    public class Component:Object{public GameObject gameObject{get;set;} public Component(){gameObject=new GameObject();}}
    public class Behaviour:Component{public bool enabled{get;set;} public Behaviour(){enabled=true;}}
}

public class UIFont
{
    public Material material;public object bmFont=new object();public int size=16;public int kind=1;
}
public class UIPanel:UnityEngine.Object
{
    public static UIPanel current;
    public int adds,removes;public Material firstMaterial;public Texture firstTexture;
    public static UIPanel Find(Transform transform){return current;}
    public void AddWidget(UIWidget widget)
    {
        adds++;if(adds==1){firstMaterial=widget.material;firstTexture=widget.Texture;}
    }
    public void RemoveWidget(UIWidget widget){removes++;}
}
public class UIWidget:Behaviour
{
    private Material mMat;private Texture mTex;private UIPanel mPanel;private bool mChanged;
    public Material material{get{return mMat;}set{throw new Exception("native setter was not installed");}}
    public Texture Texture{get{return mTex;}}
    public bool Changed{get{return mChanged;}}
    public Transform cachedTransform{get{return new Transform();}}
    private void CheckLayer(){}
    public void CreatePanel(){throw new Exception("native CreatePanel was not installed");}
    public void Seed(Material material){mMat=material;mTex=material==null?null:material.mainTexture;}
    public void ExistingPanel(UIPanel panel){mPanel=panel;}
}
public class UILabel:UIWidget{public UIFont font;}

public static partial class CIM2HiDpiV1
{
    internal sealed class FontLabelUse
    {
        internal UILabel label;internal int pixels;internal string text;internal bool prepared;internal int layoutVersion;
    }
    internal static bool active=true,HiDpiFontDisabled;
    internal static Material HiDpiFontMaterial;
    internal static Texture HiDpiGlyphTexture;
    internal static Hashtable HiDpiFontLabelIndex=new Hashtable();
    internal static int registrations;
    internal static bool HiDpiActive(){return active;}
    internal static bool FontSupported(UIFont source){return source.kind==1;}
    internal static FontLabelUse FontRegisterLabel(UILabel label,int pixels,string text)
    {
        registrations++;FontLabelUse use=new FontLabelUse();use.label=label;use.pixels=pixels;use.text=text;
        HiDpiFontLabelIndex[label]=use;return use;
    }
    internal static void FontFail(Exception error){throw new Exception("unexpected selector failure",error);}
}

internal static class InitialHarness
{
    private static int checks;
    private static void Check(string name,bool value){checks++;if(!value)throw new Exception(name);}
    private static UILabel Label(Material material)
    {
        UILabel label=new UILabel();label.font=new UIFont();label.font.material=material;label.Seed(material);return label;
    }
    public static int Main(string[] args)
    {
        bool patched=args.Length>0;
        Material original=new Material();original.mainTexture=new Texture();
        Material shared=new Material();shared.mainTexture=new Texture();
        CIM2HiDpiV1.HiDpiFontMaterial=shared;CIM2HiDpiV1.HiDpiGlyphTexture=shared.mainTexture;
        UIPanel panel=new UIPanel();UIPanel.current=panel;UILabel label=Label(original);
        label.CreatePanel();
        Check("first AddWidget uses the selected provider",panel.firstMaterial==(patched?shared:original));
        Check("first AddWidget uses the matching texture",panel.firstTexture==(patched?shared.mainTexture:original.mainTexture));
        Check("native changed flag survives",label.Changed);
        if(patched)
        {
            CIM2HiDpiV1.FontLabelUse use=(CIM2HiDpiV1.FontLabelUse)CIM2HiDpiV1.HiDpiFontLabelIndex[label];
            Check("prebind registers restoration without layout",use!=null && use.pixels==0 && use.text==null && !use.prepared && use.layoutVersion==0);
            Check("already tracked label is not registered again",CIM2HiDpiV1.FontInitialMaterial(label,original)==shared && CIM2HiDpiV1.registrations==1);
        }
        label.material=shared;
        Check("native setter membership count",panel.adds==(patched?1:2) && panel.removes==(patched?0:1));
        if(patched)
        {
            UILabel fallback=Label(original);
            Check("nonlabel fallback",CIM2HiDpiV1.FontInitialMaterial(new UIWidget(),original)==null);
            CIM2HiDpiV1.active=false;Check("disabled preference fallback",CIM2HiDpiV1.FontInitialMaterial(fallback,original)==null);CIM2HiDpiV1.active=true;
            CIM2HiDpiV1.HiDpiFontDisabled=true;Check("failed font fallback",CIM2HiDpiV1.FontInitialMaterial(fallback,original)==null);CIM2HiDpiV1.HiDpiFontDisabled=false;
            CIM2HiDpiV1.HiDpiGlyphTexture=null;Check("cold provider fallback",CIM2HiDpiV1.FontInitialMaterial(fallback,original)==null);CIM2HiDpiV1.HiDpiGlyphTexture=shared.mainTexture;
            CIM2HiDpiV1.HiDpiFontMaterial=null;Check("missing material fallback",CIM2HiDpiV1.FontInitialMaterial(fallback,original)==null);CIM2HiDpiV1.HiDpiFontMaterial=shared;
            Check("custom material fallback",CIM2HiDpiV1.FontInitialMaterial(fallback,new Material())==null);
            fallback.font.kind=1;original.shader.name="Custom/HudShader";
            Check("cached menu classification cannot bind a current HUD shader",CIM2HiDpiV1.FontInitialMaterial(fallback,original)==null);
            original.shader.name="Custom/Unsupported";
            Check("cached menu classification cannot bind a current unsupported shader",CIM2HiDpiV1.FontInitialMaterial(fallback,original)==null);
            original.shader=null;Check("missing current shader fallback",CIM2HiDpiV1.FontInitialMaterial(fallback,original)==null);
            original.shader=new Shader();
            fallback.font.kind=1;fallback.font.bmFont=null;Check("missing bitmap fallback",CIM2HiDpiV1.FontInitialMaterial(fallback,original)==null);
            fallback.font.bmFont=new object();fallback.font.size=0;Check("invalid size fallback",CIM2HiDpiV1.FontInitialMaterial(fallback,original)==null);
            fallback.font=null;Check("missing font fallback",CIM2HiDpiV1.FontInitialMaterial(fallback,original)==null);
            fallback=Label(original);fallback.enabled=false;int prior=panel.adds;fallback.CreatePanel();Check("native disabled gate",panel.adds==prior && !CIM2HiDpiV1.HiDpiFontLabelIndex.ContainsKey(fallback));
            fallback.enabled=true;fallback.gameObject.active=false;fallback.CreatePanel();Check("native inactive gate",panel.adds==prior && !CIM2HiDpiV1.HiDpiFontLabelIndex.ContainsKey(fallback));
            fallback.gameObject.active=true;fallback.ExistingPanel(panel);fallback.CreatePanel();Check("native existing membership gate",panel.adds==prior && !CIM2HiDpiV1.HiDpiFontLabelIndex.ContainsKey(fallback));
            fallback=Label(null);fallback.CreatePanel();Check("native null material gate",panel.adds==prior && !CIM2HiDpiV1.HiDpiFontLabelIndex.ContainsKey(fallback));
        }
        Console.WriteLine("PASS native CreatePanel "+(patched?"prebind":"baseline")+" checks="+checks);return 0;
    }
}
