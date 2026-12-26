using System;
using UnityEngine;
using System.Text.RegularExpressions;

// Native UI cameras are disabled during POV. Keep the overlay on the existing
// controller and use no input controls or persistent scene objects.
public static partial class CIM2PovCameraV1
{
    private static CameraController hudOwner;
    private static WeakReference hudSource;
    private static string hudSpeed, hudRoad, hudLine, hudStop, hudLoad, hudCondition;
    private static Color hudAccent;
    private static int hudDrawFrame = -1, hudFrame;
    private static float hudNext;
    private static bool hudChinese, hudStopNumbered;
    private static GUIStyle hudPanel, hudText;
    private static Texture2D hudTexture, hudPixel;
    private static float hudWidth, hudLayoutScale;
    private static bool hudLayoutDirty, hudLayoutLook;
    private static int hudScreenWidth;
    private static float hudScale;
    private static GUIContent hudContent = new GUIContent();

    private static void HudExit()
    {
        hudOwner = null;
        hudSource = null;
        hudSpeed = hudRoad = hudLine = hudStop = hudLoad = hudCondition = null;
        hudOrigin = hudDestination = hudMode = hudJourney = null;
        hudCitizen = hudOnboard = false;
        hudPanel = hudText = null;
        if (hudTexture != null) UnityEngine.Object.Destroy(hudTexture);
        HudNativeRelease();
        if (hudPixel != null) UnityEngine.Object.Destroy(hudPixel);
        hudPixel = hudTexture = null;
        hudWidth = 0;
        hudGroupCount = 0;
    }

    private static RoadData HudSegment(RoadPathSegment[] path, int index)
    {
        return path == null || index < 0 || index >= path.Length || path[index] == null
            ? null : path[index].m_road;
    }

    // Mirror CimStats display_rules and frontend/line_names locally. Native
    // route numbers and suffixes are independent of the game's locale.
    private static readonly Regex hudNumbered = new Regex(
        @"\A(\d+)([A-Za-z]?)(路|号线)?\z");
    private static readonly Regex hudSuffix = new Regex(
        @"\A(\d+)(?:路-?|-)?([A-Za-z])\z");
    private static readonly Regex hudMarked = new Regex(
        @"\A(?:\d+[A-Za-z]?(?:(?:路|号线)\s*·?|\s*·)\s*)?\*\s*(.*[\u3400-\u9fff].*)\z");
    private static readonly Regex hudNumberedStop = new Regex(
        @"\A((?:公交(?:站)?\s*[/／]\s*)?无轨电车|公交|水上巴士|有轨电车|地铁|单轨(?:列车)?)\s*(?:车站|站)\s*(\d+)\z");

    private static string HudBusName(int number, string raw)
    {
        string name = (raw ?? "").Trim();
        string id = number.ToString();
        if (name.Length == 0 || name == id + "·") return id + "路";
        Match match = hudNumbered.Match(name);
        if (match.Success)
            return match.Groups[1].Value + match.Groups[2].Value +
                (match.Groups[2].Length == 0 || match.Groups[3].Success ? "路" : "");
        match = hudSuffix.Match(name);
        if (match.Success) return match.Groups[1].Value + match.Groups[2].Value;
        if (!Char.IsDigit(name[0]) && name.IndexOf('·') < 0)
        {
            if (name.Length == 1 && (name[0] >= 'A' && name[0] <= 'Z' || name[0] >= 'a' && name[0] <= 'z'))
                return id + name;
            name = id + (name.Length < 3 ? "路" : "路·") + name;
        }
        // Star markers apply to the formatted route row, including its number.
        match = hudMarked.Match(name);
        return match.Success ? match.Groups[1].Value : name;
    }

    private static readonly Regex hudDefaultStop = new Regex(
        @"\A(?:Bus/Trolley stop |Tram stop |Metro stop |车站 |公交站|有轨电车站|地铁站|单轨站|水上巴士站)\d+\z");

    private static string HudStopName(string raw)
    {
        if (String.IsNullOrEmpty(raw)) return "—";
        Match match = hudNumberedStop.Match(raw.Trim());
        if (!match.Success) return raw;
        string mode = match.Groups[1].Value;
        if (mode.EndsWith("无轨电车")) mode = "公交";
        if (mode == "单轨列车") mode = "单轨";
        return mode + "站" + match.Groups[2].Value;
    }

    private static void HudUpdate(CameraController owner, GameState state, object model, CitizenData citizen = null)
    {
        if (!HudEnabled() || hudFields == 0) return;
        // Do not let incomplete panel data cancel a valid camera pose.
        try
        {
            hudFrame = Time.frameCount;
            float now = Time.realtimeSinceStartup;
            bool onboard = citizen != null && citizen.m_status == CitizenData.Status.Transport;
            if (hudCitizen == (citizen != null) && hudOnboard == onboard && hudOwner == owner && hudSource != null && object.ReferenceEquals(hudSource.Target, model))
            {
                if (now < hudNext) return;
            }
            else
            {
                hudSource = new WeakReference(model);
            }
            HudTypography();
            hudLayoutDirty = true;
            hudOwner = owner;
            hudNext = now + 0.12f;
            hudSpeed = hudRoad = hudStop = hudLoad = hudCondition = "—";
            hudCitizen = citizen != null;
            hudOnboard = onboard;
            hudOrigin = hudDestination = hudMode = hudJourney = null;
            hudLine = null;
            hudStopNumbered = false;
            VehicleData car = model as VehicleData;
            CharacterData person = model as CharacterData;
            RoadData road;
            int speed;
            if (car != null)
            {
                road = HudSegment(car.m_path, car.m_frameData2.m_segmentIndex);
                speed = car.m_frameData2.m_speed;
            }
            else if (person != null)
            {
                road = person.m_currentRoad ?? HudSegment(person.m_path, person.m_segmentIndex);
                speed = FixedMath.VectorLength3D(person.m_frameData2.m_velocity);
            }
            else return;
            // SimulationTick advances by one fixed-point displacement every
            // 16 steps. Use normal playback (60 steps/s), independent of FPS.
            hudSpeed = Mathf.RoundToInt(Mathf.Abs(FixedMath.FixedToFloat(speed)) * (60f / 16f) * 3.6f).ToString();
            if (Show(Road) && road != null)
            {
                try { hudRoad = road.GetName() ?? "—"; }
                catch (Exception) { hudRoad = "—"; }
            }
            if (hudCitizen && !onboard)
            {
                HudStreet(citizen);
                return;
            }
            if (car == null || !Show(Route | Stop | Riders | Capacity | Condition)) return;
            VehicleData head = car.m_leader ?? car;
            LineData.Vehicle service = onboard ? citizen.m_currentTransport : (head.m_lineVehicle ?? car.m_lineVehicle);
            if (service == null || service.m_line == null) return;
            LineData line = service.m_line;
            hudAccent = line.m_type != null ? line.m_type.m_defaultColor : Color.cyan;
            hudAccent.a = 1f;
            hudLine = !Show(Route) ? "—" : line.m_type != null && line.m_type.m_id == "bus"
                ? HudBusName(line.m_number, line.m_name) : (line.GetName() ?? "—");
            if (Show(Condition) && onboard) hudCondition = HudPlace(citizen.m_targetLocation);
            else if (Show(Condition) && service.m_depotVehicle != null)
                hudCondition = ((service.m_depotVehicle.m_condition * 100L) >> 30).ToString() + "%";
            int index = onboard ? HudAlight(citizen, line) : service.m_nextStopIndex;
            LineData.Stop[] stops = line.m_stops;
            if (Show(Stop) && stops != null && index >= 0 && index < stops.Length && stops[index] != null)
            {
                ObjectData stop = stops[index].m_stop as ObjectData;
                if (stop != null)
                {
                    hudStop = HudStopName(stop.GetName());
                    hudStopNumbered = hudDefaultStop.IsMatch(hudStop);
                }
            }
            if (Show(Riders)) hudLoad = head.m_passengerCount.ToString();
            if (Show(Capacity)) hudLoad = (Show(Riders) ? hudLoad + " / " : "") + head.GetCapacity().ToString();
        }
        catch (Exception) { /* A line or stop may vanish between reads. */ }
    }

    private static void HudStyles()
    {
        hudTexture = new Texture2D(24, 24, TextureFormat.RGBA32, false);
        for (int y = 0; y < 24; y++)
            for (int x = 0; x < 24; x++)
            {
                float dx = Mathf.Max(0f, Mathf.Abs(x - 11.5f) - 3.5f);
                float dy = Mathf.Max(0f, Mathf.Abs(y - 11.5f) - 3.5f);
                float alpha = Mathf.Clamp01(8.5f - Mathf.Sqrt(dx * dx + dy * dy));
                hudTexture.SetPixel(x, y, new Color(0.035f, 0.115f, 0.19f, 0.88f * alpha));
            }
        hudTexture.Apply();
        hudPixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        hudPixel.SetPixel(0, 0, Color.white);
        hudPixel.Apply();
        hudPanel = new GUIStyle();
        hudPanel.normal.background = hudTexture;
        hudPanel.border = new RectOffset(10, 10, 10, 10);
        hudText = new GUIStyle();
        hudText.alignment = TextAnchor.MiddleLeft;
        hudText.clipping = TextClipping.Clip;
        hudText.richText = false;
    }

    private static readonly string[] hudPrefixes = {
        "Bus line ", "Bus/Trolley stop ", "Tram line ", "Tram stop ", "Metro line ", "Metro stop ",
        "Trolley bus line ", "Water bus line ", "公交线路", "公交/无轨电车站", "公交线", "巴士线路",
        "公交车 线路 ", "公交 线路 ", "公交车/无轨电车 车站 ", "公交车 车站 ",
        "有轨电车 线路 ", "无轨电车 线路 ", "地铁 线路 ", "水上巴士 线路 ",
        "公交站", "单轨站", "公交 ", "车站 ", "公交/无轨电车 车站 ", "公交/无轨 车站 ", "公交 车站 ",
        "有轨电车 车站 ", "无轨电车 车站 ", "地铁 车站 ", "水上巴士 车站 ",
        "有轨电车", "无轨电车", "地铁列车：", "水上巴士",
        "有轨电车线路", "有轨电车站", "无轨电车线路", "地铁线路", "地铁站", "水上巴士线路"
    };

    // Only compact a numbered service name after the selected font overflows.
    private static string HudCompact(string value)
    {
        foreach (string prefix in hudPrefixes)
        {
            if (!value.StartsWith(prefix, StringComparison.Ordinal)) continue;
            string rest = value.Substring(prefix.Length).TrimStart();
            if (rest.Length > 0 && Char.IsDigit(rest[0])) return rest;
        }
        return value;
    }

    private sealed class HudGroup
    {
        internal string label, value;
        internal float labelWidth, width, size, minimum;
        internal int field;
    }

    private static readonly HudGroup[] hudGroups = new HudGroup[7];
    private static int hudGroupCount;

    private static void HudAdd(int field, string label, string value, float pixels, float s)
    {
        if (!Show(field) || String.IsNullOrEmpty(value)) return;
        HudGroup group = hudGroups[hudGroupCount];
        if (group == null) hudGroups[hudGroupCount] = group = new HudGroup();
        hudGroupCount++;
        group.field = field;
        group.label = label;
        group.size = pixels*s;
        group.labelWidth = field == Route ? 14*s : label == null ? 0 : HudMeasure(label, 13*s) + 6*s;
        group.value = value;
        group.width = HudMeasure(value, group.size);
        group.minimum = field == Road || field == Route || field == Stop ||
            field == Origin || field == Destination || (field == Condition && hudOnboard) ?
            Mathf.Min(group.width, (hudCitizen ? 92 : 54)*s) :
            field == Journey ? Mathf.Min(group.width, 392*s) : group.width;
    }

    private static float HudLayout(float s)
    {
        hudGroupCount = 0;
        HudAdd(Speed, "km/h", hudSpeed, 24, s);
        HudAdd(Road, null, hudRoad, 16, s);
        if (hudCitizen && !hudOnboard)
        {
            HudAdd(Origin, hudChinese ? "起始点" : "From", hudOrigin, 15, s);
            HudAdd(Destination, hudChinese ? "目的地" : "To", hudDestination, 15, s);
            HudAdd(Mode, hudChinese ? "出行方式" : "Mode", hudMode, 15, s);
            HudAdd(Journey, hudChinese ? "乘车路线" : "Itinerary", hudJourney, 14, s);
        }
        else if (!String.IsNullOrEmpty(hudLine))
        {
            HudAdd(Route, null, hudLine, 16, s);
            HudAdd(Stop, hudOnboard ? (hudChinese ? "目的站" : "Get off") : hudChinese ? "下一站" : "Next", hudStop, 16, s);
            HudAdd(Riders | Capacity, Show(Riders) ? (hudChinese ? "乘客" : "On board") :
                (hudChinese ? "容量" : "Capacity"), hudLoad, 15, s);
            HudAdd(Condition, hudOnboard ? (hudChinese ? "前往" : "Heading to") : hudChinese ? "车况" : "Condition", hudCondition, 15, s);
        }
        if (!hudCitizen) HudAdd(Shortcuts, null, hudChinese ?
            (motionFree ? "Ctrl+F  环视 开    Home  复位    Esc  退出" : "Ctrl+F  环视 关    Home  复位    Esc  退出") :
            (motionFree ? "Ctrl+F  Look on    Home  Reset    Esc  Exit" : "Ctrl+F  Look off    Home  Reset    Esc  Exit"), 12, s);
        if (hudGroupCount == 0) return 0;
        float available = Screen.width - 24*s;
        float total = 24*s, flexible = 0;
        for (int i = 0; i < hudGroupCount; i++)
        {
            HudGroup g = hudGroups[i];
            float next = total + (i == 0 ? 0 : 20*s) + g.width + g.labelWidth;
            if (i > 0 && g.field == Shortcuts && next > available) { hudGroupCount--; break; }
            total = next;
            flexible += g.width - g.minimum;
        }
        // Fit a short trip as a whole before ellipsizing names. Long custom
        // text still gives up width first to keep the small labels legible.
        if (hudCitizen && total > available && total <= available * 1.23f) return total;
        if (total > available && flexible > 0)
        {
            float shrink = Mathf.Clamp01((total - available) / flexible);
            for (int i = 0; i < hudGroupCount; i++)
            {
                HudGroup g = hudGroups[i];
                if (g.minimum >= g.width) continue;
                float width = g.width - (g.width - g.minimum)*shrink;
                if (g.field == Stop && hudStopNumbered || g.field == Route)
                    g.value = HudCompact(g.value);
                if (HudMeasure(g.value, g.size) > width)
                {
                    int lo = 0, hi = Math.Min(g.value.Length, 256);
                    while (lo < hi)
                    {
                        int mid = (lo + hi + 1) / 2;
                        if (HudMeasure(g.value.Substring(0, mid) + "…", g.size) <= width) lo = mid;
                        else hi = mid - 1;
                    }
                    if (lo > 0 && Char.IsHighSurrogate(g.value[lo - 1])) lo--;
                    g.value = g.value.Substring(0, lo) + "…";
                }
                total -= g.width;
                g.width = HudMeasure(g.value, g.size);
                total += g.width;
            }
        }
        return total;
    }

    private static void HudRule(float x, float y, float width, float s, Color tint)
    {
        GUI.color = tint;
        GUI.DrawTexture(new Rect(Mathf.Round(x), Mathf.Round(y + 12*s),
                                 Mathf.Max(1, Mathf.Round(width*s)), Mathf.Round(18*s)), hudPixel);
        GUI.color = Color.white;
    }

    public static void DrawHud(CameraController owner)
    {
        if (hudOwner == null || !HudEnabled() || owner != hudOwner || (uint)(Time.frameCount - hudFrame) > 1u ||
            Event.current == null || Event.current.type != EventType.Repaint || Screen.width < 1) return;
        Color previous = GUI.color;
        try
        {
            GUI.color = Color.white;
            if (hudPanel == null) HudStyles();
            if (hudLayoutDirty || hudScreenWidth != Screen.width || motionFree != hudLayoutLook)
            {
                hudScreenWidth = Screen.width;
                hudLayoutLook = motionFree;
                hudLayoutDirty = false;
                hudLayoutScale = hudScale;
                hudWidth = HudLayout(hudLayoutScale);
                for (int n = 0; n < 3 && hudWidth > Screen.width - 16*hudLayoutScale; n++)
                {
                    hudLayoutScale *= Screen.width / (hudWidth + 28*hudLayoutScale);
                    hudWidth = HudLayout(hudLayoutScale);
                }
            }
            if (hudGroupCount == 0) return;
            float s = hudLayoutScale;
            float h = 42*s, x = (Screen.width - hudWidth)/2, y = Screen.height - h - 10*s;
            Color cyan = new Color(0.42f, 0.9f, 1f);
            Color soft = new Color(0.73f, 0.84f, 0.91f);
            GUI.Label(new Rect(x, y, hudWidth, h), "", hudPanel);
            x += 12*s;
            hudLatinInk = hudOtherInk = false;
            for (int i = 0; i < hudGroupCount; i++)
            {
                HudGroup g = hudGroups[i];
                if (i > 0)
                {
                    HudRule(x + 9*s, y, 1, s, new Color(0.65f, 0.84f, 0.94f, 0.36f));
                    x += 20*s;
                }
                if (g.field == Route) HudRule(x, y, 6, s, hudAccent);
                bool speed = g.field == Speed;
                if (g.label != null)
                    HudInk(new Rect(x + (speed ? g.width + 6*s : 0), y + (speed ? 3*s : 0),
                        g.labelWidth - 6*s, h), 13*s, g.label, g.field == Stop ? cyan : soft);
                HudInk(new Rect(x + (speed ? 0 : g.labelWidth), y, g.width, h),
                    g.size, g.value, speed ? cyan : g.field == Shortcuts ? soft : Color.white);
                x += g.width + g.labelWidth;
            }
            hudDrawFrame = Time.frameCount;
        }
        catch (Exception error) { Debug.LogWarning("Cimod POV HUD: " + error); HudExit(); }
        finally { GUI.color = previous; }
    }
}
