using System;
using System.Collections;
using UnityEngine;

internal static class HiDpiReferenceCacheHarness
{
    private static int checks;
    private static void Check(string name,bool ok){checks++;if(!ok)throw new Exception(name);}
    private static bool Same(CIM2HiDpiV1.GlyphBitmap a,CIM2HiDpiV1.GlyphBitmap b)
    {
        if(a==null||b==null||a.width!=b.width||a.height!=b.height||a.left!=b.left||a.top!=b.top||a.advance!=b.advance||a.ascent!=b.ascent||a.descent!=b.descent||a.alpha.Length!=b.alpha.Length)return false;
        for(int i=0;i<a.alpha.Length;i++)if(a.alpha[i]!=b.alpha[i])return false;
        return true;
    }
    private static int[] Totals()
    {
        int count=0,bytes=0;
        foreach(CIM2HiDpiV1.GlyphFontUse[] fonts in new CIM2HiDpiV1.GlyphFontUse[][]{CIM2HiDpiV1.HiDpiGlyphFonts,CIM2HiDpiV1.HiDpiLatinGlyphFonts})
            foreach(CIM2HiDpiV1.GlyphFontUse font in fonts)if(font!=null)
                foreach(CIM2HiDpiV1.GlyphBitmap bitmap in font.references.Values){count++;bytes+=bitmap.alpha.Length;}
        return new int[]{count,bytes};
    }
    private static void ReleaseScope()
    {
        CIM2HiDpiV1.GlyphReference('Q',24);int clears=CIM2HiDpiV1.FontMemoryClearCalls;
        CIM2HiDpiV1.GlyphRelease();
        Check("provider failure release retains live HUD metadata",CIM2HiDpiV1.FontMemoryClearCalls==clears);
        Check("provider failure release still empties reference queue",CIM2HiDpiV1.HiDpiGlyphReferences.Count==0&&CIM2HiDpiV1.HiDpiGlyphReferenceCount==0&&CIM2HiDpiV1.HiDpiGlyphReferenceBytes==0);
        CIM2HiDpiV1.GlyphReference('Q',24);CIM2HiDpiV1.GlyphOnExit(null,EventArgs.Empty);
        Check("domain exit clears metadata exactly once",CIM2HiDpiV1.FontMemoryClearCalls==clears+1);
        Check("domain exit also empties reference queue",CIM2HiDpiV1.HiDpiGlyphReferences.Count==0&&CIM2HiDpiV1.HiDpiGlyphReferenceCount==0&&CIM2HiDpiV1.HiDpiGlyphReferenceBytes==0);
    }
    public static int Main(string[] args)
    {
        try
        {
            CIM2HiDpiV1.HiDpiGlyphCanRepack=false;CIM2HiDpiV1.HiDpiGlyphRebuilding=false;
            if(args.Length>0 && args[0]=="real")
            {
                foreach(char ch in "A\u4E2D")
                {
                    CIM2HiDpiV1.GlyphBitmap first=CIM2HiDpiV1.GlyphReference(ch,28);
                    Check("real GDI mask exists "+ch,first!=null&&first.alpha.Length>0);
                    CIM2HiDpiV1.GlyphRelease();
                    Check("real GDI regeneration retains pixels and metrics "+ch,Same(first,CIM2HiDpiV1.GlyphReference(ch,28)));
                }
            }
            else
            {
                string failures="";ReferenceRasterOracle.bytes=1;
                CIM2HiDpiV1.GlyphBitmap held=CIM2HiDpiV1.GlyphReference((char)0x400,24);
                CIM2HiDpiV1.GlyphAtlasEntry atlas=new CIM2HiDpiV1.GlyphAtlasEntry();atlas.bitmap=held;
                CIM2HiDpiV1.GlyphFontUse oldFont=CIM2HiDpiV1.HiDpiGlyphFonts[24];
                for(int i=1;i<8300;i++)CIM2HiDpiV1.GlyphReference((char)(0x400+i%1000),24+i/1000);
                if(Totals()[0]>8192)failures+=" global entry budget exceeded;";
                Check("entry eviction diagnostics match retained references",CIM2HiDpiV1.HiDpiGlyphReferenceCount==Totals()[0]&&CIM2HiDpiV1.HiDpiGlyphReferenceBytes==Totals()[1]&&CIM2HiDpiV1.HiDpiGlyphReferenceEvictions>0);
                int calls=ReferenceRasterOracle.calls;
                CIM2HiDpiV1.GlyphBitmap regenerated=CIM2HiDpiV1.GlyphReference((char)0x400,24);
                if(ReferenceRasterOracle.calls!=calls+1 || Object.ReferenceEquals(held,regenerated))failures+=" oldest entry not evicted;";
                Check("eviction preserves atlas-held bitmap and regenerated data",Object.ReferenceEquals(atlas.bitmap,held)&&Same(held,regenerated));
                CIM2HiDpiV1.HiDpiGlyphTexture=new Texture2D(16,16,TextureFormat.RGBA32,false);CIM2HiDpiV1.HiDpiGlyphSide=16;
                CIM2HiDpiV1.GlyphReset();
                Check("atlas reset keeps hot reference without reraster",Object.ReferenceEquals(regenerated,CIM2HiDpiV1.GlyphReference((char)0x400,24)));
                CIM2HiDpiV1.GlyphRelease();
                if(oldFont.references.Count!=0)failures+=" release retained old font references;";
                ReferenceRasterOracle.bytes=4096;
                for(int i=0;i<2050;i++)CIM2HiDpiV1.GlyphReference((char)(0x3000+i%1000),40+i/1000);
                if(Totals()[1]>8*1024*1024)failures+=" global alpha byte budget exceeded;";
                Check("byte eviction diagnostics match retained references",CIM2HiDpiV1.HiDpiGlyphReferenceCount==Totals()[0]&&CIM2HiDpiV1.HiDpiGlyphReferenceBytes==Totals()[1]&&CIM2HiDpiV1.HiDpiGlyphReferenceEvictions>0);
                CIM2HiDpiV1.GlyphBitmap newest=CIM2HiDpiV1.GlyphReference((char)(0x3000+2049%1000),42);
                calls=ReferenceRasterOracle.calls;
                Check("newest mask remains cached under byte pressure",Object.ReferenceEquals(newest,CIM2HiDpiV1.GlyphReference((char)(0x3000+2049%1000),42))&&ReferenceRasterOracle.calls==calls);
                CIM2HiDpiV1.GlyphRelease();
                Check("bounded reference cache:"+failures,failures.Length==0);
                Check("release clears global queue and diagnostic budgets",CIM2HiDpiV1.HiDpiGlyphReferences.Count==0&&CIM2HiDpiV1.HiDpiGlyphReferenceBytes==0&&CIM2HiDpiV1.HiDpiGlyphReferenceCount==0&&CIM2HiDpiV1.HiDpiGlyphReferenceHits==0&&CIM2HiDpiV1.HiDpiGlyphReferenceMisses==0&&CIM2HiDpiV1.HiDpiGlyphReferenceEvictions==0);
                calls=ReferenceRasterOracle.calls;
                Check("release permits clean retry",Same(newest,CIM2HiDpiV1.GlyphReference((char)(0x3000+2049%1000),42))&&ReferenceRasterOracle.calls==calls+1);
                Check("release cleared prior global queue budget",Totals()[0]==1&&Totals()[1]==4096);
            }
            ReleaseScope();
            CIM2HiDpiV1.GlyphRelease();Console.WriteLine("PASS bounded reference cache checks="+checks+" runtime="+Environment.Version);return 0;
        }
        catch(Exception error){CIM2HiDpiV1.GlyphRelease();Console.WriteLine("FAIL "+error);return 1;}
    }
}

internal static class ReferenceRasterOracle
{
    internal static int bytes=1,calls;
    internal static CIM2HiDpiV1.GlyphFontUse Font(int pixels,char ch)
    {
        CIM2HiDpiV1.GlyphFontUse[] fonts=CIM2HiDpiV1.GlyphUsesLatinFace(ch)?CIM2HiDpiV1.HiDpiLatinGlyphFonts:CIM2HiDpiV1.HiDpiGlyphFonts;
        if(fonts[pixels]==null)fonts[pixels]=new CIM2HiDpiV1.GlyphFontUse();return fonts[pixels];
    }
    internal static bool Raster(char ch,int pixels,out CIM2HiDpiV1.GlyphBitmap bitmap)
    {
        calls++;bitmap=new CIM2HiDpiV1.GlyphBitmap();bitmap.width=bytes==1?1:64;bitmap.height=bytes==1?1:64;
        bitmap.left=-1;bitmap.top=3;bitmap.advance=4;bitmap.ascent=5;bitmap.descent=1;bitmap.alpha=new byte[bytes];
        for(int i=0;i<bytes;i++)bitmap.alpha[i]=(byte)((ch*31+pixels+i)%251);return true;
    }
}
public static partial class CIM2HiDpiV1
{
    internal static string HiDpiFontFamily="Microsoft YaHei UI";
    internal static int FontMemoryClearCalls;
    internal static void FontMemoryClear(){FontMemoryClearCalls++;}
    internal static string FontChooseFamily(){return HiDpiFontFamily;}
    internal static void FontTextureRebuilt(){} internal static void FontDrawReset(){} internal static void FontDrawClear(){} internal static void GlyphDrawRelease(){}
    private static bool GlyphDrawInitialize(){return false;}
    internal static int HiDpiDrawFailures;internal static string HiDpiDrawInitError="",HiDpiDrawLastFailure="";
    internal static bool GlyphDrawRaster(char c,int p,float s,float x,float y,out GlyphBitmap b){b=null;return false;}
}
namespace UnityEngine
{
    public struct Color32{public byte r,g,b,a;public Color32(byte x,byte y,byte z,byte w){r=x;g=y;b=z;a=w;}}
    public struct Color{public float r,g,b,a;public Color(float x,float y,float z,float w){r=x;g=y;b=z;a=w;}}
    public struct Rect{public float x,y,width,height;public Rect(float a,float b,float c,float d){x=a;y=b;width=c;height=d;}}
    public struct CharacterInfo{public int index,size;public FontStyle style;public float width;public Rect vert,uv;public bool flipped;}
    public enum FontStyle{Normal} public enum TextureFormat{RGBA32} public enum HideFlags{HideAndDontSave} public enum FilterMode{Bilinear} public enum TextureWrapMode{Clamp}
    public class Texture2D
    {
        public string name;public HideFlags hideFlags;public FilterMode filterMode;public TextureWrapMode wrapMode;
        public TextureFormat format;
        public Texture2D(int w,int h,TextureFormat f,bool m){format=f;}public bool Resize(int w,int h,TextureFormat f,bool m){format=f;return true;}
        public void SetPixels32(Color32[] c){}public void SetPixels(int x,int y,int w,int h,Color[] c){}public void Apply(bool m,bool readable){}
    }
    public static class SystemInfo{public static int maxTextureSize=2048;}
}
