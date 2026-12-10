using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CIM2.Bus;

internal static class BusTimetableTemplatesHarness
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static BusTimetableDraft Draft(bool dual)
    {
        var down = new DaySchedule[7];
        var up = new DaySchedule[7];
        for (int day = 0; day < 7; day++)
        {
            var periods = new List<ServicePeriod>();
            if (day == 1)
                for (int i = 0; i < 32; i++) periods.Add(new ServicePeriod(i * 10, i * 10 + 5, 5));
            if (day == 5) periods.Add(ServicePeriod.Imported(0, 360, 20, new[] {
                new LegacyDeparture(325 * Calendar.TicksPerMinute, 2, 0, 0),
                new LegacyDeparture(345 * Calendar.TicksPerMinute, 2, 0, 0),
                new LegacyDeparture(355 * Calendar.TicksPerMinute, 2, 0, 0)
            }));
            if (day == 4) periods.Add(ServicePeriod.Imported(0, 80, 10, new[] {
                new LegacyDeparture(Calendar.TicksPerDay + TimeSpan.TicksPerSecond * 23 + 7, 2, 0, 0),
                new LegacyDeparture(Calendar.TicksPerDay + 10 * Calendar.TicksPerMinute + TimeSpan.TicksPerSecond * 23 + 7, 2, 0, 0)
            }));
            if (day == 6) periods.Add(new ServicePeriod(1430, 1460, 10, 4, 3833));
            down[day] = new DaySchedule(Direction.Down, day, periods);
            ServicePeriod[] upPeriods = dual ? periods.ToArray() : new ServicePeriod[0];
            if (dual && day == 6)
                upPeriods = new[] { new ServicePeriod(300, 330, 10, 3, 0), new ServicePeriod(500, 530, 0) };
            up[day] = new DaySchedule(Direction.Up, day, upPeriods);
        }
        return new BusTimetableDraft(dual, false, -1, down, up);
    }

    public static int Main(string[] args)
    {
        string path = args[0];
        try
        {
            const string name = "一二三四五六";
            Check(BusTimetableTemplates.Names(path).Length == 0, "Missing schedule folder should have no templates.");
            Check(BusTimetableTemplates.Save(path, name, Draft(true)) == null, "Could not save dual template.");
            var source = BusTimetableTemplates.Read(path, name);
            Check(source.Down[0].Length == 0 && source.Up[0].Length == 0, "Empty days did not round-trip.");
            Check(source.Down[1].Length == 32 && source.Up[1].Length == 32, "Maximum-size direction lost.");
            Check(source.Down[5][0].LegacyDepartures == null && source.Down[5][0].IntervalMinutes == 20,
                "Templates must keep intervals, without preserving fixed legacy departures.");
            Departure[] inherited = Calendar.ExpandDay(new DaySchedule(Direction.Down, 5, source.Down[5]));
            Check(inherited.Length == 3 && inherited[0].Ticks == 325 * Calendar.TicksPerMinute &&
                inherited[2].Ticks == 355 * Calendar.TicksPerMinute,
                "An imported period must preserve actual endpoints even when the interval misses the last departure.");
            Departure[] inheritedOvernight = Calendar.ExpandDay(new DaySchedule(Direction.Down, 4, source.Down[4]));
            long exact = Calendar.TicksPerDay + TimeSpan.TicksPerSecond * 23 + 7;
            Check(inheritedOvernight.Length == 2 && inheritedOvernight[0].Ticks == exact &&
                inheritedOvernight[1].Ticks == exact + 10 * Calendar.TicksPerMinute,
                "Imported overnight trips or exact seconds were shifted.");
            ServicePeriod overnight = source.Down[6][0];
            Check(overnight.StartMinute == 1430 && overnight.EndMinute == 1460 && overnight.IntervalMinutes == 10 &&
                overnight.PreferSize == 4 && overnight.TrainConfiguration == 3833, "Overnight or train fields lost.");
            Check(source.Up[6][0].StartMinute == 300 && source.Up[6][1].IntervalMinutes == 0,
                "Independent direction or stopped period lost.");
            string filename = Path.Combine(path, "timetable_" + name + ".csv");
            string csv = File.ReadAllText(filename);
            CheckProjectionBalance(path, name, filename, csv);
            File.WriteAllText(filename, csv.Replace("6,up,05:00,", "\"6\",\"up\",\"05:00\","), new UTF8Encoding(false));
            Check(BusTimetableTemplates.Read(path, name).Up[6][0].StartMinute == 300, "RFC 4180 quoted fields rejected.");
            File.WriteAllText(Path.Combine(path, "timetable_其他.csv"), "ordinary,rule\r\n", new UTF8Encoding(false));
            Check(BusTimetableTemplates.Names(path).Length == 1 && BusTimetableTemplates.Names(path)[0] == name,
                "Names included an unrelated ruleset.");
            Check(BusTimetableTemplates.Save(path, "其他", Draft(false)) != null, "Old ruleset was overwritten.");
            foreach (string unsafeName in new[] { "../外", "下/上", "CON", "一二三四五六七", "坏名.", " 尾 " })
                Check(BusTimetableTemplates.Save(path, unsafeName, Draft(false)) != null, "Invalid template name accepted.");
            Check(BusTimetableTemplates.Save(path, name, Draft(false)) == null, "Atomic replacement failed.");
            Check(Directory.GetFiles(path, "*.bak").Length == 1, "Replacement did not retain its backup.");
            Check(BusTimetableTemplates.Read(path, name).Up[6].Length == 0, "Single template lost empty up direction.");
            string many = File.ReadAllText(filename);
            int lineStart = many.IndexOf("1,down,", StringComparison.Ordinal);
            int lineEnd = many.IndexOf("\r\n", lineStart, StringComparison.Ordinal);
            string line = many.Substring(lineStart, lineEnd + 2 - lineStart);
            Reject(path, name, many.Insert(lineStart, line), "33rd row accepted.");
            Reject(path, name, many.Substring(0, many.LastIndexOf("6,up,", StringComparison.Ordinal)), "Truncated final empty day accepted.");
            Reject(path, name, csv.Replace("23:50", "\"broken"), "Malformed quotation accepted.");
            Reject(path, name, csv.Replace("4,3833,no", "4,3833,yes"), "Contradictory stopped interval accepted.");
            File.WriteAllBytes(filename, new byte[] { 0xC3, 0x28 });
            RejectRead(path, name, "Invalid UTF-8 accepted.");
            System.Console.WriteLine("Timetable template CSV names, fields, replacement and malformed input checks passed.");
            return 0;
        }
        catch (Exception error)
        {
            System.Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void CheckProjectionBalance(string path, string name, string filename, string existing)
    {
        var down = new DaySchedule[7];
        var up = new DaySchedule[7];
        for (int day = 0; day < down.Length; day++)
        {
            down[day] = new DaySchedule(Direction.Down, day, new ServicePeriod[0]);
            up[day] = new DaySchedule(Direction.Up, day, new ServicePeriod[0]);
        }

        long minute = Calendar.TicksPerMinute;
        down[2] = new DaySchedule(Direction.Down, 2, new[] { ServicePeriod.Imported(360, 420, 10, new[] {
            new LegacyDeparture(360 * minute, 0, 0, 0),
            new LegacyDeparture(390 * minute, 0, 0, 0)
        }) });
        up[2] = new DaySchedule(Direction.Up, 2, new[] { new ServicePeriod(600, 610, 10) });
        Check(Calendar.ValidateOperatingDay(down[2], up[2]).IsBalanced, "Projection fixture must be balanced before export.");
        string error = BusTimetableTemplates.Save(path, name, new BusTimetableDraft(true, false, -1, down, up));
        Check(error != null && error.Contains("周二") && error.Contains("下行 4") && error.Contains("上行 2"),
            "The unbalanced CSV projection must report the operating day and both counts.");
        Check(File.ReadAllText(filename) == existing, "Failed projection changed the existing template.");
        string hiddenPair = BusTimetableTemplates.Save(path, name, new BusTimetableDraft(false, false, -1, down, up));
        Check(hiddenPair != null && hiddenPair.Contains("周二") && hiddenPair.Contains("下行 4") && hiddenPair.Contains("上行 2"),
            "A draft marked single-direction must still validate a retained upbound timetable.");
        Check(File.ReadAllText(filename) == existing, "Failed hidden upbound projection changed the existing template.");
        Check(Directory.GetFiles(path, "*.bak").Length == 0 && Directory.GetFiles(path, "*.tmp").Length == 0,
            "Failed projection created a backup or left a staged file.");
    }

    private static void Reject(string path, string name, string csv, string problem)
    {
        File.WriteAllText(Path.Combine(path, "timetable_" + name + ".csv"), csv, new UTF8Encoding(false));
        RejectRead(path, name, problem);
    }

    private static void RejectRead(string path, string name, string problem)
    {
        try { BusTimetableTemplates.Read(path, name); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException(problem);
    }
}
