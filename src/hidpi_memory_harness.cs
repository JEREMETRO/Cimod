using System;
using System.Collections;
using UnityEngine;

// Only the Unity resource boundary and wall clock are simulated. Cache types
// and declarations are read from the runtime sources by test_hidpi_memory.py.
namespace UnityEngine
{
    public class Object
    {
        public bool destroyed;
        public static bool operator ==(Object a,Object b)
        {return (System.Object.ReferenceEquals(a,null)||a.destroyed)==(System.Object.ReferenceEquals(b,null)||b.destroyed) &&
            ((System.Object.ReferenceEquals(a,null)||a.destroyed)||System.Object.ReferenceEquals(a,b));}
        public static bool operator !=(Object a,Object b){return !(a==b);}
        public override bool Equals(object other){return System.Object.ReferenceEquals(this,other);}
        public override int GetHashCode(){return base.GetHashCode();}
    }
    public struct Rect {public float x,y,width,height;}
    public static class Resources
    {
        public static Object[] objects=new Object[0];public static int scans;public static bool fail;
        public static Object[] FindObjectsOfTypeAll(Type type)
        {
            scans++;if(fail)throw new InvalidOperationException("Controlled resource scan failure");
            ArrayList found=new ArrayList();
            foreach(Object value in objects)if(!System.Object.ReferenceEquals(value,null)&&type.IsInstanceOfType(value))found.Add(value);
            return (Object[])found.ToArray(typeof(Object));
        }
    }
}
public class BMFont {}
public class UIFont:UnityEngine.Object
{
    public bool active=true,prefab,failBitmap;public BMFont original=new BMFont();public UIFont replacement;
    public BMFont bmFont {get{if(failBitmap)throw new InvalidOperationException("Controlled bitmap getter failure");return replacement==null?original:replacement.bmFont;}}
}
public static class MemoryClock {public static int TickCount;}

internal static class HiDpiMemoryHarness
{
    private static int checks;
    private static void Check(string name,bool value)
    {checks++;if(!value)throw new Exception("FAIL "+name);}
    private static void At(uint value)
    {MemoryClock.TickCount=unchecked((int)value);CIM2HiDpiV1.FontMemoryTick();}
    private static void Reset()
    {
        CIM2HiDpiV1.FontMemoryClear();Resources.objects=new UnityEngine.Object[0];Resources.scans=0;Resources.fail=false;
        MemoryClock.TickCount=0;
    }
    private static object[] Populate(BMFont bitmap)
    {
        CIM2HiDpiV1.FontInkUse ink=new CIM2HiDpiV1.FontInkUse();ink.bitmap=bitmap;ink.bounds=new Rect[17];ink.hud=false;
        CIM2HiDpiV1.FontNaturalCache natural=new CIM2HiDpiV1.FontNaturalCache();natural.bitmap=bitmap;natural.ink=ink;natural.pixels=24;natural.hud=false;natural.westernBaseline=13;
        var metric=new CIM2HiDpiV1.FontLayoutMetric
        {
            valid=true, ink=true, native=true, bounded=true,
            advance=13f, left=-2f, width=9f, budget=14f, glyphScale=.75f
        };
        natural.glyphs['A']=metric;natural.warmedText="Stable";natural.digitCell=7.5f;
        Hashtable sizes=new Hashtable();sizes[48]=natural;
        CIM2HiDpiV1.FontScaleUse scale=new CIM2HiDpiV1.FontScaleUse();scale.ink=ink;scale.values[24]=.75f;
        CIM2HiDpiV1.HiDpiNaturalFonts[bitmap]=sizes;CIM2HiDpiV1.HiDpiFontInk[bitmap]=ink;CIM2HiDpiV1.HiDpiFontScales[bitmap]=scale;
        return new object[]{sizes,ink,scale,natural,metric};
    }
    private static void Preserved(BMFont bitmap,object[] old)
    {
        Check("live natural metadata object preserved",System.Object.ReferenceEquals(CIM2HiDpiV1.HiDpiNaturalFonts[bitmap],old[0]));
        Check("live ink rectangles preserved",System.Object.ReferenceEquals(CIM2HiDpiV1.HiDpiFontInk[bitmap],old[1]));
        Check("live calibration object preserved",System.Object.ReferenceEquals(CIM2HiDpiV1.HiDpiFontScales[bitmap],old[2]));
        CIM2HiDpiV1.FontNaturalCache natural=(CIM2HiDpiV1.FontNaturalCache)((Hashtable)old[0])[48];
        CIM2HiDpiV1.FontLayoutMetric metric;
        Check("natural glyph and layout data unchanged",System.Object.ReferenceEquals(natural,old[3])&&
            natural.glyphs.TryGetValue('A',out metric)&&metric.Equals(old[4])&&natural.digitCell==7.5f&&natural.warmedText=="Stable");
        Check("calibration values unchanged",(float)((CIM2HiDpiV1.FontScaleUse)old[2]).values[24]==.75f);
    }
    private static void SceneCycles()
    {
        Reset();
        for(int scene=0;scene<80;scene++)
        {
            UIFont current=new UIFont();Populate(current.bmFont);
            Resources.objects=new UnityEngine.Object[]{current};At((uint)(scene*30000));
        }
        Check("scene transitions release obsolete strong BMFont keys in all three tables",
            CIM2HiDpiV1.HiDpiNaturalFonts.Count==1&&CIM2HiDpiV1.HiDpiFontInk.Count==1&&CIM2HiDpiV1.HiDpiFontScales.Count==1);
        Resources.objects=new UnityEngine.Object[0];At(2400000);
        Check("last scene metadata released after its UIFont leaves loaded resources",
            CIM2HiDpiV1.HiDpiNaturalFonts.Count==0&&CIM2HiDpiV1.HiDpiFontInk.Count==0&&CIM2HiDpiV1.HiDpiFontScales.Count==0);
    }
    private static void LoadedOwners()
    {
        Reset();UIFont active=new UIFont(),inactive=new UIFont(),prefab=new UIFont(),replacementOwner=new UIFont(),replacement=new UIFont();
        inactive.active=false;prefab.prefab=true;replacementOwner.replacement=replacement;
        UIFont nullFont=new UIFont();nullFont.original=null;
        UIFont dead=new UIFont();dead.destroyed=true;
        BMFont orphan=new BMFont();Populate(orphan);Populate(dead.original);Populate(replacementOwner.original);
        object[] a=Populate(active.bmFont),b=Populate(inactive.bmFont),c=Populate(prefab.bmFont),d=Populate(replacement.bmFont);
        Resources.objects=new UnityEngine.Object[]{active,inactive,prefab,replacementOwner,nullFont,dead,null};At(0);
        Check("inactive prefab and replacement-resolved loaded fonts retained",CIM2HiDpiV1.HiDpiNaturalFonts.Count==4);
        Check("orphan destroyed and superseded original bitmap metadata removed",!CIM2HiDpiV1.HiDpiFontInk.ContainsKey(orphan)&&
            !CIM2HiDpiV1.HiDpiFontInk.ContainsKey(dead.original)&&!CIM2HiDpiV1.HiDpiFontInk.ContainsKey(replacementOwner.original));
        Preserved(active.bmFont,a);Preserved(inactive.bmFont,b);Preserved(prefab.bmFont,c);Preserved(replacement.bmFont,d);
        At(30000);Preserved(active.bmFont,a);Preserved(replacement.bmFont,d);
    }
    private static void Scheduling()
    {
        Reset();At(0);At(30000);Check("empty metadata avoids loaded-object enumeration",Resources.scans==0);
        UIFont owner=new UIFont();object[] data=Populate(owner.bmFont);Resources.objects=new UnityEngine.Object[]{owner};At(30000);
        Check("first nonempty metadata scan is immediate",Resources.scans==1);
        BMFont orphan=new BMFont();Populate(orphan);
        for(uint time=30001;time<60000;time+=137)At(time);
        Check("stable frame ticks do not rescan before thirty seconds",Resources.scans==1&&CIM2HiDpiV1.HiDpiFontInk.ContainsKey(orphan));
        At(60000);Check("thirty-second boundary prunes stale data",Resources.scans==2&&!CIM2HiDpiV1.HiDpiFontInk.ContainsKey(orphan));
        Preserved(owner.bmFont,data);
        CIM2HiDpiV1.FontMemoryClear();
        Check("provider release clears all metadata tables",CIM2HiDpiV1.HiDpiNaturalFonts.Count==0&&CIM2HiDpiV1.HiDpiFontInk.Count==0&&CIM2HiDpiV1.HiDpiFontScales.Count==0);
        Populate(orphan);Resources.objects=new UnityEngine.Object[0];At(60001);
        Check("release resets schedule for next provider",Resources.scans==3&&!CIM2HiDpiV1.HiDpiFontInk.ContainsKey(orphan));
    }
    private static void ManyLiveFonts()
    {
        Reset();UnityEngine.Object[] owners=new UnityEngine.Object[1300];
        for(int i=0;i<owners.Length;i++){UIFont owner=new UIFont();owners[i]=owner;Populate(owner.bmFont);}
        Resources.objects=owners;At(0);At(30000);
        Check("loaded metadata is retained even above a simple cache cap",
            CIM2HiDpiV1.HiDpiNaturalFonts.Count==1300&&CIM2HiDpiV1.HiDpiFontInk.Count==1300&&CIM2HiDpiV1.HiDpiFontScales.Count==1300);
        Resources.objects=new UnityEngine.Object[]{owners[0]};At(60000);
        Check("large previous scene prunes to its remaining live owner",
            CIM2HiDpiV1.HiDpiNaturalFonts.Count==1&&CIM2HiDpiV1.HiDpiFontInk.Count==1&&CIM2HiDpiV1.HiDpiFontScales.Count==1);
    }
    private static void WrapAndFailure()
    {
        Reset();UIFont owner=new UIFont();Populate(owner.bmFont);Resources.objects=new UnityEngine.Object[]{owner};
        At(0xfffffff0);BMFont orphan=new BMFont();Populate(orphan);At(29983);
        Check("unsigned tick wrap does not cause an early sweep",Resources.scans==1&&CIM2HiDpiV1.HiDpiFontInk.ContainsKey(orphan));
        At(29984);Check("unsigned tick wrap reaches thirty seconds exactly",Resources.scans==2&&!CIM2HiDpiV1.HiDpiFontInk.ContainsKey(orphan));
        Reset();Populate(orphan);Resources.fail=true;At(0);
        Check("failed enumeration leaves metadata intact",CIM2HiDpiV1.HiDpiNaturalFonts.ContainsKey(orphan));
        At(29999);Check("failed enumeration is not retried every frame",Resources.scans==1);
        Resources.fail=false;At(30000);Check("failed enumeration retries at next interval",Resources.scans==2&&CIM2HiDpiV1.HiDpiNaturalFonts.Count==0);
        Reset();Populate(orphan);UIFont bad=new UIFont();bad.failBitmap=true;Resources.objects=new UnityEngine.Object[]{bad};At(0);
        Check("a failed bitmap getter cannot turn a partial live set into destructive pruning",CIM2HiDpiV1.HiDpiFontInk.ContainsKey(orphan));
        bad.failBitmap=false;At(30000);Check("bitmap getter failure recovers next interval",CIM2HiDpiV1.HiDpiFontInk.Count==0);
        Reset();Populate(owner.bmFont);Resources.objects=new UnityEngine.Object[]{owner};At(0x7ffffff0);Populate(orphan);At(0x8000751f);
        Check("signed TickCount rollover is not an early sweep",Resources.scans==1&&CIM2HiDpiV1.HiDpiFontInk.ContainsKey(orphan));
        At(0x80007520);Check("signed TickCount rollover reaches interval",Resources.scans==2&&!CIM2HiDpiV1.HiDpiFontInk.ContainsKey(orphan));
        // Each table must independently trigger maintenance, including ink-only
        // and calibration-only metadata created before natural text is queried.
        Reset();CIM2HiDpiV1.HiDpiFontInk[orphan]=new object();At(0);
        Check("ink-only metadata swept",CIM2HiDpiV1.HiDpiFontInk.Count==0&&Resources.scans==1);
        Reset();CIM2HiDpiV1.HiDpiFontScales[orphan]=new object();At(0);
        Check("scale-only metadata swept",CIM2HiDpiV1.HiDpiFontScales.Count==0&&Resources.scans==1);
        Reset();CIM2HiDpiV1.HiDpiNaturalFonts[orphan]=new Hashtable();At(0);
        Check("natural-only metadata swept",CIM2HiDpiV1.HiDpiNaturalFonts.Count==0&&Resources.scans==1);
    }
    public static int Main()
    {
        try{SceneCycles();LoadedOwners();Scheduling();ManyLiveFonts();WrapAndFailure();Console.WriteLine("PASS metadata cleanup checks="+checks);return 0;}
        catch(Exception error){Console.WriteLine(error);return 1;}
    }
}

public static partial class CIM2HiDpiV1 {internal static void FontLineTitleRestoreAll(){}}
