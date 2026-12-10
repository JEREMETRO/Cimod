using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Text;

namespace UnityEngine
{
    public static class Mathf
    {
        public static int Abs(int value) { return Math.Abs(value); }
        public static float Abs(float value) { return Math.Abs(value); }
    }
}

public static class Singleton<T>
{
    public static T Value;
    public static int Calls;
    public static T instance { get { Calls++; return Value; } }
}

public sealed class Locale
{
    public CultureInfo m_currentCultureInfo;
    public Dictionary<string, string> strings = new Dictionary<string, string>();
    public int lookups;

    public string GetLocale(string key)
    {
        ++lookups;
        string value;
        return strings.TryGetValue(key, out value) ? value : key;
    }

    // These reference providers are overwritten with the exact native IL.
    public static string FormatTimeHourMin(int input)
    {
        CultureInfo previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = Singleton<Locale>.instance.m_currentCultureInfo;
            return String.Format(Singleton<Locale>.instance.GetLocale("ID_TIME_HOURMIN"),
                                 input / 60, UnityEngine.Mathf.Abs(input % 60));
        }
        finally { Thread.CurrentThread.CurrentCulture = previous; }
    }

    public static string FormatPercentage(int input)
    {
        CultureInfo previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = Singleton<Locale>.instance.m_currentCultureInfo;
            return String.Format(Singleton<Locale>.instance.GetLocale("ID_PERCENTAGE"), input);
        }
        finally { Thread.CurrentThread.CurrentCulture = previous; }
    }
}

[Serializable]
internal sealed class DerivedCulture : CultureInfo
{
    public DerivedCulture(string name) : base(name) { }
}

internal static class PreExactTimeLocaleFixture
{
    internal static string LocaleFormatTwo(string format, object first, object second, CultureInfo provider)
    {
        return provider == null ? String.Format(format, first, second)
                                : String.Format(provider, format, new object[] { first, second });
    }
}

internal static class LocaleProviderOracle
{
    private static readonly CultureInfo ThreadCulture = new CultureInfo("en-US");
    private static Locale settings;

    private static void Exercise(string method, int input, bool verifyLookup)
    {
        int lookups = settings.lookups, instances = Singleton<Locale>.Calls;
        try
        {
            string output = method == "pct" ? Locale.FormatPercentage(input) : Locale.FormatTimeHourMin(input);
            Console.WriteLine("{0}|{1}|{2}", method, input,
                              Convert.ToBase64String(Encoding.Unicode.GetBytes(output)));
        }
        catch (Exception error)
        {
            var argument = error as ArgumentException;
            Console.WriteLine("{0}|{1}|{2}|{3}", method, input, error.GetType().FullName,
                              argument == null ? "" : argument.ParamName);
        }
        if (!Object.ReferenceEquals(Thread.CurrentThread.CurrentCulture, ThreadCulture))
            throw new InvalidOperationException("Ambient culture was not restored");
        if (verifyLookup && (settings.lookups != lookups + 1 || Singleton<Locale>.Calls != instances + 2))
            throw new InvalidOperationException("GetLocale or singleton lookup count changed");
    }

    public static void PrepareMeasurement()
    {
        Thread.CurrentThread.CurrentCulture = ThreadCulture;
        settings = new Locale();
        settings.m_currentCultureInfo = new CultureInfo("fr-FR");
        settings.strings["ID_TIME_HOURMIN"] = "{0:N0} h {1:00}";
        settings.strings["ID_PERCENTAGE"] = "{0:N2} %";
        Singleton<Locale>.Value = settings;
    }

    public static void Measure()
    {
        for (int i = 0; i < 10; ++i)
        {
            GC.KeepAlive(Locale.FormatTimeHourMin(489 + i));
            GC.KeepAlive(Locale.FormatPercentage(97 + i));
        }
    }

    public static void PrepareExactMeasurement()
    {
        PrepareMeasurement();
        settings.strings["ID_TIME_HOURMIN"] = "{0}:{1:00}";
    }

    public static void MeasureExact()
    {
        for (int i = 0; i < 20; ++i)
            GC.KeepAlive(Locale.FormatTimeHourMin(i % 2 == 0 ? -600 - i : 600 + i));
    }

    private sealed class StopArgument : IFormattable
    {
        public string ToString(string format, IFormatProvider provider)
        { return "custom|" + (format ?? "<null>"); }
    }

    private static string CallStopOne(string format, object first) { return String.Format(format, first); }
    private static string CallStopTwo(string format, object first, object second)
    { return String.Format(format, first, second); }

    private static void PrintStop(string format, object number, object name, bool two)
    {
        try
        {
            string value = two ? CallStopTwo(format, number, name) : CallStopOne(format, number);
            Console.WriteLine("stop-value|" + Convert.ToBase64String(Encoding.Unicode.GetBytes(value)));
        }
        catch (Exception error)
        {
            var argument = error as ArgumentException;
            Console.WriteLine("stop-error|" + error.GetType().FullName + "|" +
                              (argument == null ? "" : argument.ParamName));
        }
    }

    private static void ExerciseStopFormats()
    {
        string[] one = {
            "Stop {0}", "Waypoint {0}", "Haltestelle {0}", "Zwischenstation {0}", "Bod trasy {0}",
            "Przystanek {0}", "Punkt kierunkowy {0}", "车站 {0}", "路径点 {0}", "Passengers waiting: {0}",
            "Wartende Fahrgäste: {0}", "Čekající cestující: {0}", "Oczekujący pasażerowie: {0}", "乘客等待中: {0}",
            "Zastávka", "{0:N2}", "Hold {{{0}}}", "{1}", "{", null
        };
        string[] two = {
            "Stop {0} - {1}", "Waypoint {0} - {1}", "Haltestelle {0} – {1}", "Zwischenstation {0} – {1}",
            "Zastávka {0} – {1}", "Bod trasy {0} – {1}", "Przystanek {0} - {1}", "Punkt kierunkowy {0} - {1}",
            "车站 {0} - {1}", "路径点 {0} - {1}", "{1} ({0})", "{0:N0} - {1,6}", "{2}", "{", null
        };
        object[] numbers = { Int32.MinValue, -1, 0, Int32.MaxValue, 1L, null, new StopArgument() };
        object[] names = { "名 {0} {{n}}", "", null, 3, new StopArgument() };
        CultureInfo original = Thread.CurrentThread.CurrentCulture;
        var custom = (CultureInfo)new CultureInfo("pl-PL").Clone();
        var signed = (NumberFormatInfo)custom.NumberFormat.Clone();
        signed.NegativeSign = "尚－";
        custom.NumberFormat = signed;
        try
        {
            foreach (CultureInfo culture in new CultureInfo[] { original, custom, new DerivedCulture("cs-CZ") })
            {
                Thread.CurrentThread.CurrentCulture = culture;
                foreach (string format in one)
                    foreach (object number in numbers)
                        PrintStop(format, number, null, false);
                foreach (string format in two)
                    foreach (object number in numbers)
                        foreach (object name in names)
                            PrintStop(format, number, name, true);
                if (!Object.ReferenceEquals(culture, Thread.CurrentThread.CurrentCulture))
                    throw new InvalidOperationException("Stop format changed the ambient culture");
            }
            Thread.CurrentThread.CurrentCulture = custom;
            if (!custom.NumberFormat.IsReadOnly)
            {
                custom.NumberFormat.NegativeSign = "±";
                PrintStop("Stop {0}", -13, null, false);
            }
        }
        finally { Thread.CurrentThread.CurrentCulture = original; }
    }

    private static void ExerciseExactHours()
    {
        foreach (int hour in new int[] { Int32.MinValue / 60 + 1, -1000000, -12, -1, 0, 1, 12, 1000000, Int32.MaxValue / 60 - 1 })
            for (int minute = 0; minute < 60; ++minute)
                Exercise("time", hour * 60 + (hour < 0 ? -minute : minute), true);
        Exercise("time", Int32.MinValue, true);
        Exercise("time", Int32.MaxValue, true);
    }

    public static int Main(string[] args)
    {
        Thread.CurrentThread.CurrentCulture = ThreadCulture;
        settings = new Locale();
        Singleton<Locale>.Value = settings;
        foreach (string culture in new string[] { "zh-CN", "en-US", "fr-FR", "de-DE", "ar-SA", "fa-IR", "ja-JP" })
        {
            settings.m_currentCultureInfo = new CultureInfo(culture);
            Console.WriteLine(culture);
            settings.strings["ID_TIME_HOURMIN"] = "{0:N0} h {1:00}";
            settings.strings["ID_PERCENTAGE"] = "{{{0:N2}}} %";
            foreach (int value in new int[] { Int32.MinValue, -1001, -61, -60, -1, 0, 1, 59, 60, 61, 1001, Int32.MaxValue })
            {
                Exercise("time", value, true);
                Exercise("pct", value, true);
            }
            NumberFormatInfo numbers = (NumberFormatInfo)settings.m_currentCultureInfo.NumberFormat.Clone();
            settings.m_currentCultureInfo.NumberFormat = numbers;
            numbers.NumberDecimalSeparator = "!";
            numbers.NumberGroupSeparator = "~";
            numbers.NegativeSign = "minus";
            numbers.NumberGroupSizes = new int[] { 2, 3 };
            Exercise("time", -1234567, true);
            Exercise("pct", -7654321, true);
            settings.strings["ID_TIME_HOURMIN"] = "{0}:{1:00}";
            ExerciseExactHours();
            // The native thread-culture switch can mark its numeric format read-only.
            if (numbers.IsReadOnly)
            {
                numbers = (NumberFormatInfo)numbers.Clone();
                settings.m_currentCultureInfo.NumberFormat = numbers;
            }
            numbers.NegativeSign = "\u2212";
            numbers.NativeDigits = new string[] { "\u0660", "\u0661", "\u0662", "\u0663", "\u0664",
                                                  "\u0665", "\u0666", "\u0667", "\u0668", "\u0669" };
            ExerciseExactHours();
            settings.strings["ID_TIME_HOURMIN"] = "{";
            Exercise("time", 123, true);
            settings.strings["ID_TIME_HOURMIN"] = null;
            Exercise("time", 123, true);
            settings.strings["ID_TIME_HOURMIN"] = "{0}:{1:00}";
        }
        settings.strings["ID_PERCENTAGE"] = null;
        Exercise("pct", 123, true);
        settings.strings["ID_PERCENTAGE"] = "{";
        Exercise("pct", 123, true);
        settings.strings["ID_PERCENTAGE"] = "{1}";
        Exercise("pct", 123, true);
        settings.strings.Remove("ID_PERCENTAGE");
        Exercise("pct", 123, true);
        settings.m_currentCultureInfo = new DerivedCulture("fr-FR");
        Exercise("time", -1234567, true);
        settings.m_currentCultureInfo = null;
        Exercise("pct", 123, false);
        settings.m_currentCultureInfo = new CultureInfo("fr");
        Exercise("pct", 123, false);
        ExerciseStopFormats();
        return UIPanel.Main(new string[0]);
    }
}

namespace UnityEngine
{
    public sealed class Transform
    {
        internal Transform Parent;
        internal delegate void ParentHook();
        internal ParentHook BeforeParent;
        public Transform parent
        {
            get
            {
                if (BeforeParent != null) BeforeParent();
                return Parent;
            }
        }
    }
}

public sealed class UINode
{
    public int changeFlag;
    public UnityEngine.Transform trans = new UnityEngine.Transform();
}

public sealed class UIPanel
{
    private readonly Dictionary<UnityEngine.Transform, UINode> mChildren =
        new Dictionary<UnityEngine.Transform, UINode>();
    private static readonly List<UINode> mHierarchy = new List<UINode>();
    private static bool mutate;

    // Supplies reference operands to the IL cloner. The test runs the native body.
    private int GetChangeFlag(UINode node)
    {
        int flag = node.changeFlag;
        if (flag >= 0) return flag;
        UnityEngine.Transform parent = node.trans.parent;
        UINode ancestor;
        if (mChildren.TryGetValue(parent, out ancestor)) mHierarchy.Add(ancestor);
        List<UINode>.Enumerator list = mHierarchy.GetEnumerator();
        try
        {
            while (list.MoveNext())
            {
                UINode entry = list.Current;
                entry.changeFlag = flag;
            }
        }
        finally { ((IDisposable)list).Dispose(); }
        mHierarchy.Clear();
        return flag;
    }

    public static void AfterAssignment()
    {
        if (!mutate) return;
        mutate = false;
        mHierarchy.Add(new UINode());
    }

    private static bool Check(bool condition, string label)
    {
        Console.WriteLine((condition ? "PASS " : "FAIL ") + label);
        return condition;
    }

    public static int Main(string[] args)
    {
        bool ok = true;
        var panel = new UIPanel();
        var node = new UINode { changeFlag = 1 };
        node.trans.BeforeParent = delegate { throw new InvalidOperationException("must not read parent"); };
        ok &= Check(panel.GetChangeFlag(node) == 1, "known flag skips ancestry");
        node.trans.BeforeParent = null;

        node.changeFlag = -1;
        node.trans.Parent = new UnityEngine.Transform();
        ok &= Check(panel.GetChangeFlag(node) == 0 && mHierarchy.Count == 0, "missing parent and empty hierarchy");

        var ancestor = new UINode { changeFlag = -1 };
        var top = new UINode { changeFlag = 1 };
        node.trans.Parent = ancestor.trans;
        ancestor.trans.Parent = top.trans;
        panel.mChildren.Add(ancestor.trans, ancestor);
        panel.mChildren.Add(top.trans, top);
        ok &= Check(panel.GetChangeFlag(node) == 1 && ancestor.changeFlag == 1 && mHierarchy.Count == 0,
                    "walks unresolved ancestor, propagates its resolved parent, clears hierarchy");

        node.trans.BeforeParent = delegate { throw new ApplicationException("parent transition"); };
        try { panel.GetChangeFlag(node); ok = false; }
        catch (ApplicationException error)
        {
            ok &= Check(error.Message == "parent transition" && mHierarchy.Count == 0,
                        "parent getter exception before foreach is unchanged");
        }
        node.trans.BeforeParent = null;

        var sentinel = new UINode { changeFlag = 0 };
        mHierarchy.Add(sentinel);
        mHierarchy.Add(null);
        try { panel.GetChangeFlag(node); ok = false; }
        catch (NullReferenceException)
        {
            ok &= Check(sentinel.changeFlag == 1 && mHierarchy.Count == 2,
                        "foreach exception leaves collected hierarchy and partial writes");
        }
        mHierarchy.Clear();

        if (args.Length != 0)
        {
            sentinel.changeFlag = 0;
            mHierarchy.Add(sentinel);
            mutate = true;
            try { panel.GetChangeFlag(node); ok = false; }
            catch (InvalidOperationException)
            {
                ok &= Check(!mutate && sentinel.changeFlag == 1 && mHierarchy.Count == 2,
                            "enumerator still rejects list mutation during foreach");
            }
            mHierarchy.Clear();
        }

        ok &= Check(panel.GetChangeFlag(node) == 1 && mHierarchy.Count == 0,
                    "clean hierarchy permits subsequent normal operation");
        return ok ? 0 : 1;
    }
}
