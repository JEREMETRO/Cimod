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
            firstStop.m_prefabObject = Blank<StopObject>();
            firstStop.m_objectID = 101;
            StopData returning = Blank<StopData>();
            returning.m_prefabObject = Blank<StopObject>();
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
            TimetableText.TestEnglish = false;
            CheckConstruction();
            CheckPreviewOwnership();
            CheckNativeTransfers();
            CheckCopyDirections();
            CheckCrossModeCopy();
            CheckCityModeSwitch();
            CheckTransportModes();
            CheckProjectedSave();
            System.Console.WriteLine("PASS bus game adapter: six ownerless previews, native rows, automatic secondary depot, save projection, map identity, reload and per-day legacy reconciliation.");
            return 0;
        }
        catch (Exception error)
        {
            System.Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void CheckConstruction()
    {
        foreach (string mode in new[] { "bus", "trolley", "tram", "waterbus", "metro", "monorail" })
        {
            var city = new City(true, mode);
            LineData line = city.Line;
            LineData.Stop[] finished = line.m_stops;
            DepotData main = line.m_depot;
            line.m_complete = false;
            line.m_stops = null;
            line.m_depot = null;
            line.m_timeTables = new LineData.TimeTable[6];
            for (int i = 0; i < 6; i++) line.m_timeTables[i] = TimetableDialog.GenerateDefaultTimetable(i);
            Check(BusGameAdapter.CanEditLine(line), "The first click after creation must open the new editor.");
            line.m_objectID = 0;
            Check(!BusGameAdapter.CanEditLine(line), "A transient zero-id preview became editable.");
            line.m_objectID = 500;
            var defaults = (BusTimetableCopySource)Call("CopySource", line, false);
            Check(defaults.Down.Length == 7 && defaults.Down[1].Length > 0,
                "Native defaults failed to populate a newly created line.");
            DaySchedule[] down = new DaySchedule[7], up = new DaySchedule[7];
            for (int d = 0; d < 7; d++)
            {
                long start = (370 + d) * Minute + 17 * TimeSpan.TicksPerSecond;
                down[d] = new DaySchedule(Direction.Down, d,
                    new[] { ServicePeriod.Exact(start, start, 1, 2, 0) });
                up[d] = new DaySchedule(Direction.Up, d, new[] { ServicePeriod.Single(start + 7 * Minute) });
            }
            foreach (int length in new[] { 0, 1, 2, 3, 5 })
            {
                if (length != 0)
                {
                    line.m_stops = new LineData.Stop[length];
                    Array.Copy(finished, line.m_stops, length);
                    line.m_depot = main;
                }
                bool dual = length >= 3;
                if (length == 5)
                {
                    var original = line.m_timeTables;
                    var invalid = (DaySchedule[])up.Clone();
                    invalid[1] = new DaySchedule(Direction.Up, 1, new ServicePeriod[0]);
                    bool rejected = false;
                    try { Call("StoreUnfinished", line, down, invalid, false, original, null); }
                    catch (TargetInvocationException ex) { if (!(ex.InnerException is ArgumentException)) throw; rejected = true; }
                    Check(rejected && line.m_timeTables == original,
                        "Unequal direction counts must fail before saving a partial line.");
                }
                if (length == 0 || length == 5)
                    Call("StoreUnfinished", line, down, dual ? up : null, false, line.m_timeTables, null);
                Check(BusGameAdapter.CanEditLine(line), "An unfinished route cannot be reopened.");
                BusGameAdapter.EnsureRegistered(line);
                Check(BusDualDispatch.GetSchedule(line, Direction.Down, 1) == null &&
                    !BusDualDispatch.TryTickSpawning(line), "An unfinished route dispatched or registered.");
                object loaded;
                BusGameAdapter.BeginSave(city.State);
                try
                {
                    object context = typeof(BusGameAdapter).GetField("saveContext", PrivateStatic).GetValue(null);
                    loaded = Call("ReadEnvelope", Call("EncodeEnvelope", context), city.State.m_lastMapName);
                }
                finally { BusGameAdapter.EndSave(); }
                var records = (SavedLineSchedule[])loaded.GetType().GetField("Schedules",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(loaded);
                Check(records.Length == 1 && records[0].StopIds.Length == length &&
                    BusGameAdapter.MatchesNetworkDraft(line, records[0]), "An unfinished save lost its identity.");
                Call("ClearNativeStates", city.State);
                Call("Restore", city.State, loaded);
                var draft = (BusTimetableCopySource)Call("CopySource", line, dual);
                Check(draft.Down[3][0].StartTicks == down[3].Periods[0].StartTicks &&
                    draft.Down[3][0].PreferSize == 2, "A partial line lost precision or size after save/reload.");
                if (dual) Check(draft.Up[3][0].StartTicks == (length == 5 ? up : down)[3].Periods[0].StartTicks,
                    "New secondary depot did not seed or preserve direction-specific times.");
                Check(BusDualDispatch.GetSchedule(line, Direction.Down, 1) == null,
                    "Reload published an unfinished route.");
            }
            line.m_stops = finished;
            line.m_complete = true;
            BusGameAdapter.EnsureRegistered(line);
            Check(Departures(line, Direction.Down, 4)[0].Ticks == down[4].Periods[0].StartTicks &&
                Departures(line, Direction.Up, 4)[0].Ticks == up[4].Periods[0].StartTicks,
                "The first completed route did not use its precise direction weeks.");
            var registered = BusDualDispatch.GetSchedule(line, Direction.Down, 1);
            BusGameAdapter.EnsureRegistered(line);
            Check(Object.ReferenceEquals(registered, BusDualDispatch.GetSchedule(line, Direction.Down, 1)),
                "Completion registered the same route twice.");
            Call("ClearNativeStates", city.State);
            BusDualDispatch.Reset(city.State);
        }
        var pending = new City(false);
        pending.Line.m_complete = false;
        pending.Line.m_stops = null;
        pending.Line.m_depot = null;
        Call("SwitchCityMode", pending.State, true, pending.Line, null, null);
        Check((bool)Call("IsCityLegacyMode", pending.State), "Lost an explicit legacy choice on a new line.");
        Call("SwitchCityMode", pending.State, false, pending.Line, null, pending.Line.m_timeTables);
        Check(!(bool)Call("IsCityLegacyMode", pending.State) &&
            BusDualDispatch.GetSchedule(pending.Line, Direction.Down, 1) == null, "Reopening in new mode failed.");
        System.Console.WriteLine("PASS construction: six modes, 0/1/2/3/5 stops, paired seconds, save/reload, completion, explicit mode.");
    }

    private static void CheckPreviewOwnership()
    {
        foreach (string mode in new[] { "bus", "trolley", "tram", "waterbus", "metro", "monorail" })
        {
            var city = new City(true, mode);
            var real = city.Line;
            var main = real.m_depot;
            var other = (DepotData)real.m_stops[2].m_stop;
            var preview = new LineData { m_gameState = city.State, m_type = real.m_type, m_complete = true,
                                         m_depot = other, m_stops = (LineData.Stop[])real.m_stops.Clone() };
            Check(preview.m_owner == null && !BusDualDispatch.CanonicalizeMain(preview), "Ownership guard failed");
            for (int i = 0; i < 3; i++)
            {
                preview.m_depot = other;
                BusGameAdapter.RestorePreviewMain(preview, real);
                Check(preview.m_depot == main && preview.m_owner == null && preview.m_complete &&
                    real.m_depot == main && main.m_lineCount == 0 && other.m_lineCount == 0, "Preview leaked state");
            }
            preview.m_depot = other;
            preview.m_owner = Blank<CompanyData>();
            BusGameAdapter.RestorePreviewMain(preview, real);
            Check(preview.m_depot == other, "Foreign owner");
            preview.m_owner = null;
            preview.m_gameState = Blank<GameState>();
            BusGameAdapter.RestorePreviewMain(preview, real);
            Check(preview.m_depot == other, "Foreign world");
            preview.m_gameState = city.State;
            preview.m_objectID = 501;
            BusGameAdapter.RestorePreviewMain(preview, real);
            Check(preview.m_depot == other, "A real line was changed");
            preview.m_objectID = 0;
            preview.m_stops[0] = preview.m_stops[2];
            BusGameAdapter.RestorePreviewMain(preview, real);
            Check(preview.m_depot == other, "Stale preview");
            preview.m_stops[0] = real.m_stops[0];
            main.m_owner = Blank<CompanyData>();
            BusGameAdapter.RestorePreviewMain(preview, real);
            Check(preview.m_depot == other, "Foreign main");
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

    private static void CheckCrossModeCopy()
    {
        string[] modes = { "bus", "trolley", "tram", "waterbus", "metro", "monorail" };
        foreach (string origin in modes)
        {
            var city = new City(false, origin);
            LineData from = city.Line;
            BusGameAdapter.EnsureRegistered(from);
            DaySchedule saved = BusDualDispatch.GetSchedule(from, Direction.Down, 1);
            LineData.TimeTable[] tables = from.m_timeTables;
            foreach (string target in modes)
            {
                var to = new LineData();
                to.m_objectID = 501;
                to.m_gameState = city.State;
                to.m_owner = from.m_owner;
                to.m_type = Blank<VehicleTypeObject>();
                to.m_type.m_id = target;
                foreach (bool complete in new[] { false, true })
                {
                    to.m_complete = complete;
                    foreach (bool dual in new[] { false, true })
                    {
                        var draft = (BusTimetableCopySource)Call("CopySchedule", to, from, dual);
                        Check(draft != null && draft.Down.Length == 7 && (draft.Up != null) == dual,
                            "Missing source " + origin + " -> " + target);
                        for (int day = 0; day < 7; day++)
                        {
                            Departure[] before = Departures(from, Direction.Down, day);
                            for (int side = 0; side < (dual ? 2 : 1); side++)
                            {
                                var periods = (side == 0 ? draft.Down : draft.Up)[day];
                                var rows = Calendar.ExpandDay(new DaySchedule((Direction)side, day, periods));
                                Check(rows.Length == before.Length, "Cross-mode copy lost a departure.");
                                for (int i = 0; i < rows.Length; i++)
                                    Check(rows[i].Ticks == before[i].Ticks && rows[i].PreferSize == before[i].PreferSize &&
                                        rows[i].TrainConfiguration == 0, "Changed time or vehicle size.");
                            }
                        }
                    }
                }
                Check(from.m_timeTables == tables && BusDualDispatch.GetSchedule(from, Direction.Down, 1) == saved,
                    "Copy published a new plan on the source line.");
                to.m_owner = Blank<CompanyData>();
                Check(Call("CopySchedule", to, from, false) == null, "Cross-company read.");
                to.m_owner = from.m_owner;
                to.m_gameState = Blank<GameState>();
                Check(Call("CopySchedule", to, from, false) == null, "Cross-city read.");
                to.m_gameState = city.State;
                from.m_complete = false;
                Check(Call("CopySchedule", to, from, false) == null, "Unfinished source.");
                from.m_complete = true;
                to.m_objectID = 0;
                Check(Call("CopySchedule", to, from, false) == null, "Anonymous preview target.");
                Check(Call("CopySchedule", from, from, false) == null, "Self copy.");
            }
        }

        // Train-specific data can be retained behind the displayed row. It must
        // not reappear when a player adjusts an interval after copying to a bus.
        var metro = new City(true, "metro");
        LineData source = metro.Line;
        var destination = new LineData();
        destination.m_gameState = metro.State;
        destination.m_objectID = 999;
        destination.m_owner = source.m_owner;
        destination.m_type = Blank<VehicleTypeObject>();
        destination.m_type.m_id = "bus";
        const long first = 480 * Minute + 19 * TimeSpan.TicksPerSecond;
        DaySchedule[] down = new DaySchedule[7], up = new DaySchedule[7];
        for (int day = 0; day < 7; day++)
        {
            down[day] = new DaySchedule(Direction.Down, day, new[] { ServicePeriod.Exact(first, first, 1, 4, 3833) });
            up[day] = new DaySchedule(Direction.Up, day, new[] { ServicePeriod.Exact(first+Minute, first+Minute, 1, 3, 0) });
        }
        string error;
        Check(BusDualDispatch.TryRegister(source, down, up, out error), error);
        var snapshot = (BusTimetableCopySource)Call("CopySchedule", destination, source, true);
        Check(snapshot.Down[1][0].StartTicks == first && snapshot.Down[1][0].PreferSize == 0 &&
            snapshot.Down[1][0].TrainConfiguration == 0 && snapshot.Up[1][0].StartTicks == first+Minute &&
            snapshot.Up[1][0].PreferSize == 3, "Cross-mode configuration or direction mismatch.");
        destination.m_type.m_id = "metro";
        snapshot = (BusTimetableCopySource)Call("CopySchedule", destination, source, true);
        Check(snapshot.Down[1][0].TrainConfiguration == 3833 && snapshot.Down[1][0].PreferSize == 4 &&
            Departures(source, Direction.Down, 1)[0].TrainConfiguration == 3833, "Same-mode consist lost.");
        var mixed = new[] { new LegacyDeparture(first, 4, 3833, 0), new LegacyDeparture(first + 10*Minute, 2, 0, 1) };
        var imported = ServicePeriod.Imported(480, 510, 10, mixed);
        ServicePeriod adjusted = imported.WithTiming(480, 510, 5, false, false);
        var result = adjusted.WithoutTrainConfiguration();
        Check(result.HeadwaySourceRows[0].TrainConfiguration == 0 && result.HeadwaySourceRows[1].PreferSize == 2 &&
            result.ImportedRows[0].Ticks == first && result.ImportedRows[0].PreferSize == 0 &&
            result.ImportedRows[0].TrainConfiguration == 0 && adjusted.HeadwaySourceRows[0].TrainConfiguration == 3833,
            "Imported rows or preserved headways leaked custom consists.");
        var pattern = ServicePeriod.WithVehiclePattern(first, first+20*Minute, 10, 4, 3833, mixed).WithoutTrainConfiguration();
        Check(pattern.VehiclePattern[0].PreferSize == 0 && pattern.VehiclePattern[1].PreferSize == 2 &&
            pattern.VehiclePattern[0].TrainConfiguration == 0 && mixed[0].TrainConfiguration == 3833, "Mixed vehicle pattern.");
        var onlyCustom = new[] { mixed[0], new LegacyDeparture(first + 10*Minute, 4, 9999, 1) };
        pattern = ServicePeriod.WithVehiclePattern(first, first+20*Minute, 10, 4, 3833, onlyCustom).WithoutTrainConfiguration();
        Check(pattern.VehiclePattern == null && pattern.TrainConfiguration == 0 && pattern.PreferSize == 0,
            "Uniform vehicle pattern cannot be serialized.");
        System.Console.WriteLine("PASS route copies: 6 x 6 modes, new or complete, single or dual, custom trains and invalid sources.");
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
