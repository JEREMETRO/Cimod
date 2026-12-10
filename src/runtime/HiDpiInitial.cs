using System;
using UnityEngine;

public static partial class CIM2HiDpiV1
{
    // Called only from native CreatePanel immediately before its first AddWidget.
    // No readiness, text processing, layout, or material setter recursion here.
    public static Material FontInitialMaterial(UIWidget widget,Material material)
    {
        if(!HiDpiActive() || HiDpiFontDisabled || HiDpiFontMaterial==null || HiDpiGlyphTexture==null)return null;
        UILabel label=widget as UILabel;
        if(label==null)return null;
        UIFont source=label.font;
        if(source==null || source.material!=material || source.bmFont==null || source.size<=0)return null;
        // Source classification caches may precede a same-frame shader change.
        Shader shader=material==null ? null : material.shader;
        string name=shader==null ? null : shader.name;
        if(name==null || !name.StartsWith("Unlit/Transparent Colored",StringComparison.Ordinal))return null;
        try
        {
            FontLabelUse use=HiDpiFontLabelIndex[label] as FontLabelUse;
            if(use==null || !System.Object.ReferenceEquals(use.label,label))
                FontRegisterLabel(label,0,null);
            return HiDpiFontMaterial;
        }
        catch(Exception error)
        {
            FontFail(error);
            return null;
        }
    }
}
