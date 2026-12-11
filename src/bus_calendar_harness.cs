using System;
using System.Collections.Generic;
using System.IO;
using CIM2.Bus;

internal static class BusCalendarHarness
{
    private static long Minutes(int value)
    {
        return value * Calendar.TicksPerMinute;
    }

    private static void Equal<T>(T expected, T actual, string label)
    {
        if (!object.Equals(expected, actual))
            throw new Exception(label + ": expected " + expected + ", got " + actual);
    }

    private delegate void CalendarCheck();

    private static void Throws(CalendarCheck test, string label)
    {
        try
        {
            test();
        }
        catch (ArgumentException)
        {
            return;
        }
        throw new Exception(label + ": expected invalid schedule");
    }

    private static DaySchedule Day(Direction direction, int day, params ServicePeriod[] periods)
    {
        return new DaySchedule(direction, day, periods);
    }

    private static void ImportedEditableTimesDriveDepartures()
    {
        var source = new LegacyTimetable(2, Minutes(325), Minutes(1385), Minutes(20), 0, 0,
            new[] { Minutes(325), Minutes(345), Minutes(365), Minutes(385), Minutes(405), Minutes(425), Minutes(445),
                Minutes(465), Minutes(1345), Minutes(1365), Minutes(1385) });
        DaySchedule imported = TimetableConversion.UseEditablePeriods(TimetableConversion.ImportLegacy(1, Direction.Down,
            new[] { source }).Schedule);
        Equal(325, imported.Periods[0].StartMinute, "editor displays the imported first departure");
        Equal(360, imported.Periods[0].EndMinute, "first period retains the fixed 06:00 boundary");
        Equal(360, imported.Periods[1].StartMinute, "second period retains the fixed 06:00 boundary");
        Equal(450, imported.Periods[1].EndMinute, "interior period retains the fixed 07:30 boundary");
        Equal(1385, imported.Periods[imported.Periods.Length - 1].EndMinute, "editor displays the imported last departure");
        Equal(Minutes(325), Calendar.ExpandDay(imported)[0].Ticks, "first departure survives conversion");
        foreach (Departure departure in Calendar.ExpandDay(imported))
            if (departure.Ticks > Minutes(465) && departure.Ticks < Minutes(1345))
                throw new Exception("A gap between services must stay closed.");
        foreach (ServicePeriod period in imported.Periods)
            Equal<LegacyDeparture[]>(null, period.LegacyDepartures, "editable interval uses only the displayed period");
        var uneven = ServicePeriod.Imported(0, 360, 20, new[] {
            new LegacyDeparture(Minutes(325), 0, 0, 0), new LegacyDeparture(Minutes(346), 0, 0, 0) });
        var tail = TimetableConversion.UseEditablePeriods(Day(Direction.Down, 1, uneven));
        var departures = Calendar.ExpandDay(tail);
        Equal(Minutes(346), departures[departures.Length - 1].Ticks, "legacy final trip is preserved off cadence");
        foreach (ServicePeriod period in tail.Periods)
            if (period.IsSingle && period.StartTicks == Minutes(346))
                throw new Exception("An off-cadence legacy terminal trip must not become an artificial single period.");
        var late = ServicePeriod.Imported(1260, 1440, 20, new[] {
            new LegacyDeparture(Minutes(1265), 0, 0, 0), new LegacyDeparture(Minutes(1285), 0, 0, 0),
            new LegacyDeparture(Minutes(1305), 0, 0, 0), new LegacyDeparture(Minutes(1325), 0, 0, 0),
            new LegacyDeparture(Minutes(1345), 0, 0, 0), new LegacyDeparture(Minutes(1365), 0, 0, 0),
            new LegacyDeparture(Minutes(1385), 0, 0, 0) });
        var lateDay = TimetableConversion.UseEditablePeriods(Day(Direction.Down, 1, late));
        Equal(1, lateDay.PeriodCount, "an aligned late service is one regular period");
        Equal(1385, lateDay.Periods[0].EndMinute, "23:05 stays the terminal trip");
        var overnight = ServicePeriod.Imported(0, 360, 20, new[] {
            new LegacyDeparture(Minutes(1445) + TimeSpan.TicksPerSecond * 30, 0, 0, 0),
            new LegacyDeparture(Minutes(1465) + TimeSpan.TicksPerSecond * 30, 0, 0, 0) });
        var overnightDay = TimetableConversion.UseEditablePeriods(Day(Direction.Down, 0, overnight));
        Equal(1445, overnightDay.Periods[0].StartMinute, "overnight service stays on its original operating day");
        Equal(overnight.LegacyDepartures[0].Ticks, Calendar.ExpandDay(overnightDay)[0].Ticks, "seconds survive conversion");
        var split = new LegacyTimetable(2, Minutes(415), Minutes(1015), Minutes(10), 3, 0,
            new[] { Minutes(415), Minutes(425), Minutes(985), Minutes(995), Minutes(1005), Minutes(1015) });
        var splitDay = TimetableConversion.UseEditablePeriods(TimetableConversion.ImportLegacy(1, Direction.Down,
            new[] { split }).Schedule);
        int shortSegment = 0;
        foreach (Departure departure in Calendar.ExpandDay(splitDay))
            if (departure.Ticks >= Minutes(985) && departure.Ticks < Minutes(990)) shortSegment++;
        Equal(1, shortSegment, "a short reopening segment containing one native trip must not use a one-minute fallback");
        var seam = new LegacyTimetable(2, Minutes(415), Minutes(450), Minutes(10), 3, 0,
            new[] { Minutes(415), Minutes(425), Minutes(435), Minutes(445), Minutes(450) });
        var seamDay = TimetableConversion.UseEditablePeriods(TimetableConversion.ImportLegacy(1, Direction.Down,
            new[] { seam }).Schedule);
        int finalAtBoundary = 0;
        foreach (Departure departure in Calendar.ExpandDay(seamDay))
            if (departure.Ticks == Minutes(450)) finalAtBoundary++;
        Equal(1, finalAtBoundary, "a legacy terminal trip at a fixed boundary belongs to exactly one period");

        var following = new ServicePeriod(450, 510, 10);
        var smoothed = TimetableConversion.SmoothHeadway(new ServicePeriod(360, 450, 20), following);
        Equal(19, smoothed.IntervalMinutes, "reduce the interval to balance the transition while retaining five departures");
        Equal(Calendar.ExpandDay(Day(Direction.Down, 1, new ServicePeriod(360, 450, 20), following)).Length,
            Calendar.ExpandDay(Day(Direction.Down, 1, smoothed, following)).Length, "smoothing preserves the trip count");
        Equal(21, TimetableConversion.SmoothHeadway(new ServicePeriod(360, 458, 20),
            new ServicePeriod(458, 510, 9)).IntervalMinutes, "increasing the interval can also improve the transition");
        Equal(22, TimetableConversion.SmoothHeadway(new ServicePeriod(360, 450, 20),
            new ServicePeriod(480, 510, 10)).IntervalMinutes, "a short inactive period does not break a service block");
        Equal(20, TimetableConversion.SmoothHeadway(new ServicePeriod(360, 450, 20),
            new ServicePeriod(630, 690, 10)).IntervalMinutes, "a gap of exactly three hours is a service break");

        var beforeBreak = ServicePeriod.Imported(1260, 1440, 20, new[] {
            new LegacyDeparture(Minutes(1260), 0, 0, 0), new LegacyDeparture(Minutes(1280), 0, 0, 0),
            new LegacyDeparture(Minutes(1303), 0, 0, 0) });
        var afterBreak = ServicePeriod.Imported(240, 360, 20, new[] {
            new LegacyDeparture(Minutes(1680), 0, 0, 0), new LegacyDeparture(Minutes(1700), 0, 0, 0) });
        var separate = TimetableConversion.UseEditablePeriods(Day(Direction.Down, 1, beforeBreak, afterBreak));
        Departure[] separateDepartures = Calendar.ExpandDay(separate);
        long lastBeforeBreak = 0;
        foreach (Departure trip in separateDepartures)
            if (trip.Ticks < Calendar.TicksPerDay) lastBeforeBreak = trip.Ticks;
        Equal(Minutes(1303), lastBeforeBreak, "the final departure of the first service block is retained exactly");
        Equal(Minutes(1700), separateDepartures[separateDepartures.Length - 1].Ticks,
            "the final departure of the second service block is retained exactly");
        var exactBreak = new LegacyTimetable(2, Minutes(60), Minutes(280), Minutes(20), 0, 0,
            new[] { Minutes(60), Minutes(80), Minutes(260), Minutes(280) });
        var exactBreakDay = TimetableConversion.UseEditablePeriods(TimetableConversion.ImportLegacy(1, Direction.Down,
            new[] { exactBreak }).Schedule);
        Departure[] exactBreakTrips = Calendar.ExpandDay(exactBreakDay);
        Equal(4, exactBreakTrips.Length, "the three-hour stop is preserved even within one default period");
        Equal(Minutes(80), exactBreakTrips[1].Ticks, "the original final trip before the stop remains exact");
        Equal(Minutes(260), exactBreakTrips[2].Ticks, "the original first trip after the stop remains exact");
    }

    private static void SundayOwnsDeparturesAfterMidnight()
    {
        Departure[] departures = Calendar.ExpandDay(Day(Direction.Down, 0, new ServicePeriod(1430, 20, 7)));
        int[] expected = { 1430, 1437, 1444, 1451, 1458 };
        Equal(expected.Length, departures.Length, "Sunday departure count");
        for (int index = 0; index < expected.Length; ++index)
        {
            Equal(Minutes(expected[index]), departures[index].Ticks, "across-midnight time");
            Equal(0, departures[index].OperatingDay, "after-midnight operating day");
            Equal(0, departures[index].PeriodIndex, "source period");
        }
    }

    private static void SmoothingExhaustsCountPreservingIntervals()
    {
        for (int span = 28; span <= 180; span += 7)
            for (int original = 3; original <= 35; original += 4)
                for (int nextInterval = 5; nextInterval <= 35; nextInterval += 6)
                {
                    int end = 360 + span;
                    var source = new ServicePeriod(360, end, original);
                    var next = new ServicePeriod(end, end + 90, nextInterval);
                    ServicePeriod actual = TimetableConversion.SmoothHeadway(source, next);
                    int originalCount = (span - 1) / original + 1;
                    Equal(originalCount, (span - 1) / actual.IntervalMinutes + 1, "preserve the count at every tested seam");
                    if (originalCount == 1)
                    {
                        Equal(original, actual.IntervalMinutes, "a single-trip period has no cadence to adjust");
                        continue;
                    }

                    double actualError = Math.Abs(span - (originalCount - 1) * actual.IntervalMinutes
                        - (actual.IntervalMinutes + nextInterval) / 2.0);
                    for (int alternate = 1; alternate <= span; alternate++)
                    {
                        if ((span - 1) / alternate + 1 != originalCount) continue;
                        double alternativeError = Math.Abs(span - (originalCount - 1) * alternate
                            - (alternate + nextInterval) / 2.0);
                        if (alternativeError < actualError)
                            throw new Exception("A better count-preserving interval was available.");
                    }
                }
    }

    private static void AdjacentOperatingDaysMustNotOverlap()
    {
        var sunday = Day(Direction.Down, 0, new ServicePeriod(1380, 360, 13));
        Calendar.ValidateServiceDayChange(sunday, Day(Direction.Down, 1, new ServicePeriod(360, 420, 10)));
        Calendar.ValidateServiceDayChange(sunday, Day(Direction.Down, 1, new ServicePeriod(300, 360, 0)));
        Throws(delegate { Calendar.ValidateServiceDayChange(sunday,
            Day(Direction.Down, 1, new ServicePeriod(359, 420, 10))); }, "Sunday overnight overlaps Monday");
        var exactSunday = Day(Direction.Down, 0, new ServicePeriod(1380, 360, 15));
        var monday = Day(Direction.Down, 1, new ServicePeriod(360, 420, 10));
        Calendar.ValidateServiceDayChange(exactSunday, monday);
        Equal(Minutes(1785), Calendar.ExpandDay(exactSunday, monday)[27].Ticks,
            "the preceding service yields the shared boundary");
        Throws(delegate { Calendar.ValidateServiceDayChange(
            Day(Direction.Down, 6, new ServicePeriod(1380, 361, 15)),
            Day(Direction.Down, 0)); }, "06:01 is outside the next-day limit");
        Calendar.ValidateServiceDayChange(Day(Direction.Down, 6, new ServicePeriod(0, 1440, 10)),
            Day(Direction.Down, 0, new ServicePeriod(0, 1440, 10)));
        ServicePeriod importedMidnight = ServicePeriod.Imported(0, 360, 20, new[] {
            new LegacyDeparture(Minutes(1440), 0, 0, 0),
            new LegacyDeparture(Minutes(1460), 0, 0, 0) });
        Throws(delegate { Calendar.ValidateServiceDayChange(Day(Direction.Down, 6, importedMidnight),
            Day(Direction.Down, 0, new ServicePeriod(0, 1440, 10))); }, "legacy exact midnight departure overlaps next day");
    }

    private static void BalanceIsPerOperatingDay()
    {
        BalanceResult sunday = Calendar.ValidateOperatingDay(
            Day(Direction.Down, 0, new ServicePeriod(1430, 20, 7)),
            Day(Direction.Up, 0, new ServicePeriod(1430, 14, 7)));
        Equal(5, sunday.DownCount, "Sunday down count");
        Equal(4, sunday.UpCount, "Sunday up count");
        Equal(1, sunday.Difference, "Sunday difference");
        Equal(false, sunday.IsBalanced, "Sunday rejects imbalance");

        BalanceResult monday = Calendar.ValidateOperatingDay(Day(Direction.Down, 1, ServicePeriod.Single(Minutes(361))),
            Day(Direction.Up, 1, new ServicePeriod(365, 390, 25)));
        Equal(1, monday.Difference, "Monday difference");
        Equal(false, monday.IsBalanced, "Monday rejects imbalance independently");
        Throws(delegate { Calendar.ValidateOperatingDay(
            Day(Direction.Down, 0), Day(Direction.Up, 1)); }, "different ownership days");
    }

    private static void OffsetDirectionsCanBalance()
    {
        DaySchedule down = Day(Direction.Down, 1, new ServicePeriod(360, 380, 20));
        DaySchedule up = Day(Direction.Up, 1, new ServicePeriod(365, 390, 25));
        Equal(true, Calendar.ValidateOperatingDay(down, up).IsBalanced, "time offset is allowed");
        BalanceResult invalid = Calendar.ValidateOperatingDay(down, Day(Direction.Up, 1, ServicePeriod.Single(Minutes(365))));
        Equal(false, invalid.IsBalanced, "2 versus 1");
        Equal(2, invalid.DownCount, "downward count remains unchanged");
        Equal(1, invalid.UpCount, "upward count remains unchanged");
        Equal(true, Calendar.ValidateOperatingDay(Day(Direction.Down, 1), Day(Direction.Up, 1)).IsBalanced,
            "an empty day balances");
    }

    private static void PeriodBoundariesDoNotManufactureDepartures()
    {
        Departure[] departures = Calendar.ExpandDay(Day(Direction.Down, 1,
            new ServicePeriod(360, 370, 5), new ServicePeriod(370, 377, 6)));
        int[] expected = { 360, 365, 370, 376 };
        Equal(expected.Length, departures.Length, "adjacent periods and uneven ending");
        for (int index = 0; index < expected.Length; ++index)
            Equal(Minutes(expected[index]), departures[index].Ticks, "natural cadence");
        Equal(1, departures[2].PeriodIndex, "shared boundary belongs to the period that starts there");

        Departure[] midnight = Calendar.ExpandDay(Day(Direction.Down, 1, new ServicePeriod(1439, 1440, 1)));
        Equal(2, midnight.Length, "the last regular period keeps midnight without an operating successor");
        Equal(Minutes(1439), midnight[0].Ticks, "first minute");
    }

    private static void DefaultsAndInputValidation()
    {
        ServicePeriod[] periods = Calendar.CreateDefaultPeriods();
        int[] boundaries = { 0, 360, 450, 510, 600, 720, 840, 990, 1110, 1260, 1440 };
        Equal(10, periods.Length, "ten default periods");
        for (int index = 0; index < periods.Length; ++index)
        {
            Equal(boundaries[index], periods[index].StartMinute, "default start");
            Equal(boundaries[index + 1], periods[index].EndMinute, "default end");
        }
        Equal(0, Calendar.ExpandDay(Day(Direction.Down, 1, periods)).Length, "default stopped");
        Equal(1440, Calendar.ExpandDay(Day(Direction.Down, 1, Calendar.CreateDefaultPeriods(1)),
            Day(Direction.Down, 2, Calendar.CreateDefaultPeriods(1))).Length,
            "whole day with one minute headway");


        ServicePeriod[] maximum = new ServicePeriod[32];
        for (int index = 0; index < maximum.Length; index++)
            maximum[index] = new ServicePeriod(index, index + 1, 1);
        Equal(32, Day(Direction.Down, 1, maximum).Periods.Length, "32 periods accepted");
        int[][] expectedProfiles = { new[] {20,10,15,20,20,15,10,15,20},
            new[] {30,20,20,15,15,15,15,20,30}, new[] {10,6,8,12,12,10,8,12,20},
            new[] {20,15,12,10,10,10,12,15,20} };
        for (int profile = 0; profile < 4; profile++)
        {
            var preset = Calendar.CreateOperatingDefaults(profile % 2 == 0 ? 1 : 0, profile >= 2);
            Equal(10, preset.Length, "preset retains ten periods");
            Equal(0, preset[0].IntervalMinutes, "preset closed before six");
            Equal(1320, preset[9].EndMinute, "preset final end is 22:00");
            for (int index = 1; index < preset.Length; index++)
                Equal(expectedProfiles[profile][index-1], preset[index].IntervalMinutes, "preset interval");
        }

        ServicePeriod[] tooMany = new ServicePeriod[33];
        for (int index = 0; index < tooMany.Length; ++index)
            tooMany[index] = new ServicePeriod(index, index + 1, 1);
        Throws(delegate { Calendar.ExpandDay(Day(Direction.Down, 1, tooMany)); }, "thirty-third period");
        Throws(delegate { Calendar.ExpandDay(Day(Direction.Down, 1,
            new ServicePeriod(360, 380, 10), new ServicePeriod(365, 390, 10))); }, "overlapping service");
        Throws(delegate { Calendar.ExpandDay(Day(Direction.Down, 7)); }, "invalid weekday");
        Throws(delegate { new ServicePeriod(0, 60, -1); }, "negative interval");
        Throws(delegate { new ServicePeriod(800, 2241, 5); }, "longer than one day");

        long exact = Minutes(360) + 300000000;
        Departure[] single = Calendar.ExpandDay(Day(Direction.Up, 6, ServicePeriod.Single(exact)));
        Equal(1, single.Length, "single departure");
        Equal(exact, single[0].Ticks, "subminute single retained");
    }

    private static LegacyTimetable Legacy(int mask, int preferSize, uint configuration, params long[] rows)
    {
        // Deliberately disagree with the stored parameters. Rows drive native dispatch.
        return new LegacyTimetable(mask, Minutes(700), Minutes(900), Minutes(100), preferSize, configuration, rows);
    }

    private static void ImportUsesAuthoritativeRowsAndPreservesOffsets()
    {
        long exact = Minutes(360) + 150000000;
        LegacyTimetable first = Legacy(1, 1, 11, exact, exact, Minutes(1437), Minutes(1444));
        LegacyTimetable second = Legacy(1, 3, 33, exact);
        LegacyTimetable inactive = Legacy(2, 0, 0, Minutes(1110));
        ImportResult import = TimetableConversion.ImportLegacy(0, Direction.Down, new[] { first, second, inactive });
        Departure[] rows = Calendar.ExpandDay(import.Schedule);
        Equal(4, rows.Length, "same table duplicate ignored, distinct tables preserved");
        Equal(exact, rows[0].Ticks, "first source exact");
        Equal(exact, rows[1].Ticks, "second source exact");
        Equal(0, rows[0].LegacyTableIndex, "first table identity");
        Equal(1, rows[1].LegacyTableIndex, "second table identity");
        Equal(1, rows[0].PreferSize, "first table size");
        Equal(33U, rows[1].TrainConfiguration, "second table configuration");
        Equal(Minutes(1437), rows[2].Ticks, "late departure");
        Equal(Minutes(1444), rows[3].Ticks, "after midnight remains Sunday");
        Equal(0, rows[3].OperatingDay, "Sunday after midnight owner");
        Equal(true, import.Schedule.Periods[0].IsSingle, "00:00 to 06:00 has a single retained row");
        Equal(Minutes(1444), import.Schedule.Periods[0].SingleTicks, "single keeps its exact operating time");
        Equal(0, import.Schedule.Periods[2].IntervalMinutes, "empty import bucket remains stopped");
        Equal(Minutes(700), import.OriginalTables[0].StartTicks, "raw input parameters survive");
        Equal(4, import.OriginalTables[0].Rows.Length, "raw source contains all rows");
    }

    private static void ImportRoundsEffectiveIntervalsAcrossBuckets()
    {
        ImportResult import = TimetableConversion.ImportLegacy(1, Direction.Down, new[] {
            Legacy(2, 0, 0, Minutes(440), Minutes(465), Minutes(475)) });
        Equal(18, import.Schedule.Periods[2].IntervalMinutes, "25 and 10 minute intervals round 17.5 upward");
        Equal(3, import.Difference.OriginalCount, "original count before quantization");
        Equal(3, import.Difference.ConvertedCount, "the second bucket has only its first and last departures");
        Equal(Minutes(475), import.Difference.OriginalLastTicks.Value, "original end");
        Equal(Minutes(475), import.Difference.ConvertedLastTicks.Value, "import retains the actual endpoint");
        Equal(0L, import.Difference.MaxDeviationTicks.Value, "no departure to quantize between the retained endpoints");

        ImportResult separated = TimetableConversion.ImportLegacy(1, Direction.Down, new[] {
            Legacy(2, 0, 0, Minutes(10), Minutes(240)) });
        Equal(2, Calendar.ExpandDay(separated.Schedule).Length, "long gap even within one default bucket");
        Equal(Minutes(240), Calendar.ExpandDay(separated.Schedule)[1].Ticks, "second isolated departure");
    }

    private static void VehicleEditPreservesImportedDepartureIdentity()
    {
        long ticks = Minutes(360) + 300000000;
        ImportResult import = TimetableConversion.ImportLegacy(1, Direction.Down, new[] {
            Legacy(2, 1, 11, ticks), Legacy(2, 3, 33, ticks) });
        ServicePeriod[] edited = import.Schedule.Periods;
        edited[1] = edited[1].WithVehiclePreference(2, 22);
        Departure[] departures = Calendar.ExpandDay(Day(Direction.Down, 1, edited));
        Equal(2, departures.Length, "vehicle edit preserves an intentional duplicate");
        for (int index = 0; index < departures.Length; ++index)
        {
            Equal(ticks, departures[index].Ticks, "vehicle edit retains exact time");
            Equal(index, departures[index].LegacyTableIndex, "vehicle edit retains table identity");
            Equal(2, departures[index].PreferSize, "updated vehicle size");
            Equal(22U, departures[index].TrainConfiguration, "updated vehicle configuration");
        }
        Equal(3, Calendar.ExpandDay(import.Schedule)[1].PreferSize, "saving the draft does not mutate the original");

        ServicePeriod overnight = ServicePeriod.Single(Minutes(1440) + 300000000).WithVehiclePreference(1, 14);
        Equal(Minutes(1440) + 300000000, overnight.SingleTicks, "retain a regular exact departure after midnight");
        Equal(1, Calendar.ExpandDay(Day(Direction.Up, 1, overnight))[0].PreferSize, "ordinary period's size updates");
    }

    private static void ImportPreservesEachSourceTableOperatingRun()
    {
        // Sunday rows from Akiyama line 1. The other source stays active past
        // the night table's last departure and before the peak table begins.
        LegacyTimetable baseService = Legacy(65, 0, 0, Minutes(350), Minutes(575),
            Minutes(600), Minutes(625), Minutes(650), Minutes(675), Minutes(700), Minutes(725));
        LegacyTimetable night = Legacy(127, 1, 0, Minutes(0), Minutes(90), Minutes(180), Minutes(270));
        LegacyTimetable peak = Legacy(65, 0, 0, Minutes(640), Minutes(690), Minutes(740));
        ImportResult imported = TimetableConversion.ImportLegacy(0, Direction.Down, new[] { baseService, night, peak });
        Departure[] departures = Calendar.ExpandDay(imported.Schedule);
        Equal(88, imported.Schedule.Periods[0].IntervalMinutes, "night uses the existing bucket cadence");
        AssertImportedRow(departures, 1, Minutes(88), 1, 0, "non-anchor night departure remains rounded");
        AssertImportedRow(departures, 1, Minutes(270), 1, 0, "night table ends exactly at 04:30");
        AssertImportedRow(departures, 2, Minutes(640), 0, 0, "peak table starts exactly at 10:40");
        AssertImportedRow(departures, 0, Minutes(636), 0, 0, "10:36 grid departure belongs to the still active base table");

        // A bus overlays two services from one source table, with a long
        // interruption, variable trains, and an exact after-midnight endpoint.
        long firstEnd = Minutes(43) + Calendar.TicksPerMinute / 2;
        long secondStart = Minutes(244) + Calendar.TicksPerMinute / 2;
        long secondEnd = Minutes(256);
        long overnight = Minutes(1443) + Calendar.TicksPerMinute / 4;
        imported = TimetableConversion.ImportLegacy(0, Direction.Down, new[] {
            Legacy(1, 0, 0, Minutes(0), Minutes(60), Minutes(120), Minutes(180), Minutes(240),
                Minutes(300), Minutes(359), Minutes(1440), Minutes(1455)),
            Legacy(1, 2, 84, Minutes(17), Minutes(29), firstEnd, secondStart, Minutes(251), secondEnd, overnight),
            Legacy(2, 2, 84, Minutes(15)) });
        departures = Calendar.ExpandDay(imported.Schedule);
        AssertImportedRow(departures, 1, Minutes(17), 2, 84, "first run start");
        AssertImportedRow(departures, 1, firstEnd, 2, 84, "first run end retains fractional minute");
        AssertImportedRow(departures, 1, secondStart, 2, 84, "second run start retains fractional minute");
        AssertImportedRow(departures, 1, secondEnd, 2, 84, "second run end");
        AssertImportedRow(departures, 1, overnight, 2, 84, "single after midnight stays in its original operating day");
        foreach (Departure departure in departures)
        {
            if (departure.LegacyTableIndex == 1)
                Equal(true, (departure.Ticks >= Minutes(17) && departure.Ticks <= firstEnd) ||
                    (departure.Ticks >= secondStart && departure.Ticks <= secondEnd) || departure.Ticks == overnight,
                    "an imported table has no extra departures beyond its original continuous runs");
            Equal(0, departure.OperatingDay, "overnight import retains its operating day");
            Equal(false, departure.LegacyTableIndex == 2, "weekday mask still excludes inactive source tables");
        }
    }

    private static void AssertImportedRow(Departure[] rows, int table, long ticks, int size,
        uint configuration, string reason)
    {
        Departure expected = Array.Find(rows, delegate(Departure row)
        {
            return row.LegacyTableIndex == table && row.Ticks == ticks;
        });
        Equal(true, expected != null, reason);
        Equal(size, expected.PreferSize, reason + " vehicle size");
        Equal(configuration, expected.TrainConfiguration, reason + " train configuration");
    }

    private static void RoundedTimetablesKeepRareConfigurations()
    {
        ImportResult import = TimetableConversion.ImportLegacy(1, Direction.Down, new[] {
            Legacy(2, 4, 3833, Minutes(360), Minutes(364), Minutes(380)),
            Legacy(2, 4, 1234, Minutes(363)) });
        ServicePeriod mixed = import.Schedule.Periods[1];
        Equal(7, mixed.IntervalMinutes, "whole-minute import cadence");
        Equal(true, mixed.HasMixedVehiclePreferences, "import still reports mixed vehicles");
        Departure[] rounded = Calendar.ExpandDay(import.Schedule);
        Equal(Minutes(363), rounded[1].Ticks, "keep one original underserved train departure");
        Equal(1234U, rounded[1].TrainConfiguration, "rare configuration survives sampling");
        Equal(Minutes(367), rounded[2].Ticks, "remaining departures still round to the intended cadence");
    }

    private static LegacyTimetable[] ActiveTables(ProjectionResult result)
    {
        return Array.FindAll(result.Tables, delegate(LegacyTimetable table) { return table.Rows.Length > 0; });
    }

    private static DaySchedule Singles(int day, params int[] minutes)
    {
        ServicePeriod[] periods = new ServicePeriod[minutes.Length];
        for (int index = 0; index < minutes.Length; ++index)
            periods[index] = ServicePeriod.Single(Minutes(minutes[index]));
        return Day(Direction.Down, day, periods);
    }

    private static void ProjectionWeightsTheIntervalsInsteadOfTheDays()
    {
        ProjectionResult projection = TimetableConversion.ProjectLegacy(new[] {
            Day(Direction.Down, 1, new ServicePeriod(360, 390, 10, 2, 42)),
            Singles(2, 360, 390),
            Day(Direction.Down, 3),
            Singles(5, 480),
            Singles(6, 490),
            Singles(0, 500)
        });
        LegacyTimetable[] tables = ActiveTables(projection);
        Equal(4, tables.Length, "separate native weekday groups");
        Equal(6, tables[0].ActiveDays, "Wednesday and Thursday remain inactive");
        Equal(30, tables[0].WeekdayGroupDays, "Monday through Thursday group");
        Equal(Minutes(15), tables[0].IntervalTicks, "(3 * 10 + 30) / 4");
        Equal(2, tables[0].PreferSize, "predominant vehicle size kept");
        Equal(42U, tables[0].TrainConfiguration, "predominant vehicle configuration kept");
        Equal(32, tables[1].ActiveDays, "Friday");
        Equal(64, tables[2].ActiveDays, "Saturday");
        Equal(1, tables[3].ActiveDays, "Sunday");
        Equal(3, projection.DayDifferences[1].ConvertedCount, "Monday actually dispatches three");
        Equal(3, projection.DayDifferences[2].ConvertedCount, "Tuesday actually dispatches three");
        Equal(0, projection.DayDifferences[3].ConvertedCount, "Wednesday remains closed");
        Equal(Minutes(480), tables[1].Rows[0], "exact single first/last");
        Equal(tables[1].StartTicks, tables[1].EndTicks, "single stores same native start and end");
        Equal(Minutes(5), tables[1].IntervalTicks, "single has a positive interval");
        Equal(0, ActiveTables(TimetableConversion.ProjectLegacy(new DaySchedule[0])).Length, "all closed");
    }

    private static void ProjectionSeparatesLongInterruptions()
    {
        LegacyTimetable[] tables = ActiveTables(TimetableConversion.ProjectLegacy(new[] {
            Singles(1, 360, 370, 380, 1020, 1040)
        }));
        Equal(2, tables.Length, "only early and late service blocks");
        Equal(Minutes(10), tables[0].IntervalTicks, "early peak headway");
        Equal(Minutes(20), tables[1].IntervalTicks, "late peak headway");
        Equal(Minutes(380), tables[0].Rows[2], "early last departure");
        Equal(Minutes(1020), tables[1].Rows[0], "late first departure");

        int[] gaps = { 179, 180, 181 };
        int[] expectedTables = { 1, 2, 2 };
        for (int index = 0; index < gaps.Length; ++index)
            Equal(expectedTables[index], ActiveTables(TimetableConversion.ProjectLegacy(new[] {
                Singles(1, 360, 360 + gaps[index]) })).Length, "three hour edge");

        LegacyTimetable[] continuous = ActiveTables(TimetableConversion.ProjectLegacy(new[] {
            Day(Direction.Down, 1, new ServicePeriod(360, 420, 10), new ServicePeriod(420, 1020, 20),
                new ServicePeriod(1020, 1080, 10))
        }));
        Equal(1, continuous.Length, "continuous base table without overlapping peak tables");
        Equal(Minutes(15), continuous[0].IntervalTicks, "continuous weighted interval rounds once");
    }

    private static void StaggeredWeekdayWindowsDoNotFillLongDaySpecificClosures()
    {
        ProjectionResult projection = TimetableConversion.ProjectLegacy(new[] {
            Day(Direction.Down, 1, new ServicePeriod(360, 420, 10), new ServicePeriod(1020, 1080, 10)),
            Day(Direction.Down, 2, new ServicePeriod(360, 1080, 20))
        });
        bool mondayEarly = false;
        bool mondayLate = false;
        foreach (LegacyTimetable table in ActiveTables(projection))
        {
            if ((table.ActiveDays & 2) == 0)
                continue;
            foreach (long departure in table.Rows)
            {
                Equal(true, departure <= Minutes(420) || departure >= Minutes(1020),
                    "Monday retains its ten-hour closure despite continuous Tuesday");
                mondayEarly |= departure <= Minutes(420);
                mondayLate |= departure >= Minutes(1020);
            }
        }
        Equal(true, mondayEarly && mondayLate, "both Monday peaks still run");
        Equal(14, projection.DayDifferences[1].ConvertedCount, "Monday count despite Tuesday's overlap");
        Equal(37, projection.DayDifferences[2].ConvertedCount, "Tuesday remains continuous");
    }

    private static void ProjectionReportsRoundingAndPreservesActualLast()
    {
        long[] intervals = { Minutes(2), Minutes(7) + 300000000L, Minutes(12), Minutes(13) };
        long[] expected = { Minutes(5), Minutes(10), Minutes(10), Minutes(15) };
        for (int index = 0; index < intervals.Length; ++index)
        {
            long first = Minutes(360);
            LegacyTimetable table = ActiveTables(TimetableConversion.ProjectLegacy(new[] {
                Day(Direction.Down, 0, ServicePeriod.Single(first), ServicePeriod.Single(first + intervals[index]),
                    ServicePeriod.Single(first + 2 * intervals[index])) }))[0];
            Equal(expected[index], table.IntervalTicks, "nearest positive five-minute interval");
        }

        ProjectionResult result = TimetableConversion.ProjectLegacy(new[] { Singles(1, 360, 372, 384) });
        LegacyTimetable nonDividing = ActiveTables(result)[0];
        Equal(Minutes(384), nonDividing.EndTicks, "native endpoint");
        Equal(4, nonDividing.Rows.Length, "regular rows plus the last departure");
        Equal(Minutes(360), nonDividing.Rows[0], "actual first departure");
        Equal(Minutes(380), nonDividing.Rows[2], "interior follows the rounded cadence");
        Equal(Minutes(384), result.DayDifferences[1].ConvertedLastTicks.Value, "actual last departure retained");
        Equal(Minutes(4), result.DayDifferences[1].MaxDeviationTicks.Value, "time error");

        LegacyTimetable overnight = ActiveTables(TimetableConversion.ProjectLegacy(new[] {
            Day(Direction.Down, 0, new ServicePeriod(1430, 20, 7)) }))[0];
        Equal(Minutes(18), overnight.EndTicks, "legacy overnight wall-clock endpoint");
        Equal(Minutes(1458), overnight.Rows[overnight.Rows.Length - 1], "legacy overnight row retains owner and exact last time");
        PairedDay restored = TimetableConversion.RebuildPairedDay(0, new[] { overnight });
        Departure[] overnightRows = Calendar.ExpandDay(restored.Up);
        Equal(Minutes(1458), overnightRows[overnightRows.Length - 1].Ticks, "after-midnight last still exists after round trip");
        Equal(0, overnightRows[overnightRows.Length - 1].OperatingDay, "after-midnight last remains Sunday");
    }

    private static void ThreeMinuteSourceKeepsTheSixteenMinuteDeparture()
    {
        ProjectionResult saved = TimetableConversion.ProjectLegacy(new[] { Singles(5, 7, 10, 13, 16) });
        LegacyTimetable compatibility = ActiveTables(saved)[0];
        Equal(Minutes(5), compatibility.IntervalTicks, "legacy headway is rounded to five minutes");
        Equal(3, compatibility.Rows.Length, "four original departures become three");
        Equal(Minutes(7), compatibility.Rows[0], "saved first departure");
        Equal(Minutes(12), compatibility.Rows[1], "saved intermediate departure");
        Equal(Minutes(16), compatibility.Rows[2], "saved last departure");
        Equal(-1, saved.DayDifferences[5].CountChange, "departure count change reported");
        Equal(Minutes(2), saved.DayDifferences[5].MaxDeviationTicks.Value, "interior time error reported");

        PairedDay restored = TimetableConversion.RebuildPairedDay(5, saved.Tables);
        Departure[] down = Calendar.ExpandDay(restored.Down);
        Equal(3, down.Length, "reimport accounts for the irregular last interval");
        Equal(Minutes(7), down[0].Ticks, "restored first departure");
        Equal(Minutes(12), down[1].Ticks, "restored intermediate departure");
        Equal(Minutes(16), down[2].Ticks, "restored last departure");
        Equal(0, restored.Difference.CountChange, "no additional reimport departure loss");
        Equal(true, Calendar.ValidateOperatingDay(restored.Down, restored.Up).IsBalanced, "pair restored with equal counts");
    }

    private static void LegacyEditRebuildsOnlyTheAffectedOperatingDay()
    {
        LegacyTimetable monday = Legacy(2, 0, 0, Minutes(360), Minutes(370));
        LegacyTimetable friday = Legacy(32, 3, 17, Minutes(360), Minutes(370));
        LegacyTimetable changed = Legacy(32, 3, 17, Minutes(370), Minutes(390), Minutes(410));
        LegacyTimetable[] baseline = { monday, friday };
        LegacyTimetable[] edited = { monday, changed };
        Equal(true, TimetableConversion.LegacyDayMatches(1, baseline, edited), "unaffected Monday original fine rules");
        Equal(false, TimetableConversion.LegacyDayMatches(5, baseline, edited), "edited Friday detected");
        PairedDay pair = TimetableConversion.RebuildPairedDay(5, edited);
        Equal(true, Calendar.ValidateOperatingDay(pair.Down, pair.Up).IsBalanced, "rebuilt directions balance");
        Equal(3, Calendar.ExpandDay(pair.Up).Length, "rebuilt upward count follows edited downward schedule");
        Equal(Minutes(370), Calendar.ExpandDay(pair.Up)[0].Ticks, "rebuilt upward start");
        Equal(3, Calendar.ExpandDay(pair.Up)[0].PreferSize, "rebuilt source preference");
        Equal(true, TimetableConversion.LegacyDayMatches(5, edited, new[] { monday,
            Legacy(32, 3, 17, Minutes(410), Minutes(390), Minutes(370)) }), "row order does not change native effect");
    }

    private static void ThirtyTwoPeriodsProjectToLegacy()
    {
        var periods = new ServicePeriod[32];
        for (int i = 0; i < periods.Length; i++) periods[i] = new ServicePeriod(360 + i * 25, 380 + i * 25, 7, i % 4, 0);
        var day = Day(Direction.Down, 5, periods);
        var original = Calendar.ExpandDay(day);
        var projection = TimetableConversion.ProjectLegacy(new[] { day });
        var restored = Calendar.ExpandDay(TimetableConversion.ImportLegacy(5, Direction.Down, projection.Tables).Schedule);
        Equal(original[0].Ticks, restored[0].Ticks, "32 period legacy conversion first departure");
        Equal(original[original.Length-1].Ticks, restored[restored.Length-1].Ticks, "32 period legacy conversion last departure");
    }

    private static void GridImportKeepsTheEveningPhaseAndSharedEnds()
    {
        var table = new LegacyTimetable(2, Minutes(1245), Minutes(1385), Minutes(20), 3, 0,
            new[] { Minutes(1245), Minutes(1265), Minutes(1285), Minutes(1305),
                Minutes(1325), Minutes(1345), Minutes(1365), Minutes(1385) });
        DaySchedule fitted = TimetableConversion.ImportFittedDay(1, Direction.Down, new[] { table });
        Departure[] trips = Calendar.ExpandDay(fitted);
        Equal(Minutes(1385), trips[trips.Length - 1].Ticks, "old closing departure remains");
        foreach (Departure trip in trips)
            Equal(5L, (trip.Ticks / Calendar.TicksPerMinute) % 20, "old evening phase remains");

        DaySchedule day = Day(Direction.Down, 1, new ServicePeriod(840, 990, 10),
            new ServicePeriod(990, 1020, 10), new ServicePeriod(1020, 1110, 5),
            new ServicePeriod(1110, 1150, 10));
        DaySchedule afterSave = Calendar.TrimUnusedEnds(day, null);
        Equal(990, afterSave.Periods[0].EndMinute, "16:30 display endpoint");
        Equal(1110, afterSave.Periods[2].EndMinute, "18:30 display endpoint");
        int shared = 0;
        foreach (Departure trip in Calendar.ExpandDay(afterSave))
            if (trip.Ticks == Minutes(990)) { ++shared; Equal(1, trip.PeriodIndex, "later period owns seam"); }
        Equal(1, shared, "16:30 appears once");

        DaySchedule irregular = Day(Direction.Down, 1, new ServicePeriod(990, 1110, 11),
            new ServicePeriod(1110, 1150, 10));
        Equal(1100, Calendar.TrimUnusedEnds(irregular, null).Periods[0].EndMinute, "off-cadence end closes");
    }

    private static void VerifyExtractedTimetableFits(string path)
    {
        foreach (string row in File.ReadAllLines(path))
        {
            string[] columns = row.Split('|');
            int day = Int32.Parse(columns[1]);
            var tables = new List<LegacyTimetable>();
            foreach (string table in columns[2].Split(';'))
            {
                string[] fields = table.Split(':');
                var ticks = new List<long>();
                if (fields[1].Length > 0)
                    foreach (string minute in fields[1].Split(',')) ticks.Add(Minutes(Int32.Parse(minute)));
                tables.Add(new LegacyTimetable(1 << day, 0, 0, 0, Int32.Parse(fields[0]), 0, ticks));
            }
            DaySchedule fitted = TimetableConversion.ImportFittedDay(day, Direction.Down, tables.ToArray());
            if (fitted == null) throw new Exception("No fit for " + columns[0] + " day " + day);
            var actual = new List<string>();
            foreach (Departure trip in Calendar.ExpandDay(fitted))
                actual.Add((trip.Ticks / Calendar.TicksPerMinute) + ":" + trip.PreferSize);
            string value = String.Join(",", actual.ToArray());
            Equal(columns[3], value, columns[0] + " day " + day);
        }
    }

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0) VerifyExtractedTimetableFits(args[0]);
            GridImportKeepsTheEveningPhaseAndSharedEnds();
            ThirtyTwoPeriodsProjectToLegacy();
            SundayOwnsDeparturesAfterMidnight();
            SmoothingExhaustsCountPreservingIntervals();
            ImportedEditableTimesDriveDepartures();
            AdjacentOperatingDaysMustNotOverlap();
            BalanceIsPerOperatingDay();
            OffsetDirectionsCanBalance();
            PeriodBoundariesDoNotManufactureDepartures();
            DefaultsAndInputValidation();
            ImportUsesAuthoritativeRowsAndPreservesOffsets();
            ImportRoundsEffectiveIntervalsAcrossBuckets();
            ImportPreservesEachSourceTableOperatingRun();
            VehicleEditPreservesImportedDepartureIdentity();
            RoundedTimetablesKeepRareConfigurations();
            ProjectionWeightsTheIntervalsInsteadOfTheDays();
            ProjectionSeparatesLongInterruptions();
            StaggeredWeekdayWindowsDoNotFillLongDaySpecificClosures();
            ProjectionReportsRoundingAndPreservesActualLast();
            ThreeMinuteSourceKeepsTheSixteenMinuteDeparture();
            LegacyEditRebuildsOnlyTheAffectedOperatingDay();
            Console.WriteLine("Bus service calendar fixtures passed.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
