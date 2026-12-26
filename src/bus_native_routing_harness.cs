using System;
using CIM2.Bus;
using S = PathManager.Segment;

public class PathManager { public class Segment {} }
public class LineData
{
    public bool Managed;
    public class Vehicle
    {
        public LineData Line;
        public bool Legacy;
    }
}
public class CitizenData { public LineData.Vehicle m_currentTransport; }
public class TransportPathSegment : S
{
    public LineData m_line;
    public int m_stopIndex;
}

namespace CIM2.Bus
{
    public static class BusDualDispatch
    {
        internal static bool NeedsBoundaryCheck(LineData a,LineData b)
        {
            return (a!=null && a.Managed) || (b!=null && b.Managed);
        }
        public static bool IsContinuationAllowed(LineData line, int from, int to)
        {
            return line == null || !line.Managed ||
                (from > 0 && to > 0 && from < 9 && to < 9 && from != 3 && to != 3 && (from < 3) == (to < 3));
        }

        public static bool IsPassengerStop(LineData line, int stop)
        {
            return line == null || !line.Managed || (stop > 0 && stop < 9 && stop != 3 && stop != 5);
        }

        public static bool IsLegacyTrip(LineData line, LineData.Vehicle trip)
        {
            return trip != null && trip.Line == line && trip.Legacy;
        }
    }
}

internal static class BusNativeRoutingHarness
{
    private static void Equal(bool expected, bool value, string label)
    {
        if (value != expected)
            throw new Exception(label + ": expected " + expected + ", got " + value);
    }

    private static TransportPathSegment At(LineData line, int index)
    {
        return new TransportPathSegment { m_line = line, m_stopIndex = index };
    }

    public static int Main()
    {
        try
        {
            LineData dual = new LineData { Managed = true };
            LineData ordinary = new LineData();
            S road = new S();
            Equal(true, BusNativeRouting.CanBoard(At(dual, 1)), "passenger can board before final commercial stop");
            Equal(true, BusNativeRouting.CanAlight(At(dual, 1)), "passenger can reach final commercial stop");
            Equal(false, BusNativeRouting.CanBoard(At(dual, 2)), "approach to secondary garage is out of service");
            Equal(false, BusNativeRouting.CanAlight(At(dual, 2)), "passenger cannot alight in secondary garage");
            Equal(false, BusNativeRouting.CanBoard(At(dual, 3)), "exit from secondary garage is empty");
            Equal(false, BusNativeRouting.CanBoard(At(dual, 0)), "exit from main garage is empty");
            Equal(false, BusNativeRouting.CanAlight(At(dual, 8)), "approach to main garage is empty");
            Equal(true, BusNativeRouting.CanTraverse(At(dual, 4), At(dual, 5)), "vehicle may pass third garage");
            Equal(false, BusNativeRouting.CanAlight(At(dual, 4)), "third garage is not an alighting point");
            Equal(false, BusNativeRouting.CanBoard(At(dual, 5)), "third garage is not a boarding point");
            Equal(false, BusNativeRouting.CanTraverse(At(dual, 4), road), "cannot walk from third garage");
            Equal(false, BusNativeRouting.CanTraverse(road, At(dual, 5)), "cannot walk to third garage");
            Equal(false, BusNativeRouting.CanTraverse(At(dual, 1), At(dual, 4)), "adjacency cannot skip the secondary garage");
            Equal(true, BusNativeRouting.CanTraverse(At(dual, 1), At(ordinary, 0)), "transfer at the last public stop remains possible");
            Equal(true, BusNativeRouting.CanTraverse(road, road), "native road navigation unaffected");
            Equal(true, BusNativeRouting.CanContinue(null, At(dual, 4), At(dual, 5)), "existing onboard plan can pass third garage");
            Equal(false, BusNativeRouting.CanContinue(null, At(dual, 1), At(dual, 4)), "existing onboard plan cannot cross secondary garage");
            Equal(true, BusNativeRouting.CanContinue(null, At(ordinary, 1), At(ordinary, 4)), "ordinary same-line native ride retained");
            CitizenData passenger = new CitizenData { m_currentTransport = new LineData.Vehicle { Line = dual, Legacy = true } };
            Equal(true, BusNativeRouting.CanContinue(passenger, At(dual, 4), At(dual, 5)),
                "legacy trips still serve valid consecutive slots within one direction");
            Equal(false, BusNativeRouting.CanContinue(passenger, At(dual, 2), At(dual, 3)),
                "legacy passengers must leave at the last public stop before the secondary garage");
            Equal(false, BusNativeRouting.CanTraverse(At(dual, 2), At(dual, 3)),
                "a marked legacy vehicle cannot unlock a new cross-depot path");
            passenger.m_currentTransport.Line = ordinary;
            Equal(false, BusNativeRouting.CanContinue(passenger, At(dual, 2), At(dual, 3)), "another line's legacy trip is irrelevant");
            passenger.m_currentTransport.Line = dual;
            passenger.m_currentTransport.Legacy = false;
            Equal(false, BusNativeRouting.CanContinue(passenger, At(dual, 2), At(dual, 3)), "a new trip may not carry into the terminal");
            Console.WriteLine("Native bus routing fixtures passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
