using System;
using System.Collections;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    internal sealed class FontInkUse
    {
        internal BMFont bitmap;
        internal Rect[] bounds;
        internal bool hud;
    }
    internal static Hashtable HiDpiFontInk=new Hashtable();

    private static bool FontInkFinite(float value)
    { return !Single.IsNaN(value) && !Single.IsInfinity(value); }

    internal static FontInkUse FontScanInk(BMFont bitmap,Color32[] pixels,int width,int height,Rect uv,bool hud)
    {
        if(bitmap==null)throw new ArgumentNullException("bitmap");
        if(width<=0 || height<=0 || pixels==null || (long)width*height!=pixels.Length)
            throw new ArgumentException("Ink source dimensions do not match the pixel buffer");
        if(bitmap.texWidth<=0 || bitmap.texHeight<=0 || bitmap.glyphCount<0 || bitmap.glyphCount>65536)
            throw new ArgumentException("Invalid BM font dimensions or glyph count");
        if(!FontInkFinite(uv.x) || !FontInkFinite(uv.y) || !FontInkFinite(uv.width) || !FontInkFinite(uv.height) ||
            uv.x<0 || uv.y<0 || uv.width<=0 || uv.height<=0 ||
            (double)uv.x+uv.width>1.00001 || (double)uv.y+uv.height>1.00001)
            throw new ArgumentException("Font UV rectangle is outside the source image");
        FontInkUse use=new FontInkUse();use.bitmap=bitmap;use.hud=hud;
        use.bounds=new Rect[bitmap.glyphCount];
        double stepX=(double)uv.width*width/bitmap.texWidth;
        double stepY=(double)uv.height*height/bitmap.texHeight;
        for(int ch=0;ch<use.bounds.Length;ch++)
        {
            BMGlyph glyph=bitmap.GetGlyph(ch);
            if(glyph==null || glyph.width<=0 || glyph.height<=0 || glyph.x<0 || glyph.y<0 ||
                (long)glyph.x+glyph.width>bitmap.texWidth || (long)glyph.y+glyph.height>bitmap.texHeight)continue;
            // BM coordinates start at the top-left; Unity texture rows start
            // at the bottom-left. UV may select just one packed atlas region.
            double left=(double)uv.x*width+glyph.x*stepX;
            double top=((double)uv.y+uv.height)*height-glyph.y*stepY;
            double right=left+glyph.width*stepX,bottom=top-glyph.height*stepY;
            // Include texels whose centers lie inside this glyph, preventing
            // fractional packed UVs from borrowing a neighboring sprite edge.
            int x0=Math.Max(0,(int)Math.Ceiling(left-0.5));
            int x1=Math.Min(width,(int)Math.Ceiling(right-0.5));
            int y0=Math.Max(0,(int)Math.Ceiling(bottom-0.5));
            int y1=Math.Min(height,(int)Math.Ceiling(top-0.5));
            int minX=x1,minY=y1,maxX=-1,maxY=-1;
            for(int y=y0;y<y1;y++)for(int x=x0;x<x1;x++)
            {
                Color32 pixel=pixels[y*width+x];
                if(pixel.a==0 || (hud ? pixel.b==0 : pixel.r==0 && pixel.g==0 && pixel.b==0))continue;
                minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);
                minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);
            }
            if(maxX<minX || maxY<minY)continue;
            double coreLeft=Math.Max(0,(minX-left)/stepX);
            double coreTop=Math.Max(0,(top-maxY-1)/stepY);
            double coreRight=Math.Min(glyph.width,(maxX+1-left)/stepX);
            double coreBottom=Math.Min(glyph.height,(top-minY)/stepY);
            if(coreRight<=coreLeft || coreBottom<=coreTop)continue;
            use.bounds[ch]=new Rect(glyph.offsetX+(float)coreLeft,glyph.offsetY+(float)coreTop,
                (float)(coreRight-coreLeft),(float)(coreBottom-coreTop));
        }
        return use;
    }

    internal static FontInkUse FontRememberInk(UIFont source,Texture original,bool hud)
    {
        if(source==null || source.bmFont==null)throw new ArgumentNullException("source");
        BMFont bitmap=source.bmFont;
        FontInkUse existing=HiDpiFontInk[bitmap] as FontInkUse;
        if(existing!=null)return existing;
        if(original==null)throw new ArgumentNullException("original");
        int width=original.width,height=original.height;
        Color32[] pixels=HudReadOriginal(original,width,height);
        FontInkUse use=FontScanInk(bitmap,pixels,width,height,source.uvRect,hud);
        // The cache retains only small rectangles, never the full atlas image.
        HiDpiFontInk[bitmap]=use;
        return use;
    }

    internal static Rect FontInkRect(BMFont bitmap,char ch,BMGlyph glyph)
    {
        FontInkUse use=bitmap==null ? null : HiDpiFontInk[bitmap] as FontInkUse;
        if(use!=null && use.bounds!=null && ch<use.bounds.Length)
        {
            Rect core=use.bounds[ch];
            if(core.width>0 && core.height>0)return core;
        }
        if(glyph==null)return new Rect();
        return new Rect(glyph.offsetX+1,glyph.offsetY+1,Math.Max(1,glyph.width-2),Math.Max(1,glyph.height-2));
    }

    internal static float FontInkShift(float start,float width,float targetStart,float targetWidth)
    {
        if(width>targetWidth)return targetStart+(targetWidth-width)*0.5f-start;
        if(start<targetStart)return targetStart-start;
        float over=start+width-targetStart-targetWidth;
        return over>0 ? -over : 0;
    }
}
