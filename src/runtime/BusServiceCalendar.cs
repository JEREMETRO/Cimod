using System;
using System.Collections.Generic;

namespace CIM2.Bus
{
    public enum Direction
    {
        Down = 0,
        Up = 1
    }

    public sealed class LegacyDeparture
    {
        public readonly long Ticks;
        public readonly int PreferSize;
        public readonly uint TrainConfiguration;
        public readonly int LegacyTableIndex;

        public LegacyDeparture(long ticks, int preferSize, uint trainConfiguration, int legacyTableIndex)
        {
            if (ticks < 0 || ticks >= 2 * Calendar.TicksPerDay)
                throw new ArgumentOutOfRangeException("ticks");
            if (legacyTableIndex < 0)
                throw new ArgumentOutOfRangeException("legacyTableIndex");
            Ticks = ticks;
            PreferSize = preferSize;
            TrainConfiguration = trainConfiguration;
            LegacyTableIndex = legacyTableIndex;
        }

        internal static int Compare(LegacyDeparture first, LegacyDeparture second)
        {
            int time = first.Ticks.CompareTo(second.Ticks);
            return time != 0 ? time : first.LegacyTableIndex.CompareTo(second.LegacyTableIndex);
        }
    }

    public sealed class ServicePeriod
    {
        internal const int FirstOnly = Int32.MaxValue;
        internal const int FirstAndLast = Int32.MaxValue - 1;
        private const long ServiceGap = 3 * TimeSpan.TicksPerHour;
        public readonly int StartMinute;
        public readonly int EndMinute;
        public readonly int IntervalMinutes;
        public readonly long StartTicks;
        public readonly long EndTicks;
        public readonly int PreferSize;
        public readonly uint TrainConfiguration;
        internal readonly LegacyDeparture[] ImportedRows;
        internal readonly LegacyDeparture[] VehiclePattern;
        internal readonly LegacyDeparture[] HeadwaySourceRows;

        public ServicePeriod(int startMinute, int endMinute, int intervalMinutes)
            : this(startMinute, endMinute, intervalMinutes, 0, 0)
        {
        }

        public ServicePeriod(int startMinute, int endMinute, int intervalMinutes, int preferSize, uint trainConfiguration)
            : this(ValidateStartMinute(startMinute), NormalizeEndMinute(startMinute, endMinute),
                intervalMinutes, preferSize, trainConfiguration, null)
        {
        }

        private ServicePeriod(long startTicks, long endTicks, int intervalMinutes, int preferSize,
            uint trainConfiguration, LegacyDeparture[] importedRows)
            : this(startTicks, endTicks, intervalMinutes, preferSize, trainConfiguration, importedRows, null)
        {
        }

        private ServicePeriod(long startTicks, long endTicks, int intervalMinutes, int preferSize,
            uint trainConfiguration, LegacyDeparture[] importedRows, LegacyDeparture[] vehiclePattern)
            : this(startTicks, endTicks, intervalMinutes, preferSize, trainConfiguration, importedRows, vehiclePattern, null)
        {
        }

        private ServicePeriod(long startTicks, long endTicks, int intervalMinutes, int preferSize, uint trainConfiguration,
            LegacyDeparture[] importedRows, LegacyDeparture[] vehiclePattern, LegacyDeparture[] headwaySourceRows)
        {
            if (startTicks < 0 || startTicks >= 2 * Calendar.TicksPerDay)
                throw new ArgumentOutOfRangeException("startTicks");
            if (endTicks < startTicks || endTicks - startTicks > Calendar.TicksPerDay
                || endTicks >= 2 * Calendar.TicksPerDay)
                throw new ArgumentOutOfRangeException("endTicks");
            if (intervalMinutes < 0)
                throw new ArgumentOutOfRangeException("intervalMinutes");

            StartTicks = startTicks;
            EndTicks = endTicks;
            StartMinute = (int)(startTicks / Calendar.TicksPerMinute);
            EndMinute = (int)(endTicks / Calendar.TicksPerMinute);
            IntervalMinutes = intervalMinutes;
            PreferSize = preferSize;
            TrainConfiguration = trainConfiguration;
            ImportedRows = importedRows;
            VehiclePattern = vehiclePattern;
            HeadwaySourceRows = headwaySourceRows;
        }

        public LegacyDeparture[] LegacyDepartures
        {
            get { return ImportedRows == null ? null : (LegacyDeparture[])ImportedRows.Clone(); }
        }

        public bool HasMixedVehiclePreferences
        {
            get
            {
                LegacyDeparture[] rows = VehiclePattern ?? HeadwaySourceRows ?? ImportedRows;
                if (rows == null) return false;
                foreach (LegacyDeparture row in rows)
                    if (row.PreferSize != PreferSize || row.TrainConfiguration != TrainConfiguration) return true;
                return false;
            }
        }

        public bool IsSingle
        {
            get
            {
                if (ImportedRows != null)
                    return ImportedRows.Length == 1;
                return IntervalMinutes == FirstOnly || StartTicks == EndTicks && IntervalMinutes > 0;
            }
        }

        public long SingleTicks
        {
            get
            {
                if (!IsSingle)
                    throw new InvalidOperationException("The period does not contain a single departure.");
                return ImportedRows == null ? StartTicks : ImportedRows[0].Ticks;
            }
        }

        public static ServicePeriod Single(long ticks)
        {
            return Exact(ticks, ticks, 1, 0, 0);
        }

        public static ServicePeriod Exact(long startTicks, long endTicks, int intervalMinutes,
            int preferSize, uint trainConfiguration)
        {
            return new ServicePeriod(startTicks, endTicks, intervalMinutes, preferSize, trainConfiguration, null);
        }

        public ServicePeriod WithVehiclePreference(int preferSize, uint trainConfiguration)
        {
            return new ServicePeriod(StartTicks, EndTicks, IntervalMinutes, preferSize, trainConfiguration,
                UpdateVehicleRows(ImportedRows, preferSize, trainConfiguration), null,
                UpdateVehicleRows(HeadwaySourceRows, preferSize, trainConfiguration));
        }

        // Vehicle sizes 0..3 are shared. A custom consist is local to the
        // original mode, including rows retained for a later headway edit.
        internal ServicePeriod WithoutTrainConfiguration()
        {
            int size = PreferSize >= 0 && PreferSize <= 3 ? PreferSize : 0;
            LegacyDeparture[] rows = WithoutTrainConfigurations(ImportedRows);
            LegacyDeparture[] pattern = WithoutTrainConfigurations(VehiclePattern);
            LegacyDeparture[] original = WithoutTrainConfigurations(HeadwaySourceRows);
            if (size == PreferSize && TrainConfiguration == 0 && rows == ImportedRows &&
                pattern == VehiclePattern && original == HeadwaySourceRows) return this;
            var result = new ServicePeriod(StartTicks, EndTicks, IntervalMinutes, size, 0, rows, pattern, original);
            // A pattern made up of different custom consists can become uniform.
            // The save format represents uniform periods without a pattern.
            if (pattern != null && !result.HasMixedVehiclePreferences)
                return Exact(StartTicks, EndTicks, IntervalMinutes, size, 0);
            return result;
        }

        private static LegacyDeparture[] WithoutTrainConfigurations(LegacyDeparture[] rows)
        {
            if (rows == null) return null;
            LegacyDeparture[] result = rows;
            for (int i = 0; i < rows.Length; i++)
            {
                LegacyDeparture row = rows[i];
                int size = row.PreferSize >= 0 && row.PreferSize <= 3 ? row.PreferSize : 0;
                if (row.TrainConfiguration == 0 && row.PreferSize == size) continue;
                if (result == rows) result = (LegacyDeparture[])rows.Clone();
                result[i] = new LegacyDeparture(row.Ticks, size, 0, row.LegacyTableIndex);
            }
            return result;
        }

        internal ServicePeriod WithEndOfService(long end)
        {
            return new ServicePeriod(StartTicks, end, IntervalMinutes, PreferSize, TrainConfiguration,
                ImportedRows, VehiclePattern, HeadwaySourceRows);
        }

        internal ServicePeriod WithLargestVehiclePreference()
        {
            int size = PreferSize;
            uint configuration = TrainConfiguration;
            LegacyDeparture[] rows = VehiclePattern ?? HeadwaySourceRows ?? ImportedRows;
            if (rows != null)
                foreach (LegacyDeparture row in rows)
                    if (row.PreferSize > size)
                    {
                        size = row.PreferSize;
                        configuration = row.TrainConfiguration;
                    }
            return HasMixedVehiclePreferences ? WithVehiclePreference(size, configuration) : this;
        }

        private static LegacyDeparture[] UpdateVehicleRows(LegacyDeparture[] rows, int preferSize, uint trainConfiguration)
        {
            if (rows == null) return null;
            var updatedRows = new LegacyDeparture[rows.Length];
            for (int index = 0; index < updatedRows.Length; ++index)
            {
                LegacyDeparture old = rows[index];
                updatedRows[index] = new LegacyDeparture(old.Ticks, preferSize, trainConfiguration, old.LegacyTableIndex);
            }
            return updatedRows;
        }

        public ServicePeriod WithTiming(int startMinute, int endMinute, int intervalMinutes)
        {
            return WithTiming(startMinute, endMinute, intervalMinutes, true, true);
        }

        internal ServicePeriod WithTiming(int startMinute, int endMinute, int intervalMinutes, bool changeStart, bool changeEnd)
        {
            LegacyDeparture[] original = HeadwaySourceRows ?? ImportedRows;
            bool hasImportedDepartures = original != null && original.Length != 0;
            if (hasImportedDepartures && !changeStart && !changeEnd)
                return WithImportedHeadway(original, intervalMinutes);

            long start = changeStart ? ValidateEditableStart(startMinute)
                : hasImportedDepartures ? original[0].Ticks : StartTicks;
            long end = changeEnd ? NormalizeEndMinute(startMinute, endMinute)
                : hasImportedDepartures ? original[original.Length - 1].Ticks : EndTicks;
            if (end < start) throw new ArgumentException("结束时间早于该段实际开始时间。");
            LegacyDeparture[] pattern = HasMixedVehiclePreferences ? VehiclePattern ?? original : null;
            return new ServicePeriod(start, end, intervalMinutes, PreferSize, TrainConfiguration, null, pattern);
        }

        private ServicePeriod WithImportedHeadway(LegacyDeparture[] original, int intervalMinutes)
        {
            if (intervalMinutes == 0)
                return new ServicePeriod(StartTicks, EndTicks, 0, PreferSize, TrainConfiguration,
                    new LegacyDeparture[0], null, original);
            if (intervalMinutes < 0) throw new ArgumentOutOfRangeException("intervalMinutes");
            var departures = new List<LegacyDeparture>();
            int first = 0;
            while (first < original.Length)
            {
                int next = first + 1;
                while (next < original.Length && original[next].Ticks / Calendar.TicksPerDay ==
                    original[first].Ticks / Calendar.TicksPerDay && original[next].Ticks - original[next - 1].Ticks <= ServiceGap)
                    next++;
                RetimeBlock(original, first, next, intervalMinutes * Calendar.TicksPerMinute, departures);
                first = next;
            }
            return Imported(StartMinute, EndMinute, intervalMinutes, departures).WithHeadwaySource(original);
        }

        internal ServicePeriod WithHeadwaySource(LegacyDeparture[] original)
        {
            if (ImportedRows == null || original == null || original.Length == 0)
                throw new ArgumentException("A preserved service range requires original departures.", "original");
            return new ServicePeriod(StartTicks, EndTicks, IntervalMinutes, PreferSize, TrainConfiguration,
                ImportedRows, null, original);
        }

        private static void RetimeBlock(LegacyDeparture[] original, int first, int next, long headway, List<LegacyDeparture> departures)
        {
            var sources = new Dictionary<int, List<LegacyDeparture>>();
            for (int index = first; index < next; index++)
            {
                LegacyDeparture row = original[index];
                List<LegacyDeparture> source;
                if (!sources.TryGetValue(row.LegacyTableIndex, out source))
                {
                    source = new List<LegacyDeparture>();
                    sources.Add(row.LegacyTableIndex, source);
                }
                source.Add(row);
            }

            var anchors = new Dictionary<long, bool>();
            foreach (List<LegacyDeparture> source in sources.Values)
            {
                for (int index = 0; index < source.Count; index++)
                {
                    LegacyDeparture row = source[index];
                    if (index > 0 && index + 1 < source.Count && row.Ticks - source[index - 1].Ticks <= ServiceGap
                        && source[index + 1].Ticks - row.Ticks <= ServiceGap) continue;
                    departures.Add(row);
                    anchors[row.Ticks] = true;
                }
            }

            for (long ticks = original[first].Ticks + headway; ticks < original[next - 1].Ticks; ticks += headway)
            {
                if (anchors.ContainsKey(ticks)) continue;
                LegacyDeparture nearest = null;
                long distance = Int64.MaxValue;
                for (int index = first; index < next; index++)
                {
                    LegacyDeparture row = original[index];
                    long candidate = Math.Abs(ticks - row.Ticks);
                    if (candidate >= distance || !CoversServiceTime(sources[row.LegacyTableIndex], ticks)) continue;
                    nearest = row;
                    distance = candidate;
                }
                if (nearest != null)
                    departures.Add(new LegacyDeparture(ticks, nearest.PreferSize, nearest.TrainConfiguration, nearest.LegacyTableIndex));
            }
        }

        private static bool CoversServiceTime(List<LegacyDeparture> source, long ticks)
        {
            int first = 0;
            int end = source.Count;
            while (first < end)
            {
                int middle = first + (end - first) / 2;
                if (source[middle].Ticks == ticks) return true;
                if (source[middle].Ticks < ticks) first = middle + 1;
                else end = middle;
            }
            return first > 0 && first < source.Count && source[first].Ticks - source[first - 1].Ticks <= ServiceGap;
        }

        internal static ServicePeriod WithVehiclePattern(long start, long end, int interval, int size,
            uint configuration, LegacyDeparture[] pattern)
        {
            if (pattern == null || pattern.Length < 2 || pattern[0].PreferSize != size ||
                pattern[0].TrainConfiguration != configuration)
                throw new ArgumentException("A vehicle pattern must preserve the first departure's vehicle preference.", "pattern");
            var period = new ServicePeriod(start, end, interval, size, configuration, null, pattern);
            if (!period.HasMixedVehiclePreferences)
                throw new ArgumentException("A vehicle pattern must contain multiple preferences.", "pattern");
            return period;
        }

        // The nominal period stays editable even when the source has multiple
        // native tables or separate before- and after-midnight portions in a bucket.
        public static ServicePeriod Imported(int startMinute, int endMinute, int intervalMinutes,
            IEnumerable<LegacyDeparture> departures)
        {
            if (departures == null)
                throw new ArgumentNullException("departures");
            long start = ValidateStartMinute(startMinute);
            long end = NormalizeEndMinute(startMinute, endMinute);
            if (end <= start || end > Calendar.TicksPerDay)
                throw new ArgumentOutOfRangeException("endMinute");

            List<LegacyDeparture> rows = new List<LegacyDeparture>();
            foreach (LegacyDeparture departure in departures)
            {
                if (departure == null)
                    throw new ArgumentException("Imported departures cannot be null.", "departures");
                long wallTicks = departure.Ticks % Calendar.TicksPerDay;
                if (wallTicks < start || wallTicks >= end)
                    throw new ArgumentException("An imported departure falls outside its service bucket.", "departures");
                rows.Add(departure);
            }
            rows.Sort(LegacyDeparture.Compare);
            for (int index = 1; index < rows.Count; ++index)
                if (LegacyDeparture.Compare(rows[index - 1], rows[index]) == 0)
                    throw new ArgumentException("An imported departure occurs more than once in one native table.", "departures");
            if ((rows.Count == 0) != (intervalMinutes == 0))
                throw new ArgumentException("An active imported period requires a positive displayed interval.", "intervalMinutes");

            int preferSize = rows.Count == 0 ? 0 : rows[0].PreferSize;
            uint trainConfiguration = rows.Count == 0 ? 0 : rows[0].TrainConfiguration;
            return new ServicePeriod(start, end, intervalMinutes, preferSize, trainConfiguration, rows.ToArray());
        }

        private static long ValidateStartMinute(int minute)
        {
            if (minute < 0 || minute >= Calendar.MinutesPerDay)
                throw new ArgumentOutOfRangeException("startMinute");
            return minute * Calendar.TicksPerMinute;
        }

        private static long ValidateEditableStart(int minute)
        {
            if (minute < 0 || minute > Calendar.MinutesPerDay + 360)
                throw new ArgumentOutOfRangeException("startMinute");
            return minute * Calendar.TicksPerMinute;
        }

        private static long NormalizeEndMinute(int start, int end)
        {
            if (end < 0 || end >= 2 * Calendar.MinutesPerDay)
                throw new ArgumentOutOfRangeException("endMinute");
            if (end < start)
                end += Calendar.MinutesPerDay;
            return end * Calendar.TicksPerMinute;
        }
    }

    public sealed class DaySchedule
    {
        public readonly Direction Direction;
        // Uses the native timetable flag index: Sunday = 0, Saturday = 6.
        public readonly int OperatingDay;
        private readonly ServicePeriod[] m_periods;

        public DaySchedule(Direction direction, int operatingDay, IEnumerable<ServicePeriod> periods)
        {
            if (direction != Direction.Down && direction != Direction.Up)
                throw new ArgumentOutOfRangeException("direction");
            Calendar.CheckOperatingDay(operatingDay);
            if (periods == null)
                throw new ArgumentNullException("periods");
            List<ServicePeriod> validated = new List<ServicePeriod>();
            foreach (ServicePeriod period in periods)
            {
                if (period == null)
                    throw new ArgumentException("Service periods cannot be null.", "periods");
                if (validated.Count == Calendar.MaxPeriods)
                    throw new ArgumentException("An operating day accepts at most 32 service periods.", "periods");
                validated.Add(period);
            }

            Direction = direction;
            OperatingDay = operatingDay;
            m_periods = validated.ToArray();
        }

        public ServicePeriod[] Periods { get { return (ServicePeriod[])m_periods.Clone(); } }

        internal int PeriodCount { get { return m_periods.Length; } }

        internal ServicePeriod PeriodAt(int index)
        {
            return m_periods[index];
        }
    }

    public sealed class Departure
    {
        public readonly Direction Direction;
        public readonly int OperatingDay;
        // Offsets are relative to the start of the owning day, including after midnight.
        public readonly long Ticks;
        public readonly int PeriodIndex;
        public readonly int PreferSize;
        public readonly uint TrainConfiguration;
        public readonly int LegacyTableIndex;

        internal Departure(DaySchedule day, long ticks, int periodIndex, int preferSize, uint trainConfiguration,
            int legacyTableIndex)
        {
            Direction = day.Direction;
            OperatingDay = day.OperatingDay;
            Ticks = ticks;
            PeriodIndex = periodIndex;
            PreferSize = preferSize;
            TrainConfiguration = trainConfiguration;
            LegacyTableIndex = legacyTableIndex;
        }
    }

    public sealed class BalanceResult
    {
        public readonly int OperatingDay;
        public readonly int DownCount;
        public readonly int UpCount;

        internal BalanceResult(int operatingDay, int downCount, int upCount)
        {
            OperatingDay = operatingDay;
            DownCount = downCount;
            UpCount = upCount;
        }

        public int Difference { get { return Math.Abs(DownCount - UpCount); } }
        public bool IsBalanced { get { return DownCount == UpCount; } }
    }

    internal sealed class TimetableConflict : ArgumentException
    {
        internal const string SameDay = "本线路当日时刻表存在重叠时段，请检查时刻表设置！";
        internal const string PreviousDay = "本线路当日时刻表与前日存在重叠时段，请检查时刻表设置！";
        internal const string FollowingDay = "本线路当日跨日时段与次日时刻表重叠，请检查时刻表设置！";

        internal TimetableConflict(string message) : base(message) { }
    }

    public static class Calendar
    {
        public const int DaysPerWeek = 7;
        public const int MinutesPerDay = 1440;
        public const int MaxPeriods = 32;
        public const long TicksPerMinute = TimeSpan.TicksPerMinute;
        public const long TicksPerDay = TimeSpan.TicksPerDay;
        internal static int NextDay(int day) { return (day + 1) % DaysPerWeek; }

        private static readonly int[] DefaultBoundaries = { 0, 360, 450, 510, 600, 720, 840, 990, 1110, 1260, 1440 };

        public static ServicePeriod[] CreateDefaultPeriods()
        {
            return CreateDefaultPeriods(0);
        }

        public static ServicePeriod[] CreateDefaultPeriods(int intervalMinutes)
        {
            ServicePeriod[] periods = new ServicePeriod[DefaultBoundaries.Length - 1];
            for (int index = 0; index < periods.Length; ++index)
                periods[index] = new ServicePeriod(DefaultBoundaries[index], DefaultBoundaries[index + 1], intervalMinutes);
            return periods;
        }

        public static ServicePeriod[] CreateOperatingDefaults(int day)
        {
            return CreateOperatingDefaults(day, false);
        }

        public static ServicePeriod[] CreateOperatingDefaults(int day, bool highDemand)
        {
            CheckOperatingDay(day);
            bool weekday = day >= 1 && day <= 5;
            int[] intervals = highDemand
                ? (weekday ? new[] { 10, 6, 8, 12, 12, 10, 8, 12, 20 }
                    : new[] { 20, 15, 12, 10, 10, 10, 12, 15, 20 })
                : (weekday ? new[] { 20, 10, 15, 20, 20, 15, 10, 15, 20 }
                    : new[] { 30, 20, 20, 15, 15, 15, 15, 20, 30 });
            var periods = CreateDefaultPeriods();
            for (int i = 1; i < periods.Length; i++)
                periods[i] = new ServicePeriod(DefaultBoundaries[i], i == 9 ? 1320 : DefaultBoundaries[i + 1], intervals[i - 1]);
            return periods;
        }

        public static Departure[] ExpandDay(DaySchedule day)
        {
            return ExpandDay(day, null);
        }

        internal static Departure[] ExpandDay(DaySchedule day, DaySchedule next)
        {
            if (day == null)
                throw new ArgumentNullException("day");
            List<Departure> departures = new List<Departure>();
            for (int index = 0; index < day.PeriodCount; ++index)
            {
                ServicePeriod period = day.PeriodAt(index);
                if (period.IntervalMinutes == 0)
                    continue;
                if (period.ImportedRows != null)
                {
                    foreach (LegacyDeparture departure in period.ImportedRows)
                        departures.Add(new Departure(day, departure.Ticks, index, departure.PreferSize,
                            departure.TrainConfiguration, departure.LegacyTableIndex));
                    continue;
                }

                long last = ValidateAndGetLastTick(day, next, index);
                if (period.IntervalMinutes == ServicePeriod.FirstOnly || period.IntervalMinutes == ServicePeriod.FirstAndLast)
                {
                    departures.Add(new Departure(day, period.StartTicks, index, period.PreferSize, period.TrainConfiguration, -1));
                    if (period.IntervalMinutes == ServicePeriod.FirstAndLast && last == period.EndTicks && last > period.StartTicks)
                        departures.Add(new Departure(day, last, index, period.PreferSize, period.TrainConfiguration, -1));
                    continue;
                }
                long interval = period.IntervalMinutes * TicksPerMinute;
                int departureIndex = 0;
                for (long ticks = period.StartTicks; ticks <= last; ticks += interval)
                {
                    LegacyDeparture[] fleet = period.VehiclePattern;
                    LegacyDeparture choice = fleet == null ? null : fleet[departureIndex++ % fleet.Length];
                    departures.Add(new Departure(day, ticks, index, choice == null ? period.PreferSize : choice.PreferSize,
                        choice == null ? period.TrainConfiguration : choice.TrainConfiguration, -1));
                }
            }
            departures.Sort(CompareDepartures);
            for (int index = 1; index < departures.Count; ++index)
            {
                Departure previous = departures[index - 1];
                Departure following = departures[index];
                if (previous.Ticks == following.Ticks && (previous.LegacyTableIndex < 0
                    || previous.LegacyTableIndex == following.LegacyTableIndex))
                    throw new TimetableConflict(TimetableConflict.SameDay);
            }
            return departures.ToArray();
        }

        internal static DaySchedule TrimUnusedEnds(DaySchedule day, DaySchedule next)
        {
            ServicePeriod[] periods = day.Periods;
            var last = new long[periods.Length];
            foreach (Departure departure in ExpandDay(day, next))
                last[departure.PeriodIndex] = departure.Ticks;
            for (int i = 0; i < periods.Length; ++i)
            {
                ServicePeriod period = periods[i];
                if (period.IntervalMinutes == 0 || period.ImportedRows != null || last[i] >= period.EndTicks)
                    continue;
                long interval = period.IntervalMinutes * TicksPerMinute;
                bool scheduledEnd = period.IntervalMinutes == ServicePeriod.FirstAndLast ||
                    (period.IntervalMinutes != ServicePeriod.FirstOnly && (period.EndTicks - period.StartTicks) % interval == 0);
                bool covered = scheduledEnd && ValidateAndGetLastTick(day, next, i) < period.EndTicks;
                if (!covered) periods[i] = period.WithEndOfService(last[i]);
            }
            return new DaySchedule(day.Direction, day.OperatingDay, periods);
        }

        private struct ServiceWindow
        {
            internal readonly long Start, End;
            internal readonly ServicePeriod Period;

            internal ServiceWindow(long start, long end, ServicePeriod period)
            {
                Start = start;
                End = end;
                Period = period;
            }
        }

        internal static void ValidateServiceDayChange(DaySchedule previous, DaySchedule current)
        {
            List<ServiceWindow> morning = null;
            foreach (ServiceWindow earlier in ServiceWindows(previous, true))
            {
                if (morning == null) morning = ServiceWindows(current, false);
                foreach (ServiceWindow later in morning)
                {
                    long first = Math.Max(earlier.Start, later.Start);
                    long last = Math.Min(earlier.End, later.End);
                    if (first > last) continue;
                    if (first < last || (first > earlier.Start && first < earlier.End)
                        || (first > later.Start && first < later.End)
                        || (DepartsAt(previous, current, earlier.Period, first + TicksPerDay)
                            && DepartsAt(current, null, later.Period, first)))
                        throw new TimetableConflict(TimetableConflict.PreviousDay);
                }
            }
        }

        private static List<ServiceWindow> ServiceWindows(DaySchedule day, bool carry)
        {
            const long LatestEnd = TicksPerDay + 6 * TimeSpan.TicksPerHour;
            // Use concrete windows in the injected CLR2 assembly. An iterator
            // generates explicit generic interfaces the Unity Mono loader rejects.
            var windows = new List<ServiceWindow>();
            for (int i = 0; i < day.PeriodCount; i++)
            {
                ServicePeriod period = day.PeriodAt(i);
                if (carry && period.EndTicks > LatestEnd)
                    throw new ArgumentException("跨日时段的结束时间不得晚于次日 06:00。");
                if (period.IntervalMinutes == 0) continue;
                if (period.ImportedRows != null)
                {
                    // Imported buckets store clock ranges. Individual records carry the day offset.
                    foreach (LegacyDeparture row in period.ImportedRows)
                    {
                        if (carry && row.Ticks > LatestEnd)
                            throw new ArgumentException("跨日时段的结束时间不得晚于次日 06:00。");
                        if ((row.Ticks >= TicksPerDay) != carry) continue;
                        long tick = row.Ticks % TicksPerDay;
                        windows.Add(new ServiceWindow(tick, tick, period));
                    }
                }
                else if (carry)
                {
                    if (period.EndTicks > TicksPerDay || (period.IsSingle && period.EndTicks == TicksPerDay))
                        windows.Add(new ServiceWindow(Math.Max(0, period.StartTicks - TicksPerDay),
                            period.EndTicks - TicksPerDay, period));
                }
                else if (period.StartTicks < TicksPerDay)
                    windows.Add(new ServiceWindow(period.StartTicks, Math.Min(period.EndTicks, TicksPerDay), period));
            }
            return windows;
        }

        private static bool DepartsAt(DaySchedule day, DaySchedule next, ServicePeriod period, long ticks)
        {
            // Expansion applies the established shared-end and exact imported-row rules.
            foreach (Departure departure in ExpandDay(day, next))
                if (departure.Ticks == ticks && day.PeriodAt(departure.PeriodIndex) == period) return true;
            return false;
        }

        internal static void ValidateServiceWeek(DaySchedule[] week)
        {
            for (int day = 0; day < week.Length; day++)
                ValidateServiceDayChange(week[day], week[(day + 1) % week.Length]);
        }

        public static BalanceResult ValidateOperatingDay(DaySchedule down, DaySchedule up)
        {
            return ValidateOperatingDay(down, up, null, null);
        }

        internal static BalanceResult ValidateOperatingDay(DaySchedule down, DaySchedule up, DaySchedule nextDown, DaySchedule nextUp)
        {
            if (down == null)
                throw new ArgumentNullException("down");
            if (up == null)
                throw new ArgumentNullException("up");
            if (down.Direction != Direction.Down || up.Direction != Direction.Up || down.OperatingDay != up.OperatingDay)
                throw new ArgumentException("Balance requires one schedule per direction of the same operating day.");
            return new BalanceResult(down.OperatingDay, ExpandDay(down, nextDown).Length, ExpandDay(up, nextUp).Length);
        }

        internal static void CheckOperatingDay(int day)
        {
            if (day < 0 || day >= DaysPerWeek)
                throw new ArgumentOutOfRangeException("operatingDay");
        }

        private static long ValidateAndGetLastTick(DaySchedule day, DaySchedule next, int index)
        {
            ServicePeriod period = day.PeriodAt(index);
            bool sharedEnd = false;
            for (int otherIndex = 0; otherIndex < day.PeriodCount; ++otherIndex)
            {
                if (index == otherIndex)
                    continue;
                ServicePeriod other = day.PeriodAt(otherIndex);
                if (other.IntervalMinutes == 0) continue;
                if (period.StartTicks != period.EndTicks && StartsAt(other, period.EndTicks)) sharedEnd = true;
                if (other.ImportedRows != null) continue;
                if (period.StartTicks == other.StartTicks
                    || (period.StartTicks < other.EndTicks && other.StartTicks < period.EndTicks))
                    throw new TimetableConflict(TimetableConflict.SameDay);
            }
            if (!sharedEnd && next != null && period.EndTicks >= TicksPerDay && period.StartTicks != period.EndTicks)
                for (int i = 0; i < next.PeriodCount; i++)
                    if (StartsAt(next.PeriodAt(i), period.EndTicks - TicksPerDay)) { sharedEnd = true; break; }
            return sharedEnd ? period.EndTicks - 1 : period.EndTicks;
        }

        private static bool StartsAt(ServicePeriod period, long time)
        {
            if (period.IntervalMinutes == 0) return false;
            if (period.ImportedRows != null) return period.ImportedRows.Length != 0 && period.ImportedRows[0].Ticks == time;
            return period.StartTicks == time;
        }

        internal static int CompareDepartures(Departure first, Departure second)
        {
            int time = first.Ticks.CompareTo(second.Ticks);
            if (time != 0)
                return time;
            int source = first.LegacyTableIndex.CompareTo(second.LegacyTableIndex);
            if (source != 0)
                return source;
            return first.PeriodIndex.CompareTo(second.PeriodIndex);
        }
    }
}
