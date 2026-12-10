// Executes the actual MapLinesWidget.OnFill IL against the original Unity DLL.
// No Unity objects are created; FormatterServices supplies field-only instances.
using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;

public static class MinimapLineHarness
{
    static readonly BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static int checks;
    static void Check(bool value, string name) { if (!value) throw new Exception(name); ++checks; }
    static T Empty<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
    static void Set(object owner, string name, object value) { owner.GetType().GetField(name, Fields).SetValue(owner, value); }
    static LineData Line(int count, bool visible, Color color)
    {
        LineData line = Empty<LineData>(); line.m_visible = visible;
        line.m_type = Empty<VehicleTypeObject>(); line.m_type.m_defaultColor = color;
        if (count >= 0)
        {
            line.m_mapPoints = new BetterList<Vector3>();
            for (int i = 0; i < count; ++i) line.m_mapPoints.Add(new Vector3(i * 10f, 9f, 0f));
        }
        return line;
    }
    sealed class Stream
    {
        public BetterList<Vector3> v = new BetterList<Vector3>();
        public BetterList<Vector2> u = new BetterList<Vector2>();
        public BetterList<Color> c = new BetterList<Color>();
    }
    static Stream Fill(LineData[] lines, float width)
    {
        MapLinesWidget widget = Empty<MapLinesWidget>();
        Set(widget, "mLines", lines); Set(widget, "mLineWidth", width);
        Set(widget, "mOuterUV", new Rect(.125f, .25f, .5f, .625f));
        Stream result = new Stream();
        try { typeof(MapLinesWidget).GetMethod("OnFill", Fields).Invoke(widget, new object[] { result.v, result.u, result.c }); }
        catch (TargetInvocationException error) { throw error.InnerException; }
        Check(result.v.size == result.u.size && result.u.size == result.c.size, "parallel stream lengths");
        Check(result.v.size % 4 == 0, "complete quads"); return result;
    }
    static void Near(float actual, float expected, string name) { Check(Math.Abs(actual - expected) < .00001f, name); }
    static void Small(string output)
    {
        Check(Fill(null, 2f).v.size == 0, "null lines");
        Color red = new Color(1f, 0f, 0f, .75f), green = new Color(0f, 1f, 0f, .5f);
        Stream s = Fill(new LineData[] { Line(-1, true, red), Line(4, false, red), Line(1, true, red), Line(3, true, red), Line(2, true, green) }, 2f);
        Check(s.v.size == 12, "null/hidden/single point preserve later lines");
        Near(s.v.buffer[0].x, -.66f, "start extension"); Near(s.v.buffer[0].y, -1f, "width side one");
        Near(s.v.buffer[1].y, 1f, "width side two"); Near(s.v.buffer[2].x, 10.66f, "end extension");
        Near(s.v.buffer[0].z, 0f, "map flattens source elevation");
        Near(s.u.buffer[0].x, .625f, "UV xmax"); Near(s.u.buffer[0].y, .875f, "UV ymax");
        Near(s.u.buffer[1].y, .25f, "UV ymin"); Near(s.u.buffer[2].x, .125f, "UV xmin");
        for (int i = 0; i < 12; ++i) { Near(s.c.buffer[i].r, i < 8 ? 1f : 0f, "line color order red"); Near(s.c.buffer[i].g, i < 8 ? 0f : 1f, "line color order green"); }
        Stream narrow = Fill(new LineData[] { Line(2, true, red) }, .5f);
        Near(narrow.v.buffer[0].y, -.25f, "line width retained");
        using (BinaryWriter writer = new BinaryWriter(File.Create(output)))
        {
            writer.Write(s.v.size);
            for (int i = 0; i < s.v.size; ++i)
            {
                Vector3 v = s.v.buffer[i]; Vector2 u = s.u.buffer[i]; Color c = s.c.buffer[i];
                writer.Write(v.x); writer.Write(v.y); writer.Write(v.z); writer.Write(u.x); writer.Write(u.y);
                writer.Write(c.r); writer.Write(c.g); writer.Write(c.b); writer.Write(c.a);
            }
        }
    }
    static void Pressure()
    {
        Color red = new Color(1, 0, 0, 1), green = new Color(0, 1, 0, 1);
        Stream s = Fill(new LineData[] { Line(15000, true, red), Line(2502, true, green) }, 2f);
        System.Console.WriteLine("actual OnFill pressure vertices=" + s.v.size + ", expected=70000");
        Check(s.v.size == 70000, "actual OnFill lost tail lines: expected 70000, got " + s.v.size);
        Near(s.c.buffer[59995].r, 1, "first line ends at 59996"); Near(s.c.buffer[59996].g, 1, "second line begins");
        Near(s.c.buffer[69999].g, 1, "last quad retained");
        Check(Fill(new LineData[] { Line(15001, true, red) }, 2f).v.size == 60000, "single line threshold");
        Check(Fill(new LineData[] { Line(15000, true, red), Line(2, true, red), Line(2, true, green) }, 2f).v.size == 60004, "later lines after threshold");
        Check(Fill(new LineData[] { Line(35001, true, red), Line(2, true, green) }, 2f).v.size == 140004, "more than two native batches");
        Check(Fill(new LineData[] { Line(2, true, green) }, 2f).v.size == 4, "small recovery");
    }
    public static int Main(string[] args)
    {
        try { Small(args[0]); if (args.Length < 2 || args[1] != "--small") Pressure(); System.Console.WriteLine("Actual original MapLinesWidget IL / real Unity managed math: " + checks + " checks passed"); return 0; }
        catch (Exception error) { System.Console.Error.WriteLine(error); return 1; }
    }
}
