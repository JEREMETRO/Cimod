using System;
using System.Reflection;
using UnityEngine;

internal static class HiDpiFontBootstrap
{
    private static string directory;
    private static Assembly Resolve(object sender,ResolveEventArgs args)
    {
        string name=new AssemblyName(args.Name).Name;
        string file=System.IO.Path.Combine(directory,name+".dll");
        return System.IO.File.Exists(file) ? Assembly.LoadFrom(file) : null;
    }
    public static int Main(string[] args)
    {
        string managed=args[0];
        directory=managed;
        AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
        Assembly.LoadFrom(System.IO.Path.Combine(managed,"UnityEngine.dll"));
        Assembly.LoadFrom(System.IO.Path.Combine(managed,"Assembly-CSharp.dll"));
        try { return HiDpiFontHarness.Run(); }
        catch (Exception error) { System.Console.WriteLine("FAIL "+error.GetType().FullName+" "+error.Message); return 1; }
    }
}

internal static class HiDpiFontHarness
{
    private static int checks;
    private static void Check(string name,bool condition)
    {
        checks++;
        if (!condition) { System.Console.WriteLine("FAIL "+name); Environment.Exit(1); }
    }
    private static void Near(string name,float actual,float expected)
    {
        Check(name+" expected="+expected+" actual="+actual,Math.Abs(actual-expected)<0.00001f);
    }
    private static void BaselineStability()
    {
        BMFont font=new BMFont();font.charSize=16;font.baseOffset=13;
        foreach(char ch in "0A.'")
        {
            BMGlyph g=font.GetGlyph(ch,true);g.width=ch=='.'?4:10;g.height=ch=='.'?3:11;g.advance=ch=='.'?4:10;
        }
        CIM2HiDpiV1.FontTextContext context=new CIM2HiDpiV1.FontTextContext();
        context.metrics=CIM2HiDpiV1.FontNaturalMetrics(font,28,false);context.size=16;context.lineHeight=16;
        float dotOffset,mixedOffset;float dotScale=CIM2HiDpiV1.FontFlowPrepare(context,".",false,100,out dotOffset);
        float mixedScale=CIM2HiDpiV1.FontFlowPrepare(context,"A.",false,100,out mixedOffset);
        Near("legal standalone punctuation retains native font baseline",dotOffset,0);
        Near("legal mixed content retains same font baseline",mixedOffset,0);
        Near("legal content does not need per-label size changes",dotScale,mixedScale);
        BetterList<Vector3> aligned=new BetterList<Vector3>();aligned.Add(new Vector3(9.4f/16,0,0));
        CIM2HiDpiV1.FontAlign(aligned,0,UIFont.Alignment.Right,9.4f,10,16);
        Check("fractional right alignment stays within allocated width",aligned.buffer[0].x*16<=10.00001f);
        BMFont icons=new BMFont();icons.charSize=16;icons.baseOffset=13;
        BMGlyph icon=icons.GetGlyph('A',true);icon.width=16;icon.height=16;icon.advance=16;
        context.metrics=CIM2HiDpiV1.FontNaturalMetrics(icons,28,true);
        float iconOffset;float iconScale=CIM2HiDpiV1.FontFlowPrepare(context,"A",false,100,out iconOffset);
        Near("complete native row does not force smaller text beside icons",iconScale,1);
        Near("native row retains its baseline",iconOffset,0);
        context.lineHeight=12;
        iconScale=CIM2HiDpiV1.FontFlowPrepare(context,"A",false,100,out iconOffset);
        Near("negative line spacing cannot shrink a single line",iconScale,1);
        float multiScale=CIM2HiDpiV1.FontFlowPrepare(context,"A\nA",false,100,out iconOffset);
        Check("negative line spacing still separates multiple complete rows",multiScale*icon.height<=context.lineHeight+.00001f);
        BMFont slots=new BMFont();slots.charSize=13;slots.baseOffset=11;
        slots.GetGlyph('L',true);
        var slotMetrics=CIM2HiDpiV1.FontNaturalMetrics(slots,28,true);
        var empty=CIM2HiDpiV1.FontNaturalMetric(slotMetrics,'L');
        Check("zero source slots cannot invent visible system glyphs",empty.valid&&!empty.ink&&empty.advance==0&&empty.width==0);
        BMGlyph bearing=slots.GetGlyph('x',true);bearing.width=5;bearing.height=7;bearing.advance=0;
        Check("zero-advance real ink is retained",CIM2HiDpiV1.FontNaturalMetric(slotMetrics,'x').ink);
    }
    private static void MeasuredInkSpacing(Color color)
    {
        FieldInfo instance=typeof(Locale).BaseType.GetField("s_instance",BindingFlags.Static|BindingFlags.NonPublic);
        FieldInfo dictionary=typeof(Locale).GetField("m_currentLocaleDictionary",BindingFlags.Instance|BindingFlags.NonPublic);
        object prior=instance.GetValue(null);
        try
        {
            object locale=System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Locale));
            var values=new System.Collections.Generic.Dictionary<string,string>();
            values["GUI_TIMETABLE_NAME_0"]="中汉";values["UNRELATED_KEY"]="丙";
            values["ID_DEFAULT"]="默认";values["ID_OK"]="确定";values["ID_CANCEL"]="取消";
            values["UILABEL_Copy From:"]="复制";values["UILABEL_End time:"]="结束";
            values["UILABEL_Interval:"]="间隔";values["UILABEL_Preferred vehicle size:"]="偏好的";values["UILABEL_Start time:"]="开始";
            dictionary.SetValue(locale,values);instance.SetValue(null,locale);
            string warm=CIM2HiDpiV1.FontWarmText();
            Check("CPU warm text reads the existing locale instance",warm.IndexOf('中')>=0&&warm.IndexOf('汉')>=0);
            Check("CPU warm text limits locale keys to interface groups",warm.IndexOf('丙')<0);
            foreach(char ch in "默认复确定取消结束隔偏好的开始")Check("CPU warming includes common control "+ch,warm.IndexOf(ch)>=0);
            Check("CPU warm text preserves singleton identity",System.Object.ReferenceEquals(instance.GetValue(null),locale));
            string preferred="",many="";
            for(int i=0;i<32;i++)preferred+=(char)(0x4E00+i);
            for(int i=0;i<600;i++)many+=(char)(0x5000+i);
            var expanded=new System.Collections.Generic.Dictionary<string,string>();
            expanded["ID_DEFAULT"]=preferred;expanded["GUI_TIMETABLE_MANY"]=many;
            dictionary.SetValue(locale,expanded);warm=CIM2HiDpiV1.FontWarmText();
            string common=(string)typeof(CIM2HiDpiV1).GetField("HiDpiWarmCommon",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
            Check("CPU common set remains capped and explicit controls come first",common.Length==128 && common.StartsWith(preferred,StringComparison.Ordinal));
            Check("CPU warm text retains its total character bound",warm.Length==512);
            var replacement=new System.Collections.Generic.Dictionary<string,string>();replacement["ID_OK"]="另";
            dictionary.SetValue(locale,replacement);
            Check("CPU warm text follows a replaced locale dictionary",CIM2HiDpiV1.FontWarmText().IndexOf('另')>=0 && CIM2HiDpiV1.FontWarmText().IndexOf(preferred[0])<0);
        }
        finally{instance.SetValue(null,prior);}
        BMFont font=new BMFont();font.charSize=16;font.baseOffset=13;
        CIM2HiDpiV1.FontInkUse original=new CIM2HiDpiV1.FontInkUse();original.bitmap=font;original.bounds=new Rect[65536];
        string digits="0123456789";
        for(int i=0;i<digits.Length;i++)
        {
            char ch=digits[i];BMGlyph glyph=font.GetGlyph(ch,true);
            glyph.width=ch=='1'?7:8;glyph.height=11;glyph.advance=7;glyph.offsetX=ch=='1'?0:-1;glyph.offsetY=3;
            original.bounds[ch]=new Rect(ch=='1'?1:0,4,ch=='1'?5:6,9);
        }
        string refs="Mv\u4E2D\u6C49/";
        Rect[] boxes=new Rect[]{new Rect(0,4,9,9),new Rect(0,6,5,7),new Rect(2,1,9,12),new Rect(2,1,11,12),new Rect(0,3,5,12)};
        int[] advances=new int[]{10,6,14,14,5};
        for(int i=0;i<refs.Length;i++)
        {
            BMGlyph glyph=font.GetGlyph(refs[i],true);glyph.width=(int)boxes[i].width+2;glyph.height=(int)boxes[i].height+2;glyph.advance=advances[i];
            glyph.offsetX=(int)boxes[i].x-1;glyph.offsetY=(int)boxes[i].y-1;original.bounds[refs[i]]=boxes[i];
        }
        string letters="AVToilg";
        Rect[] letterCore=new Rect[]{new Rect(0,4,8,9),new Rect(0,4,7,9),new Rect(0,4,7,9),new Rect(0,6,6,7),new Rect(1,4,1,9),new Rect(1,3,1,10),new Rect(0,6,6,10)};
        for(int i=0;i<letters.Length;i++)
        {
            BMGlyph glyph=font.GetGlyph(letters[i],true);Rect box=letterCore[i];
            glyph.width=(int)box.width+2;glyph.height=(int)box.height+2;glyph.advance=letters[i]=='i'||letters[i]=='l'?3:9;
            glyph.offsetX=(int)box.x-1;glyph.offsetY=(int)box.y-1;original.bounds[letters[i]]=box;
        }
        CIM2HiDpiV1.HiDpiFontInk[font]=original;
        for(int p=28;p<=31;p+=3)
        {
            CIM2HiDpiV1.FontNaturalCache metrics=CIM2HiDpiV1.FontNaturalMetrics(font,p,false);
            BindingFlags cacheFlags=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
            FieldInfo atlasEntries=typeof(CIM2HiDpiV1).GetField("HiDpiGlyphEntryCount",cacheFlags);
            FieldInfo atlasUploads=typeof(CIM2HiDpiV1).GetField("HiDpiGlyphUploads",cacheFlags);
            int entries=(int)atlasEntries.GetValue(null),uploads=(int)atlasUploads.GetValue(null);
            CIM2HiDpiV1.FontWarmMetrics(metrics);
            Check("CPU warming preserves GPU atlas entries at "+p,(int)atlasEntries.GetValue(null)==entries);
            Check("CPU warming performs no GPU upload at "+p,(int)atlasUploads.GetValue(null)==uploads);
            Check("CPU warming keeps a bounded shared text set",metrics.warmedText.Length<=512);
            float latin=CIM2HiDpiV1.FontGlyphScale(font,p);
            float cjk=CIM2HiDpiV1.FontGlyphScale(font,p,false,'中');
            float referenceScale=(original.bounds['0'].height-0.5f)/CIM2HiDpiV1.GlyphVisualReference('0',p).height;
            Near("Western body leaves extra space around native digit height at "+p,latin,referenceScale);
            foreach(char ch in "0123456789AVToilgM/")
                Near("Same-size Western glyphs share a scale "+ch+" at "+p,
                    CIM2HiDpiV1.FontNaturalMetric(metrics,ch).glyphScale,latin);
            foreach(char ch in "中汉")
                Near("Same-size CJK glyphs share a scale "+ch+" at "+p,
                    CIM2HiDpiV1.FontNaturalMetric(metrics,ch).glyphScale,cjk);
            CIM2HiDpiV1.FontTextContext context=new CIM2HiDpiV1.FontTextContext();
            context.metrics=CIM2HiDpiV1.FontNaturalMetrics(font,p,false);context.size=16;context.lineHeight=16;
            CIM2HiDpiV1.FontLayoutMetric zeroMetric=context.Lookup('0'),fourMetric=context.Lookup('4');
            Near("All decimal digits share one natural cell at "+p,zeroMetric.advance,fourMetric.advance);
            const string run="44M/101AVToil\n中汉g\nVV";
            const int width=55;
            float verticalOffset;
            float scale=CIM2HiDpiV1.FontFlowPrepare(context,run,false,width,out verticalOffset);
            Check("overfull text uses a shared positive fit scale at "+p,scale>0&&scale<1);
            BetterList<Vector3> printed=new BetterList<Vector3>();BetterList<Vector2> printedUv=new BetterList<Vector2>();BetterList<Color> printedColor=new BetterList<Color>();
            float lastRight=0;
            int row=0,glyphCount=0;
            Rect expectedUv=new Rect(0.125f,0.25f,0.25f,0.5f);
            for(int n=0;n<=run.Length;n++)
            {
                if(n==run.Length || run[n]=='\n')
                {
                    float extent=CIM2HiDpiV1.HiDpiFontFlowWidths[n]*scale;
                    Check("line contains its final glyph inside the original width at "+p+" row "+row,
                        lastRight<=extent+0.0001f&&extent<=width+0.0001f);
                    row+=context.lineHeight;
                    lastRight=0;
                    continue;
                }
                char ch=run[n];
                BMGlyph glyph=font.GetGlyph(ch);
                CIM2HiDpiV1.GlyphBitmap raw=CIM2HiDpiV1.GlyphVisualReference(ch,p);
                CIM2HiDpiV1.FontLayoutMetric metric=context.Lookup(ch);
                CharacterInfo info=new CharacterInfo();
                info.width=raw.advance;info.vert=new Rect(raw.left,raw.top,raw.width,-raw.height);info.uv=expectedUv;
                int begin=printed.size;
                CIM2HiDpiV1.FontNaturalQuad(context,ch,info,glyph,metric.glyphScale,context.metrics.westernBaseline,
                    CIM2HiDpiV1.HiDpiFontFlowPens[n],row,color,printed,printedUv,printedColor);
                CIM2HiDpiV1.FontFlowQuad(printed,begin,scale,verticalOffset,row,context.size);
                string at=" at "+p+" index "+n;
                Check("each glyph emits one complete quad"+at,printed.size==begin+4&&printedUv.size==begin+4&&printedColor.size==begin+4);
                Vector3 topRight=printed.buffer[begin],bottomLeft=printed.buffer[begin+2];
                float left=bottomLeft.x*context.size,right=topRight.x*context.size;
                float top=-topRight.y*context.size,bottom=-bottomLeft.y*context.size;
                Check("visible outlines remain separated"+at,left>=-0.0001f&&(lastRight==0 || left>lastRight));
                Check("glyph remains in the original line box"+at,top>=row-0.0001f&&bottom<=row+context.lineHeight+0.0001f);
                Near("every glyph width uses the same whole-label scale"+at,right-left,raw.width*metric.glyphScale*scale);
                Near("every glyph height uses the same whole-label scale"+at,bottom-top,raw.height*metric.glyphScale*scale);
                Vector2 uvTopRight=printedUv.buffer[begin],uvBottomRight=printedUv.buffer[begin+1];
                Vector2 uvBottomLeft=printedUv.buffer[begin+2],uvTopLeft=printedUv.buffer[begin+3];
                Check("quad keeps all four original atlas corners"+at,
                    uvTopRight.x==expectedUv.xMax&&uvTopRight.y==expectedUv.yMax&&
                    uvBottomRight.x==expectedUv.xMax&&uvBottomRight.y==expectedUv.yMin&&
                    uvBottomLeft.x==expectedUv.xMin&&uvBottomLeft.y==expectedUv.yMin&&
                    uvTopLeft.x==expectedUv.xMin&&uvTopLeft.y==expectedUv.yMax);
                lastRight=right;
                glyphCount++;
            }
            Check("the original three lines retain every glyph at "+p,row==3*context.lineHeight&&glyphCount==run.Length-2);
        }
    }
    private static bool MissingLabelRejectsBeforeProvider()
    {
        // Execute the real compiled guard prefix. Stop before any effectful
        // provider/native call rather than constructing counterfeit Unity
        // objects. This catches the former null-context route into FontReady.
        MethodInfo method=typeof(CIM2HiDpiV1).GetMethod("FontPrint");
        byte[] code=method.GetMethodBody().GetILAsByteArray();
        object[] stack=new object[16],locals=new object[16];
        int sp=0,pc=0;
        for (int step=0;step<64 && pc<code.Length;step++)
        {
            byte op=code[pc++];
            if (op==0x00) continue;
            if (op==0x14) { stack[sp++]=null; continue; }
            if (op>=0x06 && op<=0x09) { stack[sp++]=locals[op-0x06]; continue; }
            if (op>=0x0A && op<=0x0D) { locals[op-0x0A]=stack[--sp]; continue; }
            if (op==0x02) { stack[sp++]=new object(); continue; } // Valid source sentinel.
            if (op==0x16) { stack[sp++]=false; continue; }
            if (op==0x7E || op==0x80)
            {
                int token=BitConverter.ToInt32(code,pc); pc+=4;
                FieldInfo field=method.Module.ResolveField(token);
                if (field.Name!="HiDpiFontCurrentLabel") return false;
                if (op==0x7E) stack[sp++]=field.GetValue(null);
                else field.SetValue(null,stack[--sp]);
                continue;
            }
            if (op==0x28)
            {
                int token=BitConverter.ToInt32(code,pc); pc+=4;
                MethodBase call=method.Module.ResolveMethod(token);
                bool nullComparison=call.Name=="ReferenceEquals" && call.DeclaringType==typeof(object);
                nullComparison|=call.Name=="op_Equality" && call.DeclaringType.FullName=="UnityEngine.Object";
                if (!nullComparison) return false; // A provider/native boundary was reached.
                object right=stack[--sp],left=stack[--sp];
                stack[sp++]=System.Object.ReferenceEquals(left,right);
                continue;
            }
            if (op==0x2C || op==0x2D || op==0x39 || op==0x3A)
            {
                int offset;
                if (op==0x2C || op==0x2D) offset=(sbyte)code[pc++];
                else { offset=BitConverter.ToInt32(code,pc); pc+=4; }
                bool value=Convert.ToBoolean(stack[--sp]);
                if (value==(op==0x2D || op==0x3A)) pc+=offset;
                continue;
            }
            if (op==0x2A) return sp==1 && !Convert.ToBoolean(stack[--sp]);
            throw new InvalidOperationException("Unhandled guard IL opcode "+op.ToString("X2"));
        }
        return false;
    }
    public static int Run()
    {
        Check("default face is regular UI",CIM2HiDpiV1.HiDpiFontFamily=="Microsoft YaHei UI");
        CIM2HiDpiV1.HiDpiFontCurrentLabel=null;
        Check("replacement/direct Print rejects missing label before provider",MissingLabelRejectsBeforeProvider());
        CIM2HiDpiV1.FontPanel panel=new CIM2HiDpiV1.FontPanel();
        CIM2HiDpiV1.FontRun background=new CIM2HiDpiV1.FontRun(),textRun=new CIM2HiDpiV1.FontRun(),mask=new CIM2HiDpiV1.FontRun();
        background.owner=textRun.owner=mask.owner=panel;
        background.distance=textRun.distance=mask.distance=5;
        background.sequence=0;textRun.sequence=1;mask.sequence=2;
        Check("background precedes its text",CIM2HiDpiV1.FontCompareRuns(background,textRun)<0);
        Check("later mask covers earlier text",CIM2HiDpiV1.FontCompareRuns(textRun,mask)<0);
        mask.distance=4;
        Check("nearer panel geometry follows farther geometry",CIM2HiDpiV1.FontCompareRuns(mask,textRun)>0);
        int actual=CIM2HiDpiV1.FontRasterSize(28.1f);
        Check("raster size must cover actual pixels",actual==29);
        Check("175 percent 16px requests 28 pixels",CIM2HiDpiV1.FontRasterSize(28)==28);
        Check("raster invalid fallback",CIM2HiDpiV1.FontRasterSize(Single.NaN)==16);
        Check("raster large values are capped before integer conversion",CIM2HiDpiV1.FontRasterSize(Single.MaxValue)==256);
        Color[] stack=new Color[16]; stack[0]=new Color(0.4f,0.3f,0.2f,0.5f); int count=1;
        Check("encoded color consumed",CIM2HiDpiV1.FontColorToken("[FF8040]",0,stack,ref count)==8 && count==2);
        Near("color red",stack[1].r,1); Near("color green",stack[1].g,128/255.0f);
        Near("color alpha preserved",stack[1].a,0.5f);
        Check("nested color consumed",CIM2HiDpiV1.FontColorToken("[00FF00]",0,stack,ref count)==8 && count==3);
        Check("color pop",CIM2HiDpiV1.FontColorToken("[-]",0,stack,ref count)==3 && count==2);
        Near("color restored",stack[count-1].r,1);
        Check("incomplete color is literal",CIM2HiDpiV1.FontColorToken("[FF]",0,stack,ref count)==0 && count==2);
        count=1; Check("root color pop never underflows",CIM2HiDpiV1.FontColorToken("[-]",0,stack,ref count)==3 && count==1);
        BetterList<Vector3> vertices=new BetterList<Vector3>();
        BetterList<Vector2> uvs=new BetterList<Vector2>();
        BetterList<Color> colors=new BetterList<Color>();
        CharacterInfo info=new CharacterInfo();
        info.vert=new Rect(2,20,16,-22); info.uv=new Rect(0.1f,0.2f,0.3f,0.4f); info.width=20;
        BMGlyph glyph=new BMGlyph(); glyph.advance=10;
        glyph.offsetX=1; glyph.offsetY=2; glyph.width=8; glyph.height=11;
        CIM2HiDpiV1.FontQuad(info,glyph,16,0.5f,12,3,0,stack[0],vertices,uvs,colors);
        Check("one quad has four matching streams",vertices.size==4 && uvs.size==4 && colors.size==4);
        Near("quad right preserves BM advance",vertices.buffer[0].x,0.75f);
        Near("quad left preserves dynamic bearing",vertices.buffer[3].x,0.25f);
        Near("quad baseline top",vertices.buffer[0].y,-0.125f);
        Near("quad baseline bottom",vertices.buffer[1].y,-0.8125f);
        Near("UV top right u",uvs.buffer[0].x,0.4f); Near("UV top right v",uvs.buffer[0].y,0.6f);
        Near("UV bottom right u",uvs.buffer[1].x,0.4f); Near("UV bottom right v",uvs.buffer[1].y,0.2f);
        info.flipped=true;
        CIM2HiDpiV1.FontQuad(info,glyph,16,0.5f,12,3,16,stack[0],vertices,uvs,colors);
        Near("next line exactly one original BM em",vertices.buffer[4].y,-1.125f);
        Near("flipped UV keeps top right",uvs.buffer[4].x,0.4f);
        Near("flipped UV bottom right swaps diagonal",uvs.buffer[5].x,0.1f);
        Near("flipped UV bottom right v",uvs.buffer[5].y,0.6f);
        Near("flipped UV top left u",uvs.buffer[7].x,0.4f);
        Near("flipped UV top left v",uvs.buffer[7].y,0.2f);
        float left=vertices.buffer[0].x;
        CIM2HiDpiV1.FontAlign(vertices,4,(UIFont.Alignment)1,10,30,16);
        Near("alignment leaves prior line unchanged",vertices.buffer[0].x,left);
        Near("center alignment original BM pixel rounding",vertices.buffer[4].x,1.375f);
        CIM2HiDpiV1.FontAlign(vertices,4,(UIFont.Alignment)2,40,30,16);
        Near("negative alignment clamped",vertices.buffer[4].x,1.375f);
        BetterList<Vector3> natural=new BetterList<Vector3>();
        BetterList<Vector2> naturalUvs=new BetterList<Vector2>();
        BetterList<Color> naturalColors=new BetterList<Color>();
        // The reference gives one shared font scale. A narrow original advance
        // changes placement, never the outline's horizontal scale.
        glyph.advance=8;
        CIM2HiDpiV1.FontQuad(info,glyph,16,0.5f,12,3,0,stack[0],natural,naturalUvs,naturalColors);
        float naturalWidth=natural.buffer[0].x-natural.buffer[3].x;
        float naturalHeight=natural.buffer[0].y-natural.buffer[1].y;
        Near("GDI outline keeps its natural width/height",naturalWidth/naturalHeight,16/22.0f);
        Check("replacement ink stays within original visible height",naturalHeight<=11/16.0f+0.00001f);
        Check("replacement ink stays within original visible width",naturalWidth<=8/16.0f+0.00001f);
        Near("render density does not enlarge logical text",naturalHeight,11/16.0f);
        Near("narrow BM advance centers natural GDI cell",natural.buffer[3].x,3/16.0f);
        // HUD providers expand the atlas rectangle for an outline. Calibration
        // comes from raw font ink, so the padding must remain outside the ink.
        info.vert=new Rect(0,22,20,-26);
        CIM2HiDpiV1.FontQuad(info,glyph,16,0.5f,12,3,0,stack[0],natural,naturalUvs,naturalColors);
        Near("outline expands left without shrinking ink",natural.buffer[7].x,natural.buffer[3].x-1/16.0f);
        Near("outline expands top without shrinking ink",natural.buffer[4].y,natural.buffer[0].y+1/16.0f);
        Near("outline retains natural expanded height",natural.buffer[4].y-natural.buffer[5].y,13/16.0f);
        CIM2HiDpiV1.HiDpiFontDirty=false;
        CIM2HiDpiV1.FontTextureRebuilt();
        Check("texture rebuild requests deferred refresh",CIM2HiDpiV1.HiDpiFontDirty && CIM2HiDpiV1.HiDpiFontVersion==1);
        CIM2HiDpiV1.GlyphBitmap sample=new CIM2HiDpiV1.GlyphBitmap();
        sample.width=2; sample.height=2; sample.alpha=new byte[] { 0,64,128,255 };
        Color[] upload=CIM2HiDpiV1.GlyphUploadPixels(sample);
        Near("GDI top-down pixels become Unity bottom-up",upload[0].a,128/255.0f);
        Near("GDI bottom right alpha retained",upload[1].a,1);
        Near("GDI top left alpha retained",upload[2].a,0);
        Near("transparent glyph pixels retain white RGB",upload[2].r,1);
        try
        {
            CIM2HiDpiV1.GlyphBitmap bitmap;
            Check("GDI rasterizes 28px Chinese glyph",CIM2HiDpiV1.GlyphRaster('\u4E2D',28,out bitmap));
            Check("GDI Chinese has ink and advance",bitmap.width>10 && bitmap.height>10 && bitmap.advance>=20);
            IntPtr weightMetrics=CIM2HiDpiV1.GlyphBuffer(60);
            try {
                Check("regular native metrics available",CIM2HiDpiV1.GetTextMetricsW(CIM2HiDpiV1.GlyphGetFont(28).dc,weightMetrics));
                int nativeWeight=System.Runtime.InteropServices.Marshal.ReadInt32(weightMetrics,28);
                Check("actual selected font uses regular weight",nativeWeight==400);
                System.Console.WriteLine("regular actual weight="+nativeWeight+" face="+CIM2HiDpiV1.HiDpiGlyphFace);
            } finally {System.Runtime.InteropServices.Marshal.FreeHGlobal(weightMetrics);}

            Check("GDI bitmap rows match dimensions",bitmap.alpha.Length==bitmap.width*bitmap.height);
            bool partial=false,solid=false;
            for (int i=0;i<bitmap.alpha.Length;i++) { if (bitmap.alpha[i]>0 && bitmap.alpha[i]<255) partial=true; if (bitmap.alpha[i]==255) solid=true; }
            Check("GDI Chinese contains solid ink",solid);
            Check("GDI caches one HFONT per pixel size",CIM2HiDpiV1.HiDpiGlyphFontCount==1);
            Check("GDI same-size Latin raster",CIM2HiDpiV1.GlyphRaster('A',28,out sample));
            partial=false;
            for (int i=0;i<sample.alpha.Length;i++) if (sample.alpha[i]>0 && sample.alpha[i]<255) partial=true;
            Check("GDI diagonal edges contain grayscale coverage",partial);
            Check("GDI caches separate same-size contexts by script",CIM2HiDpiV1.HiDpiGlyphFontCount==2);
            Check("packaged Latin face matches the chosen family",CIM2HiDpiV1.HiDpiLatinGlyphFace=="IBM Plex Sans");
            System.Console.WriteLine("regular Latin actual face="+CIM2HiDpiV1.HiDpiLatinGlyphFace);
            foreach(int pixels in new int[]{9,10,11,12,14})
            {
                CIM2HiDpiV1.GlyphBitmap number,letter;
                Check("small digits and Latin letters render at "+pixels,
                    CIM2HiDpiV1.GlyphRaster('0',pixels,out number) && CIM2HiDpiV1.GlyphRaster('O',pixels,out letter));
                Check("small slash renders at "+pixels,CIM2HiDpiV1.GlyphRaster('/',pixels,out number) && number.height>0);
            }
            // Original sharedassets1 UIFont metrics: 16px line box, baseline
            // 13; M=11x11, 0=8x11, Chinese=14x14. Western body height
            // follows the original digit and calibrates all Western glyphs.
            BMFont original=new BMFont(); original.charSize=16; original.baseOffset=13;
            BMGlyph cap=original.GetGlyph('M',true); cap.width=11; cap.height=11;
            BMGlyph digit=original.GetGlyph('0',true); digit.width=8; digit.height=11;
            BMGlyph chinese=original.GetGlyph('\u4E2D',true); chinese.width=14; chinese.height=14; chinese.advance=14;
            BMGlyph narrow=original.GetGlyph('v',true);narrow.width=1;narrow.height=9;narrow.advance=2;
            BMGlyph four=original.GetGlyph('4',true);four.width=8;four.height=11;four.advance=7;
            float sharedScale=CIM2HiDpiV1.FontGlyphScale(original,28);
            CIM2HiDpiV1.GlyphBitmap narrowRaster=CIM2HiDpiV1.GlyphVisualReference('v',28);
            float narrowScale=CIM2HiDpiV1.FontGlyphScale(original,28,false,'v');
            Near("narrow original cell keeps the shared Western scale",narrowScale,sharedScale);
            Check("narrow original cell allows the full outline to overhang",narrowScale*narrowRaster.width>narrow.width);
            CIM2HiDpiV1.GlyphBitmap chineseVisual=CIM2HiDpiV1.GlyphVisualReference('\u4E2D',28);
            Check("Chinese reference calibrates to its script body",chineseVisual.height*CIM2HiDpiV1.FontGlyphScale(original,28,false,'\u4E2D')<=14.0001f);
            Check("font calibration reuses both same-size contexts",CIM2HiDpiV1.HiDpiGlyphFonts[28]!=null && CIM2HiDpiV1.HiDpiLatinGlyphFonts[28]!=null);
            BMFont empty=new BMFont(); empty.charSize=16;
            Near("missing reference uses GDI line box instead of full em",CIM2HiDpiV1.FontGlyphScale(empty,28),16.0f/(bitmap.ascent+bitmap.descent));
            CIM2HiDpiV1.GlyphBitmap lower;
            Check("lowercase reference rasterizes",CIM2HiDpiV1.GlyphRaster('g',28,out lower));
            CharacterInfo lowerInfo=new CharacterInfo(); lowerInfo.width=lower.advance;
            lowerInfo.vert=new Rect(lower.left,lower.top,lower.width,-lower.height);
            BMGlyph lowerBm=new BMGlyph(); lowerBm.width=8; lowerBm.height=12; lowerBm.advance=7;
            int lowerStart=natural.size;
            CIM2HiDpiV1.FontQuad(lowerInfo,lowerBm,16,sharedScale,13,0,0,stack[0],natural,naturalUvs,naturalColors);
            Near("lowercase keeps the shared baseline and descender",natural.buffer[lowerStart+1].y,(-13+(lower.top-lower.height)*sharedScale)/16);
            Near("lowercase uses the same scale as capitals",natural.buffer[lowerStart].y-natural.buffer[lowerStart+1].y,lower.height*sharedScale/16);
            MethodInfo hudScaleMethod=typeof(CIM2HiDpiV1).GetMethod("FontGlyphScale",BindingFlags.Static|BindingFlags.NonPublic,null,new Type[]{typeof(BMFont),typeof(int),typeof(bool)},null);
            Check("HUD has a core-aware metrics path",hudScaleMethod!=null);
            BMFont hud=new BMFont();hud.charSize=13;hud.baseOffset=11;
            BMGlyph hudZero=hud.GetGlyph('0',true);hudZero.width=7;hudZero.height=10;hudZero.advance=6;hudZero.offsetX=-1;hudZero.offsetY=2;
            BMGlyph hudFour=hud.GetGlyph('4',true);hudFour.width=7;hudFour.height=10;hudFour.advance=6;hudFour.offsetX=-1;hudFour.offsetY=2;
            float hudScale=CIM2HiDpiV1.FontGlyphScale(hud,28,true,'0');
            CIM2HiDpiV1.GlyphBitmap zero=CIM2HiDpiV1.GlyphVisualReference('0',28);
            Rect hudInk=CIM2HiDpiV1.FontInkRect(hud,'0',hudZero);
            System.Console.WriteLine("HUD 0 ink "+(zero.width*hudScale)+"x"+(zero.height*hudScale)+" inside "+hudInk.width+"x"+hudInk.height);
            Check("HUD digit matches original ink height within half a pixel",Math.Abs(zero.height*hudScale-hudInk.height)<=0.50001f);
            Near("HUD digits share the same font-size scale",CIM2HiDpiV1.FontGlyphScale(hud,28,true,'4'),hudScale);
            CharacterInfo zeroInfo=new CharacterInfo();zeroInfo.width=zero.advance;zeroInfo.vert=new Rect(zero.left,zero.top,zero.width,-zero.height);
            float hudBaseline=CIM2HiDpiV1.FontWesternBaseline(hud,28,true);
            BetterList<Vector3> anchored=new BetterList<Vector3>();BetterList<Vector2> anchorUvs=new BetterList<Vector2>();BetterList<Color> anchorColors=new BetterList<Color>();
            CIM2HiDpiV1.FontQuad(zeroInfo,hudZero,13,hudScale,hudBaseline,0,0,stack[0],anchored,anchorUvs,anchorColors);
            float hudCenter=-(anchored.buffer[0].y+anchored.buffer[1].y)*0.5f*hud.charSize;
            Check("HUD digit body stays centered vertically on the reference line",Math.Abs(hudCenter-hud.charSize*0.5f)<=0.25001f);
            MeasuredInkSpacing(stack[0]);BaselineStability();
            Check("GDI missing glyph rejected",!CIM2HiDpiV1.GlyphRaster('\uFFFF',28,out sample));
            Check("GDI surrogate rejected",!CIM2HiDpiV1.GlyphRaster('\uD800',28,out sample));
            Check("GDI invalid size rejected",!CIM2HiDpiV1.GlyphRaster('A',0,out sample));
            CIM2HiDpiV1.FontInkUse liveHudInk=new CIM2HiDpiV1.FontInkUse();
            liveHudInk.bitmap=hud;liveHudInk.hud=true;liveHudInk.bounds=new Rect[49];
            liveHudInk.bounds['0']=new Rect(0,2,6,8);
            CIM2HiDpiV1.HiDpiFontInk[hud]=liveHudInk;
            CIM2HiDpiV1.FontNaturalCache liveHudMetrics=CIM2HiDpiV1.FontNaturalMetrics(hud,28,true);
            float beforeReleaseScale=CIM2HiDpiV1.FontGlyphScale(hud,28,true,'0');
            float beforeReleaseAdvance=CIM2HiDpiV1.FontNaturalMetric(liveHudMetrics,'0').advance;
            // The menu failure path sets this flag then releases its provider;
            // a still-active HUD must retain its calibrated ink and metrics.
            CIM2HiDpiV1.HiDpiFontDisabled=true;CIM2HiDpiV1.GlyphRelease();
            Check("menu provider failure retains live HUD ink",System.Object.ReferenceEquals(CIM2HiDpiV1.HiDpiFontInk[hud],liveHudInk));
            Check("menu provider failure retains live HUD metrics",System.Object.ReferenceEquals(CIM2HiDpiV1.FontNaturalMetrics(hud,28,true),liveHudMetrics));
            Check("menu provider failure preserves HUD scale",Math.Abs(CIM2HiDpiV1.FontGlyphScale(hud,28,true,'0')-beforeReleaseScale)<0.000001f);
            Check("menu provider failure preserves HUD advance",CIM2HiDpiV1.FontNaturalMetric(liveHudMetrics,'0').advance==beforeReleaseAdvance);
            System.Console.WriteLine("GDI Chinese 28px: "+bitmap.width+"x"+bitmap.height+" origin="+bitmap.left+","+bitmap.top+" advance="+bitmap.advance+" ascent/descent="+bitmap.ascent+"/"+bitmap.descent+" family="+CIM2HiDpiV1.HiDpiFontFamily+" actualFace="+CIM2HiDpiV1.HiDpiGlyphFace);
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"zhong-28.alpha"),bitmap.alpha);
            System.IO.File.WriteAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"zhong-28.size"),bitmap.width+" "+bitmap.height);
        }
        finally { CIM2HiDpiV1.GlyphRelease(); }
        Check("GDI resources released",CIM2HiDpiV1.HiDpiGlyphFontCount==0);
        System.Console.WriteLine("PASS HiDpi font pure geometry checks="+checks);
        return 0;
    }
}

public static partial class CIM2HiDpiV1 { internal static int HiDpiViewportGeneration; internal static void FontRefreshViewport(){} internal static void FontRefreshViewport(bool force){} internal static void FontRefreshPanelViewport(UIPanel panel){} internal static bool HiDpiActive(){return true;} internal static void HiDpiApplyPreference(){} internal static void WindowTick(){} internal static void FontObserveDisplay(){} internal static float HudScale(){return Scale();} public static float Scale() { return 1.75f; } }

public static partial class CIM2HiDpiV1 {internal static int Width(){return 960;}}
