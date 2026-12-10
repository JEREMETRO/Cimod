using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Collections;

internal static class HiDpiDirectWriteBootstrap
{
    private static string directory;
    private static Assembly Resolve(object sender,ResolveEventArgs args)
    {
        string file=System.IO.Path.Combine(directory,new AssemblyName(args.Name).Name+".dll");
        return System.IO.File.Exists(file)?Assembly.LoadFrom(file):null;
    }
    public static int Main(string[] args)
    {
        directory=args[0];AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
        Assembly.LoadFrom(System.IO.Path.Combine(directory,"UnityEngine.dll"));
        Assembly target=args.Length>1?Assembly.LoadFile(System.IO.Path.GetFullPath(args[1])):Assembly.GetExecutingAssembly();
        try{return HiDpiDirectWriteHarness.Run(target);}
        catch(Exception error){Console.WriteLine("FAIL "+error);return 1;}
    }
}

internal static class HiDpiDirectWriteHarness
{
    private static Type helper;
    private static int checks;
    private const BindingFlags Flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    private static void Check(string name,bool value)
    {checks++;if(!value)throw new InvalidOperationException(name);}
    private static object Call(string name,params object[] args)
    {return helper.GetMethod(name,Flags).Invoke(null,args);}
    private static object Get(string name){return helper.GetField(name,Flags).GetValue(null);}
    private static void Set(string name,object value){helper.GetField(name,Flags).SetValue(null,value);}
    private static object Field(object instance,string name)
    {return instance.GetType().GetField(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).GetValue(instance);}
    private static int Number(object instance,string name){return (int)Field(instance,name);}
    private static byte[] Alpha(object bitmap){return (byte[])Field(bitmap,"alpha");}
    private static object Draw(char ch,int pixels,float scale,float phaseX,float phaseY)
    {
        object[] args={ch,pixels,scale,phaseX,phaseY,null};
        Check("draw raster succeeds for U+"+((int)ch).ToString("X4"),(bool)Call("GlyphDrawRaster",args));
        Check("successful raster returns mask",args[5]!=null);
        object bitmap=args[5];
        Check("complete alpha storage",Alpha(bitmap).Length==Number(bitmap,"width")*Number(bitmap,"height"));
        Check("draw masks do not replace layout advance",Number(bitmap,"advance")==0);
        return bitmap;
    }
    private static bool Same(byte[] a,byte[] b)
    {
        if(a.Length!=b.Length)return false;
        for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;
        return true;
    }
    private static byte[] Clone(byte[] source){return (byte[])source.Clone();}
    private static long Mass(object bitmap)
    {long value=0;foreach(byte b in Alpha(bitmap))value+=b;return value;}
    private static void Invalid(char ch,int pixels,float scale,float px,float py)
    {
        object[] args={ch,pixels,scale,px,py,new object()};
        // Reflection requires the actual out type, even when replacing a stale value.
        args[5]=null;
        Check("invalid request falls back",!(bool)Call("GlyphDrawRaster",args));
        Check("fallback does not publish a partial mask",args[5]==null);
    }
    public static int Run(Assembly target)
    {
        helper=target.GetType("CIM2HiDpiV1",true);
        Check("DirectWrite raster backend is present",helper.GetMethod("GlyphDrawRaster",Flags)!=null);
        Check("DirectWrite release lifecycle is present",helper.GetMethod("GlyphDrawRelease",Flags)!=null);
        try
        {
            Invalid('A',0,1,0,0);Invalid('A',257,1,0,0);Invalid('\uD800',24,1,0,0);
            Invalid('\n',24,1,0,0);Invalid('A',24,0,0,0);Invalid('A',24,Single.NaN,0,0);
            Invalid('A',24,1,Single.PositiveInfinity,0);Invalid('A',24,1,0,Single.NaN);
            Invalid('A',24,Single.MaxValue,0,0);
            object reference=Call("GlyphReference",'g',16);
            Check("reference glyph available",reference!=null);
            byte[] referenceAlpha=Clone(Alpha(reference));
            int referenceWidth=Number(reference,"width"),referenceHeight=Number(reference,"height"),referenceTop=Number(reference,"top"),referenceAdvance=Number(reference,"advance");
            object zero=Draw('0',16,.75f,0,0);
            bool gray=false,solid=false;foreach(byte a in Alpha(zero)){if(a>0&&a<255)gray=true;if(a==255)solid=true;}
            Check("native grayscale mask has antialiased edges",gray);
            Check("native grayscale mask contains solid ink",solid);
            Check("GDI Latin minimum ppem is reused",Get("HiDpiLatinGlyphFace").Equals("IBM Plex Sans"));
            Check("one face reused for the existing Latin DC",((Hashtable)Get("HiDpiDrawFaces")).Count==1);
            object explicit24=Draw('0',24,.75f,0,0);
            Check("small Latin requests use the 24ppem reference outline",Same(Alpha(zero),Alpha(explicit24))&&Number(zero,"left")==Number(explicit24,"left")&&Number(zero,"top")==Number(explicit24,"top")&&Number(zero,"width")==Number(explicit24,"width"));
            object descender=Draw('g',16,.75f,0,0);
            Check("full descender support extends below baseline",Number(descender,"height")-Number(descender,"top")>0);
            Check("descender has ink in its bottom support row",BottomInk(descender));
            object chinese=Draw('\u4E2D',24,.675f,0,0);
            object complex=Draw('\u5F71',24,.675f,.5f,.25f);
            Check("Chinese complete mask has ink",Mass(chinese)>5000&&Mass(complex)>5000);
            Check("Chinese and Latin use independent physical faces",((Hashtable)Get("HiDpiDrawFaces")).Count==2);
            object shifted=Draw('0',16,.75f,.5f,0);
            Check("horizontal fractional origin changes native coverage",!Same(Alpha(zero),Alpha(shifted)));
            object vertical=Draw('0',16,.75f,0,.5f);
            Check("vertical fractional origin changes native coverage",Number(zero,"top")!=Number(vertical,"top")||!Same(Alpha(zero),Alpha(vertical)));
            object negative=Draw('g',16,.75f,-.5f,-.25f);
            Check("negative fractional origins retain descending ink",Number(negative,"height")-Number(negative,"top")>0&&BottomInk(negative));
            object translated=Draw('0',16,.75f,2,-3);
            Check("integer translation preserves mask dimensions",Number(translated,"width")==Number(zero,"width")&&Number(translated,"height")==Number(zero,"height"));
            Check("integer translation retains all coverage",Same(Alpha(zero),Alpha(translated)));
            Check("integer translation returns complete screen bounds",Number(translated,"left")==Number(zero,"left")+2&&Number(translated,"top")==Number(zero,"top")+3);
            Invalid('\uFFFF',24,1,0,0);
            Check("missing glyph does not disable subsequent raster",Draw('0',16,.75f,0,0)!=null);
            Check("draw raster retains reference identity",Object.ReferenceEquals(reference,Call("GlyphReference",'g',16)));
            Check("draw raster does not mutate reference coverage",Same(referenceAlpha,Alpha(reference)));
            Check("draw raster does not mutate reference geometry",Number(reference,"width")==referenceWidth&&Number(reference,"height")==referenceHeight&&Number(reference,"top")==referenceTop&&Number(reference,"advance")==referenceAdvance);
            foreach(char visualChar in "Ag09中影")
            {
                object metric=Call("GlyphReference",visualChar,18);
                object visual=Call("GlyphVisualReference",visualChar,18);
                object expected=Draw(visualChar,18,1,0,0);
                Check("source atlas uses accepted natural mask "+visualChar,visual!=null&&Same(Alpha(visual),Alpha(expected))&&Number(visual,"width")==Number(expected,"width")&&Number(visual,"height")==Number(expected,"height")&&Number(visual,"left")==Number(expected,"left")&&Number(visual,"top")==Number(expected,"top"));
                Check("visual mask preserves layout advance and line metrics "+visualChar,Number(visual,"advance")==Number(metric,"advance")&&Number(visual,"ascent")==Number(metric,"ascent")&&Number(visual,"descent")==Number(metric,"descent"));
                Check("visual mask shares cached identity "+visualChar,Object.ReferenceEquals(visual,Call("GlyphVisualReference",visualChar,18)));
            }
            Console.WriteLine("NATIVE draw zero="+Number(zero,"width")+"x"+Number(zero,"height")+" g="+Number(descender,"width")+"x"+Number(descender,"height")+" baseline="+Number(descender,"top")+" face="+Get("HiDpiLatinGlyphFace")+" processBits="+(IntPtr.Size*8)+" runtime="+Environment.Version);
            Call("GlyphDrawRelease");
            Check("release clears physical font face cache",((Hashtable)Get("HiDpiDrawFaces")).Count==0);
            Check("release clears factory and interop",Get("HiDpiDrawFactory").Equals(IntPtr.Zero)&&Get("HiDpiDrawInterop").Equals(IntPtr.Zero));
            Call("GlyphDrawRelease");
            Check("release is idempotent",((Hashtable)Get("HiDpiDrawFaces")).Count==0);
            Check("release permits later native initialization",Draw('0',16,.75f,0,0)!=null);
            Call("GlyphDrawRelease");
            // Exercise the state left after an unavailable Factory2 probe.
            Set("HiDpiDrawAttempted",true);
            Invalid('0',16,.75f,0,0);
            bool raised=false;
            try{Call("GlyphVisualReference",'W',18);}
            catch(TargetInvocationException error){raised=error.InnerException is InvalidOperationException;}
            Check("supported source raster failure enters provider recovery instead of caching a missing glyph",raised);
            string diagnostic=Convert.ToString(Get("HiDpiDrawLastFailure"));
            Check("failure report identifies the original character and raster stage",diagnostic.IndexOf("U+0057")>=0&&diagnostic.IndexOf("stage=factory")>=0&&diagnostic.IndexOf("rasterPx=24")>=0);
            Check("source recovery carries the actionable raster diagnostic",Convert.ToString(Get("HiDpiGlyphLastSourceFailure")).IndexOf("U+0057")>=0);
            Check("unavailable backend leaves GDI references usable",Call("GlyphReference",'g',16)!=null);
            Call("GlyphDrawRelease");
            Check("a fresh lifecycle can recover from unavailability",Draw('0',16,.75f,0,0)!=null);
        }
        finally{Call("GlyphDrawRelease");Call("GlyphRelease");}
        Check("GDI fonts released after draw faces",(int)Get("HiDpiGlyphFontCount")==0);
        Console.WriteLine("PASS DirectWrite grayscale complete-support masks checks="+checks+" target="+target.GetName().Name);
        return 0;
    }
    private static bool BottomInk(object bitmap)
    {
        int width=Number(bitmap,"width"),height=Number(bitmap,"height");byte[] data=Alpha(bitmap);
        if(width<=0||height<=0)return false;
        for(int x=0;x<width;x++)if(data[(height-1)*width+x]>0)return true;
        return false;
    }
}

// Only non-native boundaries needed by the isolated production glyph files.
// The game template builds with its real versions in the integrated suite.
public static partial class CIM2HiDpiV1
{
    internal static void FontDrawClear(){}
    internal static void FontMemoryClear(){}
    internal static void FontDrawReset(){}

    internal static string HiDpiFontFamily="Microsoft YaHei UI";
    static CIM2HiDpiV1(){HiDpiGlyphCanRepack=false;HiDpiGlyphRebuilding=false;}
    internal static string FontChooseFamily(){return HiDpiFontFamily;}
    internal static void FontTextureRebuilt(){}
}
