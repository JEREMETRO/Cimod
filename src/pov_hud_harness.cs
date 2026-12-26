// Minimal GUI doubles for running the actual POV layout without a player.
using System;
using UnityEngine;

namespace UnityEngine
{
    public class GameObject
    {
        public string name;
        public int layer;
        public UISprite sprite = new UISprite();
        public Tooltip tooltip;
        public object AddComponent(Type t)
        {
            if (t == typeof(Tooltip)) return tooltip = new Tooltip();
            return new UITexture();
        }
        public Transform transform = new Transform();
        public Checkbox check = new Checkbox();
        public bool activeSelf = true;
        public void SetActive(bool active) { activeSelf = active; }
        public object GetComponent(Type t) { return GetComponentInChildren(t); }
        public GameObject(string value = "") { name = value; transform.gameObject = this; }
        public object GetComponentInChildren(Type t)
        {
            if (t == typeof(UISprite)) return sprite;
            if (t == typeof(Tooltip)) return tooltip;
            return t == typeof(Checkbox) ? (object)check : new UILabel();
        }
    }
    public static class PlayerPrefs
    {
        public static int stored = -1, fields = 255, fieldsV2 = -1;
        public static int GetInt(string key, int fallback) { return key.EndsWith(".FieldsV2") ? fieldsV2 : key.EndsWith(".Fields") ? fields : stored < 0 ? fallback : stored; }
        public static void SetInt(string key, int value) { if (key.EndsWith(".FieldsV2")) fieldsV2 = value; else stored = value; }
        public static void Save() { }
    }
    public class BoxCollider { public Vector3 size, center; }
    public class Material
    {
        public Shader shader = new Shader();
        public string name;
        public Texture2D mainTexture;
        public Material() { }
        public Material(Material source) { shader = source.shader; }
    }
    public class Shader { public string name = "Unlit/Transparent Colored"; }
    public struct CharacterInfo { public Rect uv, vert; public float width; }
    public static class Resources
    {
        public static UIFont[] FindObjectsOfTypeAll(Type type) { return new UIFont[] { new UIFont() }; }
    }
    public static class Debug { public static void LogWarning(string text) { Console.WriteLine(text); } }
    public static class Screen { public static int width, height = 720; }
    public enum EventType { Repaint }
    public class Event { public static Event current = new Event(); public EventType type; }
    public enum TextureFormat { RGBA32 }
    public enum TextureWrapMode { Clamp }
    public struct Color32
    {
        public byte a;
        public Color32(byte r,byte g,byte b,byte alpha) { a = alpha; }
    }
    public class Texture2D
    {
        public int width, height;
        public TextureWrapMode wrapMode;
        public Texture2D(int w,int h,TextureFormat f,bool mip) { width=w; height=h; }
        public void SetPixel(int x,int y,Color color) { }
        public void SetPixels32(Color32[] pixels) { }
        public void Apply(bool mip=false,bool free=false) { }
    }
    public class RectOffset { public RectOffset(int l,int r,int t,int b) { } }
    public struct Rect
    {
        public float x,y,width,height;
        public Rect(float a,float b,float w,float h) { x=a; y=b; width=w; height=h; }
    }
    public class GUIContent { public string text; }
    public enum TextAnchor { MiddleLeft }
    public enum TextClipping { Clip }
    public class GUIStyle
    {
        public GUIStyle normal { get { return this; } }
        public Texture2D background;
        public Color textColor;
        public RectOffset border;
        public TextAnchor alignment;
        public TextClipping clipping;
        public bool richText;
        public int fontSize;
        public Vector3 CalcSize(GUIContent text) { return new Vector3(fontSize*text.text.Length*0.55f,0,0); }
    }
    public static class GUI
    {
        public static Color color;
        public static Rect bar;
        public static float last;
        public static int labels;
        public static void Label(Rect r,string text,GUIStyle style) { bar=r; last=r.x; labels=0; }
        public static void Label(Rect r,GUIContent text,GUIStyle style)
        {
            if (r.x < last-0.01f || r.x+r.width > bar.x+bar.width || r.y < bar.y || r.y > bar.y+6)
                throw new Exception("HUD overlap");
            last=r.x+r.width;
            labels++;
        }
        public static void DrawTextureWithTexCoords(Rect r, Texture2D texture, Rect uv)
        {
            if (r.x < bar.x || r.x+r.width > bar.x+bar.width || r.y < bar.y || r.y+r.height > bar.y+bar.height)
                throw new Exception("Glyph outside bar");
            labels++;
        }
        public static void DrawTexture(Rect r,Texture2D texture) { }
    }
}

public class ModelData
{
    public RoadPathSegment[] m_path;
    public RoadData m_currentRoad;
    public int m_segmentIndex, m_speed, m_passengerCount;
    public Vector3 m_velocity;
    public ModelData m_frameData2 { get { return this; } }
    public VehicleData m_leader;
    public LineData.Vehicle m_lineVehicle;
    public int GetCapacity() { return 30; }
}
public class RoadPathSegment { public RoadData m_road; }
public class RoadData : ObjectData { }
public class ObjectData { public string title; public string GetName() { return title ?? new string('W',128); } }
public class BMGlyph { public int x,y,offsetX,offsetY,width=8,height=14,advance=9; }
public class BMFont
{
    public int charSize=16, texWidth=256, texHeight=256;
    public BMGlyph GetGlyph(int ch) { return new BMGlyph(); }
}
public class UIFont
{
    public string name="original";
    public Material material=new Material();
    public BMFont bmFont=new BMFont();
    public Texture2D texture=new Texture2D(256,256,TextureFormat.RGBA32,false);
    public int size=16,horizontalSpacing;
    public Rect uvRect=new Rect(0,0,1,1);
}
public class UIWidget
{
    public enum Pivot { Center, BottomLeft }
    public int depth;
    public bool enabled = true;
    public Material material = new Material();
}
public class UITexture : UIWidget { public Pivot pivot; }
public class UISprite : UIWidget { public string spriteName; public Color color; }
public class Tooltip
{
    public void SetObject(object value) { }
    public string m_tooltipText, m_eventName;
    public object m_eventTarget, m_texture;
    public UIWidget.Pivot m_align;
    public bool m_avoidCollider;
}
public class SelectionPanel { public object m_object; public Checkbox m_centerButton; public GameObject gameObject; }
public class Checkbox
{
    public Transform transform;
    public string parameter;
    public bool option;
    public string functionName;
    public object eventReceiver;
    public bool startsChecked, isChecked;
    public void ForceChecked(bool state) { isChecked=state; }
}
public class UILabel { public string text; public Color color; }
public class UILocalize { public bool enabled; }
public class SettingsDialog
{
    public int m_selectedPage = 3;
    public GameObject[] m_pages = { null, null, null, new GameObject() };
}
public static class Locale
{
    public static string code;
    public static string GetCurrentLocaleCode() { return code; }
}
public static class CIM2HiDpiV1
{
    public static bool active;
    private static bool HiDpiActive() { return active; }
    private static float HudScale() { return 1.5f; }
    public static int HiDpiFontVersion;
    public static Texture2D HiDpiGlyphTexture = new Texture2D(256,256,TextureFormat.RGBA32,false);
    private static void GlyphUpload() { }
    private static bool GlyphUsesLatinFace(char ch) { return ch < 0x250 || ch >= 0x1e00 && ch <= 0x1eff; }
    private static bool GlyphInfo(char ch,int pixels,out CharacterInfo info)
    {
        float n = GlyphUsesLatinFace(ch) ? Math.Max(pixels,24) : pixels;
        info = new CharacterInfo { width=n*0.6f, vert=new Rect(0,n*0.7f,n*0.55f,-n*0.8f) };
        return true;
    }
}
public static partial class CIM2PovCameraV1
{
    private static void CheckBusName(int number, string raw, string expected)
    {
        string actual = HudBusName(number, raw);
        if (actual != expected) throw new Exception("Unexpected bus name: " + raw + " -> " + actual);
    }

    private static void CheckJourney(CameraController owner, VehicleData bus)
    {
        PlayerPrefs.fields = 5;
        hudEnabled = -1;
        if (!HudEnabled() || hudFields != (5 | 3840)) throw new Exception("Legacy field migration");
        hudFields = AllFields;
        Screen.width = 960;
        Locale.code = "zh_CN";
        LineData line = bus.m_lineVehicle.m_line;
        line.m_stops = new LineData.Stop[] {
            new LineData.Stop { m_stop = new ObjectData { title = "起点站" } },
            new LineData.Stop { m_stop = new ObjectData { title = "中间站" } },
            new LineData.Stop { m_stop = new ObjectData { title = "换乘站" } } };
        bus.m_lineVehicle.m_nextStopIndex = 1;
        LineData tram = new LineData { m_type = new LineData { m_id="tram" }, m_number=201, m_name="有轨电车201路" };
        LineData metro = new LineData { m_type = new LineData { m_id="metro" }, m_number=1 };
        PathManager.Segment[] path = {
            new TransportPathSegment {m_line=line, m_stopIndex=0},
            new TransportPathSegment {m_line=line, m_stopIndex=1},
            new PathManager.Segment(),
            new TransportPathSegment {m_line=tram},
            new TransportPathSegment {m_line=metro},
            new TransportPathSegment {m_line=line} };
        CitizenData c = new CitizenData { m_status=CitizenData.Status.WalkTransport,
            m_transportPath=new CitizenData.PathData { m_path=path }, m_transportIndex=2,
            m_currentTransport=bus.m_lineVehicle,
            m_sourceLocation=new BuildingData {title="住宅"}, m_targetLocation=new BuildingData {title="独立住宅"} };
        CharacterData walker = new CharacterData { m_currentRoad = new RoadData { title="常青藤 道" } };
        Time.frameCount += 10;
        HudUpdate(owner,null,walker,c);
        DrawHud(owner);
        if (hudMode!="公共交通" || hudOrigin!="住宅" || hudDestination!="独立住宅" ||
            hudJourney!="公交812E - 有轨电车201路 - 地铁1号线…" || hudGroupCount!=6 ||
            hudGroups[5].label!="乘车路线" || hudGroups[5].size!=14*hudLayoutScale ||
            hudGroups[5].value!=hudJourney || hudGroups[3].value!="独立住宅" || GUI.bar.x < 0) throw new Exception("Street itinerary " + hudJourney);
        Locale.code="en";
        Time.frameCount+=10;
        HudUpdate(owner,null,walker,c);
        DrawHud(owner);
        if (hudGroups[5].label!="Itinerary" || hudGroups[5].size!=14*hudLayoutScale ||
            hudJourney!="Bus 812E - Tram 201 - Metro 1…") throw new Exception("English route label");
        hudFields=AllFields ^ Journey;
        Time.frameCount+=10;
        HudUpdate(owner,null,walker,c);
        DrawHud(owner);
        if (hudGroupCount!=5 || hudJourney!=null) throw new Exception("Disabled itinerary");
        hudFields=AllFields;
        Locale.code="zh_CN";
        c.m_status=CitizenData.Status.Transport;
        Time.frameCount++;
        HudUpdate(owner,null,bus,c);
        DrawHud(owner);
        if (hudStop!="换乘站" || hudCondition!="独立住宅" || hudGroups[3].label!="目的站" ||
            hudGroups[5].label!="前往" || hudGroupCount!=6 || !hudOnboard) throw new Exception("Alighting station");
        path[1]=new TransportPathSegment {m_line=line, m_stopIndex=2};
        path[2]=new TransportPathSegment {m_line=line, m_stopIndex=0};
        if (HudAlight(c,line)!=0 || HudAlight(c,tram)!=-1 || !HudItinerary(path).StartsWith("公交812E - 公交812E - "))
            throw new Exception("Loop cursor");
        c.m_transportIndex=99;
        if (HudAlight(c,line)!=-1) throw new Exception("Invalid cursor");
        hudChinese=false;
        if (HudLeg(metro)!="Metro 1" || HudLeg(line)!="Bus 812E" || HudLeg(tram)!="Tram 201")
            throw new Exception("English itinerary");
        c.m_status=CitizenData.Status.Walking;
        hudFields=Origin | Destination | Mode | Journey | Shortcuts;
        Time.frameCount++;
        HudUpdate(owner,null,walker,c);
        DrawHud(owner);
        if (hudJourney!=null || hudMode!="步行" || hudGroupCount!=3) throw new Exception("Walking after transit");
        hudFields=AllFields;
        Time.frameCount++;
        HudUpdate(owner,null,bus);
        if (hudStop!="中间站" || hudOnboard || hudCitizen) throw new Exception("Vehicle next stop lost");
    }

    public static void CheckHud(CameraController owner)
    {
        GameObject first = new GameObject(), second = new GameObject();
        SelectionPanel one = new SelectionPanel(), two = new SelectionPanel();
        CameraIcon(one, first.transform);
        Material shared = detailMaterial;
        CameraIcon(two, second.transform);
        if (first.sprite.enabled || shared == first.sprite.material || shared != detailMaterial ||
            shared.mainTexture != detailTexture || first.sprite.material.mainTexture != null ||
            CameraPixel(0,0).a != 0 || CameraPixel(8,8).a != 1 || CameraPixel(13,8).a != 0 ||
            CameraPixel(14,12).a != 0 || CameraPixel(19,12).a != 1)
            throw new Exception("Camera silhouette or shared atlas changed");
        Locale.code = "en";
        CameraTooltip(first);
        if (first.tooltip.m_tooltipText != "First-person view" || !first.tooltip.m_avoidCollider)
            throw new Exception("English tooltip failed");
        Locale.code = "zh_CN";
        CameraTooltip(first);
        if (first.tooltip.m_tooltipText != "第一人称视角") throw new Exception("Chinese tooltip failed");
        DetailRelease(one);
        if (detailMaterial == null) throw new Exception("Early camera release");
        DetailRelease(two);
        if (detailMaterial != null || detailTexture != null) throw new Exception("Camera resource leak");
        CheckBusName(812, "E", "812E");
        CheckBusName(12, "e", "12e");
        CheckBusName(12, "101-E", "101E");
        CheckBusName(812, "812路-E", "812E");
        CheckBusName(502, "502路E", "502E");
        CheckBusName(12, "机场", "12路机场");
        CheckBusName(12, "机场快线", "12路·机场快线");
        CheckBusName(12, "AB", "12路AB");
        CheckBusName(12, "Ｅ", "12路Ｅ");
        CheckBusName(12, "101快线", "101快线");
        CheckBusName(12, "812路E延线", "812路E延线");
        CheckBusName(12, "1", "1路");
        CheckBusName(12, "1号线", "1路");
        CheckBusName(12, "公交1路", "12路·公交1路");
        CheckBusName(12, "bus1", "12路·bus1");
        CheckBusName(12, "*机场", "机场");
        CheckBusName(12, "*东", "东");
        CheckBusName(12, "12·", "12路");
        CheckBusName(12, "12路·机场快线", "12路·机场快线");
        CheckBusName(12, "* 环城线", "环城线");
        CheckBusName(12, "12路·*机场", "机场");
        CheckBusName(12, "*Express", "12路·*Express");
        CheckBusName(12, null, "12路");
        if (HudStopName("公交/无轨电车 车站 445") != "公交站445" ||
            HudStopName("公交站／无轨电车站 012") != "公交站012" ||
            HudStopName("公交站 445 - 中心") != "公交站 445 - 中心" ||
            HudStopName("Bus/Trolley stop 445") != "Bus/Trolley stop 445" ||
            HudCompact("公交站445") != "445")
            throw new Exception("Unexpected default or custom stop name");
        if (HudCompact("Bus line 812 - E") != "812 - E" ||
            HudCompact("Bus/Trolley stop 445") != "445" ||
            HudCompact("公交车 线路 812 - E") != "812 - E" ||
            HudCompact("公交 线路 812") != "812" ||
            HudCompact("公交车/无轨电车 车站 445") != "445" ||
            HudCompact("公交 812 - E") != "812 - E" ||
            HudCompact("车站 445") != "445" ||
            HudCompact("公交/无轨电车 车站 445") != "445" ||
            HudCompact("公交/无轨 车站 445 - A") != "445 - A" ||
            HudCompact("地铁列车：28") != "28" ||
            HudCompact("公交 广场") != "公交 广场" ||
            HudCompact("公交线路 812 - E") != "812 - E" ||
            HudCompact("Bus line Gardens") != "Bus line Gardens")
            throw new Exception("Service identifier lost");
        VehicleData bus = new VehicleData();
        bus.m_lineVehicle = new LineData.Vehicle { m_line = new LineData {
            m_number = 812, m_name = "E", m_type = new LineData { m_id = "bus" } } };

        foreach (bool high in new bool[] { false,true })
        foreach (bool zh in new bool[] { false,true })
        foreach (int width in new int[] { 640,960,1920 })
        {
            Time.frameCount += 10;
            Screen.width = width;
            CIM2HiDpiV1.active = high;
            Locale.code = zh ? "zh_CN" : "en";
            HudUpdate(owner,null,bus);
            DrawHud(owner);
            string face = high ? "HiDPI" : "UIFont:original";
            if (high && (!hudLatinInk || zh && !hudOtherInk)) throw new Exception("Mixed glyph routing");
            if (hudLine != "812E" || hudFace != face || hudScale != (high ? 1.5f : 1) || hudDrawFrame != Time.frameCount ||
                GUI.bar.x < 0 || Math.Abs(2*GUI.bar.x+GUI.bar.width-width)>0.1f ||
                GUI.labels == 0 || hudGroupCount < 6) throw new Exception("HUD layout or font");
        }
        float full = hudWidth;
        for (int mask = 0; mask < 256; mask++)
        {
            hudFields = mask;
            Time.frameCount += 10;
            HudUpdate(owner,null,bus);
            DrawHud(owner);
            if (mask == 0 ? hudDrawFrame == Time.frameCount : hudDrawFrame != Time.frameCount)
                throw new Exception("HUD visibility: " + mask);
            if (mask == Speed && hudWidth >= full) throw new Exception("No width adaptation");
            if (mask == Capacity && hudLoad != "30" || mask == Riders && hudLoad != "0")
                throw new Exception("Passenger count and capacity not independent");
        }
        CheckJourney(owner, bus);
        SettingsDialog draft = new SettingsDialog();
        HudAttach(draft);
        if (!HudEnabled() || PlayerPrefs.stored != -1) throw new Exception("Premature save");
        HudCommit(draft);
        Time.frameCount++;
        HudUpdate(owner,null,bus);
        DrawHud(owner);
        if (PlayerPrefs.stored != 0 || hudFrame == Time.frameCount || hudDrawFrame == Time.frameCount)
            throw new Exception("Hidden HUD still sampled or drawn");
        hudEnabled = -1;
        if (HudEnabled() || hudFields != 0) throw new Exception("All-off save lost");
        draft.m_pages[3].check.isChecked = true;
        HudCommit(draft);
        if (PlayerPrefs.stored != 1) throw new Exception("HUD re-enable failed");
        HudExit();
        Toggle(bus);
        Input.escape = true;
        if (ConsumeEscape(KeyCode.F) || !ConsumeEscape(KeyCode.Escape) || target != null ||
            !ConsumeEscape(KeyCode.Escape)) throw new Exception("Escape leaked to game");
        Time.frameCount++;
        if (ConsumeEscape(KeyCode.Escape)) throw new Exception("Escape remained captured");
        Input.escape = false;
    }
}
