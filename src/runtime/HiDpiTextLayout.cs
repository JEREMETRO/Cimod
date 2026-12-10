using System;
using System.Text;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    internal struct FontLayoutMetric
    {
        internal bool valid,ink,native,bounded;
        internal float advance,left,width,budget;
        internal float glyphScale;
    }
    internal delegate FontLayoutMetric FontLayoutLookup(char ch);
    internal struct FontLayoutCursor
    {
        internal float x,right,width,budgetX;
        internal bool hasInk,native,bounded;
    }
    internal static float FontLayoutAppend(ref FontLayoutCursor cursor,FontLayoutMetric metric,float spacing)
    {
        float pen=cursor.x;
        if(!metric.valid)return pen;
        float budget=cursor.bounded ? cursor.budgetX : cursor.x;
        if(metric.ink && metric.width>0)
        {
            // Preserve the original first bearing and native symbol placement.
            // Only two neighboring system-font outlines need the minimum gap.
            if(cursor.hasInk && !cursor.native && !metric.native)
            {
                float missing=cursor.right+1-pen-metric.left;
                if(missing>0)pen+=missing;
                // Original glyphs can overlap their advance (accent marks and
                // narrow fallback cells). Tracking must not add another line
                // beyond the original label's retained outer rectangle.
                if(metric.bounded && cursor.bounded && pen>budget)pen=budget;
            }
            cursor.right=pen+metric.left+metric.width;
            cursor.hasInk=true;
            cursor.native=metric.native;
        }
        cursor.x=pen+metric.advance+spacing;
        cursor.budgetX=budget+(metric.bounded?metric.budget:metric.advance)+spacing;
        cursor.bounded=metric.bounded;
        cursor.width=Math.Max(cursor.width,Math.Max(cursor.x,cursor.hasInk ? cursor.right : 0));
        return pen;
    }

    internal static int FontLayoutTokenLength(string text,int index,bool encoding)
    {
        if(!encoding || text==null || index<0 || index>=text.Length || text[index]!='[')return 0;
        int remaining=text.Length-index;
        if(remaining>=3 && text[index+1]=='-' && text[index+2]==']')return 3;
        // This is the original WrapText token contract, including non-hex
        // six-character payloads; color interpretation belongs to the caller.
        if(remaining>=8 && text[index+7]==']')return 8;
        return 0;
    }

    private struct FontFlowCursor
    {
        internal float x,right,inset;
        internal bool hasInk,afterSpace;

        internal float Append(FontLayoutMetric metric,float spacing,int repeats,bool compact)
        {
            float pen=x;
            if(metric.ink && metric.width>0)
            {
                if(hasInk)
                {
                    float minimum=right+0.375f;
                    if(afterSpace)minimum=Math.Max(minimum,x);
                    pen=compact ? minimum-metric.left : Math.Max(pen,minimum-metric.left);
                }
                else inset=Math.Max(0,-pen-metric.left);

                right=pen+metric.left+metric.width;
                x=compact ? right : pen+Math.Max(0,metric.advance+spacing);
                hasInk=true;
                afterSpace=false;
            }
            else
            {
                if(hasInk)pen=Math.Max(pen,right);
                float advance=Math.Max(0,metric.advance+spacing);
                x=pen+repeats*advance*(compact ? 0.65f : 1);
                afterSpace=true;
            }
            return pen;
        }
    }

    private static float FontFlowMix(float compact,float natural,float fraction)
    {
        return compact+(natural-compact)*fraction;
    }

    private static float FontFlowFraction(float compact,float natural,float available)
    {
        return natural>available && natural>compact ? (available-compact)/(natural-compact) : 1;
    }

    // maxWidth is in logical font units. A missing limit uses the original
    // line advance plus one eighth of the font size, total, for overhang.
    // pens gives each drawable glyph or tab its unscaled X. widths gives the
    // unscaled line envelope at each LF and at text.Length. Other slots are
    // scratch space. The return value scales every line of the label together.
    internal static float FontFlowPlan(string text,bool encoding,int size,float spacing,float maxWidth,
        FontLayoutLookup lookup,float[] pens,float[] widths)
    {
        int length=text==null ? 0 : text.Length;
        float scale=1,budget=0;
        int start=0;
        FontFlowCursor natural=new FontFlowCursor(),compact=new FontFlowCursor();
        for(int i=0;i<=length;i++)
        {
            if(i==length || text[i]=='\n')
            {
                float compactEnd=compact.x+compact.inset,naturalEnd=natural.x+natural.inset;
                float compactInk=compact.right+compact.inset,naturalInk=natural.right+natural.inset;
                float available=maxWidth>0 ? maxWidth : budget+Math.Max(0,size)*0.125f;
                float compactWidth=Math.Max(compactEnd,compactInk);
                float fraction=1;
                if(compactWidth>available)
                {
                    fraction=0;
                    if(available>0)scale=Math.Min(scale,available/compactWidth);
                }
                else if(available>0)
                {
                    // Each edge interpolates independently. The trailing glyph
                    // or the terminal advance may determine the final width.
                    fraction=Math.Min(FontFlowFraction(compactEnd,naturalEnd,available),
                        FontFlowFraction(compactInk,naturalInk,available));
                }
                float inset=FontFlowMix(compact.inset,natural.inset,fraction);
                for(int j=start;j<i;j++)pens[j]=inset+FontFlowMix(widths[j],pens[j],fraction);
                pens[i]=-1;
                widths[i]=Math.Max(FontFlowMix(compactEnd,naturalEnd,fraction),
                    FontFlowMix(compactInk,naturalInk,fraction));
                start=i+1;
                budget=0;
                natural=new FontFlowCursor();compact=new FontFlowCursor();
                continue;
            }

            int token=FontLayoutTokenLength(text,i,encoding);
            if(token>0)
            {
                for(int j=0;j<token;j++) { pens[i+j]=0; widths[i+j]=0; }
                i+=token-1;
                continue;
            }
            char ch=text[i];
            int repeats=ch=='\t' ? 4 : 1;
            if(ch=='\t')ch=' ';
            pens[i]=0;widths[i]=0;
            if(ch<32)continue;
            FontLayoutMetric metric=lookup(ch);
            if(!metric.valid)continue;
            pens[i]=natural.Append(metric,spacing,repeats,false);
            widths[i]=compact.Append(metric,spacing,repeats,true);
            budget+=repeats*Math.Max(0,(metric.bounded ? metric.budget : metric.advance)+spacing);
        }
        return scale;
    }

    internal static Vector2 FontLayoutMeasure(string text,bool encoding,int size,int lineHeight,float spacing,FontLayoutLookup lookup)
    {
        if(String.IsNullOrEmpty(text))return new Vector2();
        FontLayoutCursor cursor=new FontLayoutCursor();
        float width=0,height=lineHeight;
        for(int i=0;i<text.Length;i++)
        {
            char ch=text[i];
            int token=FontLayoutTokenLength(text,i,encoding);
            if(token>0) { i+=token-1;continue; }
            if(ch=='\n')
            {
                width=Math.Max(width,cursor.width);cursor=new FontLayoutCursor();
                height+=lineHeight;continue;
            }
            if(ch=='\t')
            {
                FontLayoutMetric space=lookup(' ');
                for(int n=0;n<4;n++)FontLayoutAppend(ref cursor,space,spacing);
                continue;
            }
            if(ch<32)continue;
            FontLayoutAppend(ref cursor,lookup(ch),spacing);
        }
        float inverse=size>0 ? 1.0f/size : 1;
        return new Vector2(Math.Max(width,cursor.width)*inverse,height*inverse);
    }

    private static void FontLayoutEndLine(StringBuilder output)
    {
        int last=output.Length-1;
        if(last>=0 && output[last]==' ')output[last]='\n';
        else output.Append('\n');
    }

    internal static string FontLayoutWrap(string text,float maxWidth,bool multiline,bool encoding,bool truncate,int size,float spacing,FontLayoutLookup lookup)
    {
        if(String.IsNullOrEmpty(text))return text;
        float limit=maxWidth*(size>0 ? size : 1);
        // Preserve the legacy no-op for a budget below one logical pixel.
        if(Single.IsNaN(limit) || limit<1)return text;
        text=text.Replace("\t","    ");
        StringBuilder output=new StringBuilder();
        FontLayoutCursor cursor=new FontLayoutCursor();
        int start=0,i=0;
        char previous='\0';
        bool firstWord=true;
        for(;i<text.Length;i++)
        {
            char ch=text[i];
            if(ch=='\n')
            {
                if(!multiline)break;
                if(start<i)output.Append(text.Substring(start,i-start+1));
                else output.Append('\n');
                start=i+1;cursor=new FontLayoutCursor();previous='\0';firstWord=true;
                continue;
            }
            int token=FontLayoutTokenLength(text,i,encoding);
            if(token>0) { i+=token-1;continue; }
            if(ch<32) { previous='\0';continue; }
            FontLayoutMetric metric=lookup(ch);
            if(!metric.valid)continue;
            FontLayoutCursor next=cursor;
            FontLayoutAppend(ref next,metric,spacing);
            if(multiline && truncate && ch==' ' && next.x>limit)
            {
                output.Append(text.Substring(start,Math.Max(0,i-start)));
                start=i;
                while(start<text.Length && text[start]!='\n')start++;
                i=start-1;cursor=next;continue;
            }
            // Commit complete words at their first separator. On overflow the
            // uncommitted word can then be remeasured at the new line origin.
            if(multiline && ch==' ' && previous!=' ' && start<i)
            {
                output.Append(text.Substring(start,i-start+1));
                firstWord=false;start=i+1;previous=' ';
            }
            // BM glyphs may overhang their advance. Keep that original local
            // box valid while wrapping by the shared pen advance, as NGUI does.
            if(next.x<=limit)
            {
                cursor=next;previous=ch;continue;
            }
            // An indivisible glyph wider than the box still makes progress.
            // Do not manufacture an empty first line before that glyph.
            if(multiline && !truncate && !cursor.hasInk)
            {
                cursor=next;previous=ch;continue;
            }
            if(firstWord || !multiline)
            {
                output.Append(text.Substring(start,Math.Max(0,i-start)));
                if(truncate)
                {
                    firstWord=false;start=i;
                    if(multiline)
                    {
                        while(start<text.Length && text[start]!='\n')start++;
                        i=start-1;cursor=next;continue;
                    }
                }
                if(!multiline) { start=i;break; }
                FontLayoutEndLine(output);
                firstWord=true;previous='\0';cursor=new FontLayoutCursor();
                if(ch==' ')start=i+1;
                else
                {
                    start=i;
                    FontLayoutAppend(ref cursor,metric,spacing);
                }
            }
            else if(truncate)
            {
                // Legacy multiline truncation discards the current whole word
                // and the rest of this explicit line, retaining its next '\n'.
                while(start<text.Length && text[start]!='\n')start++;
                i=start-1;cursor=next;
            }
            else
            {
                while(start<text.Length && text[start]==' ')start++;
                i=start-1;cursor=new FontLayoutCursor();previous='\0';firstWord=true;
                FontLayoutEndLine(output);
            }
        }
        if(start<i)output.Append(text.Substring(start,i-start));
        return output.ToString();
    }
}
