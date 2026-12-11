using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CIM2.Bus
{
    public sealed class SavedLineSchedule
    {
        public readonly uint LineId;
        public readonly string VehicleTypeId;
        public readonly uint MainDepotId;
        public readonly uint SecondaryDepotId;
        public readonly int SplitStopIndex;
        public readonly bool LegacyMode;
        public readonly long DownLastDeparture;
        public readonly long UpLastDeparture;
        public readonly int DownLastOrdinal;
        public readonly int UpLastOrdinal;
        public readonly long DownPendingDeparture;
        public readonly long UpPendingDeparture;
        public readonly int DownPendingOrdinal;
        public readonly int UpPendingOrdinal;
        private readonly uint[] m_stops;
        private readonly DaySchedule[] m_down;
        private readonly DaySchedule[] m_up;
        private readonly LegacyTimetable[] m_legacy;
        private readonly int[] legacyTripIds;
        private readonly long[] legacyTripDepartures;
        public int[] LegacyTripIds { get { return (int[])legacyTripIds.Clone(); } }
        public long[] LegacyTripDepartures { get { return (long[])legacyTripDepartures.Clone(); } }
        public int LegacyTripCount { get { return legacyTripIds.Length; } }

        public SavedLineSchedule(uint lineId, uint mainDepotId, uint secondaryDepotId, int splitStopIndex,
            uint[] stopIds, bool legacyMode, DaySchedule[] down, DaySchedule[] up, LegacyTimetable[] legacyBaseline,
            long downLastDeparture, long upLastDeparture)
            : this(lineId, mainDepotId, secondaryDepotId, splitStopIndex, stopIds, legacyMode, down, up, legacyBaseline,
                downLastDeparture, upLastDeparture, -1, -1)
        {
        }

        public SavedLineSchedule(uint lineId, uint mainDepotId, uint secondaryDepotId, int splitStopIndex,
            uint[] stopIds, bool legacyMode, DaySchedule[] down, DaySchedule[] up, LegacyTimetable[] legacyBaseline,
            long downLastDeparture, long upLastDeparture, int downLastOrdinal, int upLastOrdinal)
            : this(lineId, mainDepotId, secondaryDepotId, splitStopIndex, stopIds, legacyMode, down, up, legacyBaseline,
                downLastDeparture, upLastDeparture, downLastOrdinal, upLastOrdinal, -1, -1, -1, -1)
        {
        }

        public SavedLineSchedule(uint lineId, uint mainDepotId, uint secondaryDepotId, int splitStopIndex,
            uint[] stopIds, bool legacyMode, DaySchedule[] down, DaySchedule[] up, LegacyTimetable[] legacyBaseline,
            long downLastDeparture, long upLastDeparture, int downLastOrdinal, int upLastOrdinal,
            long downPendingDeparture, long upPendingDeparture, int downPendingOrdinal, int upPendingOrdinal)
            : this(lineId,mainDepotId,secondaryDepotId,splitStopIndex,stopIds,legacyMode,down,up,legacyBaseline,
                   downLastDeparture,upLastDeparture,downLastOrdinal,upLastOrdinal,downPendingDeparture,upPendingDeparture,
                   downPendingOrdinal,upPendingOrdinal,new int[0],new long[0])
        {
        }

        public SavedLineSchedule(uint lineId,uint mainDepotId,uint secondaryDepotId,int splitStopIndex,
            uint[] stopIds,bool legacyMode,DaySchedule[] down,DaySchedule[] up,LegacyTimetable[] legacyBaseline,
            long downLastDeparture,long upLastDeparture,int downLastOrdinal,int upLastOrdinal,
            long downPendingDeparture,long upPendingDeparture,int downPendingOrdinal,int upPendingOrdinal,
            int[] tripIds,long[] tripDepartures)
            : this(lineId,mainDepotId,secondaryDepotId,splitStopIndex,stopIds,legacyMode,down,up,legacyBaseline,
                downLastDeparture,upLastDeparture,downLastOrdinal,upLastOrdinal,downPendingDeparture,upPendingDeparture,
                downPendingOrdinal,upPendingOrdinal,tripIds,tripDepartures,"bus")
        {
        }

        public SavedLineSchedule(uint lineId,uint mainDepotId,uint secondaryDepotId,int splitStopIndex,
            uint[] stopIds,bool legacyMode,DaySchedule[] down,DaySchedule[] up,LegacyTimetable[] legacyBaseline,
            long downLastDeparture,long upLastDeparture,int downLastOrdinal,int upLastOrdinal,
            long downPendingDeparture,long upPendingDeparture,int downPendingOrdinal,int upPendingOrdinal,
            int[] tripIds,long[] tripDepartures,string vehicleTypeId)
        {
            if (!TimetableSnapshot.IsVehicleTypeId(vehicleTypeId))
                throw new ArgumentException("The line must have a valid transport type.", "vehicleTypeId");
            if(tripIds==null || tripDepartures==null || tripIds.Length!=tripDepartures.Length ||
                tripIds.Length>TimetableSnapshot.MaxLegacyTrips || (secondaryDepotId==0 && tripIds.Length!=0))
                throw new ArgumentException("Invalid original trip identities.");
            legacyTripIds=(int[])tripIds.Clone();
            legacyTripDepartures=(long[])tripDepartures.Clone();
            Array.Sort(legacyTripIds,legacyTripDepartures);
            for(int i=0;i<legacyTripIds.Length;i++)
                if(legacyTripIds[i]<0 || (i>0 && legacyTripIds[i-1]==legacyTripIds[i]) ||
                    legacyTripDepartures[i]<0 || legacyTripDepartures[i]>DateTime.MaxValue.Ticks)
                    throw new ArgumentException("An original trip identity is invalid or occurs twice.");
            if (stopIds == null)
                throw new ArgumentNullException("stopIds");
            if (splitStopIndex < -1 || splitStopIndex >= stopIds.Length
                || (secondaryDepotId != 0 && splitStopIndex < 0))
                throw new ArgumentOutOfRangeException("splitStopIndex");
            if (secondaryDepotId != 0 && (mainDepotId == 0 || secondaryDepotId == mainDepotId))
                throw new ArgumentException("A secondary depot requires a distinct main depot.", "secondaryDepotId");
            if (downLastOrdinal < -1)
                throw new ArgumentOutOfRangeException("downLastOrdinal");
            if (upLastOrdinal < -1)
                throw new ArgumentOutOfRangeException("upLastOrdinal");
            ValidatePending(downPendingDeparture, downPendingOrdinal, "downPendingDeparture");
            ValidatePending(upPendingDeparture, upPendingOrdinal, "upPendingDeparture");

            LineId = lineId;
            VehicleTypeId = vehicleTypeId;
            MainDepotId = mainDepotId;
            SecondaryDepotId = secondaryDepotId;
            SplitStopIndex = splitStopIndex;
            LegacyMode = legacyMode;
            DownLastDeparture = downLastDeparture;
            UpLastDeparture = upLastDeparture;
            DownLastOrdinal = downLastOrdinal;
            UpLastOrdinal = upLastOrdinal;
            DownPendingDeparture = downPendingDeparture;
            UpPendingDeparture = upPendingDeparture;
            DownPendingOrdinal = downPendingOrdinal;
            UpPendingOrdinal = upPendingOrdinal;
            m_stops = (uint[])stopIds.Clone();
            m_legacy = legacyBaseline == null ? new LegacyTimetable[0] : (LegacyTimetable[])legacyBaseline.Clone();
            foreach (LegacyTimetable table in m_legacy)
                if (table == null)
                    throw new ArgumentException("The baseline cannot contain a null table.", "legacyBaseline");
            m_down = ReadWeek(down, Direction.Down, false);
            m_up = ReadWeek(up, Direction.Up, secondaryDepotId == 0);
            for (int day = 0; day < Calendar.DaysPerWeek; ++day)
            {
                int nextDay = Calendar.NextDay(day);
                if (secondaryDepotId != 0)
                {
                    if (!Calendar.ValidateOperatingDay(m_down[day], m_up[day], m_down[nextDay], m_up[nextDay]).IsBalanced)
                        throw new ArgumentException("The directions of a dual-depot operating day must have equal counts.");
                    continue;
                }
                Calendar.ExpandDay(m_down[day], m_down[nextDay]);
                if (m_up.Length != 0)
                    Calendar.ExpandDay(m_up[day], m_up[nextDay]);
            }
        }

        public uint[] StopIds { get { return (uint[])m_stops.Clone(); } }
        public DaySchedule[] Down { get { return (DaySchedule[])m_down.Clone(); } }
        public DaySchedule[] Up { get { return (DaySchedule[])m_up.Clone(); } }
        public LegacyTimetable[] LegacyBaseline { get { return (LegacyTimetable[])m_legacy.Clone(); } }

        private static void ValidatePending(long departure, int ordinal, string parameter)
        {
            if (departure < -1 || departure > DateTime.MaxValue.Ticks || ordinal < -1
                || ((departure == -1) != (ordinal == -1)))
                throw new ArgumentException("Pending departures require a valid time and same-time ordinal.", parameter);
        }

        private static DaySchedule[] ReadWeek(DaySchedule[] schedules, Direction direction, bool optional)
        {
            if (optional && (schedules == null || schedules.Length == 0))
                return new DaySchedule[0];
            if (schedules == null || schedules.Length != Calendar.DaysPerWeek)
                throw new ArgumentException("A saved direction requires seven operating days.", "schedules");
            DaySchedule[] week = new DaySchedule[Calendar.DaysPerWeek];
            foreach (DaySchedule schedule in schedules)
            {
                if (schedule == null || schedule.Direction != direction || week[schedule.OperatingDay] != null)
                    throw new ArgumentException("A saved week requires one schedule per native day and direction.", "schedules");
                week[schedule.OperatingDay] = schedule;
            }
            return week;
        }
    }

    public static class TimetableSnapshot
    {
        public const int MaxPayloadBytes = 64 * 1024 * 1024;
        private const uint Magic = 0x53543242;
        private const int Version = 4;
        private const int MaxTypeIdBytes = 128;
        private static readonly UTF8Encoding TypeEncoding = new UTF8Encoding(false, true);
        internal const int MaxLegacyTrips = 65536;
        private const int MaxLines = 32768;
        private const int MaxStops = 8192;
        private const int MaxLegacyTables = 8192;
        private const int MaxRowsPerTable = 65536;
        private const int MaxTotalRows = 2000000;
        private const int HeaderBytes = 12;
        private const int LineFieldsBytes = 69;
        private const int MinimumLineBytes = LineFieldsBytes + 2 + sizeof(int);
        private const int PeriodBytes = 29;
        private const int ImportedRowBytes = 20;
        private const int LegacyTableBytes = 45;

        public static byte[] Encode(IEnumerable<SavedLineSchedule> lines)
        {
            if (lines == null)
                throw new ArgumentNullException("lines");
            List<SavedLineSchedule> records = new List<SavedLineSchedule>();
            Dictionary<uint, bool> seen = new Dictionary<uint, bool>();
            foreach (SavedLineSchedule line in lines)
            {
                if (line == null || records.Count == MaxLines || seen.ContainsKey(line.LineId))
                    throw new ArgumentException("The snapshot has an invalid or duplicate line record.", "lines");
                records.Add(line);
                seen.Add(line.LineId, true);
            }
            records.Sort(delegate(SavedLineSchedule first, SavedLineSchedule second)
            {
                return first.LineId.CompareTo(second.LineId);
            });

            using (MemoryStream stream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(Magic);
                writer.Write(Version);
                writer.Write(records.Count);
                int totalRows = 0;
                foreach (SavedLineSchedule line in records)
                    WriteLine(writer, line, ref totalRows);
                return stream.ToArray();
            }
        }

        public static SavedLineSchedule[] Decode(byte[] payload)
        {
            if (payload == null)
                throw new ArgumentNullException("payload");
            if (payload.Length < HeaderBytes || payload.Length > MaxPayloadBytes)
                throw new InvalidDataException("The timetable snapshot length is invalid.");

            using (MemoryStream stream = new MemoryStream(payload, false))
            using (BinaryReader reader = new BinaryReader(stream))
            {
                try
                {
                    uint magic=reader.ReadUInt32();
                    int version=reader.ReadInt32();
                    if (magic != Magic || version < 1 || version > Version)
                        throw new InvalidDataException("The timetable snapshot format or version is unsupported.");
                    int count = ReadCount(reader, MaxLines, MinimumLineBytes);
                    SavedLineSchedule[] lines = new SavedLineSchedule[count];
                    Dictionary<uint, bool> seen = new Dictionary<uint, bool>();
                    int totalRows = 0;
                    for (int index = 0; index < count; ++index)
                    {
                        uint identity = reader.ReadUInt32();
                        if (seen.ContainsKey(identity))
                            throw new InvalidDataException("A timetable snapshot line ID occurs more than once.");
                        seen.Add(identity, true);
                        lines[index] = ReadLine(reader, identity,version, ref totalRows);
                    }
                    if (stream.Position != stream.Length)
                        throw new InvalidDataException("Unexpected data follows the timetable snapshot.");
                    return lines;
                }
                catch (EndOfStreamException error)
                {
                    throw new InvalidDataException("The timetable snapshot ends early.", error);
                }
                catch (ArgumentException error)
                {
                    throw new InvalidDataException("The timetable snapshot includes an invalid schedule.", error);
                }
            }
        }

        private static void WriteLine(BinaryWriter writer, SavedLineSchedule line, ref int totalRows)
        {
            uint[] stops = line.StopIds;
            LegacyTimetable[] original = line.LegacyBaseline;
            if (stops.Length > MaxStops || original.Length > MaxLegacyTables)
                throw new ArgumentException("The snapshot has too many stops or native tables.");

            Reserve(writer, LineFieldsBytes + stops.Length * sizeof(uint));
            writer.Write(line.LineId);
            writer.Write(line.MainDepotId);
            writer.Write(line.SecondaryDepotId);
            writer.Write(line.SplitStopIndex);
            writer.Write(stops.Length);
            foreach (uint stop in stops)
                writer.Write(stop);
            writer.Write(line.LegacyMode);
            writer.Write(line.DownLastDeparture);
            writer.Write(line.UpLastDeparture);
            writer.Write(line.DownLastOrdinal);
            writer.Write(line.UpLastOrdinal);
            writer.Write(line.DownPendingDeparture);
            writer.Write(line.UpPendingDeparture);
            writer.Write(line.DownPendingOrdinal);
            writer.Write(line.UpPendingOrdinal);
            WriteWeek(writer, line.Down, ref totalRows);
            WriteWeek(writer, line.Up, ref totalRows);
            Reserve(writer, sizeof(int));
            writer.Write(original.Length);
            foreach (LegacyTimetable table in original)
                WriteLegacyTable(writer, table, ref totalRows);
            int[] tripIds=line.LegacyTripIds;
            long[] departures=line.LegacyTripDepartures;
            Reserve(writer,sizeof(int)+tripIds.Length*(sizeof(int)+sizeof(long)));
            writer.Write(tripIds.Length);
            for(int i=0;i<tripIds.Length;i++){writer.Write(tripIds[i]);writer.Write(departures[i]);}
            byte[] mode = TypeEncoding.GetBytes(line.VehicleTypeId);
            Reserve(writer, sizeof(byte) + mode.Length);
            writer.Write((byte)mode.Length);
            writer.Write(mode);
        }

        internal static bool IsVehicleTypeId(string id)
        {
            return !String.IsNullOrEmpty(id) && id.Length <= MaxTypeIdBytes && TypeEncoding.GetByteCount(id) <= MaxTypeIdBytes;
        }

        private static SavedLineSchedule ReadLine(BinaryReader reader, uint identity,int version, ref int totalRows)
        {
            uint main = reader.ReadUInt32();
            uint secondary = reader.ReadUInt32();
            int split = reader.ReadInt32();
            uint[] stops = new uint[ReadCount(reader, MaxStops, sizeof(uint))];
            for (int index = 0; index < stops.Length; ++index)
                stops[index] = reader.ReadUInt32();
            bool legacyMode = ReadFlag(reader);
            long downCursor = reader.ReadInt64();
            long upCursor = reader.ReadInt64();
            int downOrdinal = reader.ReadInt32();
            int upOrdinal = reader.ReadInt32();
            long downPending = reader.ReadInt64();
            long upPending = reader.ReadInt64();
            int downPendingOrdinal = reader.ReadInt32();
            int upPendingOrdinal = reader.ReadInt32();
            DaySchedule[] down = ReadWeek(reader, Direction.Down, false, version, ref totalRows);
            DaySchedule[] up = ReadWeek(reader, Direction.Up, secondary == 0, version, ref totalRows);
            LegacyTimetable[] original = new LegacyTimetable[ReadCount(reader, MaxLegacyTables, LegacyTableBytes)];
            for (int index = 0; index < original.Length; ++index)
                original[index] = ReadLegacyTable(reader, ref totalRows);
            int count=version>=2 ? ReadCount(reader,MaxLegacyTrips,sizeof(int)+sizeof(long)) : 0;
            int[] tripIds=new int[count];
            long[] departures=new long[count];
            for(int i=0;i<count;i++){tripIds[i]=reader.ReadInt32();departures[i]=reader.ReadInt64();}
            string vehicleType = "bus";
            if (version >= 3)
            {
                int typeBytes = reader.ReadByte();
                if (typeBytes == 0 || typeBytes > MaxTypeIdBytes || !HasBytes(reader, typeBytes))
                    throw new InvalidDataException("The snapshot transport type has an invalid length.");
                vehicleType = TypeEncoding.GetString(reader.ReadBytes(typeBytes));
            }
            return new SavedLineSchedule(identity, main, secondary, split, stops, legacyMode,
                down, up, original, downCursor, upCursor, downOrdinal, upOrdinal,
                downPending, upPending, downPendingOrdinal, upPendingOrdinal,tripIds,departures,vehicleType);
        }

        private static void WriteWeek(BinaryWriter writer, DaySchedule[] schedules, ref int totalRows)
        {
            Reserve(writer, 1);
            writer.Write((byte)schedules.Length);
            foreach (DaySchedule day in schedules)
            {
                ServicePeriod[] periods = day.Periods;
                Reserve(writer, 2);
                writer.Write((byte)day.OperatingDay);
                writer.Write((byte)periods.Length);
                foreach (ServicePeriod period in periods)
                    WritePeriod(writer, period, ref totalRows);
            }
        }

        private static DaySchedule[] ReadWeek(BinaryReader reader, Direction direction, bool optional, int version, ref int totalRows)
        {
            int count = reader.ReadByte();
            if (count == 0 && optional)
                return new DaySchedule[0];
            if (count != Calendar.DaysPerWeek)
                throw new InvalidDataException("A timetable snapshot direction has an invalid weekday count.");

            DaySchedule[] schedules = new DaySchedule[count];
            for (int index = 0; index < schedules.Length; ++index)
            {
                int day = reader.ReadByte();
                int periodCount = reader.ReadByte();
                if (periodCount > Calendar.MaxPeriods || !HasBytes(reader, periodCount * PeriodBytes))
                    throw new InvalidDataException("A timetable snapshot day has an invalid period count.");
                ServicePeriod[] periods = new ServicePeriod[periodCount];
                for (int period = 0; period < periods.Length; ++period)
                    periods[period] = ReadPeriod(reader, version, ref totalRows);
                schedules[index] = new DaySchedule(direction, day, periods);
            }
            return schedules;
        }

        private static void WritePeriod(BinaryWriter writer, ServicePeriod period, ref int totalRows)
        {
            LegacyDeparture[] imported = period.ImportedRows ?? period.VehiclePattern;
            Reserve(writer, PeriodBytes);
            writer.Write(period.StartTicks);
            writer.Write(period.EndTicks);
            writer.Write(period.IntervalMinutes);
            writer.Write(period.PreferSize);
            writer.Write(period.TrainConfiguration);
            writer.Write((byte)(period.HeadwaySourceRows != null ? 3 : period.VehiclePattern != null ? 2 : imported != null ? 1 : 0));
            if (imported != null) WriteDepartureRows(writer, imported, ref totalRows);
            if (period.HeadwaySourceRows != null) WriteDepartureRows(writer, period.HeadwaySourceRows, ref totalRows);
        }

        private static void WriteDepartureRows(BinaryWriter writer, LegacyDeparture[] rows, ref int totalRows)
        {
            WriteRowCount(writer, rows.Length, ImportedRowBytes, ref totalRows);
            foreach (LegacyDeparture departure in rows)
            {
                writer.Write(departure.Ticks);
                writer.Write(departure.PreferSize);
                writer.Write(departure.TrainConfiguration);
                writer.Write(departure.LegacyTableIndex);
            }
        }

        private static LegacyDeparture[] ReadDepartureRows(BinaryReader reader, ref int totalRows)
        {
            var rows = new LegacyDeparture[ReadRowCount(reader, ImportedRowBytes, ref totalRows)];
            for (int index = 0; index < rows.Length; ++index)
                rows[index] = new LegacyDeparture(reader.ReadInt64(), reader.ReadInt32(), reader.ReadUInt32(), reader.ReadInt32());
            return rows;
        }

        private static ServicePeriod ReadPeriod(BinaryReader reader, int version, ref int totalRows)
        {
            long start = reader.ReadInt64();
            long end = reader.ReadInt64();
            int interval = reader.ReadInt32();
            int preferSize = reader.ReadInt32();
            uint configuration = reader.ReadUInt32();
            int kind = version < 3 ? (ReadFlag(reader) ? 1 : 0) : reader.ReadByte();
            if (kind == 0)
                return ServicePeriod.Exact(start, end, interval, preferSize, configuration);
            if (kind > (version >= 4 ? 3 : 2))
                throw new InvalidDataException("The snapshot period has an invalid kind.");
            LegacyDeparture[] imported = ReadDepartureRows(reader, ref totalRows);
            if (kind == 2)
                return ServicePeriod.WithVehiclePattern(start, end, interval, preferSize, configuration, imported);
            if (start < 0 || start >= Calendar.TicksPerDay || end <= start || end > Calendar.TicksPerDay
                || start % Calendar.TicksPerMinute != 0 || end % Calendar.TicksPerMinute != 0)
                throw new InvalidDataException("An imported bucket must use whole-minute boundaries within the day.");
            int startMinute = (int)(start / Calendar.TicksPerMinute);
            int endMinute = (int)(end / Calendar.TicksPerMinute);
            ServicePeriod period = ServicePeriod.Imported(startMinute, endMinute, interval, imported);
            if (imported.Length == 0)
                period = period.WithVehiclePreference(preferSize, configuration);
            else if (period.PreferSize != preferSize || period.TrainConfiguration != configuration)
                throw new InvalidDataException("Imported period preferences disagree with its first departure.");
            if (kind == 3)
            {
                ServicePeriod basis = ServicePeriod.Imported(startMinute, endMinute, 1, ReadDepartureRows(reader, ref totalRows));
                if (basis.PreferSize != preferSize || basis.TrainConfiguration != configuration)
                    throw new InvalidDataException("Preserved service preferences disagree with the imported period.");
                period = period.WithHeadwaySource(basis.ImportedRows);
            }
            return period;
        }

        private static void WriteLegacyTable(BinaryWriter writer, LegacyTimetable table, ref int totalRows)
        {
            if (!ValidGroupAndRole(table.WeekdayGroupDays, table.Role))
                throw new ArgumentException("The timetable baseline has invalid weekday groups or table roles.");
            long[] rows = table.Rows;
            Reserve(writer, LegacyTableBytes - sizeof(int));
            writer.Write(table.ActiveDays);
            writer.Write(table.WeekdayGroupDays);
            writer.Write(table.StartTicks);
            writer.Write(table.EndTicks);
            writer.Write(table.IntervalTicks);
            writer.Write(table.PreferSize);
            writer.Write(table.TrainConfiguration);
            writer.Write((byte)table.Role);
            WriteRowCount(writer, rows.Length, sizeof(long), ref totalRows);
            foreach (long row in rows)
                writer.Write(row);
        }

        private static LegacyTimetable ReadLegacyTable(BinaryReader reader, ref int totalRows)
        {
            int active = reader.ReadInt32();
            int group = reader.ReadInt32();
            long start = reader.ReadInt64();
            long end = reader.ReadInt64();
            long interval = reader.ReadInt64();
            int preferSize = reader.ReadInt32();
            uint configuration = reader.ReadUInt32();
            LegacyTableRole role = (LegacyTableRole)reader.ReadByte();
            if (!ValidGroupAndRole(group, role))
                throw new InvalidDataException("The timetable snapshot baseline has invalid weekday groups or table roles.");
            long[] rows = new long[ReadRowCount(reader, sizeof(long), ref totalRows)];
            for (int index = 0; index < rows.Length; ++index)
                rows[index] = reader.ReadInt64();
            return new LegacyTimetable(active, group, start, end, interval, preferSize, configuration, role, rows);
        }

        private static bool ValidGroupAndRole(int group, LegacyTableRole role)
        {
            const int dayMask = (1 << Calendar.DaysPerWeek) - 1;
            return role >= LegacyTableRole.Source && role <= LegacyTableRole.Empty && (group & ~dayMask) == 0;
        }

        private static bool ReadFlag(BinaryReader reader)
        {
            byte flag = reader.ReadByte();
            if (flag > 1)
                throw new InvalidDataException("The timetable snapshot contains an invalid flag.");
            return flag != 0;
        }

        private static int ReadCount(BinaryReader reader, int maximum, int recordBytes)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > maximum || !HasBytes(reader, (long)count * recordBytes))
                throw new InvalidDataException("A timetable snapshot record count is invalid.");
            return count;
        }

        private static bool HasBytes(BinaryReader reader, long count)
        {
            return reader.BaseStream.Length - reader.BaseStream.Position >= count;
        }

        private static void Reserve(BinaryWriter writer, long count)
        {
            if (writer.BaseStream.Position + count > MaxPayloadBytes)
                throw new ArgumentException("The timetable snapshot exceeds its maximum payload size.");
        }

        private static int ReadRowCount(BinaryReader reader, int recordBytes, ref int totalRows)
        {
            int count = ReadCount(reader, Math.Min(MaxRowsPerTable, MaxTotalRows - totalRows), recordBytes);
            totalRows += count;
            return count;
        }

        private static void WriteRowCount(BinaryWriter writer, int count, int recordBytes, ref int totalRows)
        {
            if (count > MaxRowsPerTable || count > MaxTotalRows - totalRows)
                throw new ArgumentException("The timetable snapshot exceeds its maximum departure row count.");
            Reserve(writer, sizeof(int) + (long)count * recordBytes);
            writer.Write(count);
            totalRows += count;
        }
    }
}
