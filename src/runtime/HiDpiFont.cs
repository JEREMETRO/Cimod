using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

// Original BM rectangles bound each glyph; native label sizes bound containers.
// GDI supplies proportional images and shared natural content metrics.
public static partial class CIM2HiDpiV1
{
    internal sealed class FontLabelUse
    {
        internal UILabel label;
        internal int pixels;
        internal string text;
        internal bool prepared;
        internal bool hud;
        internal UIFont preparedFont;
        internal int layoutVersion;
    }

    internal sealed class FontScaleUse
    {
        internal object ink;
        internal System.Collections.Hashtable values=new System.Collections.Hashtable();
    }
    internal static System.Collections.Hashtable HiDpiFontScales=new System.Collections.Hashtable();
    internal static float[] HiDpiFontFlowPens=new float[0],HiDpiFontFlowWidths=new float[0];
    internal static int HiDpiFontFlowFits;
    internal static float HiDpiFontFlowMinimum=1;
    internal static string HiDpiFontFlowTightest="";
    internal static Material HiDpiFontMaterial;
    internal static FontLabelUse[] HiDpiFontLabels=new FontLabelUse[128];
    internal static int HiDpiFontLabelCount;
    internal static System.Collections.Hashtable HiDpiFontLabelIndex=new System.Collections.Hashtable(FontLabelIdentityComparer.Instance);
    internal static UILabel HiDpiFontCurrentLabel;
    internal static bool HiDpiFontDisabled;
    internal static bool HiDpiFontDirty;
    internal static bool HiDpiFontScanned;
    internal static bool HiDpiFontWarmPending=true;
    internal static int HiDpiFontLastFrame=-1;
    internal static int HiDpiFontVersion;
    internal static int HiDpiFontMissing;
    internal static string HiDpiFontFirstMissing="";
    internal static int HiDpiFontPrinted;
    internal static string HiDpiFontFamily="Microsoft YaHei UI";
    internal static string HiDpiFontError="";
    internal static Color[] HiDpiFontColors=new Color[16];
    internal static System.Collections.Generic.List<Color> HiDpiSymbolColors=new System.Collections.Generic.List<Color>(16);

    public static string FontStatus()
    {
        return "family="+HiDpiFontFamily+" labels="+HiDpiFontLabelCount+" prints="+HiDpiFontPrinted+
            " rebuilds="+HiDpiFontVersion+" missing="+HiDpiFontMissing+" firstMissing="+HiDpiFontFirstMissing+
            " inkFonts="+HiDpiFontInk.Count+" calibratedFonts="+HiDpiFontScales.Count+" disabled="+HiDpiFontDisabled+" error="+HiDpiFontError+" runs="+HiDpiOrderedRuns.Count+" orderBuilds="+HiDpiOrderBuilds+
            " flowFits="+HiDpiFontFlowFits+" flowMinimum="+HiDpiFontFlowMinimum.ToString("0.000",System.Globalization.CultureInfo.InvariantCulture)+" flowTightest="+HiDpiFontFlowTightest+FontDrawStatus()+GlyphStatus()+HudStatus();
    }

    internal static int FontRasterSize(float pixels)
    {
        if (Single.IsNaN(pixels) || Single.IsInfinity(pixels) || pixels<=0) return 16;
        return (int)Math.Ceiling(Math.Max(4.0,Math.Min(256.0,(double)pixels)));
    }

    internal static void FontTextureRebuilt()
    {
        // Atlas growth/recycling invalidates normalized UVs. Do not mutate
        // panels or recurse into Print while the provider is changing its atlas.
        HiDpiFontDirty=true;
        HiDpiFontVersion++;
    }

    internal static void FontFail(Exception error)
    {
        FontLineTitleRestoreAll();
        HiDpiFontDisabled=true;
        HiDpiLayoutRefreshPending=true;
        HiDpiFontDirty=true;
        GlyphRelease();
        HiDpiFontError=error.GetType().Name+": "+error.Message;
        Debug.LogWarning("CIM2 HiDPI GDI font disabled: "+HiDpiFontError);
    }

    internal static string FontChooseFamily()
    {
        // Read availability rather than claiming a silently substituted family.
        Microsoft.Win32.RegistryKey key=null;
        try
        {
            key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Fonts",false);
            if (key!=null)
            {
                string[] names=key.GetValueNames();
                bool primary=false,secondary=false;
                for (int i=0;i<names.Length;i++)
                {
                    if (names[i].IndexOf("Microsoft YaHei UI",StringComparison.OrdinalIgnoreCase)>=0) primary=true;
                    if (names[i].IndexOf("Microsoft YaHei",StringComparison.OrdinalIgnoreCase)>=0) secondary=true;
                }
                if (primary) return "Microsoft YaHei UI";
                if (secondary) return "Microsoft YaHei";
                return "Arial";
            }
        }
        catch { /* Unity still gets the explicit preferred-family fallback list. */ }
        finally { if (key!=null) key.Close(); }
        return "Microsoft YaHei UI";
    }

    internal static bool FontSupported(UIFont source)
    {
        return FontKind(source)==1;
    }
    internal static bool FontSupportedMaterial(Material material)
    {
        return FontShaderName(material).StartsWith("Unlit/Transparent Colored",StringComparison.Ordinal);
    }

    internal static bool FontReady(UIFont source)
    {
        if (!HiDpiActive() || HiDpiFontDisabled || !FontSupported(source) || source.bmFont==null || source.size<=0) return false;
        try
        {
            bool newInk=!HiDpiFontInk.ContainsKey(source.bmFont);
            if(newInk)
                FontRememberInk(source,source.material.mainTexture,false);
            if (HiDpiGlyphTexture!=null && HiDpiFontMaterial!=null)
            {if(newInk)FontWarmSource(source,FontRasterSize(source.size*Scale()));return true;}
            GlyphInitialize();
            GlyphRequest("Aa0123456789\u4E2D\u6587?",32);
            if(!HiDpiDrawUploadPending)GlyphUpload();
            Shader shader=null;
            if (source.atlas!=null && source.atlas.spriteMaterial!=null) shader=source.atlas.spriteMaterial.shader;
            if (shader==null) shader=Shader.Find("Unlit/Transparent Colored");
            if (shader==null) throw new InvalidOperationException("NGUI transparent colored shader is unavailable");
            HiDpiFontMaterial=new Material(shader);
            HiDpiFontMaterial.name="CIM2 HiDPI "+HiDpiFontFamily;
            HiDpiFontMaterial.hideFlags=HideFlags.HideAndDontSave;
            HiDpiFontMaterial.mainTexture=HiDpiGlyphTexture;
            if(newInk)FontWarmSource(source,FontRasterSize(source.size*Scale()));
            Debug.Log("CIM2 HiDPI GDI font ready: "+HiDpiFontFamily+" face="+HiDpiGlyphFace+" shader="+shader.name+" normal weight");
            return true;
        }
        catch (Exception error) { FontFail(error); return false; }
    }

    internal static int FontLabelPixels(UILabel label)
    {
        UIFont source=label.font;
        if (source==null) return 16;
        if(HudSupported(source.material))return HudLabelPixels(label);
        return FontLabelPixelsMenu(label,source);
    }
    internal static int FontLabelPixelsMenu(UILabel label,UIFont source)
    {
        Camera camera=FontCameraForLayer(label.gameObject.layer);
        if (camera!=null)
        {
            Transform t=label.cachedTransform;
            Vector3 a=camera.WorldToScreenPoint(t.TransformPoint(Vector3.zero));
            FontDrawObserve(label,camera,a);
            Vector3 b=camera.WorldToScreenPoint(t.TransformPoint(Vector3.up));
            float dx=b.x-a.x,dy=b.y-a.y;
            float pixels=(float)Math.Sqrt((double)dx*dx+(double)dy*dy);
            if (pixels>0 && !Single.IsInfinity(pixels) && !Single.IsNaN(pixels)) return FontRasterSize(pixels);
        }
        if(camera==null)FontDrawObserve(label,null,Vector3.zero);
        return FontRasterSize(source.size*Scale());
    }

    internal static FontLabelUse FontTrackLabel(UILabel label)
    {
        FontLabelUse use=FontEnsureLabelTracked(label);
        use.hud=FontKind(label.font)==2;
        if(use.pixels<=0)
        {
            use.pixels=FontLabelPixels(label);
            use.text=label.processedText;
        }
        return use;
    }
    internal static FontLabelUse FontEnsureLabelTracked(UILabel label)
    {
        FontLabelUse use=HiDpiFontLabelIndex[label] as FontLabelUse;
        if(use!=null && System.Object.ReferenceEquals(use.label,label))return use;
        return FontRegisterLabel(label,0,null);
    }
    internal static FontLabelUse FontRegisterLabel(UILabel label,int pixels,string text)
    {
        if (HiDpiFontLabelCount==HiDpiFontLabels.Length)
        {
            FontLabelUse[] next=new FontLabelUse[HiDpiFontLabels.Length*2];
            Array.Copy(HiDpiFontLabels,next,HiDpiFontLabels.Length);
            HiDpiFontLabels=next;
        }
        FontLabelUse use=new FontLabelUse();
        use.label=label; use.pixels=pixels; use.text=text;
        HiDpiFontLabels[HiDpiFontLabelCount++]=use;
        HiDpiFontLabelIndex[label]=use;
        use.hud=FontKind(label.font)==2;
        return use;
    }

    public static UILabel.Effect FontTextEffect(UILabel label)
    {
        UILabel.Effect effect=label.effectStyle;
        if(effect==UILabel.Effect.Outline && HiDpiActive() &&
            (FontOwnMaterial(label.material) || HudOwnMaterial(label.material)))
            return UILabel.Effect.None;
        return effect;
    }

    public static void FontBeginLabel(UILabel label)
    {
        HiDpiFontCurrentLabel=null;
        if (!HiDpiActive() || label==null || label.font==null || (!FontSupported(label.font) && !HudSupported(label.font.material))) return;
        try { FontBindLabel(label);FontTrackLabel(label); }
        catch (Exception error) { FontFail(error); }
    }

    internal static void FontRestoreProviders()
    {
        FontLineTitleRestoreAll();
        foreach(FontPanel state in HiDpiPanels)
        {
            FontRestoreOrder(state);
            foreach(FontRun run in state.runs)FontReleaseRun(run);
            state.runs.Clear();state.materials.Clear();state.prepared=false;
        }
        HiDpiOrderedRuns.Clear();
        for(int i=0;i<HiDpiFontLabelCount;i++)
        {
            FontLabelUse use=HiDpiFontLabels[i];
            UILabel label=use.label;
            if(label!=null && label.font!=null)
            {
                if(label.material==HiDpiFontMaterial)label.material=label.font.material;
                label.MarkAsChanged();
            }
            use.prepared=false;use.layoutVersion=0;
        }
    }

    private static readonly FieldInfo HiDpiWarmLocaleField=typeof(Locale).GetField("m_currentLocaleDictionary",BindingFlags.Instance|BindingFlags.NonPublic);
    private static readonly FieldInfo HiDpiWarmLocaleInstance=typeof(Locale).BaseType.GetField("s_instance",BindingFlags.Static|BindingFlags.NonPublic);
    private static object HiDpiWarmLocale;
    private static string HiDpiWarmText;
    private static string HiDpiWarmCommon="";
    private static readonly string[] HiDpiWarmKeys=new string[]{"ID_DEFAULT","ID_OK","ID_CANCEL","UILABEL_OK","UILABEL_CANCEL","UILABEL_CancelButton","UILABEL_End time:","UILABEL_Interval:","UILABEL_Preferred vehicle size:","UILABEL_Start time:","UILABEL_Copy From:"};
    private static void FontWarmAppend(System.Text.StringBuilder text,bool[] added,string value,int limit)
    {
        if(value==null)return;
        foreach(char ch in value)if(ch>='!' && !Char.IsSurrogate(ch) && !added[ch] && text.Length<limit)
        {added[ch]=true;text.Append(ch);}
    }
    internal static string FontWarmText()
    {
        object dictionary=null;
        try
        {
            object locale=HiDpiWarmLocaleInstance==null ? null : HiDpiWarmLocaleInstance.GetValue(null);
            if(!System.Object.ReferenceEquals(locale,null) && HiDpiWarmLocaleField!=null)
                dictionary=HiDpiWarmLocaleField.GetValue(locale);
        }
        catch{}
        if(HiDpiWarmText!=null && System.Object.ReferenceEquals(dictionary,HiDpiWarmLocale))return HiDpiWarmText;
        IDictionary values=dictionary as IDictionary;
        bool[] commonAdded=new bool[65536];System.Text.StringBuilder common=new System.Text.StringBuilder();
        if(values!=null)
        {
            foreach(string key in HiDpiWarmKeys)FontWarmAppend(common,commonAdded,values[key] as string,128);
            foreach(DictionaryEntry entry in values)
            {
                string key=entry.Key as string;
                if(key!=null && (key.StartsWith("GUI_TIMETABLE",StringComparison.Ordinal) || key.StartsWith("GUI_WEEKDAY",StringComparison.Ordinal)))
                    FontWarmAppend(common,commonAdded,entry.Value as string,128);
            }
        }
        HiDpiWarmCommon=common.ToString();
        bool[] added=new bool[65536];System.Text.StringBuilder text=new System.Text.StringBuilder();
        for(char ch='!';ch<='~';ch++){added[ch]=true;text.Append(ch);}
        FontWarmAppend(text,added,HiDpiWarmCommon,512);
        if(values!=null)foreach(DictionaryEntry entry in values)
        {
            string key=entry.Key as string,value=entry.Value as string;
            if(key==null || value==null || !(key.StartsWith("GUI_TIMETABLE",StringComparison.Ordinal) ||
                key.StartsWith("GUI_WEEKDAY",StringComparison.Ordinal) || key.StartsWith("GUI_ITEM",StringComparison.Ordinal) ||
                key.StartsWith("GUI_BUTTON",StringComparison.Ordinal) || key.StartsWith("GUI_SETTINGS",StringComparison.Ordinal)))continue;
            FontWarmAppend(text,added,value,512);
        }
        HiDpiWarmLocale=dictionary;HiDpiWarmText=text.ToString();return HiDpiWarmText;
    }
    internal static void FontWarmMetrics(FontNaturalCache metrics)
    {
        string text=FontWarmText();if(metrics.warmedText==text)return;
        foreach(char ch in text)FontNaturalMetric(metrics,ch);
        metrics.warmedText=text;
    }
    internal static void FontWarmSource(UIFont source,int pixels)
    {
        // Warm CPU outlines/metrics only. Visible text owns GPU atlas entries.
        FontWarmMetrics(FontNaturalMetrics(source.bmFont,pixels,false));
        if(pixels<256)FontWarmMetrics(FontNaturalMetrics(source.bmFont,pixels+1,false));
    }

    internal static void FontPrepareLabelGlyphs(UILabel label)
    {
        UIFont source=label.font;
        if(source!=null && !HiDpiFontDisabled && FontSupported(source))
        {
            string text=label.processedText;
            int pixels=FontLabelPixelsMenu(label,source);
            FontLabelUse use=HiDpiFontLabelIndex[label] as FontLabelUse;
            if(use!=null && use.prepared && use.pixels!=pixels)
            {
                label.MarkAsChanged();
                text=label.processedText;
            }
            GlyphRequest(text,pixels);
            if(use==null)use=FontRegisterLabel(label,pixels,text);
            use.text=text;use.pixels=pixels;use.preparedFont=source;
            use.prepared=true;use.layoutVersion=1;
        }
    }

    internal static bool FontLabelGlyphsReady(UILabel label)
    {
        FontLabelUse use=HiDpiFontLabelIndex[label] as FontLabelUse;
        if(use==null || !use.prepared || use.layoutVersion!=1)return false;
        UIFont source=label.font;
        if(source==null)return false;
        return System.Object.ReferenceEquals(use.preparedFont,source) &&
            use.pixels==FontLabelPixelsMenu(label,source) && use.text==label.processedText;
    }

    internal static void FontSyncTexture()
    {
        if (HiDpiGlyphTexture==null || HiDpiFontMaterial==null) return;
        if(!HiDpiDrawUploadPending)GlyphUpload();
        Texture texture=HiDpiGlyphTexture;
        if (HiDpiFontMaterial.mainTexture==texture) return;
        HiDpiFontMaterial.mainTexture=texture;
        // Clipping/depth materials are copies retained by UIDrawCall. Update
        // those copies as well if Unity replaced the atlas texture object.
        UnityEngine.Object[] calls=Resources.FindObjectsOfTypeAll(typeof(UIDrawCall));
        for (int i=0;i<calls.Length;i++)
        {
            UIDrawCall draw=calls[i] as UIDrawCall;
            if (draw==null || !FontOwnMaterial(draw.material)) continue;
            Renderer renderer=draw.GetComponent(typeof(Renderer)) as Renderer;
            if (renderer==null) continue;
            Material[] materials=renderer.sharedMaterials;
            for (int j=0;j<materials.Length;j++) if (materials[j]!=null) materials[j].mainTexture=texture;
        }
    }

    public static void FontTick()
    {
        int frame=Time.frameCount;
        if (HiDpiFontLastFrame==frame) return;
        HiDpiFontLastFrame=frame;
        HiDpiFontCurrentLabel=null;
        try
        {
            HiDpiApplyPreference();
            WindowTick();
            FontRefreshViewport();
            HudTick();
            FontMemoryTick();
            if(!HiDpiActive()){FontRefreshLayoutOwners();return;}
            HiDpiGlyphCanRepack=true;
            if (!HiDpiFontDisabled && HiDpiGlyphResetRequested && HiDpiGlyphTexture!=null)
            {
                HiDpiGlyphRebuilding=true;
                GlyphReset();
                for (int i=0;i<HiDpiFontLabelCount;i++) HiDpiFontLabels[i].prepared=false;
            }
            else if(!HiDpiFontDisabled)FontDrawApplyGrowth();
            if (!HiDpiFontScanned)
            {
                HiDpiFontScanned=true;
                UnityEngine.Object[] labels=UnityEngine.Object.FindObjectsOfType(typeof(UILabel));
                for (int i=0;i<labels.Length;i++)
                {
                    UILabel label=labels[i] as UILabel;
                    if (label!=null && label.font!=null && (FontSupported(label.font) || HudSupported(label.font.material))) FontTrackLabel(label);
                }
            }
            UIFont readyFont=null;
            bool ready=false;
            bool warmFonts=HiDpiFontWarmPending;HiDpiFontWarmPending=false;
            FontDrawBeginObservationBatch();
            try
            {
                for (int i=HiDpiFontLabelCount-1;i>=0;i--)
                {
                    FontLabelUse use=HiDpiFontLabels[i];
                    // Native font/text setters dirty the widget and OnFill updates
                    // this classification before drawing. Only dead HUD references
                    // need periodic pruning between those events.
                    if(use.hud && frame%120!=0)continue;
                    UILabel label=use.label;
                    if (label==null)
                    {
                        if(!System.Object.ReferenceEquals(use.label,null))HiDpiFontLabelIndex.Remove(use.label);
                        FontForgetNativeLabel(label);
                        HiDpiFontLabels[i]=HiDpiFontLabels[--HiDpiFontLabelCount];
                        HiDpiFontLabels[HiDpiFontLabelCount]=null;
                        continue;
                    }
                    // HUD OnFill prepares its current text before emitting glyphs.
                    // Viewport/atlas changes already mark those widgets dirty.
                    UIFont font=label.font;
                    int kind=FontKind(font);
                    use.hud=kind==2;
                    if(use.hud)continue;
                    if (!label.enabled || !label.gameObject.activeInHierarchy || font==null || label.visibleFlag!=1) continue;
                    if(kind!=1)continue;
                    // This loop is synchronous; assigning label materials does not
                    // change the shared font. Check each consecutive font once.
                    if(!System.Object.ReferenceEquals(font,readyFont))
                    {readyFont=font;ready=FontReady(font);}
                    ready=ready && !HiDpiFontDisabled;
                    Material target=ready ? HiDpiFontMaterial : font.material;
                    if (!(ready && FontOwnMaterial(label.material)) && label.material!=target) { label.material=target; label.MarkAsChanged();HiDpiLayoutRefreshPending=true; }
                    if (!ready) continue;
                    int pixels=FontLabelPixelsMenu(label,font);
                    if(warmFonts)FontWarmSource(font,pixels);
                    bool changed=pixels!=use.pixels || use.layoutVersion!=1;
                    if (changed) { use.pixels=pixels;use.layoutVersion=1;label.MarkAsChanged();HiDpiLayoutRefreshPending=true; }
                    string text=label.processedText;
                    if (!use.prepared || changed || text!=use.text || !System.Object.ReferenceEquals(use.preparedFont,font))
                    {
                        use.text=text; use.prepared=true;use.preparedFont=font;
                        // Atlas entries stay valid until reset, so stable labels need no
                        // per-frame character requests or native rasterization.
                        GlyphRequest(use.text,use.pixels);
                    }
                }
            }
            finally { FontDrawEndObservationBatch(); }
            FontSyncTexture();
            if (HiDpiFontDirty)
            {
                HiDpiFontDirty=false;
                for (int i=0;i<HiDpiFontLabelCount;i++)
                {
                    UILabel label=HiDpiFontLabels[i].label;
                    if (label!=null && label.enabled && label.gameObject.activeInHierarchy) label.MarkAsChanged();
                }
            }
            FontRefreshLayoutOwners();
        }
        catch (Exception error) { if (!HiDpiFontDisabled) FontFail(error); }
        finally { HiDpiGlyphCanRepack=false; HiDpiGlyphRebuilding=false; }
    }

    internal static int FontColorToken(string text,int index,Color[] colors,ref int count)
    {
        HiDpiSymbolColors.Clear();
        for(int i=0;i<count;i++)HiDpiSymbolColors.Add(colors[i]);
        int consumed=NGUITools.ParseSymbol(text,index,HiDpiSymbolColors);
        if(consumed>0)
        {
            count=HiDpiSymbolColors.Count;
            for(int i=0;i<count;i++)colors[i]=HiDpiSymbolColors[i];
        }
        return consumed;
    }

    internal static void FontAlign(BetterList<Vector3> vertices,int start,UIFont.Alignment alignment,float x,int width,int size)
    {
        if ((int)alignment==0 || size<=0) return;
        float offset=(width-x)*((int)alignment==2 ? 1 : 0.5f);
        offset=Math.Max(0,offset)/size;
        for (int i=start;i<vertices.size;i++) { Vector3 v=vertices.buffer[i]; v.x+=offset; vertices.buffer[i]=v; }
    }

    internal static bool FontCjk(char ch)
    {
        return (ch>=0x2E80 && ch<=0xA4CF) || (ch>=0xAC00 && ch<=0xD7AF) ||
            (ch>=0xF900 && ch<=0xFAFF) || (ch>=0xFF01 && ch<=0xFF60) || (ch>=0xFFE0 && ch<=0xFFEE);
    }
    internal static bool FontIdeograph(char ch)
    {
        return (ch>=0x3400 && ch<=0x9FFF) || (ch>=0xF900 && ch<=0xFAFF);
    }
    internal static void FontGlyphRow(BMFont bitmap,BMGlyph glyph,out float top,out float height)
    {
        // Leave one logical pixel on each edge for grayscale filtering.
        top=Math.Max(1f,glyph.offsetY);
        float bottom=Math.Min(bitmap.charSize-1f,glyph.offsetY+glyph.height);
        height=bottom-top;
        if(height<=0){top=glyph.offsetY;height=glyph.height;}
    }
    internal static float FontGlyphScale(BMFont bitmap,int pixels)
    {
        return FontGlyphScaleGroup(bitmap,pixels,0);
    }
    internal static float FontGlyphScale(BMFont bitmap,int pixels,bool outlined)
    {
        return FontGlyphScaleGroup(bitmap,pixels,outlined ? 2 : 0);
    }
    internal static float FontGlyphScale(BMFont bitmap,int pixels,bool outlined,char ch)
    {
        // A font size belongs to the run, never to each old bitmap cell.
        return FontGlyphScaleGroup(bitmap,pixels,outlined ? 2 : (FontCjk(ch) ? 1 : 0));
    }
    internal static float FontGlyphScaleGroup(BMFont bitmap,int pixels,int group)
    {
        object ink=HiDpiFontInk[bitmap];
        FontScaleUse use=HiDpiFontScales[bitmap] as FontScaleUse;
        if(use==null || use.ink!=ink)
        {
            use=new FontScaleUse();use.ink=ink;HiDpiFontScales[bitmap]=use;
        }
        int key=group*512+pixels;
        if(use.values.ContainsKey(key))return (float)use.values[key];
        string references=group==1 ? "\u4E2D\u6C49" : "0HM";
        float scale=Single.MaxValue;string limiting="fallback";
        for(int i=0;i<references.Length;i++)
        {
            BMGlyph source=bitmap.GetGlyph(references[i]);
            if(source==null || source.width<=0 || source.height<=0)continue;
            Rect core=FontInkRect(bitmap,references[i],source);
            if(core.width<=1 || core.height<=2)continue;
            GlyphBitmap raster=GlyphVisualReference(references[i],pixels);
            if(raster==null || raster.width<=0 || raster.height<=0)continue;
            if(group!=1)
            {
                // Give the Western cap a little room beside the ideographs.
                // Individual wide outlines keep this same size; line flow
                // resolves their spacing instead of shrinking that character.
                scale=(core.height-0.5f)/raster.height;
                limiting="U+"+((int)references[i]).ToString("X4")+" height="+core.height;
                break;
            }
            float candidate=Math.Min(core.width/raster.width,core.height/raster.height);
            if(candidate<scale){scale=candidate;limiting="U+"+((int)references[i]).ToString("X4")+" core="+core.width+"x"+core.height;}
        }
        if(scale==Single.MaxValue || scale<=0)
        {
            GlyphFontUse font=GlyphGetFont(pixels);
            scale=(float)bitmap.charSize/Math.Max(1,font.ascent+font.descent);
        }
        use.values[key]=scale;
        if(HiDpiFontScanned)Debug.Log("CIM2 HiDPI ink calibration: size="+bitmap.charSize+" pixels="+pixels+" group="+group+" scale="+scale+" limit="+limiting);
        return scale;
    }

    internal static float FontWesternBaseline(BMFont bitmap,int pixels,bool hud)
    {
        BMGlyph zero=bitmap.GetGlyph('0');
        if(zero==null || zero.height<=2)return bitmap.baseOffset;
        GlyphBitmap raster=GlyphVisualReference('0',pixels);
        if(raster==null)return bitmap.baseOffset;
        float scale=FontGlyphScale(bitmap,pixels,hud);
        return bitmap.charSize*0.5f+(raster.top-raster.height*0.5f)*scale;
    }

    internal static void FontQuad(CharacterInfo info,BMGlyph glyph,int size,float glyphScale,float baseOffset,float x,int y,
        Color color,BetterList<Vector3> vertices,BetterList<Vector2> uvs,BetterList<Color> colors)
    {
        float inv=1.0f/size;
        // Keep the GDI cell centered on the original advance, but never fit
        // only X to that advance. One shared scale preserves the real outline.
        float origin=x+(glyph.advance-info.width*glyphScale)*0.5f;
        float left=(origin+info.vert.x*glyphScale)*inv;
        float right=(origin+(info.vert.x+info.vert.width)*glyphScale)*inv;
        float top=(-(y+baseOffset)+info.vert.y*glyphScale)*inv;
        float bottom=(-(y+baseOffset)+(info.vert.y+info.vert.height)*glyphScale)*inv;
        vertices.Add(new Vector3(right,top,0)); vertices.Add(new Vector3(right,bottom,0));
        vertices.Add(new Vector3(left,bottom,0)); vertices.Add(new Vector3(left,top,0));
        float u=info.uv.x,v=info.uv.y,ur=u+info.uv.width,vt=v+info.uv.height;
        // Unity's legacy flipped UV contract swaps the off-diagonal corners.
        uvs.Add(new Vector2(ur,vt));
        uvs.Add(info.flipped ? new Vector2(u,vt) : new Vector2(ur,v));
        uvs.Add(new Vector2(u,v));
        uvs.Add(info.flipped ? new Vector2(ur,v) : new Vector2(u,vt));
        colors.Add(color); colors.Add(color); colors.Add(color); colors.Add(color);
    }

    internal static float FontFlowPrepare(FontTextContext context,string text,bool encoding,int width,out float verticalOffset)
    {
        if(HiDpiFontFlowPens.Length<text.Length+1)
        {
            int capacity=Math.Max(text.Length+1,Math.Min(65536,HiDpiFontFlowPens.Length*2+16));
            HiDpiFontFlowPens=new float[capacity];HiDpiFontFlowWidths=new float[capacity];
        }
        float scale=FontFlowPlan(text,encoding,context.size,context.spacing,width,context.Lookup,HiDpiFontFlowPens,HiDpiFontFlowWidths);
        float top=Single.MaxValue,bottom=Single.MinValue;bool multipleLines=false;
        for(int i=0;i<text.Length;i++)
        {
            int token=FontLayoutTokenLength(text,i,encoding);if(token>0){i+=token-1;continue;}
            char ch=text[i];if(ch=='\n')multipleLines=true;if(ch<32)continue;
            FontLayoutMetric metric=context.Lookup(ch);if(!metric.valid||!metric.ink)continue;
            BMGlyph glyph=context.metrics.bitmap.GetGlyph(ch);
            float a,b;
            if(metric.native){a=glyph.offsetY;b=a+glyph.height;}
            else
            {
                GlyphBitmap raster=GlyphVisualReference(ch,context.metrics.pixels);
                if(raster==null)raster=GlyphVisualReference('?',context.metrics.pixels);
                if(raster==null)continue;
                a=FontNaturalBaseline(context,ch,raster,metric.glyphScale,context.metrics.westernBaseline)-raster.top*metric.glyphScale;
                b=a+raster.height*metric.glyphScale;
            }
            top=Math.Min(top,a);bottom=Math.Max(bottom,b);
        }
        verticalOffset=0;
        if(bottom>top)
        {
            float available=Math.Max(1,multipleLines?Math.Min(context.size,context.lineHeight):context.size);
            scale=Math.Min(scale,available/(bottom-top));
            // Preserve the shared font baseline for legal punctuation and
            // changing values. Only move a whole label when support clips.
            verticalOffset=context.size*.5f*(1-scale);
            if(top*scale+verticalOffset<0)verticalOffset=-top*scale;
            if(bottom*scale+verticalOffset>context.size)verticalOffset=context.size-bottom*scale;
        }
        return scale;
    }
    internal static void FontFlowQuad(BetterList<Vector3> vertices,int first,float scale,float offset,int row,int size)
    {
        float rowY=(float)row/size,dy=offset/size;
        for(int j=first;j<vertices.size;j++)
        {
            Vector3 v=vertices.buffer[j];
            vertices.buffer[j]=new Vector3(v.x*scale,(v.y+rowY)*scale-rowY-dy,v.z);
        }
    }
    internal static void FontFinishFlowLine(UILabel label,BetterList<Vector3> vertices,int first,UIFont.Alignment alignment,
        float visualWidth,float nativeWidth,int width,int row,int size)
    {
        FontAlign(vertices,first,alignment,visualWidth,width,size);
        float allocated=width>0?width:Math.Max(visualWidth,nativeWidth+size*.125f);
        float margin=size*.0625f;
        FontDrawLineBounds(label,vertices,first,vertices.size,
            new Rect(-margin/size,-(float)(row+size)/size,(allocated+2*margin)/size,1));
    }
    public static bool FontPrint(UIFont source,string text,Color color,BetterList<Vector3> vertices,
        BetterList<Vector2> uvs,BetterList<Color> colors,bool encoding,UIFont.Alignment alignment,int lineWidth)
    {
        UILabel label=HiDpiFontCurrentLabel;
        HiDpiFontCurrentLabel=null; // A label context is consumed once, including early exits.
        // Only UILabel's own material is rebound before layout. Direct Print calls,
        // including a replacement font reached by the original Print, continue
        // to use their original bitmap material and must keep its bitmap UVs.
        if (label==null || !HiDpiActive()) return false;
        bool hud=source!=null && HudSupported(source.material);
        if(hud)
        {
            if(!HudReady(source)){HudRecordPrint(label,false);return false;}
        }
        else if (!FontReady(source))
        {
            // After one Print disables the font, other labels may still carry
            // the dynamic material until the next Tick restores the bitmap.
            return FontOwnMaterial(label.material);
        }
        if (!UIFont.CheckIfRelated(label.font,source)) return false;
        // Unsupported or disabled providers keep bitmap Print and material
        // together; only a bound label can emit the replacement glyph UVs.
        if (!hud && !FontOwnMaterial(label.material)) return false;
        if (String.IsNullOrEmpty(text)){if(hud)HudRecordPrint(label,true);return true;}
        int startV=vertices.size,startU=uvs.size,startC=colors.size;
        FontDrawBegin(label,hud);
        try
        {
            FontTextContext context=FontTextContextFor(label,source);
            if(context==null)return false;
            BMFont bitmap=source.bmFont;
            int size=context.size,pixels=context.metrics.pixels;
            if(hud)
            {
                HudPrepareLabel(label);
                if(HudUseNativePrint(source)){HudRecordPrint(label,false);return false;}
            }
            else{GlyphRequest(text,pixels);FontSyncTexture();}
            if (HiDpiFontColors.Length<text.Length+1) HiDpiFontColors=new Color[text.Length+1];
            int count=1;HiDpiFontColors[0]=color;
            float verticalOffset;
            float flowScale=FontFlowPrepare(context,text,encoding,lineWidth,out verticalOffset);
            if(flowScale<.9999f)HiDpiFontFlowFits++;
            if(flowScale<HiDpiFontFlowMinimum-.0001f)
            {
                HiDpiFontFlowMinimum=flowScale;
                HiDpiFontFlowTightest="size="+size+",width="+lineWidth+",text="+(text.Length>64?text.Substring(0,64):text).Replace('\n','|');
            }
            int y=0,lineStart=vertices.size;float nativeLineWidth=0;
            for(int i=0;i<text.Length;i++)
            {
                char ch=text[i];
                if(ch=='\n')
                {
                    FontFinishFlowLine(label,vertices,lineStart,alignment,HiDpiFontFlowWidths[i]*flowScale,nativeLineWidth,lineWidth,y,size);
                    lineStart=vertices.size;nativeLineWidth=0;y+=context.lineHeight;continue;
                }
                int token=FontLayoutTokenLength(text,i,encoding);
                if(token>0)
                {
                    FontColorToken(text,i,HiDpiFontColors,ref count);color=HiDpiFontColors[count-1];
                    if(hud)color=HudRouteColor(text,i,color);
                    i+=token-1;continue;
                }
                if(ch<32 && ch!='\t')continue;
                int repeats=ch=='\t'?4:1;if(ch=='\t')ch=' ';
                for(int repetition=0;repetition<repeats;repetition++)
                {
                    FontLayoutMetric metric=context.Lookup(ch);
                    if(!metric.valid)continue;
                    nativeLineWidth+=Math.Max(0,metric.budget+context.spacing);
                    float x=HiDpiFontFlowPens[i];
                    if(!metric.ink)continue;
                    BMGlyph glyph=bitmap.GetGlyph(ch);
                    int symbolStart=vertices.size;
                    if(hud && HudPrintSymbol(source,ch,glyph,x,y,color,vertices,uvs,colors))
                    {FontFlowQuad(vertices,symbolStart,flowScale,verticalOffset,y,size);continue;}
                    CharacterInfo info;
                    bool available=hud ? HudGlyphInfo(source,ch,pixels,out info) : GlyphInfo(ch,pixels,out info);
                    if(!available)
                    {
                        if(hud&&HudUseNativePrint(source))
                        {
                            vertices.size=startV;uvs.size=startU;colors.size=startC;
                            HudRecordPrint(label,false);return false;
                        }
                        if(!HiDpiGlyphResetRequested)HiDpiFontMissing++;
                        if(!HiDpiGlyphResetRequested && HiDpiFontFirstMissing.Length==0)
                        {
                            HiDpiFontFirstMissing="U+"+((int)ch).ToString("X4");
                            Debug.LogWarning("CIM2 HiDPI OS font has no glyph for "+HiDpiFontFirstMissing+"; using ?");
                        }
                        available=hud ? HudGlyphInfo(source,'?',pixels,out info) : GlyphInfo('?',pixels,out info);
                    }
                    if(available)
                    {
                        int first=vertices.size;
                        FontNaturalQuad(context,ch,info,glyph,metric.glyphScale,context.metrics.westernBaseline,x,y,color,vertices,uvs,colors);
                        FontFlowQuad(vertices,first,flowScale,verticalOffset,y,size);
                        if(!hud && glyph!=null && vertices.size==first+4)
                        {
                            Vector3 lt=vertices.buffer[first+3],rb=vertices.buffer[first+1];
                            float margin=.125f/size;
                            FontDrawRemember(label,ch,pixels,first,vertices.buffer[first+3],
                                new Rect(lt.x-margin,rb.y-margin,rb.x-lt.x+2*margin,lt.y-rb.y+2*margin));
                        }
                    }
                }
            }
            FontFinishFlowLine(label,vertices,lineStart,alignment,HiDpiFontFlowWidths[text.Length]*flowScale,nativeLineWidth,lineWidth,y,size);
            if(hud)HudRecordPrint(label,true);
            HiDpiFontPrinted++;
            return true;
        }
        catch (Exception error)
        {
            vertices.size=startV; uvs.size=startU; colors.size=startC;
            if(hud)
            {
                HudFail(HudAtlas(source.material),error);
                HudRecordPrint(label,false);
                return false; // Native whole-label UVs are remapped against the published original region.
            }
            FontFail(error);
            // Do not render bitmap UVs against the dynamic atlas for this one
            // frame. Tick restores every tracked label's original material.
            return true;
        }
    }
}
