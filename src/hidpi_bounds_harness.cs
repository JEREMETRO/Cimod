using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;

namespace UnityEngine
{
    public class Object
    {
        public static bool operator ==(Object a,Object b){return System.Object.ReferenceEquals(a,b);}
        public static bool operator !=(Object a,Object b){return !System.Object.ReferenceEquals(a,b);}
        public override bool Equals(object value){return System.Object.ReferenceEquals(this,value);}
        public override int GetHashCode(){return base.GetHashCode();}
    }
    public struct Vector2
    {
        public float x,y;public Vector2(float x,float y){this.x=x;this.y=y;}
        public static Vector2 zero{get{return new Vector2();}}
        public static Vector2 one{get{return new Vector2(1,1);}}
        public static implicit operator Vector3(Vector2 value){return new Vector3(value.x,value.y,0);}
        public static implicit operator Vector2(Vector3 value){return new Vector2(value.x,value.y);}
    }
    public struct Vector3
    {
        public float x,y,z;public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
        public static bool operator ==(Vector3 a,Vector3 b){return a.x==b.x&&a.y==b.y&&a.z==b.z;}
        public static bool operator !=(Vector3 a,Vector3 b){return !(a==b);}
        public override bool Equals(object value){return value is Vector3&&this==(Vector3)value;}
        public override int GetHashCode(){return x.GetHashCode()^y.GetHashCode()^z.GetHashCode();}
    }
    public class Transform
    {
        Vector3 scale=new Vector3(16,16,1);
        public Vector3 localScale{get{return scale;}set{scale=value;}}
    }
    public static class Mathf
    {
        public static int Max(int a,int b){return Math.Max(a,b);}
        public static float Max(float a,float b){return Math.Max(a,b);}
        public static int RoundToInt(float value){return (int)Math.Round(value);}
    }
}

public class BMGlyph
{
    public int advance;
    public int GetKerning(int previous){return 0;}
}
public class BMFont
{
    public int charSize{get;set;}
    public bool isValid{get{return true;}}
    public Dictionary<int,BMGlyph> glyphs=new Dictionary<int,BMGlyph>();
    public BMGlyph GetGlyph(int ch){BMGlyph value;return glyphs.TryGetValue(ch,out value)?value:null;}
}
public static class NGUITools
{
    // Token removal is a boundary dependency; Wrap/Measure themselves are
    // copied from the original DLL by the test runner, never reimplemented.
    public static string StripSymbols(string text)
    {
        StringBuilder output=new StringBuilder();
        for(int i=0;i<text.Length;i++)
        {
            if(text[i]=='['&&i+2<text.Length&&text[i+1]=='-'&&text[i+2]==']'){i+=2;continue;}
            if(text[i]=='['&&i+7<text.Length&&text[i+7]==']'){i+=7;continue;}
            output.Append(text[i]);
        }
        return output.ToString();
    }
}
public class UIFont:UnityEngine.Object
{
    public UIFont mReplacement;
    public BMFont mFont=new BMFont();
    public int mSpacingX,mSpacingY;
    public int size{get{return mFont.charSize;}}
    public int horizontalSpacing{get{return mSpacingX;}}
    public int verticalSpacing{get{return mSpacingY;}}
    public int wraps,measures;public string wrappedInput,measuredInput;public float wrappedWidth;
    public bool wrappedMulti,wrappedEncoding,wrappedTruncate,measuredEncoding;
    public UIFont(){mFont.charSize=16;for(int i=32;i<127;i++)mFont.glyphs[i]=new BMGlyph{advance=7};mFont.glyphs[32].advance=4;mFont.glyphs[0x4E2D]=new BMGlyph{advance=14};}
    public string WrapText(string text,float width,bool multiline,bool encoding,bool truncate)
    {
        wraps++;wrappedInput=text;wrappedWidth=width;wrappedMulti=multiline;wrappedEncoding=encoding;wrappedTruncate=truncate;
        return NativeWrapText(text,width,multiline,encoding,truncate);
    }
    public UnityEngine.Vector2 CalculatePrintedSize(string text,bool encoding)
    {measures++;measuredInput=text;measuredEncoding=encoding;return NativeCalculatePrintedSize(text,encoding);}
    public string NativeWrapText(string text,float width,bool multiline,bool encoding,bool truncate){throw new Exception("Original Wrap IL not installed");}
    public UnityEngine.Vector2 NativeCalculatePrintedSize(string text,bool encoding){throw new Exception("Original Measure IL not installed");}
    public static void EndLine(ref StringBuilder output){throw new Exception("Original EndLine IL not installed");}
}
public class UIWidget:UnityEngine.Object
{
    public bool mChanged;
    public UnityEngine.Transform transform=new UnityEngine.Transform();
    public UnityEngine.Transform cachedTransform{get{return transform;}}
}
public class UILabel:UIWidget
{
    public UIFont mFont=new UIFont();
    public string mText="";
    private int mMaxLineWidth;
    public bool mEncoding,mMultiline=true,mPassword,mShowLastChar,mShouldBeProcessed;
    private bool mTruncateLines;
    public UnityEngine.Vector3 mLastScale;
    public string mProcessedText="NATURAL PROCESSED TEXT MUST NOT BE READ",mLastText;
    public UIFont font{get{return mFont;}set{mFont=value;}}
    public string text{get{return mText;}set{mText=value;}}
    public bool supportEncoding{get{return mEncoding;}set{mEncoding=value;}}
    public bool multiLine{get{return mMultiline;}set{mMultiline=value;}}
    public bool password{get{return mPassword;}set{mPassword=value;}}
    public bool showLastPasswordChar{get{return mShowLastChar;}set{mShowLastChar=value;}}
    public bool hasChanged{get{return true;}set{}}
    public int lineWidth{get{return mMaxLineWidth;}}
    public string processedText{get{throw new Exception("Oracle recursed into processedText");}}
    public UnityEngine.Vector2 relativeSize{get{throw new Exception("Oracle recursed into relativeSize");}}
    public void FixtureWidth(int width){mMaxLineWidth=width;}
    public void FixtureTruncate(bool truncate){mTruncateLines=truncate;}
    public string NativeProcessedText(){throw new Exception("Original processedText IL not installed");}
    public UnityEngine.Vector2 NativeRelativeSize(){throw new Exception("Original relativeSize IL not installed");}
}

public static class BoundsHarness
{
    static int checks;
    static void Check(string name,bool value){checks++;if(!value)throw new Exception("FAIL "+name);}
    static void Near(string name,float value,float expected){Check(name+" actual="+value+" expected="+expected,Math.Abs(value-expected)<0.00001f);}
    static UILabel Label(string text,int width){UILabel label=new UILabel();label.text=text;label.FixtureWidth(width);return label;}
    static UnityEngine.Vector2 CompareOriginal(UILabel label,bool encoding)
    {
        string original=label.NativeProcessedText();
        UnityEngine.Vector2 want=label.font.CalculatePrintedSize(original,encoding);
        string processed=label.mProcessedText;int wraps=label.font.wraps,measures=label.font.measures;
        UnityEngine.Vector2 result=CIM2HiDpiV1.FontNativeLabelMeasure(label.font,label,encoding);
        Near("Original width",result.x,want.x);Near("Original height",result.y,want.y);
        Check("Helper leaves processed cache unchanged",label.mProcessedText==processed);
        Check("One native Wrap and one native Measure",label.font.wraps==wraps+1&&label.font.measures==measures+1);
        return result;
    }
    static void CheckInvalidation(UILabel label,Action change,string name)
    {
        CIM2HiDpiV1.FontNativeLabelMeasure(label.font,label,true);int wraps=label.font.wraps;
        change();CIM2HiDpiV1.FontNativeLabelMeasure(label.font,label,true);
        Check("Cache invalidation "+name,label.font.wraps==wraps+1);
    }
    public static int Main()
    {
        try
        {
            UILabel chinese=Label("\u4E2D\u4E2D",23);
            UnityEngine.Vector2 box=CompareOriginal(chinese,false);
            Near("Native two-line bbox",box.y,2);
            Check("Original width budget",chinese.font.wrappedWidth==23f/16);
            CIM2HiDpiV1.FontLayoutLookup natural=delegate(char ch){CIM2HiDpiV1.FontLayoutMetric m=new CIM2HiDpiV1.FontLayoutMetric();m.valid=true;m.ink=true;m.native=false;m.left=0;m.advance=10.5f;m.width=9;return m;};
            string content=CIM2HiDpiV1.FontLayoutWrap(chinese.text,23f/16,true,false,false,16,0,natural);
            Check("Same raw content naturally fits one line",content==chinese.text);
            Near("Natural content one-line measure",CIM2HiDpiV1.FontLayoutMeasure(content,false,16,16,0,natural).y,1);
            int unchanged=chinese.font.wraps;CIM2HiDpiV1.FontNativeLabelMeasure(chinese.font,chinese,false);
            Check("Stable label reuses native result",chinese.font.wraps==unchanged);
            chinese.text="M\\nM";CompareOriginal(chinese,false);
            Check("Raw literal newline expanded before native Wrap",chinese.font.wrappedInput=="M\nM");
            UILabel single=Label("A B C",15);single.multiLine=false;CompareOriginal(single,false);
            Check("Single-line native flags",!single.font.wrappedMulti&&!single.font.wrappedEncoding&&!single.font.wrappedTruncate);
            UILabel encoded=Label("[FF0000]AB[-] C",30);encoded.supportEncoding=true;CompareOriginal(encoded,true);
            Check("Encoding goes to native Wrap and Measure",encoded.font.wrappedEncoding&&encoded.font.measuredEncoding);
            UILabel trunc=Label("A BBBB C",21);trunc.FixtureTruncate(true);CompareOriginal(trunc,false);
            Check("Truncation passed through",trunc.font.wrappedTruncate);
            UILabel unconstrained=Label("A B",0);CompareOriginal(unconstrained,false);
            Near("No width limit retains original budget",unconstrained.font.wrappedWidth,100000);
            foreach(bool show in new bool[]{false,true})
            {
                UILabel password=Label("[FF0000]AB\\nC",1);password.password=true;password.supportEncoding=true;password.showLastPasswordChar=show;password.FixtureTruncate(true);
                CompareOriginal(password,true);
                Check("Password native flags ignore text flags",!password.font.wrappedMulti&&!password.font.wrappedEncoding&&!password.font.wrappedTruncate);
                Near("Password always wraps at native budget",password.font.wrappedWidth,100000);
                Check("Password mask "+show,password.font.measuredInput==new string('*',show?9:10)+(show?"B":""));
            }
            UILabel empty=Label("",10);CompareOriginal(empty,false);
            UILabel naturalEmpty=Label("\u0128",4);naturalEmpty.font.mFont.glyphs[0x0128]=new BMGlyph{advance=4};naturalEmpty.multiLine=false;
            CIM2HiDpiV1.FontLayoutLookup narrow=delegate(char ch){CIM2HiDpiV1.FontLayoutMetric m=new CIM2HiDpiV1.FontLayoutMetric();m.valid=true;m.ink=true;m.native=false;m.left=0;m.advance=14f/3;m.width=4;return m;};
            Check("Natural wrap can become empty while native text fits",CIM2HiDpiV1.FontLayoutWrap(naturalEmpty.text,4f/16,false,false,false,16,0,narrow)=="");
            UnityEngine.Vector2 nativeNonempty=naturalEmpty.NativeRelativeSize();
            Near("Original narrow label width",nativeNonempty.x,0.25f);
            naturalEmpty.mProcessedText="";
            UnityEngine.Vector2 nativeOracle=CIM2HiDpiV1.FontNativeLabelRelativeSize(naturalEmpty.font,naturalEmpty,false);
            Near("Whole getter oracle ignores empty natural processed text",nativeOracle.x,nativeNonempty.x);
            Near("Whole getter oracle preserves narrow label height",nativeOracle.y,nativeNonempty.y);
            Check("Whole getter leaves empty natural cache unchanged",naturalEmpty.mProcessedText=="");
            UILabel nativeEmpty=Label("",4);
            UnityEngine.Vector2 originalEmpty=nativeEmpty.NativeRelativeSize();
            Near("True empty original label still has width one",originalEmpty.x,1);
            UnityEngine.Vector2 emptyOracle=CIM2HiDpiV1.FontNativeLabelRelativeSize(nativeEmpty.font,nativeEmpty,false);
            Near("Whole getter oracle preserves true empty width",emptyOracle.x,originalEmpty.x);
            Near("Whole getter oracle preserves true empty height",emptyOracle.y,originalEmpty.y);
            foreach(UILabel originalLabel in new UILabel[]{chinese,single,encoded,trunc,unconstrained})
            {
                UnityEngine.Vector2 originalSize=originalLabel.NativeRelativeSize();
                UnityEngine.Vector2 actualSize=CIM2HiDpiV1.FontNativeLabelRelativeSize(originalLabel.font,originalLabel,originalLabel.supportEncoding);
                Near("Full native getter width",actualSize.x,originalSize.x);Near("Full native getter height",actualSize.y,originalSize.y);
            }
            UILabel passwordBounds=Label("ABC",40);passwordBounds.password=true;passwordBounds.showLastPasswordChar=true;
            UnityEngine.Vector2 passwordOriginal=passwordBounds.NativeRelativeSize();
            UnityEngine.Vector2 passwordActual=CIM2HiDpiV1.FontNativeLabelRelativeSize(passwordBounds.font,passwordBounds,false);
            Near("Password full original width",passwordActual.x,passwordOriginal.x);Near("Password full original height",passwordActual.y,passwordOriginal.y);
            int cachedRelative=passwordBounds.font.wraps;CIM2HiDpiV1.FontNativeLabelRelativeSize(passwordBounds.font,passwordBounds,false);
            Check("Relative getter shares stable native wrap cache",passwordBounds.font.wraps==cachedRelative);
            UILabel smallScale=Label("A",4);smallScale.transform.localScale=new UnityEngine.Vector3(1,1,1);
            UnityEngine.Vector2 originalSmallScale=smallScale.NativeRelativeSize();
            UnityEngine.Vector2 actualSmallScale=CIM2HiDpiV1.FontNativeLabelRelativeSize(smallScale.font,smallScale,false);
            Near("Scale one original width minimum",actualSmallScale.x,originalSmallScale.x);
            Near("Scale one original height minimum",actualSmallScale.y,originalSmallScale.y);
            UILabel noFont=Label("A",400);noFont.font=null;
            UnityEngine.Vector2 originalNoFont=noFont.NativeRelativeSize();
            UnityEngine.Vector2 actualNoFont=CIM2HiDpiV1.FontNativeLabelRelativeSize(null,noFont,false);
            Near("Missing font original width",actualNoFont.x,originalNoFont.x);
            Near("Missing font original height",actualNoFont.y,originalNoFont.y);
            UILabel key=Label("A B C",100);CIM2HiDpiV1.FontNativeLabelMeasure(key.font,key,true);
            CheckInvalidation(key,delegate{key.text="A B C D";},"raw");
            CheckInvalidation(key,delegate{key.FixtureWidth(50);},"width");
            CheckInvalidation(key,delegate{key.transform.localScale=new UnityEngine.Vector3(20,16,1);},"scaleX");
            CheckInvalidation(key,delegate{key.multiLine=false;},"multiline");
            CheckInvalidation(key,delegate{key.supportEncoding=true;},"supportEncoding");
            CheckInvalidation(key,delegate{key.password=true;},"password");
            CheckInvalidation(key,delegate{key.showLastPasswordChar=true;},"showLast");
            CheckInvalidation(key,delegate{key.FixtureTruncate(true);},"truncate");
            CheckInvalidation(key,delegate{key.font.mSpacingX=1;},"font horizontal spacing");
            CheckInvalidation(key,delegate{key.font.mSpacingY=2;},"font vertical spacing");
            CheckInvalidation(key,delegate{key.font.mFont.charSize=18;},"font size");
            int beforeEncoding=key.font.wraps;CIM2HiDpiV1.FontNativeLabelMeasure(key.font,key,false);
            Check("Cache invalidation measure encoding",key.font.wraps==beforeEncoding+1);
            UIFont replacement=new UIFont();key.font=replacement;CIM2HiDpiV1.FontNativeLabelMeasure(replacement,key,true);
            Check("Cache invalidation source font reference",replacement.wraps==1);
            CIM2HiDpiV1.FontForgetNativeLabel(key);CIM2HiDpiV1.FontNativeLabelMeasure(replacement,key,true);
            Check("Disposed label cache is forgotten",replacement.wraps==2);
            Check("Disposal notifies the draw cache for the same label",
                Object.ReferenceEquals(CIM2HiDpiV1.ForgottenDrawLabel,key));
            UILabel switched=Label("new object",217);
            CIM2HiDpiV1.restoringTitle=switched;
            CIM2HiDpiV1.FontNativeLabelMeasure(switched.font,switched,false);
            Near("Bounds-first switch wraps at restored width",switched.font.wrappedWidth,194f/16);
            CIM2HiDpiV1.FontNativeLabelMeasure(switched.font,switched,false);
            Check("Restored width is immediately cached",switched.font.wraps==1 && switched.font.measures==1);
            System.Console.WriteLine("PASS original UILabel bbox oracle checks="+checks);return 0;
        }
        catch(Exception error){System.Console.WriteLine(error);return 1;}
    }
}

public static partial class CIM2HiDpiV1 {internal static UILabel restoringTitle; internal static bool FontLineTitleWrap(UILabel label,UIFont font,string text,bool encoding,out string result){if(label==restoringTitle){label.FixtureWidth(194);restoringTitle=null;}result=null;return false;} internal static void FontLineTitleForget(UILabel label){}}

public static partial class CIM2HiDpiV1
{
    internal static UILabel ForgottenDrawLabel;
    // Record the call across the drawing subsystem boundary.
    internal static void FontDrawForget(UILabel label) { ForgottenDrawLabel=label; }
}
