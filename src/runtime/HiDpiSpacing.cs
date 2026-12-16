using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    internal sealed class FontNaturalCache
    {
        internal BMFont bitmap;
        internal int pixels;
        internal bool hud;
        internal object ink;
        internal Dictionary<char,FontLayoutMetric> glyphs=new Dictionary<char,FontLayoutMetric>();
        internal float digitCell,westernBaseline;
        internal string warmedText;
    }
    internal sealed class FontTextContext
    {
        internal FontNaturalCache metrics;
        internal int size,lineHeight;
        internal float spacing;
        internal FontLayoutMetric Lookup(char ch){return FontNaturalMetric(metrics,ch);}
    }
    internal static Hashtable HiDpiNaturalFonts=new Hashtable();
    internal static bool HiDpiLayoutRefreshPending=true;
    internal static bool HiDpiLayoutRefreshing;
    internal static FontNaturalCache FontNaturalMetrics(BMFont bitmap,int pixels,bool hud)
    {
        Hashtable fonts=HiDpiNaturalFonts[bitmap] as Hashtable;
        if(fonts==null){fonts=new Hashtable();HiDpiNaturalFonts[bitmap]=fonts;}
        int key=pixels*2+(hud?1:0);
        FontNaturalCache use=fonts[key] as FontNaturalCache;
        object ink=HiDpiFontInk[bitmap];
        if(use==null || use.ink!=ink)
        {
            use=new FontNaturalCache();use.bitmap=bitmap;use.pixels=pixels;use.hud=hud;use.ink=ink;
            use.westernBaseline=FontWesternBaseline(bitmap,pixels,hud);
            fonts[key]=use;
        }
        return use;
    }
    internal static float FontNaturalDigitCell(FontNaturalCache use)
    {
        if(use.digitCell>0)return use.digitCell;
        float left=Single.MaxValue,right=Single.MinValue,advance=0;
        for(char ch='0';ch<='9';ch++)
        {
            if(use.bitmap.GetGlyph(ch)==null)continue;
            GlyphBitmap raster=GlyphVisualReference(ch,use.pixels);if(raster==null)continue;
            float scale=FontGlyphScale(use.bitmap,use.pixels,use.hud,ch);
            left=Math.Min(left,raster.left*scale);right=Math.Max(right,(raster.left+raster.width)*scale);
            advance=Math.Max(advance,raster.advance*scale);
        }
        use.digitCell=left!=Single.MaxValue ? Math.Max(advance,right-left+1) : Math.Max(1,use.bitmap.charSize*0.5f);
        return use.digitCell;
    }
    internal static FontLayoutMetric FontNaturalMetric(FontNaturalCache use,char ch)
    {
        FontLayoutMetric metric;
        if(use.glyphs.TryGetValue(ch,out metric))return metric;
        metric=new FontLayoutMetric();
        BMGlyph glyph=use.bitmap.GetGlyph(ch);
        if(glyph==null)return metric;
        metric.bounded=true;metric.budget=Math.Max(0,glyph.advance);
        if(glyph.width==0 && glyph.height==0 && glyph.advance==0)
        {
            // Serialized HUD tables contain empty slots (e.g. prefab "Label").
            // Keep native spacing, but never create ink that was not present.
            metric.valid=true;use.glyphs[ch]=metric;return metric;
        }
        if(use.hud && HudOriginalSymbol(ch))
        {
            metric.valid=true;metric.ink=true;metric.native=true;metric.advance=glyph.advance;metric.left=glyph.offsetX;metric.width=glyph.width;
        }
        else
        {
            GlyphBitmap raster=GlyphVisualReference(ch,use.pixels);
            if(raster==null)raster=GlyphVisualReference('?',use.pixels);
            if(raster==null)return metric;
            float scale=FontGlyphScale(use.bitmap,use.pixels,use.hud,ch);
            metric.valid=true;metric.ink=raster.width>0 && raster.height>0;
            metric.glyphScale=scale;
            metric.advance=Math.Max(0,raster.advance*scale);metric.left=raster.left*scale;metric.width=raster.width*scale;
            bool digit=ch>='0' && ch<='9';
            if(digit)
            {
                float cell=FontNaturalDigitCell(use);
                metric.advance=cell;
            }
            bool centered=digit || use.hud && ch=='/';
            if(centered)
                metric.left=(metric.advance-metric.width)*0.5f;
        }
        use.glyphs[ch]=metric;return metric;
    }
    internal static bool FontBindLabel(UILabel label)
    {
        if(!HiDpiActive() || label==null || label.font==null)return false;
        if(HudSupported(label.font.material))return HudReady(label.font);
        if(!FontReady(label.font))return false;
        if(!FontOwnMaterial(label.material))
        {
            FontWarmSource(label.font,FontLabelPixelsMenu(label,label.font));
            label.material=HiDpiFontMaterial;
            label.MarkAsChanged();HiDpiLayoutRefreshPending=true;
        }
        return true;
    }
    internal static bool FontCanLayoutLabel(UILabel label,UIFont source)
    {
        if(!HiDpiActive() || label==null || source==null || source.bmFont==null || source.size<=0)return false;
        if(label.font==null || !UIFont.CheckIfRelated(label.font,source))return false;
        if(!HudSupported(source.material) && HiDpiFontDisabled)return false;
        // Bind before any wrapping, measurement or drawing can cache bitmap
        // metrics. Newly opened windows use one provider from their first fill.
        return FontBindLabel(label);
    }
    internal static FontTextContext FontTextContextFor(UILabel label,UIFont source)
    {
        if(!FontCanLayoutLabel(label,source))return null;
        bool hud=HudSupported(source.material);
        FontTextContext context=new FontTextContext();
        context.metrics=FontNaturalMetrics(source.bmFont,FontLabelPixels(label),hud);
        context.size=source.size;context.lineHeight=source.size+source.verticalSpacing;context.spacing=source.horizontalSpacing;
        return context;
    }
    public static string FontWrapLabel(UIFont source,string text,float width,bool multiline,bool encoding,bool truncate,UILabel label)
    {
        try
        {
            // Selection titles reserve the space required by the full name
            // before the native word-truncation path can discard the remark.
            int previousWidth=label==null?0:label.lineWidth;
            string complete;
            if(FontCanLayoutLabel(label,source) && FontLineTitleWrap(label,source,text,encoding,out complete))return complete;
            if(label!=null && previousWidth!=label.lineWidth)
                width=label.lineWidth>0?label.lineWidth/label.cachedTransform.localScale.x:100000;
        }
        catch(Exception error){FontFail(error);HiDpiLayoutRefreshPending=true;}
        return source.WrapText(text,width,multiline,encoding,truncate);
    }
    public static Vector2 FontMeasureLabel(UIFont source,string text,bool encoding,UILabel label)
    {
        try
        {
            if(FontCanLayoutLabel(label,source))return FontNativeLabelMeasure(source,label,encoding);
        }
        catch(Exception error){FontFail(error);HiDpiLayoutRefreshPending=true;}
        return source.CalculatePrintedSize(text,encoding);
    }
    public static bool FontRelativeSize(UILabel label,out Vector2 size)
    {
        size=new Vector2();
        try
        {
            if(label==null || !FontCanLayoutLabel(label,label.font))return false;
            if(!HiDpiNativeLabelBounds.ContainsKey(label))FontTrackLabel(label);
            // Preserve the original getter's processed-text cache side effect.
            // Its empty/nonempty branch must not decide the outer rectangle.
            String.IsNullOrEmpty(label.processedText);
            size=FontNativeLabelRelativeSize(label.font,label,label.supportEncoding);
            return true;
        }
        catch(Exception error){FontFail(error);return false;}
    }
    public static void FontLabelPrint(UIFont source,string text,Color color,BetterList<Vector3> vertices,
        BetterList<Vector2> uvs,BetterList<Color> colors,bool encoding,UIFont.Alignment alignment,int lineWidth,UILabel label)
    {
        FontBindLabel(label);
        HiDpiFontCurrentLabel=label;
        if(!FontPrint(source,text,color,vertices,uvs,colors,encoding,alignment,lineWidth))
        {
            HiDpiFontCurrentLabel=null;
            source.Print(text,color,vertices,uvs,colors,encoding,alignment,lineWidth);
        }
    }
    internal static void FontNaturalQuad(FontTextContext context,char ch,CharacterInfo info,BMGlyph glyph,float glyphScale,float westernBaseline,
        float pen,int y,Color color,BetterList<Vector3> vertices,BetterList<Vector2> uvs,BetterList<Color> colors)
    {
        GlyphBitmap raster=GlyphVisualReference(ch,context.metrics.pixels);
        if(raster==null)raster=GlyphVisualReference('?',context.metrics.pixels);
        if(raster==null)return;
        FontLayoutMetric metric=FontNaturalMetric(context.metrics,ch);
        float baseOffset=FontNaturalBaseline(context,ch,raster,glyphScale,westernBaseline);
        // Cancel the old BM cell origin. Natural sidebearings and tabular digit
        // padding now use exactly the same float positions as Wrap and Measure.
        float inkLeft=metric.left;
        if(ch>='0'&&ch<='9'||context.metrics.hud&&ch=='/')
            inkLeft+=(metric.width-raster.width*glyphScale)*.5f;
        float x=pen+inkLeft-raster.left*glyphScale-(glyph.advance-info.width*glyphScale)*0.5f;
        FontQuad(info,glyph,context.size,glyphScale,baseOffset,x,y,color,vertices,uvs,colors);
    }
    internal static float FontNaturalBaseline(FontTextContext context,char ch,GlyphBitmap raster,float scale,float westernBaseline)
    {
        if(FontIdeograph(ch))return (context.size-raster.height*scale)*.5f+raster.top*scale;
        return GlyphUsesLatinFace(ch)?westernBaseline:context.metrics.bitmap.baseOffset;
    }
    internal static void FontRefreshLayoutOwners()
    {
        if(!HiDpiLayoutRefreshPending || HiDpiLayoutRefreshing)return;
        HiDpiLayoutRefreshPending=false;HiDpiLayoutRefreshing=true;
        const BindingFlags flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
        try
        {
            foreach(UnityEngine.Object value in Resources.FindObjectsOfTypeAll(typeof(UIInput)))
            {
                UIInput input=value as UIInput;
                if(input==null || !input.enabled || !input.gameObject.activeInHierarchy || input.label==null)continue;
                // Init keeps default/prefilled label text separate from mText.
                // Only an active editor or a real nonempty value owns a buffer
                // that can safely be replayed through UpdateLabel.
                string valueText=typeof(UIInput).GetField("mText",flags).GetValue(input) as string;
                if(input.selected || !String.IsNullOrEmpty(valueText))
                    typeof(UIInput).GetMethod("UpdateLabel",flags).Invoke(input,null);
                else input.label.MarkAsChanged();
            }
            foreach(UnityEngine.Object value in Resources.FindObjectsOfTypeAll(typeof(UITextList)))
            {
                UITextList list=value as UITextList;
                if(list==null || !list.enabled || !list.gameObject.activeInHierarchy || list.textLabel==null || list.textLabel.font==null)continue;
                FieldInfo paragraphs=typeof(UITextList).GetField("mParagraphs",flags),total=typeof(UITextList).GetField("mTotalLines",flags);
                IEnumerable items=paragraphs.GetValue(list) as IEnumerable;if(items==null)continue;
                float scale=list.textLabel.transform.localScale.y;if(scale<=0)continue;
                int count=0;
                foreach(object paragraph in items)
                {
                    Type type=paragraph.GetType();FieldInfo text=type.GetField("text",flags),lines=type.GetField("lines",flags);
                    string original=text.GetValue(paragraph) as string;
                    string wrapped=FontWrapLabel(list.textLabel.font,original,list.maxWidth/scale,true,true,false,list.textLabel);
                    string[] rebuilt=(wrapped??String.Empty).Split(new char[]{'\n'});
                    lines.SetValue(paragraph,rebuilt);count+=rebuilt.Length;
                }
                total.SetValue(list,count);typeof(UITextList).GetMethod("UpdateVisibleText",flags).Invoke(list,null);
            }
        }
        catch(Exception error){Debug.LogWarning("CIM2 HiDPI text cache refresh: "+error.GetType().Name);}
        finally{HiDpiLayoutRefreshing=false;}
    }
}
