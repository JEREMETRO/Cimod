using System;
using System.Reflection;
using System.Runtime.Serialization;
using CIM2.Bus;

internal static class BusTimetableNativeUiHarness
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static int Main()
    {
        try
        {
            Run();
            return 0;
        }
        catch (Exception error)
        {
            System.Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void CheckNarrowPreviewAndDirectionCopy()
    {
        int width, slots;
        var empty = new Departure[0];
        var dense = Calendar.ExpandDay(new DaySchedule(Direction.Down, 1,
            new[] { new ServicePeriod(480, 539, 2) }));
        Check(BusTimetablePreview.PreviewLayout(403, 28, dense, dense, out width, out slots)
            && slots == 10 && width + 20 <= 403, "A wrapping minute preview needs one wide column.");
        Check(BusTimetablePreview.PreviewLayout(403, 44, dense, dense, out width, out slots)
            && slots == 6, "Dense seconds must use six slots in a narrow preview.");
        foreach (int token in new[] { 28, 44 })
        {
            int threshold = 30 + 2 * (76 + 5 * token);
            for (int n = 1; n <= 5; n++)
            {
                int available = 30 + 2 * (76 + n * token);
                long second = token == 44 ? 11 * TimeSpan.TicksPerSecond : 0;
                var periods = new System.Collections.Generic.List<ServicePeriod>();
                foreach (int hour in new[] { 0, 1, 8, 23, 24, 25 })
                    for (int i = 0; i < n; i++)
                        periods.Add(ServicePeriod.Single((hour * 60 + i * 5) * Calendar.TicksPerMinute + second));
                var exact = Calendar.ExpandDay(new DaySchedule(Direction.Down, 1, periods));
                Check(!BusTimetablePreview.PreviewLayout(available, token, exact, exact, out width, out slots)
                    && slots == n, "Sparse hours on both sides must fit, including midnight and next midnight.");
                Check(!BusTimetablePreview.PreviewLayout(available, token, empty, empty, out width, out slots),
                    "An empty day should use both sides.");
                periods.Add(ServicePeriod.Single(25 * TimeSpan.TicksPerHour + 59 * Calendar.TicksPerMinute + second));
                var over = Calendar.ExpandDay(new DaySchedule(Direction.Up, 1, periods));
                Check(BusTimetablePreview.PreviewLayout(available, token, empty, over, out width, out slots) == (n < 5)
                    && BusTimetablePreview.PreviewLayout(available, token, over, exact, out width, out slots) == (n < 5),
                    "One overflowing hour on either side should toggle only below five slots.");
            }
            Check(BusTimetablePreview.PreviewLayout(threshold - 1, token, dense, dense, out width, out slots),
                "At four slots a dense timetable needs the switch.");
            Check(!BusTimetablePreview.PreviewLayout(threshold, token, dense, dense, out width, out slots)
                && slots == 5, "Both directions must remain visible at five slots.");
            Check(!BusTimetablePreview.PreviewLayout(2000, token, dense, null, out width, out slots)
                && slots == 25, "The loop preview must retain its original limits.");
        }
        Check(!BusTimetablePreview.PreviewLayout(678, 28, dense, dense, out width, out slots)
            && slots == 8, "4K/175% should show both sides.");
        var binding = new BusTimetableBinding { DualDispatch = true, LineNumber = "123X",
            CopySourceNames = new[] { "First", "Last" }, CopySourceNumbers = new[] { "903", "907" } };
        foreach (bool preset in new[] { false, true })
        {
            binding.EditingTemplate = preset;
            string[] labels = BusTimetableWindow.CopyLabels(binding);
            Check(labels.Length == 8 && labels[4] == "上行时刻表" && labels[5] == "下行时刻表"
                && labels[6] == "First" && labels[7] == "Last", "Copy menu ordering changed.");
            Check(BusTimetableSearchMenu.Filter("123X", false, labels, binding).Length == 6
                && BusTimetableSearchMenu.Filter("907", false, labels, binding)[0] == 7
                && BusTimetableSearchMenu.Filter("上行", false, labels, binding)[0] == 4,
                "A directional copy entry displaced a route search result.");
        }
        binding.CopySourceNames = null;
        binding.DualDispatch = false;
        Check(BusTimetableWindow.CopyLabels(binding).Length == 4,
            "Loop presets need date copies without direction copies.");
        binding.DualDispatch = true;
        TimetableText.TestEnglish = true;
        try { Check(BusTimetableWindow.CopyLabels(binding)[4] == "Inbound timetable", "Missing English copy caption."); }
        finally { TimetableText.TestEnglish = false; }

        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var type = typeof(BusTimetableWindow);
        var down = new ServicePeriod[7][];
        var up = new ServicePeriod[7][];
        for (int d = 0; d < 7; ++d)
        {
            long start = (370 + d) * Calendar.TicksPerMinute + 15 * TimeSpan.TicksPerSecond;
            down[d] = new[] { ServicePeriod.Exact(start, start, 1, 2, 0) };
            up[d] = new[] { ServicePeriod.Exact(start + 10 * Calendar.TicksPerMinute,
                start + 10 * Calendar.TicksPerMinute, 1, 3, 0) };
        }
        up[2] = new ServicePeriod[0];
        up[3] = new[] { new ServicePeriod(1400, 1460, 15, 1, 0) };
        var pages = (Array)type.GetMethod("CreatePages", flags).Invoke(null, new object[] { down, up });
        var copy = type.GetMethod("CopyOwnDirection", flags);
        var read = type.GetMethod("ReadDay", flags);
        int[] dayGroup = { 3, 0, 0, 0, 0, 1, 2 };
        foreach (Direction source in new[] { Direction.Up, Direction.Down })
        for (int g = 0; g < 4; g++)
        {
            Direction target = source == Direction.Up ? Direction.Down : Direction.Up;
            var changed = (Array)copy.Invoke(null, new object[] { pages, source, g });
            for (int side = 0; side < 2; side++)
                for (int k = 0; k < 4; k++)
                    Check(Object.ReferenceEquals(pages.GetValue(side,k), changed.GetValue(side,k)) ==
                        (side != (int)target || k != g), "Copy touched another page or shared its editable rows.");
            for (int d = 0; d < 7; d++)
            {
                Direction expected = dayGroup[d] == g ? source : target;
                var original = (DaySchedule)read.Invoke(null, new object[] { pages, expected, d });
                var updated = (DaySchedule)read.Invoke(null, new object[] { changed, target, d });
                Check(original.Periods.Length == updated.Periods.Length, "Weekday exceptions were flattened.");
                for (int i = 0; i < original.Periods.Length; i++)
                {
                    ServicePeriod a = original.Periods[i], b = updated.Periods[i];
                    Check(a.StartTicks == b.StartTicks && a.EndTicks == b.EndTicks &&
                        a.IntervalMinutes == b.IntervalMinutes && a.PreferSize == b.PreferSize,
                        "Direction copy lost original day, seconds, interval or vehicle.");
                }
            }
        }
    }

    private static void CheckDirectionShift()
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
        const long minute = Calendar.TicksPerMinute;
        const long second = TimeSpan.TicksPerSecond;
        var type = typeof(BusTimetableWindow);
        var create = type.GetMethod("CreatePages", Static);
        var shift = type.GetMethod("ShiftGroup", Static);
        var read = type.GetMethod("ReadDay", Static);
        var down = new ServicePeriod[7][];
        var up = new ServicePeriod[7][];
        for (int day = 0; day < 7; day++)
        {
            long t = (420 + day) * minute + 37 * second + 931;
            down[day] = new[] {
                ServicePeriod.Exact(t, t + 60 * minute, 10, 4, 9102u),
                ServicePeriod.Exact(t + 60 * minute, t + 90 * minute, 0, 1, 0),
                ServicePeriod.Exact(t + 90 * minute, t + 100 * minute, ServicePeriod.FirstAndLast, 2, 0),
                ServicePeriod.Single(t + 224 * minute),
                ServicePeriod.Exact(1420 * minute + second, 1510 * minute + second, 15, 3, 0) };
            up[day] = Calendar.CreateOperatingDefaults(day);
        }
        down[2] = new ServicePeriod[0];
        var raw = new[] { new LegacyDeparture(361 * minute + 17 * second, 2, 0, 0),
            new LegacyDeparture(379 * minute + 34 * second, 2, 0, 1) };
        down[3] = new[] { ServicePeriod.Imported(360, 380, 5, raw).WithHeadwaySource(raw) };
        var pages = (Array)create.Invoke(null, new object[] { down, up });
        int[] groups = { 3, 0, 0, 0, 0, 1, 2 };
        for (int side = 0; side < 2; side++)
        for (int group = 0; group < 4; group++)
        foreach (int sign in new[] { -1, 1 })
        {
            var original = pages.GetValue(side, group);
            original.GetType().GetField("Selected", Hidden).SetValue(original, 0);
            var updated = (Array)shift.Invoke(null, new object[] { pages, (Direction)side, group, sign });
            var shifted = updated.GetValue(side, group);
            Check((int)shifted.GetType().GetField("Selected", Hidden).GetValue(shifted) == 0,
                "Shifting reset the selected row.");
            var undone = (Array)shift.Invoke(null, new object[] { updated, (Direction)side, group, -sign });
            for (int d = 0; d < 2; d++)
            for (int day = 0; day < 7; day++)
            {
                bool moved = d == side && group == groups[day];
                Check(Object.ReferenceEquals(pages.GetValue(d, groups[day]), updated.GetValue(d, groups[day])) != moved,
                    "The other direction or date group was changed.");
                var before = (DaySchedule)read.Invoke(null, new object[] { pages, (Direction)d, day });
                var after = (DaySchedule)read.Invoke(null, new object[] { updated, (Direction)d, day });
                var back = (DaySchedule)read.Invoke(null, new object[] { undone, (Direction)d, day });
                var a = Calendar.ExpandDay(before);
                var b = Calendar.ExpandDay(after);
                var c = Calendar.ExpandDay(back);
                Check(a.Length == b.Length && a.Length == c.Length && before.PeriodCount == after.PeriodCount,
                    "A shift changed trip counts or filled an empty weekday.");
                for (int i = 0; i < a.Length; i++)
                    Check(b[i].Ticks == a[i].Ticks + (moved ? sign * minute : 0) && a[i].Ticks == c[i].Ticks
                        && a[i].PreferSize == b[i].PreferSize && a[i].TrainConfiguration == b[i].TrainConfiguration
                        && a[i].LegacyTableIndex == b[i].LegacyTableIndex, "A shifted departure lost time or vehicle data.");
                for (int i = 0; i < before.PeriodCount; i++)
                {
                    var p = before.PeriodAt(i);
                    var q = after.PeriodAt(i);
                    Check(p.IntervalMinutes == q.IntervalMinutes && p.StartTicks == back.PeriodAt(i).StartTicks &&
                        p.EndTicks == back.PeriodAt(i).EndTicks, "Headway or bounds did not survive an inverse shift.");
                    if (p.HeadwaySourceRows != null)
                        Check(q.HeadwaySourceRows[0].Ticks == p.HeadwaySourceRows[0].Ticks + (moved ? sign * minute : 0),
                            "Imported headway source was not moved with the displayed departures.");
                }
            }
        }
        // A later weekday at the boundary must reject the entire operation.
        foreach (int sign in new[] { -1, 1 })
        {
            down[4] = new[] { ServicePeriod.Single(sign < 0 ? 0 : 1800 * minute) };
            pages = (Array)create.Invoke(null, new object[] { down, up });
            var before = (DaySchedule)read.Invoke(null, new object[] { pages, Direction.Down, 1 });
            try
            {
                shift.Invoke(null, new object[] { pages, Direction.Down, 0, sign });
                throw new InvalidOperationException("Out-of-range group shift was accepted.");
            }
            catch (TargetInvocationException error)
            {
                Check(error.InnerException is ArgumentException && error.InnerException.Message.Contains("06:00"),
                    "Missing shift limit warning.");
            }
            var after = (DaySchedule)read.Invoke(null, new object[] { pages, Direction.Down, 1 });
            Check(before.PeriodAt(0).StartTicks == after.PeriodAt(0).StartTicks, "Rejected shift partially applied.");
        }
        // Midnight shared with an untouched next day must not add or lose a trip.
        down[4] = new ServicePeriod[0];
        down[5] = new[] { new ServicePeriod(1400, 1440, 10) };
        down[6] = new[] { new ServicePeriod(0, 60, 10) };
        pages = (Array)create.Invoke(null, new object[] { down, up });
        try
        {
            shift.Invoke(null, new object[] { pages, Direction.Down, 1, -1 });
            throw new InvalidOperationException("Shared end silently added a trip.");
        }
        catch (TargetInvocationException error)
        {
            Check(error.InnerException is ArgumentException && error.InnerException.Message.Contains("班次"),
                "Shared end warning missing.");
        }
    }

    private static void Run()
    {
        TimetableText.TestEnglish = false;
        CheckNarrowPreviewAndDirectionCopy();
        CheckDirectionShift();
        float[] centers = BusTimetableWindow.FooterCenters();
        float dropdown = BusTimetableWindow.FooterDropdownWidth / 2f;
        Check(centers.Length == 5 && centers[0] - dropdown == -384 && centers[4] + 65 == 384
            && centers[1] - 52 - (centers[0] + dropdown) == 10
            && centers[2] - dropdown - (centers[1] + 52) == 10
            && centers[3] - 65 - (centers[2] + dropdown) == 10
            && centers[4] - 65 - (centers[3] + 65) == 10,
            "The footer must fill the window with equal dropdowns and consistent gaps.");
        CheckOvernightApplyMessages();
        CheckConfirmationLayout();
        CheckEnglishTimetableText();
        var viewport = new UnityEngine.Vector2(1920, 1080);
        var editor = new UnityEngine.Vector2(790, 422);
        var detail = new UnityEngine.Vector2(540, 480);
        Check(BusTimetablePreview.PreviewPosition(new UnityEngine.Vector2(-100, 80), editor, detail, viewport).x
            == -100 + (790 + 540) / 2 + 12, "Preview placement lost its editor anchor.");
        Check(BusTimetablePreview.PreviewPosition(new UnityEngine.Vector2(360, 0), editor, detail, viewport).x < 0,
            "Preview must use the left when the right cannot fit.");
        var scaled4K = new UnityEngine.Vector2(3840f / 1.75f, 2160f / 1.75f);
        int fitted = BusTimetablePreview.AvailablePreviewWidth(scaled4K.x, 0, (int)editor.x, true);
        var fittedPreview = new UnityEngine.Vector2(fitted, 622);
        var placed = BusTimetablePreview.PreviewPosition(UnityEngine.Vector2.zero, editor, fittedPreview, scaled4K);
        Check(fitted == 678 && placed.x - fittedPreview.x / 2 >= editor.x / 2 + 12
            && placed.x + fittedPreview.x / 2 <= scaled4K.x / 2 - 12,
            "The preview must fit to the right without covering the editor at 4K/175%.");
        var search = new BusTimetableBinding { LineName = "公交 线路 1", LineNumber = "5001 公交1",
            CopySourceNumbers = new[] { "5003 公交2", "5102 无轨102", "5202 无轨202", "5201 无轨201" } };
        string[] choices = { "周一至周四时刻表", "周五时刻表", "周六时刻表", "周日时刻表",
            "公交 线路 2 - 103N", "无轨电车 线路 102", "无轨电车 线路 202", "无轨电车 线路 201 - 201P" };
        foreach (string query in new[] { "103N", "5003", "公交2路", "无轨102", "202", "201P", "１０３ｎ" })
            Check(BusTimetableSearchMenu.Filter(query, false, choices, search).Length == 1, "Line search failed: " + query);
        Check(BusTimetableSearchMenu.Filter("5001", false, choices, search).Length == 4, "Current line search must offer its four day groups.");
        var sameNumber = new BusTimetableBinding {
            DualDispatch = true, LineName = "公交 线路 1", LineNumber = "1 公交1 5001",
            CopySourceNames = new[] { "有轨电车 线路 1", "有轨电车 线路 11", "公交 线路 2" },
            CopySourceNumbers = new[] { "1 有轨1 6800", "11 有轨11 6951", "2 公交2 7310" }
        };
        string[] mixedLabels = BusTimetableWindow.CopyLabels(sameNumber);
        foreach (string key in new[] { "1", "１路" })
        {
            int[] matches = BusTimetableSearchMenu.Filter(key, false, mixedLabels, sameNumber);
            Check(matches.Length == 7 && matches[0] == 0 && matches[5] == 5 && matches[6] == 6,
                "A matching line on another mode was hidden by the current route number.");
        }
        int[] tramOnly = BusTimetableSearchMenu.Filter("有轨电车1路", false, mixedLabels, sameNumber);
        Check(tramOnly.Length > 0 && tramOnly[0] == 6, "Mode-qualified route search failed.");
        Check(BusTimetableSearchMenu.Filter("公交1", false, mixedLabels, sameNumber).Length == 6,
            "The local route alias must still find its own day groups and directions.");
        Check(BusTimetableSearchMenu.Filter("不存在的编号9999", false, choices, search).Length == 0,
            "Unknown route queries must produce an empty result.");
        Check(BusTimetableSearchMenu.Filter("客流", true, new[] { "均衡", "大客流", "+ 创建时刻表" }, search)[0] == 1,
            "The default menu must use the same fuzzy line filter.");
        Check(BusTimetableSearchMenu.VisibleDropdownRows(100, 0, 1080) == 16
            && BusTimetableSearchMenu.VisibleDropdownRows(100, -183, 900) == 10
            && BusTimetableSearchMenu.VisibleDropdownRows(3, -183, 900) == 3,
            "Dropdowns should double their vertical capacity and fit below the original field.");
        var closeDay = new DaySchedule(Direction.Down, 1, new[] { new ServicePeriod(360, 419, 20),
            new ServicePeriod(420, 480, 20), new ServicePeriod(480, 500, 0) });
        DaySchedule trimmed = Calendar.TrimUnusedEnds(closeDay, null);
        Check(trimmed.Periods[0].EndMinute == 400 && trimmed.Periods[1].EndMinute == 480
            && trimmed.Periods[2].EndMinute == 500
            && Calendar.ExpandDay(closeDay).Length == Calendar.ExpandDay(trimmed).Length,
            "Saving must close unused ends without dropping scheduled departures or changing stopped periods.");
        var evening = new DaySchedule(Direction.Down, 1, new[] { new ServicePeriod(990, 1110, 11, 3, 0),
            new ServicePeriod(1110, 1260, 13, 3, 0) });
        DaySchedule trimmedEvening = Calendar.TrimUnusedEnds(evening, null);
        Check(trimmedEvening.Periods[0].EndMinute == 1100 && trimmedEvening.Periods[1].StartMinute == 1110
            && trimmedEvening.Periods[0].PreferSize == 3
            && Calendar.ExpandDay(evening).Length == Calendar.ExpandDay(trimmedEvening).Length,
            "The 16:30 row must close at 18:20, and 18:30 must stay the next row's first trip.");
        var late = new DaySchedule(Direction.Down, 0, new[] { new ServicePeriod(1380, 1440, 20) });
        var early = new DaySchedule(Direction.Down, 1, new[] { new ServicePeriod(0, 60, 20) });
        Check(Calendar.TrimUnusedEnds(late, early).Periods[0].EndMinute == 1440,
            "A following day's 00:00 departure owns the shared midnight boundary.");
        int minutes;
        Check(TimetableValue.TryRead("24:00", TimetableValue.End, out minutes) && minutes == 1440,
            "Midnight at the end of the operating day was lost.");
        Check(TimetableValue.TryRead("24:20", TimetableValue.End, out minutes) && minutes == 1460,
            "Overnight input did not preserve the day offset.");
        Check(!TimetableValue.TryRead("24:20", TimetableValue.Start, out minutes),
            "A service period can start outside its operating day.");
        Check(!TimetableValue.TryRead("06:60", TimetableValue.End, out minutes),
            "Invalid minutes were accepted.");
        Check(!TimetableValue.TryRead("+7", TimetableValue.Interval, out minutes),
            "A signed value was accepted as a minute interval.");
        Check(TimetableValue.Format(TimetableValue.End, 1460) == "00:20",
            "The editor must display overnight departures using the ordinary clock.");
        Check(TimetableValue.Format(TimetableValue.End, 1440) == "00:00",
            "The end of the operating day must display midnight.");
        Check(TimetableValue.Step(TimetableValue.End, 0, -1) == 1439,
            "The end-time down arrow must wrap midnight back to 23:59.");
        Check(BusTimetablePreview.FormatDeparture(1444 * Calendar.TicksPerMinute) == "00:04",
            "The preview must display ordinary clock times.");
        Check(BusTimetablePreview.FormatDeparture(422 * Calendar.TicksPerMinute + TimeSpan.TicksPerSecond * 30) == "07:02:30",
            "Preview rounded an exact imported single departure.");
        var previewDay = new DaySchedule(Direction.Down, 0, new[] {
            ServicePeriod.Single(360 * Calendar.TicksPerMinute).WithVehiclePreference(3, 0),
            ServicePeriod.Single(386 * Calendar.TicksPerMinute).WithVehiclePreference(2, 0),
            ServicePeriod.Single(394 * Calendar.TicksPerMinute).WithVehiclePreference(1, 0),
            ServicePeriod.Single(420 * Calendar.TicksPerMinute),
            ServicePeriod.Single(1444 * Calendar.TicksPerMinute).WithVehiclePreference(3, 0) });
        string[][] hourRows = BusTimetablePreview.BuildHourRows(Calendar.ExpandDay(previewDay), 3);
        Check(hourRows.Length == 3 && hourRows[0][0] == "06" && hourRows[0][1] == "00L  26M  34S"
            && hourRows[1][0] == "07" && hourRows[1][1] == "00"
            && hourRows[2][0] == "次日00" && hourRows[2][1] == "04L", "Hourly preview grouping, fleet suffix, or overnight order changed.");
        hourRows = BusTimetablePreview.BuildHourRows(Calendar.ExpandDay(previewDay), 2);
        Check(hourRows[1][0] == "" && hourRows[1][1] == "34S", "Wrapped hour rows must not repeat the hour.");
        var previousDay = new DaySchedule(Direction.Down, 6, new[] { ServicePeriod.Single(1451 * Calendar.TicksPerMinute) });
        var nextDay = new DaySchedule(Direction.Down, 1, new[] { ServicePeriod.Single(420 * Calendar.TicksPerMinute) });
        var calendarRows = BusTimetablePreview.BuildPreviewHourRows(
            BusTimetablePreview.OrderByDisplayDate(previousDay, previewDay, nextDay), 10);
        Check(calendarRows[0][0] == "00" && calendarRows[0][1] == "11" && calendarRows[7][1] == "00"
            && calendarRows[24][0] == "次日00" && calendarRows[24][1] == "04L",
            "Only genuine next-date departures belong after the 23:00 section.");
        int[] weekday = {20,10,15,20,20,15,10,15,20};
        int[] weekend = {30,20,20,15,15,15,15,20,30};
        for (int day = 0; day < 7; day++) {
            ServicePeriod[] defaults = Calendar.CreateOperatingDefaults(day);
            Check(defaults.Length == 10 && defaults[0].IntervalMinutes == 0 && defaults[1].StartMinute == 360
                && defaults[9].EndMinute == 1320, "Default operating bounds must be 06:00 to 22:00.");
            for (int i = 1; i < 10; i++) Check(defaults[i].IntervalMinutes == (day >= 1 && day <= 5 ? weekday : weekend)[i-1],
                "Incorrect default headway.");
        }
        var input = new BusTimetableBinding();
        Check(!input.LegacyMode && input.SecondaryDepotIndex == -1,
            "An unconfigured line did not open in the new single-depot editor.");
        Check(typeof(UnityEngine.MonoBehaviour).IsAssignableFrom(typeof(BusTimetableWindow)),
            "Editor is not a native Unity component.");
        var departureLabel = (UILabel)FormatterServices.GetUninitializedObject(typeof(UILabel));
        departureLabel.lineWidth = 24;
        departureLabel.color = new UnityEngine.Color(0.502f, 0.502f, 0.502f, 1);
        BusTimetablePreview.ApplyDepartureAppearance(departureLabel, new UnityEngine.Color(1, 1, 1, 1));
        Check(departureLabel.lineWidth == 354 && departureLabel.color.r == 1 && departureLabel.color.a == 1,
            "The preview inherited the narrow grey native hour label style.");
        Check(typeof(BusTimetableWindow).GetMethod("BlocksMapSelection", BindingFlags.Public | BindingFlags.Static)
            .ReturnType == typeof(bool), "The native map-selection guard does not expose a boolean hook.");
        CheckDraft(input);
        CheckIndependentPeriods();
        CheckDynamicPeriods();
        CheckBoundaryEditingAndIntervalModes();
        CheckGroupedImbalance();
        CheckSingleTemplateIntoDual();
        CheckDefaultTemplateSelection();
        CheckDefaultMenuIdentity();
        CheckSingleTemplateDraftHasNoHiddenUp();
        CheckTemplateStartingPointAndWindowBounds();
        CheckNativeTemplateRenameContract();
        CheckFullDayPreviewCapacity();
        Check(BusTimetableWindow.ValidTemplateName("一二三四五六") &&
            !BusTimetableWindow.ValidTemplateName("一二三四五六七"),
            "Template name validation must accept six Chinese characters and reject seven.");
        CheckGroupedTrainPreferences();
        CheckClockDisplayKeepsOvernightBounds();
        CheckHeadwayKeepsActualServiceBounds();
        CheckHeadwayKeepsSourceAndOvernightBounds();
        CheckHeadwayKeepsSourceGapWithinContinuousService();
        System.Console.WriteLine("Native timetable UI types compiled against original game references; input and preview checks passed.");
    }

    private static void CheckHeadwayKeepsSourceGapWithinContinuousService()
    {
        long minute = Calendar.TicksPerMinute;
        ServicePeriod period = ServicePeriod.Imported(0, 360, 10, new[] {
            new LegacyDeparture(0, 4, 3833, 0), new LegacyDeparture(5 * minute, 4, 3833, 0),
            new LegacyDeparture(240 * minute, 4, 3833, 0), new LegacyDeparture(245 * minute, 4, 3833, 0),
            new LegacyDeparture(10 * minute, 2, 0, 1), new LegacyDeparture(140 * minute, 2, 0, 1),
            new LegacyDeparture(250 * minute, 2, 0, 1)
        });
        LegacyDeparture[] rows = period.WithTiming(0, 360, 10, false, false).LegacyDepartures;
        bool firstClose = false;
        bool secondOpen = false;
        bool bridgingDeparture = false;
        foreach (LegacyDeparture row in rows)
        {
            if (row.LegacyTableIndex == 0)
            {
                Check(row.Ticks <= 5 * minute || row.Ticks >= 240 * minute,
                    "Another source's continuous service reopened an inactive source timetable.");
                firstClose |= row.Ticks == 5 * minute;
                secondOpen |= row.Ticks == 240 * minute;
            }
            if (row.Ticks == 230 * minute)
                bridgingDeparture = row.LegacyTableIndex == 1 && row.PreferSize == 2;
        }
        Check(firstClose && secondOpen && bridgingDeparture,
            "A source's re-opening or closing departure was lost, or the active source stopped bridging the gap.");
    }

    private static void CheckHeadwayKeepsSourceAndOvernightBounds()
    {
        long minute = Calendar.TicksPerMinute;
        ServicePeriod period = ServicePeriod.Imported(0, 360, 10, new[] {
            new LegacyDeparture(30 * minute, 4, 3833, 0), new LegacyDeparture(45 * minute, 4, 3833, 0),
            new LegacyDeparture(50 * minute, 2, 0, 1), new LegacyDeparture(58 * minute, 2, 0, 1),
            new LegacyDeparture(1460 * minute, 4, 3833, 0), new LegacyDeparture(1482 * minute, 4, 3833, 0)
        });
        ServicePeriod adjusted = period.WithTiming(0, 360, 7, false, false);
        LegacyDeparture[] rows = adjusted.LegacyDepartures;
        Check(rows.Length == 12 && rows[0].Ticks == 30 * minute && rows[3].Ticks == 45 * minute &&
            rows[4].Ticks == 50 * minute && rows[6].Ticks == 58 * minute,
            "A headway edit moved a source timetable endpoint or filled a gap in service.");
        Check(rows[7].Ticks == 1460 * minute && rows[11].Ticks == 1482 * minute &&
            rows[7].TrainConfiguration == 3833 && rows[4].PreferSize == 2,
            "The retimed imported departures lost their overnight offset or vehicle preferences.");
    }

    private static void CheckGroupedTrainPreferences()
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        Type window = typeof(BusTimetableWindow);
        object editor = FormatterServices.GetUninitializedObject(window);
        long minute = Calendar.TicksPerMinute;
        var binding = new BusTimetableBinding();
        binding.Down = new ServicePeriod[7][];
        binding.Down[1] = new[] { ServicePeriod.Imported(360, 380, 5, new[] {
            new LegacyDeparture(360 * minute, 4, 3833, 0), new LegacyDeparture(365 * minute, 2, 0, 1) }) };
        binding.Down[2] = new[] { new ServicePeriod(362, 382, 5, 4, 1234) };
        window.GetField("binding", Hidden).SetValue(editor, binding);
        var pages = (Array)window.GetMethod("CreatePages", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { binding.Down, null });
        MethodInfo makeDraft = window.GetMethod("MakeDraft", Hidden);
        var unchanged = (BusTimetableDraft)makeDraft.Invoke(editor, new object[] { pages, false });
        Check(Calendar.ExpandDay(unchanged.GetDay(Direction.Down, 2))[0].Ticks == 362 * minute,
            "Opening a weekday group applied Monday's times to Tuesday before an edit.");

        object page = pages.GetValue(0, 0);
        object row = ((Array)page.GetType().GetField("Rows", Hidden).GetValue(page)).GetValue(0);
        Type rowType = row.GetType();
        Check((int)rowType.GetProperty("PreferSize", Hidden).GetValue(row, null) == 4,
            "The grouped row did not select the largest original vehicle preference.");
        rowType.GetField("Interval", Hidden).SetValue(row, "10");
        var edited = (BusTimetableDraft)makeDraft.Invoke(editor, new object[] { pages, false });
        Departure[] monday = Calendar.ExpandDay(edited.GetDay(Direction.Down, 1));
        Departure[] tuesday = Calendar.ExpandDay(edited.GetDay(Direction.Down, 2));
        Check(monday.Length == 2 && monday[0].TrainConfiguration == 3833 && monday[1].PreferSize == 4,
            "The period did not apply its largest original vehicle preference consistently.");
        Check(tuesday[1].Ticks == 372 * minute && tuesday[1].TrainConfiguration == 3833,
            "The grouped vehicle preference changed Tuesday's unaffected times.");

        rowType.GetMethod("SetVehiclePreference", Hidden).Invoke(row, new object[] { 4, 9876u });
        edited = (BusTimetableDraft)makeDraft.Invoke(editor, new object[] { pages, false });
        Check(Calendar.ExpandDay(edited.GetDay(Direction.Down, 1))[1].TrainConfiguration == 9876 &&
            Calendar.ExpandDay(edited.GetDay(Direction.Down, 2))[1].TrainConfiguration == 9876,
            "An explicit custom train selection did not apply to the whole weekday group.");
    }

    private static void CheckClockDisplayKeepsOvernightBounds()
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        Type window = typeof(BusTimetableWindow);
        object editor = FormatterServices.GetUninitializedObject(window);
        var binding = new BusTimetableBinding();
        binding.Down = new ServicePeriod[7][];
        binding.Down[1] = new[] { new ServicePeriod(1260, 1460, 20, 3, 0) };
        window.GetField("binding", Hidden).SetValue(editor, binding);
        var pages = (Array)window.GetMethod("CreatePages", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { binding.Down, null });
        object row = ((Array)pages.GetValue(0, 0).GetType().GetField("Rows", Hidden)
            .GetValue(pages.GetValue(0, 0))).GetValue(0);
        Check((string)row.GetType().GetField("End", Hidden).GetValue(row) == "00:20",
            "The overnight row leaked its internal day offset into the input field.");
        row.GetType().GetField("Interval", Hidden).SetValue(row, "10");
        var draft = (BusTimetableDraft)window.GetMethod("MakeDraft", Hidden)
            .Invoke(editor, new object[] { pages, false });
        Check(draft.GetDay(Direction.Down, 1).Periods[0].EndMinute == 1460,
            "A headway-only edit lost the overnight end after clock-only display.");
        row.GetType().GetField("End", Hidden).SetValue(row, "00:30");
        draft = (BusTimetableDraft)window.GetMethod("MakeDraft", Hidden)
            .Invoke(editor, new object[] { pages, false });
        Check(draft.GetDay(Direction.Down, 1).Periods[0].EndMinute == 1470,
            "Editing a clock-only end did not infer the next operating day.");
    }

    private static void CheckHeadwayKeepsActualServiceBounds()
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        Type window = typeof(BusTimetableWindow);
        object editor = FormatterServices.GetUninitializedObject(window);
        long minute = Calendar.TicksPerMinute;
        long first = 325 * minute + TimeSpan.TicksPerSecond * 30;
        long last = 358 * minute + TimeSpan.TicksPerSecond * 30;
        var binding = new BusTimetableBinding();
        binding.Down = new ServicePeriod[7][];
        binding.Down[1] = new[] { ServicePeriod.Imported(0, 360, 12, new[] {
            new LegacyDeparture(first, 2, 0, 0), new LegacyDeparture(340 * minute, 2, 0, 0),
            new LegacyDeparture(last, 2, 0, 0) }) };
        window.GetField("binding", Hidden).SetValue(editor, binding);
        var pages = (Array)window.GetMethod("CreatePages", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { binding.Down, null });
        object page = pages.GetValue(0, 0);
        object row = ((Array)page.GetType().GetField("Rows", Hidden).GetValue(page)).GetValue(0);
        Type rowType = row.GetType();
        MethodInfo makeDraft = window.GetMethod("MakeDraft", Hidden);
        rowType.GetField("Interval", Hidden).SetValue(row, "17");
        var draft = (BusTimetableDraft)makeDraft.Invoke(editor, new object[] { pages, false });
        Departure[] departures = Calendar.ExpandDay(draft.GetDay(Direction.Down, 1));
        Check(departures.Length == 3 && departures[0].Ticks == first &&
            departures[1].Ticks == first + 17 * minute && departures[2].Ticks == last,
            "Editing the headway moved exact first or last departures to the displayed service bucket edges.");

        rowType.GetField("Start", Hidden).SetValue(row, "05:30");
        draft = (BusTimetableDraft)makeDraft.Invoke(editor, new object[] { pages, false });
        DaySchedule edited = draft.GetDay(Direction.Down, 1);
        Check(edited.Periods[0].EndTicks == last && Calendar.ExpandDay(edited)[0].Ticks == 330 * minute,
            "Explicitly editing the start failed to keep the unedited actual ending boundary.");

        rowType.GetField("Start", Hidden).SetValue(row, "00:00");
        rowType.GetField("End", Hidden).SetValue(row, "05:59");
        draft = (BusTimetableDraft)makeDraft.Invoke(editor, new object[] { pages, false });
        edited = draft.GetDay(Direction.Down, 1);
        Check(edited.Periods[0].EndTicks == 359 * minute && Calendar.ExpandDay(edited)[0].Ticks == first,
            "Explicitly editing the end failed to keep the unedited exact first departure.");
    }

    private static void CheckIndependentPeriods()
    {
        const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
        const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        Type window = typeof(BusTimetableWindow);
        object editor = FormatterServices.GetUninitializedObject(window);
        var input = new BusTimetableBinding();
        input.DualDispatch = true;
        input.Down = new ServicePeriod[7][];
        input.Up = new ServicePeriod[7][];
        input.Down[1] = new[] { new ServicePeriod(360, 380, 10, 1, 0) };
        input.Up[1] = new[] { new ServicePeriod(395, 415, 20, 2, 0), ServicePeriod.Single(450 * Calendar.TicksPerMinute) };
        window.GetField("binding", PrivateInstance).SetValue(editor, input);
        object pages = window.GetMethod("CreatePages", PrivateStatic).Invoke(null,
            new object[] { input.Down, input.Up });
        var draft = (BusTimetableDraft)window.GetMethod("MakeDraft", PrivateInstance).Invoke(editor,
            new[] { pages, (object)false });
        for (int day = 1; day <= 4; day++)
        {
            DaySchedule down = draft.GetDay(Direction.Down, day);
            DaySchedule up = draft.GetDay(Direction.Up, day);
            Departure[] downRows = Calendar.ExpandDay(down);
            Departure[] upRows = Calendar.ExpandDay(up);
            Check(downRows.Length == 3 && upRows.Length == 3,
                "Different direction periods must balance by daily departures only.");
            Check(down.Periods.Length == 1 && up.Periods.Length == 2,
                "Direction period counts were coupled.");
            Check(downRows[0].Ticks == 360 * Calendar.TicksPerMinute &&
                downRows[2].Ticks == 380 * Calendar.TicksPerMinute &&
                upRows[0].Ticks == 395 * Calendar.TicksPerMinute &&
                upRows[2].Ticks == 450 * Calendar.TicksPerMinute,
                "Independent first or last departures were changed.");
            Check(downRows[0].PreferSize == 1 && upRows[0].PreferSize == 2,
                "Independent direction vehicle preferences were changed.");
        }
    }

    private static void CheckSingleTemplateIntoDual()
    {
        var week = new ServicePeriod[7][];
        for (int day = 0; day < week.Length; day++) week[day] = new[] { new ServicePeriod(360,420,13,2,0) };
        var result = BusTimetableWindow.ResolveDefaultTemplate("模板", delegate(string name) {
            return new BusTimetableCopySource { Down = week, Up = new ServicePeriod[7][] };
        }, true);
        for(int day=0;day<7;day++)
            Check(Calendar.ValidateOperatingDay(new DaySchedule(Direction.Down,day,result.Down[day]),
                new DaySchedule(Direction.Up,day,result.Up[day])).IsBalanced,
                "Single-direction template must fill both directions with the same timetable.");
    }

    private static void CheckGroupedImbalance()
    {
        var down = new ServicePeriod[7][];
        var up = new ServicePeriod[7][];
        for (int day = 0; day < 7; day++) { down[day] = new ServicePeriod[0]; up[day] = new ServicePeriod[0]; }
        down[1] = up[1] = new[] { ServicePeriod.Single(360 * Calendar.TicksPerMinute) };
        down[2] = new[] { ServicePeriod.Single(360 * Calendar.TicksPerMinute), ServicePeriod.Single(420 * Calendar.TicksPerMinute) };
        up[2] = new[] { ServicePeriod.Single(360 * Calendar.TicksPerMinute) };
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var pages = typeof(BusTimetableWindow).GetMethod("CreatePages", flags).Invoke(null,new object[]{down,up});
        Check((bool)typeof(BusTimetableWindow).GetMethod("GroupHasImbalance",flags).Invoke(null,new object[]{pages,0}),
            "Monday balance must not hide Tuesday imbalance in the grouped page.");
        Check((string)typeof(BusTimetableWindow).GetMethod("GroupCountText",flags).Invoke(null,new object[]{pages,Direction.Down,0}) == "0–2 班",
            "Grouped departure count must disclose differing weekdays.");
    }

    private static void CheckTemplateStartingPointAndWindowBounds()
    {
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Static;
        MethodInfo visible=typeof(BusTimetableWindow).GetMethod("VisibleEditorRows",flags);
        Check(visible!=null,"Editor needs the user-defined ten-to-fifteen row viewport.");
        foreach(int count in new[]{0,1,9,10,11,15,16,32})
            Check((int)visible.Invoke(null,new object[]{count})==Math.Max(10,Math.Min(15,count)),
                "Editor viewport violates the ten-to-fifteen row requirement.");
        MethodInfo defaults=typeof(BusTimetableWindow).GetMethod("CreateTemplateDefaults",flags);
        Check(defaults!=null,"New templates must have a canonical balanced starting point.");
        foreach(bool dual in new[]{false,true})
        {
            var source=(BusTimetableCopySource)defaults.Invoke(null,new object[]{dual});
            for(int day=0;day<7;day++)
            {
                ServicePeriod[] expected=Calendar.CreateOperatingDefaults(day,false);
                Check(source.Down[day].Length==10,"New template must contain ten balanced periods.");
                for(int row=0;row<10;row++)
                    Check(source.Down[day][row].StartTicks==expected[row].StartTicks &&
                        source.Down[day][row].EndTicks==expected[row].EndTicks &&
                        source.Down[day][row].IntervalMinutes==expected[row].IntervalMinutes,
                        "New template must ignore current line draft and custom preset overrides.");
                Check(!dual ? source.Up==null : Calendar.ValidateOperatingDay(
                    new DaySchedule(Direction.Down,day,source.Down[day]),
                    new DaySchedule(Direction.Up,day,source.Up[day])).IsBalanced,
                    "A new directional template must start with paired services.");
            }
        }
    }

    private static void CheckOvernightApplyMessages()
    {
        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.NonPublic;
        Type type = typeof(BusTimetableWindow);
        object editor = FormatterServices.GetUninitializedObject(type);
        type.GetField("binding", instance).SetValue(editor, new BusTimetableBinding());
        MethodInfo createPages = type.GetMethod("CreatePages", staticFlags);
        MethodInfo makeDraft = type.GetMethod("MakeDraft", instance);
        var week = new ServicePeriod[Calendar.DaysPerWeek][];
        for (int day = 0; day < week.Length; day++) week[day] = new ServicePeriod[0];
        for (int day = 1; day <= 4; day++) week[day] = new[] { new ServicePeriod(360, 420, 10) };
        week[0] = new[] { new ServicePeriod(1380, 360, 13) };
        object pages = createPages.Invoke(null, new object[] { week, null });
        Check(makeDraft.Invoke(editor, new[] { pages, (object)false }) is BusTimetableDraft,
            "The editor must accept a day change at 06:00 when there is no duplicate departure.");
        week[0] = new[] { new ServicePeriod(1380, 360, 15) };
        pages = createPages.Invoke(null, new object[] { week, null });
        Check(makeDraft.Invoke(editor, new[] { pages, (object)false }) is BusTimetableDraft,
            "The prior 06:00 departure must yield the shared boundary to Monday service.");

        string[] errors = { "本线路当日时刻表与前日存在重叠时段，请检查时刻表设置！",
            "跨日时段的结束时间不得晚于次日 06:00。" };
        for (int i = 0; i < errors.Length; i++)
        {
            for (int day = 1; day <= 4; day++) week[day] = new[] { new ServicePeriod(i == 0 ? 359 : 360, 420, 10) };
            week[0] = new[] { new ServicePeriod(1380, 360 + i, 15) };
            pages = createPages.Invoke(null, new object[] { week, null });
            string message = null;
            try { makeDraft.Invoke(editor, new[] { pages, (object)false }); }
            catch (TargetInvocationException error) { message = error.InnerException.Message; }
            Check(message == errors[i], "Apply must reject the draft with the requested message: " + message);
        }
        week[0] = new ServicePeriod[0];
        for (int day = 1; day <= 4; day++) week[day] = new[] {
            ServicePeriod.Single(360 * Calendar.TicksPerMinute), ServicePeriod.Single(360 * Calendar.TicksPerMinute) };
        pages = createPages.Invoke(null, new object[] { week, null });
        string overlap = null;
        try { makeDraft.Invoke(editor, new[] { pages, (object)false }); }
        catch (TargetInvocationException error) { overlap = error.InnerException.Message; }
        Check(overlap == TimetableConflict.SameDay, "Duplicate departure errors must appear in Chinese without parameter names.");
    }

    private static void CheckConfirmationLayout()
    {
        Converter<string, float> measure = delegate(string text) {
            float width = text.Length;
            foreach (char letter in text) if (letter == '时') width++;
            return width;
        };
        string removal = BusTimetableConfirmation.RemoveMessage();
        string[] paragraphs = removal.Split('\n');
        Check(paragraphs.Length == 5 && paragraphs[0] == "确定删除本时段？删除后不可恢复。"
            && paragraphs[1] == "请选择由什么时段补足："
            && paragraphs[2].StartsWith("“不补足”") && paragraphs[3].StartsWith("“前一时段”")
            && paragraphs[4].StartsWith("“后一时段”"),
            "The deletion options must each begin a paragraph and use Chinese quotation marks.");
        string narrowRemoval = BusTimetableConfirmation.WrapMessage(removal, 16, measure);
        Check(narrowRemoval.Replace("\n", "") == removal.Replace("\n", ""),
            "The narrow confirmation must preserve all deletion text.");
        foreach (string line in narrowRemoval.Split('\n'))
            Check(measure(line) <= 16 && "，。；！？、：”".IndexOf(line[0]) < 0 && !line.EndsWith("“"),
                "A narrow deletion confirmation must preserve opening and closing punctuation.");
        foreach (bool toNew in new[] { false, true })
        {
            string original = BusTimetableConfirmation.Message(toNew);
            string wide = BusTimetableConfirmation.WrapMessage(original, 100, measure);
            Check(wide == original, "A wide dialog must retain the original paragraphs.");
            foreach (int width in new[] { 18, 32 })
            {
                string wrapped = BusTimetableConfirmation.WrapMessage(original, width, measure);
                Check(wrapped.Replace("\n", "") == original.Replace("\n", ""),
                    "Changing the available width must preserve the approved message.");
                foreach (string line in wrapped.Split('\n'))
                    Check(measure(line) <= width && "，。；！？、”".IndexOf(line[0]) < 0,
                        "The measured line must fit and must not start with stranded punctuation.");
            }
            Check(BusTimetableConfirmation.WrapMessage(original, 18, measure).Split('\n').Length
                > BusTimetableConfirmation.WrapMessage(original, 32, measure).Split('\n').Length,
                "Changing the native body's available width must reflow the message.");
        }
    }

    private static void CheckEnglishTimetableText()
    {
        TimetableText.TestEnglish = true;
        try
        {
            Check(BusTimetablePreview.BuildTitle("Bus Line 36", TimetableText.Group(0)) ==
                "Timetable Preview: Bus Line 36 Mon–Thu", "English preview title.");
            Check(BusTimetableWindow.ShortWarning(new ArgumentException("请输入有效的班距。")) ==
                "Enter a valid headway!", "English validation text.");
            string[] options = BusTimetableWindow.DefaultMenuOptions(new[] { "Shifts" });
            Check(options[0]=="Balanced" && options[1]=="High demand" && options[3]=="+ New Preset" &&
                TimetableText.PresetKey(options[1])=="大客流", "Localized presets retain their stored keys.");
            int mode;
            Check(TimetableValue.TryRead("First/last", TimetableValue.Interval, out mode) && mode == ServicePeriod.FirstAndLast,
                "Localized interval special modes must round trip.");
            string wrapped = BusTimetableConfirmation.WrapMessage("Choose how to fill the gap.", 13,
                delegate(string text) { return text.Length; });
            Check(wrapped == "Choose how to\nfill the gap.", "English confirmation should wrap at word boundaries.");
        }
        finally { TimetableText.TestEnglish = false; }
    }

    private static void CheckNativeTemplateRenameContract()
    {
        var field=typeof(BusTimetableBinding).GetField("NameDialogPrefab");
        Check(field!=null && field.FieldType==typeof(InputDialog),
            "Template rename must reuse the game's native InputDialog.");
        MethodInfo title=typeof(BusTimetableWindow).GetMethod("EditorTitle",BindingFlags.NonPublic|BindingFlags.Static);
        Check(title!=null,"Template name belongs in the title, not on the rename button.");
        var template=new BusTimetableBinding { EditingTemplate=true,LineName="irrelevant" };
        Check((string)title.Invoke(null,new object[]{template,"界面六字验证"})=="默认时刻表：界面六字验证",
            "The template title must show the accepted six-character name.");
        Check((string)title.Invoke(null,new object[]{template,String.Empty})=="默认时刻表：",
            "An unnamed template must not borrow the line name.");
        Check((string)title.Invoke(null,new object[]{new BusTimetableBinding { LineName="公交线路 1" },"ignored"})=="时刻表：公交线路 1",
            "Native template rename must not change line editor titles.");
    }

    private static void CheckFullDayPreviewCapacity()
    {
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Static;
        MethodInfo build=typeof(BusTimetablePreview).GetMethod("BuildPreviewHourRows",flags);
        Check(build!=null,"Preview must retain the full 00-to-23 hour table.");
        MethodInfo title=typeof(BusTimetablePreview).GetMethod("BuildTitle",flags);
        Check(title!=null && (string)title.Invoke(null,new object[]{"公交 线路 5","周一至周四"})==
            "时刻表预览：公交 线路 5 周一至周四","Preview title must include native line name and day group.");
        var sparsePeriods=new ServicePeriod[20];
        for(int i=0;i<sparsePeriods.Length;i++)sparsePeriods[i]=ServicePeriod.Single((360+45*i)*Calendar.TicksPerMinute);
        Departure[] sparse=Calendar.ExpandDay(new DaySchedule(Direction.Down,1,sparsePeriods));
        var sparseRows=(string[][])build.Invoke(null,new object[]{sparse,25});
        Check(sparseRows.Length==24 && sparseRows[0][0]=="00" && sparseRows[23][0]=="23",
            "Twenty departures still need space for the full operating day.");
        Departure[] dense=Calendar.ExpandDay(new DaySchedule(Direction.Down,1,new[]{new ServicePeriod(0,1440,3,3,0)}));
        Check(dense.Length>200,"Dense preview acceptance case is not dense enough.");
        foreach(int capacity in new[]{10,25})
        {
            var rows=(string[][])build.Invoke(null,new object[]{dense,capacity});
            int trips=0;
            foreach(string[] row in rows)
            {
                int count=row[1].Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries).Length;
                Check(count<=capacity,"An hourly preview row exceeds its slot capacity.");trips+=count;
            }
            Check(trips==dense.Length,"Wrapping lost dense preview departures or fleet suffixes.");
            if(capacity==10) Check(rows.Length>=48,"Three-minute directional service must wrap each hour.");
        }
        MethodInfo visible=typeof(BusTimetablePreview).GetMethod("VisiblePreviewRows",flags);
        Check(visible!=null && (int)visible.Invoke(null,new object[]{48,2000})==48 &&
            (int)visible.Invoke(null,new object[]{24,2000})==24 &&
            (int)visible.Invoke(null,new object[]{48,700})<=25,
            "Preview height must expand for wraps, retain a full day and stop at screen height.");
    }

    private static void CheckDynamicPeriods()
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        var week = new ServicePeriod[7][];
        week[1] = new[] { new ServicePeriod(360, 380, 10), new ServicePeriod(390, 410, 10) };
        week[2] = new[] { new ServicePeriod(362, 382, 10), new ServicePeriod(392, 412, 10),
            new ServicePeriod(420, 440, 10) };
        var pages = (Array)typeof(BusTimetableWindow).GetMethod("CreatePages", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { week, null });
        object page = pages.GetValue(0, 0);
        Type type = page.GetType();
        FieldInfo selected = type.GetField("Selected", Hidden);
        FieldInfo rows = type.GetField("Rows", Hidden);
        MethodInfo edit = type.GetMethod("Edit", Hidden);
        MethodInfo read = type.GetMethod("Read", Hidden);
        selected.SetValue(page, 0);
        edit.Invoke(page, new object[] { 0 });
        var monday = (DaySchedule)read.Invoke(page, new object[] { Direction.Down, 1 });
        var tuesday = (DaySchedule)read.Invoke(page, new object[] { Direction.Down, 2 });
        Check(monday.Periods.Length == 3 && monday.Periods[1].IntervalMinutes == 0 &&
            monday.Periods[1].StartMinute == 380 && monday.Periods[1].EndMinute == 380 &&
            tuesday.Periods[1].StartMinute == 382 && tuesday.Periods[1].EndMinute == 382 &&
            monday.Periods[2].StartMinute == 390 && tuesday.Periods[3].StartMinute == 420,
            "Insertion failed to preserve separate weekday rows and place the stopped period after the selection.");
        edit.Invoke(page, new object[] { 2 });
        tuesday = (DaySchedule)read.Invoke(page, new object[] { Direction.Down, 2 });
        Check(tuesday.Periods[0].IntervalMinutes == 0 && tuesday.Periods[0].StartMinute == 362 &&
            tuesday.Periods[0].EndMinute == 362 && tuesday.Periods[1].StartMinute == 362,
            "Moving a period lost the original operating-day data.");
        edit.Invoke(page, new object[] { 1 });
        tuesday = (DaySchedule)read.Invoke(page, new object[] { Direction.Down, 2 });
        Check(tuesday.Periods.Length == 3 && tuesday.Periods[0].StartMinute == 362,
            "Deleting the inserted period changed another period.");
        for (int index = 0; index < 40; index++) edit.Invoke(page, new object[] { 0 });
        Check(((Array)rows.GetValue(page)).Length == 32, "The editor must stop inserting at 32 periods.");
        for (int index = 0; index < 32; index++) edit.Invoke(page, new object[] { 1 });
        Check(((Array)rows.GetValue(page)).Length == 0, "Deleting the final period failed.");
        edit.Invoke(page, new object[] { 0 });
        Check(((Array)rows.GetValue(page)).Length == 1, "An empty page could not recover a period.");
    }

    private static void CheckBoundaryEditingAndIntervalModes()
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        var week = new ServicePeriod[7][];
        week[1] = new[] { new ServicePeriod(360, 380, 10), new ServicePeriod(390, 410, 10), new ServicePeriod(420, 440, 10) };
        var pages = (Array)typeof(BusTimetableWindow).GetMethod("CreatePages", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { week, null });
        object page = pages.GetValue(0, 0);
        Type type = page.GetType();
        FieldInfo selected = type.GetField("Selected", Hidden);
        MethodInfo read = type.GetMethod("Read", Hidden);
        selected.SetValue(page, 0);
        type.GetMethod("Edit", Hidden).Invoke(page, new object[] { 3 });
        var day = (DaySchedule)read.Invoke(page, new object[] { Direction.Down, 1 });
        Check(day.Periods[1].StartMinute == 410 && day.Periods[1].EndMinute == 420, "Moved row did not fill the destination gap.");
        type.GetMethod("Remove", Hidden).Invoke(page, new object[] { 1 });
        day = (DaySchedule)read.Invoke(page, new object[] { Direction.Down, 1 });
        Check(day.Periods[0].EndMinute == 420 && day.Periods[1].StartMinute == 420, "The previous row did not absorb the removed interval.");
        var rows = (Array)type.GetField("Rows", Hidden).GetValue(page);
        object first = rows.GetValue(0);
        first.GetType().GetField("End", Hidden).SetValue(first, "07:10");
        type.GetMethod("ConnectBoundary", Hidden).Invoke(page, new object[] { 0, TimetableValue.End, "07:00" });
        day = (DaySchedule)read.Invoke(page, new object[] { Direction.Down, 1 });
        Check(day.Periods[1].StartMinute == 430 && day.Periods[1].EndMinute == 440, "Changing an end time did not move the next start.");
        MethodInfo fill = type.GetMethod("CanFill", Hidden);
        Check(!(bool)fill.Invoke(page, new object[] { 0, -1 }) && !(bool)fill.Invoke(page, new object[] { 1, 1 }),
            "A missing neighbour must be disabled on the first and last row.");
        week[1] = new[] { new ServicePeriod(360, 380, 10), new ServicePeriod(380, 390, 0), new ServicePeriod(390, 410, 5) };
        pages = (Array)typeof(BusTimetableWindow).GetMethod("CreatePages", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { week, null });
        page = pages.GetValue(0, 0);
        selected.SetValue(page, 2);
        type.GetMethod("Remove", Hidden).Invoke(page, new object[] { 1 });
        day = (DaySchedule)read.Invoke(page, new object[] { Direction.Down, 1 });
        Check(day.Periods[1].IntervalMinutes == 0 && day.Periods[2].IntervalMinutes == 10 && day.Periods[2].StartMinute == 390,
            "Filling from the previous operating row must preserve a closure in between.");

        week[1] = new[] { new ServicePeriod(990, 1100, 11), new ServicePeriod(1110, 1200, 10) };
        pages = (Array)typeof(BusTimetableWindow).GetMethod("CreatePages", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { week, null });
        page = pages.GetValue(0, 0);
        rows = (Array)type.GetField("Rows", Hidden).GetValue(page);
        first = rows.GetValue(0);
        first.GetType().GetField("End", Hidden).SetValue(first, "18:15");
        Check((int)type.GetMethod("ConnectBoundary", Hidden).Invoke(page,
            new object[] { 0, TimetableValue.End, "18:20" }) == -1,
            "The successor must not move when the preceding end was trimmed.");
        day = (DaySchedule)read.Invoke(page, new object[] { Direction.Down, 1 });
        Check(day.Periods[0].EndMinute == 1095 && day.Periods[1].StartMinute == 1110,
            "Editing a detached end must preserve the gap.");
        object second = rows.GetValue(1);
        second.GetType().GetField("Start", Hidden).SetValue(second, "18:35");
        Check((int)type.GetMethod("ConnectBoundary", Hidden).Invoke(page,
            new object[] { 1, TimetableValue.Start, "18:30" }) == -1,
            "The predecessor must not move when editing a detached start.");

        Check(TimetableValue.StepInterval(1, -1, 60) == ServicePeriod.FirstOnly &&
              TimetableValue.StepInterval(59, 1, 60) == ServicePeriod.FirstAndLast &&
              TimetableValue.StepInterval(ServicePeriod.FirstAndLast, 1, 60) == ServicePeriod.FirstOnly &&
              TimetableValue.StepInterval(ServicePeriod.FirstOnly, 1, 60) == 1,
              "The interval arrows did not wrap through first-and-last and single departure.");
        var edge = new ServicePeriod(360, 420, ServicePeriod.FirstAndLast);
        var stop = new ServicePeriod(420, 450, 0);
        var next = new ServicePeriod(420, 450, 20);
        var single = new ServicePeriod(360, 420, ServicePeriod.FirstOnly);
        Check(Calendar.ExpandDay(new DaySchedule(Direction.Down, 1, new[] { edge, stop })).Length == 2 &&
              Calendar.ExpandDay(new DaySchedule(Direction.Down, 1, new[] { edge, next })).Length == 3 &&
              Calendar.ExpandDay(new DaySchedule(Direction.Down, 1, new[] { single })).Length == 1,
              "A stopped period lost the edge departure, or an operating period duplicated it.");
        var midnight = new DaySchedule(Direction.Down, 1, new[] { new ServicePeriod(1380, 1440, ServicePeriod.FirstAndLast) });
        var morning = new DaySchedule(Direction.Down, 2, new[] { new ServicePeriod(0, 60, 20) });
        Calendar.ValidateServiceDayChange(midnight, morning);
        Check(Calendar.ExpandDay(midnight).Length == 2 && Calendar.ExpandDay(midnight, morning).Length == 1,
            "A shared midnight edge was dispatched twice or an isolated midnight edge was lost.");
    }

    private static void CheckDefaultTemplateSelection()
    {
        MethodInfo resolve = typeof(BusTimetableWindow).GetMethod("ResolveDefaultTemplate",
            BindingFlags.NonPublic | BindingFlags.Static);
        Check(resolve != null, "Default template resolver is missing.");
        var preset = (BusTimetableCopySource)resolve.Invoke(null, new object[] { "大客流", null, false });
        Check(preset.Down[1][1].IntervalMinutes == 10 && preset.Down[6][1].IntervalMinutes == 20,
            "Builtin weekday and weekend defaults were confused.");
        var overrideSource = new BusTimetableCopySource { Down = preset.Down };
        Type readerType = typeof(BusTimetableBinding).GetField("ReadTemplate").FieldType;
        Delegate reader = Delegate.CreateDelegate(readerType, typeof(BusTimetableNativeUiHarness).GetMethod(
            "ReadOverride", BindingFlags.Static | BindingFlags.NonPublic));
        var overridden = (BusTimetableCopySource)resolve.Invoke(null, new object[] { "均衡", reader, true });
        Check(overridden.Down[1][0].IntervalMinutes == 7 && Object.ReferenceEquals(overridden.Down, overridden.Up),
            "A named builtin override or single-to-dual template pairing was lost.");
        try
        {
            resolve.Invoke(null, new object[] { "不存在", null, false });
            throw new InvalidOperationException("A missing named template was accepted.");
        }
        catch (TargetInvocationException error)
        {
            Check(error.InnerException is ArgumentException, "Missing templates need an actionable input error.");
        }
    }

    private static void CheckSingleTemplateDraftHasNoHiddenUp()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var week = new ServicePeriod[7][];
        for (int day = 0; day < 7; day++) week[day] = new[] { new ServicePeriod(360, 420, 10) };
        var editor = FormatterServices.GetUninitializedObject(typeof(BusTimetableWindow));
        typeof(BusTimetableWindow).GetField("binding", flags).SetValue(editor, new BusTimetableBinding {
            EditingTemplate = true, Down = week, Up = null, DualDispatch = false
        });
        object pages = typeof(BusTimetableWindow).GetMethod("CreatePages", BindingFlags.NonPublic | BindingFlags.Static)
            .Invoke(null, new object[] { week, null });
        var draft = (BusTimetableDraft)typeof(BusTimetableWindow).GetMethod("MakeDraft", flags)
            .Invoke(editor, new object[] { pages, false });
        for (int day = 0; day < 7; day++)
            Check(draft.GetDay(Direction.Up, day).Periods.Length == 0,
                "A single-direction template must not serialize a hidden stopped upper week and fail dual validation.");
    }

    private static void CheckDefaultMenuIdentity()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        MethodInfo selection = typeof(BusTimetableWindow).GetMethod("DefaultSelectionIndex", flags);
        Check(selection != null, "Default selection must survive sorting by template name.");
        MethodInfo menu = typeof(BusTimetableWindow).GetMethod("DefaultMenuOptions", flags);
        Check(menu != null, "The default dropdown must own the creation entry.");
        string[] options = (string[])menu.Invoke(null, new object[] { new[] { "示例" } });
        Check(options.Length == 4 && options[0] == "均衡" && options[1] == "大客流" && options[2] == "示例" && options[3] == "+ 创建时刻表",
            "Default options must list plans first and creation last.");
        Check((int)selection.Invoke(null, new object[] { new[] { "均衡", "大客流", "先添加", "原选择" }, "原选择" }) == 3,
            "Adding an earlier-sorted template silently selected another template.");
        MethodInfo paired = typeof(BusTimetableWindow).GetMethod("TemplateHasUp", flags);
        Check(paired != null, "Template editing must preserve its own directions.");
        var source = new BusTimetableCopySource { Down = new ServicePeriod[7][], Up = new ServicePeriod[7][] };
        Check(!(bool)paired.Invoke(null, new object[] { source }), "An empty upper week must not turn a loop template into a dual template.");
        source.Up[2] = new[] { new ServicePeriod(360, 420, 10) };
        Check((bool)paired.Invoke(null, new object[] { source }), "A dual template must retain its editable upper direction even from a loop line.");
    }

    private static BusTimetableCopySource ReadOverride(string name)
    {
        Check(name == "均衡", "The template reader received an option index instead of its stable name.");
        var week = new ServicePeriod[7][];
        for (int day = 0; day < 7; day++) week[day] = new[] { new ServicePeriod(360, 420, 7) };
        return new BusTimetableCopySource { Down = week };
    }

    private static void CheckDraft(BusTimetableBinding input)
    {
        const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;
        const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        Type window = typeof(BusTimetableWindow);
        object editor = FormatterServices.GetUninitializedObject(window);
        window.GetField("binding", PrivateInstance).SetValue(editor, input);
        MethodInfo createPages = window.GetMethod("CreatePages", PrivateStatic);
        MethodInfo makeDraft = window.GetMethod("MakeDraft", PrivateInstance);

        input.DualDispatch = true;
        input.Down = new ServicePeriod[7][];
        input.Up = new ServicePeriod[7][];
        long start = 374 * Calendar.TicksPerMinute;
        long later = 409 * Calendar.TicksPerMinute;
        var down = ServicePeriod.Single(start);
        var up = ServicePeriod.Single(later);
        input.Down[1] = new[] { down };
        input.Up[1] = new[] { up };
        input.Down[5] = new[] { ServicePeriod.Single(start + Calendar.TicksPerMinute) };
        input.Up[5] = new[] { ServicePeriod.Single(later + Calendar.TicksPerMinute) };
        object pages = createPages.Invoke(null, new object[] { input.Down, input.Up });
        var draft = (BusTimetableDraft)makeDraft.Invoke(editor, new[] { pages, (object)false });
        for (int weekday = 1; weekday <= 4; weekday++)
        {
            Check(Calendar.ExpandDay(draft.GetDay(Direction.Down, weekday))[0].Ticks == start,
                "Monday through Thursday did not use the same downbound draft.");
            Check(Calendar.ExpandDay(draft.GetDay(Direction.Up, weekday))[0].Ticks == later,
                "Upbound departure was replaced by the downbound time.");
        }
        Check(Calendar.ExpandDay(draft.GetDay(Direction.Down, 5))[0].Ticks == start + Calendar.TicksPerMinute,
            "Friday was merged into the Monday–Thursday group.");
        MethodInfo copy = window.GetMethod("CopyOwnGroup", PrivateStatic);
        var copiedPages = copy.Invoke(null, new[] { pages, (object)1, (object)0 });
        var copiedDraft = (BusTimetableDraft)makeDraft.Invoke(editor, new[] { copiedPages, (object)false });
        for (int weekday = 1; weekday <= 4; weekday++)
        {
            Check(Calendar.ExpandDay(copiedDraft.GetDay(Direction.Down, weekday))[0].Ticks == start + Calendar.TicksPerMinute,
                "Copy Friday to Monday through Thursday must target the selected group.");
            Check(Calendar.ExpandDay(copiedDraft.GetDay(Direction.Up, weekday))[0].Ticks == later + Calendar.TicksPerMinute,
                "Copying within a line must preserve separate directional timetables.");
        }
        foreach (int untouched in new[] { 0, 5, 6 })
            for (int direction = 0; direction < 2; direction++)
            {
                ServicePeriod[] before = draft.GetDay((Direction)direction, untouched).Periods;
                ServicePeriod[] after = copiedDraft.GetDay((Direction)direction, untouched).Periods;
                Check(before.Length == after.Length, "Copying changed the number of periods on an unselected day.");
                for (int row = 0; row < before.Length; row++)
                    Check(before[row].StartTicks == after[row].StartTicks && before[row].EndTicks == after[row].EndTicks
                        && before[row].IntervalMinutes == after[row].IntervalMinutes
                        && before[row].PreferSize == after[row].PreferSize,
                        "Copying a day group changed a row on an unselected day.");
            }

        input.Up[1] = new ServicePeriod[0];
        pages = createPages.Invoke(null, new object[] { input.Down, input.Up });
        try
        {
            makeDraft.Invoke(editor, new[] { pages, (object)false });
            throw new InvalidOperationException("An unbalanced edit became an applicable draft.");
        }
        catch (TargetInvocationException error)
        {
            Check(error.InnerException is ArgumentException && error.InnerException.Message.Contains("相差 1 班"),
                "An unbalanced draft did not report the service count difference.");
        }
        Check(Object.ReferenceEquals(input.Down[1][0], down), "An invalid draft changed the input timetable.");
    }
}
