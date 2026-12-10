using System;
using System.Runtime.InteropServices;
using System.Collections;
using System.IO;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    internal sealed class GlyphBitmap
    {
        internal int width,height,left,top,advance;
        internal int ascent,descent;
        internal byte[] alpha;
    }
    internal sealed class GlyphFontUse
    {
        internal IntPtr dc,font,oldFont;
        internal int ascent,descent,weight;
        internal Hashtable references=new Hashtable();
        internal Hashtable visuals=new Hashtable();
    }
    internal sealed class GlyphAtlasEntry
    {
        internal GlyphBitmap bitmap;
        internal int x,y,pixels;
        internal char ch;
    }
    internal sealed class GlyphReferenceUse
    {
        internal GlyphFontUse font;
        internal GlyphBitmap bitmap;
        internal char ch;
        internal Hashtable cache;
    }

    internal static GlyphFontUse[] HiDpiGlyphFonts=new GlyphFontUse[257];
    internal static GlyphFontUse[] HiDpiLatinGlyphFonts=new GlyphFontUse[257];
    internal static string HiDpiLatinGlyphFace="";
    private static string HiDpiLatinFamily;
    private static IntPtr HiDpiLatinFontResource;
    internal static int HiDpiGlyphFontCount;
    internal static bool HiDpiGlyphExitHooked;
    internal static string HiDpiGlyphFace="";
    internal static Texture2D HiDpiGlyphTexture;
    internal static int HiDpiGlyphSide;
    internal static int HiDpiGlyphX=1,HiDpiGlyphY=1,HiDpiGlyphRow;
    internal static bool HiDpiGlyphUploadDirty;
    internal static int HiDpiGlyphUploads;
    internal static int HiDpiGlyphLastPixels;
    internal static int HiDpiGlyphInkCount;
    internal static int HiDpiGlyphResets;
    internal static bool HiDpiGlyphCanRepack;
    internal static bool HiDpiGlyphRebuilding;
    internal static bool HiDpiGlyphResetRequested;
    internal static Hashtable HiDpiGlyphLookup=new Hashtable();
    internal static GlyphAtlasEntry[] HiDpiGlyphEntries=new GlyphAtlasEntry[256];
    internal static int HiDpiGlyphEntryCount;
    internal const int HiDpiGlyphReferenceByteLimit=8*1024*1024,HiDpiGlyphReferenceLimit=8192;
    internal static Queue HiDpiGlyphReferences=new Queue();
    internal static int HiDpiGlyphReferenceBytes,HiDpiGlyphReferenceCount,HiDpiGlyphReferenceHits,HiDpiGlyphReferenceMisses,HiDpiGlyphReferenceEvictions;
    private static int HiDpiGlyphVisualProvider;
    internal static int HiDpiGlyphSourceFailures;
    internal static string HiDpiGlyphLastSourceFailure="";

    [DllImport("gdi32.dll")] private static extern IntPtr AddFontMemResourceEx(byte[] data,uint size,IntPtr reserved,out uint count);
    [DllImport("gdi32.dll")] private static extern bool RemoveFontMemResourceEx(IntPtr handle);
    [DllImport("gdi32.dll")] internal static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr CreateFontW(
        int height,int width,int escapement,int orientation,int weight,uint italic,uint underline,uint strike,
        uint charset,uint outputPrecision,uint clipPrecision,uint quality,uint pitch,string face);
    [DllImport("gdi32.dll")] internal static extern IntPtr SelectObject(IntPtr dc,IntPtr value);
    [DllImport("gdi32.dll")] internal static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")] internal static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] internal static extern bool GetTextMetricsW(IntPtr dc,IntPtr metrics);
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] internal static extern int GetTextFaceW(IntPtr dc,int count,IntPtr face);
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] internal static extern uint GetGlyphIndicesW(IntPtr dc,string text,int count,IntPtr indices,uint flags);
    [DllImport("gdi32.dll",CharSet=CharSet.Unicode)] internal static extern uint GetGlyphOutlineW(
        IntPtr dc,uint character,uint format,IntPtr metrics,uint size,IntPtr buffer,IntPtr matrix);

    internal static IntPtr GlyphBuffer(int size)
    {
        IntPtr buffer=Marshal.AllocHGlobal(size);
        try { Marshal.Copy(new byte[size],0,buffer,size); return buffer; }
        catch { Marshal.FreeHGlobal(buffer); throw; }
    }

    internal static GlyphFontUse GlyphGetFont(int pixels) { return GlyphGetFontFace(pixels,false); }

    internal static bool GlyphUsesLatinFace(char ch)
    {
        return ch<0x0250 || (ch>=0x1E00 && ch<=0x1EFF);
    }

    private static GlyphFontUse GlyphGetFontForChar(int pixels,char ch)
    {
        return GlyphGetFontFace(pixels,GlyphUsesLatinFace(ch));
    }

    private static string GlyphLatinFamily()
    {
        if(HiDpiLatinFamily!=null)return HiDpiLatinFamily;
        const string resourceName="CIM2.HiDPI.Font.IBMPlexSans-Regular.ttf";
        using(Stream stream=typeof(CIM2HiDpiV1).Assembly.GetManifestResourceStream(resourceName))
        {
            if(stream!=null && stream.Length>0 && stream.Length<=1024*1024)
            {
                byte[] data=new byte[(int)stream.Length];
                int offset=0;
                while(offset<data.Length)
                {
                    int read=stream.Read(data,offset,data.Length-offset);
                    if(read<=0)break;
                    offset+=read;
                }
                if(offset==data.Length)
                {
                    uint count;
                    HiDpiLatinFontResource=AddFontMemResourceEx(data,(uint)data.Length,IntPtr.Zero,out count);
                    if(HiDpiLatinFontResource!=IntPtr.Zero && count==1)
                        return HiDpiLatinFamily="IBM Plex Sans";
                    if(HiDpiLatinFontResource!=IntPtr.Zero)RemoveFontMemResourceEx(HiDpiLatinFontResource);
                    HiDpiLatinFontResource=IntPtr.Zero;
                }
            }
        }
        System.Console.WriteLine("CIM2 HiDPI Latin font registration failed");
        return HiDpiLatinFamily="Arial";
    }

    private static GlyphFontUse GlyphGetFontFace(int pixels,bool latin)
    {
        if (pixels<4 || pixels>256) throw new ArgumentOutOfRangeException("pixels");
        GlyphFontUse[] fonts=latin ? HiDpiLatinGlyphFonts : HiDpiGlyphFonts;
        GlyphFontUse cached=fonts[pixels];
        if (cached!=null) return cached;
        IntPtr dc=IntPtr.Zero,font=IntPtr.Zero,old=IntPtr.Zero,metrics=IntPtr.Zero,face=IntPtr.Zero;
        try
        {
            dc=CreateCompatibleDC(IntPtr.Zero);
            if (dc==IntPtr.Zero) throw new InvalidOperationException("CreateCompatibleDC failed");
            // Negative height selects character/em pixels. Normal weight, no
            // synthetic styles; GGO_GRAY8 supplies grayscale, never ClearType RGB.
            string family=latin ? GlyphLatinFamily() : HiDpiFontFamily;
            uint charset=!latin && family.IndexOf("YaHei",StringComparison.OrdinalIgnoreCase)>=0 ? 134u : 0u;
            font=CreateFontW(-pixels,0,0,0,400,0,0,0,charset,7,0,4,0,family);
            if (font==IntPtr.Zero) throw new InvalidOperationException("CreateFontW failed");
            old=SelectObject(dc,font);
            if (old==IntPtr.Zero || old==new IntPtr(-1)) throw new InvalidOperationException("SelectObject font failed");
            metrics=GlyphBuffer(60); // TEXTMETRICW: eleven LONGs, four WCHARs, five BYTEs + padding.
            if (!GetTextMetricsW(dc,metrics)) throw new InvalidOperationException("GetTextMetricsW failed");
            face=GlyphBuffer(128);
            if(GetTextFaceW(dc,64,face)>0)
            {
                if(latin)HiDpiLatinGlyphFace=Marshal.PtrToStringUni(face);
                else HiDpiGlyphFace=Marshal.PtrToStringUni(face);
            }
            GlyphFontUse use=new GlyphFontUse();
            use.dc=dc; use.font=font; use.oldFont=old;
            use.ascent=Marshal.ReadInt32(metrics,4); use.descent=Marshal.ReadInt32(metrics,8);
            use.weight=Marshal.ReadInt32(metrics,28);
            fonts[pixels]=use; HiDpiGlyphFontCount++;
            dc=IntPtr.Zero; font=IntPtr.Zero; old=IntPtr.Zero;
            if (!HiDpiGlyphExitHooked)
            {
                HiDpiGlyphExitHooked=true;
                AppDomain.CurrentDomain.ProcessExit+=GlyphOnExit;
                AppDomain.CurrentDomain.DomainUnload+=GlyphOnExit;
            }
            return use;
        }
        finally
        {
            if (face!=IntPtr.Zero) Marshal.FreeHGlobal(face);
            if (metrics!=IntPtr.Zero) Marshal.FreeHGlobal(metrics);
            if (dc!=IntPtr.Zero && old!=IntPtr.Zero && old!=new IntPtr(-1)) SelectObject(dc,old);
            if (font!=IntPtr.Zero) DeleteObject(font);
            if (dc!=IntPtr.Zero) DeleteDC(dc);
        }
    }

    internal static bool GlyphRaster(char ch,int pixels,out GlyphBitmap bitmap)
    {
        bitmap=null;
        if (pixels<4 || pixels>256 || ch<32 || Char.IsSurrogate(ch)) return false;
        HiDpiGlyphLastPixels=pixels;
        GlyphFontUse use=GlyphGetFontForChar(pixels,ch);
        IntPtr metrics=IntPtr.Zero,matrix=IntPtr.Zero,indices=IntPtr.Zero,buffer=IntPtr.Zero;
        try
        {
            indices=GlyphBuffer(2);
            if (GetGlyphIndicesW(use.dc,ch.ToString(),1,indices,1)==UInt32.MaxValue || Marshal.ReadInt16(indices)==-1) return false;
            metrics=GlyphBuffer(20); // GLYPHMETRICS: UINT,UINT,POINT,short,short.
            matrix=GlyphBuffer(16); // MAT2 has four FIXED(fract WORD,value short).
            Marshal.WriteInt16(matrix,2,1); Marshal.WriteInt16(matrix,14,1); // Identity M11=M22=1.
            uint required=GetGlyphOutlineW(use.dc,ch,6,metrics,0,IntPtr.Zero,matrix); // GGO_GRAY8_BITMAP.
            if (required==UInt32.MaxValue || required>1024*1024) return false;
            int width=Marshal.ReadInt32(metrics,0),height=Marshal.ReadInt32(metrics,4);
            if (width<0 || height<0 || width>1024 || height>1024) return false;
            GlyphBitmap result=new GlyphBitmap();
            result.width=width; result.height=height;
            result.left=Marshal.ReadInt32(metrics,8); result.top=Marshal.ReadInt32(metrics,12);
            result.advance=Marshal.ReadInt16(metrics,16);
            result.ascent=use.ascent; result.descent=use.descent;
            result.alpha=new byte[width*height];
            if (required>0 && width>0 && height>0)
            {
                int stride=(width+3)&~3;
                if ((long)stride*height>required) return false;
                buffer=GlyphBuffer((int)required);
                if (GetGlyphOutlineW(use.dc,ch,6,metrics,required,buffer,matrix)==UInt32.MaxValue) return false;
                byte[] coverage=new byte[(int)required]; Marshal.Copy(buffer,coverage,0,coverage.Length);
                for (int y=0;y<height;y++) for (int x=0;x<width;x++)
                    result.alpha[y*width+x]=(byte)((Math.Min(64,(int)coverage[y*stride+x])*255+32)/64);
            }
            bitmap=result; return true;
        }
        finally
        {
            if (buffer!=IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            if (indices!=IntPtr.Zero) Marshal.FreeHGlobal(indices);
            if (matrix!=IntPtr.Zero) Marshal.FreeHGlobal(matrix);
            if (metrics!=IntPtr.Zero) Marshal.FreeHGlobal(metrics);
        }
    }

    internal static GlyphBitmap GlyphReference(char ch,int pixels)
    {return GlyphReferenceCore(ch,pixels,false);}

    internal static GlyphBitmap GlyphVisualReference(char ch,int pixels)
    {return GlyphReferenceCore(ch,pixels,true);}

    private static bool GlyphHasInk(GlyphBitmap bitmap)
    {
        if(bitmap==null||bitmap.alpha==null)return false;
        foreach(byte value in bitmap.alpha)if(value!=0)return true;
        return false;
    }

    private static GlyphBitmap GlyphReferenceCore(char ch,int pixels,bool visual)
    {
        pixels=GlyphAtlasRasterSize(ch,pixels);
        GlyphFontUse font=GlyphGetFontForChar(pixels,ch);
        Hashtable cache=visual?font.visuals:font.references;
        GlyphBitmap bitmap=cache[ch] as GlyphBitmap;
        if (bitmap!=null) {HiDpiGlyphReferenceHits++;return bitmap;}
        HiDpiGlyphReferenceMisses++;
        if(visual)
        {
            // Select one provider for the entire atlas lifecycle. A missing
            // glyph must not silently switch that character to hinted GDI.
            if(HiDpiGlyphVisualProvider==0)HiDpiGlyphVisualProvider=GlyphDrawInitialize()?1:-1;
            GlyphBitmap metric=GlyphReference(ch,pixels);
            if(metric==null)return null;
            if(HiDpiGlyphVisualProvider<0)return metric;
            bool rasterized=GlyphDrawRaster(ch,pixels,1,0,0,out bitmap);
            if(!rasterized||!GlyphHasInk(bitmap))
            {
                // A supported source character must not be cached as absent.
                // Existing menu/HUD error paths restore a whole provider/label.
                if(GlyphHasInk(metric))
                {
                    HiDpiGlyphSourceFailures++;
                    HiDpiGlyphLastSourceFailure="supported U+"+((int)ch).ToString("X4")+" referencePx="+pixels+
                        " face="+(GlyphUsesLatinFace(ch)?HiDpiLatinGlyphFace:HiDpiGlyphFace)+" "+
                        (rasterized?"stage=empty-coverage":HiDpiDrawLastFailure);
                    throw new InvalidOperationException("Natural glyph provider recovery: "+HiDpiGlyphLastSourceFailure);
                }
                bitmap=metric; // Invisible support (e.g. whitespace), not a mixed visual provider.
            }
            bitmap.advance=metric.advance;bitmap.ascent=metric.ascent;bitmap.descent=metric.descent;
        }
        else if (!GlyphRaster(ch,pixels,out bitmap)) return null;
        int bytes=bitmap.alpha==null?0:bitmap.alpha.Length;
        // GlyphRaster bounds individual masks to 1 MiB. The FIFO budget is
        // global across faces and sizes; atlas entries retain their own bitmap
        // references, so eviction never changes pixels already in use.
        if(bytes>HiDpiGlyphReferenceByteLimit)return bitmap;
        while(HiDpiGlyphReferences.Count>=HiDpiGlyphReferenceLimit || HiDpiGlyphReferenceBytes+bytes>HiDpiGlyphReferenceByteLimit)
        {
            GlyphReferenceUse drop=(GlyphReferenceUse)HiDpiGlyphReferences.Dequeue();
            if(System.Object.ReferenceEquals(drop.cache[drop.ch],drop.bitmap))drop.cache.Remove(drop.ch);
            if(drop.bitmap.alpha!=null)HiDpiGlyphReferenceBytes-=drop.bitmap.alpha.Length;
            HiDpiGlyphReferenceEvictions++;
        }
        GlyphReferenceUse use=new GlyphReferenceUse();use.font=font;use.ch=ch;use.bitmap=bitmap;use.cache=cache;
        cache[ch]=bitmap;HiDpiGlyphReferences.Enqueue(use);
        HiDpiGlyphReferenceBytes+=bytes;HiDpiGlyphReferenceCount=HiDpiGlyphReferences.Count;
        return bitmap;
    }

    private static void GlyphClearReferences()
    {
        foreach(GlyphReferenceUse use in HiDpiGlyphReferences)use.cache.Remove(use.ch);
        HiDpiGlyphReferences.Clear();
        HiDpiGlyphReferenceBytes=0;HiDpiGlyphReferenceCount=0;
        HiDpiGlyphReferenceHits=0;HiDpiGlyphReferenceMisses=0;HiDpiGlyphReferenceEvictions=0;
    }

    internal static int GlyphAtlasRasterSize(char ch,int pixels)
    {
        // Sample Latin at a stable minimum so a single hinted source pixel
        // does not force a narrow native cell to shrink the whole outline.
        return GlyphUsesLatinFace(ch) ? Math.Max(24,pixels) : pixels;
    }

    internal static void GlyphOnExit(object sender,EventArgs args) { FontMemoryClear();GlyphRelease(); }
    internal static void GlyphRelease()
    {
        FontDrawClear();
        GlyphDrawRelease();
        GlyphClearReferences();
        HiDpiGlyphVisualProvider=0;
        GlyphReleaseFonts(HiDpiGlyphFonts);
        GlyphReleaseFonts(HiDpiLatinGlyphFonts);
        if(HiDpiLatinFontResource!=IntPtr.Zero)RemoveFontMemResourceEx(HiDpiLatinFontResource);
        HiDpiLatinFontResource=IntPtr.Zero;
        HiDpiLatinFamily=null;
        HiDpiGlyphFontCount=0;
    }

    private static void GlyphReleaseFonts(GlyphFontUse[] fonts)
    {
        for (int i=0;i<fonts.Length;i++)
        {
            GlyphFontUse use=fonts[i];
            if (use==null) continue;
            fonts[i]=null;
            use.references.Clear();
            use.visuals.Clear();
            try { if (use.dc!=IntPtr.Zero && use.oldFont!=IntPtr.Zero) SelectObject(use.dc,use.oldFont); }
            finally
            {
                if (use.font!=IntPtr.Zero) DeleteObject(use.font);
                if (use.dc!=IntPtr.Zero) DeleteDC(use.dc);
            }
        }
    }

    internal static Color32[] GlyphClearPixels(int side)
    {
        Color32[] pixels=new Color32[side*side];
        Color32 transparent=new Color32(255,255,255,0);
        for (int i=0;i<pixels.Length;i++) pixels[i]=transparent;
        return pixels;
    }

    internal static Color[] GlyphUploadPixels(GlyphBitmap bitmap)
    {
        Color[] pixels=new Color[bitmap.width*bitmap.height];
        for (int y=0;y<bitmap.height;y++) for (int x=0;x<bitmap.width;x++)
            pixels[(bitmap.height-1-y)*bitmap.width+x]=new Color(1,1,1,bitmap.alpha[y*bitmap.width+x]/255.0f);
        return pixels; // GDI top-down -> Unity texture bottom-up.
    }

    internal static void GlyphInitialize()
    {
        if (HiDpiGlyphTexture!=null) return;
        HiDpiFontFamily=FontChooseFamily();
        GlyphBitmap warmup;
        if (!GlyphRaster('A',32,out warmup)) throw new InvalidOperationException("GDI warm-up glyph failed");
        HiDpiGlyphSide=1024;
        HiDpiGlyphTexture=new Texture2D(HiDpiGlyphSide,HiDpiGlyphSide,TextureFormat.RGBA32,false);
        HiDpiGlyphTexture.name="CIM2 HiDPI natural glyph atlas";
        HiDpiGlyphTexture.hideFlags=HideFlags.HideAndDontSave;
        HiDpiGlyphTexture.filterMode=FilterMode.Bilinear;
        HiDpiGlyphTexture.wrapMode=TextureWrapMode.Clamp;
        HiDpiGlyphTexture.SetPixels32(GlyphClearPixels(HiDpiGlyphSide));
        HiDpiGlyphUploadDirty=true;
    }

    internal static void GlyphGrow()
    {
        int next=HiDpiGlyphSide*2;
        if (next>2048 || next>SystemInfo.maxTextureSize) throw new InvalidOperationException("GDI glyph atlas capacity exceeded");
        if (!HiDpiGlyphTexture.Resize(next,next,TextureFormat.RGBA32,false)) throw new InvalidOperationException("GDI glyph atlas resize failed");
        HiDpiGlyphSide=next;
        HiDpiGlyphTexture.SetPixels32(GlyphClearPixels(next));
        for (int i=0;i<HiDpiGlyphEntryCount;i++)
        {
            GlyphAtlasEntry entry=HiDpiGlyphEntries[i];
            if (entry.bitmap==null || entry.bitmap.width==0 || entry.bitmap.height==0) continue;
            HiDpiGlyphTexture.SetPixels(entry.x,entry.y,entry.bitmap.width,entry.bitmap.height,GlyphUploadPixels(entry.bitmap));
        }
        HiDpiGlyphUploadDirty=true;
        FontTextureRebuilt(); // Existing normalized UVs must be regenerated.
    }

    internal static void GlyphReset()
    {
        FontDrawReset();
        // Recycle historical strings only at Tick, before any label geometry is
        // filled. All active labels will request their current text afresh.
        HiDpiGlyphLookup.Clear();
        Array.Clear(HiDpiGlyphEntries,0,HiDpiGlyphEntries.Length);
        HiDpiGlyphEntryCount=0; HiDpiGlyphInkCount=0;
        HiDpiGlyphX=1; HiDpiGlyphY=1; HiDpiGlyphRow=0;
        HiDpiGlyphTexture.SetPixels32(GlyphClearPixels(HiDpiGlyphSide));
        HiDpiGlyphUploadDirty=true; HiDpiGlyphResetRequested=false; HiDpiGlyphResets++;
        FontTextureRebuilt();
    }

    internal static GlyphAtlasEntry GlyphEntry(char ch,int pixels)
    {
        pixels=GlyphAtlasRasterSize(ch,pixels);
        int key=(pixels<<16)|ch;
        GlyphAtlasEntry existing=HiDpiGlyphLookup[key] as GlyphAtlasEntry;
        if (existing!=null) return existing;
        GlyphAtlasEntry entry=new GlyphAtlasEntry(); entry.ch=ch; entry.pixels=pixels;
        GlyphBitmap bitmap=GlyphVisualReference(ch,pixels);
        if (bitmap!=null)
        {
            entry.bitmap=bitmap;
            if (bitmap.width>0 && bitmap.height>0)
            {
                if (HiDpiGlyphX+bitmap.width+1>HiDpiGlyphSide)
                { HiDpiGlyphX=1; HiDpiGlyphY+=HiDpiGlyphRow+2; HiDpiGlyphRow=0; }
                while (HiDpiGlyphY+bitmap.height+1>HiDpiGlyphSide)
                {
                    if (HiDpiGlyphCanRepack && HiDpiGlyphSide<2048) { GlyphGrow(); continue; }
                    if (HiDpiGlyphRebuilding) throw new InvalidOperationException("Visible glyphs exceed the 2048px atlas capacity");
                    // Never invalidate other labels' UVs during a Print. A
                    // fallback/blank glyph lasts until next Tick rebuilds all.
                    HiDpiGlyphResetRequested=true;
                    return null;
                }
                entry.x=HiDpiGlyphX; entry.y=HiDpiGlyphY;
                HiDpiGlyphX+=bitmap.width+2; HiDpiGlyphRow=Math.Max(HiDpiGlyphRow,bitmap.height);
                HiDpiGlyphTexture.SetPixels(entry.x,entry.y,bitmap.width,bitmap.height,GlyphUploadPixels(bitmap));
                HiDpiGlyphUploadDirty=true;
            }
            HiDpiGlyphInkCount++;
        }
        if (HiDpiGlyphEntryCount==HiDpiGlyphEntries.Length)
        {
            GlyphAtlasEntry[] next=new GlyphAtlasEntry[HiDpiGlyphEntries.Length*2];
            Array.Copy(HiDpiGlyphEntries,next,HiDpiGlyphEntries.Length); HiDpiGlyphEntries=next;
        }
        HiDpiGlyphEntries[HiDpiGlyphEntryCount++]=entry;
        HiDpiGlyphLookup[key]=entry;
        return entry;
    }

    internal static void GlyphRequest(string text,int pixels)
    {
        if (String.IsNullOrEmpty(text)) return;
        GlyphEntry('?',pixels);
        for (int i=0;i<text.Length;i++) if (text[i]>=32 && text[i]!=' ') GlyphEntry(text[i],pixels);
    }

    internal static bool GlyphInfo(char ch,int pixels,out CharacterInfo info)
    {
        info=new CharacterInfo();
        GlyphAtlasEntry entry=GlyphEntry(ch,pixels);
        if (entry==null) return false;
        GlyphBitmap bitmap=entry.bitmap;
        if (bitmap==null) return false;
        info.index=ch; info.size=pixels; info.style=FontStyle.Normal; info.width=bitmap.advance;
        info.vert=new Rect(bitmap.left,bitmap.top,bitmap.width,-bitmap.height);
        info.uv=new Rect((float)entry.x/HiDpiGlyphSide,(float)entry.y/HiDpiGlyphSide,
            (float)bitmap.width/HiDpiGlyphSide,(float)bitmap.height/HiDpiGlyphSide);
        info.flipped=false;
        return true;
    }

    internal static void GlyphUpload()
    {
        if (HiDpiGlyphTexture==null || !HiDpiGlyphUploadDirty) return;
        HiDpiGlyphTexture.Apply(false,false); // Keep CPU data for later glyph additions; no mipmaps.
        HiDpiGlyphUploadDirty=false; HiDpiGlyphUploads++;
    }

    internal static string GlyphStatus()
    {
        return " provider="+(HiDpiGlyphVisualProvider>0?"DirectWriteNaturalSymmetric":(HiDpiGlyphVisualProvider<0?"GDILifecycleFallback":"Pending"))+" actualFace="+HiDpiGlyphFace+" latinFace="+HiDpiLatinGlyphFace+" rasterPx="+HiDpiGlyphLastPixels+
            " weight="+(HiDpiGlyphLastPixels>=4 && HiDpiGlyphLastPixels<HiDpiGlyphFonts.Length && HiDpiGlyphFonts[HiDpiGlyphLastPixels]!=null ? HiDpiGlyphFonts[HiDpiGlyphLastPixels].weight : 0)+" atlas="+HiDpiGlyphSide+" glyphs="+HiDpiGlyphInkCount+" cached="+HiDpiGlyphEntryCount+
            " uploads="+HiDpiGlyphUploads+" resets="+HiDpiGlyphResets+" hfonts="+HiDpiGlyphFontCount+
            " textureFormat="+(HiDpiGlyphTexture==null?"none":HiDpiGlyphTexture.format.ToString())+
            " sourceFailuresTotal="+HiDpiGlyphSourceFailures+" drawFailuresTotal="+HiDpiDrawFailures+
            " drawInitError="+HiDpiDrawInitError+" lastDrawFailure="+HiDpiDrawLastFailure+" lastSourceFailure="+HiDpiGlyphLastSourceFailure;
    }

    public static string GlyphSamples()
    {
        string text="\u4E2DA1";
        string result="GDI 28px ";
        for (int i=0;i<text.Length;i++)
        {
            GlyphBitmap bitmap;
            if (!GlyphRaster(text[i],28,out bitmap)) { result+="U+"+((int)text[i]).ToString("X4")+":missing "; continue; }
            uint hash=2166136261u;
            for (int n=0;n<bitmap.alpha.Length;n++) hash=unchecked((hash^bitmap.alpha[n])*16777619u);
            result+="U+"+((int)text[i]).ToString("X4")+":"+bitmap.width+"x"+bitmap.height+
                ",origin="+bitmap.left+","+bitmap.top+",advance="+bitmap.advance+",coverage="+hash.ToString("X8")+" ";
        }
        return result+" actualFace="+HiDpiGlyphFace+" latinFace="+HiDpiLatinGlyphFace;
    }
}
