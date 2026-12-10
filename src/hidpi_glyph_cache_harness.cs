using System;
using System.Collections;
using System.Reflection;

public static class HidpiGlyphCacheHarness
{
    private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags StaticMethods = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static int Main(string[] args)
    {
        try
        {
            Assembly image = Assembly.LoadFrom(args[0]);
            Type runtime = image.GetType("CIM2HiDpiV1", true);
            CheckMetricCache(image, runtime);
            CheckHudCache(runtime);
            Console.WriteLine("PASS merged metric and HUD cache lifecycle on Unity Mono");
            return 0;
        }
        catch (Exception error)
        {
            for (Exception cause = error; cause != null; cause = cause.InnerException)
                Console.Error.WriteLine(cause.GetType().FullName + " " + cause.Message);
            return 1;
        }
    }

    private static void CheckMetricCache(Assembly image, Type runtime)
    {
        object metricCache = CreateNested(runtime, "FontNaturalCache");
        Type fontType = image.GetType("BMFont", true);
        MethodInfo getGlyph = fontType.GetMethod("GetGlyph", new Type[] { typeof(int), typeof(bool) });
        object bitmap = Activator.CreateInstance(fontType, true);
        object icon = getGlyph.Invoke(bitmap, new object[] { (int)'A', true });
        Set(icon, "width", 9);
        Set(icon, "height", 12);
        Set(icon, "advance", 13);
        Set(icon, "offsetX", -2);
        getGlyph.Invoke(bitmap, new object[] { (int)'O', true });
        Set(metricCache, "bitmap", bitmap);
        Set(metricCache, "hud", true);
        IDictionary metrics = (IDictionary)Get(metricCache, "glyphs");
        MethodInfo measure = runtime.GetMethod("FontNaturalMetric", StaticMethods);

        object absent = measure.Invoke(null, new object[] { metricCache, '\uffff' });
        Require(!(bool)Get(absent, "valid") && metrics.Count == 0, "Missing native glyph stays uncached");
        object empty = measure.Invoke(null, new object[] { metricCache, 'O' });
        Require((bool)Get(empty, "valid") && (bool)Get(empty, "bounded") && !(bool)Get(empty, "ink") &&
                metrics.Count == 1, "Zero-size native glyph is cached without ink");
        EqualMetric(empty, measure.Invoke(null, new object[] { metricCache, 'O' }));

        object first = measure.Invoke(null, new object[] { metricCache, 'A' });
        Require((bool)Get(first, "ink") && (bool)Get(first, "native") && (float)Get(first, "advance") == 13 &&
                (float)Get(first, "left") == -2 && metrics.Count == 2, "Native HUD symbol metric");
        Set(icon, "advance", 99);
        EqualMetric(first, measure.Invoke(null, new object[] { metricCache, 'A' }));
        Set(metricCache, "bitmap", null);
        try
        {
            measure.Invoke(null, new object[] { metricCache, 'Z' });
            throw new Exception("Metric miss exception swallowed");
        }
        catch (TargetInvocationException error)
        {
            Require(error.InnerException is NullReferenceException && metrics.Count == 2,
                    "Metric miss exception leaves the cache unchanged");
        }
    }

    private static void CheckHudCache(Type runtime)
    {
        object atlas = CreateNested(runtime, "HudAtlasUse");
        object entry = CreateNested(runtime, "HudGlyphUse");
        IDictionary glyphs = (IDictionary)Get(atlas, "glyphs");
        MethodInfo lookup = runtime.GetMethod("HudEntry", StaticMethods);
        int pixels = (int)runtime.GetMethod("GlyphAtlasRasterSize", StaticMethods).Invoke(null, new object[] { 'X', 16 });
        int key = (pixels << 16) | 'X';
        glyphs[key] = entry;
        Require(ReferenceEquals(lookup.Invoke(null, new object[] { atlas, 'X', 16 }), entry),
                "HUD packed key preserves the exact entry instance");

        Set(atlas, "pendingFailure", true);
        Require(ReferenceEquals(lookup.Invoke(null, new object[] { atlas, 'X', 16 }), entry),
                "HUD hit precedes pending failure");
        Require(lookup.Invoke(null, new object[] { atlas, 'Y', 16 }) == null && glyphs.Count == 1,
                "HUD miss does not populate while failure is pending");
        Require(lookup.Invoke(null, new object[] { atlas, 'X', pixels + 1 }) == null && glyphs.Count == 1,
                "HUD packed key distinguishes glyph sizes");
        glyphs[key] = null;
        Require(lookup.Invoke(null, new object[] { atlas, 'X', 16 }) == null && glyphs.Count == 1,
                "Null entry behaves like a miss while failure is pending");
    }

    private static void EqualMetric(object expected, object actual)
    {
        foreach (FieldInfo field in expected.GetType().GetFields(InstanceFields))
            Require(field.GetValue(expected).Equals(field.GetValue(actual)), "Cached metric preserves " + field.Name);
    }

    private static object CreateNested(Type owner, string name)
    {
        return Activator.CreateInstance(owner.GetNestedType(name, BindingFlags.NonPublic), true);
    }

    private static object Get(object target, string name)
    {
        return target.GetType().GetField(name, InstanceFields).GetValue(target);
    }

    private static void Set(object target, string name, object value)
    {
        target.GetType().GetField(name, InstanceFields).SetValue(target, value);
    }

    private static void Require(bool success, string description)
    {
        if (!success) throw new Exception(description);
    }
}
