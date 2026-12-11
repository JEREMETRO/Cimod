using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;

namespace CIM2.Bus
{
    public static class BusTimetableTemplates
    {
        private const string Prefix = "timetable_";
        private const string Extension = ".csv";
        private const int MaxFileBytes = 128 * 1024;
        private static readonly string[] Columns = { "day", "direction", "start", "end", "interval_minutes",
            "vehicle_preference", "train_configuration", "stopped" };
        private static readonly string[] DayNames = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly object Gate = new object();

        public static string[] Names(string folderPath)
        {
            lock (Gate)
            {
                try
                {
                    string root = GetRoot(folderPath);

                    var names = new List<string>();
                    foreach (string path in Directory.GetFiles(root, Prefix + "*" + Extension))
                    {
                        string filename = Path.GetFileName(path);
                        if (!filename.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ||
                            !filename.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) continue;
                        string name = filename.Substring(Prefix.Length, filename.Length - Prefix.Length - Extension.Length);
                        if (ValidName(name) && HasTemplateHeader(path)) names.Add(name);
                    }
                    names.Sort(StringComparer.Ordinal);
                    return names.ToArray();
                }
                catch (DirectoryNotFoundException) { return new string[0]; }
                catch (IOException error) { throw StorageError("读取模板列表失败。", error); }
                catch (UnauthorizedAccessException error) { throw StorageError("读取模板列表失败。", error); }
                catch (SecurityException error) { throw StorageError("读取模板列表失败。", error); }
            }
        }

        public static BusTimetableCopySource Read(string folderPath, string name)
        {
            lock (Gate)
            {
                try { return ReadFile(FilePath(GetRoot(folderPath), name)); }
                catch (IOException error) { throw StorageError("读取模板失败。", error); }
                catch (UnauthorizedAccessException error) { throw StorageError("读取模板失败。", error); }
                catch (SecurityException error) { throw StorageError("读取模板失败。", error); }
            }
        }

        public static string Save(string folderPath, string name, BusTimetableDraft draft)
        {
            lock (Gate)
            {
                string temporary = null;
                try
                {
                    string root = GetRoot(folderPath);
                    string destination = FilePath(root, name);
                    string content = Encode(draft);
                    Directory.CreateDirectory(root);
                    string id = Guid.NewGuid().ToString("N");
                    temporary = destination + "." + id + ".tmp";
                    using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var writer = new StreamWriter(stream, Utf8))
                        writer.Write(content);
                    BusTimetableCopySource staged = ReadFile(temporary);
                    if (draft.DualDispatch || HasUpboundPeriods(staged)) ValidateBalance(staged);
                    if (File.Exists(destination))
                    {
                        if (!HasTemplateHeader(destination)) return "同名 CSV 已存在且不是时刻表模板。";
                        string backup = destination + "." + id + ".bak";
                        File.Replace(temporary, destination, backup);
                    }
                    else File.Move(temporary, destination);
                    temporary = null;
                    return null;
                }
                catch (ArgumentException error) { return "保存模板失败。" + error.Message; }
                catch (IOException error) { return "保存模板失败。" + error.Message; }
                catch (UnauthorizedAccessException error) { return "保存模板失败。" + error.Message; }
                catch (SecurityException error) { return "保存模板失败。" + error.Message; }
                catch (NotSupportedException error) { return "保存模板失败。" + error.Message; }
                finally { if (temporary != null) RemoveTemporary(temporary); }
            }
        }

        private static bool HasUpboundPeriods(BusTimetableCopySource template)
        {
            foreach (ServicePeriod[] day in template.Up)
                if (day.Length != 0) return true;
            return false;
        }

        private static void ValidateBalance(BusTimetableCopySource template)
        {
            for (int day = 0; day < Calendar.DaysPerWeek; day++)
            {
                var down = new DaySchedule(Direction.Down, day, template.Down[day]);
                var up = new DaySchedule(Direction.Up, day, template.Up[day]);
                int next = Calendar.NextDay(day);
                BalanceResult balance = Calendar.ValidateOperatingDay(down, up,
                    new DaySchedule(Direction.Down, next, template.Down[next]), new DaySchedule(Direction.Up, next, template.Up[next]));
                if (!balance.IsBalanced)
                    throw new ArgumentException(String.Format(CultureInfo.InvariantCulture,
                        "{0}转换为固定间隔后双向班次未配平，下行 {1} 班，上行 {2} 班。",
                        DayNames[day], balance.DownCount, balance.UpCount));
            }
        }

        private static void RemoveTemporary(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
        }

        private static ArgumentException StorageError(string message, Exception error)
        {
            return new ArgumentException(message + error.Message, error);
        }

        private static string GetRoot(string folderPath)
        {
            if (String.IsNullOrEmpty(folderPath)) throw new ArgumentException("未找到时刻表模板目录。");
            try { return Path.GetFullPath(folderPath); }
            catch (NotSupportedException error) { throw StorageError("时刻表模板目录无效。", error); }
        }

        private static string FilePath(string root, string name)
        {
            if (!ValidName(name)) throw new ArgumentException("模板名称应为一至六个字符，且不含文件名禁用字符。");
            return Path.Combine(root, Prefix + name + Extension);
        }

        private static bool ValidName(string name)
        {
            if (String.IsNullOrEmpty(name) || name != name.Trim() || name.EndsWith(".", StringComparison.Ordinal)
                || StringInfo.ParseCombiningCharacters(name).Length > 6) return false;
            foreach (char character in name)
                if (Char.IsControl(character) || "<>:\"/\\|?*".IndexOf(character) >= 0
                    || Array.IndexOf(Path.GetInvalidFileNameChars(), character) >= 0) return false;
            string stem = name.Split('.')[0].ToUpperInvariant();
            if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL") return false;
            return stem.Length != 4 || !(stem.StartsWith("COM", StringComparison.Ordinal)
                || stem.StartsWith("LPT", StringComparison.Ordinal)) || "123456789¹²³".IndexOf(stem[3]) < 0;
        }

        private static bool HasTemplateHeader(string path)
        {
            try
            {
                using (StreamReader reader = OpenFile(path))
                {
                    return ReadHeader(reader);
                }
            }
            catch (ArgumentException) { return false; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (SecurityException) { return false; }
        }

        private static StreamReader OpenFile(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("不能使用指向其他位置的模板文件。");
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length <= MaxFileBytes) return new StreamReader(stream, Utf8, false);
            stream.Dispose();
            throw new ArgumentException("模板 CSV 文件超出允许大小。");
        }

        private static bool ReadHeader(TextReader reader)
        {
            if (reader.Peek() == '\uFEFF') reader.Read();
            string[] fields = ReadRecord(reader);
            if (fields == null || fields.Length != Columns.Length) return false;
            for (int i = 0; i < Columns.Length; i++)
                if (fields[i] != Columns[i]) return false;
            return true;
        }

        private static BusTimetableCopySource ReadFile(string path)
        {
            try
            {
                using (StreamReader reader = OpenFile(path))
                {
                    if (!ReadHeader(reader)) throw new ArgumentException("时刻表模板 CSV 表头无效。");
                    var days = new List<ServicePeriod>[2, Calendar.DaysPerWeek];
                    var empty = new bool[2, Calendar.DaysPerWeek];
                    string[] fields;
                    int row = 1;
                    while ((fields = ReadRecord(reader)) != null)
                    {
                        row++;
                        try { AddPeriod(fields, days, empty); }
                        catch (ArgumentException error)
                        {
                            throw StorageError("模板 CSV 第 " + row + " 条记录无效。", error);
                        }
                    }
                    return ToSource(days);
                }
            }
            catch (DecoderFallbackException error) { throw StorageError("模板 CSV 不是有效的 UTF-8 文件。", error); }
        }

        private static void AddPeriod(string[] fields, List<ServicePeriod>[,] days, bool[,] empty)
        {
            int day;
            if (fields.Length != Columns.Length || !TryInt(fields[0], out day) || day < 0 || day >= Calendar.DaysPerWeek)
                throw new ArgumentException("运营日应为 0 至 6。");
            int direction = fields[1] == "down" ? 0 : fields[1] == "up" ? 1 : -1;
            if (direction < 0) throw new ArgumentException("方向应为 down 或 up。");

            bool blank = true;
            for (int i = 2; i < fields.Length; i++) blank &= fields[i].Length == 0;
            List<ServicePeriod> periods = days[direction, day];
            if (empty[direction, day] || (blank && periods != null))
                throw new ArgumentException("无时段标记和普通时段不能出现在同一天同一方向。");
            if (periods == null) periods = days[direction, day] = new List<ServicePeriod>();
            if (blank)
            {
                empty[direction, day] = true;
                return;
            }
            if (periods.Count >= Calendar.MaxPeriods) throw new ArgumentException("时段数量无效。");

            long start;
            long end;
            int interval;
            int preference;
            uint train;
            bool stopped = fields[7] == "yes";
            if (!TryTime(fields[2], out start) || !TryTime(fields[3], out end) ||
                end < start || end > start + Calendar.TicksPerDay ||
                !TryInt(fields[4], out interval) || !TryInt(fields[5], out preference) || preference > 4 ||
                !UInt32.TryParse(fields[6], NumberStyles.None, CultureInfo.InvariantCulture, out train) ||
                (fields[7] != "no" && !stopped) || (interval == 0) != stopped)
                throw new ArgumentException("请检查时间、间隔、车型、列车配置和停运字段。");
            periods.Add(ServicePeriod.Exact(start, end, interval, preference, train));
        }

        private static BusTimetableCopySource ToSource(List<ServicePeriod>[,] days)
        {
            var source = new BusTimetableCopySource
            {
                Down = new ServicePeriod[Calendar.DaysPerWeek][],
                Up = new ServicePeriod[Calendar.DaysPerWeek][]
            };
            for (int direction = 0; direction < 2; direction++)
            {
                ServicePeriod[][] week = direction == 0 ? source.Down : source.Up;
                for (int day = 0; day < week.Length; day++)
                {
                    List<ServicePeriod> periods = days[direction, day];
                    if (periods == null) throw new ArgumentException("模板必须为每个运营日和方向提供时段或无时段标记。");
                    Calendar.ExpandDay(new DaySchedule((Direction)direction, day, periods));
                    week[day] = periods.ToArray();
                }
            }
            return source;
        }

        private static bool TryInt(string text, out int value)
        {
            return Int32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryTime(string value, out long ticks)
        {
            ticks = 0;
            int hour;
            int minute;
            int second = 0;
            int fraction = 0;
            if ((value.Length != 5 && value.Length != 8 && value.Length != 16) || value[2] != ':'
                || !TryInt(value.Substring(0, 2), out hour) || !TryInt(value.Substring(3, 2), out minute)
                || hour > 47 || minute > 59) return false;
            if (value.Length >= 8 && (value[5] != ':' || !TryInt(value.Substring(6, 2), out second) || second > 59))
                return false;
            if (value.Length == 16 && (value[8] != '.' || !TryInt(value.Substring(9, 7), out fraction))) return false;
            ticks = hour * TimeSpan.TicksPerHour + minute * Calendar.TicksPerMinute + second * TimeSpan.TicksPerSecond + fraction;
            return true;
        }

        private static string Time(long ticks)
        {
            var clock = new TimeSpan(ticks);
            string time = String.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", ticks / TimeSpan.TicksPerHour, clock.Minutes);
            long fraction = ticks % TimeSpan.TicksPerSecond;
            if (clock.Seconds != 0 || fraction != 0) time += ":" + clock.Seconds.ToString("00", CultureInfo.InvariantCulture);
            if (fraction != 0) time += "." + fraction.ToString("0000000", CultureInfo.InvariantCulture);
            return time;
        }

        private static List<ServicePeriod> TemplatePeriods(DaySchedule day)
        {
            var periods = new List<ServicePeriod>();
            ServicePeriod[] source = day.Periods;
            foreach (ServicePeriod period in source)
            {
                LegacyDeparture[] rows = period.ImportedRows;
                if (rows == null || rows.Length == 0)
                {
                    periods.Add(period);
                    continue;
                }

                // A legacy bucket can contain departures on both sides of midnight
                // whose clock faces match that bucket. Keep the two runs distinct.
                int first = 0;
                while (first < rows.Length)
                {
                    int last = first;
                    while (last + 1 < rows.Length &&
                        rows[last + 1].Ticks / Calendar.TicksPerDay == rows[first].Ticks / Calendar.TicksPerDay)
                        last++;
                    long lastTick = rows[last].Ticks;
                    bool exclusiveEnd = lastTick == Calendar.TicksPerDay;
                    foreach (ServicePeriod other in source)
                        if (other != period && other.IntervalMinutes != 0 && other.StartTicks == lastTick)
                            exclusiveEnd = true;
                    AppendInheritedRun(periods, period, rows[first].Ticks, lastTick, exclusiveEnd);
                    first = last + 1;
                }
            }
            if (periods.Count > Calendar.MaxPeriods)
                throw new ArgumentException("保留原班次的首末班后，模板时段数量超出可保存范围。");
            return periods;
        }

        private static void AppendInheritedRun(List<ServicePeriod> periods, ServicePeriod period, long first, long last, bool exclusiveEnd)
        {
            long intervalTicks = (long)period.IntervalMinutes * Calendar.TicksPerMinute;
            bool trailing = last != first && ((last - first) % intervalTicks != 0 || exclusiveEnd);
            periods.Add(ServicePeriod.Exact(first, last, period.IntervalMinutes, period.PreferSize, period.TrainConfiguration));
            if (trailing)
                periods.Add(ServicePeriod.Exact(last, last, 1, period.PreferSize, period.TrainConfiguration));
        }

        private static string Encode(BusTimetableDraft draft)
        {
            if (draft == null) throw new ArgumentNullException("draft");
            var csv = new StringBuilder(String.Join(",", Columns)).Append("\r\n");
            for (int day = 0; day < Calendar.DaysPerWeek; day++)
            {
                for (int direction = 0; direction < 2; direction++)
                {
                    string prefix = day.ToString(CultureInfo.InvariantCulture) + (direction == 0 ? ",down," : ",up,");
                    List<ServicePeriod> periods = TemplatePeriods(draft.GetDay((Direction)direction, day));
                    if (periods.Count == 0) csv.Append(prefix).Append(",,,,,\r\n");
                    foreach (ServicePeriod period in periods)
                    {
                        csv.Append(prefix).Append(Time(period.StartTicks)).Append(',').Append(Time(period.EndTicks)).Append(',');
                        csv.Append(period.IntervalMinutes.ToString(CultureInfo.InvariantCulture)).Append(',');
                        csv.Append(period.PreferSize.ToString(CultureInfo.InvariantCulture)).Append(',');
                        csv.Append(period.TrainConfiguration.ToString(CultureInfo.InvariantCulture)).Append(',');
                        csv.Append(period.IntervalMinutes == 0 ? "yes\r\n" : "no\r\n");
                    }
                }
            }
            return csv.ToString();
        }

        private static string[] ReadRecord(TextReader reader)
        {
            if (reader.Peek() < 0) return null;
            var fields = new List<string>(Columns.Length);
            while (true)
            {
                var value = new StringBuilder();
                if (reader.Peek() == '"')
                {
                    reader.Read();
                    while (true)
                    {
                        int character = reader.Read();
                        if (character < 0) throw new ArgumentException("CSV 引号未闭合。");
                        if (character == '"')
                        {
                            if (reader.Peek() != '"') break;
                            reader.Read();
                        }
                        value.Append((char)character);
                    }
                }
                else
                {
                    while (reader.Peek() >= 0 && reader.Peek() != ',' && reader.Peek() != '\r' && reader.Peek() != '\n')
                    {
                        int character = reader.Read();
                        if (character == '"') throw new ArgumentException("CSV 字段中的引号未转义。");
                        value.Append((char)character);
                    }
                }
                fields.Add(value.ToString());
                int separator = reader.Read();
                if (separator < 0 || separator == '\n') return fields.ToArray();
                if (separator == '\r')
                {
                    if (reader.Peek() != '\n') throw new ArgumentException("CSV 行尾无效。");
                    reader.Read();
                    return fields.ToArray();
                }
                if (separator != ',' || fields.Count >= Columns.Length)
                    throw new ArgumentException("CSV 字段分隔符或列数无效。");
            }
        }
    }
}
