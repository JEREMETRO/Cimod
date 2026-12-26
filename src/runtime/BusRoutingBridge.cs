using System;
using System.IO;

#if STAGE_TIMING
public static partial class CIM2StageTransit
#else
public static partial class CIM2ArrivalMargin
#endif
{
    private delegate bool BusScheduleQuery(LineData line);
    private delegate bool BusBoardQuery(LineData line, int stopIndex, long arrival, int gap, int buffer, out long departure);
    private delegate bool BusContinuationQuery(LineData line, int fromStop, int toStop);
    private delegate bool BusStopQuery(LineData line, int stopIndex);
#if STAGE_TIMING
    private delegate bool BusVehicleQuery(LineData line, int stopIndex, LineData.Vehicle vehicle, long now, out long departure);
#endif

    private static class BusBridgeBindings
    {
        internal static readonly BusScheduleQuery Schedule;
        internal static readonly BusBoardQuery Board;
        internal static readonly BusContinuationQuery Continuation;
        internal static readonly BusStopQuery PassengerStop;
#if STAGE_TIMING
        internal static readonly BusVehicleQuery VehicleDeparture;
#endif

        // The CLR serializes first access across simulation and search threads.
        // A missing provider remains cached without scanning assemblies again.
        static BusBridgeBindings()
        {
            try
            {
                Type provider = typeof(LineData).Assembly.GetType("CIM2.Bus.BusDualDispatch", false);
                if (provider == null)
                    return;
                BusScheduleQuery schedule = (BusScheduleQuery)Delegate.CreateDelegate(typeof(BusScheduleQuery),
                    provider, "HasRoutingSchedule", false, false);
                BusBoardQuery board = (BusBoardQuery)Delegate.CreateDelegate(typeof(BusBoardQuery),
                    provider, "TryNextBoard", false, false);
                BusContinuationQuery continuation = (BusContinuationQuery)Delegate.CreateDelegate(typeof(BusContinuationQuery),
                    provider, "IsContinuationAllowed", false, false);
                BusStopQuery passengerStop = (BusStopQuery)Delegate.CreateDelegate(typeof(BusStopQuery),
                    provider, "IsPassengerStop", false, false);
#if STAGE_TIMING
                BusVehicleQuery vehicle = (BusVehicleQuery)Delegate.CreateDelegate(typeof(BusVehicleQuery),
                    provider, "TryVehicleDeparture", false, false);
                if (schedule == null || board == null || continuation == null || passengerStop == null || vehicle == null)
#else
                if (schedule == null || board == null || continuation == null || passengerStop == null)
#endif
                {
                    ReportBindingFailure("The installed provider does not expose all expected routing methods.");
                    return;
                }
                Schedule = schedule;
                Board = board;
                Continuation = continuation;
                PassengerStop = passengerStop;
#if STAGE_TIMING
                VehicleDeparture = vehicle;
#endif
            }
            catch (Exception error)
            {
                if (!(error is TypeLoadException || error is FileNotFoundException || error is FileLoadException
                    || error is BadImageFormatException || error is MemberAccessException || error is ArgumentException))
                    throw;
                ReportBindingFailure(error.Message);
            }
        }

        private static void ReportBindingFailure(string reason)
        {
            try
            {
                Console.Error.WriteLine("CIM2_BUS_ROUTING_BIND: " + reason);
            }
            catch (IOException)
            {
                // A closed diagnostic stream must not disable native routing.
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private static bool BusTryNextBoard(LineData line, int stopIndex, long arrival, int gap, int buffer, out long departure)
    {
        BusBoardQuery query = BusBridgeBindings.Board;
        if (query != null)
            return query(line, stopIndex, arrival, gap, buffer, out departure);
        departure = -1;
        return false;
    }

    private static bool BusContinuationAllowed(LineData line, int fromStop, int toStop)
    {
        BusContinuationQuery query = BusBridgeBindings.Continuation;
        return query == null || query(line, fromStop, toStop);
    }

    private static bool BusPassengerStopAllowed(LineData line, int stopIndex)
    {
        BusStopQuery query = BusBridgeBindings.PassengerStop;
        return query == null || query(line, stopIndex);
    }

    private static bool BusHasRoutingSchedule(LineData line)
    {
        BusScheduleQuery query = BusBridgeBindings.Schedule;
        return line != null && query != null && query(line);
    }

    private static bool BusRoutingAvailable()
    {
        return BusBridgeBindings.Board != null && BusBridgeBindings.Schedule != null;
    }

#if STAGE_TIMING
    private static bool BusTryVehicleDeparture(LineData line, int stopIndex, LineData.Vehicle vehicle, long now,
        out long departure)
    {
        BusVehicleQuery query = BusBridgeBindings.VehicleDeparture;
        if (query != null)
            return query(line, stopIndex, vehicle, now, out departure);
        departure = -1;
        return false;
    }
#endif
}

