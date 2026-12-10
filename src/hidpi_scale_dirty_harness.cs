using System;
using System.Collections;
using UnityEngine;

public class BetterList<T> { public int size; }

public class UIGeometry
{
    public BetterList<Vector3> verts = new BetterList<Vector3>();
    public BetterList<Vector2> uvs = new BetterList<Vector2>();
    public BetterList<Color> cols = new BetterList<Color>();
    public int clears, transforms, maskPixels;
    public string filledText;
    public bool hasVertices { get { return verts.size != 0; } }
    public void Clear() { verts.size = 0; clears++; }
    public void ApplyOffset(Vector3 offset) {}
    public void ApplyTransform(Matrix4x4 world, bool normals) { transforms++; }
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
        mGeom.filledText=processedText;
        v.size = 4;
        mGeom.maskPixels = CIM2HiDpiV1.FontLabelPixelsMenu(this,font);
        ((CIM2HiDpiV1.FontDrawWatch)CIM2HiDpiV1.HiDpiDrawWatches[this]).drawn = true;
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
    public class RenderTexture : Object { public int width,height; }
    public class GameObject { public int layer; }
    public struct Color {}
    public struct Rect
    {
        public float x,y,width,height;
    }
    public static class Screen
    {
        public static int width=800,height=600;
    }
    public struct Vector2
    {
        public float x,y;
        public static implicit operator Vector3(Vector2 value) { return new Vector3(value.x,value.y,0); }
    }
    public struct Vector3
    {
        public float x,y,z;
        public Vector3(float x,float y,float z) { this.x=x;this.y=y;this.z=z; }
        public static Vector3 zero { get { return new Vector3(); } }
        public static Vector3 up { get { return new Vector3(0,1,0); } }
    }
    public struct Matrix4x4
    {
        public float m00,m01,m02,m03,m10,m11,m12,m13,m20,m21,m22,m23,m30,m31,m32,m33;
        public float scale
        {
            get { return m00; }
            set { m00=m11=value; m22=m33=1; }
        }
        public static Matrix4x4 operator *(Matrix4x4 a,Matrix4x4 b) { return new Matrix4x4{scale=a.scale*b.scale}; }
    }
    public class Transform
    {
        public float parentScale = 24;
        public Vector3 TransformPoint(Vector3 local) { return new Vector3(local.x*parentScale,local.y*parentScale,local.z); }
        public Matrix4x4 localToWorldMatrix { get { return new Matrix4x4{scale=parentScale}; } }
    }
    public class Camera : Object
    {
        public bool orthographic = true;
        public Matrix4x4 worldToCameraMatrix { get { return new Matrix4x4{scale=1}; } }
        public Matrix4x4 projectionMatrix { get { return new Matrix4x4{scale=1}; } }
        public Rect pixelRect { get { return new Rect{width=Screen.width,height=Screen.height}; } }
        public RenderTexture targetTexture { get { return null; } }
        public Vector3 WorldToScreenPoint(Vector3 world) { return world; }
    }
}

public static partial class CIM2HiDpiV1
{
    internal class FontLabelUse { internal int pixels,layoutVersion;internal string text;internal bool prepared;internal UIFont preparedFont; }
    internal static Hashtable HiDpiDrawWatches = new Hashtable(), HiDpiFontLabelIndex = new Hashtable();
    internal static int HiDpiViewportGeneration;
    internal static bool HiDpiFontDisabled=false;
    internal static Camera camera = new Camera();
    internal static Camera FontCameraForLayer(int layer) { return camera; }

    internal static bool FontDrawPoint(Vector3 point) { return true; }
    internal static float Scale() { return 1; }
    internal static bool FontSupported(UIFont font) { return true; }
    internal static string requestedText;
    internal static void GlyphRequest(string text,int pixels) { requestedText=text; }
    internal static void FontEnsureLabelTracked(UILabel label)
    { if(!HiDpiFontLabelIndex.ContainsKey(label))FontRegisterLabel(label,0,null); }
    internal static FontLabelUse FontRegisterLabel(UILabel label,int pixels,string text)
    { var use=new FontLabelUse{pixels=pixels,text=text};HiDpiFontLabelIndex[label]=use;return use; }
    // RUNTIME METHODS
}

internal static class FirstFillHarness
{
    public static int Main()
    {
        var label=new UILabel();
        var matrix=new Matrix4x4{scale=1};
        label.MarkAsChanged();
        CIM2HiDpiV1.FontPrepareLabelGlyphs(label);
        label.UpdateGeometry(ref matrix,false,false);
        // Model a parent-only change after Tick. Local scale, font, text,
        // camera and glyph origin position/phase are unchanged.
        label.cachedTransform.parentScale=30;
        if(CIM2HiDpiV1.FontLabelGlyphsReady(label))throw new Exception("Prepare must notice the new projected size");
        CIM2HiDpiV1.FontPrepareLabelGlyphs(label);
        var use=(CIM2HiDpiV1.FontLabelUse)CIM2HiDpiV1.HiDpiFontLabelIndex[label];
        if(use.pixels!=30)throw new Exception("Unexpected prepared size");
        label.UpdateGeometry(ref matrix,true,false);
        Console.WriteLine("prepared={0} mask={1} clears={2} transforms={3}", use.pixels,
            label.mGeom.maskPixels,label.mGeom.clears,label.mGeom.transforms);
        bool repaired=label.mGeom.maskPixels==30 && use.text=="unchanged@30" &&
            CIM2HiDpiV1.requestedText=="unchanged@30" && label.mGeom.filledText=="unchanged@30";

        var stable=new UILabel();
        stable.MarkAsChanged();
        CIM2HiDpiV1.FontPrepareLabelGlyphs(stable);
        stable.UpdateGeometry(ref matrix,false,false);
        int marks=stable.marks;
        if(!CIM2HiDpiV1.FontLabelGlyphsReady(stable))throw new Exception("Stable label must be ready");
        CIM2HiDpiV1.FontPrepareLabelGlyphs(stable);
        stable.UpdateGeometry(ref matrix,false,false);
        if(stable.marks!=marks || stable.mGeom.clears!=1)throw new Exception("Stable-size label was refilled");

        stable.SetText("fresh");
        if(CIM2HiDpiV1.FontLabelGlyphsReady(stable))throw new Exception("New text must fail Ready");
        CIM2HiDpiV1.FontPrepareLabelGlyphs(stable);
        stable.UpdateGeometry(ref matrix,false,false);
        if(stable.mGeom.filledText!="fresh@24" || stable.mGeom.clears!=2)throw new Exception("Text change did not refill");

        var independent=new UILabel();
        if(CIM2HiDpiV1.HiDpiFontLabelIndex.ContainsKey(independent))throw new Exception("Expected fresh label");
        CIM2HiDpiV1.FontPrepareLabelGlyphs(independent);
        independent.UpdateGeometry(ref matrix,false,false);
        if(independent.marks!=0 || independent.mGeom.maskPixels!=24)throw new Exception("Independent first fill changed");

        var refreshed=(CIM2HiDpiV1.FontLabelUse)CIM2HiDpiV1.HiDpiFontLabelIndex[stable];
        refreshed.prepared=false;refreshed.layoutVersion=0;
        CIM2HiDpiV1.HiDpiViewportGeneration++;
        stable.MarkAsChanged();
        stable.cachedTransform.parentScale=32;
        marks=stable.marks;
        CIM2HiDpiV1.FontPrepareLabelGlyphs(stable);
        stable.UpdateGeometry(ref matrix,true,false);
        if(stable.mGeom.maskPixels!=32 || stable.marks!=marks+1)throw new Exception("Viewport reset should use native dirty lifecycle");
        Console.WriteLine("PASS stable size, text change, independent first fill and viewport reset");
        if (!repaired)
        {
            Console.Error.WriteLine("FAIL same-frame parent scaling: expected a 30px mask and refreshed glyph text");
            return 1;
        }
        Console.WriteLine("PASS same-frame parent scaling prepared and redrew the 30px mask");
        return 0;
    }
}
