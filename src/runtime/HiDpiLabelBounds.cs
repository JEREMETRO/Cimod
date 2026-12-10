using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    internal sealed class FontNativeLabelBoundsUse
    {
        internal UIFont source;
        internal string raw;
        internal int width,size,horizontal,vertical;
        internal float scaleX;
        internal bool encoding,supportEncoding,multiline,password,showLast,truncate,empty;
        internal Vector2 measured;
    }
    internal static Hashtable HiDpiNativeLabelBounds=new Hashtable(FontLabelIdentityComparer.Instance);
    private static readonly FieldInfo HiDpiNativeLabelWidth=typeof(UILabel).GetField("mMaxLineWidth",BindingFlags.Instance|BindingFlags.NonPublic);
    private static readonly FieldInfo HiDpiNativeLabelTruncate=typeof(UILabel).GetField("mTruncateLines",BindingFlags.Instance|BindingFlags.NonPublic);

    internal static Vector2 FontNativeLabelMeasure(UIFont source,UILabel label,bool encoding)
    {
        if(System.Object.ReferenceEquals(source,null)||System.Object.ReferenceEquals(label,null))return new Vector2();
        // Only the two private field values need reflection. Field discovery is
        // cached; unchanged keys never repeat native wrapping or measurement.
        string raw=label.text??String.Empty;
        int width=(int)HiDpiNativeLabelWidth.GetValue(label);
        bool truncate=(bool)HiDpiNativeLabelTruncate.GetValue(label);
        float scaleX=label.cachedTransform.localScale.x;
        bool supportEncoding=label.supportEncoding,multiline=label.multiLine;
        bool password=label.password,showLast=label.showLastPasswordChar;
        int size=source.size,horizontal=source.horizontalSpacing,vertical=source.verticalSpacing;
        FontNativeLabelBoundsUse use=HiDpiNativeLabelBounds[label] as FontNativeLabelBoundsUse;
        if(use!=null && System.Object.ReferenceEquals(use.source,source) && use.raw==raw &&
            use.width==width && use.scaleX.Equals(scaleX) && use.encoding==encoding &&
            use.supportEncoding==supportEncoding && use.multiline==multiline &&
            use.password==password && use.showLast==showLast && use.truncate==truncate &&
            use.size==size && use.horizontal==horizontal && use.vertical==vertical)return use.measured;

        // Rebuild the original get_processedText result from authoritative raw
        // text. The label's current processedText may already use natural Wrap.
        string processed=raw.Replace("\\n","\n");
        if(password)
        {
            processed=source.WrapText(processed,100000,false,false,false);
            int count=processed.Length;
            processed=showLast && count>0 ? new string('*',count-1)+processed[count-1] : new string('*',count);
        }
        else
        {
            string complete;
            bool title=FontLineTitleWrap(label,source,processed,supportEncoding,out complete);
            // Switching away from a line restores the label width during this call.
            width=label.lineWidth;
            if(title)processed=complete;
            else processed=source.WrapText(processed,width>0?width/scaleX:100000,multiline,supportEncoding,truncate);
        }

        Vector2 measured=source.CalculatePrintedSize(processed,encoding);
        use=new FontNativeLabelBoundsUse();use.source=source;use.raw=raw;
        use.width=width;use.scaleX=scaleX;use.encoding=encoding;use.supportEncoding=supportEncoding;
        use.multiline=multiline;use.password=password;use.showLast=showLast;use.truncate=truncate;
        use.size=size;use.horizontal=horizontal;use.vertical=vertical;use.measured=measured;
        use.empty=String.IsNullOrEmpty(processed);
        HiDpiNativeLabelBounds[label]=use;
        return measured;
    }

    internal static void FontForgetNativeLabel(UILabel label)
    {
        FontLineTitleForget(label);
        if(!System.Object.ReferenceEquals(label,null))
        {
            FontDrawForget(label);
            HiDpiNativeLabelBounds.Remove(label);
        }
    }

    internal static Vector2 FontNativeLabelRelativeSize(UIFont source,UILabel label,bool encoding)
    {
        if(System.Object.ReferenceEquals(label,null))return Vector2.one;
        bool fontValid=label.font!=null;
        Vector2 result=Vector2.one;
        if(fontValid)
        {
            if(System.Object.ReferenceEquals(source,null))source=label.font;
            Vector2 measured=FontNativeLabelMeasure(source,label,encoding);
            FontNativeLabelBoundsUse use=HiDpiNativeLabelBounds[label] as FontNativeLabelBoundsUse;
            if(use!=null && !use.empty)result=measured;
        }
        float scaleX=label.cachedTransform.localScale.x;
        result.x=Mathf.Max(result.x,fontValid && scaleX>1 ? label.lineWidth/scaleX : 1);
        result.y=Mathf.Max(result.y,1);
        return result;
    }
}
