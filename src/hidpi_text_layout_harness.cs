using System;
using System.Reflection;
using UnityEngine;

internal static class HiDpiTextLayoutBootstrap
{
    private static string directory;
    private static Assembly Resolve(object sender,ResolveEventArgs args)
    {
        string file=System.IO.Path.Combine(directory,new AssemblyName(args.Name).Name+".dll");
        return System.IO.File.Exists(file) ? Assembly.LoadFrom(file) : null;
    }
    public static int Main(string[] args)
    {
        directory=args[0];AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
        Assembly.LoadFrom(System.IO.Path.Combine(directory,"UnityEngine.dll"));
        return HiDpiTextLayoutHarness.Run();
    }
}

internal static class HiDpiTextLayoutHarness
{
    private static int checks;
    private static void Check(string name,bool condition)
    {
        checks++;
        if(!condition)throw new InvalidOperationException(name);
    }
    private static void Near(string name,float actual,float expected)
    { Check(name+" expected="+expected+" actual="+actual,Math.Abs(actual-expected)<0.00001f); }
    private static void Equal(string name,string actual,string expected)
    { Check(name+" expected="+expected.Replace("\n","\\n")+" actual="+(actual==null ? "NULL" : actual.Replace("\n","\\n")),actual==expected); }
    private static CIM2HiDpiV1.FontLayoutMetric Lookup(char ch)
    {
        CIM2HiDpiV1.FontLayoutMetric metric=new CIM2HiDpiV1.FontLayoutMetric();
        if(ch=='?' || ch<32)return metric;
        metric.valid=true;
        if(ch==' ') { metric.advance=3; return metric; }
        metric.ink=true; metric.advance=6; metric.width=6;
        if(ch=='B')metric.width=4.5f;
        if(ch=='O') { metric.native=true;metric.left=-1;metric.width=7; }
        if(ch=='\u4E2D' || ch=='\u6587' || ch=='\u5B57') { metric.advance=10.5f;metric.left=0.5f;metric.width=9; }
        return metric;
    }
    private static Vector2 Measure(string text,bool encoding)
    { return CIM2HiDpiV1.FontLayoutMeasure(text,encoding,16,18,0,Lookup); }
    private static CIM2HiDpiV1.FontLayoutMetric BoundedLookup(char ch)
    {
        CIM2HiDpiV1.FontLayoutMetric metric=Lookup(ch);
        metric.bounded=true;metric.budget=7;
        if(ch=='\u0129'){metric.valid=true;metric.ink=true;metric.advance=3;metric.width=4;metric.left=0;metric.budget=3;}
        return metric;
    }
    private static string Wrap(string text,float pixels,bool multiline,bool encoding,bool truncate)
    { return CIM2HiDpiV1.FontLayoutWrap(text,pixels/16.0f,multiline,encoding,truncate,16,0,Lookup); }
    private static float Plan(string text,float width,float[] pens,float[] widths)
    { return CIM2HiDpiV1.FontFlowPlan(text,true,16,0,width,BoundedLookup,pens,widths); }
    private static void CheckFlow()
    {
        float[] pens=new float[40],widths=new float[40];
        string accents="\u0129\u0129\u0129\nB";
        float scale=Plan(accents,12,pens,widths);
        Near("narrow repeated glyphs can exceed their native boxes",pens[1],4.375f);
        Near("narrow repeated glyphs preserve the natural ink gap",pens[2]-pens[1],4.375f);
        Near("the tightest line determines the shared scale",scale,12/12.75f);
        Near("scaled first line fits without dropping a glyph",widths[3]*scale,12);
        Near("shorter line still has a complete logical width",widths[accents.Length],6);
        Near("zero limit uses the native budget plus one eighth font size total",Plan(accents,0,pens,widths),11/12.75f);
        Near("relaxed line keeps its natural advances",Plan("BBB",19,pens,widths),1);
        Near("natural advance is retained when there is room",pens[1],6);
        Near("tight line compresses tracking before scaling",Plan("BBB",16,pens,widths),1);
        Near("tight line respects the exact width",widths[3],16);
        Check("interpolated tracking lies between compact and natural",pens[1]>4.875f && pens[1]<6);
        Near("mixed native and natural glyphs receive a gap",Plan("OAO",40,pens,widths),1);
        Near("first native bearing is included in the line envelope",pens[0],1);
        Near("natural glyph clears the native symbol",pens[1],7.375f);
        Near("trailing native symbol clears the natural glyph",pens[2],14.75f);
        string formatted="[FF0000]A[-]\tA\r\n\n";
        Near("formatted tab text fits",Plan(formatted,40,pens,widths),1);
        Near("color tags consume no advance",pens[8],0);
        Near("tab pen refers to the first space",pens[12],6);
        Near("tab adds four natural spaces",pens[13]-pens[12],12);
        Near("explicit LF stores its line width",widths[15],24);
        Near("empty line width",widths[16],0);
        Near("trailing empty line width",widths[formatted.Length],0);
        Near("compact spacing fits without crossing the word gap floor",Plan("B B",10.95f,pens,widths),1);
        Near("space retains sixty-five percent of its natural advance",pens[2]-4.5f,1.95f);
        Near("tight tab preserves four compact spaces",Plan("B\tB",16.8f,pens,widths),1);
        Near("tab retains sixty-five percent of all four spaces",pens[2]-pens[1],7.8f);
        Near("roomy CJK text retains its positive first bearing",Plan("\u4E2D\u6587",40,pens,widths),1);
        Near("positive first bearing does not introduce an inset",pens[0],0);
        Near("positive bearings still permit compact neighbor spacing",Plan("\u4E2D\u6587",18.875f,pens,widths),1);
        Near("compact CJK pair keeps its fractional gap",pens[1]-pens[0],9.375f);
        Near("disabled token encoding preserves literal glyphs",
            CIM2HiDpiV1.FontFlowPlan("[-]",false,16,0,40,Lookup,pens,widths),1);
        Near("literal bracket text has three advances and two gaps",widths[3],18.75f);
        Near("empty input keeps unit scale",Plan("",2,pens,widths),1);
        Near("empty input clears its width slot",widths[0],0);
        Near("null input keeps unit scale",Plan(null,2,pens,widths),1);
    }
    public static int Run()
    {
        try
        {
            CIM2HiDpiV1.FontLayoutCursor cursor=new CIM2HiDpiV1.FontLayoutCursor();
            CIM2HiDpiV1.FontLayoutAppend(ref cursor,BoundedLookup('\u0129'),0);
            Near("native budget bounds the full second pen including tracking",CIM2HiDpiV1.FontLayoutAppend(ref cursor,BoundedLookup('\u0129'),0),3);
            Near("native two-character advance cannot grow to eight",cursor.x,6);
            Equal("native overhang does not manufacture an extra line",CIM2HiDpiV1.FontLayoutWrap("\u0129\u0129",6/16f,true,false,false,16,0,BoundedLookup),"\u0129\u0129");
            Equal("native overhang fits the original single line",CIM2HiDpiV1.FontLayoutWrap("\u0129\u0129",6/16f,false,false,false,16,0,BoundedLookup),"\u0129\u0129");
            Equal("mixed bounded accents preserve the native line budget",CIM2HiDpiV1.FontLayoutWrap("\u0129A\u0129",13/16f,true,false,false,16,0,BoundedLookup),"\u0129A\u0129");
            cursor=new CIM2HiDpiV1.FontLayoutCursor();
            Near("first A pen",CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('A'),0),0);
            Near("touching A receives only missing one-pixel gap",CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('A'),0),7);
            Near("alignment width includes gap",cursor.width,13);
            cursor=new CIM2HiDpiV1.FontLayoutCursor();
            CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('B'),0);
            Near("natural 1.5-pixel gap receives no extra spacing",CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('B'),0),6);
            Near("advance wider than visible ink controls line width",cursor.width,12);
            cursor=new CIM2HiDpiV1.FontLayoutCursor();
            CIM2HiDpiV1.FontLayoutMetric bearing=Lookup('A');bearing.left=-2;bearing.width=7;
            Near("negative first bearing preserves original pen",CIM2HiDpiV1.FontLayoutAppend(ref cursor,bearing,0),0);
            Near("negative first bearing keeps its local ink offset",cursor.right,5);
            Near("negative first bearing uses original advance width",cursor.width,6);
            Near("negative later bearing clears prior ink",CIM2HiDpiV1.FontLayoutAppend(ref cursor,bearing,0),8);
            Near("negative later bearing preserves one-pixel boundary gap",cursor.right,13);
            CIM2HiDpiV1.FontLayoutMetric absent=new CIM2HiDpiV1.FontLayoutMetric();
            Near("unknown glyph leaves pen unchanged",CIM2HiDpiV1.FontLayoutAppend(ref cursor,absent,99),14);
            Near("unknown glyph adds no spacing",cursor.width,14);
            cursor=new CIM2HiDpiV1.FontLayoutCursor();
            Near("native face first pen preserves original offset minus one",CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('O'),0),0);
            Near("native face first ink remains at original right edge",cursor.right,6);
            Near("native face face pair keeps original advance",CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('O'),0),6);
            Near("native face face width has no inserted gap",cursor.width,12);
            cursor=new CIM2HiDpiV1.FontLayoutCursor();
            CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('O'),0);
            Near("face digit pair does not insert a gap",CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('A'),0),6);
            Near("following natural digit pair resumes minimum gap",CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('A'),0),13);
            cursor=new CIM2HiDpiV1.FontLayoutCursor();
            CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('A'),0);
            Near("digit face pair does not insert a gap",CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('O'),0),6);
            cursor=new CIM2HiDpiV1.FontLayoutCursor();
            CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('O'),0);
            CIM2HiDpiV1.FontLayoutMetric blank=new CIM2HiDpiV1.FontLayoutMetric();blank.valid=true;
            CIM2HiDpiV1.FontLayoutAppend(ref cursor,blank,0);
            CIM2HiDpiV1.FontLayoutAppend(ref cursor,absent,0);
            Check("blank and unknown glyph retain last drawn native status",cursor.native);
            Near("blank glyph does not turn native adjacency into extra spacing",CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('A'),0),6);
            cursor=new CIM2HiDpiV1.FontLayoutCursor();
            CIM2HiDpiV1.FontLayoutMetric nativeOverhang=Lookup('O');nativeOverhang.width=10;
            CIM2HiDpiV1.FontLayoutAppend(ref cursor,nativeOverhang,0);
            Near("native trailing ink overhang stays within measured width",cursor.width,9);
            cursor=new CIM2HiDpiV1.FontLayoutCursor();
            CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('A'),0.25f);
            Near("minimum gap only supplements fractional spacing",CIM2HiDpiV1.FontLayoutAppend(ref cursor,Lookup('A'),0.25f),7);
            Near("fractional trailing spacing retained",cursor.width,13.25f);
            cursor=new CIM2HiDpiV1.FontLayoutCursor();
            CIM2HiDpiV1.FontLayoutMetric overhang=Lookup('A');overhang.width=9;
            CIM2HiDpiV1.FontLayoutAppend(ref cursor,overhang,0);
            Near("visible overhang controls measured width",cursor.width,9);

            Near("three CJK advances stay fractional",Measure("\u4E2D\u6587\u5B57",false).x,31.5f/16);
            Near("measure shares native face face positioning",Measure("OO",false).x,12/16.0f);
            Near("measure shares native face digit positioning",Measure("OA",false).x,12/16.0f);
            Near("measure shares native digit face positioning",Measure("AO",false).x,12/16.0f);
            Near("measure shares A collision correction",Measure("AA",false).x,13/16.0f);
            Near("measure does not double natural gap",Measure("BB",false).x,12/16.0f);
            Near("tab advances exactly four spaces",Measure("A\tA",false).x,24/16.0f);
            Near("unknown glyph does not create advance",Measure("A?A",false).x,13/16.0f);
            Near("CRLF and controls use one line break",Measure("A\r\nA\u0001A",false).y,36/16.0f);
            Near("controls do not interrupt shared ink boundaries",Measure("A\r\nA\u0001A",false).x,13/16.0f);
            Near("empty text has zero height",Measure("",false).y,0);
            Near("null text has zero width",Measure(null,false).x,0);
            Near("explicit empty line is retained",Measure("\n",false).y,36/16.0f);
            Near("trailing empty line is retained",Measure("A\n\n",false).y,54/16.0f);
            Near("trailing spaces control alignment width",Measure("A  ",false).x,12/16.0f);
            Near("encoded colors have zero width",Measure("[FF0000]A[-]A",true).x,13/16.0f);
            Near("legacy eight-character token need not be hexadecimal",Measure("[zzzzzz]A[-]",true).x,6/16.0f);
            Near("incomplete color tag remains literal",Measure("[FF]",true).x,27/16.0f);
            Near("disabled encoding renders color text literally",Measure("[-]",false).x,20/16.0f);
            Near("color-only input retains original line box",Measure("[FF0000]",true).y,18/16.0f);
            Check("color pop token length",CIM2HiDpiV1.FontLayoutTokenLength("[-]",0,true)==3);
            Check("eight-character color token length",CIM2HiDpiV1.FontLayoutTokenLength("x[zzzzzz]",1,true)==8);
            Check("token parser rejects invalid index",CIM2HiDpiV1.FontLayoutTokenLength("A",-1,true)==0);
            Check("token parser honors disabled encoding",CIM2HiDpiV1.FontLayoutTokenLength("[-]",0,false)==0);

            Equal("CJK exact fractional boundary fits",Wrap("\u4E2D\u6587",21,true,false,false),"\u4E2D\u6587");
            Equal("CJK fractional overflow wraps",Wrap("\u4E2D\u6587",20.99f,true,false,false),"\u4E2D\n\u6587");
            Equal("A gap participates in wrapping",Wrap("AA",12.99f,true,false,false),"A\nA");
            Equal("A exact corrected boundary fits",Wrap("AA",13,true,false,false),"AA");
            Equal("native face pair fits original width",Wrap("OO",12,true,false,false),"OO");
            Equal("native face digit pair fits original width",Wrap("OA",12,true,false,false),"OA");
            Equal("native digit face pair fits original width",Wrap("AO",12,true,false,false),"AO");
            Equal("natural gap does not trigger early wrap",Wrap("BB",12,true,false,false),"BB");
            Equal("spaces are preferred over breaking a word",Wrap("AA AA",22,true,false,false),"AA\nAA");
            Equal("long word splits by glyph",Wrap("AAAA",13,true,false,false),"AA\nAA");
            Equal("single line clips by glyph",Wrap("AA AA",22,false,false,false),"AA A");
            Equal("single line stops at explicit newline",Wrap("A\nA",99,false,false,false),"A");
            Equal("multiline truncation drops overflowing current word",Wrap("AA AA",22,true,false,true),"AA ");
            Equal("multiline truncation resumes on explicit next line",Wrap("AAAA\nAA",13,true,false,true),"AA\nAA");
            Equal("multiline truncation also rejects a final overflowing glyph",Wrap("AAA",13,true,false,true),"AA");
            Equal("single line rejects overflowing trailing separator",Wrap("AA ",13,false,false,true),"AA");
            Equal("multiline truncation rejects overflowing trailing separator",Wrap("AA ",13,true,false,true),"AA");
            Equal("tab output contains four real spaces",Wrap("A\tB",40,true,false,false),"A    B");
            Equal("CRLF and unknown controls stay intact",Wrap("A\r\nA\u0001A",99,true,false,false),"A\r\nA\u0001A");
            Equal("empty source lines stay intact",Wrap("A\n\nB",99,true,false,false),"A\n\nB");
            Equal("color tokens are never broken",Wrap("[FF0000]AA[-]",6,true,true,false),"[FF0000]A\nA[-]");
            Equal("color token moves with a wrapped word",Wrap("A [zzzzzz]AA[-]",13,true,true,false),"A\n[zzzzzz]AA[-]");
            Equal("unknown glyph stays zero width in wrapped text",Wrap("A?A",13,true,false,false),"A?A");
            Equal("oversized glyph makes progress without leading blank line",Wrap("AA",1,true,false,false),"A\nA");
            Equal("single-line oversized glyph is clipped",Wrap("A",1,false,false,true),"");
            Equal("subpixel legacy width returns source",Wrap("AA",0.5f,true,false,false),"AA");
            Equal("fitting trailing spaces stay intact",Wrap("A  ",20,true,false,false),"A  ");
            Equal("overflowing trailing space ends the line",Wrap("AA  ",13,true,false,false),"AA\n");
            Near("wrapped line width equals alignment width",Measure(Wrap("AA AA",22,true,false,false),false).x,13/16.0f);
            Near("normalized measure falls back to units for zero size",CIM2HiDpiV1.FontLayoutMeasure("AA",false,0,18,0,Lookup).x,13);
            CheckFlow();
            System.Console.WriteLine("PASS HiDpi text layout checks="+checks);
            return 0;
        }
        catch(Exception error) { System.Console.WriteLine("FAIL "+error);return 1; }
    }
}
