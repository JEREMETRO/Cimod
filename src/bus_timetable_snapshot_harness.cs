using System;
using System.IO;
using CIM2.Bus;

internal static class BusTimetableSnapshotHarness
{
    private delegate void Check();

    private static long Minutes(int value)
    {
        return value * Calendar.TicksPerMinute;
    }

    private static void Equal<T>(T expected, T actual, string label)
    {
        if (!object.Equals(expected, actual))
            throw new Exception(label + ": expected " + expected + ", got " + actual);
    }

    private static void Reject<T>(Check check, string label) where T : Exception
    {
        try
        {
            check();
        }
        catch (T)
        {
            return;
        }
        throw new Exception(label + ": accepted invalid data");
    }

    private static DaySchedule[] EmptyWeek(Direction direction)
    {
        DaySchedule[] week = new DaySchedule[7];
        for (int day = 0; day < week.Length; ++day)
            week[day] = new DaySchedule(direction, day, new ServicePeriod[0]);
        return week;
    }

    private static SavedLineSchedule Fixture()
    {
        DaySchedule[] down = EmptyWeek(Direction.Down);
        DaySchedule[] up = EmptyWeek(Direction.Up);
        down[0] = new DaySchedule(Direction.Down, 0, new[] { new ServicePeriod(1430, 20, 7, 1, 101) });
        up[0] = new DaySchedule(Direction.Up, 0, new[] { new ServicePeriod(1429, 29, 9, 2, 202) });
        long exact = Minutes(360) + 300000000;
        down[1] = new DaySchedule(Direction.Down, 1, new[] {
            ServicePeriod.Imported(360, 450, 7, new[] {
                new LegacyDeparture(exact, 2, 11, 0), new LegacyDeparture(exact, 3, 12, 5),
                new LegacyDeparture(exact, 4, 13, 6)
            }),
            ServicePeriod.Single(Minutes(1200) + 11).WithVehiclePreference(3, 103),
            ServicePeriod.Imported(0, 360, 0, new LegacyDeparture[0]).WithVehiclePreference(1, 177)
        });
        up[1] = new DaySchedule(Direction.Up, 1, new[] {
            ServicePeriod.Exact(Minutes(375) + 37, Minutes(405) + 37, 10, 4, 404)
        });
        LegacyTimetable[] baseline = {
            new LegacyTimetable(0x4000001E, 30, Minutes(1430), Minutes(20), Minutes(7), 2, 17,
                LegacyTableRole.MorningPeak, new[] { Minutes(1458), Minutes(1430), Minutes(1430) }),
            new LegacyTimetable(32, 32, 0, 0, 0, 0, 0, LegacyTableRole.Empty, new long[0])
        };
        return new SavedLineSchedule(55, 101, 201, 2, new uint[] { 101, 800, 201, 801, 101 }, true,
            down, up, baseline, exact, Minutes(375) + 37, 1, 0);
    }

    private static void RoundTripPreservesIndependentDirectionsAndPreciseRows()
    {
        SavedLineSchedule saved = Fixture();
        byte[] payload = TimetableSnapshot.Encode(new[] { saved });
        SavedLineSchedule read = TimetableSnapshot.Decode(payload)[0];
        Equal(55U, read.LineId, "line identity");
        Equal(101U, read.MainDepotId, "main depot identity");
        Equal(201U, read.SecondaryDepotId, "secondary depot identity");
        Equal(2, read.SplitStopIndex, "split stop occurrence");
        Equal(5, read.StopIds.Length, "all routing stops");
        Equal(101U, read.StopIds[4], "repeated stop occurrence");
        Equal(true, read.LegacyMode, "legacy mode flag");
        Equal(Minutes(360) + 300000000, read.DownLastDeparture, "down cursor");
        Equal(Minutes(375) + 37, read.UpLastDeparture, "up cursor");
        Equal(1, read.DownLastOrdinal, "saved down cursor consumed two of three simultaneous departures");
        Equal(0, read.UpLastOrdinal, "up cursor first ordinal");
        Equal(7, read.Down.Length, "downward week");
        Equal(7, read.Up.Length, "upward week");
        Equal(6, read.Up[6].OperatingDay, "native Saturday index");
        Equal(1430, read.Down[0].Periods[0].StartMinute, "Sunday downward start");
        Equal(1429, read.Up[0].Periods[0].StartMinute, "independent Sunday upward start");
        Equal(1460, read.Down[0].Periods[0].EndMinute, "Sunday downward overnight end");
        Equal(1469, read.Up[0].Periods[0].EndMinute, "independent Sunday upward overnight end");
        Equal(Minutes(1458), Calendar.ExpandDay(read.Down[0])[4].Ticks, "Sunday downward Monday-clock departure");
        Equal(Minutes(1465), Calendar.ExpandDay(read.Up[0])[4].Ticks, "Sunday upward Monday-clock departure");
        Equal(202U, read.Up[0].Periods[0].TrainConfiguration, "independent regular configuration");
        Equal(Minutes(375) + 37, read.Up[1].Periods[0].StartTicks, "precise continuous range start");
        Equal(Minutes(405) + 37, read.Up[1].Periods[0].EndTicks, "precise continuous range end");
        Equal(4, read.Up[1].Periods[0].PreferSize, "per-period vehicle preference");

        Departure[] downMonday = Calendar.ExpandDay(read.Down[1]);
        Equal(4, downMonday.Length, "same-time multi-table departures and exact single");
        Equal(downMonday[0].Ticks, downMonday[1].Ticks, "same-time departures survive");
        Equal(Minutes(360) + 300000000, downMonday[1].Ticks, "same-time departures keep half-minute precision");
        Equal(5, downMonday[1].LegacyTableIndex, "separate legacy source index");
        Equal(3, downMonday[1].PreferSize, "separate legacy vehicle preference");
        Equal(12U, downMonday[1].TrainConfiguration, "separate legacy configuration");
        Equal(read.DownLastDeparture, downMonday[read.DownLastOrdinal + 1].Ticks, "saved cursor leaves the third same-time departure");
        Equal(6, downMonday[read.DownLastOrdinal + 1].LegacyTableIndex, "remaining same-time departure identity");
        Equal(Minutes(1200) + 11, read.Down[1].Periods[1].SingleTicks, "exact regular single");
        Equal(103U, downMonday[3].TrainConfiguration, "single keeps vehicle preference");
        Equal(1, read.Down[1].Periods[2].PreferSize, "paused imported vehicle preference");
        Equal(177U, read.Down[1].Periods[2].TrainConfiguration, "paused imported configuration");

        LegacyTimetable projection = read.LegacyBaseline[0];
        Equal(0x4000001E, projection.ActiveDays, "raw legacy mask bits");
        Equal(30, projection.WeekdayGroupDays, "baseline weekday group");
        Equal(LegacyTableRole.MorningPeak, projection.Role, "baseline peak role");
        Equal(Minutes(1430), projection.StartTicks, "baseline parameter start");
        Equal(Minutes(20), projection.EndTicks, "baseline wall-time end");
        Equal(Minutes(7), projection.IntervalTicks, "baseline headway");
        Equal(17U, projection.TrainConfiguration, "baseline vehicle configuration");
        Equal(Minutes(1458), projection.Rows[0], "raw baseline order retained");
        Equal(Minutes(1430), projection.Rows[2], "raw baseline duplicated row retained");
        Equal(0, read.LegacyBaseline[1].Rows.Length, "baseline inactive table retained");

        byte[] second = TimetableSnapshot.Encode(new[] { read });
        Equal(Convert.ToBase64String(payload), Convert.ToBase64String(second), "repeated save is identical");
    }

    private static void SingleDepotAcceptsDownOnlyAndClonesTheInputs()
    {
        DaySchedule[] down = EmptyWeek(Direction.Down);
        down[1] = new DaySchedule(Direction.Down, 1, new[] { ServicePeriod.Single(Minutes(390)) });
        uint[] stops = { 101, 800, 101 };
        SavedLineSchedule saved = new SavedLineSchedule(9, 101, 0, -1, stops, false, down,
            new DaySchedule[0], new LegacyTimetable[0], -1, -1);
        stops[0] = 1234;
        down[1] = null;
        saved.StopIds[0] = 2345;
        saved.Down[1] = null;
        SavedLineSchedule read = TimetableSnapshot.Decode(TimetableSnapshot.Encode(new[] { saved }))[0];
        Equal(0, read.Up.Length, "single depot has no active upward week");
        Equal(-1L, read.DownLastDeparture, "last tick sentinel preserved");
        Equal(-1, read.DownLastOrdinal, "tick-only cursor has no ordinal");
        Equal(-1L, read.DownPendingDeparture, "default down driver is not waiting");
        Equal(-1, read.UpPendingOrdinal, "default up driver is not waiting");
        Equal(101U, read.StopIds[0], "stop array ownership");
        Equal(1, Calendar.ExpandDay(read.Down[1]).Length, "single depot needs no balance");
        Equal(0, TimetableSnapshot.Decode(TimetableSnapshot.Encode(new SavedLineSchedule[0])).Length,
            "empty snapshot");
    }

    private static void ReorderingLinesDoesNotChangeTheSnapshot()
    {
        SavedLineSchedule dual = Fixture();
        SavedLineSchedule single = new SavedLineSchedule(9, 100, 0, -1, new uint[0], false,
            EmptyWeek(Direction.Down), new DaySchedule[0], new LegacyTimetable[0], -1, -1);
        byte[] one = TimetableSnapshot.Encode(new[] { dual, single });
        byte[] two = TimetableSnapshot.Encode(new[] { single, dual });
        Equal(true, Convert.ToBase64String(one) == Convert.ToBase64String(two), "line table order is canonical");
        SavedLineSchedule[] restored = TimetableSnapshot.Decode(one);
        Equal(9U, restored[0].LineId, "first canonical line");
        Equal(55U, restored[1].LineId, "second canonical line");
    }

    private static void DelayedVehicleRetainsThePendingDeparture()
    {
        SavedLineSchedule template = Fixture();
        DateTime day = new DateTime(2013, 4, 8);
        DaySchedule[] upWeek = template.Up;
        upWeek[1] = new DaySchedule(Direction.Up, 1, new[] { new ServicePeriod(355, 385, 10) });
        long down = day.Ticks + Calendar.ExpandDay(template.Down[1])[2].Ticks;
        long up = day.Ticks + Calendar.ExpandDay(upWeek[1])[1].Ticks;
        long saveClock = down + Minutes(15);
        SavedLineSchedule pending = new SavedLineSchedule(template.LineId, template.MainDepotId,
            template.SecondaryDepotId, template.SplitStopIndex, template.StopIds, false, template.Down, upWeek,
            template.LegacyBaseline, down, day.Ticks + Minutes(355), 1, 0, down, up, 2, 0);
        SavedLineSchedule restored = TimetableSnapshot.Decode(TimetableSnapshot.Encode(new[] { pending }))[0];
        Equal(Minutes(15), saveClock - restored.DownPendingDeparture, "missing vehicle stays pending fifteen minutes after departure time");
        Equal(2, restored.DownPendingOrdinal, "third same-tick departure remains pending");
        Equal(1, restored.DownLastOrdinal, "already-dispatched same-tick departures stay consumed");
        Equal(up, restored.UpPendingDeparture, "independent upward pending tick");
        Equal(0, restored.UpPendingOrdinal, "upward pending ordinal");
    }

    private static void CorruptPayloadsAreRejectedBeforeTheyBecomeSchedules()
    {
        SavedLineSchedule line = Fixture();
        byte[] valid = TimetableSnapshot.Encode(new[] { line });
        const int headerSize = 12;

        byte[] version = (byte[])valid.Clone();
        version[4] = 99;
        Reject<InvalidDataException>(delegate { TimetableSnapshot.Decode(version); }, "unknown version");

        byte[] magic = (byte[])valid.Clone();
        magic[0] ^= 1;
        Reject<InvalidDataException>(delegate { TimetableSnapshot.Decode(magic); }, "wrong format");

        byte[] excessLines = (byte[])valid.Clone();
        Buffer.BlockCopy(BitConverter.GetBytes(32769), 0, excessLines, 8, 4);
        Reject<InvalidDataException>(delegate { TimetableSnapshot.Decode(excessLines); }, "excessive line count");

        byte[] excessStops = (byte[])valid.Clone();
        Buffer.BlockCopy(BitConverter.GetBytes(8193), 0, excessStops, headerSize + 16, 4);
        Reject<InvalidDataException>(delegate { TimetableSnapshot.Decode(excessStops); }, "excessive stop count");

        byte[] invalidFlag = (byte[])valid.Clone();
        invalidFlag[headerSize + 20 + line.StopIds.Length * 4] = 2;
        Reject<InvalidDataException>(delegate { TimetableSnapshot.Decode(invalidFlag); }, "non-Boolean legacy mode");

        byte[] excessiveRows = (byte[])valid.Clone();
        int firstDownPeriod = headerSize + 69 + line.StopIds.Length * 4 + 1 + 2;
        int mondayRowCount = firstDownPeriod + 29 + 2 + 29;
        Buffer.BlockCopy(BitConverter.GetBytes(65537), 0, excessiveRows, mondayRowCount, 4);
        Reject<InvalidDataException>(delegate { TimetableSnapshot.Decode(excessiveRows); }, "excessive imported row count");

        byte[] pendingWithoutTime = (byte[])valid.Clone();
        Buffer.BlockCopy(BitConverter.GetBytes(0), 0, pendingWithoutTime, firstDownPeriod - 11, 4);
        Reject<InvalidDataException>(delegate { TimetableSnapshot.Decode(pendingWithoutTime); }, "pending ordinal without departure");

        byte[] excessive = new byte[64 * 1024 * 1024 + 1];
        Buffer.BlockCopy(valid, 0, excessive, 0, headerSize);
        Reject<InvalidDataException>(delegate { TimetableSnapshot.Decode(excessive); }, "excessive payload");

        byte[] truncated = new byte[valid.Length - 1];
        Buffer.BlockCopy(valid, 0, truncated, 0, truncated.Length);
        Reject<InvalidDataException>(delegate { TimetableSnapshot.Decode(truncated); }, "truncated payload");

        byte[] trailing = new byte[valid.Length + 1];
        Buffer.BlockCopy(valid, 0, trailing, 0, valid.Length);
        Reject<InvalidDataException>(delegate { TimetableSnapshot.Decode(trailing); }, "trailing data");

        byte[] duplicate = new byte[2 * valid.Length - headerSize];
        Buffer.BlockCopy(valid, 0, duplicate, 0, valid.Length);
        Buffer.BlockCopy(BitConverter.GetBytes(2), 0, duplicate, 8, 4);
        Buffer.BlockCopy(valid, headerSize, duplicate, valid.Length, valid.Length - headerSize);
        Reject<InvalidDataException>(delegate { TimetableSnapshot.Decode(duplicate); }, "duplicate decoded line ID");
        Reject<ArgumentException>(delegate { TimetableSnapshot.Encode(new[] { line, line }); }, "duplicate encoded line ID");
    }

    private static void LegacyTripIdentitiesAreOptionalAndVersioned()
    {
        SavedLineSchedule baseLine=Fixture();
        var marked=new SavedLineSchedule(baseLine.LineId,baseLine.MainDepotId,baseLine.SecondaryDepotId,baseLine.SplitStopIndex,
            baseLine.StopIds,baseLine.LegacyMode,baseLine.Down,baseLine.Up,baseLine.LegacyBaseline,-1,-1,-1,-1,-1,-1,-1,-1,
            new int[]{17,4},new long[]{102,101});
        SavedLineSchedule decoded=TimetableSnapshot.Decode(TimetableSnapshot.Encode(new[]{marked}))[0];
        if(decoded.LegacyTripCount!=2 || decoded.LegacyTripIds[0]!=4 || decoded.LegacyTripDepartures[0]!=101)
            throw new Exception("old native trip keys failed to round trip");
        byte[] fresh=TimetableSnapshot.Encode(new[]{baseLine});
        byte[] versionThree = (byte[])fresh.Clone();
        versionThree[4] = 3;
        Equal(baseLine.Down[1].Periods[0].LegacyDepartures.Length,
            TimetableSnapshot.Decode(versionThree)[0].Down[1].Periods[0].LegacyDepartures.Length,
            "version three imported timetable rows remain readable");
        const int typeLength = 4; // One length byte and the three-byte bus ID.
        byte[] original=new byte[fresh.Length-sizeof(int)-typeLength];
        Buffer.BlockCopy(fresh,0,original,0,original.Length);
        original[4]=1; // Version one ends after the original table array.
        if(TimetableSnapshot.Decode(original)[0].LegacyTripCount!=0)
            throw new Exception("version one assigned old-trip exemptions to new vehicles");
        byte[] damaged=TimetableSnapshot.Encode(new[]{marked});
        byte[] versionTwo = new byte[damaged.Length - typeLength];
        Buffer.BlockCopy(damaged, 0, versionTwo, 0, versionTwo.Length);
        versionTwo[4] = 2;
        SavedLineSchedule prior = TimetableSnapshot.Decode(versionTwo)[0];
        Equal("bus", prior.VehicleTypeId, "prior release default transport type");
        Equal(2, prior.LegacyTripCount, "prior release original trip rows");
        Buffer.BlockCopy(damaged,damaged.Length-24-typeLength,damaged,damaged.Length-12-typeLength,sizeof(int));
        Reject<InvalidDataException>(delegate{TimetableSnapshot.Decode(damaged);},"duplicate legacy vehicle identity");
    }

    private static void TrainPatternsAndTransportModeRoundTrip()
    {
        DaySchedule[] down = EmptyWeek(Direction.Down);
        ServicePeriod mixed = ServicePeriod.Imported(360, 390, 10, new[] {
            new LegacyDeparture(Minutes(360), 4, 3833, 0), new LegacyDeparture(Minutes(370), 2, 0, 1),
            new LegacyDeparture(Minutes(380), 4, 927, 2) });
        down[1] = new DaySchedule(Direction.Down, 1, new[] { mixed.WithTiming(1420, 20, 10) });
        down[2] = new DaySchedule(Direction.Down, 2, new[] { mixed.WithTiming(360, 390, 0) });
        var line = new SavedLineSchedule(14, 109, 0, -1, new uint[] { 109, 435, 109 }, false, down, null,
            null, -1, -1, -1, -1, -1, -1, -1, -1, new int[0], new long[0], "metro");
        SavedLineSchedule saved = TimetableSnapshot.Decode(TimetableSnapshot.Encode(new[] { line }))[0];
        Equal("metro", saved.VehicleTypeId, "mode travels with the line record");
        Departure[] rows = Calendar.ExpandDay(saved.Down[1]);
        Equal(5, rows.Length, "extended operating day count");
        Equal(3833U, rows[0].TrainConfiguration, "first custom configuration");
        Equal(2, rows[1].PreferSize, "mixed intermediate vehicle preference");
        Equal(927U, rows[2].TrainConfiguration, "second distinct custom configuration");
        Equal(3833U, rows[3].TrainConfiguration, "retimed vehicle pattern repeats in sequence");
        Equal(true, saved.Down[2].Periods[0].HasMixedVehiclePreferences, "a stopped period retains its previous vehicle pattern");
    }

    private static void ReopenedHeadwayKeepsTheOriginalServiceRanges()
    {
        var original = new LegacyDeparture[11];
        for (int index = 0; index < original.Length; index++)
            original[index] = new LegacyDeparture(Minutes(30 * index), 2, 0, 0);
        ServicePeriod running = ServicePeriod.Imported(0, 360, 30, original);
        ServicePeriod interrupted = ServicePeriod.Imported(0, 360, 30,
            new[] { original[0], original[1], original[9], original[10] });
        DaySchedule[] down = EmptyWeek(Direction.Down);
        down[1] = new DaySchedule(Direction.Down, 1, new[] { running.WithTiming(0, 360, 240, false, false) });
        down[2] = new DaySchedule(Direction.Down, 2, new[] { interrupted.WithTiming(0, 360, 240, false, false) });
        down[3] = new DaySchedule(Direction.Down, 3, new[] { interrupted.WithTiming(0, 360, 0, false, false) });
        var record = new SavedLineSchedule(15, 109, 0, -1, new uint[] { 109, 435, 109 }, false, down, null, null, -1, -1);
        SavedLineSchedule reopened = TimetableSnapshot.Decode(TimetableSnapshot.Encode(new[] { record }))[0];
        Equal(3, Calendar.ExpandDay(reopened.Down[1]).Length, "the saved 240-minute timetable stays sparse");
        Equal(0, Calendar.ExpandDay(reopened.Down[3]).Length, "paused service stays paused through save");

        ServicePeriod editedAgain = reopened.Down[1].Periods[0].WithVehiclePreference(4, 3833)
            .WithTiming(0, 360, 30, false, false);
        Departure[] restored = Calendar.ExpandDay(new DaySchedule(Direction.Down, 1, new[] { editedAgain }));
        Equal(11, restored.Length, "reopening a sparse timetable does not introduce a four-hour service gap");
        for (int index = 0; index < restored.Length; index++)
        {
            Equal(Minutes(index * 30), restored[index].Ticks, "reopened 30-minute departure times");
            Equal(3833U, restored[index].TrainConfiguration, "reopened service uses the newly selected configuration");
        }

        for (int day = 2; day <= 3; day++)
        {
            ServicePeriod resumed = reopened.Down[day].Periods[0].WithTiming(0, 360, 30, false, false);
            Departure[] actual = Calendar.ExpandDay(new DaySchedule(Direction.Down, day, new[] { resumed }));
            Equal(4, actual.Length, "retiming or resuming never fills the original four-hour service gap");
            Equal(Minutes(30), actual[1].Ticks, "the original early service closure survives");
            Equal(Minutes(270), actual[2].Ticks, "the original late service restart survives");
        }
    }

    private static void TopologySelectsTheBalanceRule()
    {
        DaySchedule[] down = EmptyWeek(Direction.Down);
        down[6] = new DaySchedule(Direction.Down, 6, new[] { ServicePeriod.Single(Minutes(390)) });
        DaySchedule[] up = EmptyWeek(Direction.Up);
        Reject<ArgumentException>(delegate {
            new SavedLineSchedule(9, 101, 201, 1, new uint[] { 101, 201, 101 }, false, down, up,
                new LegacyTimetable[0], -1, -1);
        }, "dual depot operating day is imbalanced");
        down[6] = down[0];
        Reject<ArgumentException>(delegate {
            new SavedLineSchedule(9, 101, 0, -1, new uint[] { 101, 800, 101 }, false, down, new DaySchedule[0],
                new LegacyTimetable[0], -1, -1);
        }, "duplicate native weekday");
    }

    private static void ThirtyTwoPeriodsRoundTrip()
    {
        var down = EmptyWeek(Direction.Down);
        var periods = new ServicePeriod[32];
        for (int i = 0; i < periods.Length; i++) periods[i] = new ServicePeriod(i * 40, i * 40 + 30, 7, i % 4, 0);
        down[5] = new DaySchedule(Direction.Down, 5, periods);
        var saved = new SavedLineSchedule(9,101,0,-1,new uint[]{101,800,101},false,down,
            new DaySchedule[0],new LegacyTimetable[0],-1,-1);
        byte[] payload = TimetableSnapshot.Encode(new[]{saved});
        var read = TimetableSnapshot.Decode(payload)[0];
        Equal(32,read.Down[5].Periods.Length,"32 periods survive snapshot");
        Equal(Calendar.ExpandDay(down[5]).Length,Calendar.ExpandDay(read.Down[5]).Length,"32-period departure count survives");
        Equal(Convert.ToBase64String(payload),Convert.ToBase64String(TimetableSnapshot.Encode(new[]{read})),"32-period repeat-save stable");
    }

    public static int Main()
    {
        try
        {
            ThirtyTwoPeriodsRoundTrip();
            RoundTripPreservesIndependentDirectionsAndPreciseRows();
            SingleDepotAcceptsDownOnlyAndClonesTheInputs();
            ReorderingLinesDoesNotChangeTheSnapshot();
            DelayedVehicleRetainsThePendingDeparture();
            LegacyTripIdentitiesAreOptionalAndVersioned();
            TrainPatternsAndTransportModeRoundTrip();
            ReopenedHeadwayKeepsTheOriginalServiceRanges();
            CorruptPayloadsAreRejectedBeforeTheyBecomeSchedules();
            TopologySelectsTheBalanceRule();
            Console.WriteLine("Bus timetable snapshot fixtures passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
