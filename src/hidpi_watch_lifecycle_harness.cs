using System;
using System.Collections;
using UnityEngine;

internal static class HiDpiWatchLifecycleHarness
{
    private static void Require(bool condition, string message)
    {
        if (condition) return;
        Console.Error.WriteLine("FAIL: " + message);
        Environment.Exit(1);
    }

    private static void RegistrationAndCleanup()
    {
        UILabel bound = new UILabel();
        bound.cachedTransform.scale = 27;
        Require(CIM2HiDpiV1.FontBindLabel(bound), "Early binding should succeed");
        Require(CIM2HiDpiV1.HiDpiFontLabelCount == 1, "Measure-only binding must register a label");
        Require(CIM2HiDpiV1.HiDpiDrawWatches.ContainsKey(bound), "Binding observes the label");

        var use = CIM2HiDpiV1.FontTrackLabel(bound);
        Require(use.pixels == 27 && use.text == "initial text", "First Track initializes pixels and text");
        Require(bound.ReenteredTrack && CIM2HiDpiV1.HiDpiFontLabelCount == 1,
            "Track during processedText reuses the initial registration");

        UILabel neverAttached = new UILabel();
        Require(CIM2HiDpiV1.FontBindLabel(neverAttached), "Measure without attaching to a panel");
        CIM2HiDpiV1.FontDrawBegin(neverAttached, false);
        Require(CIM2HiDpiV1.HiDpiDrawLabels.ContainsKey(neverAttached), "The never-attached label has pending draw state");
        Require(CIM2HiDpiV1.HiDpiFontLabelCount == 2, "A measure-only label has a tracker entry");
        neverAttached.Destroyed = true;
        Require(neverAttached == null && !Object.ReferenceEquals(neverAttached, null),
            "Destroyed Unity labels retain CLR object identity");
        CIM2HiDpiV1.PruneDestroyedLabel(1);
        Require(!CIM2HiDpiV1.HiDpiFontLabelIndex.ContainsKey(neverAttached), "Pruning drops tracking");
        Require(!CIM2HiDpiV1.HiDpiDrawWatches.ContainsKey(neverAttached), "Pruning drops the observation");
        Require(!CIM2HiDpiV1.HiDpiDrawLabels.ContainsKey(neverAttached), "Pruning drops the pending draw");
        Require(CIM2HiDpiV1.HiDpiFontLabelCount == 1 && CIM2HiDpiV1.HiDpiDrawWatches.ContainsKey(bound),
            "Pruning retains the other live label");

        UILabel unbound = new UILabel();
        unbound.cachedTransform.scale = 27;
        var direct = CIM2HiDpiV1.FontTrackLabel(unbound);
        Require(direct.pixels == 27 && direct.text == "initial text", "Direct Track initializes pixels and text");
        Require(unbound.ReenteredTrack && CIM2HiDpiV1.HiDpiFontLabelCount == 2,
            "Direct Track also avoids duplicate registration");
    }

    private static void Observe(UILabel label, float x)
    {
        CIM2HiDpiV1.FontDrawObserve(label, CIM2HiDpiV1.camera, new Vector3(x, 0, 0));
    }

    private static bool Draw(UILabel label)
    {
        BetterList<Vector3> vertices = new BetterList<Vector3>();
        vertices.Add(new Vector3(18, 80, 0));
        vertices.Add(new Vector3(18, 70, 0));
        vertices.Add(new Vector3(10, 70, 0));
        vertices.Add(new Vector3(10, 80, 0));

        BetterList<Vector2> uvs = new BetterList<Vector2>();
        BetterList<Color> colors = new BetterList<Color>();
        for (int i = 0; i < 4; i++)
        {
            uvs.Add(new Vector2(.1f, .2f));
            colors.Add(new Color(1, 1, 1, 1));
        }

        CIM2HiDpiV1.FontDrawBegin(label, false);
        CIM2HiDpiV1.FontDrawRemember(label, 'K', 24, 0, vertices.buffer[3], new Rect(0, 50, 50, 50));
        CIM2HiDpiV1.FontDrawLabel(label, vertices, uvs, colors);
        return uvs.buffer[0].x != .1f;
    }

    private static void LiveLabelsShareExistingMask()
    {
        CIM2HiDpiV1.FontDrawReset();
        UILabel regular = new UILabel();
        Observe(regular, 0);
        Require(Draw(regular), "The first label produces a device mask");

        for (int i = 1; i < 1024; i++)
            Observe(new UILabel(), 0);
        Require(CIM2HiDpiV1.HiDpiDrawWatches.Count == 1024, "There are 1024 live observers before the final label");

        UILabel extra = new UILabel();
        Observe(extra, 0);
        Require(Draw(extra), "Label 1025 must reuse the existing device mask");
        Require(CIM2HiDpiV1.HiDpiDrawMaskCount == 1, "Both labels share one mask");
        Observe(extra, .25f);
        Require(extra.changed == 1, "Label 1025 invalidates after a quarter pixel of motion");
        Require(CIM2HiDpiV1.HiDpiDrawWatches.Count == 1025, "Every live label retains its watch");

        CIM2HiDpiV1.FontDrawBegin(extra, false);
        CIM2HiDpiV1.FontDrawClear();
        Require(CIM2HiDpiV1.HiDpiDrawWatches.Count == 0 && CIM2HiDpiV1.HiDpiDrawLabels.Count == 0,
            "Clear releases live watches and pending draws");
        Require(CIM2HiDpiV1.HiDpiDrawMaskCount == 1, "Clear preserves atlas capacity accounting");

        Observe(extra, 0);
        CIM2HiDpiV1.FontDrawBegin(extra, false);
        CIM2HiDpiV1.FontDrawReset();
        Require(CIM2HiDpiV1.HiDpiDrawWatches.Count == 0 && CIM2HiDpiV1.HiDpiDrawLabels.Count == 0,
            "Reset releases live watches and pending draws");
        Require(CIM2HiDpiV1.HiDpiDrawMaskCount == 0, "Reset discards the old atlas accounting");
    }

    private static void Main(string[] args)
    {
        CIM2HiDpiV1.fail = CIM2HiDpiV1.largeMasks = false;
        if (args.Length == 0 || args[0] == "registration") RegistrationAndCleanup();
        if (args.Length == 0 || args[0] == "capacity") LiveLabelsShareExistingMask();
        Console.WriteLine("PASS HiDPI watch registration, label lifetime, shared masks and fractional motion");
    }
}

public class Material {}
public class UIFont { internal Material material = new Material(); internal int size = 16; }

public class UILabel : UIWidget
{
    public enum Effect { None, Shadow, Outline }
    public Effect effectStyle;
    public int changed;
    public Transform cachedTransform = new Transform();
    public GameObject gameObject = new GameObject();

    internal UIFont font = new UIFont();
    internal Material material = new Material();
    internal bool Destroyed;
    internal bool ReenteredTrack;
    private bool readingText;

    public void MarkAsChanged() { changed++; }

    internal string processedText
    {
        get
        {
            if (!readingText)
            {
                readingText = true;
                ReenteredTrack = true;
                CIM2HiDpiV1.FontTrackLabel(this);
                readingText = false;
            }
            return "initial text";
        }
    }

    public override bool Equals(object other) { return Object.ReferenceEquals(this, other); }
    public override int GetHashCode() { return base.GetHashCode(); }

    public static bool operator ==(UILabel left, UILabel right)
    {
        if (Object.ReferenceEquals(left, right)) return true;
        if (Object.ReferenceEquals(left, null)) return right.Destroyed;
        if (Object.ReferenceEquals(right, null)) return left.Destroyed;
        return false;
    }

    public static bool operator !=(UILabel left, UILabel right) { return !(left == right); }
}

public static partial class CIM2HiDpiV1
{
    internal sealed class FontLabelUse
    {
        internal UILabel label;
        internal int pixels;
        internal string text;
        internal bool hud;
    }

    internal static int HiDpiFontLabelCount;
    internal static FontLabelUse[] HiDpiFontLabels = new FontLabelUse[2];
    internal static Hashtable HiDpiFontLabelIndex = new Hashtable();
    internal static Hashtable HiDpiNativeLabelBounds = new Hashtable();
    internal static Material HiDpiFontMaterial = new Material();
    internal static bool HiDpiLayoutRefreshPending;

    internal static bool HudSupported(Material material) { return false; }
    internal static bool HudReady(UIFont font) { return false; }
    internal static bool FontReady(UIFont font) { return true; }
    internal static bool FontOwnMaterial(Material material) { return material == HiDpiFontMaterial; }
    internal static void FontWarmSource(UIFont font, int pixels) {}
    internal static int FontKind(UIFont font) { return 1; }
    internal static int HudLabelPixels(UILabel label) { throw new InvalidOperationException("Expected a menu label"); }
    internal static float Scale() { return 1; }
    internal static void FontLineTitleForget(UILabel label) {}

    // RUNTIME METHODS
}
