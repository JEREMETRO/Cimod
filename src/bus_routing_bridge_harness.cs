using System;
using System.IO;
using System.Threading;

public class LineData
{
    public int Mode;
#if STAGE_TIMING
    public class Vehicle
    {
        public int Marker;
    }
#endif
}

#if GOOD_CORE || BROKEN_CORE
namespace CIM2.Bus
{
    public static class BusDualDispatch
    {
        public static bool TryNextBoard(LineData line, int stop, long arrival, int gap, int buffer, out long departure)
        {
            if (line.Mode == 3)
                throw new InvalidOperationException("fixture routing fault");
            departure = line.Mode == 1 ? arrival + stop * 1000 + gap * 100 + buffer : -1;
            return line.Mode != 0;
        }

#if GOOD_CORE
        public static bool IsContinuationAllowed(LineData line, int from, int to)
        {
            return line.Mode == 0 || from != 4 || to != 5;
        }

        public static bool IsPassengerStop(LineData line, int index)
        {
            return line.Mode == 0 || index != 5;
        }
#endif

#if STAGE_TIMING
        public static bool TryVehicleDeparture(LineData line, int stop, LineData.Vehicle vehicle, long now, out long departure)
        {
            departure = line.Mode == 1 ? now + stop + vehicle.Marker : -1;
            return line.Mode != 0;
        }
#endif
    }
}
#endif

#if STAGE_TIMING
public static partial class CIM2StageTransit
#else
public static partial class CIM2ArrivalMargin
#endif
{
    private static void Equal<T>(T expected, T actual, string label)
    {
        if (!object.Equals(expected, actual))
            throw new Exception(label + ": expected " + expected + ", got " + actual);
    }

#if GOOD_CORE
    private static void VerifyBoundProvider()
    {
        long departure;
        LineData ordinary = new LineData { Mode = 0 };
        LineData managed = new LineData { Mode = 1 };
        LineData closed = new LineData { Mode = 2 };
        Equal(false, BusTryNextBoard(ordinary, 2, 7000, 3, 4, out departure), "unmanaged line uses native prediction");
        Equal(-1L, departure, "unmanaged line has no override");
        Equal(true, BusTryNextBoard(managed, 2, 7000, 3, 4, out departure), "managed line is handled");
        Equal(9304L, departure, "managed board query preserves all arguments");
        Equal(true, BusTryNextBoard(closed, 2, 7000, 3, 4, out departure), "managed line with no departure is still handled");
        Equal(-1L, departure, "no managed departure");
        Equal(false, BusContinuationAllowed(managed, 4, 5), "managed garage stops continuity");
        Equal(true, BusContinuationAllowed(managed, 3, 4), "ordinary managed edge can continue");
        Equal(true, BusContinuationAllowed(ordinary, 4, 5), "unmanaged line retains continuity");
        Equal(false, BusPassengerStopAllowed(managed, 5), "nonpassenger stop is exposed independently of ride geometry");
#if STAGE_TIMING
        LineData.Vehicle vehicle = new LineData.Vehicle { Marker = 92 };
        Equal(true, BusTryVehicleDeparture(managed, 4, vehicle, 800, out departure), "managed live vehicle handled");
        Equal(896L, departure, "live query preserves stop, vehicle and time");
        Equal(true, BusTryVehicleDeparture(closed, 4, vehicle, 800, out departure), "managed vehicle without time is handled");
        Equal(-1L, departure, "managed vehicle cannot board");
        Equal(false, BusTryVehicleDeparture(ordinary, 4, vehicle, 800, out departure), "unmanaged vehicle uses native time");
#endif
        bool faultPropagated = false;
        try
        {
            BusTryNextBoard(new LineData { Mode = 3 }, 4, 7000, 3, 4, out departure);
        }
        catch (InvalidOperationException error)
        {
            Equal("fixture routing fault", error.Message, "original core fault");
            faultPropagated = true;
        }
        Equal(true, faultPropagated, "a core runtime failure must not look like a missing departure");
        Equal(true, BusTryNextBoard(managed, 2, 7000, 3, 4, out departure), "runtime failure does not disable binding");
    }
#else
    private static void VerifyNativeFallback()
    {
        Exception[] failures = new Exception[8];
        Thread[] workers = new Thread[failures.Length];
        for (int index = 0; index < workers.Length; ++index)
        {
            int slot = index;
            workers[index] = new Thread(delegate()
            {
                try
                {
                    LineData line = new LineData { Mode = 1 };
                    long departure;
                    for (int repeat = 0; repeat < 30; ++repeat)
                    {
                        Equal(false, BusTryNextBoard(line, 4, 7000, 3, 4, out departure), "optional fallback");
                        Equal(-1L, departure, "unspecified native board time");
                        Equal(true, BusContinuationAllowed(line, 4, 5), "native continuation remains allowed");
#if STAGE_TIMING
                        Equal(false, BusTryVehicleDeparture(line, 4, new LineData.Vehicle(), 800, out departure),
                            "native vehicle fallback");
                        Equal(-1L, departure, "unspecified native vehicle time");
#endif
                    }
                }
                catch (Exception error)
                {
                    failures[slot] = error;
                }
            });
            workers[index].Start();
        }
        foreach (Thread worker in workers)
            worker.Join();
        foreach (Exception error in failures)
            if (error != null)
                throw error;
    }
#endif

    public static int Main()
    {
        TextWriter previousError = Console.Error;
        StringWriter diagnostics = new StringWriter();
        Console.SetError(diagnostics);
        try
        {
#if GOOD_CORE
            VerifyBoundProvider();
#else
            VerifyNativeFallback();
#endif
            string[] lines = diagnostics.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
#if BROKEN_CORE
            Equal(1, lines.Length, "invalid provider binding is diagnosed once across all callers");
            Equal(true, lines[0].IndexOf("CIM2_BUS_ROUTING_BIND") >= 0, "binding diagnostic identifier");
#else
            Equal(0, lines.Length, "normal bridge requests do not produce diagnostics");
#endif
            Console.WriteLine("Bus routing bridge fixtures passed.");
            return 0;
        }
        catch (Exception error)
        {
            previousError.WriteLine(error);
            return 1;
        }
        finally
        {
            Console.SetError(previousError);
        }
    }
}
