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

        private sealed class FitWindow
        {
            internal int Low, High;
            internal readonly List<LegacyDeparture> Rows = new List<LegacyDeparture>();
            internal int First { get { return Minute(Rows[0]); } }
            internal int Last { get { return Minute(Rows[Rows.Count - 1]); } }
            internal double Reference { get { return (Last - First) / (double)Math.Max(1, Rows.Count - 1); } }
        }

        private sealed class FitChoice
        {
            internal int Start, End, Interval;
            internal double Cost;
            internal FitChoice Previous;
        }

        private static int Minute(LegacyDeparture departure)
        {
            return (int)(departure.Ticks / Calendar.TicksPerMinute);
        }

        internal static DaySchedule ImportFittedDay(int day, Direction direction, LegacyTimetable[] tables)
        {
            return FitRawDay(day, direction, CollectLegacyDay(day, tables));
        }

        internal static DaySchedule FitPreservedLegacyDay(DaySchedule day)
        {
            var rows = new List<LegacyDeparture>();
            foreach (ServicePeriod period in day.Periods)
            {
                if (period.ImportedRows != null) rows.AddRange(period.ImportedRows);
                else if (period.IntervalMinutes != 0) return day;
            }
            if (rows.Count == 0) return day;
            rows.Sort(LegacyDeparture.Compare);
            return FitRawDay(day.OperatingDay, day.Direction, rows) ?? day;
        }

        private static DaySchedule FitRawDay(int day, Direction direction, List<LegacyDeparture> rows)
        {
            var periods = new List<ServicePeriod>();
            foreach (LegacyDeparture departure in rows)
                if (departure.Ticks % Calendar.TicksPerMinute != 0 ||
                    departure.Ticks > Calendar.TicksPerDay + 6 * TimeSpan.TicksPerHour)
                    return null;

            ServicePeriod[] defaults = Calendar.CreateDefaultPeriods();
            if (rows.Count == 0) return new DaySchedule(direction, day, defaults);
            int start = 0;
            while (start < rows.Count)
            {
                int end = start + 1;
                while (end < rows.Count && rows[end].Ticks - rows[end - 1].Ticks < StopThreshold) ++end;
                List<FitWindow> windows = ReadFitWindows(rows, start, end, defaults);
                if (!FitBlock(windows, periods, day >= 1 && day <= 5)) return null;
                start = end;
            }
            if (periods.Count > 32) return null;
            return new DaySchedule(direction, day, periods);
        }

        internal static void LinkFittedOperatingDays(DaySchedule[] week)
        {
            for (int day = 0; day < week.Length; ++day)
            {
                DaySchedule current = week[day];
                DaySchedule next = week[Calendar.NextDay(day)];
                var periods = current.Periods;
                if (periods.Length == 0 || next.PeriodCount == 0) continue;
                int last = periods.Length - 1;
                ServicePeriod final = periods[last];
                ServicePeriod following = next.PeriodAt(0);
                if (final.ImportedRows != null || final.IntervalMinutes <= 0
                    || final.IntervalMinutes >= ServicePeriod.FirstAndLast
                    || following.ImportedRows != null || following.IntervalMinutes == 0)
                    continue;
                long end = final.EndTicks + final.IntervalMinutes * Calendar.TicksPerMinute;
                if (end > Calendar.TicksPerDay + 6 * TimeSpan.TicksPerHour
                    || end != Calendar.TicksPerDay + following.StartTicks) continue;
                periods[last] = final.WithEndOfService(end);
                week[day] = new DaySchedule(current.Direction, current.OperatingDay, periods);
            }
        }

        private static List<FitWindow> ReadFitWindows(List<LegacyDeparture> rows, int start, int end, ServicePeriod[] defaults)
        {
            var windows = new List<FitWindow>();
            while (start < end)
            {
                int bucket = FindBucket(defaults, rows[start].Ticks);
                int midnight = Minute(rows[start]) / 1440 * 1440;
                var window = new FitWindow { Low = midnight + defaults[bucket].StartMinute, High = midnight + defaults[bucket].EndMinute };
                while (start < end && Minute(rows[start]) < window.High) window.Rows.Add(rows[start++]);
                int cut = FindCadenceChange(window);
                if (cut > window.Low && cut < window.High)
                {
                    var later = new FitWindow { Low = cut, High = window.High };
                    int index = window.Rows.FindIndex(delegate(LegacyDeparture row) { return Minute(row) >= cut; });
                    if (index > 0)
                    {
                        later.Rows.AddRange(window.Rows.GetRange(index, window.Rows.Count - index));
                        window.Rows.RemoveRange(index, window.Rows.Count - index);
                        window.High = cut;
                        windows.Add(window);
                        windows.Add(later);
                        continue;
                    }
                }
                windows.Add(window);
            }
            return windows;
        }

        private static int FindCadenceChange(FitWindow window)
        {
            int n = window.Rows.Count;
            var gaps = new int[Math.Max(0, n - 1)];
            for (int i = 0; i < gaps.Length; ++i) gaps[i] = Minute(window.Rows[i + 1]) - Minute(window.Rows[i]);
            if (gaps.Length >= 4 && gaps[0] * 1.65 <= gaps[1] && gaps[1] >= 30)
            {
                bool stable = true;
                for (int i = 2; i < gaps.Length; ++i) stable &= gaps[i] == gaps[1];
                if (stable) return RoundUpFive(Minute(window.Rows[2]));
            }
            double best = 0;
            int cut = -1;
            for (int i = 2; i < n - 1; ++i)
            {
                int low = Math.Max(0, i - 3), rightEnd = Math.Min(i + 3, gaps.Length);
                double a = MedianGap(gaps, low, i), b = MedianGap(gaps, i, rightEnd);
                if (Math.Min(a, b) < 1 || Math.Max(a, b) < 1.65 * Math.Min(a, b) || Math.Abs(a - b) < 4)
                    continue;
                if (rightEnd - i < 2 && Math.Abs(a - b) < 30) continue;
                if ((rightEnd - i >= 2 && !StableGaps(gaps, low, i, a)) || !StableGaps(gaps, i, rightEnd, b))
                    continue;
                double strength = Math.Abs(a - b) * Math.Min(i - low, rightEnd - i);
                if (strength <= best) continue;
                best = strength;
                cut = RoundUpFive(Minute(window.Rows[i]));
            }
            return cut;
        }

        private static bool StableGaps(int[] gaps, int start, int end, double median)
        {
            for (int i = start; i < end; ++i)
                if (Math.Abs(gaps[i] - median) > Math.Max(2, median * .25)) return false;
            return true;
        }

        private static double MedianGap(int[] gaps, int start, int end)
        {
            var sorted = new int[end - start];
            Array.Copy(gaps, start, sorted, 0, sorted.Length);
            Array.Sort(sorted);
            return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2.0;
        }

        private static int RoundUpFive(int minute) { return (minute + 4) / 5 * 5; }

        private static List<FitChoice> FitChoices(FitWindow w, bool first, bool last)
        {
            var options = new List<FitChoice>();
            if ((first && w.First % 5 != 0) || (last && w.Last % 5 != 0)) return options;
            int low = RoundUpFive(w.Low) - (w.Low % 1440 != 0 ? 5 : 0);
            int high = (w.High - 1) / 5 * 5 + (w.High % 1440 != 0 ? 5 : 0);
            int n = w.Rows.Count;
            for (int start = first ? w.First : low; start <= (first ? w.First : high); start += 5)
            {
                if (Math.Abs(start - w.First) > 20) continue;
                for (int end = last ? w.Last : start; end <= (last ? w.Last : high); end += 5)
                {
                    if (end < start || Math.Abs(end - w.Last) > 20) continue;
                    int span = end - start;
                    if ((span == 0 && n > 2) || (span != 0 && n == 1)) continue;
                    double shift = 0;
                    for (int i = 0; i < n; ++i)
                        shift += Math.Abs(start + span * i / (double)Math.Max(1, n - 1) - Minute(w.Rows[i]));
                    shift /= n;
                    if (shift > 18) continue;
                    int maxDifference = Math.Max(1, (int)Math.Round(n * .18));
                    for (int h = span == 0 ? 0 : 1; h <= span; ++h)
                    {
                        if (h > 0 && span % h != 0) continue;
                        int count = h == 0 ? 1 : span / h + 1;
                        if (Math.Abs(count - n) > maxDifference) continue;
                        int outside = (start < w.Low ? 1 : 0) + (end >= w.High ? 1 : 0);
                        options.Add(new FitChoice { Start = start, End = end, Interval = h,
                            Cost = 62.0 * Math.Abs(count - n) / n + shift * (n <= 3 ? 2.8 : 1.1) + outside * 1.5 });
                    }
                }
            }
            return options;
        }

        private static bool FitBlock(List<FitWindow> windows, List<ServicePeriod> output, bool weekday)
        {
            double[] trends = FitTrends(windows, weekday);
            List<FitChoice> previous = null;
            for (int i = 0; i < windows.Count; ++i)
            {
                List<FitChoice> choices = FitChoices(windows[i], i == 0, i == windows.Count - 1);
                if (i != 0)
                {
                    int old = windows[i].First - windows[i - 1].Last;
                    int maximum = old;
                    double change = trends[i] - trends[i - 1];
                    int direction = trends[i] == 0 || trends[i - 1] == 0 || Math.Abs(change) < .7 ? 0 : Math.Sign(change);
                    foreach (FitChoice option in choices)
                    {
                        double best = Double.PositiveInfinity;
                        foreach (FitChoice before in previous)
                        {
                            int gap = option.Start - before.End;
                            if (gap < 5 || gap > maximum) continue;
                            bool both = option.Interval > 0 && before.Interval > 0;
                            double target = both ? (option.Interval + before.Interval) / 2.0 : old;
                            int delta = option.Interval - before.Interval;
                            double shape = direction != 0 ? Math.Max(0, -direction * delta) * 2.4 : Math.Max(0, Math.Abs(delta) - 1) * .65;
                            double cost = before.Cost + 1.1 * Math.Abs(gap - target) + .65 * Math.Abs(gap - old)
                                + (both ? shape + .23 * Math.Abs(delta - (direction == 0 ? 0 : change)) : 0);
                            if (cost >= best) continue;
                            best = cost;
                            option.Previous = before;
                        }
                        option.Cost += best;
                    }
                    choices.RemoveAll(delegate(FitChoice option) { return Double.IsInfinity(option.Cost); });
                }
                if (choices.Count == 0) return false;
                previous = choices;
            }
            FitChoice pick = previous[0];
            foreach (FitChoice option in previous) if (option.Cost < pick.Cost) pick = option;
            var periods = new ServicePeriod[windows.Count];
            FitChoice next = null;
            for (int i = windows.Count - 1; i >= 0; --i)
            {
                LegacyDeparture largest = windows[i].Rows[0];
                foreach (LegacyDeparture row in windows[i].Rows) if (row.PreferSize > largest.PreferSize) largest = row;
                int end = pick.End;
                if (next != null && pick.Interval > 0 && end + pick.Interval == next.Start) end = next.Start;
                periods[i] = ServicePeriod.Exact(pick.Start * Calendar.TicksPerMinute, end * Calendar.TicksPerMinute,
                    pick.Interval > 0 ? pick.Interval : ServicePeriod.FirstOnly, largest.PreferSize, largest.TrainConfiguration);
                next = pick;
                pick = pick.Previous;
            }
            output.AddRange(periods);
            return true;
        }

        private static double[] FitTrends(List<FitWindow> windows, bool weekday)
        {
            var result = new double[windows.Count];
            var indexes = new List<int>();
            var raw = new List<double>();
            int noon = -1;
            for (int i = 0; i < windows.Count; ++i)
            {
                FitWindow w = windows[i];
                if (w.Rows.Count < 2) continue;
                if (w.Low >= 720 && noon < 0) noon = indexes.Count;
                indexes.Add(i);
                result[i] = w.Reference;
                raw.Add(Math.Log(Math.Max(1, w.Reference)));
            }
            if (indexes.Count < 4 || windows[indexes[indexes.Count - 1]].High - windows[indexes[0]].Low < 360)
                return result;
            var fitted = new List<double>();
            if (weekday && noon >= 3 && raw.Count - noon >= 3
                && windows[indexes[indexes.Count - 1]].Low >= 990 && windows[indexes[0]].Low < 450)
            {
                fitted.AddRange(FitPeak(raw.GetRange(0, noon)));
                fitted.AddRange(FitPeak(raw.GetRange(noon, raw.Count - noon)));
            }
            else fitted.AddRange(FitPeak(raw));
            for (int i = 0; i < fitted.Count; ++i) result[indexes[i]] = Math.Exp(fitted[i]);
            return result;
        }

        private static double[] FitPeak(List<double> raw)
        {
            double best = Double.PositiveInfinity;
            double[] winning = null;
            for (int peak = 0; peak < raw.Count; ++peak)
            {
                double[] left = FitMonotone(raw, 0, peak + 1, false);
                double[] right = FitMonotone(raw, peak, raw.Count - peak, true);
                var fit = new double[raw.Count];
                Array.Copy(left, fit, peak);
                Array.Copy(right, 1, fit, peak + 1, right.Length - 1);
                fit[peak] = Math.Min(left[peak], right[0]);
                double error = 0;
                for (int i = 0; i < fit.Length; ++i) error += (fit[i] - raw[i]) * (fit[i] - raw[i]);
                if (error >= best) continue;
                best = error;
                winning = fit;
            }
            return winning;
        }

        private static double[] FitMonotone(List<double> raw, int first, int size, bool increasing)
        {
            var sums = new double[size];
            var lengths = new int[size];
            int blocks = 0;
            int sign = increasing ? 1 : -1;
            for (int i = 0; i < size; ++i)
            {
                sums[blocks] = sign * raw[first + i];
                lengths[blocks++] = 1;
                while (blocks > 1 && sums[blocks - 2] / lengths[blocks - 2] > sums[blocks - 1] / lengths[blocks - 1])
                {
                    --blocks;
                    sums[blocks - 1] += sums[blocks];
                    lengths[blocks - 1] += lengths[blocks];
                }
            }
            var fit = new double[size];
            int index = 0;
            for (int i = 0; i < blocks; ++i)
                for (int j = 0; j < lengths[i]; ++j) fit[index++] = sign * sums[i] / lengths[i];
            return fit;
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
