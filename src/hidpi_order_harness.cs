using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Execute the real order helper against the native material-removal contract.
// Destroy is deferred until EndFrame; DestroyImmediate removes draw geometry now.
namespace UnityEngine
{
    public class Object
    {
        static int nextId; readonly int id=++nextId;
        public static int instanceReads,equalsCalls;
        public string name; public HideFlags hideFlags; public bool destroyed, pendingDestroy;
        public static List<string> events=new List<string>();
        static List<Object> pending=new List<Object>();
        public int GetInstanceID(){instanceReads++;return id;}
        public static void Destroy(Object value)
        {
            if(ReferenceEquals(value,null))return;
            events.Add("defer:"+value.name);value.pendingDestroy=true;pending.Add(value);
        }
        public static void DestroyImmediate(Object value)
        {
            if(ReferenceEquals(value,null))return;
            events.Add("immediate:"+value.name);value.destroyed=true;
            GameObject go=value as GameObject;
            if(!ReferenceEquals(go,null))foreach(Object component in go.components)component.destroyed=true;
        }
        public static void EndFrame(){foreach(Object value in pending)value.destroyed=true;pending.Clear();}
        public static void Reset(){pending.Clear();events.Clear();}
        public static bool operator ==(Object a,Object b)
        {
            bool an=ReferenceEquals(a,null)||a.destroyed,bn=ReferenceEquals(b,null)||b.destroyed;
            return an?bn:!bn&&ReferenceEquals(a,b);
        }
        public static bool operator !=(Object a,Object b){return !(a==b);}
        public override bool Equals(object value){equalsCalls++;return ReferenceEquals(this,value);}
        public override int GetHashCode(){return id;}
    }
    public enum HideFlags {HideAndDontSave}
    public struct Vector2
    {
        public float x,y;public Vector2(float a,float b){x=a;y=b;}
        public static Vector2 zero {get{return new Vector2(0,0);}}
        public static Vector2 one {get{return new Vector2(1,1);}}
    }
    public struct Vector3 {public float x,y,z;public Vector3(float a,float b,float c){x=a;y=b;z=c;}}
    public struct Quaternion {}
    public struct Color
    {
        public float r,g,b,a;
        public Color(float red,float green,float blue,float alpha){r=red;g=green;b=blue;a=alpha;}
    }
    public class Texture:Object {}
    public class Shader:Object {public Shader(string value){name=value;}}
    public class Material:Object
    {
        public static int propertyProbes;
        private Shader sourceShader;private Texture sourceTexture;
        public static int shaderReads,textureReads;
        public Shader shader{get{shaderReads++;return sourceShader;}set{sourceShader=value;}}
        public Texture mainTexture{get{textureReads++;return sourceTexture;}set{sourceTexture=value;}}
        public int renderQueue;public bool hasColor=true;
        public Vector2 mainTextureOffset,mainTextureScale;public Color color;
        public Material(Shader value){shader=value;mainTextureScale=Vector2.one;}
        public Material(Material source)
        {
            shader=source.shader;mainTexture=source.mainTexture;renderQueue=source.renderQueue;
            mainTextureOffset=source.mainTextureOffset;mainTextureScale=source.mainTextureScale;color=source.color;
            hasColor=source.hasColor;
        }
        public bool HasProperty(string value){propertyProbes++;return hasColor&&value=="_Color";}
    }
    public class Transform:Object {public Vector3 position;public Quaternion rotation;}
    public class GameObject:Object
    {
        public bool activeInHierarchy=true;public int layer;
        public List<Object> components=new List<Object>();
    }
    public class Renderer:Object {public int sortingOrder;}
    public class Camera:Object
    {
        public bool enabled=true;public int cullingMask=-1;public GameObject gameObject=new GameObject();
        public Transform transform=new Transform();public Vector3 WorldToScreenPoint(Vector3 value){return value;}
    }
    public static class Time {public static int frameCount;}
}
public class UIFont
{
    Material current;public static int materialReads;
    public Material material{get{materialReads++;return current;}set{current=value;}}
}
public class UIWidget:UnityEngine.Object
{
    public static int materialReads;
    Material current;public UIPanel panel;
    public bool enabled=true;public GameObject gameObject=new GameObject();
    public int visibleFlag=1,changes;public Transform cachedTransform=new Transform();
    int currentDepth;public static int depthReads;
    public int depth{get{depthReads++;return currentDepth;}set{currentDepth=value;}}
    public Material material
    {
        get{materialReads++;return current;}
        set
        {
            if(current==value)return;
            if(panel!=null)panel.RemoveWidget(this);
            current=value;
            if(panel!=null)
            {
                panel.AddWidget(this);
                if(visibleFlag==1&&!panel.changed.Contains(current))panel.changed.Add(current);
            }
        }
    }
    public virtual void MarkAsChanged(){changes++;}
}
public class UILabel:UIWidget
{
    UIFont current;
    public UIFont font
    {
        get{return current;}
        set
        {
            if(System.Object.ReferenceEquals(current,value))return;
            CIM2HiDpiV1.FontLabelSourcesChanged(this);
            current=value;material=current==null ? null : current.material;MarkAsChanged();
        }
    }
}
public class UIDrawCall:UnityEngine.Object
{
    public Material material;public GameObject gameObject=new GameObject();public Renderer renderer=new Renderer();
    public UIDrawCall(){gameObject.components.Add(this);gameObject.components.Add(renderer);}
    public UnityEngine.Object GetComponent(Type type){return type==typeof(Renderer)?renderer:null;}
}
public class UIPanel:UnityEngine.Object
{
    public bool enabled=true;public GameObject gameObject=new GameObject();
    public List<UIWidget> widgets=new List<UIWidget>();
    public List<Material> changed=new List<Material>();
    readonly List<UIDrawCall> draws=new List<UIDrawCall>();
    public List<UIDrawCall> drawCalls
    {
        get{if(destroyed)throw new Exception("drawCalls accessed on Unity fake-null panel");return draws;}
    }
    public void AddWidget(UIWidget widget)
    {
        if(!widgets.Contains(widget))widgets.Add(widget);
        CIM2HiDpiV1.FontPanelSourcesChanged(this);
    }
    public void RemoveWidget(UIWidget widget)
    {
        // Original UIPanel.RemoveWidget IL_001f..0052: hidden nodes do not
        // enqueue the outgoing material, even though its draw may still exist.
        if(widget.visibleFlag==1&&!changed.Contains(widget.material))changed.Add(widget.material);
        widgets.Remove(widget);
        CIM2HiDpiV1.FontPanelSourcesChanged(this);
    }
    public void FillChanged()
    {
        foreach(Material material in changed)
        {
            bool visible=false;
            foreach(UIWidget widget in widgets)if(widget.visibleFlag==1&&widget.material==material)visible=true;
            UIDrawCall draw=null;
            foreach(UIDrawCall candidate in draws)if(candidate.material==material){draw=candidate;break;}
            if(visible&&draw==null)draws.Add(new UIDrawCall{material=material});
            else if(!visible&&draw!=null)
            {
                // Original Fill empty-buffer branch removes before destroying.
                draws.Remove(draw);UnityEngine.Object.DestroyImmediate(draw.gameObject);
            }
        }
        changed.Clear();
    }
}
public static class NGUITools
{
    public static Camera camera;public static int searches;
    public static Camera FindCameraForLayer(int layer){searches++;return camera;}
}
public class UICamera:UnityEngine.Object
{
    public static UICamera registered;
    public bool enabled=true;public GameObject gameObject=new GameObject();
    public Camera cachedCamera;
    public static UICamera FindCameraForLayer(int layer)
    {return registered!=null&&registered.cachedCamera!=null&&(registered.cachedCamera.cullingMask&(1<<layer))!=0?registered:null;}
}
public static partial class CIM2HiDpiV1
{
    internal static void FontDrawFlush(){}
    internal static void FontDrawBeginObservationBatch(){}
    internal static void FontDrawEndObservationBatch(){}

    internal static Material HiDpiFontMaterial=null;
    internal static Texture HiDpiGlyphTexture=new Texture();
    internal static bool HiDpiFontDisabled;
    internal static bool HiDpiActive(){return true;}
    internal static bool FontReady(UIFont font){return font!=null&&FontSupportedMaterial(font.material);}
    internal static bool bindMaterials,captureFontFailures;
    internal static int glyphRequests,textureSyncs,fontFailures;
    internal static UILabel rejectedBind,throwOnGlyph,throwOnReady;
    internal static bool throwOnSync;
    internal static List<UILabel> glyphLabels=new List<UILabel>();
    internal static Hashtable preparedGlyphLabels=new Hashtable();
    internal static readonly List<UILabel> readinessChecks=new List<UILabel>();
    internal static bool FontLabelGlyphsReady(UILabel label)
    {
        readinessChecks.Add(label);
        if(label==throwOnReady)throw new InvalidOperationException("controlled glyph readiness failure");
        return preparedGlyphLabels.ContainsKey(label);
    }
    internal static bool FontBindLabel(UILabel label)
    {
        if(label==rejectedBind || !FontReady(label.font))return false;
        if(bindMaterials)label.material=HiDpiFontMaterial;
        return true;
    }
    internal static void FontPrepareLabelGlyphs(UILabel label)
    {
        if(label==throwOnGlyph)throw new InvalidOperationException("controlled glyph preparation failure");
        glyphRequests++;glyphLabels.Add(label);preparedGlyphLabels[label]=true;
    }
    internal static void FontSyncTexture()
    {
        if(throwOnSync)throw new InvalidOperationException("controlled texture sync failure");
        textureSyncs++;
    }
    internal static int HiDpiViewportGeneration,viewportSyncs,localViewportSyncs,forcedViewportSyncs;
    internal static void FontRefreshViewport(bool force){if(force){viewportSyncs++;forcedViewportSyncs++;}}
    internal static void FontRefreshPanelViewport(UIPanel panel){viewportSyncs++;localViewportSyncs++;}
    internal static bool FontSupported(UIFont font){return FontReady(font);}
    internal static bool FontSupportedMaterial(Material material){return material!=null&&material.shader!=null&&material.shader.name=="Unlit/Transparent Colored";}
    internal static void FontFail(Exception error)
    {
        if(!captureFontFailures)throw new Exception("unexpected order failure",error);
        fontFailures++;HiDpiFontDisabled=true;
    }
}
public class OrderHarness
{
    static int checks,failures;
    static void Check(string name,bool condition)
    {
        checks++;if(condition)Console.WriteLine("PASS "+name);
        else {failures++;Console.WriteLine("FAIL "+name);}
    }
    static Material Source(string name){return new Material(new Shader("Unlit/Transparent Colored")){name=name};}
    static void Reset()
    {
        UnityEngine.Object.Reset();CIM2HiDpiV1.HiDpiPanels.Clear();CIM2HiDpiV1.HiDpiRunMaterials.Clear();
        CIM2HiDpiV1.HiDpiOrderedRuns.Clear();CIM2HiDpiV1.HiDpiFontDisabled=false;CIM2HiDpiV1.HiDpiOrderDirty=true;
        CIM2HiDpiV1.bindMaterials=false;CIM2HiDpiV1.captureFontFailures=false;
        CIM2HiDpiV1.glyphRequests=0;CIM2HiDpiV1.textureSyncs=0;CIM2HiDpiV1.fontFailures=0;
        CIM2HiDpiV1.rejectedBind=null;CIM2HiDpiV1.throwOnGlyph=null;CIM2HiDpiV1.throwOnReady=null;CIM2HiDpiV1.throwOnSync=false;
        CIM2HiDpiV1.glyphLabels.Clear();CIM2HiDpiV1.preparedGlyphLabels.Clear();CIM2HiDpiV1.HiDpiFontMaterial=null;
    }
    static UILabel Label(UIPanel panel,Material source)
    {
        UILabel label=new UILabel{font=new UIFont{material=source},material=source,panel=panel};
        panel.widgets.Add(label);return label;
    }
    static CIM2HiDpiV1.FontRun Prepare(UIPanel panel,List<UIWidget> widgets)
    {
        CIM2HiDpiV1.FontOrderPanel(panel,widgets);panel.FillChanged();
        return (CIM2HiDpiV1.FontRun)CIM2HiDpiV1.FontPanelFor(panel).runs[0];
    }
    static void HiddenRelease()
    {
        Reset();UIPanel panel=new UIPanel();Material source=Source("font source");UILabel label=Label(panel,source);
        List<UIWidget> widgets=new List<UIWidget>{label};CIM2HiDpiV1.FontRun run=Prepare(panel,widgets);
        UIDrawCall draw=panel.drawCalls[0];draw.gameObject.name="retired draw";
        Material unrelated=Source("unrelated");UIDrawCall other=new UIDrawCall{material=unrelated};panel.drawCalls.Add(other);
        CIM2HiDpiV1.FontOrderDraws(panel);
        Check("live owned renderer has saved native order",run.owner.rendererOrders.ContainsKey(draw.renderer));
        label.visibleFlag=0;CIM2HiDpiV1.FontOrderPanel(panel,widgets);
        Check("hidden release restores source binding",label.material==source);
        Check("hidden outgoing material is absent from native changed list",!panel.changed.Contains(run.material));
        Check("retired draw removed before native refill",!panel.drawCalls.Contains(draw));
        Check("retired geometry destroyed immediately",draw.gameObject.destroyed&&draw.destroyed);
        Check("unrelated draw and material survive",panel.drawCalls.Contains(other)&&!other.gameObject.destroyed&&!unrelated.pendingDestroy);
        Check("owned material destroyed after draw geometry",UnityEngine.Object.events.Count>=2&&UnityEngine.Object.events[0]=="immediate:retired draw"&&UnityEngine.Object.events[1]=="defer:"+run.material.name);
        Check("owned material remains valid until frame end",run.material.pendingDestroy&&!run.material.destroyed);
        panel.FillChanged();UnityEngine.Object.EndFrame();
        Check("frame end leaves no draw with destroyed material",panel.drawCalls.Count==1&&panel.drawCalls[0]==other&&run.material.destroyed);
        Check("released run removes ownership and bindings",!CIM2HiDpiV1.HiDpiRunMaterials.ContainsKey(run.material)&&run.widgets.Count==0&&run.widgetIndex.Count==0);
        Check("retired renderer no longer retained by order state",!run.owner.rendererOrders.ContainsKey(draw.renderer));
    }
    static void HiddenBindings()
    {
        Reset();UIPanel panel=new UIPanel();Material source=Source("original");UILabel first=Label(panel,source),hidden=Label(panel,source);
        List<UIWidget> widgets=new List<UIWidget>{first,hidden};CIM2HiDpiV1.FontRun run=Prepare(panel,widgets);
        hidden.visibleFlag=0;CIM2HiDpiV1.FontOrderPanel(panel,widgets);
        Check("reused run retains hidden bindings",run.widgets.Count==2&&run.widgetIndex.Count==2&&hidden.material==run.material);
        first.visibleFlag=0;Material updated=Source("new font material");hidden.font.material=updated;
        CIM2HiDpiV1.FontOrderPanel(panel,widgets);
        Check("all hidden bindings restore current font material",first.material==source&&hidden.material==updated&&run.widgets.Count==0);
        Check("all-hidden release removes old draw",panel.drawCalls.Count==0);
    }
    static void OwnershipAndTeardown()
    {
        Reset();UIPanel panel=new UIPanel();Material source=Source("native");
        UIDrawCall native=new UIDrawCall{material=source};panel.drawCalls.Add(native);
        CIM2HiDpiV1.FontPanel state=CIM2HiDpiV1.FontPanelFor(panel);
        CIM2HiDpiV1.FontRun nativeRun=new CIM2HiDpiV1.FontRun{owner=state,source=source,material=source,ownsMaterial=false};
        nativeRun.widgets.Add(new UIWidget());CIM2HiDpiV1.FontReleaseRun(nativeRun);
        Check("non-owned material draw retained",panel.drawCalls.Count==1&&panel.drawCalls[0]==native&&!source.pendingDestroy&&nativeRun.widgets.Count==0);
        Reset();panel=new UIPanel();UILabel label=Label(panel,source);
        CIM2HiDpiV1.FontRun run=Prepare(panel,new List<UIWidget>{label});
        UIDrawCall own=null;foreach(UIDrawCall candidate in panel.drawCalls)if(candidate.material==run.material)own=candidate;
        native=new UIDrawCall{material=Source("unrelated native")};panel.drawCalls.Add(native);
        Material external=Source("external");label.material=external;CIM2HiDpiV1.FontReleaseRun(run);
        Check("external material replacement is preserved",label.material==external&&!external.pendingDestroy);
        Check("owned draw retired without touching native draw",!System.Object.ReferenceEquals(own,null)&&own.destroyed&&panel.drawCalls.Count==1&&panel.drawCalls[0]==native);

        Reset();panel=new UIPanel();label=Label(panel,source);run=Prepare(panel,new List<UIWidget>{label});own=panel.drawCalls[0];
        CIM2HiDpiV1.FontReleaseRun(run,false);
        Check("restore false retires live panel draw",own.destroyed&&panel.drawCalls.Count==0);
        Check("restore false does not migrate widget",label.material==run.material&&run.widgets.Count==0);

        Reset();panel=new UIPanel();label=Label(panel,source);run=Prepare(panel,new List<UIWidget>{label});
        panel.destroyed=true;CIM2HiDpiV1.FontPrunePanels();
        Check("fake-null panel prunes without accessing native draw list",CIM2HiDpiV1.HiDpiPanels.Count==0);
        Check("fake-null teardown releases owned material without restoring",run.material.pendingDestroy&&label.material==run.material&&run.widgets.Count==0);
        Check("fake-null teardown clears ownership registry",CIM2HiDpiV1.HiDpiRunMaterials.Count==0);
    }
    static void ReopenedProjection()
    {
        Reset();CIM2HiDpiV1.viewportSyncs=0;CIM2HiDpiV1.HiDpiViewportGeneration=1;
        CIM2HiDpiV1.localViewportSyncs=0;CIM2HiDpiV1.forcedViewportSyncs=0;
        UIPanel panel=new UIPanel();UILabel label=Label(panel,Source("font"));
        List<UIWidget> widgets=new List<UIWidget>{label};
        CIM2HiDpiV1.FontPreparePanel(panel,widgets);Prepare(panel,widgets);
        Check("first screen panel synchronizes before layout",CIM2HiDpiV1.viewportSyncs==1);
        // Another panel may already have pruned this newly re-enabled panel.
        CIM2HiDpiV1.FontPanelFor(panel).active=true;
        int marks=label.changes;CIM2HiDpiV1.HiDpiViewportGeneration++;
        CIM2HiDpiV1.FontPreparePanel(panel,widgets);
        Check("reopened panel refreshes projection after a hidden viewport change",CIM2HiDpiV1.viewportSyncs==2);
        Check("reopened owned font invalidates processed-text cache",label.changes>marks);
        marks=label.changes;CIM2HiDpiV1.FontPreparePanel(panel,widgets);
        Check("stable prepared panel keeps projection and text cache",CIM2HiDpiV1.viewportSyncs==2&&label.changes==marks);
        Check("new and reopened panels use local synchronization without a forced global scan",CIM2HiDpiV1.localViewportSyncs==2&&CIM2HiDpiV1.forcedViewportSyncs==0);
    }
    static void PanelSourceCaching()
    {
        Reset();UIPanel panel=new UIPanel();
        Material hud=new Material(new Shader("Custom/HudShader"));UIFont shared=new UIFont{material=hud};
        for(int i=0;i<1300;i++)panel.widgets.Add(new UILabel{font=shared,material=hud,panel=panel});
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);
        UIWidget.materialReads=0;UIFont.materialReads=0;
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);
        Check("stable HUD panel checks unique sources without reading every widget material",UIWidget.materialReads==0);
        Check("shared HUD font is read once at each panel entry",UIFont.materialReads==2);
        CIM2HiDpiV1.FontPanel state=CIM2HiDpiV1.FontPanelFor(panel);
        Check("HUD sources are deduplicated",state.sourceFonts.Count==1&&state.sourceMaterials.Count==1);

        Check("HUD font kind is cached before shader mutation",CIM2HiDpiV1.FontKind(shared)==2);
        hud.shader=new Shader("Unlit/Transparent Colored");
        CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("same-frame shader replacement reclassifies cached HUD panel",state.screenPrepare&&state.screenOrder&&state.menuLabels.Count==1300);
        Check("source polling invalidates same-frame font kind",CIM2HiDpiV1.FontKind(shared)==1);
        hud.shader=new Shader("Custom/HudShader");
        CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("same-frame shader restoration removes screen candidates",!state.screenPrepare&&!state.screenOrder&&state.menuLabels.Count==0);

        Material screen=Source("replacement font source");shared.material=screen;
        CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("font material replacement preserves different Prepare and Order predicates",state.screenPrepare&&!state.screenOrder&&state.menuLabels.Count==1300);
        shared.material=hud;
        CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        UILabel first=(UILabel)panel.widgets[0];UIFont sameMaterial=new UIFont{material=hud};
        int revision=state.sourcesRevision;first.font=sameMaterial;
        Check("font replacement sharing a material invalidates membership sources",state.sourcesRevision>revision);
        CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("shared-material font replacement is included in next source poll",state.sourceFonts.Count==2);
        sameMaterial.material=screen;
        CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("replacement UIFont is observed without widget material migration",state.screenPrepare&&!state.screenOrder&&state.menuLabels.Count==1&&state.menuLabels[0]==first);
        sameMaterial.material=hud;

        UILabel added=new UILabel{font=new UIFont{material=screen},panel=panel};
        panel.AddWidget(added);CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("new screen widget is visible to the cache in the same frame",state.screenPrepare&&state.screenOrder&&state.menuLabels.Count==1);
        panel.RemoveWidget(added);CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("removing the last screen widget restores the HUD fast path",!state.screenPrepare&&!state.screenOrder);
        panel.widgets.Add(added);CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("count fallback observes a membership addition without events",state.screenPrepare&&state.screenOrder);
        panel.widgets.Remove(added);CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("count fallback observes native Fill removal without events",!state.screenPrepare&&!state.screenOrder);

        UIWidget sprite=new UIWidget{material=hud,panel=panel};panel.AddWidget(sprite);
        CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);sprite.material=screen;
        CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("native material migration updates both predicates",state.screenPrepare&&state.screenOrder);
        sprite.visibleFlag=0;CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("classification retains hidden sources for native visibility updates",state.screenPrepare&&state.screenOrder);
        sprite.material=hud;CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("hidden material replacement invalidates classification",!state.screenPrepare&&!state.screenOrder);
        CIM2HiDpiV1.FontPanelSourcesChanged(null);CIM2HiDpiV1.FontLabelSourcesChanged(null);

        Reset();panel=new UIPanel();
        Material a=Source("A"),b=Source("B");UIFont fa=new UIFont{material=a},fb=new UIFont{material=b};
        UILabel one=new UILabel{font=fa,material=a},two=new UILabel{font=fb,material=b},three=new UILabel{font=fa,material=a};
        panel.widgets.AddRange(new UIWidget[]{one,two,three});state=CIM2HiDpiV1.FontPanelFor(panel);
        CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("alternating fonts preserve native widget binding order",state.menuLabels.Count==3&&state.menuLabels[0]==one&&state.menuLabels[1]==two&&state.menuLabels[2]==three);
    }
    static void InactivePanelGlyphReadiness()
    {
        Reset();UIPanel panel=new UIPanel();Material source=Source("prepare visibility");
        UILabel disabled=Label(panel,source),inactive=Label(panel,source),clipped=Label(panel,source);
        CIM2HiDpiV1.HiDpiFontMaterial=Source("prepare visibility owned");CIM2HiDpiV1.bindMaterials=true;
        CIM2HiDpiV1.readinessChecks.Clear();
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);
        Check("first panel binds and prepares all active labels without a readiness pass",
            CIM2HiDpiV1.glyphRequests==3&&CIM2HiDpiV1.readinessChecks.Count==0);

        // A widget can still be in the panel source cache between native
        // activity change and UpdateTransforms/retirement. A clipped-but-
        // active widget is different: native visibility is refreshed later.
        disabled.enabled=false;inactive.gameObject.activeInHierarchy=false;clipped.visibleFlag=0;
        CIM2HiDpiV1.preparedGlyphLabels.Remove(inactive);
        CIM2HiDpiV1.glyphRequests=CIM2HiDpiV1.textureSyncs=0;
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);
        bool inactiveSkipped=CIM2HiDpiV1.readinessChecks.Count==1&&
            CIM2HiDpiV1.readinessChecks[0]==clipped;
        Check("inactive widgets also emit no glyph request or upload",
            CIM2HiDpiV1.glyphRequests==0&&CIM2HiDpiV1.textureSyncs==0);

        // Re-enable without advancing Time.frameCount. Native UIWidget.OnEnable
        // marks geometry dirty, even when the old provider/cache are retained.
        disabled.enabled=true;inactive.gameObject.activeInHierarchy=true;
        disabled.MarkAsChanged();inactive.MarkAsChanged();
        CIM2HiDpiV1.readinessChecks.Clear();
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);
        Check("same-frame reactivation checks both labels immediately",
            CIM2HiDpiV1.readinessChecks.Contains(disabled)&&CIM2HiDpiV1.readinessChecks.Contains(inactive));
        Check("same-frame reactivation prepares and uploads the stale label before native fill",
            CIM2HiDpiV1.glyphRequests==1&&CIM2HiDpiV1.textureSyncs==1&&
            CIM2HiDpiV1.glyphLabels[CIM2HiDpiV1.glyphLabels.Count-1]==inactive);
        Check("disabled or inactive labels skip Ready; active clipped labels remain eligible",inactiveSkipped);
    }
    static void PanelGlyphBatch()
    {
        Reset();UIPanel panel=new UIPanel();Material source=Source("batch source");
        UILabel one=Label(panel,source),two=Label(panel,source),three=Label(panel,source);
        CIM2HiDpiV1.HiDpiFontMaterial=Source("dynamic font");CIM2HiDpiV1.bindMaterials=true;
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);
        Check("new panel requests every pending label despite native material migration",CIM2HiDpiV1.glyphRequests==3&&CIM2HiDpiV1.glyphLabels.Count==3&&CIM2HiDpiV1.glyphLabels[0]==one&&CIM2HiDpiV1.glyphLabels[1]==two&&CIM2HiDpiV1.glyphLabels[2]==three);
        Check("new panel uploads the complete glyph batch once",CIM2HiDpiV1.textureSyncs==1);
        CIM2HiDpiV1.glyphRequests=0;CIM2HiDpiV1.textureSyncs=0;
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);
        Check("stable bound panel performs no glyph pre-request or upload",CIM2HiDpiV1.glyphRequests==0&&CIM2HiDpiV1.textureSyncs==0);
        CIM2HiDpiV1.preparedGlyphLabels.Remove(two);
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);
        Check("owned but unprepared label is requested and uploaded in the panel batch",CIM2HiDpiV1.glyphRequests==1&&CIM2HiDpiV1.textureSyncs==1&&CIM2HiDpiV1.glyphLabels[CIM2HiDpiV1.glyphLabels.Count-1]==two);
        CIM2HiDpiV1.glyphRequests=0;CIM2HiDpiV1.textureSyncs=0;
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);
        Check("owned prepared labels return to the stable no-upload path",CIM2HiDpiV1.glyphRequests==0&&CIM2HiDpiV1.textureSyncs==0);
        CIM2HiDpiV1.captureFontFailures=true;CIM2HiDpiV1.throwOnReady=two;
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);
        Check("glyph readiness failure uses font fallback without escaping the panel prefix",CIM2HiDpiV1.fontFailures==1&&CIM2HiDpiV1.HiDpiFontDisabled);

        Reset();panel=new UIPanel();one=Label(panel,source);two=Label(panel,source);three=Label(panel,source);
        CIM2HiDpiV1.rejectedBind=two;CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);
        Check("glyph preparation follows only successful binds",CIM2HiDpiV1.glyphRequests==2&&!CIM2HiDpiV1.glyphLabels.Contains(two)&&CIM2HiDpiV1.textureSyncs==1);

        Reset();panel=new UIPanel();one=Label(panel,source);two=Label(panel,source);three=Label(panel,source);
        CIM2HiDpiV1.captureFontFailures=true;CIM2HiDpiV1.throwOnGlyph=two;
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);
        Check("glyph batch failure uses font fallback without escaping the panel prefix",CIM2HiDpiV1.fontFailures==1&&CIM2HiDpiV1.HiDpiFontDisabled&&CIM2HiDpiV1.glyphRequests==1&&CIM2HiDpiV1.textureSyncs==0);
        Reset();panel=new UIPanel();one=Label(panel,source);
        CIM2HiDpiV1.captureFontFailures=true;CIM2HiDpiV1.throwOnSync=true;
        CIM2HiDpiV1.FontPreparePanel(panel,panel.widgets);
        Check("batch upload failure uses font fallback without escaping the panel prefix",CIM2HiDpiV1.fontFailures==1&&CIM2HiDpiV1.HiDpiFontDisabled&&CIM2HiDpiV1.glyphRequests==1);
    }
    static void FontKindSourceReplacement()
    {
        Reset();Time.frameCount++;
        UIPanel panel=new UIPanel();Material hud=new Material(new Shader("Custom/HudShader")),menu=Source("cached target");
        UIFont changing=new UIFont{material=hud},other=new UIFont{material=menu};
        UILabel one=new UILabel{font=changing,material=hud},two=new UILabel{font=other,material=menu};
        panel.widgets.AddRange(new UIWidget[]{one,two});
        CIM2HiDpiV1.FontPanel state=CIM2HiDpiV1.FontPanelFor(panel);
        CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("old font kind and replacement material are both cached",CIM2HiDpiV1.FontKind(changing)==2&&CIM2HiDpiV1.FontKind(other)==1);
        changing.material=menu;CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("same-frame font switch to an already polled material refreshes font kind",CIM2HiDpiV1.FontKind(changing)==1);
        Material unsupported=new Material(new Shader("unsupported"));
        panel.widgets.Add(new UIWidget{material=unsupported});
        CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("recognized font kind is cached after unsupported target has been polled",CIM2HiDpiV1.FontKind(changing)==1);
        changing.material=unsupported;CIM2HiDpiV1.FontRefreshPanelSources(state,panel.widgets);
        Check("same-frame switch to cached unsupported material removes recognized font kind",CIM2HiDpiV1.FontKind(changing)==0);
    }
    static void SharedFontRuns()
    {
        Reset();Material source=Source("shared source");Material global=new Material(source){name="global",mainTexture=CIM2HiDpiV1.HiDpiGlyphTexture};
        CIM2HiDpiV1.HiDpiFontMaterial=global;
        UIPanel panel=new UIPanel(),otherPanel=new UIPanel();UILabel label=Label(panel,source),otherLabel=Label(otherPanel,source);
        label.material=global;otherLabel.material=global;
        CIM2HiDpiV1.FontRun run=Prepare(panel,panel.widgets),otherRun=Prepare(otherPanel,otherPanel.widgets);
        Check("single font runs borrow the shared material without ownership registration",run.material==global&&!run.ownsMaterial&&otherRun.material==global&&!CIM2HiDpiV1.HiDpiRunMaterials.ContainsKey(global));
        CIM2HiDpiV1.FontOrderDraws(panel);CIM2HiDpiV1.FontOrderDraws(otherPanel);
        UIDrawCall draw=panel.drawCalls[0],otherDraw=otherPanel.drawCalls[0];
        Check("panels sharing a font material retain independent draw orders",draw!=otherDraw&&draw.renderer.sortingOrder==run.order&&otherDraw.renderer.sortingOrder==otherRun.order&&run.order!=otherRun.order);
        label.visibleFlag=0;CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);
        Check("hidden shared run immediately retires only its panel draw",draw.destroyed&&panel.drawCalls.Count==0&&!otherDraw.destroyed&&otherPanel.drawCalls.Count==1&&!run.owner.rendererOrders.ContainsKey(draw.renderer));
        Check("retiring a shared run restores its bitmap binding and keeps global material alive",label.material==source&&!global.pendingDestroy&&!global.destroyed);
        label.visibleFlag=1;run=Prepare(panel,panel.widgets);draw=panel.drawCalls[0];
        Material spriteSource=Source("interleaved sprite");UIWidget sprite=new UIWidget{material=spriteSource,panel=panel,depth=1};panel.AddWidget(sprite);
        UILabel last=Label(panel,source);last.depth=2;
        CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);panel.FillChanged();
        CIM2HiDpiV1.FontPanel state=CIM2HiDpiV1.FontPanelFor(panel);
        Check("interleaved second font run keeps only the first compatible run shared",state.runs.Count==3&&!((CIM2HiDpiV1.FontRun)state.runs[0]).ownsMaterial&&((CIM2HiDpiV1.FontRun)state.runs[2]).ownsMaterial&&label.material==global&&last.material!=global);
        Check("shared-to-multiple transition retains the active shared draw safely",!draw.destroyed&&panel.drawCalls.Contains(draw)&&!global.pendingDestroy);
        panel.RemoveWidget(last);last.panel=null;panel.RemoveWidget(sprite);sprite.panel=null;run=Prepare(panel,panel.widgets);
        Check("returning to one font run restores shared material without destroying it",run.material==global&&!run.ownsMaterial&&label.material==global&&!global.pendingDestroy);
        draw=panel.drawCalls[0];
        label.cachedTransform.position=new Vector3(0,0,1);CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);panel.FillChanged();
        Check("shared run replacement preserves the active shared draw and binding",panel.drawCalls.Contains(draw)&&!draw.destroyed&&label.material==global);
        source.color=new Color(1,0,0,0);run=Prepare(panel,panel.widgets);
        Check("source color changes fall back to an owned clone with current properties",run.ownsMaterial&&run.material!=global&&run.material.color.Equals(source.color));
        source.color=global.color;run=Prepare(panel,panel.widgets);
        Check("equivalent source properties can return to a shared run",!run.ownsMaterial&&run.material==global);
        source.renderQueue=17;run=Prepare(panel,panel.widgets);
        Check("source render queue changes select a current owned clone",run.ownsMaterial&&run.material.renderQueue==17);
        source.renderQueue=global.renderQueue;run=Prepare(panel,panel.widgets);draw=panel.drawCalls[0];
        source.mainTexture=new Texture();run=Prepare(panel,panel.widgets);
        Check("source texture stamp refresh preserves an equivalent shared run draw",run.material==global&&!run.ownsMaterial&&panel.drawCalls.Contains(draw)&&!draw.destroyed&&label.material==global);
        Material external=Source("external replacement");label.material=external;
        CIM2HiDpiV1.FontReleaseRun(run);
        Check("shared release preserves an externally replaced label material",label.material==external&&!external.pendingDestroy&&!global.pendingDestroy);
        run=Prepare(panel,panel.widgets);draw=panel.drawCalls[0];CIM2HiDpiV1.HiDpiFontDisabled=true;
        CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);
        Check("font failure restores bitmap binding and retires shared panel geometry",label.material==source&&draw.destroyed&&!global.pendingDestroy);
        CIM2HiDpiV1.HiDpiFontDisabled=false;run=Prepare(panel,panel.widgets);panel.destroyed=true;
        CIM2HiDpiV1.FontPrunePanels();
        Check("destroyed panel releases shared run without destroying global font material",!global.pendingDestroy&&!global.destroyed&&!System.Object.ReferenceEquals(run,null));

        Reset();source=Source("property guards");global=new Material(source){mainTexture=CIM2HiDpiV1.HiDpiGlyphTexture};CIM2HiDpiV1.HiDpiFontMaterial=global;
        Check("equivalent exact default shader passes shared material guard",CIM2HiDpiV1.FontShareMaterial(source));
        source.shader=new Shader("Unlit/Transparent Colored");
        Check("equal shader names with different shader objects retain private clones",!CIM2HiDpiV1.FontShareMaterial(source));
        source.shader=global.shader;source.mainTextureOffset=new Vector2(1,0);
        Check("nondefault source UV offset retains private clones",!CIM2HiDpiV1.FontShareMaterial(source));
        source.mainTextureOffset=Vector2.zero;source.mainTextureScale=new Vector2(2,1);
        Check("nondefault source UV scale retains private clones",!CIM2HiDpiV1.FontShareMaterial(source));
        source.mainTextureScale=Vector2.one;source.hasColor=false;
        Check("different color-property presence retains private clones",!CIM2HiDpiV1.FontShareMaterial(source));
        source.hasColor=true;source.shader.name="Unlit/Transparent Colored Clipping";
        Check("transparent colored shader variants retain private clones",!CIM2HiDpiV1.FontShareMaterial(source));
        source.shader.name="Unlit/Transparent Colored";global.mainTextureOffset=new Vector2(1,0);
        Check("unexpected global UV transform disables material sharing",!CIM2HiDpiV1.FontShareMaterial(source));
        global.mainTextureOffset=Vector2.zero;panel=new UIPanel();label=Label(panel,source);run=Prepare(panel,panel.widgets);draw=panel.drawCalls[0];
        CIM2HiDpiV1.FontRestoreOrder(CIM2HiDpiV1.FontPanelFor(panel));CIM2HiDpiV1.FontReleaseRun(run);
        Check("normal provider teardown restores shared labels and retires geometry",label.material==source&&draw.destroyed&&!global.pendingDestroy&&!global.destroyed);
    }
    static void BoundedColdOrdering()
    {
        Reset();Material source=Source("bounded work");CIM2HiDpiV1.HiDpiFontMaterial=new Material(source);
        UIPanel panel=new UIPanel();const int count=400;
        for(int i=0;i<count;i++)
        {
            UILabel label=Label(panel,source);label.depth=count-i;label.material=CIM2HiDpiV1.HiDpiFontMaterial;
        }
        UnityEngine.Object.instanceReads=0;UnityEngine.Object.equalsCalls=0;UIWidget.depthReads=0;
        CIM2HiDpiV1.FontRun run=Prepare(panel,panel.widgets);
        Check("cold reverse-depth sorting limits Unity identity calls to linear work",UnityEngine.Object.instanceReads<count*16);
        Check("cold reverse-depth sorting reads each depth only a bounded number of times",UIWidget.depthReads<count*16);
        Check("cold single-run membership avoids quadratic Unity equality scans",UnityEngine.Object.equalsCalls<count*16);
        Check("reverse-depth sort preserves every widget in ascending depth",run.widgets.Count==count&&((UIWidget)run.widgets[0]).depth==1&&((UIWidget)run.widgets[count-1]).depth==count);
    }
    static UIWidget[] ReferenceInsertionOrder(CIM2HiDpiV1.FontPanel state,List<UIWidget> widgets)
    {
        List<UIWidget> visible=new List<UIWidget>();
        foreach(UIWidget widget in widgets)
        {
            if(widget==null || widget.visibleFlag!=1)continue;
            int id=widget.GetInstanceID();
            if(!state.widgetOrder.ContainsKey(id))state.widgetOrder[id]=state.nextWidgetOrder++;
            visible.Add(widget);
        }
        UIWidget[] order=visible.ToArray();
        for(int i=1;i<order.Length;i++)
        {
            UIWidget widget=order[i];int j=i;
            while(j>0 && (order[j-1].depth>widget.depth || order[j-1].depth==widget.depth &&
                (int)state.widgetOrder[order[j-1].GetInstanceID()]>(int)state.widgetOrder[widget.GetInstanceID()]))
            {order[j]=order[j-1];j--;}
            order[j]=widget;
        }
        return order;
    }
    static void CachedSortEquivalence()
    {
        Random random=new Random(27181);bool same=true;
        for(int pass=0;pass<12;pass++)
        {
            Reset();UIPanel panel=new UIPanel();CIM2HiDpiV1.FontPanel state=CIM2HiDpiV1.FontPanelFor(panel);
            for(int i=0;i<80;i++)
            {
                UIWidget widget=new UIWidget{depth=random.Next(-8,9),visibleFlag=i%13==0 ? 0 : 1};
                panel.widgets.Add(widget);state.widgetOrder[widget.GetInstanceID()]=random.Next(0,16);
            }
            panel.widgets.Add(null);panel.widgets.Add(new UIWidget{destroyed=true});panel.widgets.Reverse();
            UIWidget[] expected=ReferenceInsertionOrder(state,panel.widgets),actual=CIM2HiDpiV1.FontSortedWidgets(state,panel.widgets);
            if(expected.Length!=actual.Length)same=false;
            else for(int i=0;i<actual.Length;i++)if(!System.Object.ReferenceEquals(actual[i],expected[i]))same=false;
        }
        Check("captured-key sort exactly matches insertion order for ties reversed lists and hidden objects",same);
    }
    static CIM2HiDpiV1.FontRun SharedRun(UIPanel panel)
    {
        CIM2HiDpiV1.FontRun shared=null;
        foreach(CIM2HiDpiV1.FontRun run in CIM2HiDpiV1.FontPanelFor(panel).runs)
            if(run.font&&!run.ownsMaterial){if(shared!=null)throw new Exception("multiple shared font runs in one panel");shared=run;}
        return shared;
    }
    static UIDrawCall Draw(UIPanel panel,Material material)
    {
        foreach(UIDrawCall draw in panel.drawCalls)if(draw.material==material)return draw;
        return null;
    }
    static void FirstCompatibleRunSharing()
    {
        Reset();Material source=Source("first compatible"),global=new Material(source){mainTexture=CIM2HiDpiV1.HiDpiGlyphTexture};
        CIM2HiDpiV1.HiDpiFontMaterial=global;
        UIPanel panel=new UIPanel();Material incompatible=new Material(source){renderQueue=17};
        UILabel bad=Label(panel,incompatible);bad.depth=0;
        UIWidget sprite=new UIWidget{material=Source("separator"),panel=panel,depth=1};panel.AddWidget(sprite);
        UILabel good=Label(panel,source);good.depth=2;Prepare(panel,panel.widgets);
        CIM2HiDpiV1.FontPanel state=CIM2HiDpiV1.FontPanelFor(panel);
        Check("an incompatible first font run leaves the later compatible run shared",state.runs.Count==3&&((CIM2HiDpiV1.FontRun)state.runs[0]).ownsMaterial&&good.material==global&&SharedRun(panel).sequence==2);

        UIPanel other=new UIPanel();UILabel first=Label(other,source);first.depth=0;
        UIWidget otherSprite=new UIWidget{material=Source("other separator"),panel=other,depth=1};other.AddWidget(otherSprite);
        UILabel last=Label(other,source);last.depth=2;Prepare(other,other.widgets);
        CIM2HiDpiV1.FontOrderDraws(panel);CIM2HiDpiV1.FontOrderDraws(other);
        UIDrawCall oldGlobalDraw=Draw(other,global);CIM2HiDpiV1.FontRun shared=SharedRun(other);
        Check("multiple panels each keep one shared segment with independent renderer order",SharedRun(panel).material==global&&shared.material==global&&first.material==global&&last.material!=global&&Draw(panel,global).renderer.sortingOrder==SharedRun(panel).order&&oldGlobalDraw.renderer.sortingOrder==shared.order&&shared.order!=SharedRun(panel).order);

        first.depth=2;last.depth=0;CIM2HiDpiV1.FontOrderPanel(other,other.widgets);other.FillChanged();
        Check("depth changes transfer the shared segment without retiring its active draw",last.material==global&&first.material!=global&&SharedRun(other).widgets.Contains(last)&&other.drawCalls.Contains(oldGlobalDraw)&&!oldGlobalDraw.destroyed);
        last.visibleFlag=0;CIM2HiDpiV1.FontOrderPanel(other,other.widgets);other.FillChanged();
        Check("hiding the shared segment promotes a later font run and restores hidden binding",first.material==global&&last.material==source&&SharedRun(other).widgets.Contains(first)&&other.drawCalls.Contains(oldGlobalDraw)&&!oldGlobalDraw.destroyed);
        last.visibleFlag=1;CIM2HiDpiV1.FontOrderPanel(other,other.widgets);other.FillChanged();
        Check("showing a former first segment transfers sharing back with one unique shared run",last.material==global&&first.material!=global&&SharedRun(other).widgets.Contains(last)&&!global.pendingDestroy);

        Material replacement=new Material(source){mainTexture=CIM2HiDpiV1.HiDpiGlyphTexture};
        CIM2HiDpiV1.HiDpiFontMaterial=replacement;
        CIM2HiDpiV1.FontOrderPanel(other,other.widgets);other.FillChanged();
        Check("global object replacement invalidates an otherwise stable panel and retires its old draw",SharedRun(other).material==replacement&&last.material==replacement&&oldGlobalDraw.destroyed&&!global.pendingDestroy&&!replacement.pendingDestroy);
        UIDrawCall firstPanelOld=Draw(panel,global);
        CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);panel.FillChanged();
        Check("each panel independently migrates after the global material object changes",SharedRun(panel).material==replacement&&firstPanelOld.destroyed&&Draw(other,replacement)!=Draw(panel,replacement));

        UIDrawCall replacementDraw=Draw(other,replacement);replacement.renderQueue=99;
        CIM2HiDpiV1.FontOrderPanel(other,other.widgets);other.FillChanged();
        Check("global property changes invalidate sharing before the stable-layout early return",SharedRun(other)==null&&first.material!=replacement&&last.material!=replacement&&replacementDraw.destroyed&&!replacement.pendingDestroy);
        replacement.renderQueue=source.renderQueue;
        CIM2HiDpiV1.FontOrderPanel(other,other.widgets);other.FillChanged();
        Check("restored global properties restore only the first compatible shared segment",SharedRun(other)!=null&&last.material==replacement&&first.material!=replacement);
        Material external=Source("external shared first");last.material=external;shared=SharedRun(other);
        CIM2HiDpiV1.FontReleaseRun(shared);
        Check("first-segment sharing retains external replacement protection",last.material==external&&!external.pendingDestroy&&!replacement.pendingDestroy);
    }
    static void LargestCompatibleRunSharing()
    {
        Reset();Material source=Source("largest segment"),global=new Material(source){mainTexture=CIM2HiDpiV1.HiDpiGlyphTexture};
        CIM2HiDpiV1.HiDpiFontMaterial=global;UIPanel panel=new UIPanel();
        UILabel a=Label(panel,source),b=Label(panel,source);a.depth=0;b.depth=0;
        UIWidget sprite=new UIWidget{material=Source("largest separator"),panel=panel,depth=1};panel.AddWidget(sprite);
        UILabel[] later=new UILabel[4];
        for(int i=0;i<later.Length;i++){later[i]=Label(panel,source);later[i].depth=i+2;}
        Prepare(panel,panel.widgets);CIM2HiDpiV1.FontPanel state=CIM2HiDpiV1.FontPanelFor(panel);
        Check("larger later compatible segment shares the provider instead of the smaller first segment",state.sharedFontSequence==2&&SharedRun(panel).widgets.Count==4&&a.material!=global&&later[0].material==global);
        for(int i=1;i<later.Length;i++)later[i].visibleFlag=0;
        CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);panel.FillChanged();
        Check("historical hidden bindings do not outweigh the largest currently visible segment",state.sharedFontSequence==0&&SharedRun(panel).widgets.Count==2&&a.material==global&&later[0].material!=global&&later[1].material==source);
        later[1].visibleFlag=1;CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);panel.FillChanged();
        Check("equal visible segment sizes choose the earlier segment",state.sharedFontSequence==0&&a.material==global&&later[0].material!=global);
        for(int i=2;i<later.Length;i++)later[i].visibleFlag=1;
        CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);panel.FillChanged();
        Check("restoring the larger segment transfers provider sharing back",state.sharedFontSequence==2&&SharedRun(panel).widgets.Count==4&&a.material!=global&&later[0].material==global);

        UIPanel other=new UIPanel();UILabel[] earlier=new UILabel[3];
        for(int i=0;i<earlier.Length;i++){earlier[i]=Label(other,source);earlier[i].depth=0;}
        UIWidget otherSprite=new UIWidget{material=Source("other largest separator"),panel=other,depth=1};other.AddWidget(otherSprite);
        UILabel tail=Label(other,source);tail.depth=2;Prepare(other,other.widgets);
        CIM2HiDpiV1.FontOrderDraws(panel);CIM2HiDpiV1.FontOrderDraws(other);
        Check("panels independently choose different largest segments while sharing one provider",state.sharedFontSequence==2&&CIM2HiDpiV1.FontPanelFor(other).sharedFontSequence==0&&SharedRun(panel).material==global&&SharedRun(other).material==global&&Draw(panel,global).renderer.sortingOrder!=Draw(other,global).renderer.sortingOrder);
        a.depth=6;CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);panel.FillChanged();
        Check("depth moves recompute visible segment membership before selecting the largest run",state.sharedFontSequence==2&&SharedRun(panel).widgets.Count==5&&a.material==global&&b.material!=global);
        UIDrawCall retained=Draw(panel,global);sprite.depth=99;
        CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);panel.FillChanged();
        Check("merging font segments by depth keeps the provider draw and unique material segment",state.sharedFontSequence==0&&SharedRun(panel).widgets.Count==6&&Draw(panel,global)==retained&&!retained.destroyed&&!global.pendingDestroy);

        UIPanel distances=new UIPanel();UILabel near=Label(distances,source);near.depth=0;
        UILabel far=Label(distances,source),farAgain=Label(distances,source);far.depth=1;farAgain.depth=2;
        far.cachedTransform.position=new Vector3(0,0,1);farAgain.cachedTransform.position=new Vector3(0,0,1);
        Prepare(distances,distances.widgets);
        Check("largest-segment selection preserves native distance boundaries",CIM2HiDpiV1.FontPanelFor(distances).runs.Count==2&&CIM2HiDpiV1.FontPanelFor(distances).sharedFontSequence==1&&near.material!=global&&far.material==global&&farAgain.material==global);
    }
    static void StableRepeatedSourcePolling()
    {
        Reset();Material source=Source("repeated text source"),separator=Source("repeated separator source");
        Material global=new Material(source){mainTexture=CIM2HiDpiV1.HiDpiGlyphTexture};
        CIM2HiDpiV1.HiDpiFontMaterial=global;UIPanel panel=new UIPanel();
        for(int i=0;i<128;i++)
        {
            if((i&1)==0){UILabel label=Label(panel,source);label.depth=i;}
            else panel.AddWidget(new UIWidget{material=separator,panel=panel,depth=i});
        }
        Prepare(panel,panel.widgets);CIM2HiDpiV1.FontPanel state=CIM2HiDpiV1.FontPanelFor(panel);
        object[] runs=state.runs.ToArray();Material[] bindings=new Material[panel.widgets.Count];
        for(int i=0;i<bindings.Length;i++)bindings[i]=panel.widgets[i].material;
        UIDrawCall[] draws=panel.drawCalls.ToArray();int builds=CIM2HiDpiV1.HiDpiOrderBuilds;
        Time.frameCount++;Material.propertyProbes=0;
        CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);
        Console.WriteLine("SOURCE_POLL runs="+runs.Length+" distinct_sources=2 provider=1 property_probes="+Material.propertyProbes);
        Check("stable repeated sources poll native material properties once per distinct source",runs.Length==128&&Material.propertyProbes<=3);
        bool unchanged=state.runs.Count==runs.Length&&panel.drawCalls.Count==draws.Length&&CIM2HiDpiV1.HiDpiOrderBuilds==builds;
        for(int i=0;i<runs.Length;i++)unchanged&=System.Object.ReferenceEquals(state.runs[i],runs[i]);
        for(int i=0;i<bindings.Length;i++)unchanged&=panel.widgets[i].material==bindings[i];
        for(int i=0;i<draws.Length;i++)unchanged&=panel.drawCalls[i]==draws[i]&&!draws[i].destroyed;
        Check("deduplicated stable validation retains run binding and native renderer identities",unchanged);
        // Keep Time.frameCount unchanged: a per-frame cache would incorrectly
        // hide these changes at the next native panel entry point.
        for(int mutation=0;mutation<4;mutation++)
        {
            CIM2HiDpiV1.FontRun previous=(CIM2HiDpiV1.FontRun)state.runs[0];
            long previousStamp=previous.sourceStamp;builds=CIM2HiDpiV1.HiDpiOrderBuilds;
            if(mutation==0)source.color=new Color(1,.5f,.25f,1);
            if(mutation==1)source.mainTextureOffset=new Vector2(.25f,.125f);
            if(mutation==2)source.mainTexture=new Texture();
            if(mutation==3)source.renderQueue=117;
            CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);panel.FillChanged();
            bool refreshed=CIM2HiDpiV1.HiDpiOrderBuilds==builds+1;
            foreach(CIM2HiDpiV1.FontRun run in state.runs)
                if(run.source==source)refreshed&=run.sourceStamp!=previousStamp&&run.material.mainTexture==CIM2HiDpiV1.HiDpiGlyphTexture;
            Check("same-frame source mutation is observed on the next call "+mutation,refreshed);
        }
    }
    static void MultipleSourcePollingFallback(int sourceCount)
    {
        Reset();Material[] sources=new Material[sourceCount];for(int n=0;n<sourceCount;n++)sources[n]=Source("fallback source "+n);
        CIM2HiDpiV1.HiDpiFontMaterial=new Material(sources[0]){mainTexture=CIM2HiDpiV1.HiDpiGlyphTexture};
        UIPanel panel=new UIPanel();
        for(int i=0;i<128;i++)
        {
            if(i%sourceCount==0){UILabel label=Label(panel,sources[0]);label.depth=i;}
            else panel.AddWidget(new UIWidget{material=sources[i%sourceCount],panel=panel,depth=i});
        }
        Prepare(panel,panel.widgets);CIM2HiDpiV1.FontPanel state=CIM2HiDpiV1.FontPanelFor(panel);
        object[] runs=state.runs.ToArray();Material[] bindings=new Material[panel.widgets.Count];
        for(int i=0;i<bindings.Length;i++)bindings[i]=panel.widgets[i].material;
        UIDrawCall[] draws=panel.drawCalls.ToArray();int builds=CIM2HiDpiV1.HiDpiOrderBuilds;
        Time.frameCount++;Material.propertyProbes=0;CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);
        Console.WriteLine("SOURCE_POLL runs="+runs.Length+" distinct_sources="+sourceCount+" provider=1 property_probes="+Material.propertyProbes);
        bool unchanged=state.runs.Count==128&&Material.propertyProbes==(sourceCount==4?5:47)&&CIM2HiDpiV1.HiDpiOrderBuilds==builds&&panel.drawCalls.Count==draws.Length;
        for(int i=0;i<runs.Length;i++)unchanged&=System.Object.ReferenceEquals(state.runs[i],runs[i]);
        for(int i=0;i<bindings.Length;i++)unchanged&=panel.widgets[i].material==bindings[i];
        for(int i=0;i<draws.Length;i++)unchanged&=panel.drawCalls[i]==draws[i]&&!draws[i].destroyed;
        Check("bounded source polling preserves stable runs bindings and renderers",unchanged);
        Material overflow=sources[sourceCount-1];
        for(int mutation=0;mutation<4;mutation++)
        {
            long previousStamp=((CIM2HiDpiV1.FontRun)state.runs[sourceCount-1]).sourceStamp;builds=CIM2HiDpiV1.HiDpiOrderBuilds;
            if(mutation==0)overflow.color=new Color(.25f,.5f,1,1);
            if(mutation==1)overflow.mainTextureOffset=new Vector2(.125f,.25f);
            if(mutation==2)overflow.mainTexture=new Texture();
            if(mutation==3)overflow.renderQueue=139;
            CIM2HiDpiV1.FontOrderPanel(panel,panel.widgets);panel.FillChanged();
            bool refreshed=CIM2HiDpiV1.HiDpiOrderBuilds==builds+1;int found=0;
            foreach(CIM2HiDpiV1.FontRun run in state.runs)
                if(run.source==overflow)
                {
                    found++;refreshed&=run.sourceStamp!=previousStamp&&run.material.color.Equals(overflow.color)&&
                        run.material.mainTextureOffset.Equals(overflow.mainTextureOffset)&&run.material.mainTexture==overflow.mainTexture;
                }
            Check("same-frame overflow source mutation remains visible "+mutation,refreshed&&found==128/sourceCount);
        }
    }
    public static int Main()
    {
        Material single=Source("single native read");single.mainTexture=new Texture();
        Material.shaderReads=Material.textureReads=0;long stamp=CIM2HiDpiV1.FontSourceStamp(single);
        Check("material stamp reads shader and texture once",Material.shaderReads==1&&Material.textureReads==1);
        single.mainTexture=new Texture();Check("next stamp sees immediate texture replacement",CIM2HiDpiV1.FontSourceStamp(single)!=stamp);
        UIWidget one=new UIWidget{material=single,visibleFlag=1};UIWidget.materialReads=0;
        CIM2HiDpiV1.FontLayoutSignature(new List<UIWidget>{one},null);
        Check("layout reads each widget binding once",UIWidget.materialReads==1);
        one.visibleFlag=0;UIWidget.materialReads=0;CIM2HiDpiV1.FontLayoutSignature(new List<UIWidget>{one},null);
        Check("hidden layout does not read widget material",UIWidget.materialReads==0);
        try{HiddenRelease();HiddenBindings();OwnershipAndTeardown();ReopenedProjection();PanelSourceCaching();PanelGlyphBatch();InactivePanelGlyphReadiness();FontKindSourceReplacement();SharedFontRuns();BoundedColdOrdering();CachedSortEquivalence();FirstCompatibleRunSharing();LargestCompatibleRunSharing();StableRepeatedSourcePolling();MultipleSourcePollingFallback(4);MultipleSourcePollingFallback(6);}
        catch(Exception error){Console.WriteLine(error);return 2;}
        UICamera.registered=new UICamera{cachedCamera=new Camera()};
        NGUITools.camera=UICamera.registered.cachedCamera;NGUITools.searches=0;
        CIM2HiDpiV1.FontInvalidateCameraCache();
        bool registeredMatches=true;
        for(int f=0;f<60;f++){
            Time.frameCount=1000+f;
            for(int i=0;i<100;i++)registeredMatches&=CIM2HiDpiV1.FontCameraForLayer(0)==UICamera.registered.cachedCamera;
        }
        Check("registered UI camera preserves camera selection without scene scans",registeredMatches&&NGUITools.searches==0);
        Camera replacementUi=new Camera();UICamera.registered.cachedCamera=replacementUi;
        Check("registered camera replacement is visible immediately",CIM2HiDpiV1.FontCameraForLayer(0)==replacementUi);
        replacementUi.enabled=false;NGUITools.camera=new Camera();
        Check("disabled registered render camera uses native fallback",CIM2HiDpiV1.FontCameraForLayer(0)==NGUITools.camera);
        replacementUi.enabled=true;UICamera.registered.enabled=false;CIM2HiDpiV1.FontInvalidateCameraCache();
        Check("disabled input camera uses native fallback",CIM2HiDpiV1.FontCameraForLayer(0)==NGUITools.camera);
        UICamera.registered.enabled=true;UICamera.registered.gameObject.activeInHierarchy=false;CIM2HiDpiV1.FontInvalidateCameraCache();
        Check("inactive registered UI camera uses native fallback",CIM2HiDpiV1.FontCameraForLayer(0)==NGUITools.camera);
        UICamera.registered=null;CIM2HiDpiV1.FontInvalidateCameraCache();
        Camera camera=new Camera();NGUITools.camera=camera;NGUITools.searches=0;Time.frameCount=120;
        for(int i=0;i<100;i++)CIM2HiDpiV1.FontCameraForLayer(0);
        Check("one scene camera search per frame and layer",NGUITools.searches==1);
        Time.frameCount++;CIM2HiDpiV1.FontCameraForLayer(0);
        Check("next frame observes scene camera changes",NGUITools.searches==2);
        camera.enabled=false;NGUITools.camera=new Camera();
        Check("disabled camera is replaced within the same frame",CIM2HiDpiV1.FontCameraForLayer(0)==NGUITools.camera&&NGUITools.searches==3);
        Material material=Source("per-frame shader");
        Check("shader source is classified",CIM2HiDpiV1.FontShaderName(material)=="Unlit/Transparent Colored");
        material.shader=new Shader("Custom/HudShader");Time.frameCount++;
        Check("shader change is observed on next frame",CIM2HiDpiV1.FontShaderName(material)=="Custom/HudShader");
        Console.WriteLine("CHECKS "+checks+" FAILURES "+failures);return failures==0?0:1;
    }
}
