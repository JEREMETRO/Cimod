using System;

public static partial class CIM2PovCameraV1
{
    private static bool hudCitizen, hudOnboard;
    private static string hudOrigin, hudDestination, hudMode, hudJourney;

    private static string HudPlace(BuildingData building)
    {
        try { return building == null ? "—" : building.GetName() ?? "—"; }
        catch (Exception) { return "—"; }
    }

    private static string HudLeg(LineData line)
    {
        string id = line.m_type == null ? "" : line.m_type.m_id;
        string zh, en;
        if (id == "bus") { zh = "公交"; en = "Bus"; }
        else if (id == "tram") { zh = "有轨电车"; en = "Tram"; }
        else if (id == "trolley" || id == "trolleybus") { zh = "无轨电车"; en = "Trolley"; }
        else if (id == "metro" || id == "subway") { zh = "地铁"; en = "Metro"; }
        else if (id == "monorail") { zh = "单轨"; en = "Monorail"; }
        else if (id == "waterbus" || id == "ferry" || id == "ship") { zh = "水上巴士"; en = "Water bus"; }
        else return line.GetName() ?? "—";
        string raw = (line.m_name ?? "").Trim();
        string candidate = raw.StartsWith(zh, StringComparison.Ordinal) ? raw.Substring(zh.Length).Trim() :
            raw.StartsWith(en, StringComparison.OrdinalIgnoreCase) ? raw.Substring(en.Length).Trim() : raw;
        string name = HudBusName(line.m_number, hudNumbered.IsMatch(candidate) ? candidate : raw);
        System.Text.RegularExpressions.Match number = hudNumbered.Match(name);
        if (number.Success)
        {
            string code = number.Groups[1].Value + number.Groups[2].Value;
            if (!hudChinese) name = code;
            else if (number.Groups[2].Length == 0 && (zh == "地铁" || zh == "单轨")) name = code + "号线";
        }
        string mode = hudChinese ? zh : en + " ";
        return name.StartsWith(mode, StringComparison.Ordinal) ? name : mode + name;
    }

    // TickWalkTransport groups increasing stop indices on one line into a ride.
    // A wrap, transfer or walk between vehicles starts a separate leg.
    private static string HudItinerary(PathManager.Segment[] path)
    {
        if (path == null) return null;
        TransportPathSegment previous = null;
        int legs = 0;
        string result = null;
        for (int i = 0; i < path.Length; i++)
        {
            TransportPathSegment segment = path[i] as TransportPathSegment;
            if (segment != null && segment.m_line != null && (previous == null ||
                previous.m_line != segment.m_line || previous.m_stopIndex > segment.m_stopIndex))
            {
                if (++legs > 3) return result + "…";
                string name = HudLeg(segment.m_line);
                result = legs == 1 ? name : result + " - " + name;
            }
            previous = segment;
        }
        return result;
    }

    private static void HudStreet(CitizenData citizen)
    {
        if (Show(Origin)) hudOrigin = HudPlace(citizen.m_sourceLocation);
        if (Show(Destination)) hudDestination = HudPlace(citizen.m_targetLocation);
        CitizenData.Status status = citizen.m_status;
        bool transit = status == CitizenData.Status.WalkTransport || status == CitizenData.Status.InitTransport;
        bool driving = status == CitizenData.Status.WalkDriving || status == CitizenData.Status.InitDriving ||
                       status == CitizenData.Status.Driving;
        hudMode = transit ? (hudChinese ? "公共交通" : "Transit") :
                  driving ? (hudChinese ? "驾车" : "Car") : (hudChinese ? "步行" : "Walk");
        if (Show(Journey) && transit && citizen.m_transportPath != null)
            hudJourney = HudItinerary(citizen.m_transportPath.m_path);
    }

    // At boarding the simulation has advanced the cursor to the end of this
    // ride. TickTransport uses the successor of the last traversed segment.
    private static int HudAlight(CitizenData citizen, LineData line)
    {
        PathManager.Segment[] path = citizen.m_transportPath == null ? null : citizen.m_transportPath.m_path;
        int cursor = citizen.m_transportIndex;
        if (path == null || cursor <= 0 || cursor > path.Length || line.m_stops == null) return -1;
        TransportPathSegment last = path[cursor - 1] as TransportPathSegment;
        if (last == null || last.m_line != line || last.m_stopIndex < 0 || last.m_stopIndex >= line.m_stops.Length)
            return -1;
        return (last.m_stopIndex + 1) % line.m_stops.Length;
    }
}
