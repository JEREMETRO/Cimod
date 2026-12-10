using System;
using System.Reflection;
using UnityEngine;

internal static class HiDpiInkBootstrap
{
    private static string directory;
    private static Assembly Resolve(object sender,ResolveEventArgs args)
    {
        string file=System.IO.Path.Combine(directory,new AssemblyName(args.Name).Name+".dll");
        return System.IO.File.Exists(file) ? Assembly.LoadFrom(file) : null;
    }
    public static int Main(string[] args)
    {
        directory=args[0]; AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
        Assembly.LoadFrom(System.IO.Path.Combine(directory,"UnityEngine.dll"));
        Assembly.LoadFrom(System.IO.Path.Combine(directory,"Assembly-CSharp.dll"));
        try { return HiDpiInkHarness.Run(); }
        catch(Exception error) { System.Console.WriteLine("FAIL "+error); return 1; }
    }
}

internal static class HiDpiInkHarness
{
    private delegate void InkAction();
    private static int checks;
    private static void Check(string name,bool condition)
    {
        checks++;
        if(!condition)throw new InvalidOperationException(name);
    }
    private static void Near(string name,float actual,float expected)
    { Check(name+" expected="+expected+" actual="+actual,Math.Abs(actual-expected)<0.0001f); }
    private static void Box(string name,Rect actual,float x,float y,float width,float height)
    {
        Near(name+" x",actual.x,x); Near(name+" y",actual.y,y);
        Near(name+" width",actual.width,width); Near(name+" height",actual.height,height);
    }
    private static BMFont Font(int width,int height)
    {
        BMFont font=new BMFont(); font.charSize=16; font.texWidth=width; font.texHeight=height;
        return font;
    }
    private static BMGlyph Glyph(BMFont font,char ch,int x,int y,int width,int height,int offX,int offY)
    {
        BMGlyph glyph=font.GetGlyph(ch,true);
        glyph.x=x; glyph.y=y; glyph.width=width; glyph.height=height;
        glyph.offsetX=offX; glyph.offsetY=offY; glyph.advance=width;
        return glyph;
    }
    private static void Reject(string name,InkAction action)
    {
        bool rejected=false;
        try { action(); } catch(ArgumentException) { rejected=true; }
        Check(name,rejected);
    }
    public static int Run()
    {
        BMFont font=Font(8,6);
        BMGlyph glyph=Glyph(font,'0',1,1,5,4,-1,3);
        Color32[] pixels=new Color32[48];
        // Black outline fills the 5x4 BM rectangle; only the asymmetric 2x2
        // white center is visible font ink. Texture rows are bottom-up.
        for(int y=1;y<5;y++)for(int x=1;x<6;x++)pixels[y*8+x]=new Color32(0,0,0,255);
        pixels[3*8+2]=new Color32(255,255,255,255);
        pixels[3*8+3]=new Color32(255,255,255,128);
        pixels[2*8+2]=new Color32(1,1,1,1);
        pixels[2*8+3]=new Color32(255,255,255,255);
        pixels[4*8+5]=new Color32(255,255,255,0); // Transparent RGB is not ink.
        CIM2HiDpiV1.FontInkUse ui=CIM2HiDpiV1.FontScanInk(font,pixels,8,6,new Rect(0,0,1,1),false);
        Box("actual white core excludes black outline and respects row direction",ui.bounds['0'],0,4,2,2);
        Check("scanner retains font identity and channel mode",System.Object.ReferenceEquals(ui.bitmap,font) && !ui.hud);
        Check("pure scanner does not publish global cache",!CIM2HiDpiV1.HiDpiFontInk.Contains(font));
        // The same opaque red pixel is UI ink but not the HUD shader's blue ink.
        Color32[] channels=new Color32[48]; channels[3*8+2]=new Color32(255,0,0,255);
        CIM2HiDpiV1.FontInkUse redUi=CIM2HiDpiV1.FontScanInk(font,channels,8,6,new Rect(0,0,1,1),false);
        CIM2HiDpiV1.FontInkUse redHud=CIM2HiDpiV1.FontScanInk(font,channels,8,6,new Rect(0,0,1,1),true);
        Box("UI accepts red ink",redUi.bounds['0'],0,4,1,1);
        Check("HUD rejects red-only pixels",redHud.bounds['0'].width==0 && redHud.hud);
        channels[2*8+4]=new Color32(0,0,1,1);
        CIM2HiDpiV1.FontInkUse blue=CIM2HiDpiV1.FontScanInk(font,channels,8,6,new Rect(0,0,1,1),true);
        Box("HUD accepts antialiased blue ink",blue.bounds['0'],2,5,1,1);

        // Atlas UV is a translated 8x6 source rectangle in a 16x12 texture.
        Color32[] atlas=new Color32[16*12];
        atlas[6*16+6]=new Color32(255,255,255,255);
        atlas[5*16+7]=new Color32(255,255,255,255);
        atlas[11*16+15]=new Color32(255,255,255,255); // Unrelated atlas sprite.
        CIM2HiDpiV1.FontInkUse packed=CIM2HiDpiV1.FontScanInk(font,atlas,16,12,new Rect(0.25f,0.25f,0.5f,0.5f),false);
        Box("sub-atlas UV restores original BM coordinates",packed.bounds['0'],0,4,2,2);
        // A 2x rasterized atlas must still return BM units, not image pixels.
        Color32[] doubled=new Color32[16*12];
        for(int y=4;y<8;y++)for(int x=4;x<8;x++)doubled[y*16+x]=new Color32(255,255,255,255);
        CIM2HiDpiV1.FontInkUse scaled=CIM2HiDpiV1.FontScanInk(font,doubled,16,12,new Rect(0,0,1,1),false);
        Box("scaled atlas returns source units",scaled.bounds['0'],0,4,2,2);
        Glyph(font,'X',7,5,5,4,0,0);
        Glyph(font,' ',0,0,0,0,0,0);
        CIM2HiDpiV1.FontInkUse safe=CIM2HiDpiV1.FontScanInk(font,pixels,8,6,new Rect(0,0,1,1),false);
        Check("out-of-range glyph is skipped",safe.bounds['X'].width==0);
        Check("blank glyph is skipped",safe.bounds[' '].width==0);
        Reject("mismatched source buffer rejected",delegate { CIM2HiDpiV1.FontScanInk(font,new Color32[1],8,6,new Rect(0,0,1,1),false); });
        Reject("zero image dimension rejected",delegate { CIM2HiDpiV1.FontScanInk(font,pixels,0,6,new Rect(0,0,1,1),false); });
        Reject("nonfinite UV rejected",delegate { CIM2HiDpiV1.FontScanInk(font,pixels,8,6,new Rect(Single.NaN,0,1,1),false); });
        Reject("UV outside source rejected",delegate { CIM2HiDpiV1.FontScanInk(font,pixels,8,6,new Rect(0,0,2,1),false); });
        BMFont bad=Font(0,6);
        Reject("invalid BM dimensions rejected",delegate { CIM2HiDpiV1.FontScanInk(bad,pixels,8,6,new Rect(0,0,1,1),false); });
        BMFont tooMany=Font(8,6);
        typeof(BMFont).GetField("mGlyphs",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(tooMany,new BMGlyph[65537]);
        Reject("glyph count over BMP allocation bound rejected",delegate { CIM2HiDpiV1.FontScanInk(tooMany,pixels,8,6,new Rect(0,0,1,1),false); });
        BMFont last=Font(8,6); Glyph(last,'\uFFFF',1,1,5,4,-1,3);
        CIM2HiDpiV1.FontInkUse lastInk=CIM2HiDpiV1.FontScanInk(last,pixels,8,6,new Rect(0,0,1,1),false);
        Check("full BMP allocation remains bounded",lastInk.bounds.Length==65536);
        Box("last BMP glyph scans without overflow",lastInk.bounds[65535],0,4,2,2);
        Box("uncached glyph uses one-pixel outline fallback",CIM2HiDpiV1.FontInkRect(font,'0',glyph),0,4,3,2);
        CIM2HiDpiV1.HiDpiFontInk[font]=ui;
        Box("cached glyph uses measured core",CIM2HiDpiV1.FontInkRect(font,'0',glyph),0,4,2,2);
        BMGlyph tiny=new BMGlyph(); tiny.width=1; tiny.height=2; tiny.offsetX=-2; tiny.offsetY=5;
        Box("fallback never collapses tiny glyph",CIM2HiDpiV1.FontInkRect(font,'!',tiny),-1,6,1,1);
        Near("fitting interval does not move",CIM2HiDpiV1.FontInkShift(2,4,1,8),0);
        Near("left overflow moves only to left edge",CIM2HiDpiV1.FontInkShift(-2,4,1,8),3);
        Near("right overflow moves only to right edge",CIM2HiDpiV1.FontInkShift(7,4,1,8),-2);
        Near("oversized interval is centered",CIM2HiDpiV1.FontInkShift(0,12,1,8),-1);
        Near("equal width aligns interval",CIM2HiDpiV1.FontInkShift(7,8,1,8),-6);
        Near("centered oversized interval stays centered",CIM2HiDpiV1.FontInkShift(-1,12,1,8),0);
        Near("negative-coordinate interval uses minimal shift",CIM2HiDpiV1.FontInkShift(-9,3,-5,7),4);
        System.Console.WriteLine("PASS HiDpi ink checks="+checks);
        return 0;
    }
}

public static partial class CIM2HiDpiV1
{
    internal static Color32[] HudReadOriginal(Texture texture,int width,int height)
    { throw new InvalidOperationException("Pure ink tests must not read native textures"); }
}
