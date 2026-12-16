using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    internal sealed class FontRun
    {
        internal Material source,material;
        internal bool font;
        internal bool ownsMaterial;
        internal float distance;
        internal int depth,sequence;
        internal int order;
        internal long sourceStamp;
        internal FontPanel owner;
        internal ArrayList widgets=new ArrayList();
        internal Hashtable widgetIndex=new Hashtable();
    }
    private struct FontWidgetOrder
    {
        internal UIWidget widget;
        internal int depth,order,index;
    }
    private static int FontCompareWidgetOrder(FontWidgetOrder left,FontWidgetOrder right)
    {
        int value=left.depth.CompareTo(right.depth);
        if(value==0)value=left.order.CompareTo(right.order);
        return value==0 ? left.index.CompareTo(right.index) : value;
    }
    internal sealed class FontPanel
    {
        internal UIPanel panel;
        internal Camera camera;
        internal ArrayList runs=new ArrayList();
        internal long signature;
        internal bool prepared;
        internal Hashtable materials=new Hashtable();
        internal Hashtable widgetOrder=new Hashtable();
        internal Hashtable rendererOrders=new Hashtable();
        internal int nextWidgetOrder;
        internal bool active=true;
        internal bool screen;
        internal int viewportGeneration=-1;
        internal int sharedFontSequence=-1;
        internal Material sharedFontProvider;
        internal long sharedFontProviderStamp;
        internal int sourcesRevision,sourcesBuiltRevision=-1,sourcesCount=-1;
        internal bool screenPrepare,screenOrder;
        internal List<FontPanelFont> sourceFonts=new List<FontPanelFont>();
        internal List<FontPanelMaterial> sourceMaterials=new List<FontPanelMaterial>();
        internal List<UILabel> sourceLabels=new List<UILabel>();
        internal Hashtable sourceLabelIndex=new Hashtable();
        internal List<UILabel> menuLabels=new List<UILabel>();
        internal Hashtable sourceFontIndex=new Hashtable();
        internal Hashtable sourceKinds=new Hashtable();
    }
    internal sealed class FontPanelFont
    {
        internal UIFont font;
        internal bool screen;
    }
    internal sealed class FontPanelMaterial
    {
        internal Material material;
        internal bool prepare;
    }
    internal static ArrayList HiDpiPanels=new ArrayList();
    internal static Hashtable HiDpiRunMaterials=new Hashtable();
    internal static ArrayList HiDpiOrderedRuns=new ArrayList();
    internal static bool HiDpiOrderDirty=true;
    internal static int HiDpiOrderFrame=-1;
    internal static int HiDpiOrderBuilds;
    private static int HiDpiCameraFrame=-1;
    private static readonly Hashtable HiDpiFrameCameras=new Hashtable();
    private static int HiDpiShaderFrame=-1;
    private static readonly Hashtable HiDpiFrameShaderNames=new Hashtable();
    private static int HiDpiFontKindFrame=-1;
    private static readonly Hashtable HiDpiFrameFontKinds=new Hashtable();

    internal static int FontKind(UIFont font)
    {
        if(font==null)return 0;
        int frame=Time.frameCount;
        if(HiDpiFontKindFrame!=frame)
        {HiDpiFontKindFrame=frame;HiDpiFrameFontKinds.Clear();}
        object cached=HiDpiFrameFontKinds[font];
        if(cached!=null)return (int)cached;
        string shader=FontShaderName(font.material);
        int kind=shader=="Custom/HudShader" ? 2 : shader.StartsWith("Unlit/Transparent Colored",StringComparison.Ordinal) ? 1 : 0;
        if(kind!=0)HiDpiFrameFontKinds[font]=kind;
        return kind;
    }

    internal static string FontShaderName(Material material)
    {
        if(material==null)return String.Empty;
        int frame=Time.frameCount;
        if(HiDpiShaderFrame!=frame)
        {HiDpiShaderFrame=frame;HiDpiFrameShaderNames.Clear();}
        string name=HiDpiFrameShaderNames[material] as string;
        if(name!=null)return name;
        Shader shader=material.shader;
        name=shader==null ? String.Empty : shader.name;
        HiDpiFrameShaderNames[material]=name;return name;
    }

    internal static void FontInvalidateCameraCache()
    {
        HiDpiCameraFrame=-1;HiDpiFrameCameras.Clear();
        HiDpiShaderFrame=-1;HiDpiFrameShaderNames.Clear();
        HiDpiFontKindFrame=-1;HiDpiFrameFontKinds.Clear();
    }
    internal static Camera FontCameraForLayer(int layer)
    {
        // NGUI already maintains its UI camera registry. Looking through the
        // whole scene here makes every stable menu frame scale with city size.
        // Read the live registry so replacement/disable is observed immediately.
        UICamera ui=UICamera.FindCameraForLayer(layer);
        if(ui!=null && ui.enabled && ui.gameObject.activeInHierarchy)
        {
            Camera registered=ui.cachedCamera;
            if(registered!=null && registered.enabled && registered.gameObject.activeInHierarchy &&
                (registered.cullingMask&(1<<layer))!=0)return registered;
        }
        int frame=Time.frameCount;
        if(HiDpiCameraFrame!=frame)
        {HiDpiCameraFrame=frame;HiDpiFrameCameras.Clear();}
        Camera camera=HiDpiFrameCameras[layer] as Camera;
        if(camera!=null && camera.enabled && camera.gameObject.activeInHierarchy &&
            (camera.cullingMask&(1<<layer))!=0)return camera;
        camera=NGUITools.FindCameraForLayer(layer);
        // A camera introduced later this frame must be found after a miss.
        if(camera!=null)HiDpiFrameCameras[layer]=camera;
        return camera;
    }

    internal static bool FontOwnMaterial(Material material)
    {
        if(material==HiDpiFontMaterial) return material!=null;
        FontRun run=material==null ? null : HiDpiRunMaterials[material] as FontRun;
        return run!=null && run.font;
    }
    internal static Material FontOriginalMaterial(Material material)
    {
        FontRun run=material==null ? null : HiDpiRunMaterials[material] as FontRun;
        return run==null ? material : run.source;
    }
    internal static FontPanel FontPanelFor(UIPanel panel)
    {
        for(int i=0;i<HiDpiPanels.Count;i++)
        {
            FontPanel item=(FontPanel)HiDpiPanels[i];
            if(item.panel==panel) return item;
        }
        FontPanel result=new FontPanel();result.panel=panel;
        HiDpiPanels.Add(result);return result;
    }
    // Native membership and font setters call these without creating panels.
    public static void FontPanelSourcesChanged(UIPanel panel)
    {
        if(panel==null)return;
        for(int i=0;i<HiDpiPanels.Count;i++)
        {
            FontPanel state=(FontPanel)HiDpiPanels[i];
            if(state.panel==panel){state.sourcesRevision++;return;}
        }
    }
    public static void FontLabelSourcesChanged(UILabel label)
    {
        if(label==null)return;
        for(int i=0;i<HiDpiPanels.Count;i++)
        {
            FontPanel state=(FontPanel)HiDpiPanels[i];
            if(state.sourceLabelIndex.ContainsKey(label))state.sourcesRevision++;
        }
    }
    internal static int FontPanelSourceKind(FontPanel state,Material material)
    {
        if(material==null)return 0;
        object cached=state.sourceKinds[material];
        if(cached!=null)return (int)cached;
        // Poll each distinct source at both native panel entry points. A shader
        // or font atlas may be replaced between Prepare and Order in one frame.
        Shader shader=material.shader;
        string name=shader==null ? String.Empty : shader.name;
        int frame=Time.frameCount;
        if(HiDpiShaderFrame!=frame)
        {HiDpiShaderFrame=frame;HiDpiFrameShaderNames.Clear();}
        if((HiDpiFrameShaderNames[material] as string)!=name)
        {HiDpiFontKindFrame=frame;HiDpiFrameFontKinds.Clear();}
        HiDpiFrameShaderNames[material]=name;
        int kind=name=="Custom/HudShader" ? 2 : name.StartsWith("Unlit/Transparent Colored",StringComparison.Ordinal) ? 1 : 0;
        state.sourceKinds[material]=kind;return kind;
    }
    internal static void FontRefreshPanelSources(FontPanel state,List<UIWidget> widgets)
    {
        bool rebuilt=state.sourcesBuiltRevision!=state.sourcesRevision || state.sourcesCount!=widgets.Count;
        if(rebuilt)
        {
            state.sourceFonts.Clear();state.sourceMaterials.Clear();state.sourceLabels.Clear();
            state.sourceLabelIndex.Clear();
            state.sourceFontIndex.Clear();
            Hashtable fonts=state.sourceFontIndex,materials=new Hashtable();
            for(int i=0;i<widgets.Count;i++)
            {
                UIWidget widget=widgets[i];if(widget==null)continue;
                UILabel label=widget as UILabel;
                UIFont font=label==null ? null : label.font;
                if(label!=null){state.sourceLabels.Add(label);state.sourceLabelIndex[label]=true;}
                if(font!=null)
                {
                    FontPanelFont use=fonts[font] as FontPanelFont;
                    if(use==null)
                    {use=new FontPanelFont();use.font=font;fonts[font]=use;state.sourceFonts.Add(use);}
                }
                Material material=widget.material;
                if(material==null)continue;
                FontPanelMaterial source=materials[material] as FontPanelMaterial;
                if(source==null)
                {source=new FontPanelMaterial();source.material=material;materials[material]=source;state.sourceMaterials.Add(source);}
                source.prepare|=font==null;
            }
            state.sourcesCount=widgets.Count;
            state.sourcesBuiltRevision=state.sourcesRevision;
        }
        state.sourceKinds.Clear();
        state.screenPrepare=false;state.screenOrder=false;
        bool menuChanged=rebuilt;
        for(int i=0;i<state.sourceFonts.Count;i++)
        {
            FontPanelFont use=state.sourceFonts[i];
            int kind=use.font==null ? 0 : FontPanelSourceKind(state,use.font.material);
            int frame=Time.frameCount;
            if(HiDpiFontKindFrame!=frame)
            {HiDpiFontKindFrame=frame;HiDpiFrameFontKinds.Clear();}
            // The effective material may already have been polled for another
            // font; update this font even when that material's shader is stable.
            if(use.font!=null)
            {
                if(kind==0)HiDpiFrameFontKinds.Remove(use.font);
                else HiDpiFrameFontKinds[use.font]=kind;
            }
            bool screen=kind==1;
            if(screen!=use.screen)menuChanged=true;
            use.screen=screen;state.screenPrepare|=screen;
        }
        for(int i=0;i<state.sourceMaterials.Count;i++)
        {
            FontPanelMaterial source=state.sourceMaterials[i];
            bool screen=FontPanelSourceKind(state,FontOriginalMaterial(source.material))==1;
            state.screenOrder|=screen;
            if(source.prepare)state.screenPrepare|=screen;
        }
        if(menuChanged)
        {
            state.menuLabels.Clear();
            // Keep native list order even when fonts alternate at equal depth.
            for(int i=0;i<state.sourceLabels.Count;i++)
            {
                UILabel label=state.sourceLabels[i];
                if(label==null || label.font==null)continue;
                FontPanelFont use=state.sourceFontIndex[label.font] as FontPanelFont;
                if(use!=null && use.screen)state.menuLabels.Add(label);
            }
        }
    }
    internal static bool IsScreenPanel(UIPanel panel)
    {
        for(int i=0;i<HiDpiPanels.Count;i++)
        {
            FontPanel state=(FontPanel)HiDpiPanels[i];if(state.panel==panel)return state.screen;
        }
        return false;
    }
    internal static void FontReleaseRun(FontRun run){FontReleaseRun(run,true);}
    internal static void FontReleaseRun(FontRun run,bool restore)
    {
        FontReleaseRun(run,restore,null);
    }
    private static void FontReleaseRun(FontRun run,bool restore,FontRun replacement)
    {
        if(!run.ownsMaterial && !run.font){run.widgets.Clear();run.widgetIndex.Clear();return;}
        for(int i=0;i<run.widgets.Count;i++)
        {
            UIWidget widget=run.widgets[i] as UIWidget;
            if(restore && widget!=null && widget.material==run.material &&
                (replacement==null || !replacement.widgetIndex.ContainsKey(widget)))
            {
                UILabel label=widget as UILabel;
                widget.material=run.font && label!=null && label.font!=null ? label.font.material : run.source;
            }
        }
        if(run.material!=null && replacement==null)
        {
            // Hidden widgets do not enqueue their old material in native
            // RemoveWidget. Retire its draw now, just as an empty native Fill
            // does, before deferred material destruction can leave pink mesh.
            FontPanel owner=run.owner;
            if(owner!=null && owner.panel!=null)
            {
                List<UIDrawCall> draws=owner.panel.drawCalls;
                for(int i=draws.Count-1;i>=0;i--)
                {
                    UIDrawCall draw=draws[i];
                    if(draw==null || draw.material!=run.material)continue;
                    Renderer renderer=draw.GetComponent(typeof(Renderer)) as Renderer;
                    if(renderer!=null)owner.rendererOrders.Remove(renderer);
                    draws.RemoveAt(i);
                    UnityEngine.Object.DestroyImmediate(draw.gameObject);
                }
            }
            if(run.ownsMaterial)
            {
                HiDpiRunMaterials.Remove(run.material);
                UnityEngine.Object.Destroy(run.material);
            }
        }
        run.widgets.Clear();
        run.widgetIndex.Clear();
    }
    internal static UIWidget[] FontSortedWidgets(FontPanel state,List<UIWidget> widgets)
    {
        FontWidgetOrder[] items=new FontWidgetOrder[widgets.Count];int count=0;
        for(int i=0;i<widgets.Count;i++)
        {
            UIWidget widget=widgets[i];if(widget==null || widget.visibleFlag!=1)continue;
            int id=widget.GetInstanceID();
            if(!state.widgetOrder.ContainsKey(id))state.widgetOrder[id]=state.nextWidgetOrder++;
            FontWidgetOrder item=new FontWidgetOrder();item.widget=widget;
            item.depth=widget.depth;item.order=(int)state.widgetOrder[id];item.index=i;
            items[count++]=item;
        }
        // Keep the runtime self-contained: its import copies nested types but
        // does not import interface declarations or generic method instances.
        FontWidgetOrder[] buffer=new FontWidgetOrder[items.Length];
        for(int width=1;width<count;)
        {
            for(int start=0;start<count;)
            {
                int middle=Math.Min(start+width,count),end=Math.Min(middle+width,count);
                int left=start,right=middle;
                for(int target=start;target<end;target++)
                {
                    if(left<middle && (right>=end || FontCompareWidgetOrder(items[left],items[right])<=0))buffer[target]=items[left++];
                    else buffer[target]=items[right++];
                }
                start=end;
            }
            FontWidgetOrder[] swap=items;items=buffer;buffer=swap;
            if(width>count/2)break;
            width*=2;
        }
        UIWidget[] order=new UIWidget[count];
        for(int i=0;i<count;i++)order[i]=items[i].widget;
        return order;
    }
    internal static int FontCompareRuns(FontRun left,FontRun right)
    {
        // Camera rendering is independent. Within one camera preserve the
        // existing world-depth order, then the original widget depth/order.
        int cameras=(System.Object.ReferenceEquals(left.owner.camera,null)?0:left.owner.camera.GetInstanceID()).CompareTo(
            System.Object.ReferenceEquals(right.owner.camera,null)?0:right.owner.camera.GetInstanceID());
        if(cameras!=0) return cameras;
        if(Math.Abs(left.distance-right.distance)>0.0001f)
            return left.distance>right.distance ? -1 : 1;
        if(left.owner==right.owner) return left.sequence.CompareTo(right.sequence);
        int depths=left.depth.CompareTo(right.depth);
        return depths!=0 ? depths : left.owner.panel.GetInstanceID().CompareTo(right.owner.panel.GetInstanceID());
    }
    internal static void FontPrunePanels()
    {
        for(int p=HiDpiPanels.Count-1;p>=0;p--)
        {
            FontPanel panel=(FontPanel)HiDpiPanels[p];
            if(panel.panel==null)
            {
                FontRestoreOrder(panel);
                for(int r=0;r<panel.runs.Count;r++)FontReleaseRun((FontRun)panel.runs[r],false);
                HiDpiPanels.RemoveAt(p);HiDpiOrderDirty=true;continue;
            }
            bool active=panel.panel.enabled && panel.panel.gameObject.activeInHierarchy;
            if(active!=panel.active){panel.active=active;HiDpiOrderDirty=true;}
        }
    }
    internal static void FontSortDraws()
    {
        ArrayList ordered=HiDpiOrderedRuns;
        FontPrunePanels();
        if(HiDpiOrderDirty)
        {
        ordered.Clear();
        for(int p=0;p<HiDpiPanels.Count;p++)
        {
            FontPanel panel=(FontPanel)HiDpiPanels[p];
            if(!panel.active)continue;
            for(int r=0;r<panel.runs.Count;r++)ordered.Add(panel.runs[r]);
        }
        // Runs are few and normally already ordered; avoid delegate allocation.
        for(int i=1;i<ordered.Count;i++)
        {
            FontRun run=(FontRun)ordered[i];int j=i;
            while(j>0 && FontCompareRuns((FontRun)ordered[j-1],run)>0)
            {ordered[j]=ordered[j-1];j--;}
            ordered[j]=run;
        }
        for(int i=0;i<ordered.Count;i++)((FontRun)ordered[i]).order=Math.Min(32767,i+1);
        HiDpiOrderDirty=false;
        }
        for(int p=0;p<HiDpiPanels.Count;p++)FontApplyOrder((FontPanel)HiDpiPanels[p]);
    }
    internal static void FontApplyOrder(FontPanel panel)
    {
        List<UIDrawCall> draws=panel.panel.drawCalls;
        for(int d=0;d<draws.Count;d++)
        {
            UIDrawCall draw=draws[d];if(draw==null || draw.material==null)continue;
            FontRun run=panel.materials[draw.material] as FontRun;if(run==null)continue;
            Renderer renderer=draw.GetComponent(typeof(Renderer)) as Renderer;
            if(renderer!=null && renderer.sortingOrder!=run.order)
            {
                if(!panel.rendererOrders.ContainsKey(renderer))panel.rendererOrders[renderer]=renderer.sortingOrder;
                renderer.sortingOrder=run.order;
            }
        }
    }
    internal static void FontRestoreOrder(FontPanel panel)
    {
        foreach(DictionaryEntry item in panel.rendererOrders)
        {
            Renderer renderer=item.Key as Renderer;if(renderer!=null)renderer.sortingOrder=(int)item.Value;
        }
        panel.rendererOrders.Clear();
    }
    internal static long FontSourceStamp(Material material)
    {
        if(material==null)return 0;
        unchecked
        {
            Shader shader=material.shader;Texture texture=material.mainTexture;
            long value=shader==null?0:shader.GetInstanceID();
            value=value*397^(texture==null?0:texture.GetInstanceID());
            value=value*397^material.renderQueue;
            value=value*397^material.mainTextureOffset.GetHashCode();
            value=value*397^material.mainTextureScale.GetHashCode();
            if(material.HasProperty("_Color"))value=value*397^material.color.GetHashCode();
            return value;
        }
    }
    private static long FontSourceStampOnce(Material material,ref Material firstSource,ref long firstStamp,ref Material secondSource,ref long secondStamp,
        ref Material thirdSource,ref long thirdStamp,ref Material fourthSource,ref long fourthStamp)
    {
        if(material==null)return 0;
        if(System.Object.ReferenceEquals(material,firstSource))return firstStamp;
        if(System.Object.ReferenceEquals(material,secondSource))return secondStamp;
        if(System.Object.ReferenceEquals(material,thirdSource))return thirdStamp;
        if(System.Object.ReferenceEquals(material,fourthSource))return fourthStamp;
        long stamp=FontSourceStamp(material);
        if(System.Object.ReferenceEquals(firstSource,null)){firstSource=material;firstStamp=stamp;}
        else if(System.Object.ReferenceEquals(secondSource,null)){secondSource=material;secondStamp=stamp;}
        else if(System.Object.ReferenceEquals(thirdSource,null)){thirdSource=material;thirdStamp=stamp;}
        else if(System.Object.ReferenceEquals(fourthSource,null)){fourthSource=material;fourthStamp=stamp;}
        return stamp;
    }
    internal static bool FontShareMaterial(Material source)
    {
        Material target=HiDpiFontMaterial;
        if(source==null || target==null || source.shader==null || source.shader!=target.shader ||
            source.shader.name!="Unlit/Transparent Colored" || source.renderQueue!=target.renderQueue ||
            !source.mainTextureOffset.Equals(Vector2.zero) || !source.mainTextureScale.Equals(Vector2.one) ||
            !target.mainTextureOffset.Equals(Vector2.zero) || !target.mainTextureScale.Equals(Vector2.one))return false;
        bool sourceColor=source.HasProperty("_Color"),targetColor=target.HasProperty("_Color");
        return sourceColor==targetColor && (!sourceColor || source.color.Equals(target.color));
    }
    internal static long FontLayoutSignature(List<UIWidget> widgets,Camera camera)
    {
        long signature=widgets.Count;
        unchecked
        {
            if(camera!=null)
            {
                signature=signature*397^camera.GetInstanceID();
                signature=signature*397^camera.transform.position.GetHashCode();
                signature=signature*397^camera.transform.rotation.GetHashCode();
            }
            for(int i=0;i<widgets.Count;i++)
            {
                UIWidget widget=widgets[i];if(widget==null)continue;
                long item=widget.GetInstanceID();item=item*397^widget.visibleFlag;
                if(widget.visibleFlag==1)
                {
                    UILabel label=widget as UILabel;
                    Material binding=widget.material;
                    Material source=label!=null && label.font!=null ? label.font.material : FontOriginalMaterial(binding);
                    item=item*397^widget.depth;
                    item=item*397^(source==null?0:source.GetInstanceID());
                    item=item*397^(binding==null?0:binding.GetInstanceID());
                    float distance=camera==null ? -widget.cachedTransform.position.z : camera.WorldToScreenPoint(widget.cachedTransform.position).z;
                    item=item*397^distance.GetHashCode();
                }
                // Native material migration can reorder equal-depth widgets.
                // List order alone must not trigger migration again next frame.
                signature+=item;
            }
        }
        return signature;
    }

    public static void FontPreparePanel(UIPanel panel,List<UIWidget> widgets)
    {
        if(!HiDpiActive() || panel==null || widgets==null)return;
        FontPanel state=FontPanelFor(panel);
        bool first=!state.screen || state.viewportGeneration!=HiDpiViewportGeneration;
        FontRefreshPanelSources(state,widgets);
        state.screen=state.screenPrepare;
        if(!state.screen)return;
        if(first)FontRefreshPanelViewport(panel);
        else
        {
            FontRefreshViewport(false);
            if(state.viewportGeneration!=HiDpiViewportGeneration)
            {first=true;FontRefreshPanelViewport(panel);}
        }
        first|=state.viewportGeneration!=HiDpiViewportGeneration;
        // Binding can migrate an entry in the native widget list. Iterate a
        // stable copy before native UpdateWidgets evaluates visibility/fills.
        List<UILabel> pending=null;
        try
        {
            FontDrawBeginObservationBatch();
            try
            {
                for(int i=0;i<state.menuLabels.Count;i++)
                {
                    UILabel label=state.menuLabels[i];
                    if(label==null || !label.enabled || !label.gameObject.activeInHierarchy)continue;
                    if((!first && FontOwnMaterial(label.material) && FontLabelGlyphsReady(label)) ||
                        !FontSupported(label.font))continue;
                    if(pending==null)pending=new List<UILabel>();
                    pending.Add(label);
                }
            }
            finally { FontDrawEndObservationBatch(); }
            if(pending!=null)
            {
                for(int i=0;i<pending.Count;i++)
                {
                    UILabel label=pending[i];
                    if(first)label.MarkAsChanged();
                    if(FontBindLabel(label))FontPrepareLabelGlyphs(label);
                }
                // First fills consume one complete upload instead of applying
                // the shared atlas separately for each newly opened label.
                FontSyncTexture();
            }
        }
        catch(Exception error){FontFail(error);}
        state.viewportGeneration=HiDpiViewportGeneration;
    }

    // Called after native visibility and cached geometry are current. Consecutive
    // material runs distinct identities, so A / font / A stays three batches.
    // Native Fill, clipping, normals, visibility and drawcall teardown stay in use.
    public static void FontOrderPanel(UIPanel panel,List<UIWidget> widgets)
    {
        try
        {
            FontDrawFlush();
            if(!HiDpiActive() || panel==null || widgets==null)return;
            FontPanel state=FontPanelFor(panel);
            FontRefreshPanelSources(state,widgets);
            bool compatible=state.screenOrder;
            // World-map HUD uses Custom/HudShader with its own atlas/geometry.
            // Keep that native renderer outside the screen-space NGUI patch.
            state.screen=compatible;
            if(!compatible)
            {
                if(state.runs.Count>0)
                {
                    FontRestoreOrder(state);
                    for(int i=0;i<state.runs.Count;i++)FontReleaseRun((FontRun)state.runs[i]);
                    state.runs.Clear();state.materials.Clear();state.prepared=false;HiDpiOrderDirty=true;
                }
                return;
            }
            state.camera=FontCameraForLayer(panel.gameObject.layer);
            if(HiDpiFontDisabled)
            {
                FontRestoreOrder(state);
                for(int i=0;i<state.runs.Count;i++)FontReleaseRun((FontRun)state.runs[i]);
                if(state.runs.Count>0){state.runs.Clear();state.materials.Clear();state.prepared=false;HiDpiOrderDirty=true;FontSortDraws();}
                return;
            }
            // The native list, depths and transforms are the layout inputs.
            // Stable frames need no copy, sort, run allocation or reparenting.
            {
                // Runs may alternate the same original materials many times.
                // This validation pass only reads them. Discard observations
                // before migration, and poll again at every panel entry so
                // changes between Prepare/Order or two same-frame calls remain
                // visible. Four local source slots cover common alternating
                // runs without allocating a table or boxing stamps. Other
                // sources are read directly for this pass.
                Material provider=HiDpiFontMaterial,firstSource=null,secondSource=null,thirdSource=null,fourthSource=null;
                long providerStamp=FontSourceStamp(provider),firstStamp=0,secondStamp=0,thirdStamp=0,fourthStamp=0;
                if(state.sharedFontProvider!=HiDpiFontMaterial || state.sharedFontProviderStamp!=providerStamp)state.prepared=false;
                for(int i=0;i<state.runs.Count;i++)
                {
                    FontRun run=(FontRun)state.runs[i];
                    long stamp=System.Object.ReferenceEquals(run.source,provider) ? providerStamp :
                        FontSourceStampOnce(run.source,ref firstSource,ref firstStamp,ref secondSource,ref secondStamp,
                            ref thirdSource,ref thirdStamp,ref fourthSource,ref fourthStamp);
                    if(run.sourceStamp!=stamp)state.prepared=false;
                }
            }
            long signature=FontLayoutSignature(widgets,state.camera);
            if(state.prepared && signature==state.signature)return;
            HiDpiOrderBuilds++;
            state.signature=signature;state.prepared=true;
            UIWidget[] order=FontSortedWidgets(state,widgets);
            // Unique non-font materials retain their native identity and all
            // runtime property changes (notably graph/UITexture contents).
            Hashtable normalRuns=new Hashtable();Material lastSource=null;bool lastFont=false;float lastDistance=0;
            int segmentSequence=-1,segmentCount=0,sharedSequence=-1,sharedCount=0;
            bool segmentCompatible=false;
            for(int i=0;i<order.Length;i++)
            {
                UIWidget widget=order[i];UILabel label=widget as UILabel;
                bool font=label!=null && label.font!=null && FontReady(label.font);
                Material source=font ? label.font.material : FontOriginalMaterial(widget.material);
                if(source==null)continue;
                float distance=state.camera==null ? -widget.cachedTransform.position.z : state.camera.WorldToScreenPoint(widget.cachedTransform.position).z;
                bool newRun=lastSource!=source || lastFont!=font || Math.Abs(lastDistance-distance)>0.0001f;
                if(newRun)
                {
                    segmentSequence++;segmentCount=0;
                    segmentCompatible=font && FontShareMaterial(source);
                }
                segmentCount++;
                // Only the sorted visible list contributes. Retained hidden
                // bindings must not outweigh a currently larger visible run.
                if(segmentCompatible && segmentCount>sharedCount)
                {sharedCount=segmentCount;sharedSequence=segmentSequence;}
                if(!font && newRun)
                    normalRuns[source]=(normalRuns.ContainsKey(source)?(int)normalRuns[source]:0)+1;
                lastSource=source;lastFont=font;lastDistance=distance;
            }
            ArrayList next=new ArrayList();FontRun current=null;
            for(int i=0;i<order.Length;i++)
            {
                UIWidget widget=order[i];if(widget==null)continue;
                UILabel label=widget as UILabel;
                bool font=label!=null && label.font!=null && FontReady(label.font);
                Material source=font ? label.font.material : FontOriginalMaterial(widget.material);
                if(source==null)continue;
                float distance=state.camera==null ? -widget.cachedTransform.position.z :
                    state.camera.WorldToScreenPoint(widget.cachedTransform.position).z;
                if(current==null || current.source!=source || current.font!=font || Math.Abs(current.distance-distance)>0.0001f)
                {
                    int sequence=next.Count;
                    FontRun old=sequence<state.runs.Count ? state.runs[sequence] as FontRun : null;
                    long sourceStamp=FontSourceStamp(source);
                    bool sharedFont=font && sequence==sharedSequence && FontShareMaterial(source);
                    bool ownsMaterial=font ? !sharedFont : (int)normalRuns[source]>1;
                    if(old!=null && old.source==source && old.font==font && old.ownsMaterial==ownsMaterial &&
                        (!sharedFont || old.material==HiDpiFontMaterial) && old.sourceStamp==sourceStamp && Math.Abs(old.distance-distance)<=0.0001f)
                    {current=old;}
                    else
                    {
                        current=new FontRun();current.source=source;current.font=font;current.owner=state;
                        current.ownsMaterial=ownsMaterial;
                        current.sourceStamp=sourceStamp;
                        Material content=widget.material;
                        FontRun previous=content==null ? null : HiDpiRunMaterials[content] as FontRun;
                        if(previous!=null && previous.sourceStamp!=sourceStamp)content=source;
                        current.material=sharedFont ? HiDpiFontMaterial : ownsMaterial ? new Material(font ? source : content) : source;
                        if(ownsMaterial)
                        {
                            current.material.hideFlags=HideFlags.HideAndDontSave;
                            current.material.name="CIM2 HiDPI run "+source.name;
                            HiDpiRunMaterials[current.material]=current;
                        }
                    }
                    current.distance=distance;current.depth=widget.depth;current.sequence=sequence;
                    if(font)
                    {
                        current.material.mainTexture=HiDpiGlyphTexture;
                        current.material.mainTextureOffset=Vector2.zero;current.material.mainTextureScale=Vector2.one;
                    }
                    next.Add(current);
                }
                // Keep every binding until it is migrated or this material is
                // released, including widgets temporarily outside the clip.
                if(!current.widgetIndex.ContainsKey(widget))
                {current.widgets.Add(widget);current.widgetIndex[widget]=true;}
                if(widget.material!=current.material){widget.material=current.material;widget.MarkAsChanged();}
            }
            for(int i=0;i<state.runs.Count;i++)
            {
                FontRun run=(FontRun)state.runs[i];
                if(!next.Contains(run))
                {
                    FontRun replacement=null;
                    if(run.font && !run.ownsMaterial)
                        for(int j=0;j<next.Count;j++)
                        {
                            FontRun candidate=(FontRun)next[j];
                            if(candidate.material==run.material){replacement=candidate;break;}
                        }
                    FontReleaseRun(run,true,replacement);
                }
            }
            state.runs=next;
            state.sharedFontSequence=sharedSequence;
            state.sharedFontProvider=HiDpiFontMaterial;state.sharedFontProviderStamp=FontSourceStamp(HiDpiFontMaterial);
            state.materials.Clear();
            for(int i=0;i<next.Count;i++){FontRun run=(FontRun)next[i];state.materials[run.material]=run;}
            state.signature=FontLayoutSignature(widgets,state.camera);
            HiDpiOrderDirty=true;
            FontSortDraws();
        }
        catch(Exception error){if(!HiDpiFontDisabled)FontFail(error);}
    }
    public static void FontOrderDraws(UIPanel panel)
    {
        try
        {
            if(!HiDpiActive())return;
            if(HiDpiOrderFrame!=Time.frameCount){HiDpiOrderFrame=Time.frameCount;FontPrunePanels();}
            if(HiDpiOrderDirty)FontSortDraws();
            else if(panel!=null)FontApplyOrder(FontPanelFor(panel));
        }
        catch(Exception error){if(!HiDpiFontDisabled)FontFail(error);}
    }
}
