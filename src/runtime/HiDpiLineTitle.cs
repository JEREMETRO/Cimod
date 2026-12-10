using System;
using System.Collections;
using System.Text;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    private sealed class LineTitleUse
    {
        internal SelectionPanel panel;
        internal UILabel label;
        internal Transform title,icon,help,active,visible,close,background;
        internal BoxCollider collider;
        internal int originalWidth,extraWidth,extraHeight,pixels,generation;
        internal string raw,result;
        internal UIFont font;
        internal bool encoding;
    }
    private static readonly Hashtable HiDpiLineTitles=new Hashtable(FontLabelIdentityComparer.Instance);

    private static void LineTitleMove(Transform transform,float x,float y)
    {
        if(transform==null)return;
        Vector3 position=transform.localPosition;
        position.x+=x;position.y+=y;transform.localPosition=position;
    }

    private static void LineTitleResize(LineTitleUse use,int width,int height,int buttonGap)
    {
        int dx=width-use.extraWidth,dy=height-use.extraHeight;
        if(dx!=0 || dy!=0)
        {
            Transform root=use.panel.transform;
            if(dy!=0)
            {
                for(int i=0;i<root.childCount;i++)
                {
                    Transform child=root.GetChild(i);
                    if(child!=use.background)LineTitleMove(child,0,child==use.title?dy*.5f:-dy*.5f);
                }
            }
            if(dx!=0)
            {
                LineTitleMove(use.title,-dx*.5f,0);LineTitleMove(use.icon,-dx*.5f,0);
                LineTitleMove(use.help,-dx*.5f,0);LineTitleMove(use.active,dx*.5f,0);
                LineTitleMove(use.visible,dx*.5f,0);LineTitleMove(use.close,dx*.5f,0);
            }
            Vector3 scale=use.background.localScale;
            scale.x+=dx;scale.y+=dy;use.background.localScale=scale;
            Vector3 size=use.collider.size;size.x+=dx;size.y+=dy;use.collider.size=size;
            use.extraWidth=width;use.extraHeight=height;
        }
        int lineWidth=use.originalWidth+width-buttonGap;
        if(use.label.lineWidth!=lineWidth)use.label.lineWidth=lineWidth;
    }

    internal static void FontLineTitleForget(UILabel label)
    {
        if((object)label==null)return;
        LineTitleUse use=HiDpiLineTitles[label] as LineTitleUse;
        if(use==null)return;
        HiDpiLineTitles.Remove(label);
        if(use.label!=null && use.panel!=null && use.collider!=null && use.background!=null)LineTitleResize(use,0,0,0);
    }

    internal static void FontLineTitleRestoreAll()
    {
        foreach(LineTitleUse use in HiDpiLineTitles.Values)
            if(use.label!=null && use.panel!=null && use.collider!=null && use.background!=null)LineTitleResize(use,0,0,0);
        HiDpiLineTitles.Clear();
    }

    private static LineTitleUse LineTitleFind(UILabel label)
    {
        Transform title=label.transform;
        if(title.name!="Title Label" || title.parent==null)return null;
        SelectionPanel panel=title.parent.GetComponent(typeof(SelectionPanel)) as SelectionPanel;
        if(panel==null || !(panel.m_object is LineData) || panel.m_nameLabel==null ||
            panel.m_nameLabel.transform!=title || panel.m_nameLabel.GetComponent(typeof(UILabel))!=label ||
            panel.m_nameLabel.m_iconElement==null || panel.m_helpButton==null || panel.m_activeButton==null ||
            panel.m_visibleButton==null || panel.m_background==null || label.lineWidth<=0)return null;
        LineTitleUse use=new LineTitleUse();use.panel=panel;use.label=label;use.title=title;
        use.icon=panel.m_nameLabel.m_iconElement.transform;use.help=panel.m_helpButton.transform;
        use.active=panel.m_activeButton.transform;use.visible=panel.m_visibleButton.transform;
        use.background=panel.m_background.transform;use.close=title.parent.Find("Close Button");
        use.collider=title.parent.GetComponent(typeof(BoxCollider)) as BoxCollider;use.originalWidth=label.lineWidth;
        if(use.close==null || use.collider==null)return null;
        HiDpiLineTitles[label]=use;return use;
    }

    // Left-aligned UILabel.OnFill passes zero as Print's line-width argument.
    // Its natural spacing may extend past the compact ink envelope.
    private static string LineTitlePlan(FontTextContext context,string text,bool encoding,int limit,out int width,out int lines)
    {
        FontFlowCursor line=new FontFlowCursor();
        float max=0;int start=0;lines=1;
        StringBuilder wrapped=null;
        for(int i=0;i<text.Length;i++)
        {
            char ch=text[i];
            if(ch=='\n')
            {
                max=Math.Max(max,line.inset+Math.Max(line.x,line.right));
                line=new FontFlowCursor();lines++;continue;
            }
            int token=FontLayoutTokenLength(text,i,encoding);
            if(token>0){i+=token-1;continue;}
            int repeats=ch=='\t'?4:1;if(ch=='\t')ch=' ';
            if(ch<32)continue;
            FontLayoutMetric metric=context.Lookup(ch);if(!metric.valid)continue;
            FontFlowCursor next=line;
            next.Append(metric,context.spacing,repeats,false);
            if(line.hasInk && next.inset+Math.Max(next.x,next.right)>limit)
            {
                if(wrapped==null)wrapped=new StringBuilder(text.Length);
                wrapped.Append(text,start,i-start);wrapped.Append('\n');start=i;lines++;
                max=Math.Max(max,line.inset+Math.Max(line.x,line.right));
                next=new FontFlowCursor();next.Append(metric,context.spacing,repeats,false);
            }
            line=next;
        }
        width=(int)Math.Ceiling(Math.Max(max,line.inset+Math.Max(line.x,line.right)));
        if(wrapped==null)return text;
        wrapped.Append(text,start,text.Length-start);return wrapped.ToString();
    }

    internal static bool FontLineTitleWrap(UILabel label,UIFont source,string text,bool encoding,out string result)
    {
        result=text;if(label==null || source==null)return false;
        LineTitleUse use=HiDpiLineTitles[label] as LineTitleUse;
        if(use!=null && (use.panel==null || !(use.panel.m_object is LineData)))
        {FontLineTitleForget(label);return false;}
        if(use==null){use=LineTitleFind(label);if(use==null)return false;}
        int pixels=FontLabelPixels(label);
        if(use.result!=null && use.raw==text && use.font==source && use.encoding==encoding &&
            use.pixels==pixels && use.generation==HiDpiViewportGeneration){result=use.result;return true;}
        FontTextContext context=FontTextContextFor(label,source);if(context==null){FontLineTitleForget(label);return false;}
        string raw=text??String.Empty;
        int room=Math.Max(0,(int)Math.Floor(Width()-(use.collider.size.x-use.extraWidth)));
        int width,lines;
        // The original title envelope ends exactly at the first button edge.
        int buttonGap=Math.Min(4,use.originalWidth-1);
        result=LineTitlePlan(context,raw,encoding,use.originalWidth+room-buttonGap,out width,out lines);
        int extra=Math.Max(0,Math.Min(room,width+buttonGap-use.originalWidth));
        int extraHeight=Math.Max(0,lines-2)*context.lineHeight;
        LineTitleResize(use,extra,extraHeight,buttonGap);
        use.raw=text;use.result=result;use.font=source;use.pixels=pixels;use.encoding=encoding;
        use.generation=HiDpiViewportGeneration;return true;
    }
}
