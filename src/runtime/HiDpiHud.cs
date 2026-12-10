using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Map HUD keeps its original material identity and native panel batching.
// Its shader consumes red as additive light, blue as tint, alpha as coverage.
public static partial class CIM2HiDpiV1
{
    internal sealed class HudAtlasUse
    {
        internal Material material;
        internal UIFont pendingFont;
        internal BMFont bitmap;
        internal Texture original;
        internal Texture2D texture;
        internal int width,height,side,x,y,row,fontSize;
        internal int pendingFrame;
        internal bool active,disabled,pendingFailure,dirty,pendingActivation;
        internal string error="";
        internal Dictionary<int,HudGlyphUse> glyphs=new Dictionary<int,HudGlyphUse>();
    }
    internal sealed class HudGlyphUse
    {
        internal GlyphBitmap bitmap;
        internal int x,y;
        internal bool uploaded;
    }
    internal sealed class HudLabelUse
    {
        internal UILabel label;
        internal int pixels;
        internal string text;
        internal bool dynamicGlyphs;
    }
    internal sealed class HudOriginalPixels
    {
        internal Texture source;
        internal int width,height;
        internal Color32[] pixels;
    }
    internal static Hashtable HiDpiHudAtlases=new Hashtable();
    internal static Hashtable HiDpiHudLabels=new Hashtable(FontLabelIdentityComparer.Instance);
    internal static Hashtable HiDpiHudOriginals=new Hashtable();
    internal static int HiDpiHudFrame=-1;
    internal static int HiDpiHudUploads;
    internal static int HiDpiHudScaleFrame=-1;
    internal static float HiDpiHudScale=1;

    public static bool HudSupported(Material material)
    {
        return FontShaderName(material)=="Custom/HudShader";
    }
    internal static Color HudRouteColor(string text,int index,Color color)
    {
        // The native vehicle prefix is gray. With outline-free glyphs it needs
        // a lighter foreground on the colored vehicle background.
        if(index==0 && text!=null && text.StartsWith("[808080]",StringComparison.OrdinalIgnoreCase) &&
            text.IndexOf("[-]",8,StringComparison.Ordinal)>8)
            return new Color(0.9f,0.9f,0.9f,color.a);
        return color;
    }
    internal static HudAtlasUse HudAtlas(Material material)
    {
        return material==null ? null : HiDpiHudAtlases[material] as HudAtlasUse;
    }
    public static bool HudOwnMaterial(Material material)
    {
        HudAtlasUse use=HudAtlas(material);
        return use!=null && use.active;
    }
    public static float HudPixelScale(float original)
    {
        if(HiDpiHudScaleFrame!=Time.frameCount)
        {
            HiDpiHudScaleFrame=Time.frameCount;
            float scale=HudScale();
            HiDpiHudScale=Single.IsNaN(scale) || Single.IsInfinity(scale) || scale<=0 ? 1 : Math.Max(1,scale*11.0f/13.0f);
        }
        return original*HiDpiHudScale;
    }
    public static Vector3 HudScreenSize(Vector3 original)
    {
        return original*HudPixelScale(1);
    }
    internal static HudLabelUse HudTrack(UILabel label)
    {
        HudLabelUse use=HiDpiHudLabels[label] as HudLabelUse;
        if(use==null)
        {
            use=new HudLabelUse();use.label=label;
            HiDpiHudLabels[label]=use;
        }
        return use;
    }
    public static int HudLabelPixels(UILabel label)
    {
        if(label==null)return 16;
        HudTrack(label);
        float pixels=HudPixelScale(Math.Abs(label.cachedTransform.localScale.y));
        if(Single.IsNaN(pixels) || Single.IsInfinity(pixels) || pixels<=0)return 16;
        return (int)Math.Ceiling(Math.Max(4.0,Math.Min(256.0,pixels)));
    }
    // Call after Print has chosen its UV provider; a bitmap fallback uses false.
    public static void HudRecordPrint(UILabel label,bool dynamicGlyphs)
    {
        if(label!=null)HudTrack(label).dynamicGlyphs=dynamicGlyphs;
    }
    internal static void HudDirtyWidgets(Material material)
    {
        UnityEngine.Object[] widgets=Resources.FindObjectsOfTypeAll(typeof(UIWidget));
        for(int i=0;i<widgets.Length;i++)
        {
            UIWidget widget=widgets[i] as UIWidget;
            if(widget==null || widget.material!=material)continue;
            UILabel label=widget as UILabel;
            if(label!=null)HudTrack(label).dynamicGlyphs=false;
            widget.MarkAsChanged();
        }
    }
    internal static void HudSyncDrawTextures(HudAtlasUse use,Texture expectedOld,Texture target)
    {
        if(use.material==null || expectedOld==null)return;
        UnityEngine.Object[] calls=Resources.FindObjectsOfTypeAll(typeof(UIDrawCall));
        for(int i=0;i<calls.Length;i++)
        {
            UIDrawCall draw=calls[i] as UIDrawCall;
            if(draw==null || draw.material!=use.material)continue;
            Renderer renderer=draw.GetComponent(typeof(Renderer)) as Renderer;
            if(renderer==null)continue;
            Material[] materials=renderer.sharedMaterials;
            if(materials==null)continue;
            for(int j=0;j<materials.Length;j++)
                if(materials[j]!=null && materials[j].mainTexture==expectedOld)materials[j].mainTexture=target;
        }
    }
    private static void HudRememberOriginalSource(Texture texture)
    {
        if(texture==null || System.Object.ReferenceEquals(texture,HiDpiGlyphTexture))return;
        foreach(HudAtlasUse use in HiDpiHudAtlases.Values)
            if(System.Object.ReferenceEquals(texture,use.texture))return;
        if(!HiDpiHudOriginals.ContainsKey(texture))
        {
            HudOriginalPixels original=new HudOriginalPixels();original.source=texture;
            original.width=texture.width;original.height=texture.height;
            HiDpiHudOriginals[texture]=original;
        }
    }
    private static void HudValidateOriginalPixels(Color32[] pixels,int width,int height)
    {
        if(pixels==null || pixels.Length!=width*height)throw new InvalidOperationException("HUD source texture readback has an unexpected size");
        for(int i=0;i<pixels.Length;i++)if(pixels[i].a!=0)return;
        throw new InvalidOperationException("HUD source texture readback contains no visible pixels");
    }
    internal static Color32[] HudReadOriginal(Texture texture,int width,int height)
    {
        HudOriginalPixels original=texture==null ? null : HiDpiHudOriginals[texture] as HudOriginalPixels;
        if(original!=null && (original.width!=width || original.height!=height))
        {original.width=width;original.height=height;original.pixels=null;}
        Texture2D source=texture as Texture2D;
        if(source!=null)
        {
            Color32[] current=null;
            try{current=source.GetPixels32();}
            catch{ /* Imported HUD textures may be non-readable. */ }
            if(current!=null)
            {
                // Readable assets remain live: external pixel changes take
                // effect on the next activation rather than using a snapshot.
                if(original!=null){original.pixels=null;HudValidateOriginalPixels(current,width,height);}
                return current;
            }
        }
        if(original!=null && original.pixels!=null)return (Color32[])original.pixels.Clone();
        RenderTexture previous=RenderTexture.active;
        RenderTexture temporary=null;
        Texture2D readback=null;
        try
        {
            temporary=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGB32);
            if(temporary==null)throw new InvalidOperationException("HUD texture readback allocation failed");
            Graphics.Blit(texture,temporary);
            RenderTexture.active=temporary;
            // Unity 4.3 documents ReadPixels for ARGB32/RGB24 targets.
            readback=new Texture2D(width,height,TextureFormat.ARGB32,false);
            readback.hideFlags=HideFlags.HideAndDontSave;
            readback.ReadPixels(new Rect(0,0,width,height),0,0);
            Color32[] pixels=readback.GetPixels32();
            if(original!=null)
            {
                HudValidateOriginalPixels(pixels,width,height);
                original.pixels=(Color32[])pixels.Clone();
            }
            return pixels;
        }
        finally
        {
            RenderTexture.active=previous;
            if(temporary!=null)RenderTexture.ReleaseTemporary(temporary);
            if(readback!=null)UnityEngine.Object.Destroy(readback);
        }
    }
    internal static void HudUpload(HudAtlasUse use)
    {
        if(!use.dirty)return;
        use.texture.Apply(false,false);
        foreach(HudGlyphUse glyph in use.glyphs.Values)glyph.uploaded=true;
        use.dirty=false;HiDpiHudUploads++;
    }
    internal static void HudStart(HudAtlasUse use)
    {
        use.original=use.material.mainTexture;
        if(use.original==null)throw new InvalidOperationException("HUD source texture is absent");
        use.width=use.original.width;use.height=use.original.height;
        int limit=Math.Min(2048,SystemInfo.maxTextureSize);
        use.side=Math.Min(1024,limit);
        if(use.width+2>=use.side || use.height+260>=use.side)use.side=limit;
        if(use.width<=0 || use.height<=0 || use.width+2>=use.side || use.height+260>=use.side)
            throw new InvalidOperationException("HUD original texture leaves no bounded glyph area");
        Color32[] original=HudReadOriginal(use.original,use.width,use.height);
        HudValidateOriginalPixels(original,use.width,use.height);
        use.texture=new Texture2D(use.side,use.side,TextureFormat.RGBA32,false);
        use.texture.name="CIM2 HiDPI HUD composite atlas";
        use.texture.hideFlags=HideFlags.HideAndDontSave;
        use.texture.filterMode=FilterMode.Bilinear;
        use.texture.wrapMode=TextureWrapMode.Clamp;
        // The untouched source image sits at (1,1), with duplicated edge texels.
        // This keeps its clamp/bilinear behavior at the reserved rectangle edge.
        Color32[] canvas=new Color32[use.side*use.side];
        // Keep the glyph tint constant at transparent sampling boundaries.
        Color32 transparent=new Color32(0,0,255,0);
        for(int i=0;i<canvas.Length;i++)canvas[i]=transparent;
        for(int y=-1;y<=use.height;y++)for(int x=-1;x<=use.width;x++)
        {
            int sx=Math.Max(0,Math.Min(use.width-1,x));
            int sy=Math.Max(0,Math.Min(use.height-1,y));
            canvas[(y+1)*use.side+x+1]=original[sy*use.width+sx];
        }
        use.texture.SetPixels32(canvas);
        use.x=1;use.y=use.height+4;use.row=0;use.dirty=true;
        HudEntry(use,'?',16);
        HudUpload(use);
        // Publish only after the complete original region and fallback are valid.
        // No source atlas/font/glyph metadata or material state is replaced.
        use.material.mainTexture=use.texture;use.active=true;
        HudSyncDrawTextures(use,use.original,use.texture);
        HudDirtyWidgets(use.material);
        Debug.Log("CIM2 HiDPI HUD atlas: original="+use.width+"x"+use.height+" composite="+use.side+" shader="+use.material.shader.name);
    }
    public static bool HudReady(UIFont font)
    {
        if(!HiDpiActive() || font==null || font.bmFont==null || font.size<=0 || !HudSupported(font.material))return false;
        HudAtlasUse use=HudAtlas(font.material);
        if(use!=null)return use.active;
        use=new HudAtlasUse();use.material=font.material;use.fontSize=font.size;use.bitmap=font.bmFont;
        use.original=font.material.mainTexture;use.pendingFont=font;
        use.pendingActivation=true;use.pendingFrame=Time.frameCount;
        HiDpiHudAtlases[use.material]=use;
        // OnFill may run after another panel has submitted native UVs. Register
        // here, retaining the original texture until the next frame boundary.
        return false;
    }
    internal static HudGlyphUse HudEntry(HudAtlasUse use,char ch,int pixels)
    {
        pixels=GlyphAtlasRasterSize(ch,pixels);
        int key=(pixels<<16)|ch;
        HudGlyphUse entry;
        if(use.glyphs.TryGetValue(key,out entry) && entry!=null)return entry;
        if(use.pendingFailure)return null;
        entry=new HudGlyphUse();
        GlyphBitmap bitmap=GlyphVisualReference(ch,pixels);
        if(bitmap!=null)
        {
            entry.bitmap=bitmap;
            if(bitmap.width>0 && bitmap.height>0)
            {
                int width=bitmap.width,height=bitmap.height;
                if(use.x+width+1>use.side)
                {use.x=1;use.y+=use.row+2;use.row=0;}
                if(use.x+width+1>use.side || use.y+height+1>use.side)
                    throw new InvalidOperationException("HUD glyph atlas capacity exceeded (maximum 2048px)");
                entry.x=use.x;entry.y=use.y;
                Color[] image=new Color[width*height];
                for(int y=0;y<height;y++)for(int x=0;x<width;x++)
                {
                    image[(height-1-y)*width+x]=new Color(0,0,1,bitmap.alpha[y*width+x]/255.0f);
                }
                use.texture.SetPixels(entry.x,entry.y,width,height,image);
                use.x+=width+2;use.row=Math.Max(use.row,height);use.dirty=true;
            }
        }
        use.glyphs[key]=entry;
        return entry;
    }
    internal static void HudFail(HudAtlasUse use,Exception error)
    {
        if(use==null || use.pendingFailure)return;
        use.pendingFailure=true;use.error=error.GetType().Name+": "+error.Message;
        // Preserve this frame's texture and already-issued normalized UVs.
        // HudTick restores native geometry together at the next frame boundary.
        Debug.LogWarning("CIM2 HiDPI HUD restore pending: "+use.error);
    }
    internal static bool HudUseNativePrint(UIFont font)
    {
        HudAtlasUse use=font==null?null:HudAtlas(font.material);
        return use==null||!use.active||use.pendingFailure;
    }
    public static bool HudGlyphInfo(UIFont font,char ch,int pixels,out CharacterInfo info)
    {
        info=new CharacterInfo();
        HudAtlasUse use=font==null ? null : HudAtlas(font.material);
        if(use==null || !use.active || pixels<4 || pixels>256 || ch<32)return false;
        try
        {
            HudGlyphUse entry=HudEntry(use,ch,pixels);
            if(entry==null || entry.bitmap==null)return false;
            if(use.pendingFailure)
            {
                if(!entry.uploaded)return false;
            }
            else HudUpload(use);
            GlyphBitmap bitmap=entry.bitmap;
            info.index=ch;info.size=pixels;info.style=FontStyle.Normal;info.width=bitmap.advance;
            info.vert=new Rect(bitmap.left,bitmap.top,bitmap.width,-bitmap.height);
            info.uv=new Rect((float)entry.x/use.side,(float)entry.y/use.side,(float)bitmap.width/use.side,(float)bitmap.height/use.side);
            info.flipped=false;return true;
        }
        catch(Exception error){HudFail(use,error);return false;}
    }
    internal static bool HudOriginalSymbol(char ch)
    {
        // StopObject and TransportObject encode angry/annoyed faces as A/O.
        // These are drawings in the original HUD bitmap, not text letters.
        return ch=='A' || ch=='O';
    }
    public static bool HudPrintSymbol(UIFont font,char ch,BMGlyph glyph,float x,int y,Color color,
        BetterList<Vector3> vertices,BetterList<Vector2> uvs,BetterList<Color> colors)
    {
        HudAtlasUse use=font==null ? null : HudAtlas(font.material);
        if(!HudOriginalSymbol(ch) || use==null || !use.active || glyph==null || font.size<=0)return false;
        BMFont bitmap=font.bmFont;
        if(bitmap==null || bitmap.texWidth<=0 || bitmap.texHeight<=0)return false;
        float inv=1.0f/font.size;
        // Exactly the native Print geometry: bitmap offsets are measured from
        // the line top, with no system-font scale or cell-centering adjustment.
        float left=(x+glyph.offsetX)*inv,right=(x+glyph.offsetX+glyph.width)*inv;
        float top=-(y+glyph.offsetY)*inv,bottom=-(y+glyph.offsetY+glyph.height)*inv;
        vertices.Add(new Vector3(right,top,0));vertices.Add(new Vector3(right,bottom,0));
        vertices.Add(new Vector3(left,bottom,0));vertices.Add(new Vector3(left,top,0));
        Rect rect=font.uvRect;
        float u=rect.x+glyph.x*rect.width/bitmap.texWidth;
        float ur=u+glyph.width*rect.width/bitmap.texWidth;
        float vt=rect.y+rect.height-glyph.y*rect.height/bitmap.texHeight;
        float v=vt-glyph.height*rect.height/bitmap.texHeight;
        // Symbol quads share a Print with dynamic digits. Emit composite UVs
        // directly so HudRecordPrint(true) can protect the entire mixed label.
        u=(1+u*use.width)/use.side;ur=(1+ur*use.width)/use.side;
        v=(1+v*use.height)/use.side;vt=(1+vt*use.height)/use.side;
        uvs.Add(new Vector2(ur,vt));uvs.Add(new Vector2(ur,v));
        uvs.Add(new Vector2(u,v));uvs.Add(new Vector2(u,vt));
        colors.Add(color);colors.Add(color);colors.Add(color);colors.Add(color);
        return true;
    }
    public static void HudPrepareLabel(UILabel label)
    {
        if(label==null || label.font==null || !HudReady(label.font))return;
        HudAtlasUse atlas=HudAtlas(label.font.material);
        if(atlas.pendingFailure)return;
        HudLabelUse use=HudTrack(label);
        int pixels=HudLabelPixels(label);
        string text=label.processedText;
        if(use.pixels==pixels && use.text==text)return;
        try
        {
            HudEntry(atlas,'?',pixels);
            if(text!=null)for(int i=0;i<text.Length;i++)
                if(text[i]>=32 && text[i]!=' ' && !HudOriginalSymbol(text[i]) && label.font.bmFont.GetGlyph(text[i])!=null)HudEntry(atlas,text[i],pixels);
            HudUpload(atlas);
            use.pixels=pixels;use.text=text;
        }
        catch(Exception error){HudFail(atlas,error);}
    }
    // Postprocess UIWidget.get_mainTexture's return, including its cached mTex.
    // Rendering still uses the original material, whose texture is composite.
    public static Texture HudOriginalTexture(UIWidget widget,Texture native)
    {
        HudAtlasUse use=widget==null ? null : HudAtlas(widget.material);
        if(use==null)return native;
        return use.active ? use.original : use.material.mainTexture;
    }
    // UIFont.uvRect reads UIAtlas.texture directly when resolving its sprite;
    // it must normalize original pixel metadata against the original image.
    public static Texture HudOriginalAtlasTexture(UIAtlas atlas,Texture native)
    {
        HudAtlasUse use=atlas==null ? null : HudAtlas(atlas.spriteMaterial);
        if(use==null)return native;
        return use.active ? use.original : use.material.mainTexture;
    }
    public static int HudBufferStart(BetterList<Vector2> uvs)
    {
        return uvs==null ? 0 : uvs.size;
    }
    // Prefix saves the append offset; postfix remaps only newly copied bitmap UVs.
    // The widget's cached UIGeometry is never rewritten or repeatedly rescaled.
    public static void HudRemapBuffers(UIWidget widget,BetterList<Vector2> uvs,int start)
    {
        HudAtlasUse use=widget==null ? null : HudAtlas(widget.material);
        if(use==null || !use.active || uvs==null || start<0 || start>uvs.size)return;
        UILabel label=widget as UILabel;
        HudLabelUse text=label==null ? null : HiDpiHudLabels[label] as HudLabelUse;
        if(text!=null && text.dynamicGlyphs)return;
        float inv=1.0f/use.side;
        for(int i=start;i<uvs.size;i++)
        {
            Vector2 uv=uvs.buffer[i];
            uvs.buffer[i]=new Vector2((1+uv.x*use.width)*inv,(1+uv.y*use.height)*inv);
        }
    }
    internal static void HudStop(HudAtlasUse use)
    {
        use.active=false;use.disabled=true;use.pendingFailure=false;use.pendingActivation=false;use.pendingFont=null;
        if(use.material!=null && use.texture!=null)
        {
            if(use.material.mainTexture==use.texture)use.material.mainTexture=use.original;
            // Clipped/depth materials are retained by UIDrawCall across toggles.
            // Move only slots still using our retiring atlas before destroying it.
            HudSyncDrawTextures(use,use.texture,use.material.mainTexture);
        }
        if(use.material!=null)HudDirtyWidgets(use.material);
        if(use.texture!=null)UnityEngine.Object.Destroy(use.texture);
        use.texture=null;use.glyphs.Clear();use.dirty=false;
    }
    // Call once before native panels update, even when the screen font is disabled.
    public static void HudTick()
    {
        if(HiDpiHudFrame==Time.frameCount)return;
        HiDpiHudFrame=Time.frameCount;
        ArrayList deadMaterials=null;
        foreach(DictionaryEntry item in HiDpiHudAtlases)
        {
            HudAtlasUse use=(HudAtlasUse)item.Value;
            if(use.material==null)
            {
                // Unity's destroyed-object comparison is intentional here.
                // Release the helper-owned GPU texture, never the game asset.
                HudStop(use);
                if(deadMaterials==null)deadMaterials=new ArrayList();
                deadMaterials.Add(item.Key);continue;
            }
            if(use.pendingActivation && use.pendingFrame!=Time.frameCount)
            {
                try
                {
                    if(!HiDpiActive()){HudStop(use);continue;}
                    UIFont font=use.pendingFont;
                    if(use.material.mainTexture!=use.original)
                        throw new InvalidOperationException("HUD source changed before frame-boundary activation");
                    if(font==null || font.material!=use.material)
                    {
                        // Nothing was published. A scene's expired/rebound font
                        // must not permanently disable a material reused later.
                        use.pendingActivation=false;use.pendingFont=null;
                        if(deadMaterials==null)deadMaterials=new ArrayList();
                        deadMaterials.Add(item.Key);continue;
                    }
                    HudRememberOriginalSource(use.original);
                    FontRememberInk(font,use.original,true);
                    HudStart(use);use.pendingActivation=false;use.pendingFont=null;
                }
                catch(Exception error)
                {
                    use.error=error.GetType().Name+": "+error.Message;
                    HudStop(use);Debug.LogWarning("CIM2 HiDPI HUD disabled: "+use.error);
                }
            }
            if(use.active && use.material.mainTexture!=use.texture)
                HudFail(use,new InvalidOperationException("HUD material texture was replaced externally"));
            if(use.pendingFailure)HudStop(use);
        }
        if(deadMaterials!=null)for(int i=0;i<deadMaterials.Count;i++)HiDpiHudAtlases.Remove(deadMaterials[i]);
        // Native dirty widgets call HudPrepareLabel during OnFill.
        // Prune scene references occasionally without allocating on stable frames.
        if(Time.frameCount%120!=0)return;
        ArrayList deadOriginals=new ArrayList();
        foreach(DictionaryEntry item in HiDpiHudOriginals)
            if(((HudOriginalPixels)item.Value).source==null)deadOriginals.Add(item.Key);
        for(int i=0;i<deadOriginals.Count;i++)HiDpiHudOriginals.Remove(deadOriginals[i]);
        ArrayList dead=new ArrayList();
        foreach(DictionaryEntry item in HiDpiHudLabels)
        {
            HudLabelUse use=(HudLabelUse)item.Value;UILabel label=use.label;
            if(label==null){dead.Add(item.Key);continue;}
        }
        for(int i=0;i<dead.Count;i++)HiDpiHudLabels.Remove(dead[i]);
    }
    // Call at a frame boundary before native geometry fills, or during teardown.
    public static void HudRestore()
    {
        foreach(HudAtlasUse use in HiDpiHudAtlases.Values)
            if(use.active || use.pendingActivation)HudStop(use);
    }
    internal static void HudResume()
    {
        // Preserve failure states. Retire only the atlases paused by the user.
        ArrayList paused=new ArrayList();
        foreach(DictionaryEntry entry in HiDpiHudAtlases)
        {
            HudAtlasUse use=(HudAtlasUse)entry.Value;
            if(!use.active && use.disabled && use.error.Length==0)paused.Add(entry.Key);
        }
        foreach(object key in paused)HiDpiHudAtlases.Remove(key);
        HiDpiHudLabels.Clear();
    }
    public static string HudStatus()
    {
        string status=" hudSources="+HiDpiHudAtlases.Count+" hudLabels="+HiDpiHudLabels.Count+" hudUploads="+HiDpiHudUploads;
        foreach(HudAtlasUse use in HiDpiHudAtlases.Values)
            status+=" [original="+use.width+"x"+use.height+" atlas="+use.side+" glyphs="+use.glyphs.Count+" active="+use.active+" activation="+use.pendingActivation+" pending="+use.pendingFailure+" error="+use.error+"]";
        return status;
    }
}
