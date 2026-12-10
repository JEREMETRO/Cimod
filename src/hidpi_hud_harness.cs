using System;
using System.Collections;
using UnityEngine;
namespace UnityEngine {
 public class Object { public string name; public HideFlags hideFlags;public bool destroyed; public static ArrayList all=new ArrayList(); public Object(){all.Add(this);} public static void Destroy(Object o){if(!ReferenceEquals(o,null))o.destroyed=true;}public static bool operator ==(Object a,Object b){bool an=ReferenceEquals(a,null)||a.destroyed,bn=ReferenceEquals(b,null)||b.destroyed;return an?bn:!bn&&ReferenceEquals(a,b);}public static bool operator !=(Object a,Object b){return !(a==b);}public override bool Equals(object o){return ReferenceEquals(this,o);}public override int GetHashCode(){return base.GetHashCode();} public static Object[] FindObjectsOfType(Type t){return Resources.FindObjectsOfTypeAll(t);} }
 public enum HideFlags { HideAndDontSave } public enum FilterMode { Bilinear } public enum TextureWrapMode { Clamp } public enum TextureFormat { RGBA32,ARGB32 } public enum RenderTextureFormat { ARGB32 } public enum FontStyle { Normal }
 public struct Vector2 { public float x,y; public Vector2(float a,float b){x=a;y=b;} }
 public struct Vector3 { public float x,y,z; public Vector3(float a,float b,float c){x=a;y=b;z=c;} public static Vector3 operator *(Vector3 a,float b){return new Vector3(a.x*b,a.y*b,a.z*b);} }
 public struct Rect { public float x,y,width,height; public Rect(float a,float b,float c,float d){x=a;y=b;width=c;height=d;} }
 public struct Color32 { public byte r,g,b,a; public Color32(byte a0,byte a1,byte a2,byte a3){r=a0;g=a1;b=a2;a=a3;} }
 public struct Color {public float r,g,b,a;public Color(float r0,float g0,float b0,float a0){r=r0;g=g0;b=b0;a=a0;}}
 public struct CharacterInfo {public int index,size; public FontStyle style; public float width; public Rect vert,uv; public bool flipped;}
 public class Texture:Object {public int width,height; public FilterMode filterMode; public TextureWrapMode wrapMode;}
 public class Texture2D:Texture {
  public bool readable=true; public Color32[] data; public static bool failUpload; public int uploads;public TextureFormat format;
  public Texture2D(int w,int h,TextureFormat f,bool mip){width=w;height=h;format=f;data=new Color32[w*h];}
  public Color32[] GetPixels32(){if(!readable)throw new Exception("unreadable");return (Color32[])data.Clone();}
  public void SetPixels32(Color32[] p){data=(Color32[])p.Clone();}
  public void SetPixels32(int x,int y,int w,int h,Color32[] p){for(int j=0;j<h;j++)for(int i=0;i<w;i++)data[(y+j)*width+x+i]=p[j*w+i];}
  public void SetPixels(int x,int y,int w,int h,Color[] p){Color32[] c=new Color32[p.Length];for(int i=0;i<c.Length;i++)c[i]=new Color32((byte)Math.Round(p[i].r*255),(byte)Math.Round(p[i].g*255),(byte)Math.Round(p[i].b*255),(byte)Math.Round(p[i].a*255));SetPixels32(x,y,w,h,c);}
  public void Apply(bool a,bool b){if(failUpload)throw new Exception("upload");uploads++;}
  public void ReadPixels(Rect r,int x,int y){if(format!=TextureFormat.ARGB32)throw new Exception("Unity4.3 documented readback requires ARGB32");data=(Color32[])RenderTexture.active.data.Clone();}
 }
 public class RenderTexture:Texture {public static RenderTexture active;public Color32[] data;public static int acquired,released;public static RenderTexture GetTemporary(int w,int h,int d,RenderTextureFormat f){acquired++;return new RenderTexture{width=w,height=h};}public static void ReleaseTemporary(RenderTexture r){released++;}}
 public static class Graphics {
  public static Texture loseOnRepeated,forceZero;public static Hashtable blits=new Hashtable();
  public static void Blit(Texture t,RenderTexture r){int count=blits.ContainsKey(t)?(int)blits[t]:0;blits[t]=count+1;r.data=t==forceZero||t==loseOnRepeated&&count>0?new Color32[t.width*t.height]:(Color32[])((Texture2D)t).data.Clone();}
 }
 public class Shader:Object {public Shader(string n){name=n;}}
 public class Material:Object {public Shader shader;public Texture mainTexture;public int renderQueue=4000;public Material(Shader s){shader=s;}public Material(Material source){shader=source.shader;mainTexture=source.mainTexture;renderQueue=source.renderQueue;}}
 public class Renderer:Object {public Material[] sharedMaterials;}
 public class Transform:Object {public Vector3 localScale=new Vector3(13,13,1);}
 public class GameObject:Object {public bool activeInHierarchy=true;}
 public static class Resources {public static Object[] FindObjectsOfTypeAll(Type t){ArrayList a=new ArrayList();foreach(Object o in Object.all)if(t.IsInstanceOfType(o))a.Add(o);return (Object[])a.ToArray(typeof(Object));}}
 public static class SystemInfo {public static int maxTextureSize=4096;} public static class Time {public static int frameCount;}
 public static class Debug {public static void LogWarning(object s){}public static void Log(object s){}}
}
public class BetterList<T> {public int size;public T[] buffer=new T[100];public void Add(T v){buffer[size++]=v;}}
public class UIWidget:UnityEngine.Object {public Material material;public bool enabled=true;public GameObject gameObject=new GameObject();public int visibleFlag=1;public Transform cachedTransform=new Transform();public int changes;public virtual void MarkAsChanged(){changes++;}}
public class UILabel:UIWidget {public UIFont font;public string processedText="12";}
public class UIAtlas {public Material spriteMaterial;}
public class UIDrawCall:UnityEngine.Object {
 public Material material;public Renderer renderer;
 public UnityEngine.Object GetComponent(Type type){return type==typeof(Renderer)?renderer:null;}
}
public class UIFont:UnityEngine.Object {public Material material;public BMFont bmFont=new BMFont();public int size=13;public Rect uvRect=new Rect(.125f,.25f,.5f,.5f);}
public class BMFont {public int texWidth=64,texHeight=64;public BMGlyph GetGlyph(int c){return new BMGlyph();}}
public class BMGlyph {public int x,y,width,height,offsetX,offsetY,advance;}
public static partial class CIM2HiDpiV1 {
 internal static string FontShaderName(Material material){return material==null || material.shader==null ? String.Empty : material.shader.name;}
 internal sealed class GlyphBitmap {internal int width,height,left,top,advance;internal byte[] alpha;}
 internal static string HiDpiFontFamily="Microsoft YaHei UI";
 internal static Texture HiDpiGlyphTexture;
 internal static float testScale=1.7f;internal static int scaleCalls;internal static float HudScale(){scaleCalls++;return testScale;}
 internal static bool HiDpiActive(){return true;}
 internal static Hashtable rememberedInk=new Hashtable();
 internal static void FontRememberInk(UIFont source,Texture original,bool hud){if(rememberedInk.ContainsKey(source.bmFont))return;HudReadOriginal(original,original.width,original.height);rememberedInk[source.bmFont]=true;}
 internal static float FontGlyphScale(BMFont bitmap,int pixels,bool outlined){return .5f;}
 internal static int GlyphAtlasRasterSize(char c,int p){return p;}
 internal static GlyphBitmap GlyphReference(char c,int p){return new GlyphBitmap{width=2,height=2,left=1,top=3,advance=4,alpha=new byte[]{0,64,128,255}};}
 internal static bool visualRasterFailure;
 internal static GlyphBitmap GlyphVisualReference(char c,int p){if(visualRasterFailure)throw new InvalidOperationException("analysis failed for a supported glyph");return GlyphReference(c,p);}
}
public class HudHarness {
 static int checks;static void Check(string n,bool v){checks++;if(!v)throw new Exception(n);Console.WriteLine("PASS "+n);}
 static Texture2D Original(){Texture2D t=new Texture2D(128,128,TextureFormat.RGBA32,false);t.data[0]=new Color32(11,12,13,14);return t;}
 static UIFont Font(Texture2D t){return new UIFont{material=new Material(new Shader("Custom/HudShader")){mainTexture=t,name="HUD Atlas"}};}
 static bool NoDangling(Renderer renderer)
 {
  foreach(Material material in renderer.sharedMaterials)
   if(!System.Object.ReferenceEquals(material,null)&&!System.Object.ReferenceEquals(material.mainTexture,null)&&material.mainTexture.destroyed)return false;
  return true;
 }
 static Color32 Sample(Material material,Vector2 uv)
 {
  Texture2D texture=(Texture2D)material.mainTexture;
  return texture.data[(int)(uv.y*texture.height)*texture.width+(int)(uv.x*texture.width)];
 }
 static bool Same(Color32 a,Color32 b){return a.r==b.r&&a.g==b.g&&a.b==b.b&&a.a==b.a;}
 static bool Ready(UIFont font){if(CIM2HiDpiV1.HudReady(font))return true;Time.frameCount++;CIM2HiDpiV1.HudTick();return CIM2HiDpiV1.HudReady(font);}
 static void LatePanelActivation()
 {
  Time.frameCount++; // Permit HudTick to run later in this same modeled frame.
  Texture2D original=Original();original.data[64*128+64]=new Color32(255,0,0,255);original.data[64*128+96]=new Color32(255,255,0,255);
  UIFont font=Font(original);Material earlyMaterial=new Material(font.material);
  UIDrawCall earlyPanel=new UIDrawCall{material=font.material,renderer=new Renderer{sharedMaterials=new Material[]{earlyMaterial}}};
  UILabel latePanelLabel=new UILabel{font=font,material=font.material};
  // Panel A has already submitted these source-normalized mesh coordinates.
  BetterList<Vector2> earlyMesh=new BetterList<Vector2>();earlyMesh.Add(new Vector2(.5f,.5f));earlyMesh.Add(new Vector2(.75f,.5f));
  Color32 red=Sample(earlyMaterial,earlyMesh.buffer[0]),yellow=Sample(earlyMaterial,earlyMesh.buffer[1]);
  bool available=CIM2HiDpiV1.HudReady(latePanelLabel.font); // Panel B's first OnFill.
  Check("late panel readiness preserves earlier red and yellow mesh samples",Same(red,Sample(earlyMaterial,earlyMesh.buffer[0]))&&Same(yellow,Sample(earlyMaterial,earlyMesh.buffer[1])));
  Check("late panel waits for the next boundary",!available&&font.material.mainTexture==original);
  CIM2HiDpiV1.HudTick();
  Check("same-frame tick cannot publish late panel source",font.material.mainTexture==original&&Same(red,Sample(earlyMaterial,earlyMesh.buffer[0])));
  Time.frameCount++;CIM2HiDpiV1.HudTick();
  Check("next boundary activates pending shared provider",CIM2HiDpiV1.HudReady(font)&&font.material.mainTexture!=original&&latePanelLabel.changes>0);
  // Both panels now refill before rendering and receive the composite mapping.
  CIM2HiDpiV1.HudRemapBuffers(latePanelLabel,earlyMesh,0);
  Check("refilled shared meshes retain source encoded colors",Same(red,Sample(earlyMaterial,earlyMesh.buffer[0]))&&Same(yellow,Sample(earlyMaterial,earlyMesh.buffer[1])));
  UIFont replaced=Font(Original());CIM2HiDpiV1.HudReady(replaced);Texture external=Original();replaced.material.mainTexture=external;
  Time.frameCount++;CIM2HiDpiV1.HudTick();
  Check("pending activation never overwrites an external replacement",replaced.material.mainTexture==external&&!CIM2HiDpiV1.HudReady(replaced));
  CIM2HiDpiV1.HudRestore();CIM2HiDpiV1.HudResume();
  Check("source replacement failure never silently retries after resume",!CIM2HiDpiV1.HudReady(replaced)&&replaced.material.mainTexture==external);
  UIFont paused=Font(Original());Texture pausedSource=paused.material.mainTexture;CIM2HiDpiV1.HudReady(paused);CIM2HiDpiV1.HudRestore();
  Time.frameCount++;CIM2HiDpiV1.HudTick();
  Check("restore cancels an unpublished pending activation",!CIM2HiDpiV1.HudReady(paused)&&paused.material.mainTexture==pausedSource);
  CIM2HiDpiV1.HudResume();
  Check("user-paused pending source can activate after resume",Ready(paused));
 }
 static void ToggleDrawTextures()
 {
  Texture2D original=Original();UIFont font=Font(original);Material source=font.material;
  Material clipped=new Material(source),depth=new Material(source),externalSlot=new Material(source);
  Texture external=Original();externalSlot.mainTexture=external;
  Renderer renderer=new Renderer{sharedMaterials=new Material[]{clipped,depth,externalSlot}};
  UIDrawCall draw=new UIDrawCall{material=source,renderer=renderer};
  Material unrelatedSource=new Material(source),unrelatedSlot=new Material(source);
  UIDrawCall unrelated=new UIDrawCall{material=unrelatedSource,renderer=new Renderer{sharedMaterials=new Material[]{unrelatedSlot}}};
  Texture prior=null;
  for(int round=0;round<2;round++)
  {
   Check("toggle draw source activates round "+round,Ready(font));
   Texture current=source.mainTexture;
   Check("retained clipped and depth materials receive the current composite round "+round,clipped.mainTexture==current&&depth.mainTexture==current&&!System.Object.ReferenceEquals(current,prior));
   Check("independent material slot retains external texture round "+round,externalSlot.mainTexture==external);
   Check("unrelated draw retains its texture round "+round,unrelated.renderer.sharedMaterials[0].mainTexture==original);
   CIM2HiDpiV1.HudRestore();
   Check("draw materials restore the original before composite destruction round "+round,source.mainTexture==original&&clipped.mainTexture==original&&depth.mainTexture==original&&current.destroyed);
   Check("stopped draw has no reference to a destroyed composite round "+round,NoDangling(renderer)&&NoDangling(unrelated.renderer));
   Check("draw source identity and independently replaced slot survive round "+round,draw.material==source&&externalSlot.mainTexture==external);
   prior=current;CIM2HiDpiV1.HudResume();
  }
  UIFont changed=Font(Original());Material changedClone=new Material(changed.material);
  Renderer changedRenderer=new Renderer{sharedMaterials=new Material[]{changedClone}};
  UIDrawCall changedDraw=new UIDrawCall{material=changed.material,renderer=changedRenderer};
  Check("external-source draw activates",Ready(changed));
  Texture old=changed.material.mainTexture,newSource=Original();changed.material.mainTexture=newSource;
  Time.frameCount++;CIM2HiDpiV1.HudTick();
  Check("source replacement remains intact while old owned draw slots follow it",changedDraw.material.mainTexture==newSource&&changedClone.mainTexture==newSource&&old.destroyed&&NoDangling(changedRenderer));
 }
 static void PendingFontLifecycle()
 {
  UIFont expired=Font(Original());Material shared=expired.material;Texture original=shared.mainTexture;
  Check("old font reserves source without publishing",!CIM2HiDpiV1.HudReady(expired));
  UnityEngine.Object.Destroy(expired);Time.frameCount++;CIM2HiDpiV1.HudTick();
  UIFont nextScene=new UIFont{material=shared};
  Check("new scene font can reuse destroyed pending font material",Ready(nextScene)&&shared.mainTexture!=original);
  UIFont rebound=Font(Original());Material oldMaterial=rebound.material;
  CIM2HiDpiV1.HudReady(rebound);rebound.material=Font(Original()).material;
  Time.frameCount++;CIM2HiDpiV1.HudTick();
  Check("rebound pending font does not poison former material",Ready(new UIFont{material=oldMaterial}));
  Texture2D broken=new Texture2D(2048,2048,TextureFormat.RGBA32,false);UIFont failed=Font(broken);
  Check("genuine source failure remains disabled",!Ready(failed));
  CIM2HiDpiV1.HudRestore();CIM2HiDpiV1.HudResume();
  Check("another font cannot retry a genuine failed material",!Ready(new UIFont{material=failed.material})&&failed.material.mainTexture==broken);
 }
 static uint PixelHash(Color32[] pixels)
 {
  uint hash=2166136261u;foreach(Color32 c in pixels){hash=unchecked((hash^c.r)*16777619u);hash=unchecked((hash^c.g)*16777619u);hash=unchecked((hash^c.b)*16777619u);hash=unchecked((hash^c.a)*16777619u);}return hash;
 }
 static Color32[] RetainedRegion(UIFont font,int width,int height)
 {
  Texture2D composite=font.material.mainTexture as Texture2D;Color32[] pixels=new Color32[width*height];
  for(int y=0;y<height;y++)for(int x=0;x<width;x++)pixels[y*width+x]=composite.data[(y+1)*composite.width+x+1];
  return pixels;
 }
 static long AlphaSum(Color32[] pixels){long sum=0;foreach(Color32 c in pixels)sum+=c.a;return sum;}
 static void RetainedUnreadablePixels()
 {
  Texture2D original=Original();original.readable=false;
  for(int i=0;i<original.data.Length;i++)original.data[i]=new Color32((byte)(i%251),(byte)(i%241),(byte)(i%239),(byte)(1+i%255));
  uint expected=PixelHash(original.data);long alpha=AlphaSum(original.data);UIFont font=Font(original);Graphics.loseOnRepeated=original;
  for(int round=0;round<3;round++)
  {
   Check("unreadable source starts after repeated-readback fault round "+round,Ready(font));
   Color32[] retained=RetainedRegion(font,128,128);
   Check("original RGBA hash and alpha survive resume round "+round,PixelHash(retained)==expected&&AlphaSum(retained)==alpha);
   Check("unreadable original is read from GPU only once round "+round,(int)Graphics.blits[original]==1);
   CIM2HiDpiV1.HudRestore();CIM2HiDpiV1.HudResume();
  }
  Graphics.loseOnRepeated=null;
  Texture2D replacement=Original();replacement.readable=false;replacement.data[0]=new Color32(7,8,9,255);font.material.mainTexture=replacement;
  Check("replacement source object invalidates unreadable pixel identity",Ready(font)&&PixelHash(RetainedRegion(font,128,128))==PixelHash(replacement.data)&&(int)Graphics.blits[replacement]==1);
  CIM2HiDpiV1.HudRestore();CIM2HiDpiV1.HudResume();
  replacement.width=64;replacement.height=64;replacement.data=new Color32[64*64];replacement.data[17]=new Color32(4,3,2,200);
  Check("same texture resized invalidates cached original dimensions",Ready(font)&&PixelHash(RetainedRegion(font,64,64))==PixelHash(replacement.data)&&(int)Graphics.blits[replacement]==2);
  CIM2HiDpiV1.HudRestore();CIM2HiDpiV1.HudResume();
  Texture2D readable=Original();font.material.mainTexture=readable;
  Check("readable source initially preserves its current pixels",Ready(font)&&PixelHash(RetainedRegion(font,128,128))==PixelHash(readable.data));
  CIM2HiDpiV1.HudRestore();CIM2HiDpiV1.HudResume();readable.data[0]=new Color32(90,80,70,250);
  Check("readable source external pixel changes remain visible after resume",Ready(font)&&PixelHash(RetainedRegion(font,128,128))==PixelHash(readable.data)&&!Graphics.blits.ContainsKey(readable));
  CIM2HiDpiV1.HudRestore();CIM2HiDpiV1.HudResume();
  Texture2D emptyReadback=Original();emptyReadback.readable=false;Graphics.forceZero=emptyReadback;UIFont emptyFont=Font(emptyReadback);
  Check("all-transparent GPU readback falls back without publishing a composite",!Ready(emptyFont)&&emptyFont.material.mainTexture==emptyReadback);
  Check("empty GPU readback is not retained as a successful source snapshot",((CIM2HiDpiV1.HudOriginalPixels)CIM2HiDpiV1.HiDpiHudOriginals[emptyReadback]).pixels==null);
  Graphics.forceZero=null;
  var remember=typeof(CIM2HiDpiV1).GetMethod("HudRememberOriginalSource",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
  Texture2D glyph=Original();CIM2HiDpiV1.HiDpiGlyphTexture=glyph;remember.Invoke(null,new object[]{glyph});
  Check("global glyph texture is never enrolled as an original HUD snapshot",!CIM2HiDpiV1.HiDpiHudOriginals.ContainsKey(glyph));
  UIFont active=Font(Original());Check("composite cache exclusion initializes its source",Ready(active));
  Texture composite=active.material.mainTexture;remember.Invoke(null,new object[]{composite});
  Check("owned composite texture is never enrolled as an original HUD snapshot",!CIM2HiDpiV1.HiDpiHudOriginals.ContainsKey(composite));
  UnityEngine.Object.Destroy(original);Time.frameCount=(Time.frameCount/120+1)*120;CIM2HiDpiV1.HudTick();
  Check("destroyed original textures release their retained CPU snapshots",!CIM2HiDpiV1.HiDpiHudOriginals.ContainsKey(original));
 }
 static void VisualBackendRecovery()
 {
  UIFont font=Font(Original());Check("visual backend recovery source initialized",Ready(font));
  UILabel label=new UILabel{font=font,material=font.material,processedText="12"};
  CIM2HiDpiV1.HudPrepareLabel(label);
  Check("healthy dynamic label does not require native fallback",!CIM2HiDpiV1.HudUseNativePrint(font));
  CIM2HiDpiV1.visualRasterFailure=true;label.processedText="3";CIM2HiDpiV1.HudPrepareLabel(label);
  Check("preparation analysis failure selects complete native label",CIM2HiDpiV1.HudUseNativePrint(font));
  Check("failure retains published composite until frame boundary",CIM2HiDpiV1.HudAtlas(font.material).active);
  CIM2HiDpiV1.visualRasterFailure=false;Time.frameCount++;CIM2HiDpiV1.HudTick();
  Check("failure restores source at boundary",!CIM2HiDpiV1.HudAtlas(font.material).active);
  UIFont mid=Font(Original());Check("mid-print recovery source initialized",Ready(mid));
  CharacterInfo info;CIM2HiDpiV1.visualRasterFailure=true;
  Check("mid-print analysis failure detected",!CIM2HiDpiV1.HudGlyphInfo(mid,'7',16,out info));
  Check("mid-print failure selects complete native label",CIM2HiDpiV1.HudUseNativePrint(mid));
  CIM2HiDpiV1.visualRasterFailure=false;
 }
 static void CurrentFillPreparation()
 {
  Texture2D original=Original();
  UIFont font=Font(original);
  Check("current fill initializes its HUD provider",Ready(font));
  UILabel label=new UILabel{font=font,material=font.material,processedText="7"};
  Texture2D atlas=(Texture2D)font.material.mainTexture;
  int changes=label.changes, uploads=atlas.uploads;
  CIM2HiDpiV1.HudPrepareLabel(label);
  Check("current fill prepares and uploads its digit",atlas.uploads==uploads+1);
  Check("successful preparation does not dirty the next fill",label.changes==changes);
  CharacterInfo digit;
  Check("current fill finds the prepared glyph without uploading it again",
        CIM2HiDpiV1.HudGlyphInfo(font,'7',CIM2HiDpiV1.HudLabelPixels(label),out digit)&&atlas.uploads==uploads+1);
  BetterList<Vector2> uv=new BetterList<Vector2>();
  uv.Add(new Vector2(digit.uv.x,digit.uv.y));
  CIM2HiDpiV1.HudRecordPrint(label,true);
  CIM2HiDpiV1.HudRemapBuffers(label,uv,0);
  Check("current fill retains the prepared composite UV and material",
        digit.uv.width>0&&uv.buffer[0].x==digit.uv.x&&uv.buffer[0].y==digit.uv.y&&
        font.material==label.material&&font.material.mainTexture==atlas);
  label.processedText="8";
  CIM2HiDpiV1.visualRasterFailure=true;
  CIM2HiDpiV1.HudPrepareLabel(label);
  Check("failed preparation selects native print and retains the published atlas until the boundary",
        CIM2HiDpiV1.HudUseNativePrint(font)&&font.material.mainTexture==atlas);
  CIM2HiDpiV1.visualRasterFailure=false;
  int beforeRecovery=label.changes;
  Time.frameCount++;
  CIM2HiDpiV1.HudTick();
  Check("fallback recovery still dirties the label and restores its source",
        label.changes>beforeRecovery&&font.material.mainTexture==original);
 }
 public static int Main(){try{
  Texture2D original=Original();original.readable=false;UIFont f=Font(original);Material identity=f.material;UILabel l=new UILabel{font=f,material=f.material};
  Check("initialize unreadable 128 HUD atlas",Ready(f));
  Check("one GPU readback released",RenderTexture.acquired==1&&RenderTexture.released==1&&RenderTexture.active==null);
  Texture2D atlas=f.material.mainTexture as Texture2D;Check("material identity and shader retained",f.material==identity&&identity.shader.name=="Custom/HudShader"&&identity.renderQueue==4000);
  Check("bounded separate atlas",atlas!=original&&atlas.width<=2048&&atlas.height<=2048);
  Check("original atlas pixels preserved",atlas.data[atlas.width+1].r==11&&atlas.data[atlas.width+1].b==13);
  Check("source texture for fresh and cached widgets",CIM2HiDpiV1.HudOriginalTexture(l,atlas)==original);
  Check("atlas consumers retain the source texture dimensions",CIM2HiDpiV1.HudOriginalAtlasTexture(new UIAtlas{spriteMaterial=identity},atlas)==original);
  BMGlyph face=new BMGlyph{x=4,y=8,width=6,height=10,offsetX=1,offsetY=2,advance=8};
  BetterList<Vector3> faceVertices=new BetterList<Vector3>();BetterList<Vector2> faceUvs=new BetterList<Vector2>();BetterList<Color> faceColors=new BetterList<Color>();
  Check("yellow waiting face stays a native bitmap symbol",CIM2HiDpiV1.HudPrintSymbol(f,'O',face,3,13,new Color(1,1,0,1),faceVertices,faceUvs,faceColors));
  Check("face retains original baseline and dimensions",faceVertices.size==4&&Math.Abs(faceVertices.buffer[0].x-10f/13)<1e-6&&Math.Abs(faceVertices.buffer[0].y+15f/13)<1e-6&&Math.Abs(faceVertices.buffer[2].x-4f/13)<1e-6&&Math.Abs(faceVertices.buffer[2].y+25f/13)<1e-6);
  Check("face UV uses original font subrect inside composite",Math.Abs(faceUvs.buffer[0].x-27f/1024)<1e-6&&Math.Abs(faceUvs.buffer[0].y-89f/1024)<1e-6&&Math.Abs(faceUvs.buffer[2].x-21f/1024)<1e-6&&Math.Abs(faceUvs.buffer[2].y-79f/1024)<1e-6);
  Check("face keeps its encoded yellow color",faceColors.buffer[0].r==1&&faceColors.buffer[0].g==1&&faceColors.buffer[0].b==0&&faceColors.buffer[0].a==1);
  Check("angry face also stays native",CIM2HiDpiV1.HudPrintSymbol(f,'A',face,3,13,new Color(1,0,0,1),faceVertices,faceUvs,faceColors));
  int faceCount=faceVertices.size;
  Check("ordinary HUD digits remain eligible for dynamic glyphs",!CIM2HiDpiV1.HudPrintSymbol(f,'1',face,3,13,new Color(1,1,1,1),faceVertices,faceUvs,faceColors)&&faceVertices.size==faceCount);
  Check("PPI raster size",CIM2HiDpiV1.HudLabelPixels(l)==19);
  int scaleCalls=CIM2HiDpiV1.scaleCalls;for(int k=0;k<100;k++)CIM2HiDpiV1.HudPixelScale(.019f);Check("scale resolved once per frame",CIM2HiDpiV1.scaleCalls==scaleCalls);
  int beforePrepare=atlas.uploads;CIM2HiDpiV1.HudPrepareLabel(l);Check("preparation uploads text in one batch",atlas.uploads==beforePrepare+1);
  CIM2HiDpiV1.HudPrepareLabel(l);Check("stable labels perform no upload",atlas.uploads==beforePrepare+1);
  CharacterInfo info;Check("GDI glyph available",CIM2HiDpiV1.HudGlyphInfo(f,'1',23,out info));
  int gx=(int)Math.Round(info.uv.x*atlas.width),gy=(int)Math.Round(info.uv.y*atlas.height);Color32 ink=atlas.data[gy*atlas.width+gx];
  Check("HUD quad contains glyph ink only",info.vert.x==1&&info.vert.y==3&&info.vert.width==2&&info.vert.height==-2);
  Check("HUD edge uses original grayscale alpha without a black border",ink.r==0&&ink.g==0&&ink.b==255&&ink.a==128);
  Color32 fill=atlas.data[gy*atlas.width+gx+1];
  Check("bottom-up HUD fill keeps full tint and opacity",fill.r==0&&fill.g==0&&fill.b==255&&fill.a==255);
  Color32 margin=atlas.data[gy*atlas.width+gx-1];Check("transparent margin cannot introduce black fringes",margin.r==0&&margin.b==255&&margin.a==0);
  BetterList<Vector2> u=new BetterList<Vector2>();u.Add(new Vector2(7,7));int start=CIM2HiDpiV1.HudBufferStart(u);u.Add(new Vector2(0,0));u.Add(new Vector2(1,1));
  CIM2HiDpiV1.HudRemapBuffers(l,u,start);Check("only appended bitmap UV remapped",u.buffer[0].x==7&&Math.Abs(u.buffer[1].x-1f/atlas.width)<1e-6&&Math.Abs(u.buffer[2].x-129f/atlas.width)<1e-6);
  CIM2HiDpiV1.HudRecordPrint(l,true);BetterList<Vector2> dynamicUv=new BetterList<Vector2>();dynamicUv.Add(new Vector2(.8f,.9f));CIM2HiDpiV1.HudRemapBuffers(l,dynamicUv,0);Check("dynamic font UV untouched",dynamicUv.buffer[0].x==.8f);
  CIM2HiDpiV1.HudRemapBuffers(l,faceUvs,0);Check("native face UV stays valid in a mixed dynamic label",Math.Abs(faceUvs.buffer[0].x-27f/1024)<1e-6&&Math.Abs(faceUvs.buffer[0].y-89f/1024)<1e-6);
  Vector3 sz=CIM2HiDpiV1.HudScreenSize(new Vector3(10,4,0));Check("avoidance and root scale consistent",Math.Abs(sz.x-17*11f/13)<1e-5&&Math.Abs(CIM2HiDpiV1.HudPixelScale(.019f)-.0323f*11f/13)<1e-5);
  Texture2D.failUpload=true;CharacterInfo bad;Check("upload failure is deferred",!CIM2HiDpiV1.HudGlyphInfo(f,'8',24,out bad)&&identity.mainTexture==atlas);
  Check("pending readiness preserves composite UV provider",Ready(f));
  int uploadsBefore=atlas.uploads;Check("pending cached glyph needs no upload",CIM2HiDpiV1.HudGlyphInfo(f,'1',23,out bad)&&atlas.uploads==uploadsBefore);
  Check("pending unpublished glyph stays unavailable",!CIM2HiDpiV1.HudGlyphInfo(f,'8',24,out bad));
  Texture2D.failUpload=false;Time.frameCount++;CIM2HiDpiV1.HudTick();Check("next tick restores original",identity.mainTexture==original&&!CIM2HiDpiV1.HudOwnMaterial(identity)&&l.changes>0);
  Check("restored cached composite texture overridden",CIM2HiDpiV1.HudOriginalTexture(l,atlas)==original);
  Check("restored atlas texture overrides a cached composite",CIM2HiDpiV1.HudOriginalAtlasTexture(new UIAtlas{spriteMaterial=identity},atlas)==original);
  Check("failed source does not retry",!Ready(f));
  UIFont full=Font(Original());Check("capacity test initialized",Ready(full));Texture fullAtlas=full.material.mainTexture;
  CIM2HiDpiV1.HudAtlasUse state=(CIM2HiDpiV1.HudAtlasUse)CIM2HiDpiV1.HiDpiHudAtlases[full.material];state.x=state.side-1;state.y=state.side-1;state.row=2;
  Check("capacity failure retains published atlas this frame",!CIM2HiDpiV1.HudGlyphInfo(full,'9',25,out bad)&&full.material.mainTexture==fullAtlas&&Ready(full));
  Time.frameCount++;CIM2HiDpiV1.HudTick();Check("capacity failure restores source",full.material.mainTexture==state.original&&!Ready(full));
  UIFont changed=Font(Original());Check("external replacement test initialized",Ready(changed));Texture external=Original();changed.material.mainTexture=external;
  Time.frameCount++;CIM2HiDpiV1.HudTick();Check("external texture replacement is preserved",changed.material.mainTexture==external&&!Ready(changed));
  UIFont dead=Font(Original());Check("destroyed material test initialized",Ready(dead));Texture deadAtlas=dead.material.mainTexture;int statesBefore=CIM2HiDpiV1.HiDpiHudAtlases.Count;UnityEngine.Object.Destroy(dead.material);
  Time.frameCount++;CIM2HiDpiV1.HudTick();Check("Unity fake-null source releases helper texture and state",deadAtlas.destroyed&&CIM2HiDpiV1.HiDpiHudAtlases.Count==statesBefore-1);
  UIFont huge=Font(new Texture2D(2048,2048,TextureFormat.RGBA32,false));Texture hugeOriginal=huge.material.mainTexture;Check("oversize reserved image falls back",!Ready(huge)&&huge.material.mainTexture==hugeOriginal);
  var routeMethod=typeof(CIM2HiDpiV1).GetMethod("HudRouteColor",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
  Check("HUD has a legible route-prefix policy",routeMethod!=null);
  Color originalGray=new Color(128f/255,128f/255,128f/255,.75f);
  Color route=(Color)routeMethod.Invoke(null,new object[]{"[808080]5P-[-]2/30",0,originalGray});
  Check("route prefix is readable without an outline",route.r>=.9f&&route.g>=.9f&&route.b>=.9f&&route.a==originalGray.a);
  Color other=(Color)routeMethod.Invoke(null,new object[]{"[808080]5P-[-]2/30",12,originalGray});
  Check("capacity and other tokens retain their colors",other.r==originalGray.r&&other.a==originalGray.a);
  other=(Color)routeMethod.Invoke(null,new object[]{"[808080]status",0,originalGray});
  Check("ordinary gray HUD text keeps its color",other.r==originalGray.r);
  ToggleDrawTextures();
  RetainedUnreadablePixels();
  LatePanelActivation();
  VisualBackendRecovery();
  CurrentFillPreparation();
  PendingFontLifecycle();
  Console.WriteLine("CHECKS "+checks);return 0;
 }catch(Exception e){Console.WriteLine(e);return 1;}}
}
