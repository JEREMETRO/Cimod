using System;
using System.IO;
using System.Reflection;
using UnityEngine;

class OriginalBoundsBootstrap
{
    public static int Main(string[] args)
    {
        string managed=args[0];
        AppDomain.CurrentDomain.AssemblyResolve+=(sender,e)=>Assembly.LoadFrom(Path.Combine(managed,new AssemblyName(e.Name).Name+".dll"));
        Assembly.LoadFrom(Path.Combine(managed,"UnityEngine.dll"));Assembly.LoadFrom(Path.Combine(managed,"Assembly-CSharp.dll"));
        return OriginalBoundsHarness.Run(args[1]);
    }
}
class OriginalBoundsHarness
{
    static int checks,overruns;static string first;
    static BMFont ReadFont(string file,out int spacing)
    {
        byte[] data=File.ReadAllBytes(file);int count=BitConverter.ToInt32(data,48),tail=52+count*28;
        BMFont font=new BMFont();font.charSize=BitConverter.ToInt32(data,tail);font.baseOffset=BitConverter.ToInt32(data,tail+4);font.texWidth=BitConverter.ToInt32(data,tail+8);font.texHeight=BitConverter.ToInt32(data,tail+12);
        int length=BitConverter.ToInt32(data,tail+16),after=(tail+20+length+3)&~3;spacing=BitConverter.ToInt32(data,after+4);
        for(int ch=0;ch<count;ch++)
        {
            int at=52+ch*28,w=BitConverter.ToInt32(data,at+8),h=BitConverter.ToInt32(data,at+12),advance=BitConverter.ToInt32(data,at+24);if(w==0&&h==0&&advance==0)continue;
            BMGlyph g=font.GetGlyph(ch,true);g.x=BitConverter.ToInt32(data,at);g.y=BitConverter.ToInt32(data,at+4);g.width=w;g.height=h;g.offsetX=BitConverter.ToInt32(data,at+16);g.offsetY=BitConverter.ToInt32(data,at+20);g.advance=advance;
        }
        return font;
    }
    static void Check(bool value,string why){checks++;if(!value){overruns++;if(first==null)first=why;}}
    static bool Ink(CIM2HiDpiV1.GlyphBitmap bitmap)
    {if(bitmap==null||bitmap.alpha==null)return false;foreach(byte value in bitmap.alpha)if(value!=0)return true;return false;}
    static void CheckRun(CIM2HiDpiV1.FontTextContext context,string text)
    {
        float offset;float fit=CIM2HiDpiV1.FontFlowPrepare(context,text,false,0,out offset);
        float previousRight=Single.NegativeInfinity,budget=0;
        BetterList<Vector3> verts=new BetterList<Vector3>();
        for(int i=0;i<text.Length;i++)
        {
            char ch=text[i];CIM2HiDpiV1.FontLayoutMetric metric=context.Lookup(ch);
            Check(metric.valid,text+" missing character "+ch);budget+=metric.budget;
            if(!metric.ink)continue;
            BMGlyph glyph=context.metrics.bitmap.GetGlyph(ch);
            if(metric.native)continue;
            CIM2HiDpiV1.GlyphBitmap raw=CIM2HiDpiV1.GlyphVisualReference(ch,context.metrics.pixels);
            CharacterInfo info=new CharacterInfo();info.width=raw.advance;info.vert=new Rect(raw.left,raw.top,raw.width,-raw.height);info.uv=new Rect(0,0,1,1);
            int first=verts.size;
            CIM2HiDpiV1.FontNaturalQuad(context,ch,info,glyph,metric.glyphScale,context.metrics.westernBaseline,CIM2HiDpiV1.HiDpiFontFlowPens[i],0,new Color(1,1,1,1),verts,new BetterList<Vector2>(),new BetterList<Color>());
            CIM2HiDpiV1.FontFlowQuad(verts,first,fit,offset,0,context.size);
            float left=verts.buffer[first+3].x*context.size,right=verts.buffer[first].x*context.size;
            float top=-verts.buffer[first].y*context.size,bottom=-verts.buffer[first+1].y*context.size;
            Check(left>previousRight,text+" overlapping actual glyph "+ch);previousRight=right;
            Check(top>=-0.0001f&&bottom<=context.size+0.0001f,text+" glyph crosses visible row "+ch);
            Check(Math.Abs((bottom-top)/raw.height-metric.glyphScale*fit)<0.00001f,text+" individual size change "+ch);
        }
        Check(CIM2HiDpiV1.HiDpiFontFlowWidths[text.Length]*fit<=budget+context.size*.125f+.0001f,text+" exceeds allocated line plus allowed outer margin");
    }

    static void Font(string folder,bool hud)
    {
        int spacing;BMFont font=ReadFont(Path.Combine(folder,hud?"hud-font.bin":"ui-font.bin"),out spacing);
        byte[] image=File.ReadAllBytes(Path.Combine(folder,hud?"hud.rgba":"ui.rgba"));int width=hud?128:1024,height=hud?128:4096;
        Color32[] pixels=new Color32[width*height];for(int i=0;i<pixels.Length;i++)pixels[i]=new Color32(image[i*4],image[i*4+1],image[i*4+2],image[i*4+3]);
        CIM2HiDpiV1.HiDpiFontInk[font]=CIM2HiDpiV1.FontScanInk(font,pixels,width,height,hud?new Rect(0,0,0.5f,0.5f):new Rect(0,372f/4096,500f/1024,3200f/4096),hud);
        foreach(int size in new int[]{16,17,24,28,31})
        {
            CIM2HiDpiV1.FontTextContext context=new CIM2HiDpiV1.FontTextContext();context.metrics=CIM2HiDpiV1.FontNaturalMetrics(font,size,hud);context.size=font.charSize;context.lineHeight=font.charSize+spacing;
            float baseline=context.metrics.westernBaseline;
            foreach(string text in hud ? new string[]{"101 2/30","22-30/40"} : new string[]{"2560 x 1440","150%","HDR"})
                CheckRun(context,text);
            for(int cp=33;cp<65536;cp++)
            {
                char ch=(char)cp;BMGlyph glyph=font.GetGlyph(ch);if(glyph==null||glyph.width<=0||glyph.height<=0)continue;
                if(hud&&CIM2HiDpiV1.HudOriginalSymbol(ch))continue;
                CIM2HiDpiV1.GlyphBitmap reference=CIM2HiDpiV1.GlyphReference(ch,size);
                CIM2HiDpiV1.GlyphBitmap raw=CIM2HiDpiV1.GlyphVisualReference(ch,size);
                if(Ink(reference))
                    Check(Ink(raw),(hud?"HUD":"UI")+" U+"+cp.ToString("X4")+" pixels="+size+" lost a supported original codepoint");
                if(raw==null||raw.width==0||raw.height==0)continue;
                int advance=glyph.advance,offsetX=glyph.offsetX,offsetY=glyph.offsetY,glyphWidth=glyph.width,glyphHeight=glyph.height;
                float scale=CIM2HiDpiV1.FontGlyphScale(font,size,hud,ch);
                float groupScale=CIM2HiDpiV1.FontGlyphScaleGroup(font,size,hud?2:CIM2HiDpiV1.FontCjk(ch)?1:0);
                Check(Math.Abs(scale-groupScale)<0.00001f,(hud?"HUD":"UI")+" per-character size drift U+"+cp.ToString("X4"));
                CharacterInfo info=new CharacterInfo();info.width=raw.advance;info.vert=new Rect(raw.left,raw.top,raw.width,-raw.height);info.uv=new Rect(0,0,1,1);
                BetterList<Vector3> v=new BetterList<Vector3>();
                CIM2HiDpiV1.FontNaturalQuad(context,ch,info,glyph,scale,baseline,0,0,new Color(1,1,1,1),v,new BetterList<Vector2>(),new BetterList<Color>());
                float left=v.buffer[3].x*font.charSize,right=v.buffer[0].x*font.charSize,top=-v.buffer[0].y*font.charSize,bottom=-v.buffer[1].y*font.charSize;
                string name=(hud?"HUD":"UI")+" U+"+cp.ToString("X4")+" pixels="+size;
                Check(Math.Abs((bottom-top)/raw.height-scale)<0.00001f,name+" visual AA support must not rescale one glyph");
                // The approved boundary is the complete line, not the old
                // per-character bitmap rectangle. Preserve one group scale.
                Check(!Single.IsNaN(left)&&!Single.IsNaN(top)&&right>left&&bottom>top,name+" invalid visible support");
                Check(Math.Abs((right-left)/raw.width-(bottom-top)/raw.height)<0.0001f,name+" lost uniform XY scale");
                CIM2HiDpiV1.FontLayoutMetric metric=context.Lookup(ch);
                if(advance>0)
                {
                    string pair=new string(ch,2);float offset;
                    float fit=CIM2HiDpiV1.FontFlowPrepare(context,pair,false,advance*2,out offset);
                    Check(CIM2HiDpiV1.HiDpiFontFlowWidths[2]*fit<=advance*2+.0001f,name+" complete pair exceeds original line allocation");
                    BetterList<Vector3> pairVertices=new BetterList<Vector3>();
                    float previous=Single.NegativeInfinity;
                    for(int j=0;j<2;j++)
                    {
                        int first=pairVertices.size;
                        CIM2HiDpiV1.FontNaturalQuad(context,ch,info,glyph,scale,baseline,CIM2HiDpiV1.HiDpiFontFlowPens[j],0,new Color(1,1,1,1),pairVertices,new BetterList<Vector2>(),new BetterList<Color>());
                        CIM2HiDpiV1.FontFlowQuad(pairVertices,first,fit,offset,0,font.charSize);
                        float l=pairVertices.buffer[first+3].x*font.charSize,r=pairVertices.buffer[first].x*font.charSize;
                        float t=-pairVertices.buffer[first].y*font.charSize,bt=-pairVertices.buffer[first+1].y*font.charSize;
                        Check(l>previous&&l>=-.0001f&&r<=advance*2+.0001f,name+" complete pair overlaps or clips");previous=r;
                        Check(t>=-.0001f&&bt<=font.charSize+.0001f,name+" pair glyph clips above/below row");
                        Check(Math.Abs((bt-t)/raw.height-scale*fit)<.00001f,name+" pair has per-character font size");
                    }
                }
                bool centered=ch>='0'&&ch<='9'||hud&&ch=='/';
                if(centered)
                    Check(Math.Abs((left+right)*.5f-(metric.left+metric.width*.5f))<0.0001f,name+" visual no longer centered in its tabular ink box");
                else Check(Math.Abs(left-metric.left)<0.0001f,name+" metric/drawing bearing mismatch");
                Check(advance==glyph.advance&&offsetX==glyph.offsetX&&offsetY==glyph.offsetY&&glyphWidth==glyph.width&&glyphHeight==glyph.height,name+" original metadata changed");
            }
        }
    }
    public static int Run(string folder)
    {
        try{Font(folder,false);Font(folder,true);System.Console.WriteLine("Uniform glyph and full-line checks="+checks+" failures="+overruns+" first="+first);return overruns==0?0:1;}
        finally{CIM2HiDpiV1.GlyphRelease();}
    }
}
public static partial class CIM2HiDpiV1 { internal static int HiDpiViewportGeneration; internal static void FontRefreshViewport(){} internal static void FontRefreshViewport(bool force){} internal static void FontRefreshPanelViewport(UIPanel panel){} internal static bool HiDpiActive(){return true;} internal static void HiDpiApplyPreference(){} internal static void WindowTick(){} internal static float HudScale(){return Scale();}public static float Scale(){return 1.75f;}}

public static partial class CIM2HiDpiV1 {internal static int Width(){return 960;}}
