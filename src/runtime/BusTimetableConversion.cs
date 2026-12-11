using System;
using System.Collections.Generic;

namespace CIM2.Bus
{
    public enum LegacyTableRole
    {
        Source,
        Base,
        MorningPeak,
        EveningPeak,
        ServiceBlock,
        Empty
    }

    public sealed class LegacyTimetable
    {
        public readonly int ActiveDays;
        public readonly int WeekdayGroupDays;
        public readonly long StartTicks;
        public readonly long EndTicks;
        public readonly long IntervalTicks;
        public readonly int PreferSize;
        public readonly uint TrainConfiguration;
        public readonly LegacyTableRole Role;
        private readonly long[] m_rows;
        internal readonly long[] EffectiveRows;

        public LegacyTimetable(int activeDays, long startTicks, long endTicks, long intervalTicks,
            int preferSize, uint trainConfiguration, IEnumerable<long> rows)
            : this(activeDays, 0, startTicks, endTicks, intervalTicks, preferSize, trainConfiguration,
                LegacyTableRole.Source, rows)
        {
        }

        internal LegacyTimetable(int activeDays, int weekdayGroupDays, long startTicks, long endTicks,
            long intervalTicks, int preferSize, uint trainConfiguration, LegacyTableRole role, IEnumerable<long> rows)
        {
            if (rows == null)
                throw new ArgumentNullException("rows");
            ActiveDays = activeDays;
            WeekdayGroupDays = weekdayGroupDays;
            StartTicks = startTicks;
            EndTicks = endTicks;
            IntervalTicks = intervalTicks;
            PreferSize = preferSize;
            TrainConfiguration = trainConfiguration;
            Role = role;
            m_rows = new List<long>(rows).ToArray();
            EffectiveRows = NormalizeRows(m_rows);
        }

        public long[] Rows { get { return (long[])m_rows.Clone(); } }

        private static long[] NormalizeRows(long[] original)
        {
            long[] sorted = (long[])original.Clone();
            Array.Sort(sorted);
            List<long> effective = new List<long>(sorted.Length);
            foreach (long ticks in sorted)
            {
                if (ticks < 0 || ticks >= 2 * Calendar.TicksPerDay)
                    throw new ArgumentOutOfRangeException("rows", "Native departures must belong to the service day or the next day.");
                if (effective.Count == 0 || effective[effective.Count - 1] != ticks)
                    effective.Add(ticks);
            }
            return effective.ToArray();
        }
    }

    public sealed class ConversionDifference
    {
        public readonly int OriginalCount;
        public readonly int ConvertedCount;
        public readonly long? OriginalFirstTicks;
        public readonly long? OriginalLastTicks;
        public readonly long? ConvertedFirstTicks;
        public readonly long? ConvertedLastTicks;
        // Maximum distance to the nearest departure, measured in both directions
        // so extra departures across a closed window count towards the error as well.
        public readonly long? MaxDeviationTicks;

        internal ConversionDifference(long[] original, long[] converted)
        {
            OriginalCount = original.Length;
            ConvertedCount = converted.Length;
            if (original.Length > 0)
            {
                OriginalFirstTicks = original[0];
                OriginalLastTicks = original[original.Length - 1];
            }
            if (converted.Length > 0)
            {
                ConvertedFirstTicks = converted[0];
                ConvertedLastTicks = converted[converted.Length - 1];
            }
            if (original.Length > 0 && converted.Length > 0)
                MaxDeviationTicks = Math.Max(MaxNearestDistance(original, converted), MaxNearestDistance(converted, original));
        }

        public int CountChange { get { return ConvertedCount - OriginalCount; } }

        private static long MaxNearestDistance(long[] original, long[] converted)
        {
            long maximum = 0;
            int nearest = 0;
            foreach (long ticks in original)
            {
                while (nearest + 1 < converted.Length
                    && Math.Abs(ticks - converted[nearest + 1]) <= Math.Abs(ticks - converted[nearest]))
                    ++nearest;
                maximum = Math.Max(maximum, Math.Abs(ticks - converted[nearest]));
            }
            return maximum;
        }
    }

    public sealed class ImportResult
    {
        public readonly DaySchedule Schedule;
        public readonly ConversionDifference Difference;
        private readonly LegacyTimetable[] m_originalTables;

        internal ImportResult(DaySchedule schedule, LegacyTimetable[] originalTables, ConversionDifference difference)
        {
            Schedule = schedule;
            m_originalTables = originalTables;
            Difference = difference;
        }

        public LegacyTimetable[] OriginalTables { get { return (LegacyTimetable[])m_originalTables.Clone(); } }
    }

    public sealed class ProjectionResult
    {
        private readonly LegacyTimetable[] m_tables;
        private readonly ConversionDifference[] m_dayDifferences;

        internal ProjectionResult(LegacyTimetable[] tables, ConversionDifference[] dayDifferences)
        {
            m_tables = tables;
            m_dayDifferences = dayDifferences;
        }

        public LegacyTimetable[] Tables { get { return (LegacyTimetable[])m_tables.Clone(); } }
        // Native weekday order: Sunday = 0, Saturday = 6.
        public ConversionDifference[] DayDifferences { get { return (ConversionDifference[])m_dayDifferences.Clone(); } }
    }

    public sealed class PairedDay
    {
        public readonly DaySchedule Down;
        public readonly DaySchedule Up;
        public readonly ConversionDifference Difference;

        internal PairedDay(ImportResult imported)
        {
            Down = imported.Schedule;
            Up = new DaySchedule(Direction.Up, Down.OperatingDay, Down.Periods);
            Difference = imported.Difference;
        }
    }

    public static class TimetableConversion
    {
        private const long StopThreshold = 180 * Calendar.TicksPerMinute;
        private static readonly int[] WeekdayGroups = { 30, 32, 64, 1 };

        private struct IntervalSample
        {
            public long TotalTicks;
            public int Count;

            public void Add(long interval)
            {
                if (interval > 0 && interval < StopThreshold)
                {
                    TotalTicks += interval;
                    ++Count;
                }
            }
        }

        private sealed class OperatingBlock
        {
            public readonly int Day;
            public readonly Departure[] Departures;
            public readonly int Start;
            public readonly int End;

            public OperatingBlock(int day, Departure[] departures, int start, int end)
            {
                Day = day;
                Departures = departures;
                Start = start;
                End = end;
            }

            public long FirstTicks { get { return Departures[Start].Ticks; } }
            public long LastTicks { get { return Departures[End - 1].Ticks; } }
            public long EarliestStart { get { return Start == 0 ? 0 : FirstTicks; } }
            public long LatestEnd { get { return End == Departures.Length ? 2 * Calendar.TicksPerDay - 1 : LastTicks; } }

            public LegacyTableRole Role
            {
                get
                {
                    if (Start == 0)
                        return End == Departures.Length ? LegacyTableRole.Base : LegacyTableRole.MorningPeak;
                    return End == Departures.Length ? LegacyTableRole.EveningPeak : LegacyTableRole.ServiceBlock;
                }
            }
        }

        private sealed class ProjectionBlock
        {
            public readonly List<OperatingBlock> Runs = new List<OperatingBlock>();
            public readonly long FirstTicks;
            public long LastTicks;
            public int ActiveDays;
            public LegacyTableRole Role;
            private long m_latestEnd;

            public ProjectionBlock(OperatingBlock run)
            {
                FirstTicks = run.FirstTicks;
                m_latestEnd = run.LatestEnd;
                Role = run.Role;
                Include(run);
            }

            public void Include(OperatingBlock run)
            {
                LastTicks = Math.Max(LastTicks, run.LastTicks);
                m_latestEnd = Math.Min(m_latestEnd, run.LatestEnd);
                ActiveDays |= 1 << run.Day;
                if (Role != run.Role)
                    Role = LegacyTableRole.ServiceBlock;
                Runs.Add(run);
            }

            public bool CanInclude(OperatingBlock run)
            {
                return run.FirstTicks <= LastTicks && run.EarliestStart <= FirstTicks
                    && Math.Max(LastTicks, run.LastTicks) <= Math.Min(m_latestEnd, run.LatestEnd)
                    && (ActiveDays & (1 << run.Day)) == 0;
            }
        }

        public static ImportResult ImportLegacy(int operatingDay, Direction direction, IEnumerable<LegacyTimetable> tables)
        {
            Calendar.CheckOperatingDay(operatingDay);
            LegacyTimetable[] original = ReadTables(tables);
            List<LegacyDeparture> legacyDay = CollectLegacyDay(operatingDay, original);
            ServicePeriod[] periods = Calendar.CreateDefaultPeriods();
            List<LegacyDeparture>[] buckets = new List<LegacyDeparture>[periods.Length];
            IntervalSample[] samples = new IntervalSample[periods.Length];
            for (int index = 0; index < periods.Length; ++index)
                buckets[index] = new List<LegacyDeparture>();

            for (int index = 0; index < legacyDay.Count; ++index)
            {
                LegacyDeparture departure = legacyDay[index];
                int bucket = FindBucket(periods, departure.Ticks);
                buckets[bucket].Add(departure);
                if (index > 0)
                    samples[bucket].Add(departure.Ticks - legacyDay[index - 1].Ticks);
            }

            for (int index = 0; index < periods.Length; ++index)
            {
                List<LegacyDeparture> source = buckets[index];
                if (source.Count == 0)
                    continue;
                ServicePeriod period = periods[index];
                int minutes = (int)RoundInterval(samples[index], Calendar.TicksPerMinute);
                periods[index] = ServicePeriod.Imported(period.StartMinute, period.EndMinute, minutes,
                    ApproximateBucket(source, original, minutes));
            }

            DaySchedule schedule = new DaySchedule(direction, operatingDay, periods);
            return new ImportResult(schedule, original,
                new ConversionDifference(TicksFromLegacy(legacyDay), TicksFromCalendar(Calendar.ExpandDay(schedule))));
        }

        public static PairedDay RebuildPairedDay(int operatingDay, IEnumerable<LegacyTimetable> tables)
        {
            return new PairedDay(ImportLegacy(operatingDay, Direction.Down, tables));
        }

        internal static DaySchedule UseEditablePeriods(DaySchedule day)
        {
            ServicePeriod[] periods = day.Periods;
            var legacy = new List<LegacyDeparture>();
            foreach (ServicePeriod period in periods)
                if (period.ImportedRows != null) legacy.AddRange(period.ImportedRows);
            legacy.Sort(LegacyDeparture.Compare);
            var blocks = new Dictionary<long, long[]>();
            var neighbourHeadways = new Dictionary<long, long>();
            for (int first = 0; first < legacy.Count; )
            {
                int next = first + 1;
                while (next < legacy.Count && legacy[next].Ticks - legacy[next - 1].Ticks < StopThreshold) ++next;
                long[] block = { legacy[first].Ticks, legacy[next - 1].Ticks };
                for (; first < next; ++first)
                {
                    long tick = legacy[first].Ticks;
                    blocks[tick] = block;
                    if (first + 1 < next && tick < legacy[first + 1].Ticks)
                        neighbourHeadways[tick] = legacy[first + 1].Ticks - tick;
                }
            }
            var editable = new List<ServicePeriod>();
            var serviceEnds = new Dictionary<ServicePeriod, long>();
            var terminalPeriods = new Dictionary<ServicePeriod, bool>();
            bool converted = false;
            foreach (ServicePeriod bucket in periods)
            {
                LegacyDeparture[] rows = bucket.ImportedRows;
                if (rows == null)
                {
                    editable.Add(bucket);
                    continue;
                }
                converted = true;
                if (rows.Length == 0)
                {
                    editable.Add(ServicePeriod.Exact(bucket.StartTicks, bucket.EndTicks, 0,
                        bucket.PreferSize, bucket.TrainConfiguration));
                    continue;
                }
                int start = 0;
                while (start < rows.Length)
                {
                    int end = start + 1;
                    LegacyDeparture largest = rows[start];
                    long[] block = blocks[rows[start].Ticks];
                    while (end < rows.Length && rows[end].Ticks / Calendar.TicksPerDay == rows[start].Ticks / Calendar.TicksPerDay
                        && rows[end].Ticks <= block[1])
                    {
                        if (rows[end].PreferSize > largest.PreferSize) largest = rows[end];
                        ++end;
                    }
                    long offset = rows[start].Ticks / Calendar.TicksPerDay * Calendar.TicksPerDay;
                    long first = Math.Max(bucket.StartTicks + offset, block[0]);
                    long last = Math.Min(bucket.EndTicks + offset, block[1]);
                    bool endsService = rows[end - 1].Ticks == block[1];
                    int headway = bucket.IntervalMinutes;
                    long nextGap;
                    // A block starting with a single native trip in its first
                    // bucket has no interval sample in that bucket.
                    if (headway == 1 && rows[start].Ticks == rows[end - 1].Ticks && rows[start].Ticks == block[0]
                        && neighbourHeadways.TryGetValue(block[0], out nextGap))
                        headway = (int)Math.Max(1, (nextGap + Calendar.TicksPerMinute / 2) / Calendar.TicksPerMinute);
                    long gap = headway * Calendar.TicksPerMinute;
                    int interval = first == last ? ServicePeriod.FirstOnly
                        : last - first < gap ? (endsService ? ServicePeriod.FirstAndLast : ServicePeriod.FirstOnly)
                        : headway;
                    if (endsService && interval < ServicePeriod.FirstAndLast && (last - first) % gap != 0)
                    {
                        // Keep the regular grid and the original final trip.
                        // The last two departures form a short, editable period.
                        long tail = last - (last - first) % gap;
                        AddImportedPeriod(editable, serviceEnds, terminalPeriods,
                            ServicePeriod.Exact(first, tail, interval, largest.PreferSize, largest.TrainConfiguration), block[1], true);
                        AddImportedPeriod(editable, serviceEnds, terminalPeriods,
                            ServicePeriod.Exact(tail, last, ServicePeriod.FirstAndLast, largest.PreferSize, largest.TrainConfiguration),
                            block[1], true);
                    }
                    else
                    {
                        ServicePeriod period = ServicePeriod.Exact(first, last, interval, largest.PreferSize, largest.TrainConfiguration);
                        AddImportedPeriod(editable, serviceEnds, terminalPeriods, period, block[1], endsService);
                    }
                    start = end;
                }
            }
            if (!converted) return day;
            editable.Sort(delegate(ServicePeriod first, ServicePeriod second) { return first.StartTicks.CompareTo(second.StartTicks); });
            ServicePeriod nextPeriod = null;
            long nextServiceEnd = -1;
            for (int index = editable.Count - 1; index >= 0; --index)
            {
                ServicePeriod period = editable[index];
                if (period.IntervalMinutes == 0) continue;
                long serviceEnd;
                bool imported = serviceEnds.TryGetValue(period, out serviceEnd);
                if (imported && nextPeriod != null && nextServiceEnd == serviceEnd && !terminalPeriods.ContainsKey(period))
                    editable[index] = SmoothHeadway(period, nextPeriod);
                nextPeriod = editable[index];
                nextServiceEnd = imported ? serviceEnd : -1;
            }
            return new DaySchedule(day.Direction, day.OperatingDay, editable);
        }

        private static void AddImportedPeriod(List<ServicePeriod> periods, Dictionary<ServicePeriod, long> serviceEnds,
            Dictionary<ServicePeriod, bool> terminal, ServicePeriod period, long serviceEnd, bool endsService)
        {
            periods.Add(period);
            serviceEnds.Add(period, serviceEnd);
            if (endsService) terminal.Add(period, true);
        }

        internal static ServicePeriod SmoothHeadway(ServicePeriod period, ServicePeriod next)
        {
            if (period.IntervalMinutes <= 0 || period.IntervalMinutes >= ServicePeriod.FirstAndLast
                || next.IntervalMinutes == 0 || next.IntervalMinutes == ServicePeriod.FirstOnly
                || period.EndTicks > next.StartTicks || next.StartTicks - period.EndTicks >= StopThreshold
                || period.StartTicks >= period.EndTicks)
                return period;

            long minute = Calendar.TicksPerMinute;
            long nominal = period.IntervalMinutes * minute;
            long nextHeadway = next.IntervalMinutes == ServicePeriod.FirstAndLast
                ? next.EndTicks - next.StartTicks : next.IntervalMinutes * minute;
            if (nextHeadway <= 0) return period;

            // The next period owns the shared boundary. Solve for the integer
            // interval range that keeps the same number of departures before it.
            long available = period.EndTicks - period.StartTicks;
            if (period.EndTicks == next.StartTicks) --available;
            long steps = available / nominal;
            if (steps == 0) return period;
            int lowest = (int)(available / ((steps + 1) * minute)) + 1;
            int highest = (int)(available / (steps * minute));
            int best = period.IntervalMinutes;
            long bestError = SeamError(period.StartTicks, next.StartTicks, steps, nominal, nextHeadway);
            for (int candidate = lowest; candidate <= highest; ++candidate)
            {
                long error = SeamError(period.StartTicks, next.StartTicks, steps, candidate * minute, nextHeadway);
                if (error < bestError || error == bestError &&
                    Math.Abs(candidate - period.IntervalMinutes) < Math.Abs(best - period.IntervalMinutes))
                {
                    best = candidate;
                    bestError = error;
                }
            }
            return best == period.IntervalMinutes ? period : ServicePeriod.Exact(
                period.StartTicks, period.EndTicks, best, period.PreferSize, period.TrainConfiguration);
        }

        private static long SeamError(long start, long nextStart, long steps, long interval, long nextInterval)
        {
            long gap = nextStart - (start + steps * interval);
            return Math.Abs(2 * gap - interval - nextInterval);
        }

        public static bool LegacyDayMatches(int operatingDay, IEnumerable<LegacyTimetable> baseline,
            IEnumerable<LegacyTimetable> current)
        {
            Calendar.CheckOperatingDay(operatingDay);
            LegacyTimetable[] before = ActiveTables(operatingDay, ReadTables(baseline));
            LegacyTimetable[] after = ActiveTables(operatingDay, ReadTables(current));
            if (before.Length != after.Length)
                return false;
            for (int index = 0; index < before.Length; ++index)
                if (!SameTable(before[index], after[index]))
                    return false;
            return true;
        }

        public static ProjectionResult ProjectLegacy(IEnumerable<DaySchedule> down)
        {
            if (down == null)
                throw new ArgumentNullException("down");
            Departure[][] days = new Departure[Calendar.DaysPerWeek][];
            var schedules = new DaySchedule[Calendar.DaysPerWeek];
            foreach (DaySchedule day in down)
            {
                if (day == null || day.Direction != Direction.Down)
                    throw new ArgumentException("Legacy projection accepts only downward schedules.", "down");
                if (schedules[day.OperatingDay] != null)
                    throw new ArgumentException("An operating day occurs more than once.", "down");
                schedules[day.OperatingDay] = day;
            }

            for (int day = 0; day < days.Length; ++day)
                days[day] = schedules[day] == null ? new Departure[0] :
                    Calendar.ExpandDay(schedules[day], schedules[Calendar.NextDay(day)]);

            List<LegacyTimetable> tables = new List<LegacyTimetable>();
            ServicePeriod[] defaults = Calendar.CreateDefaultPeriods();
            foreach (int group in WeekdayGroups)
                ProjectGroup(group, days, defaults, tables);

            LegacyTimetable[] native = tables.ToArray();
            ConversionDifference[] differences = new ConversionDifference[days.Length];
            for (int day = 0; day < days.Length; ++day)
                differences[day] = new ConversionDifference(TicksFromCalendar(days[day]),
                    TicksFromLegacy(CollectLegacyDay(day, native)));
            return new ProjectionResult(native, differences);
        }

        private static LegacyTimetable[] ReadTables(IEnumerable<LegacyTimetable> tables)
        {
            if (tables == null)
                throw new ArgumentNullException("tables");
            LegacyTimetable[] copy = new List<LegacyTimetable>(tables).ToArray();
            foreach (LegacyTimetable table in copy)
                if (table == null)
                    throw new ArgumentException("Native tables cannot be null.", "tables");
            return copy;
        }

        private static LegacyTimetable[] ActiveTables(int operatingDay, LegacyTimetable[] tables)
        {
            int dayMask = 1 << operatingDay;
            return Array.FindAll(tables, delegate(LegacyTimetable table)
            {
                return (table.ActiveDays & dayMask) != 0 && table.EffectiveRows.Length > 0;
            });
        }

        private static bool SameTable(LegacyTimetable first, LegacyTimetable second)
        {
            if (first.StartTicks != second.StartTicks || first.EndTicks != second.EndTicks
                || first.IntervalTicks != second.IntervalTicks || first.PreferSize != second.PreferSize
                || first.TrainConfiguration != second.TrainConfiguration
                || first.EffectiveRows.Length != second.EffectiveRows.Length)
                return false;
            for (int index = 0; index < first.EffectiveRows.Length; ++index)
                if (first.EffectiveRows[index] != second.EffectiveRows[index])
                    return false;
            return true;
        }

        private static List<LegacyDeparture> CollectLegacyDay(int operatingDay, LegacyTimetable[] tables)
        {
            int dayMask = 1 << operatingDay;
            List<LegacyDeparture> departures = new List<LegacyDeparture>();
            for (int index = 0; index < tables.Length; ++index)
            {
                LegacyTimetable table = tables[index];
                if ((table.ActiveDays & dayMask) == 0)
                    continue;
                foreach (long ticks in table.EffectiveRows)
                    departures.Add(new LegacyDeparture(ticks, table.PreferSize, table.TrainConfiguration, index));
            }
            departures.Sort(LegacyDeparture.Compare);
            return departures;
        }

        private static int FindBucket(ServicePeriod[] defaults, long ticks)
        {
            long wallTicks = ticks % Calendar.TicksPerDay;
            for (int index = 0; index < defaults.Length; ++index)
                if (wallTicks < defaults[index].EndTicks)
                    return index;
            throw new ArgumentOutOfRangeException("ticks");
        }

        private static long RoundInterval(IntervalSample sample, long quantum)
        {
            if (sample.Count == 0)
                return 1;
            long divisor = quantum * sample.Count;
            return Math.Max(1, (sample.TotalTicks + divisor / 2) / divisor);
        }

        private static List<LegacyDeparture> ApproximateBucket(List<LegacyDeparture> source,
            LegacyTimetable[] tables, int minutes)
        {
            // Two native tables may intentionally leave at the same instant.
            // Keep these rows and their identities together rather than quantizing them out.
            for (int index = 1; index < source.Count; ++index)
                if (source[index - 1].Ticks == source[index].Ticks)
                    return source;

            long interval = minutes * Calendar.TicksPerMinute;
            List<LegacyDeparture> converted = new List<LegacyDeparture>();
            int start = 0;
            while (start < source.Count)
            {
                int end = start + 1;
                while (end < source.Count && source[end].Ticks - source[end - 1].Ticks < StopThreshold
                    && source[end].Ticks / Calendar.TicksPerDay == source[start].Ticks / Calendar.TicksPerDay)
                    ++end;

                int nearest = start;
                LegacyDeparture last = source[end - 1];
                for (long ticks = source[start].Ticks; ticks < last.Ticks; ticks += interval)
                {
                    while (nearest + 1 < end && Math.Abs(ticks - source[nearest + 1].Ticks) < Math.Abs(ticks - source[nearest].Ticks))
                        ++nearest;
                    LegacyDeparture original = CoveredSample(source, tables, start, end, nearest, ticks);
                    if (original != null)
                        converted.Add(new LegacyDeparture(ticks, original.PreferSize, original.TrainConfiguration,
                            original.LegacyTableIndex));
                }
                converted.Add(last);
                start = end;
            }
            PreserveSourceEndpoints(source, tables, converted);

            // Sampling a narrow original service can skip its only vehicle or
            // train configuration. Keep one original departure for each missed choice.
            var represented = new Dictionary<long, bool>();
            foreach (LegacyDeparture departure in converted) represented[PreferenceKey(departure)] = true;
            foreach (LegacyDeparture departure in source)
            {
                long key = PreferenceKey(departure);
                if (represented.ContainsKey(key)) continue;
                represented.Add(key, true);
                converted.Add(departure);
            }
            return converted;
        }

        private static LegacyDeparture CoveredSample(List<LegacyDeparture> source, LegacyTimetable[] tables,
            int start, int end, int nearest, long ticks)
        {
            LegacyDeparture closest = source[nearest];
            if (Covers(tables[closest.LegacyTableIndex].EffectiveRows, ticks))
                return closest;

            // A nearer timetable can be closed while another one still runs.
            // Sample that active table, or leave the instant unserved.
            closest = null;
            long distance = Int64.MaxValue;
            for (int index = start; index < end; ++index)
            {
                LegacyDeparture candidate = source[index];
                long delta = Math.Abs(ticks - candidate.Ticks);
                if (delta >= distance || !Covers(tables[candidate.LegacyTableIndex].EffectiveRows, ticks))
                    continue;
                closest = candidate;
                distance = delta;
            }
            return closest;
        }

        private static bool Covers(long[] rows, long ticks)
        {
            int index = Array.BinarySearch(rows, ticks);
            if (index >= 0)
                return true;
            int next = ~index;
            return next > 0 && next < rows.Length && rows[next] - rows[next - 1] < StopThreshold;
        }

        private static void PreserveSourceEndpoints(List<LegacyDeparture> source, LegacyTimetable[] tables,
            List<LegacyDeparture> converted)
        {
            int position = 0;
            int sampledCount = converted.Count;
            foreach (LegacyDeparture departure in source)
            {
                long[] rows = tables[departure.LegacyTableIndex].EffectiveRows;
                int index = Array.BinarySearch(rows, departure.Ticks);
                if (index > 0 && index + 1 < rows.Length &&
                    rows[index] - rows[index - 1] < StopThreshold &&
                    rows[index + 1] - rows[index] < StopThreshold)
                    continue;

                // Only scan the original sorted grid. Missing endpoints are
                // appended and the imported period orders all exact rows.
                while (position < sampledCount && converted[position].Ticks < departure.Ticks)
                    ++position;
                if (position < sampledCount && converted[position].Ticks == departure.Ticks)
                    converted[position] = departure;
                else
                    converted.Add(departure);
            }
        }

        private static long PreferenceKey(LegacyDeparture departure)
        {
            return ((long)departure.PreferSize << 32) | departure.TrainConfiguration;
        }

        private static void ProjectGroup(int group, Departure[][] days, ServicePeriod[] defaults, List<LegacyTimetable> tables)
        {
            List<OperatingBlock> runs = new List<OperatingBlock>();
            for (int day = 0; day < days.Length; ++day)
            {
                if ((group & (1 << day)) == 0)
                    continue;
                Departure[] departures = days[day];
                int start = 0;
                for (int end = 1; end <= departures.Length; ++end)
                {
                    if (end < departures.Length && departures[end].Ticks - departures[end - 1].Ticks < StopThreshold)
                        continue;
                    runs.Add(new OperatingBlock(day, departures, start, end));
                    start = end;
                }
            }
            if (runs.Count == 0)
            {
                tables.Add(new LegacyTimetable(group, group, 0, 0, 0, 0, 0, LegacyTableRole.Empty, new long[0]));
                return;
            }

            runs.Sort(CompareRuns);
            List<ProjectionBlock> blocks = new List<ProjectionBlock>();
            foreach (OperatingBlock run in runs)
            {
                // Combine overlapping weekday service windows without creating a
                // run through a long closed window on any participating day.
                ProjectionBlock current = blocks.Find(delegate(ProjectionBlock block) { return block.CanInclude(run); });
                if (current == null)
                    blocks.Add(new ProjectionBlock(run));
                else
                    current.Include(run);
            }
            foreach (ProjectionBlock block in blocks)
                tables.Add(ProjectBlock(block, group, defaults));
        }

        private static int CompareRuns(OperatingBlock first, OperatingBlock second)
        {
            int start = first.FirstTicks.CompareTo(second.FirstTicks);
            return start != 0 ? start : first.Day.CompareTo(second.Day);
        }

        private static LegacyTimetable ProjectBlock(ProjectionBlock block, int group, ServicePeriod[] defaults)
        {
            IntervalSample[] buckets = new IntervalSample[defaults.Length];
            Dictionary<long, int> preferences = new Dictionary<long, int>();
            int highestCount = 0;
            Departure selected = null;
            foreach (OperatingBlock run in block.Runs)
            {
                for (int index = run.Start; index < run.End; ++index)
                {
                    Departure departure = run.Departures[index];
                    if (index > run.Start)
                        buckets[FindBucket(defaults, departure.Ticks)].Add(departure.Ticks - run.Departures[index - 1].Ticks);
                    long key = ((long)departure.PreferSize << 32) | departure.TrainConfiguration;
                    int preferenceCount;
                    preferences.TryGetValue(key, out preferenceCount);
                    preferences[key] = ++preferenceCount;
                    if (preferenceCount > highestCount)
                    {
                        highestCount = preferenceCount;
                        selected = departure;
                    }
                }
            }
            IntervalSample aggregate = new IntervalSample();
            foreach (IntervalSample bucket in buckets)
            {
                aggregate.Count += bucket.Count;
                aggregate.TotalTicks += bucket.TotalTicks;
            }
            const long quantum = 5 * Calendar.TicksPerMinute;
            long interval = RoundInterval(aggregate, quantum) * quantum;
            List<long> rows = new List<long>();
            for (long ticks = block.FirstTicks; ticks < block.LastTicks; ticks += interval)
                rows.Add(ticks);
            // Native dispatch uses the saved rows. The rounded interval describes
            // the interior cadence; the last departure keeps its actual time.
            rows.Add(block.LastTicks);
            long end = block.FirstTicks == block.LastTicks ? block.FirstTicks : block.LastTicks % Calendar.TicksPerDay;
            return new LegacyTimetable(block.ActiveDays, group, block.FirstTicks, end, interval,
                selected.PreferSize, selected.TrainConfiguration, block.Role, rows);
        }

        private static long[] TicksFromLegacy(List<LegacyDeparture> departures)
        {
            long[] ticks = new long[departures.Count];
            for (int index = 0; index < ticks.Length; ++index)
                ticks[index] = departures[index].Ticks;
            return ticks;
        }

        private static long[] TicksFromCalendar(Departure[] departures)
        {
            long[] ticks = new long[departures.Length];
            for (int index = 0; index < ticks.Length; ++index)
                ticks[index] = departures[index].Ticks;
            return ticks;
        }
    }
}
