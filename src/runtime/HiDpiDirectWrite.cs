using System;
using System.Collections;
using System.Runtime.InteropServices;

public static partial class CIM2HiDpiV1
{
    // Layout continues to use GlyphReference. These masks are final device
    // pixels, with full native support bounds, for an independent draw atlas.
    internal static IntPtr HiDpiDrawFactory,HiDpiDrawInterop;
    internal static bool HiDpiDrawAttempted;
    internal static Hashtable HiDpiDrawFaces=new Hashtable();
    internal static int HiDpiDrawFailures;
    internal static string HiDpiDrawLastFailure="",HiDpiDrawInitError="";
    private static int HiDpiDrawFaceResult;

    [DllImport("dwrite.dll",CallingConvention=CallingConvention.Winapi)]
    private static extern int DWriteCreateFactory(uint kind,IntPtr iid,out IntPtr factory);

    // Marshal.GetDelegateForFunctionPointer uses the platform's Winapi calling
    // convention by default. Do not depend on UnmanagedFunctionPointer or
    // StructLayout attributes: the reviewed runtime importer omits attributes.
    private delegate int DrawGetInterop(IntPtr self,out IntPtr interop);
    private delegate int DrawCreateFace(IntPtr self,IntPtr dc,out IntPtr face);
    private delegate int DrawAnalyze(IntPtr self,IntPtr run,IntPtr transform,uint rendering,
        uint measuring,uint gridFit,uint antialias,float baselineX,float baselineY,out IntPtr analysis);
    private delegate int DrawGetBounds(IntPtr self,uint texture,IntPtr bounds);
    private delegate int DrawGetAlpha(IntPtr self,uint texture,IntPtr bounds,IntPtr alpha,uint length);

    private static IntPtr GlyphDrawAt(IntPtr pointer,int offset)
    {return new IntPtr(pointer.ToInt64()+offset);}

    private static Delegate GlyphDrawMethod(IntPtr instance,int slot,Type kind)
    {
        IntPtr table=Marshal.ReadIntPtr(instance);
        IntPtr method=Marshal.ReadIntPtr(table,slot*IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer(method,kind);
    }

    private static bool GlyphDrawFinite(float value)
    {return !Single.IsNaN(value) && !Single.IsInfinity(value);}

    private static void GlyphDrawDrop(ref IntPtr pointer)
    {
        IntPtr owned=pointer;pointer=IntPtr.Zero;
        if(owned!=IntPtr.Zero)Marshal.Release(owned);
    }

    private static bool GlyphDrawInitialize()
    {
        if(HiDpiDrawAttempted)return HiDpiDrawFactory!=IntPtr.Zero && HiDpiDrawInterop!=IntPtr.Zero;
        HiDpiDrawAttempted=true;
        IntPtr iid=IntPtr.Zero,factory=IntPtr.Zero,interop=IntPtr.Zero;
        string stage="CreateFactory";
        try
        {
            iid=GlyphBuffer(16);
            byte[] bytes=new Guid("0439fc60-ca44-4994-8dee-3a9af7b732ec").ToByteArray();
            Marshal.Copy(bytes,0,iid,16);
            int result=DWriteCreateFactory(0,iid,out factory);
            if(result<0 || factory==IntPtr.Zero){HiDpiDrawInitError=stage+" HRESULT=0x"+result.ToString("X8");return false;}
            // Microsoft public dwrite.h: IUnknown 0..2; GetGdiInterop is 17.
            DrawGetInterop get=(DrawGetInterop)GlyphDrawMethod(factory,17,typeof(DrawGetInterop));
            stage="GetGdiInterop";result=get(factory,out interop);
            if(result<0 || interop==IntPtr.Zero){HiDpiDrawInitError=stage+" HRESULT=0x"+result.ToString("X8");return false;}
            HiDpiDrawFactory=factory;HiDpiDrawInterop=interop;
            factory=IntPtr.Zero;interop=IntPtr.Zero;
            HiDpiDrawInitError="";
            return true;
        }
        catch(Exception error){HiDpiDrawInitError=stage+" "+error.GetType().Name+": "+error.Message;return false;}
        finally
        {
            if(iid!=IntPtr.Zero)Marshal.FreeHGlobal(iid);
            GlyphDrawDrop(ref interop);GlyphDrawDrop(ref factory);
        }
    }

    private static IntPtr GlyphDrawFace(GlyphFontUse font)
    {
        object cached=HiDpiDrawFaces[font];
        if(cached!=null)return (IntPtr)cached;
        IntPtr face=IntPtr.Zero;
        try
        {
            // IDWriteGdiInterop::CreateFontFaceFromHdc is slot 6. The selected
            // GDI physical font, including the private IBM font, is reused.
            DrawCreateFace create=(DrawCreateFace)GlyphDrawMethod(HiDpiDrawInterop,6,typeof(DrawCreateFace));
            HiDpiDrawFaceResult=create(HiDpiDrawInterop,font.dc,out face);
            if(HiDpiDrawFaceResult<0 || face==IntPtr.Zero)return IntPtr.Zero;
            HiDpiDrawFaces[font]=face;
            IntPtr result=face;face=IntPtr.Zero;return result;
        }
        finally{GlyphDrawDrop(ref face);}
    }

    internal static bool GlyphDrawRaster(char ch,int referencePixels,float deviceScale,float phaseX,float phaseY,out GlyphBitmap mask)
    {
        mask=null;
        if(referencePixels<4 || referencePixels>256 || ch<32 || Char.IsSurrogate(ch) ||
            !GlyphDrawFinite(deviceScale) || deviceScale<=0 ||
            !GlyphDrawFinite(phaseX) || !GlyphDrawFinite(phaseY) ||
            Math.Abs((double)phaseX)>1048576 || Math.Abs((double)phaseY)>1048576)return false;
        // Match the actual cached GDI reference ppem before obtaining its DC.
        int pixels=GlyphAtlasRasterSize(ch,referencePixels);
        if((double)pixels*deviceScale>1024)return false;
        IntPtr run=IntPtr.Zero,matrix=IntPtr.Zero,indices=IntPtr.Zero;
        IntPtr analysis=IntPtr.Zero,bounds=IntPtr.Zero,buffer=IntPtr.Zero;
        string stage="factory",detail="";int status=0;bool haveStatus=false,success=false;
        try
        {
            if(!GlyphDrawInitialize()){detail=HiDpiDrawInitError.Length==0?"unavailable; no HRESULT returned":HiDpiDrawInitError;return false;}
            stage="glyph-index";
            GlyphFontUse font=GlyphGetFontForChar(pixels,ch);
            indices=GlyphBuffer(2);
            if(GetGlyphIndicesW(font.dc,ch.ToString(),1,indices,1)==UInt32.MaxValue || Marshal.ReadInt16(indices)==-1)return false;
            stage="CreateFontFaceFromHdc";
            IntPtr face=GlyphDrawFace(font);
            if(face==IntPtr.Zero){status=HiDpiDrawFaceResult;haveStatus=true;return false;}

            int pointer=IntPtr.Size,indexOffset=pointer+8;
            run=GlyphBuffer(pointer==8?48:32);
            Marshal.WriteIntPtr(run,face);
            Marshal.Copy(new float[]{pixels},0,GlyphDrawAt(run,pointer),1);
            Marshal.WriteInt32(run,pointer+4,1);
            Marshal.WriteIntPtr(run,indexOffset,indices);
            // Optional advances/offsets are null: this is a single-glyph draw,
            // never a source of text measurement, shaping or pen advancement.
            matrix=GlyphBuffer(24);
            Marshal.Copy(new float[]{deviceScale,0,0,deviceScale,phaseX,phaseY},0,matrix,6);

            // Public headers: Factory 3..23, Factory1 24..25, Factory2 26..30.
            // Accepted comparison: NATURAL_SYMMETRIC=5, NATURAL measuring=0,
            // GRID_FIT_DISABLED=1, GRAYSCALE=1. Preserve fractional origins.
            DrawAnalyze analyze=(DrawAnalyze)GlyphDrawMethod(HiDpiDrawFactory,30,typeof(DrawAnalyze));
            stage="CreateGlyphRunAnalysis";haveStatus=false;
            status=analyze(HiDpiDrawFactory,run,matrix,5,0,1,1,0,0,out analysis);haveStatus=true;
            if(status<0 || analysis==IntPtr.Zero)return false;
            bounds=GlyphBuffer(16);
            DrawGetBounds getBounds=(DrawGetBounds)GlyphDrawMethod(analysis,3,typeof(DrawGetBounds));
            // Explicit grayscale analysis uses one-byte texture type 0. No
            // ClearType RGB is reduced or baked against a guessed background.
            stage="GetAlphaTextureBounds";haveStatus=false;status=getBounds(analysis,0,bounds);haveStatus=true;
            if(status<0)return false;
            int left=Marshal.ReadInt32(bounds,0),top=Marshal.ReadInt32(bounds,4);
            int right=Marshal.ReadInt32(bounds,8),bottom=Marshal.ReadInt32(bounds,12);
            long width=(long)right-left,height=(long)bottom-top;
            stage="validate-bounds";haveStatus=false;
            if(width<0 || height<0 || width>1024 || height>1024 || width*height>1024*1024 || top==Int32.MinValue)
            {detail="unsupported bounds "+width+"x"+height;return false;}
            GlyphBitmap result=new GlyphBitmap();
            result.left=left;result.top=-top;result.width=(int)width;result.height=(int)height;
            result.alpha=new byte[(int)(width*height)];
            if(result.alpha.Length>0)
            {
                buffer=GlyphBuffer(result.alpha.Length);
                DrawGetAlpha getAlpha=(DrawGetAlpha)GlyphDrawMethod(analysis,4,typeof(DrawGetAlpha));
                stage="CreateAlphaTexture";haveStatus=false;
                status=getAlpha(analysis,0,bounds,buffer,(uint)result.alpha.Length);haveStatus=true;
                if(status<0)return false;
                stage="copy-alpha";haveStatus=false;
                Marshal.Copy(buffer,result.alpha,0,result.alpha.Length);
            }
            // Top-down coverage and baseline-relative native support bounds.
            // Do not crop to the old bitmap or copy native advances into layout.
            mask=result;success=true;return true;
        }
        catch(Exception error){detail=error.GetType().Name+": "+error.Message;return false;}
        finally
        {
            if(!success)
            {
                HiDpiDrawFailures++;
                string face=GlyphUsesLatinFace(ch)?HiDpiLatinGlyphFace:HiDpiGlyphFace;
                if(face.Length==0)face="unresolved";
                HiDpiDrawLastFailure="U+"+((int)ch).ToString("X4")+" referencePx="+referencePixels+" rasterPx="+pixels+
                    " face="+face+" scale="+deviceScale.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+
                    " phase="+phaseX.ToString(System.Globalization.CultureInfo.InvariantCulture)+","+phaseY.ToString(System.Globalization.CultureInfo.InvariantCulture)+
                    " stage="+stage+" HRESULT="+(haveStatus?"0x"+status.ToString("X8"):"not-returned")+" detail="+detail;
                if(HiDpiDrawFailures<=8)System.Console.WriteLine("CIM2_FONT_RASTER_FAILURE "+HiDpiDrawLastFailure);
                else if(HiDpiDrawFailures==9)System.Console.WriteLine("CIM2_FONT_RASTER_FAILURE further log lines suppressed; total/last record remain in FontStatus");
            }
            if(buffer!=IntPtr.Zero)Marshal.FreeHGlobal(buffer);
            if(bounds!=IntPtr.Zero)Marshal.FreeHGlobal(bounds);
            GlyphDrawDrop(ref analysis);
            if(matrix!=IntPtr.Zero)Marshal.FreeHGlobal(matrix);
            if(run!=IntPtr.Zero)Marshal.FreeHGlobal(run);
            if(indices!=IntPtr.Zero)Marshal.FreeHGlobal(indices);
        }
    }

    internal static void GlyphDrawRelease()
    {
        foreach(DictionaryEntry item in HiDpiDrawFaces)
        {
            IntPtr face=(IntPtr)item.Value;GlyphDrawDrop(ref face);
        }
        HiDpiDrawFaces.Clear();
        GlyphDrawDrop(ref HiDpiDrawInterop);GlyphDrawDrop(ref HiDpiDrawFactory);
        HiDpiDrawAttempted=false;
    }
}
