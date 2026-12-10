using System;
using System.Collections;
using UnityEngine;
class LineTitleHarness
{
    static void Assert(bool ok,string name){if(!ok)throw new Exception(name);}
    static T Component<T>(Transform at) where T:Component,new(){T value=new T();value.transform=at;at.parts[typeof(T)]=value;return value;}
    static Transform Child(Transform parent,string name,float x,float y){Transform t=new Transform();t.parent=parent;t.name=name;t.localPosition=new Vector3(x,y,0);parent.children.Add(t);return t;}
    public static int Main(){
        Transform root=new Transform();
        SelectionPanel p=Component<SelectionPanel>(root);p.m_object=new LineData();
        BoxCollider box=Component<BoxCollider>(root); box.size=new Vector3(320,356,0);
        Transform title=Child(root,"Title Label",-90,174);UILabel l=Component<UILabel>(title);l.lineWidth=194;
        p.m_nameLabel=Component<InfoViewLabel>(title);
        p.m_nameLabel.m_iconElement=Component<UITexture>(Child(root,"Icon Texture",-124,140));
        p.m_helpButton=Component<Button>(Child(root,"Info Button",-147,165));p.m_activeButton=Component<Checkbox>(Child(root,"Active Box",112,166));
        p.m_visibleButton=Component<Checkbox>(Child(root,"Visible Box",128,166));Transform close=Child(root,"Close Button",148,166);
        p.m_background=Component<UISprite>(Child(root,"Background",0,0));p.m_background.transform.localScale=new Vector3(320,356,1);
        Transform row=Child(root,"Timetable Button",62,124);UIFont font=new UIFont();string result;string raw=new String('中',22)+"\n[00EE00]车[-]";
        string wide=new String('W',22)+"\n[00EE00]车[-]";
        CIM2HiDpiV1.FontLineTitleWrap(l,font,wide,true,out result);
        Assert(result==wide && title.localPosition.x+21*14+9.625f+4<=p.m_activeButton.transform.localPosition.x-8,"natural last glyph clears button");
        Assert(CIM2HiDpiV1.FontLineTitleWrap(l,font,raw,true,out result)&&result==raw,"complete");
        Assert(l.lineWidth==220 && box.size.x==350 && title.localPosition.x==-105 && close.localPosition.x==163,"wide");
        Assert(title.localPosition.x+l.lineWidth+4<=p.m_activeButton.transform.localPosition.x-8,"title ink reserves a gap before first button");
        int n=CIM2HiDpiV1.plans,writes=l.widthWrites;
        for(int frame=0;frame<120;frame++){
            CIM2HiDpiV1.FontLineTitleWrap(l,font,raw,true,out result);
            CIM2HiDpiV1.FontLineTitleWrap(l,font,raw,true,out result);
        }
        Assert(n==CIM2HiDpiV1.plans && writes==l.widthWrites && box.size.x==350,"cached wrap and measure");
        CIM2HiDpiV1.FontLineTitleWrap(l,font,raw.Replace("车","船"),true,out result);
        Assert(l.widthWrites==writes && CIM2HiDpiV1.plans>n,"same extent after status change");
        root.localPosition=new Vector3(125,15,0);
        CIM2HiDpiV1.FontLineTitleWrap(l,font,"short",true,out result);
        Assert(l.lineWidth==190&&root.localPosition.x==125&&title.localPosition.x==-90,"restore short retains drag");
        CIM2HiDpiV1.viewWidth=330;CIM2HiDpiV1.HiDpiViewportGeneration++;
        CIM2HiDpiV1.FontLineTitleWrap(l,font,raw,true,out result);
        Assert(l.lineWidth<=200 && result.Replace("\n","")==raw.Replace("\n","") && result.Split('\n').Length==3,"narrow");
        Assert(title.localPosition.y-row.localPosition.y>=66 && box.size.y==372,"clear third row");
        p.m_object=new object();Assert(!CIM2HiDpiV1.FontLineTitleWrap(l,font,raw,true,out result)&&box.size.x==320&&box.size.y==356,"object restored");
        p.m_object=new LineData();UILabel other=Component<UILabel>(Child(root,"Not Title",1,2));Assert(!CIM2HiDpiV1.FontLineTitleWrap(other,font,raw,true,out result),"only actual title");
        CIM2HiDpiV1.FontLineTitleWrap(l,font,raw,true,out result);
        CIM2HiDpiV1.FontLineTitleRestoreAll();Assert(l.lineWidth==194 && box.size.x==320 && box.size.y==356,"disable restores");
        writes=l.widthWrites;CIM2HiDpiV1.FontLineTitleRestoreAll();Assert(l.widthWrites==writes,"no duplicate restore");
        System.Console.WriteLine("line title transitions and 240 repeated cache calls passed");return 0;
    }
}
namespace UnityEngine{
public struct Vector2 { public float x,y; public Vector2(float x,float y){this.x=x;this.y=y;} }
public class Object{}
public class Component:Object {public Transform transform;public Component GetComponent(Type t){return transform.GetComponent(t);}}
public class Transform:Object {public string name;public Transform parent;public Vector3 localPosition,localScale;public Hashtable parts=new Hashtable();public ArrayList children=new ArrayList();
public int childCount{get{return children.Count;}}public Transform GetChild(int i){return (Transform)children[i];}
public Component GetComponent(Type t){return parts[t] as Component;}public Transform Find(string n){foreach(Transform t in children)if(t.name==n)return t;return null;}}
public struct Vector3{public float x,y,z;public Vector3(float a,float b,float c){x=a;y=b;z=c;}}
public class BoxCollider:Component{public Vector3 size;}}
class UILabel:Component{private int width;public int widthWrites;public int lineWidth{get{return width;}set{widthWrites++;width=value;}}}class UITexture:Component{}class Button:Component{}class Checkbox:Component{}class UISprite:Component{}
class InfoViewLabel:Component{public UITexture m_iconElement;}class LineData{}
class SelectionPanel:Component{public object m_object;public InfoViewLabel m_nameLabel;public Checkbox m_activeButton,m_visibleButton;public Button m_helpButton;public UISprite m_background;}
class UIFont{public int size=16,verticalSpacing=0;}
public static partial class CIM2HiDpiV1{
internal class FontTextContext{public int size=16,lineHeight=16;public float spacing=0;public FontLayoutMetric Lookup(char ch){plans++; FontLayoutMetric m=new FontLayoutMetric();m.valid=true;m.ink=true;m.width=9.625f;m.advance=ch=='W'?14:10;return m;}}

internal static FontTextContext FontTextContextFor(UILabel l,UIFont s){return new FontTextContext();}
internal static int plans,viewWidth=900,HiDpiViewportGeneration;internal static int Width(){return viewWidth;}internal static int Height(){return 768;}
internal static int FontLabelPixels(UILabel l){return 16;}
}
