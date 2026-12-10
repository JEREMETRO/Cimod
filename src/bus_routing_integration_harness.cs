using System;
using System.Collections;
using S = PathManager.Segment;

namespace CIM2.Bus
{
    public static class BusDualDispatch
    {
        public static bool HasRoutingSchedule(LineData line)
        {
            return line != null && line.m_objectID == 999;
        }

        public static bool TryNextBoard(LineData line, int index, long arrival, int gap, int buffer, out long departure)
        {
            departure = -1;
            if (line == null || line.m_objectID != 999)
                return false;
            if (arrival >= 0 && IsPassengerStop(line, index))
                departure = arrival + (gap < 0 ? 12 : 26);
            return true;
        }

        public static bool IsContinuationAllowed(LineData line, int from, int to)
        {
            if (line == null || line.m_objectID != 999)
                return true;
            return from > 0 && to > 0 && from < 8 && to < 8 && from != 3 && to != 3 && (from < 3) == (to < 3);
        }

        public static bool IsPassengerStop(LineData line, int index)
        {
            return line == null || line.m_objectID != 999 || (index > 0 && index < 8 && index != 3 && index != 5);
        }

#if STAGE_TIMING
        public static bool TryVehicleDeparture(LineData line, int index, LineData.Vehicle vehicle, long now, out long departure)
        {
            departure = line.m_objectID == 999 && vehicle != null ? now + 83 : -1;
            return line.m_objectID == 999;
        }
#endif
    }
}

#if STAGE_TIMING
public static partial class CIM2StageTransit
#else
public static partial class CIM2ArrivalMargin
#endif
{
    private sealed class BusRoutingPoint : IStopData
    {
        public bool CanStopHere() { return true; }
        public int GetQuality() { return 100; }
    }

    private static void RoutingEqual<T>(T expected, T found, string reason)
    {
        if (!object.Equals(expected, found))
            throw new Exception(reason + ": expected " + expected + ", got " + found);
    }

    public static int Main()
    {
        try
        {
            GameState game = new GameState { m_frameTimeSpan = 1, m_citizenSpeed = 100 };
            LineData line = new LineData { m_gameState = game, m_objectID = 999, m_active = true, m_complete = true,
                m_stops = new LineData.Stop[8] };
            for (int index = 0; index < line.m_stops.Length; ++index)
                line.m_stops[index] = new LineData.Stop {
                    m_stop = new BusRoutingPoint(), m_timeOffset = index * 200,
                    m_segment = new TransportPathSegment { m_line = line, m_stopIndex = index }
                };
            line.m_stops[1].m_segment.m_connectedFrom = new S[0];
            line.m_stops[5].m_segment.m_connectedFrom = new S[] { line.m_stops[4].m_segment };
            line.m_stops[6].m_segment.m_connectedFrom = new S[] { line.m_stops[5].m_segment };
            long now = 10000;
            RoutingEqual(10012L, TimingBoard(line, 4, now, false, 180, 45), "upper board uses independent calendar without native projection");
            RoutingEqual(10026L, TimingBoard(line, 4, now, true, 180, 45), "service options forwarded");
            RoutingEqual(-1L, TimingBoard(line, 3, now, true, 180, 45), "depot does not fall back to native projection");

            S[] beforeDepot = { line.m_stops[1].m_segment };
            RoutingEqual(10212L, TimingArrival(beforeDepot, 0, 0, line, 1, game, now, -1, false, 180, 45),
                "last passenger stop before depot remains reachable");
            S[] toDepot = { line.m_stops[2].m_segment };
            RoutingEqual(-1L, TimingArrival(toDepot, 0, 0, line, 2, game, now, -1, false, 180, 45),
                "empty approach to the depot is ineligible");
            S[] throughExtraDepot = { line.m_stops[4].m_segment, line.m_stops[5].m_segment };
            RoutingEqual(10412L, TimingArrival(throughExtraDepot, 0, 0, line, 4, game, now, -1, false, 180, 45),
                "third depot can be passed in the same vehicle");
            line.m_stops[1].m_pathDirty = true;
            RoutingEqual(10412L, TimingArrival(throughExtraDepot, 0, 0, line, 4, game, now, -1, false, 180, 45),
                "upper offset readiness does not inherit the down path");
#if STAGE_TIMING
            RoutingEqual(10083L, VehicleDeparture(line, 4, new LineData.Vehicle(), now), "live vehicle uses its direction");
#else
            var action = new PathManager.PathFindAction();
            RoutingEqual(false, SegmentAllowed(action, line.m_stops[2].m_segment), "native search removes depot approach without a window snapshot");
            RoutingEqual(false, SegmentAllowed(action, line.m_stops[3].m_segment), "native search removes depot exit without a window snapshot");
            RoutingEqual(true, SegmentAllowed(action, line.m_stops[5].m_segment), "third depot is retained in transport graph");
            RoutingEqual(false, Allowed(null, null, line.m_stops[5].m_segment),
                "native search cannot board at the extra depot");
            RoutingEqual(false, Allowed(null, line.m_stops[4].m_segment, null),
                "native search cannot alight at the extra depot");
            RoutingEqual(false, Allowed(null, line.m_stops[2].m_segment, line.m_stops[3].m_segment),
                "riders cannot stay aboard across the terminal");
            RoutingEqual(true, Allowed(null, line.m_stops[1].m_segment, line.m_stops[4].m_segment),
                "separate passenger platforms may be linked by a transfer");
            RoutingEqual(true, Allowed(null, throughExtraDepot[0], throughExtraDepot[1]),
                "an uninterrupted ride can pass the extra depot");
            RoutingEqual(10026L, TimedBoard(TimedLine(new Hashtable(), line), 4, now, 180, 45),
                "timed search does not read the downward projection");
#endif
            Console.WriteLine("Bus routing integration fixtures passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
