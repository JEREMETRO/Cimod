using System;
using System.Collections;
namespace UnityEngine {
 public class Object {}
 public struct Vector2 {public float x,y;public Vector2(float x,float y){this.x=x;this.y=y;}}
 public struct Vector3 {public float x,y,z;public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}}
 public struct Rect {public float x,y,width,height;public Rect(float x,float y,float w,float h){this.x=x;this.y=y;width=w;height=h;}}
 public struct Color {}
 public class Material {}
 public class Transform {public Vector3 localScale=new Vector3(16,16,1);}
 public class GameObject {public bool activeInHierarchy=true;}
 public static class Debug {public static void LogWarning(object x){}}
 public static class Resources {
  public static Object[] objects=new Object[0];
  public static Object[] FindObjectsOfTypeAll(Type type){ArrayList a=new ArrayList();foreach(Object o in objects)if(type.IsInstanceOfType(o))a.Add(o);return (Object[])a.ToArray(typeof(Object));}
 }
}
public class BMGlyph {public int advance=14,offsetX,offsetY,width=9,height=12;}
public class BMFont {public int charSize=16,baseOffset=13;public BMGlyph GetGlyph(int ch){return new BMGlyph();}}
public class UIFont {
 public BMFont bmFont=new BMFont();public int size=16,verticalSpacing,horizontalSpacing;public UnityEngine.Material material=new UnityEngine.Material();
 public enum Alignment {Left,Center,Right}
 public static bool CheckIfRelated(UIFont a,UIFont b){return Object.ReferenceEquals(a,b);}
 public string WrapText(string t,float w,bool m,bool e,bool c)
 {Harness.nativeWraps++;return m&&e&&c&&w==3 ? t.Replace("City ", "City\n") : t;}
 public UnityEngine.Vector2 CalculatePrintedSize(string t,bool e){return new UnityEngine.Vector2(99,1);}
 public void Print(string t,UnityEngine.Color c,BetterList<UnityEngine.Vector3> v,BetterList<UnityEngine.Vector2> u,BetterList<UnityEngine.Color> co,bool e,Alignment a,int w){Harness.nativePrints++;}
}
public class UILabel:UnityEngine.Object {
 public int lineWidth;public UnityEngine.Transform cachedTransform{get{return transform;}}
 public UIFont font=new UIFont();public UnityEngine.Material material=new UnityEngine.Material();public UnityEngine.Transform transform=new UnityEngine.Transform();
 public string text="Default City";public int marks;public void MarkAsChanged(){marks++;}
 public string processedText {get{Harness.processedQueries++;return text;}}public bool supportEncoding=true;
}
public class UIInput:UnityEngine.Object {
 public bool enabled=true,selected;public UnityEngine.GameObject gameObject=new UnityEngine.GameObject();public UILabel label=new UILabel();private string mText="";
 public int updates;public void SetValue(string t){mText=t;}private void UpdateLabel(){updates++;label.text=mText;}
}
public class UITextList:UnityEngine.Object {
 public bool enabled=true;public UnityEngine.GameObject gameObject=new UnityEngine.GameObject();public UILabel textLabel;public float maxWidth=100;
 private ArrayList mParagraphs=new ArrayList();private int mTotalLines;private void UpdateVisibleText(){}
}
public class BetterList<T> {}
public static partial class CIM2HiDpiV1 {
 internal sealed class GlyphBitmap {internal int left=0,top=8,width=5,height=8,advance=6;}
 internal static Hashtable HiDpiFontInk=new Hashtable();internal static bool HiDpiFontDisabled;internal static UILabel HiDpiFontCurrentLabel;
 internal static Hashtable HiDpiNativeLabelBounds=new Hashtable();
 internal static void FontTrackLabel(UILabel label){Harness.trackedLabels++;}
 internal static bool rendererReady=true;
 internal static UnityEngine.Material HiDpiFontMaterial {get{return Harness.boundMaterial;}}
 internal static bool HudSupported(UnityEngine.Material m){return false;}
 internal static bool HudReady(UIFont f){return rendererReady;}
 internal static bool FontReady(UIFont f){return rendererReady;}
 internal static bool FontOwnMaterial(UnityEngine.Material m){return Object.ReferenceEquals(m,Harness.boundMaterial);}
 internal static int FontLabelPixels(UILabel l){Harness.pixelQueries++;return 16;}
 internal static int FontLabelPixelsMenu(UILabel l,UIFont f){return FontLabelPixels(l);}
 internal static void FontWarmSource(UIFont f,int pixels){Harness.fontWarms++;}
 internal static bool HudOriginalSymbol(char c){return c=='A'||c=='O';}
 internal static float FontGlyphScale(BMFont f,int p,bool h,char c){return 1;}
 internal static float FontWesternBaseline(BMFont f,int p,bool h){return f.baseOffset;}
 internal static bool GlyphUsesLatinFace(char c){return c<128;}
 internal static bool FontIdeograph(char c){return c>=0x3400&&c<=0x9fff;}
 internal static void FontGlyphRow(BMFont f,BMGlyph g,out float top,out float height){top=g.offsetY;height=g.height;}
 internal static bool HiDpiActive(){return true;}
 internal static UnityEngine.Vector2 FontNativeLabelMeasure(UIFont f,UILabel l,bool e){return f.CalculatePrintedSize(l.text,e);}
 internal static UnityEngine.Vector2 FontNativeLabelRelativeSize(UIFont f,UILabel l,bool e){HiDpiNativeLabelBounds[l]=new object();return f.CalculatePrintedSize(l.text,e);}
 internal static GlyphBitmap GlyphReference(char c,int p){return new GlyphBitmap();}
 internal static GlyphBitmap GlyphVisualReference(char c,int p){return GlyphReference(c,p);}
 internal static UnityEngine.Rect FontInkRect(BMFont f,char c,BMGlyph g){return new UnityEngine.Rect(0,0,9,9);}
 internal static float FontInkShift(float a,float b,float c,float d){return 0;}
 internal static void FontQuad(UnityEngine.CharacterInfo i,BMGlyph g,int s,float scale,float b,float x,int y,UnityEngine.Color c,BetterList<UnityEngine.Vector3> v,BetterList<UnityEngine.Vector2> u,BetterList<UnityEngine.Color> co){}
 internal static void FontFail(Exception e){throw new Exception("Unexpected facade failure",e);}
 internal static bool FontPrint(UIFont s,string t,UnityEngine.Color c,BetterList<UnityEngine.Vector3> v,BetterList<UnityEngine.Vector2> u,BetterList<UnityEngine.Color> co,bool e,UIFont.Alignment a,int w){return rendererReady&&FontOwnMaterial(HiDpiFontCurrentLabel.material);}
}
namespace UnityEngine {public struct CharacterInfo {public int width;public Rect vert;}}
public static class Harness {
 public static UnityEngine.Material boundMaterial=new UnityEngine.Material();public static int nativePrints,nativeWraps,trackedLabels,pixelQueries,processedQueries,fontWarms;static int checks;
 static void Check(string n,bool v){checks++;if(!v)throw new Exception("FAIL "+n);}
 static void CheckWrap(UILabel label)
 {
  string text="[FF0000]City Name[-]\r\nLast";
  string expected=label.font.WrapText(text,3,true,true,true);
  int calls=nativeWraps,previousWarms=fontWarms;
  int expectedWarms=label.material==boundMaterial ? 0 : 1;
  pixelQueries=0;
  string actual=CIM2HiDpiV1.FontWrapLabel(label.font,text,3,true,true,true,label);
  Check("wrap preserves the exact native line breaks, encoding and input flags",
      actual==expected&&actual=="[FF0000]City\nName[-]\r\nLast"&&nativeWraps==calls+1);
  Check("wrapping performs only the initial label binding's warmup query",
      fontWarms-previousWarms==expectedWarms&&pixelQueries==expectedWarms);
  Check("wrapping does not allocate natural metrics",!CIM2HiDpiV1.HiDpiNaturalFonts.ContainsKey(label.font.bmFont));
 }
 public static int Main(){try{
  UIInput placeholder=new UIInput();placeholder.label.text="Default City";
  UnityEngine.Resources.objects=new UnityEngine.Object[]{placeholder};CIM2HiDpiV1.HiDpiLayoutRefreshPending=true;CIM2HiDpiV1.FontRefreshLayoutOwners();
  Check("font refresh preserves an unselected default label",placeholder.label.text=="Default City");
  Check("default label is invalidated without replacing value",placeholder.updates==0&&placeholder.label.marks==1);
  UIInput value=new UIInput();value.label.text="Truncated";value.SetValue("Full City Name");
  UIInput emptyOwner=new UIInput();emptyOwner.label=null;
  UnityEngine.Resources.objects=new UnityEngine.Object[]{emptyOwner,value};CIM2HiDpiV1.HiDpiLayoutRefreshPending=true;CIM2HiDpiV1.FontRefreshLayoutOwners();
  Check("unselected real input value is reflowed from full text",value.label.text=="Full City Name"&&value.updates==1);
  UIInput editing=new UIInput();editing.selected=true;editing.SetValue("Typing City");
  UnityEngine.Resources.objects=new UnityEngine.Object[]{editing};CIM2HiDpiV1.HiDpiLayoutRefreshPending=true;CIM2HiDpiV1.FontRefreshLayoutOwners();
  Check("selected input refresh uses authoritative editing buffer",editing.label.text=="Typing City"&&editing.updates==1);
  UILabel label=new UILabel();
  CheckWrap(label);
  Check("unbound label measures with native provider",CIM2HiDpiV1.FontMeasureLabel(label.font,"City",false,label).x==99);
  CIM2HiDpiV1.FontLabelPrint(label.font,"City",new UnityEngine.Color(),new BetterList<UnityEngine.Vector3>(),new BetterList<UnityEngine.Vector2>(),new BetterList<UnityEngine.Color>(),false,UIFont.Alignment.Left,100,label);
  Check("new label renders without a native-font flash",nativePrints==0);
  label.material=boundMaterial;
  CheckWrap(label);
  Check("bound label retains the native outer box",CIM2HiDpiV1.FontMeasureLabel(label.font,"City",false,label).x==99);
  UnityEngine.Vector2 relative;
  Check("relative-size prefix uses the original outer box",CIM2HiDpiV1.FontRelativeSize(label,out relative)&&relative.x==99);
  Check("a label measured before its first draw is tracked for cache release",trackedLabels==1);
  CIM2HiDpiV1.FontRelativeSize(label,out relative);
  Check("cached relative-size queries do not repeat linear label tracking",trackedLabels==1);
  CIM2HiDpiV1.FontLabelPrint(label.font,"City",new UnityEngine.Color(),new BetterList<UnityEngine.Vector3>(),new BetterList<UnityEngine.Vector2>(),new BetterList<UnityEngine.Color>(),false,UIFont.Alignment.Left,100,label);
  Check("bound label does not send natural text to native Print",nativePrints==0);
  UILabel nativeBox=new UILabel();nativeBox.material=boundMaterial;pixelQueries=0;
  Check("native measurement retains the exact original outer dimensions",CIM2HiDpiV1.FontMeasureLabel(nativeBox.font,nativeBox.text,true,nativeBox).x==99);
  Check("native measurement does not sample raster pixels or allocate natural metrics",pixelQueries==0&&!CIM2HiDpiV1.HiDpiNaturalFonts.ContainsKey(nativeBox.font.bmFont));
  processedQueries=0;pixelQueries=0;
  Check("native relative dimensions retain the original box",CIM2HiDpiV1.FontRelativeSize(nativeBox,out relative)&&relative.x==99&&relative.y==1);
  Check("relative dimensions preserve processed-text side effects without sampling raster pixels",processedQueries==1&&pixelQueries==0&&!CIM2HiDpiV1.HiDpiNaturalFonts.ContainsKey(nativeBox.font.bmFont));
  CheckWrap(nativeBox);
  Console.WriteLine("PASS spacing provider and cache checks="+checks);return 0;
 }catch(Exception e){Console.WriteLine(e);return 1;}}
}

public static partial class CIM2HiDpiV1 {internal static bool FontLineTitleWrap(UILabel label,UIFont font,string text,bool encoding,out string result){result=null;return false;}}
