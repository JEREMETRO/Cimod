using System;
using System.Collections;
using UnityEngine;

public class BetterList<T> { public int size; public T[] buffer=new T[8]; public void Add(T value){buffer[size++]=value;} }

public class UIGeometry
{
    public BetterList<Vector3> verts = new BetterList<Vector3>();
    public BetterList<Vector2> uvs = new BetterList<Vector2>();
    public BetterList<Color> cols = new BetterList<Color>();
    public int clears, transforms, maskPixels;
    public string filledText; public Vector3[] worldVerts=new Vector3[8];
    public bool hasVertices { get { return verts.size != 0; } }
    public void Clear() { verts.size = uvs.size = cols.size = 0; clears++; }
    public void ApplyOffset(Vector3 offset) {}

    public void ApplyTransform(Matrix4x4 world, bool normals)
    {
        transforms++;
        for(int i=0;i<verts.size;i++)
            worldVerts[i]=new Vector3(verts.buffer[i].x*world.x+world.tx,verts.buffer[i].y*world.y,verts.buffer[i].z);
    }

}

public class UIWidget : UnityEngine.Object
{
    public UIGeometry mGeom = new UIGeometry();
    public bool mChanged;
    public Material material { get { return new Material(); } }
    public virtual bool OnUpdate() { return false; }
    public virtual Vector2 pivotOffset { get { return new Vector2(); } }
    public virtual Vector2 relativeSize { get { return new Vector2(); } }
    public Transform cachedTransform { get { return own; } }
    private Transform own = new Transform();
    public virtual void OnFill(BetterList<Vector3> v, BetterList<Vector2> u, BetterList<Color> c) {}
    public bool UpdateGeometry(ref Matrix4x4 world, bool moved, bool normals) { throw new Exception("Native body required"); }
}

public class UIFont { public int size = 12; }
public class UILabel : UIWidget
{
    public enum Effect {None}
    public GameObject gameObject = new GameObject();
    public UIFont font = new UIFont();
    private string text = "unchanged", processed;
    private bool process = true;
    public int marks;
    public void SetText(string value) { text=value;process=true; }
    public string processedText
    {
        get
        {
            if(process)
            {
                mChanged=true;process=false;
                processed=text+"@"+cachedTransform.parentScale;
            }
            return processed;
        }
    }
    public void MarkAsChanged() { mChanged=true;process=true;marks++; }
    public override void OnFill(BetterList<Vector3> v, BetterList<Vector2> u, BetterList<Color> c)
    {

        const float startScale=23.25f;
        mGeom.filledText=processedText;
        mGeom.maskPixels=CIM2HiDpiV1.FontLabelPixelsMenu(this,font);
        v.Add(new Vector3(18/startScale,80/startScale,0));
        v.Add(new Vector3(18/startScale,70/startScale,0));
        v.Add(new Vector3(10/startScale,70/startScale,0));
        v.Add(new Vector3(10/startScale,80/startScale,0));
        for(int i=0;i<4;i++){u.Add(new Vector2(.1f,.2f));c.Add(new Color());}
        CIM2HiDpiV1.FontDrawBegin(this,false);
        CIM2HiDpiV1.FontDrawRemember(this,'a',mGeom.maskPixels,0,v.buffer[3],
            new Rect(7/startScale,58/startScale,21/startScale,27/startScale));
        CIM2HiDpiV1.FontDrawLabel(this,v,u,c);
    }
}

namespace UnityEngine
{
    public class Object
    {
        public static bool operator ==(Object a,Object b) { return ReferenceEquals(a,b); }
        public static bool operator !=(Object a,Object b) { return !ReferenceEquals(a,b); }
        public override bool Equals(object o) { return ReferenceEquals(this,o); }
        public override int GetHashCode() { return base.GetHashCode(); }
    }
    public class Material : Object {}
    public class GameObject { public int layer; }
    public struct Color {public Color(float r,float g,float b,float a){}}
    public struct Rect {public float x,y,width,height; public Rect(float x,float y,float w,float h){this.x=x;this.y=y;width=w;height=h;}}
    public static class Screen{public static int height=100,width=200;}
    public static class SystemInfo{public static string graphicsDeviceVersion="Direct3D 9";public static int maxTextureSize=2048;}
    public class RenderTexture : Object{public int width,height;}
    public class Texture2D{public void SetPixels(int x,int y,int w,int h,Color[] c){}}

    public struct Vector2
    {
        public float x,y; public Vector2(float x,float y){this.x=x;this.y=y;}
        public static implicit operator Vector3(Vector2 value) { return new Vector3(value.x,value.y,0); }
    }
    public struct Vector3
    {
        public float x,y,z;
        public Vector3(float x,float y,float z) { this.x=x;this.y=y;this.z=z; }
        public static Vector3 operator +(Vector3 a,Vector3 b){return new Vector3(a.x+b.x,a.y+b.y,a.z+b.z);}
        public static Vector3 operator -(Vector3 a,Vector3 b){return new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);}
        public static Vector3 zero { get { return new Vector3(); } }
        public static Vector3 up { get { return new Vector3(0,1,0); } }
    }
    public struct Matrix4x4
    {
        public float m00,m01,m02,m03,m10,m11,m12,m13,m20,m21,m22,m23,m30,m31,m32,m33;
        public float x {get{return m00;} set{m00=value;}}
        public float y {get{return m11;} set{m11=value;}}
        public float tx {get{return m03;} set{m03=value;}}
        public static Matrix4x4 operator *(Matrix4x4 a,Matrix4x4 b) { return new Matrix4x4{x=a.x*b.x,y=a.y*b.y,tx=a.x*b.tx+a.tx,m22=1,m33=1}; }
    }
    public class Transform
    {
        public float parentScale = 23.25f, parentScaleX = 23.25f, shift=0;
        public Vector3 TransformPoint(Vector3 local) { return new Vector3(local.x*parentScaleX+shift,local.y*parentScale,local.z); }

        public Matrix4x4 localToWorldMatrix { get { return new Matrix4x4{x=parentScaleX,y=parentScale,tx=shift,m22=1,m33=1}; } }
        public Vector3 InverseTransformPoint(Vector3 world){return new Vector3((world.x-shift)/parentScaleX,world.y/parentScale,world.z);}

    }
    public class Camera : Object
    {
        public bool orthographic = true;


        public float zoom=1;
        public Matrix4x4 worldToCameraMatrix {get{return new Matrix4x4{x=1,y=1,m22=1,m33=1};}}
        public Matrix4x4 projectionMatrix {get{return new Matrix4x4{x=zoom,y=zoom,m22=1,m33=1};}}
        public Rect pixelRect {get{return new Rect(0,0,200,100);}}
        public RenderTexture targetTexture {get{return null;}}

        public Vector3 WorldToScreenPoint(Vector3 world) { return new Vector3(world.x*zoom,world.y*zoom,world.z); }
        public Vector3 ScreenToWorldPoint(Vector3 screen) { return new Vector3(screen.x/zoom,screen.y/zoom,screen.z); }

    }
}

public static partial class CIM2HiDpiV1
{
    internal class FontLabelUse { internal int pixels,layoutVersion;internal string text;internal bool prepared;internal UIFont preparedFont; }

    internal static Hashtable HiDpiFontLabelIndex = new Hashtable();
    internal static int HiDpiViewportGeneration;
    internal static bool HiDpiFontDisabled=false;
    internal static Camera camera = new Camera();
    internal static Camera FontCameraForLayer(int layer) { return camera; }


    internal static float Scale() { return 1; }
    internal static bool FontSupported(UIFont font) { return true; }
    internal static string requestedText;
    internal static void GlyphRequest(string text,int pixels) { requestedText=text; }
    internal static void FontEnsureLabelTracked(UILabel label)
    { if(!HiDpiFontLabelIndex.ContainsKey(label))FontRegisterLabel(label,0,null); }
    internal static FontLabelUse FontRegisterLabel(UILabel label,int pixels,string text)
    { var use=new FontLabelUse{pixels=pixels,text=text};HiDpiFontLabelIndex[label]=use;return use; }
    // RUNTIME METHODS
    internal sealed class GlyphBitmap
    {
        internal int width=8,height=10,left=0,top=10;
        internal byte[] alpha;
    }
    internal sealed class GlyphAtlasEntry
    {
        internal GlyphBitmap bitmap;
        internal int x,y,pixels;
        internal char ch;
    }
    internal static Texture2D HiDpiGlyphTexture=new Texture2D();
    internal static int HiDpiGlyphSide=1024,HiDpiGlyphX=1,HiDpiGlyphY=1,HiDpiGlyphRow,HiDpiGlyphEntryCount,HiDpiGlyphInkCount;
    internal static GlyphAtlasEntry[] HiDpiGlyphEntries=new GlyphAtlasEntry[16];
    internal static Hashtable HiDpiGlyphLookup=new Hashtable();
    internal static bool HiDpiGlyphUploadDirty;
    internal static bool HiDpiActive(){return true;}
    internal static UILabel.Effect FontTextEffect(UILabel label){return UILabel.Effect.None;}
    internal static GlyphBitmap GlyphVisualReference(char ch,int p){return new GlyphBitmap();}
    internal static int GlyphAtlasRasterSize(char ch,int p){return p;}
    internal static bool GlyphDrawRaster(char ch,int p,float scale,float px,float py,out GlyphBitmap b)
    {
        b=new GlyphBitmap{width=9,height=14,left=-1,alpha=new byte[9*14]};
        for(int i=0;i<b.alpha.Length;i++)b.alpha[i]=255;
        return true;
    }
    private static bool GlyphHasInk(GlyphBitmap b){foreach(byte a in b.alpha)if(a!=0)return true;return false;}
    internal static Color[] GlyphUploadPixels(GlyphBitmap b){return new Color[b.width*b.height];}
    internal static void GlyphUpload(){}
    internal static void GlyphGrow(){HiDpiGlyphSide*=2;}

}


internal static class SameBucketHarness
{
    private static void Require(bool condition,string message)
    { if(!condition)throw new Exception(message); }
    private static void Span(UILabel label, out float width,out float height)
    {
        var camera=CIM2HiDpiV1.camera;
        var rt=camera.WorldToScreenPoint(label.mGeom.worldVerts[0]);
        var lb=camera.WorldToScreenPoint(label.mGeom.worldVerts[2]);
        width=rt.x-lb.x;height=rt.y-lb.y;
    }
    private static void Scenario(string name,float x,float y,float zoom,bool moved,bool fallbackExpected)
    {
        CIM2HiDpiV1.camera.zoom=1;
        var label=new UILabel();
        var matrix=new Matrix4x4{x=1,y=1};
        label.MarkAsChanged();
        CIM2HiDpiV1.FontPrepareLabelGlyphs(label);
        label.UpdateGeometry(ref matrix,false,false);
        var geometry=label.mGeom;
        var watch=(CIM2HiDpiV1.FontDrawWatch)CIM2HiDpiV1.HiDpiDrawWatches[label];
        Require(watch.drawn,"Initial fill must use a real device mask");
        float uvWidth=(geometry.uvs.buffer[0].x-geometry.uvs.buffer[2].x)*CIM2HiDpiV1.HiDpiGlyphSide;
        float uvHeight=(geometry.uvs.buffer[0].y-geometry.uvs.buffer[2].y)*CIM2HiDpiV1.HiDpiGlyphSide;
        Require(uvWidth==9&&uvHeight==14,"Initial texture subrectangle must be 9x14");
        label.cachedTransform.parentScaleX=x;label.cachedTransform.parentScale=y;CIM2HiDpiV1.camera.zoom=zoom;
        bool ready=CIM2HiDpiV1.FontLabelGlyphsReady(label);
        if(!ready)CIM2HiDpiV1.FontPrepareLabelGlyphs(label);
        label.UpdateGeometry(ref matrix,moved,false);
        float width,height;
        Span(label,out width,out height);
        Console.WriteLine("{0}: font bucket={1} mask texels={2}x{3} transformed screen={4:F6}x{5:F6} fills={6}",
            name,geometry.maskPixels,uvWidth,uvHeight,width,height,geometry.clears);

        Require(geometry.maskPixels==24 && geometry.clears==2,"Changed basis must refill in the native update");
        Require(watch.drawn!=fallbackExpected,"Changed projection must select current provider");
        if(!fallbackExpected)Require(Math.Abs(width-9)<.001f&&Math.Abs(height-14)<.001f,"Device quad must match atlas texels");
        if(fallbackExpected)
        {
            label.cachedTransform.parentScaleX=label.cachedTransform.parentScale;
            CIM2HiDpiV1.FontLabelGlyphsReady(label);
            label.UpdateGeometry(ref matrix,true,false);
            Require(watch.drawn && geometry.clears==3,"Restoring equal scale must retry device rendering");
        }
        int count=geometry.clears;
        CIM2HiDpiV1.FontLabelGlyphsReady(label);
        label.UpdateGeometry(ref matrix,false,false);
        Require(geometry.clears==count,"A stable basis must not refill");
        label.cachedTransform.shift=10/zoom;
        CIM2HiDpiV1.FontLabelGlyphsReady(label);
        label.UpdateGeometry(ref matrix,true,false);
        Require(geometry.clears==count,"Integer screen translation must reuse local geometry");
    }
    public static int Main()
    {
        try {return Run();}
        catch(Exception e){Console.WriteLine(e.GetType().FullName);Console.WriteLine(e.Message);return 9;}
    }
    private static int Run()
    {
        Scenario("uniform-parent",23.75f,23.75f,1,true,false);
        Scenario("horizontal-parent",23.75f,23.25f,1,true,true);
        Scenario("camera-only",23.25f,23.25f,23.75f/23.25f,false,false);

        var helper=typeof(CIM2HiDpiV1);
        const System.Reflection.BindingFlags F=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
        var reads=helper.GetField("HiDpiDrawCameraSnapshots",F);
        CIM2HiDpiV1.camera.zoom=1;
        var a=new UILabel();
        a.MarkAsChanged();
        var matrix=new Matrix4x4{x=1,y=1};
        CIM2HiDpiV1.FontPrepareLabelGlyphs(a);
        a.UpdateGeometry(ref matrix,false,false);
        int before=(int)reads.GetValue(null);
        helper.GetMethod("FontDrawBeginObservationBatch",F).Invoke(null,null);
        try
        {
            CIM2HiDpiV1.FontLabelGlyphsReady(a);
            CIM2HiDpiV1.FontLabelGlyphsReady(a);
        }
        finally { helper.GetMethod("FontDrawEndObservationBatch",F).Invoke(null,null); }
        int stableReads=(int)reads.GetValue(null)-before;
        // Close the old synchronous scope, then mutate the same camera
        // object without an intervening frame or label transform change.
        int fills=a.mGeom.clears;
        CIM2HiDpiV1.camera.zoom=23.75f/23.25f;
        helper.GetMethod("FontDrawBeginObservationBatch",F).Invoke(null,null);
        CIM2HiDpiV1.FontLabelGlyphsReady(a);
        helper.GetMethod("FontDrawEndObservationBatch",F).Invoke(null,null);
        a.UpdateGeometry(ref matrix,false,false);
        Require(a.mGeom.clears==fills+1,"A new sync scope must see changed camera state");
        CIM2HiDpiV1.camera.orthographic=false;
        CIM2HiDpiV1.FontLabelGlyphsReady(a);
        a.UpdateGeometry(ref matrix,false,false);
        Require(!((CIM2HiDpiV1.FontDrawWatch)CIM2HiDpiV1.HiDpiDrawWatches[a]).drawn,
                "Unsupported projection must fall back");
        CIM2HiDpiV1.camera.orthographic=true;
        CIM2HiDpiV1.FontLabelGlyphsReady(a);
        a.UpdateGeometry(ref matrix,false,false);
        Require(((CIM2HiDpiV1.FontDrawWatch)CIM2HiDpiV1.HiDpiDrawWatches[a]).drawn,
                "Restored orthographic projection must retry device rendering");

        CIM2HiDpiV1.camera.zoom=1;
        var measuredLabel=new UILabel();
        CIM2HiDpiV1.FontPrepareLabelGlyphs(measuredLabel);
        measuredLabel.UpdateGeometry(ref matrix,false,false);
        Require(((CIM2HiDpiV1.FontDrawWatch)CIM2HiDpiV1.HiDpiDrawWatches[measuredLabel]).drawn,
            "Initial geometry must use the device mask");
        int initialPixels,updatedPixels;
        helper.GetMethod("FontDrawBeginObservationBatch",F).Invoke(null,null);
        try
        {
            initialPixels=CIM2HiDpiV1.FontLabelPixelsMenu(measuredLabel,measuredLabel.font);
            CIM2HiDpiV1.camera.zoom=23.75f/23.25f;
            updatedPixels=CIM2HiDpiV1.FontLabelPixelsMenu(measuredLabel,measuredLabel.font);
        }
        finally { helper.GetMethod("FontDrawEndObservationBatch",F).Invoke(null,null); }
        Require(initialPixels==24 && updatedPixels==24,"Both raster buckets must remain 24");
        measuredLabel.UpdateGeometry(ref matrix,false,false);
        float width,height;
        Span(measuredLabel,out width,out height);
        Console.WriteLine("same batch: font bucket={0} transformed screen={1:F6}x{2:F6} fills={3}",
            updatedPixels,width,height,measuredLabel.mGeom.clears);
        Require(measuredLabel.mGeom.clears==2 && Math.Abs(width-9)<.001f && Math.Abs(height-14)<.001f,
            "A camera change inside the same batch must refill the device mask at physical size");
        Require(stableReads==2,"Stable observations must each read the current camera snapshot");
        Console.WriteLine("PASS recovery, stable translation, and same-batch same-size camera invalidation");
        return 0;
    }
}
