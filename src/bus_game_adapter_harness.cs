using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using CIM2.Bus;

internal static class BusGameAdapterHarness
{
    private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private const long Minute = Calendar.TicksPerMinute;

    private static T Blank<T>() where T : class
    {
        return (T)FormatterServices.GetUninitializedObject(typeof(T));
    }

    private sealed class City
    {
        internal readonly GameState State = Blank<GameState>();
        internal readonly LineData Line = new LineData();

        internal City(bool dual) : this(dual, "bus") { }

        internal City(bool dual, string mode)
        {
            State.m_simulationTime = new DateTime(2026, 12, 1, 06, 0, 0);
            State.m_lastMapName = "adapter-fixture-map";
            State.m_transportManager = Blank<TransportManager>();
            State.m_transportManager.m_firstLine = Line;
            CompanyData owner = Blank<CompanyData>();
            VehicleTypeObject type = Blank<VehicleTypeObject>();
            type.m_id = mode;
            DepotData main = Depot(100, owner, type);
            DepotData second = Depot(200, owner, type);
            DepotData third = Depot(300, owner, type);
            StopData firstStop = Blank<StopData>();
            firstStop.m_objectID = 101;
            StopData returning = Blank<StopData>();
            returning.m_objectID = 201;
            Line.m_objectID = 500;
            Line.m_complete = true;
            Line.m_owner = owner;
            Line.m_type = type;
            Line.m_gameState = State;
            Line.m_depot = main;
            Line.m_stops = dual ? new[] { Stop(main), Stop(firstStop), Stop(second), Stop(third), Stop(returning), Stop(main) }
                : new[] { Stop(main), Stop(firstStop), Stop(returning), Stop(main) };
            Line.m_timeTables = BusGameAdapter.ToNativeTables(new[]
            {
                new LegacyTimetable(2, 360 * Minute, 380 * Minute, 10 * Minute, 1, 0, new[] { 360 * Minute, 370 * Minute, 380 * Minute }),
                new LegacyTimetable(32, 420 * Minute, 420 * Minute, 10 * Minute, 2, 0, new[] { 420 * Minute })
            });
        }

        private DepotData Depot(uint id, CompanyData owner, VehicleTypeObject type)
        {
            DepotData depot = Blank<DepotData>();
            depot.m_objectID = id;
            depot.m_gameState = State;
            depot.m_owner = owner;
            DepotObject prefab = Blank<DepotObject>();
            prefab.m_type = type;
            depot.m_prefabObject = prefab;
            return depot;
        }

        private LineData.Stop Stop(IStopData stop)
        {
            var entry = new LineData.Stop();
            entry.m_line = Line;
            entry.m_stop = stop;
            return entry;
        }
    }

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    private static object Call(string name, params object[] arguments)
    {
        return typeof(BusGameAdapter).GetMethod(name, PrivateStatic).Invoke(null, arguments);
    }

    private static Departure[] Departures(LineData line, Direction direction, int day)
    {
        return Calendar.ExpandDay(BusDualDispatch.GetSchedule(line, direction, day));
    }

    private static void CheckNativeTransfers()
    {
        var source = new LegacyTimetable(2, 60 * Minute, 79 * Minute, 10 * Minute, 3, 19,
            new[] { 60 * Minute, 70 * Minute, 79 * Minute });
        LineData.TimeTable[] native = BusGameAdapter.ToNativeTables(new[] { source });
        Check(native[0].m_rows[2].m_departure == 79 * Minute, "Original rows were regenerated during conversion.");
        LegacyTimetable[] original = BusGameAdapter.ToLegacyTables(native);
        Check(original[0].TrainConfiguration == 19 && original[0].PreferSize == 3,
            "Original native preferences were lost.");
        DaySchedule[] down;
        DaySchedule[] up;
        BusGameAdapter.ImportWeeks(original, true, true, out down, out up);
        Check(Calendar.ExpandDay(down[1])[2].Ticks == 79 * Minute && Calendar.ValidateOperatingDay(down[1], up[1]).IsBalanced,
            "Legacy editor's exact times or paired trips were lost.");
        LegacyTimetable[] mixed = {
            new LegacyTimetable(2, 360 * Minute, 380 * Minute, 10 * Minute, 1, 0,
                new[] { 360 * Minute, 370 * Minute, 380 * Minute }),
            new LegacyTimetable(2, 365 * Minute, 375 * Minute, 10 * Minute, 3, 0,
                new[] { 365 * Minute, 375 * Minute }) };
        BusGameAdapter.ImportWeeks(mixed, true, false, out down, out up);
        foreach (Departure departure in Calendar.ExpandDay(down[1]))
            Check(departure.PreferSize == 3, "New timetable conversion did not use the largest source vehicle preference.");
        BusGameAdapter.ImportWeeks(mixed, true, true, out down, out up);
        Check(Calendar.ExpandDay(down[1])[0].PreferSize == 1 && Calendar.ExpandDay(down[1])[1].PreferSize == 3,
            "The original timetable mode lost its individual vehicle preferences.");
    }

    private static void PutRoadTrips(LineData line)
    {
        line.m_vehicles=new LineData.Vehicle[2];
        for(int i=0;i<2;i++)
        {
            var bus=Blank<DepotData.Vehicle>();
            bus.m_depot=line.m_depot;bus.m_id=20+i;bus.m_entryTime=-1;
            var trip=Blank<LineData.Vehicle>();
            trip.m_depotVehicle=bus;trip.m_vehicle=Blank<VehicleData>();trip.m_line=line;
            trip.m_departure=line.m_gameState.m_simulationTime.Ticks-(10+i)*Minute;
            bus.m_lineVehicle=trip;line.m_vehicles[i]=trip;
        }
    }

    private static void CheckProjectedSave()
    {
        var city = new City(true);
        PutRoadTrips(city.Line);
        BusGameAdapter.EnsureRegistered(city.Line);
        BusDualDispatch.RestoreLegacyTrips(city.Line,new int[]{20},new long[]{city.Line.m_vehicles[0].m_departure});
        Check(BusDualDispatch.SecondaryIndex(city.Line) == 2, "The third depot replaced the first secondary depot.");
        Check(Departures(city.Line, Direction.Down, 1).Length == Departures(city.Line, Direction.Up, 1).Length,
            "Automatic registration did not seed both directions.");
        DaySchedule monday = BusDualDispatch.GetSchedule(city.Line, Direction.Down, 1);
        BusGameAdapter.EnsureRegistered(city.Line);
        Check(Object.ReferenceEquals(monday, BusDualDispatch.GetSchedule(city.Line, Direction.Down, 1)),
            "An unchanged native line rebuilt its weekly schedule on the next tick.");

        DaySchedule[] down = BusGameAdapter.ReadRegisteredWeek(city.Line, Direction.Down);
        DaySchedule[] up = BusGameAdapter.ReadRegisteredWeek(city.Line, Direction.Up);
        up[5] = new DaySchedule(Direction.Up, 5, new[] { new ServicePeriod(429, 429, 1, 3, 0) });
        string serviceError;
        Check(BusDualDispatch.TryRegister(city.Line, down, up, out serviceError), serviceError);
        long cursor = city.State.m_simulationTime.Ticks;
        BusDualDispatch.RestoreCursor(city.Line, Direction.Up, cursor, 0);
        BusDualDispatch.RestoreCursor(city.Line, Direction.Down, cursor - 3 * Minute, 0);
        long pending = new DateTime(2026, 12, 4, 7, 9, 0).Ticks;
        Check(BusDualDispatch.RestorePending(city.Line, Direction.Up, pending, 0),
            "Test pending departure was not in the active upward calendar.");
        city.Line.m_lastDeparture = cursor - 20 * Minute;
        city.Line.m_nextDeparture = cursor + 4 * Minute;

        LineData.TimeTable[] live = city.Line.m_timeTables;
        BusGameAdapter.BeginSave(city.State);
        LineData.TimeTable[] projected;
        byte[] encoded;
        try
        {
            projected = BusGameAdapter.TablesForSerialization(city.Line);
            Check(projected != live && city.Line.m_timeTables == live, "Serializing replaced the live table reference.");
            Check(BusGameAdapter.LastDepartureForSerialization(city.Line) == cursor - 3 * Minute
                && BusGameAdapter.NextDepartureForSerialization(city.Line) == -1,
                "The compatible native cursor could replay an old or off-projection departure.");
            Check(city.Line.m_lastDeparture == cursor - 20 * Minute && city.Line.m_nextDeparture == cursor + 4 * Minute,
                "Serializing changed the native live cursor.");
            bool projectedOnAnotherThread = true;
            var worker = new Thread(delegate() { projectedOnAnotherThread = BusGameAdapter.TablesForSerialization(city.Line) != live; });
            worker.Start();
            worker.Join();
            Check(!projectedOnAnotherThread, "The save projection escaped its serialization thread.");
            object context = typeof(BusGameAdapter).GetField("saveContext", PrivateStatic).GetValue(null);
            encoded = (byte[])Call("EncodeEnvelope", context);
        }
        finally { BusGameAdapter.EndSave(); }
        Check(BusGameAdapter.TablesForSerialization(city.Line) == live, "The save projection leaked after completion.");
        Check(BusGameAdapter.NextDepartureForSerialization(city.Line) == cursor + 4 * Minute,
            "Native serialization outside the save inherited the compatibility cursor.");

        using (var stream = new MemoryStream())
        {
            stream.WriteByte(17);
            SaveCarrier.Write(stream, encoded);
            stream.Position = 1;
            byte[] payload;
            string readError;
            Check(SaveCarrier.TryRead(stream, out payload, out readError) && stream.Position == 1,
                "The carrier failed to recover the wrapper or moved the native read cursor.");
            object records = Call("ReadEnvelope", payload, city.State.m_lastMapName);
            try
            {
                Call("ReadEnvelope", payload, "other map");
                throw new InvalidOperationException("An unrelated map accepted the bus schedule extension.");
            }
            catch (TargetInvocationException error)
            {
                Check(error.InnerException is InvalidDataException, "Map identity rejection used an unexpected error.");
            }

            var reopened = new City(true);
            PutRoadTrips(reopened.Line);
            reopened.Line.m_timeTables = BusGameAdapter.ToNativeTables(BusGameAdapter.ToLegacyTables(projected));
            Call("Restore", reopened.State, records);
            Check(BusDualDispatch.IsLegacyTrip(reopened.Line,reopened.Line.m_vehicles[0]) &&
                !BusDualDispatch.IsLegacyTrip(reopened.Line,reopened.Line.m_vehicles[1]),
                "A precise save must only exempt the road trip that was already finishing its native loop.");
            Check(Departures(reopened.Line, Direction.Up, 5)[0].Ticks == 429 * Minute,
                "A same-version reopen replaced the precision upward schedule with the native projection.");
            Check(BusDualDispatch.GetLastDeparture(reopened.Line, Direction.Up) == cursor,
                "The matching schedule did not recover the stored departure cursor.");
            Check(BusDualDispatch.GetPendingDeparture(reopened.Line, Direction.Up) == pending
                && BusDualDispatch.GetPendingOrdinal(reopened.Line, Direction.Up) == 0,
                "The matching schedule lost a planned trip waiting for a vehicle.");

            var changed = new City(true);
            LegacyTimetable[] compatibility = BusGameAdapter.ToLegacyTables(projected);
            var patchedLegacy = new LegacyTimetable[compatibility.Length + 1];
            Array.Copy(compatibility, patchedLegacy, compatibility.Length);
            patchedLegacy[compatibility.Length] = new LegacyTimetable(2, 420 * Minute, 420 * Minute, Minute,
                0, 0, new[] { 420 * Minute });
            changed.Line.m_timeTables = BusGameAdapter.ToNativeTables(patchedLegacy);
            Call("Restore", changed.State, records);
            Check(Departures(changed.Line, Direction.Up, 5)[0].Ticks == 429 * Minute,
                "Editing the Monday compatibility table inadvertently changed Friday.");
            Check(Departures(changed.Line, Direction.Down, 1).Length == Departures(changed.Line, Direction.Up, 1).Length,
                "A changed legacy day was not rebuilt as a balanced pair.");
            Check(BusDualDispatch.GetLastDeparture(changed.Line, Direction.Up) != cursor,
                "An edited compatibility timetable reused a stale cursor.");
            Check(BusDualDispatch.GetPendingDeparture(changed.Line, Direction.Up) == -1,
                "An edited compatibility timetable restored a stale pending trip.");
        }
    }

    private static int Main()
    {
        try
        {
            CheckNativeTransfers();
            CheckCopyDirections();
            CheckCityModeSwitch();
            CheckTransportModes();
            CheckProjectedSave();
            System.Console.WriteLine("PASS bus game adapter: native rows, automatic secondary depot, save projection, map identity, reload and per-day legacy reconciliation.");
            return 0;
        }
        catch (Exception error)
        {
            System.Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void CheckTransportModes()
    {
        foreach (string mode in new[] { "bus", "trolley", "tram", "waterbus", "metro", "monorail" })
        {
            var city = new City(false, mode);
            city.Line.m_timeTables[0].m_trainConfiguration = 3833;
            city.Line.m_timeTables[0].m_preferSize = 4;
            BusGameAdapter.EnsureWorldRegistered(city.State);
            Check(BusDualDispatch.GetSchedule(city.Line, Direction.Down, 1) != null &&
                BusDualDispatch.GetSchedule(city.Line, Direction.Up, 1) == null &&
                !BusDualDispatch.TryTickSpawning(city.Line), mode + " did not register with native single-depot spawning.");
            Check(Departures(city.Line, Direction.Down, 1)[1].TrainConfiguration == 3833,
                mode + " lost its timetable's configuration during automatic import.");
            object loaded;
            LineData.TimeTable[] projection;
            BusGameAdapter.BeginSave(city.State);
            try
            {
                projection = BusGameAdapter.TablesForSerialization(city.Line);
                object context = typeof(BusGameAdapter).GetField("saveContext", PrivateStatic).GetValue(null);
                loaded = Call("ReadEnvelope", Call("EncodeEnvelope", context), city.State.m_lastMapName);
            }
            finally { BusGameAdapter.EndSave(); }
            var records = (SavedLineSchedule[])loaded.GetType().GetField("Schedules", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(loaded);
            Check(records.Length == 1 && records[0].VehicleTypeId == mode, mode + " was not saved with its type identity.");
            var reopened = new City(false, mode);
            reopened.Line.m_timeTables = projection;
            Call("Restore", reopened.State, loaded);
            Check(Departures(reopened.Line, Direction.Down, 1)[1].TrainConfiguration == 3833,
                mode + " lost its custom configuration upon reopening the saved city.");
            var otherMode = new City(false, mode == "bus" ? "metro" : "bus");
            Check(!BusGameAdapter.MatchesNetworkDraft(otherMode.Line, records[0]),
                "A different transport mode accepted a timetable for the same object and stop IDs.");
        }
    }

    private static void CheckCopyDirections()
    {
        foreach (bool dual in new[] { false, true })
        {
            var city = new City(dual);
            BusGameAdapter.EnsureWorldRegistered(city.State);
            var singleTarget = (BusTimetableCopySource)Call("CopySource", city.Line, false);
            Departure[] original = Calendar.ExpandDay(BusDualDispatch.GetSchedule(city.Line, Direction.Down, 1));
            Departure[] copy = Calendar.ExpandDay(new DaySchedule(Direction.Down, 1, singleTarget.Down[1]));
            Check(singleTarget.Up == null && copy.Length == original.Length,
                "A single-depot target must copy the source downward timetable only.");
            for (int i = 0; i < copy.Length; ++i)
                Check(copy[i].Ticks == original[i].Ticks && copy[i].PreferSize == original[i].PreferSize,
                    "A single-depot copy changed a downward departure.");
            var dualTarget = (BusTimetableCopySource)Call("CopySource", city.Line, true);
            Check(dualTarget.Up != null, "A dual-depot target lost the upward timetable.");
            if (!dual)
                for (int day = 0; day < 7; day++)
                {
                    Departure[] down = Calendar.ExpandDay(new DaySchedule(Direction.Down, day, dualTarget.Down[day]));
                    Departure[] up = Calendar.ExpandDay(new DaySchedule(Direction.Up, day, dualTarget.Up[day]));
                    Check(down.Length == up.Length, "Copying a loop must balance both directions.");
                    for (int i = 0; i < down.Length; i++) Check(down[i].Ticks == up[i].Ticks &&
                        down[i].PreferSize == up[i].PreferSize, "Loop copy must apply the same timetable to both directions.");
                }
        }
    }

    private static void CheckCityModeSwitch()
    {
        var city = new City(true);
        var other = new City(false);
        other.Line.m_objectID = 501;
        other.Line.m_gameState = city.State;
        other.Line.m_depot.m_gameState = city.State;
        city.Line.m_nextLine = other.Line;
        BusGameAdapter.EnsureWorldRegistered(city.State);
        Call("SwitchCityMode", city.State, true, null, null, null);
        Check((bool)Call("IsCityLegacyMode", city.State), "Legacy mode must cover the whole city.");
        foreach (LineData line in new[] { city.Line, other.Line })
        {
            Check(!BusDualDispatch.TryTickSpawning(line), "Legacy mode still invokes directional dispatch.");
            object metadata = Call("GetNativeState", line);
            Check((bool)metadata.GetType().GetField("LegacyMode", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(metadata),
                "A city-wide switch missed a line.");
        }
        BusGameAdapter.BeginSave(city.State);
        object loaded;
        try { loaded = Call("ReadEnvelope", Call("EncodeEnvelope", typeof(BusGameAdapter).GetField("saveContext", PrivateStatic).GetValue(null)), city.State.m_lastMapName); }
        finally { BusGameAdapter.EndSave(); }
        Call("SwitchCityMode", city.State, false, null, null, null);
        Check(!(bool)Call("IsCityLegacyMode", city.State), "New mode did not enable every line.");
        for (int day = 0; day < 7; day++)
            Check(Departures(city.Line, Direction.Down, day).Length == Departures(city.Line, Direction.Up, day).Length,
                "Switching back must create balanced directional schedules.");
        Call("Restore", city.State, loaded);
        Check((bool)Call("IsCityLegacyMode", city.State) && !BusDualDispatch.TryTickSpawning(city.Line),
            "City-wide legacy state was not preserved by save/reload.");
        city.State.m_transportManager.m_firstLine = null;
        BusGameAdapter.ForgetLine(city.Line);
        BusGameAdapter.ForgetLine(other.Line);
        Check((bool)Call("IsCityLegacyMode", city.State), "Deleting the last line must not reset the city mode.");
        BusGameAdapter.BeginSave(city.State);
        try { loaded = Call("ReadEnvelope", Call("EncodeEnvelope", typeof(BusGameAdapter).GetField("saveContext", PrivateStatic).GetValue(null)), city.State.m_lastMapName); }
        finally { BusGameAdapter.EndSave(); }
        Call("ClearNativeStates", city.State);
        Call("Restore", city.State, loaded);
        Check((bool)Call("IsCityLegacyMode", city.State), "An empty city's mode did not survive saving.");
    }
}
