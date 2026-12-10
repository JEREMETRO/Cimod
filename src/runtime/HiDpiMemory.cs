using System;
using System.Collections;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    internal static uint HiDpiFontMemoryLastTick;
    internal static bool HiDpiFontMemoryScanned;

    internal static void FontMemoryTick()
    {
        if(HiDpiNaturalFonts.Count==0 && HiDpiFontInk.Count==0 && HiDpiFontScales.Count==0)return;
        uint now=unchecked((uint)Environment.TickCount);
        if(HiDpiFontMemoryScanned && unchecked(now-HiDpiFontMemoryLastTick)<30000u)return;
        HiDpiFontMemoryScanned=true;HiDpiFontMemoryLastTick=now;
        try
        {
            // Include inactive objects and loaded prefabs. A hidden menu can
            // still need its original calibrated ink when it opens again.
            UnityEngine.Object[] fonts=Resources.FindObjectsOfTypeAll(typeof(UIFont));
            Hashtable live=new Hashtable();
            foreach(UnityEngine.Object value in fonts)
            {
                UIFont font=value as UIFont;if(font==null)continue;
                // The native getter follows replacement fonts; keep the BMFont
                // actually used by layout rather than a wrapper's private data.
                BMFont bitmap=font.bmFont;if(bitmap!=null)live[bitmap]=true;
            }
            // Finish enumeration before removing anything. If Unity cannot
            // provide a complete loaded set, retain metadata until next time.
            FontMemoryPrune(HiDpiNaturalFonts,live);
            FontMemoryPrune(HiDpiFontInk,live);
            FontMemoryPrune(HiDpiFontScales,live);
        }
        catch{/* Maintenance must not disable rendering after a failed scan. */}
    }

    private static void FontMemoryPrune(Hashtable table,Hashtable live)
    {
        ArrayList stale=new ArrayList();
        foreach(object key in table.Keys)if(!live.ContainsKey(key))stale.Add(key);
        foreach(object key in stale)table.Remove(key);
    }

    internal static void FontMemoryClear()
    {
        FontLineTitleRestoreAll();
        HiDpiNaturalFonts.Clear();HiDpiFontInk.Clear();HiDpiFontScales.Clear();
        HiDpiFontMemoryScanned=false;HiDpiFontMemoryLastTick=0;
    }
}
