using System;
using System.Reflection;
using UnityEngine;

public static partial class CIM2PovCameraV1
{
    // Never own or destroy either atlas. The original game stores glyphs in
    // NGUI BMFont coordinates. HiDPI owns a separate, repackable glyph atlas.
    private sealed class HudGlyph
    {
        internal int key;
        internal Texture2D texture;
        internal Rect uv;
        internal float advance, x, y, w, h;
        internal bool high, latin;
    }

    private static readonly HudGlyph[] hudGlyphs = new HudGlyph[4096];
    private static UIFont hudBitmap;
    private static Texture2D hudAtlas;
    private static string hudFace;
    private static MethodInfo hudActiveMethod, hudScaleMethod, hudInfoMethod, hudUploadMethod, hudLatinMethod;
    private static FieldInfo hudAtlasField, hudVersionField;
    private static bool hudProbed, hudHigh, hudUpload, hudLatinInk, hudOtherInk;
    private static int hudVersion;

    private static void HudNativeRelease()
    {
        Array.Clear(hudGlyphs, 0, hudGlyphs.Length);
        hudBitmap = null;
        hudAtlas = null;
        hudUpload = false;
    }

    private static void HudTypography()
    {
        bool chinese = HudIsChinese();
        float scale = 1;
        Texture2D atlas = null;
        int version = 0;
        try
        {
            if (!hudProbed)
            {
                hudProbed = true;
                Type type = typeof(CameraController).Assembly.GetType("CIM2HiDpiV1");
                if (type != null)
                {
                    const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                    hudActiveMethod = type.GetMethod("HiDpiActive", flags);
                    hudScaleMethod = type.GetMethod("HudScale", flags);
                    hudInfoMethod = type.GetMethod("GlyphInfo", flags);
                    hudUploadMethod = type.GetMethod("GlyphUpload", flags);
                    hudLatinMethod = type.GetMethod("GlyphUsesLatinFace", flags);
                    hudAtlasField = type.GetField("HiDpiGlyphTexture", flags);
                    hudVersionField = type.GetField("HiDpiFontVersion", flags);
                }
            }
            if (hudActiveMethod != null && (bool)hudActiveMethod.Invoke(null, null))
            {
                if (hudScaleMethod != null) scale = (float)hudScaleMethod.Invoke(null, null);
                if (hudInfoMethod != null && hudUploadMethod != null && hudAtlasField != null &&
                    hudLatinMethod != null && hudVersionField != null)
                {
                    atlas = hudAtlasField.GetValue(null) as Texture2D;
                    version = (int)hudVersionField.GetValue(null);
                }
            }
        }
        catch (Exception error) { Debug.LogWarning("Cimod POV typography: " + error.Message); }
        if (hudChinese != chinese || hudAtlas != atlas || hudVersion != version || hudScale != scale)
            HudNativeRelease();
        hudChinese = chinese;
        hudHigh = atlas != null;
        hudAtlas = atlas;
        hudVersion = version;
        hudScale = scale >= 1 && scale <= 3 ? scale : 1;
        if (!hudHigh && hudBitmap == null)
        {
            int best = -1;
            foreach (UIFont font in Resources.FindObjectsOfTypeAll(typeof(UIFont)))
            {
                if (font == null || font.bmFont == null || font.size < 1 || font.texture == null ||
                    font.bmFont.GetGlyph('0') == null || font.bmFont.GetGlyph('A') == null) continue;
                int score = 100 - Math.Abs(font.size - 16);
                if (font.bmFont.GetGlyph('路') != null) score += 200;
                if (font.material != null && font.material.shader != null &&
                    font.material.shader.name.StartsWith("Unlit/Transparent Colored")) score += 100;
                if (score > best) { best = score; hudBitmap = font; }
            }
        }
        hudFace = hudHigh ? "HiDPI" : hudBitmap != null ? "UIFont:" + hudBitmap.name : "GUISkin";
    }

    private static HudGlyph HudCharacter(char ch, int pixels)
    {
        int key = (pixels << 16) | ch;
        int slot = (ch + pixels * 137) & (hudGlyphs.Length - 1);
        HudGlyph glyph = hudGlyphs[slot];
        if (glyph != null && glyph.key == key) return glyph;
        glyph = new HudGlyph();
        glyph.key = key;
        if (hudHigh)
        {
            // GlyphInfo uses the installed provider's own Latin font resource,
            // CJK family, DirectWrite/GDI fallback and texture cache.
            object[] args = new object[] { ch, pixels, null };
            glyph.latin = (bool)hudLatinMethod.Invoke(null, new object[] { ch });
            if ((bool)hudInfoMethod.Invoke(null, args))
            {
                CharacterInfo info = (CharacterInfo)args[2];
                float ratio = glyph.latin ? pixels / (float)Math.Max(pixels, 24) : 1;
                glyph.high = true;
                glyph.texture = hudAtlas;
                glyph.uv = info.uv;
                glyph.advance = info.width * ratio;
                glyph.x = info.vert.x * ratio;
                glyph.y = pixels * 0.36f - info.vert.y * ratio;
                glyph.w = info.vert.width * ratio;
                glyph.h = -info.vert.height * ratio;
                hudUpload = true;
            }
            else if (ch != ' ' && ch != '?') return HudCharacter('?', pixels);
        }
        else if (hudBitmap != null)
        {
            BMFont font = hudBitmap.bmFont;
            BMGlyph source = font.GetGlyph(ch) ?? font.GetGlyph('?');
            if (source != null)
            {
                Rect uv = hudBitmap.uvRect;
                float sx = uv.width / font.texWidth, sy = uv.height / font.texHeight;
                float ratio = (float)pixels / font.charSize;
                glyph.texture = hudBitmap.texture;
                glyph.uv = new Rect(uv.x + sx * source.x, uv.y + uv.height - sy * (source.y + source.height),
                                    sx * source.width, sy * source.height);
                glyph.advance = (source.advance + hudBitmap.horizontalSpacing) * ratio;
                glyph.x = source.offsetX * ratio;
                glyph.y = source.offsetY * ratio - pixels * 0.5f;
                glyph.w = source.width * ratio;
                glyph.h = source.height * ratio;
            }
        }
        if (glyph.advance <= 0) glyph.advance = pixels * (ch == ' ' ? 0.27f : 0.56f);
        hudGlyphs[slot] = glyph;
        return glyph;
    }

    private static float HudMeasure(string text, float size)
    {
        if (String.IsNullOrEmpty(text)) return 0;
        int pixels = Mathf.Max(1, Mathf.RoundToInt(size));
        if (!hudHigh && hudBitmap == null)
        {
            hudText.fontSize = pixels;
            hudContent.text = text;
            return hudText.CalcSize(hudContent).x;
        }
        float width = 0;
        for (int i = 0; i < text.Length && i < 256; i++)
            width += HudCharacter(text[i], pixels).advance;
        return Mathf.Round(width + 1);
    }

    private static void HudInk(Rect rect, float size, string text, Color color)
    {
        int pixels = Mathf.Max(1, Mathf.RoundToInt(size));
        if (!hudHigh && hudBitmap == null)
        {
            hudText.fontSize = pixels;
            hudText.normal.textColor = color;
            hudContent.text = text;
            GUI.Label(rect, hudContent, hudText);
            return;
        }
        if (hudUpload) { hudUploadMethod.Invoke(null, null); hudUpload = false; }
        float x = rect.x;
        GUI.color = color;
        for (int i = 0; i < text.Length && i < 256; i++)
        {
            HudGlyph glyph = HudCharacter(text[i], pixels);
            if (glyph.texture != null && glyph.w > 0 && glyph.h > 0 && text[i] != ' ')
            {
                if (glyph.high)
                {
                    if (glyph.latin) hudLatinInk = true;
                    else hudOtherInk = true;
                }
                GUI.DrawTextureWithTexCoords(new Rect(Mathf.Round(x + glyph.x),
                    Mathf.Round(rect.y + rect.height * 0.5f + glyph.y), glyph.w, glyph.h),
                    glyph.texture, glyph.uv);
            }
            x += glyph.advance;
        }
        GUI.color = Color.white;
    }
}
