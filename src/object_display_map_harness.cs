using System;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;

static class ObjectDisplayMapHarness
{
    delegate void Mutation();
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static readonly FieldInfo Changed = typeof(UIWidget).GetField("mChanged", Flags);
    static readonly FieldInfo Width = typeof(MapLinesWidget).GetField("mLineWidth", Flags);
    static readonly FieldInfo UV = typeof(MapLinesWidget).GetField("mOuterUV", Flags);
    static readonly FieldInfo Panel = typeof(UIWidget).GetField("mPanel", Flags);
    static readonly FieldInfo PanelMatrix = typeof(UIPanel).GetField("mWorldToLocal", Flags);
    static readonly FieldInfo WidgetTransform = typeof(UIWidget).GetField("mTrans", Flags);
    static readonly FieldInfo LocalMatrix = typeof(Transform).GetField("CIM2_TestLocalToWorld", Flags);
    static readonly MethodInfo Fill = typeof(MapLinesWidget).GetMethod("OnFill", Flags);
    static readonly MethodInfo Update = typeof(MapLinesWidget).GetMethod("OnUpdate", Flags);
    static int checks;
    static T Empty<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
    static void Check(bool ok, string label) { if (!ok) throw new Exception(label); checks++; }
    static LineData Line(float x)
    {
        LineData line = Empty<LineData>();
        line.m_visible = true;
        line.m_type = Empty<VehicleTypeObject>();
        line.m_type.m_defaultColor = new Color(1, .2f, .3f, 1);
        line.m_mapPoints = new BetterList<Vector3>();
        line.m_mapPoints.Add(new Vector3(x, 0, 0));
        line.m_mapPoints.Add(new Vector3(x + 10, 0, 1));
        return line;
    }
    static float[] Stream(MapLinesWidget widget)
    {
        var v = new BetterList<Vector3>();
        var u = new BetterList<Vector2>();
        var c = new BetterList<Color>();
        Fill.Invoke(widget, new object[] { v, u, c });
        var result = new float[v.size * 9];
        for (int i = 0; i < v.size; i++)
        {
            int k = 9*i;
            result[k] = v.buffer[i].x; result[k+1] = v.buffer[i].y; result[k+2] = v.buffer[i].z;
            result[k+3] = u.buffer[i].x; result[k+4] = u.buffer[i].y;
            result[k+5] = c.buffer[i].r; result[k+6] = c.buffer[i].g;
            result[k+7] = c.buffer[i].b; result[k+8] = c.buffer[i].a;
        }
        return result;
    }
    static bool Same(float[] a, float[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (BitConverter.ToInt32(BitConverter.GetBytes(a[i]), 0) != BitConverter.ToInt32(BitConverter.GetBytes(b[i]), 0))
                return false;
        return true;
    }
    static bool Dirty(MapLinesWidget widget)
    {
        Update.Invoke(widget, null);
        bool dirty = (bool)Changed.GetValue(widget);
        Changed.SetValue(widget, false);
        return dirty;
    }
    static void Change(MapLinesWidget widget, LineData[] lines, Mutation action, string label)
    {
        float[] before = Stream(widget);
        Changed.SetValue(widget, false);
        widget.lines = lines;
        action();
        Check(Dirty(widget), label + " dirty");
        float[] after = Stream(widget);
        Check(!Same(before, after), label + " changes real OnFill stream");
        widget.lines = lines;
        Check(!Dirty(widget), label + " stable after fill");
    }
    static void SetPointY(LineData line, int bits)
    {
        Vector3 point = line.m_mapPoints.buffer[0];
        point.y = BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        line.m_mapPoints.buffer[0] = point;
    }
    static void ProjectionChange(MapLinesWidget widget, LineData[] lines, Mutation action, string label)
    {
        float[] before = Stream(widget);
        widget.lines = lines;
        action();
        Check(Dirty(widget), label + " requests new projected geometry");
        Check(Same(before, Stream(widget)), label + " leaves the local OnFill stream unchanged");
        widget.lines = lines;
        Check(!Dirty(widget), label + " stays clean after projecting");
    }

    public static int Main()
    {
        try
        {
            var widget = Empty<MapLinesWidget>();
            var panel = Empty<UIPanel>();
            var transform = Empty<Transform>();
            var identity = new Matrix4x4();
            identity.m00 = identity.m11 = identity.m22 = identity.m33 = 1f;
            Panel.SetValue(widget, panel);
            PanelMatrix.SetValue(panel, identity);
            WidgetTransform.SetValue(widget, transform);
            LocalMatrix.SetValue(transform, identity);
            Width.SetValue(widget, 1f);
            UV.SetValue(widget, new Rect(.125f,.25f,.5f,.625f));
            LineData[] lines = {Line(0), Line(30)};
            widget.lines = lines;
            Check(Dirty(widget), "initial fill is required");
            float[] exact = Stream(widget);
            widget.lines = lines;
            Check(!Dirty(widget), "unchanged setter should skip redundant fill");
            Check(Same(exact, Stream(widget)), "unchanged native vertices, colors and UVs");
            Change(widget, lines, delegate { lines[0].m_mapPoints.buffer[0] = new Vector3(2,0,4); }, "in-place point");
            Change(widget, lines, delegate { lines[0].m_visible = false; }, "visibility");
            Change(widget, lines, delegate { lines[1].m_type.m_defaultColor = new Color(.1f,1,.5f,.25f); }, "color");
            Change(widget, lines, delegate { Width.SetValue(widget, .5f); }, "width");
            Change(widget, lines, delegate { UV.SetValue(widget, new Rect(.25f,.25f,.5f,.625f)); }, "UV");
            lines[0].m_visible = true;
            Stream(widget);
            Change(widget, lines, delegate { LineData first=lines[0]; lines[0]=lines[1]; lines[1]=first; }, "in-place order");
            Change(widget, lines, delegate { lines[0].m_mapPoints.Clear(); }, "clear points");
            widget.lines = null;
            Check(Dirty(widget) && Stream(widget).Length == 0, "null array");
            widget.lines = null;
            Check(!Dirty(widget), "stable null");
            widget.lines = lines;
            Check(Dirty(widget), "restore array");
            Stream(widget);
            Changed.SetValue(widget, true);
            widget.lines = lines;
            Check(Dirty(widget), "independent native dirty flag survives");
            widget.lines = lines;
            lines[0] = null;
            Check(Dirty(widget), "invalid line fails open");
            try { Stream(widget); throw new Exception("native OnFill exception should survive"); }
            catch (TargetInvocationException error) { Check(error.InnerException is NullReferenceException, "native exception preserved"); }
            lines[0] = Line(80);
            widget.lines = lines;
            Check(Dirty(widget), "failed fill leaves no valid snapshot");
            Stream(widget);
            widget.lines = lines;
            LineData[] unchanged = (LineData[])lines.Clone();
            unchanged[0] = Line(80);
            widget.lines = unchanged;
            Check(!Dirty(widget), "different line instance with identical inputs");
            FieldInfo storage = typeof(MapLinesWidget).GetField("CIM2_MapLineSnapshot", Flags);
            object snapshot = storage.GetValue(widget);
            Type lineRecord = snapshot.GetType().GetField("Lines", Flags).FieldType.GetElementType();
            foreach (FieldInfo item in lineRecord.GetFields(Flags))
                Check(item.FieldType.IsValueType || item.FieldType == typeof(Vector3[]),
                      "snapshot does not retain a line, its owner, or the simulation");
            var fresh = Empty<MapLinesWidget>();
            fresh.lines = lines;
            Check(Dirty(fresh), "another widget owns no snapshot yet");

            Matrix4x4 shifted = identity;
            shifted.m03 = 0.0000001f;
            ProjectionChange(widget, lines, delegate { LocalMatrix.SetValue(transform, shifted); },
                             "sub-epsilon widget matrix change");
            ProjectionChange(widget, lines, delegate { PanelMatrix.SetValue(panel, shifted); },
                             "sub-epsilon panel matrix change");
            ProjectionChange(widget, lines, delegate { panel.generateNormals = true; }, "normal channel change");
            FieldInfo pivot = typeof(UIWidget).GetField("mPivot", Flags);
            ProjectionChange(widget, lines, delegate { pivot.SetValue(widget, (UIWidget.Pivot)8); }, "pivot change");
            widget.lines = lines;
            Panel.SetValue(widget, null);
            Check(Dirty(widget), "missing projection falls back");
            Stream(widget);
            Panel.SetValue(widget, panel);

            const int finiteZero = 0;
            const int negativeZero = unchecked((int)0x80000000);
            LineData tested = lines[0];
            SetPointY(tested, finiteZero);
            Stream(widget);
            widget.lines = lines;
            SetPointY(tested, negativeZero);
            Check(Dirty(widget), "negative zero differs in snapshot");
            SetPointY(tested, unchecked((int)0x7fc00003));
            Stream(widget);
            widget.lines = lines;
            Check(!Dirty(widget), "identical NaN payload is stable");
            widget.lines = lines;
            SetPointY(tested, unchecked((int)0x7fc00004));
            Check(Dirty(widget), "distinct NaN payload requests fill");

            Stream(widget);
            widget.lines = lines;
            typeof(MapLinesWidget).GetField("mSpriteName", Flags).SetValue(widget, "changed");
            Check((bool)Update.Invoke(widget, null), "original OnUpdate true is preserved");
            Check((bool)Changed.GetValue(widget), "native sprite dirty flag survives");
            System.Console.WriteLine(checks + " native oracle checks passed");
            return 0;
        }
        catch (Exception error) { System.Console.Error.WriteLine(error); return 1; }
    }
}
