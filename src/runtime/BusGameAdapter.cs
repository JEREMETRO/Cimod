using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace CIM2.Bus
{
    public static partial class BusGameAdapter
    {
        private static readonly object CacheLock = new object();
        private static readonly Dictionary<LineData, NativeState> NativeStates = new Dictionary<LineData, NativeState>();
        [ThreadStatic] private static bool openingLegacy;

        private static string TemplateDirectory { get { return Path.Combine(Application.persistentDataPath, "Schedule"); } }

        public static void InitializeTemplates()
        {
            try { Directory.CreateDirectory(TemplateDirectory); }
            catch (IOException error) { Debug.LogWarning("无法创建默认时刻表目录：" + error.Message); }
            catch (UnauthorizedAccessException error) { Debug.LogWarning("无法创建默认时刻表目录：" + error.Message); }
            catch (System.Security.SecurityException error) { Debug.LogWarning("无法创建默认时刻表目录：" + error.Message); }
        }

        private sealed class NativeState
        {
            internal GameState City;
            internal LineData.Stop[] Stops;
            internal DepotData Depot;
            internal LineData.TimeTable[] Tables;
            internal LineData.TimeTable[] LegacyTables;
            internal bool LegacyMode;
            // Confirmed plans on a real, unfinished line. These are never
            // published to the routing or vehicle-dispatch registry.
            internal DaySchedule[] UnfinishedDown, UnfinishedUp;
        }

        internal static bool IsEligibleLine(LineData line)
        {
            return line != null && DepotTransfer.IsSupportedType(line.m_type);
        }

        private static bool SameTransportType(LineData first, LineData second)
        {
            return IsEligibleLine(first) && IsEligibleLine(second) &&
                String.Equals(first.m_type.m_id, second.m_type.m_id, StringComparison.Ordinal);
        }

        // Copying times does not move vehicles or share a depot. Only the
        // source has to be complete. The target may still have no stops.
        private static bool CanCopySchedule(LineData target, LineData source)
        {
            return CanEditLine(target) && CanEditLine(source) && source.m_complete &&
                source.m_objectID != target.m_objectID && target.m_owner != null &&
                source.m_owner == target.m_owner && Object.ReferenceEquals(source.m_gameState, target.m_gameState);
        }

        // Bound to SessionData's original flag in the patched game assembly.
        public static bool IsMultiplayer() { return false; }

        // Bound to the same ownership check used by the original timetable editor.
        public static bool HasCustomMetro() { return false; }

        public static void NormalizeBusMain(LineData line)
        {
            if (IsEligibleLine(line) && BusTimetableSync.Available(line.m_gameState)) BusDualDispatch.CanonicalizeMain(line);
        }

        // SelectionPanel.Refresh and LinePanel.Refresh copy the stops and the main
        // depot into a transient line, but do not copy its company. InsertStop
        // overwrites m_depot even for a preview. Removing a nonzero stop does
        // not restore it, and the next hover checks it before doing any edits.
        public static void RestorePreviewMain(LineData preview, LineData current)
        {
            if (preview == null || preview == current || preview.m_objectID != 0 ||
                !SameTransportType(preview, current) || current.m_objectID == 0 ||
                Object.ReferenceEquals(current.m_gameState, null) ||
                !Object.ReferenceEquals(preview.m_gameState, current.m_gameState) ||
                !(current.m_owner is CompanyData) ||
                (preview.m_owner != null && preview.m_owner != current.m_owner) ||
                !BusTimetableSync.Available(current.m_gameState)) return;

            DepotData main = current.m_depot;
            if (main == null || main == preview.m_depot || main.m_owner != current.m_owner ||
                !Object.ReferenceEquals(main.m_gameState, current.m_gameState) ||
                !DepotTransfer.MatchesType(main, current.m_type) ||
                current.m_stops == null || current.m_stops.Length == 0 || current.m_stops[0] == null ||
                current.m_stops[0].m_stop != main || preview.m_stops == null ||
                preview.m_stops.Length == 0 || preview.m_stops[0] == null ||
                preview.m_stops[0].m_stop != main) return;

            // Restore only the preview pointer. The real insertion, ownership
            // checks, stop counters and close-loop rules remain native.
            preview.m_depot = main;
        }

        internal static bool CanEditLine(LineData line)
        {
            // SelectionPanel allows editing immediately after AddObjectAction
            // assigns an id, even before the first depot has been inserted.
            return IsEligibleLine(line) && line.m_objectID != 0 && !Object.ReferenceEquals(line.m_gameState, null);
        }

        public static TimetableDialog TryOpen(TimetableDialog prefab, SelectionPanel panel, LineData line)
        {
            if (openingLegacy || prefab == null || panel == null) return null;
            LineData actual = panel.m_object as LineData;
            if (actual == null && line != null && line.m_objectID != 0) actual = line;
            if (!CanEditLine(actual)) return null;
            if (!BusTimetableSync.Available(actual.m_gameState)) return null;

            var session = new EditorSession(prefab, panel, actual);
            try
            {
                session.Open();
                return session.VisibleWindow;
            }
            catch (Exception error)
            {
                session.AbortOpen();
                Debug.LogWarning("线路排班窗口无法打开：" + error);
                // Never silently hand an eligible line to the six-page editor.
                return BusTimetableWindow.OpenFailure(prefab);
            }
        }

        public static void EnsureRegistered(LineData line)
        {
            if (!IsEligibleLine(line) || !line.m_complete || line.m_objectID == 0 || Object.ReferenceEquals(line.m_gameState, null) ||
                !BusTimetableSync.Available(line.m_gameState)) return;
            if (BusDualDispatch.CanonicalizeMain(line)) line.StopsUpdated();
            NativeState snapshot = GetNativeState(line);
            if (snapshot != null && snapshot.UnfinishedDown == null &&
                snapshot.Stops == line.m_stops && snapshot.Depot == line.m_depot
                && snapshot.Tables == line.m_timeTables) return;

            try
            {
                DaySchedule[] oldDown = EditableWeek(line, Direction.Down, snapshot);
                int split = BusDualDispatch.SecondaryIndex(line);
                LineData.TimeTable[] native = line.m_timeTables;
                DaySchedule[] down;
                DaySchedule[] up;
                bool legacyMode = snapshot != null ? snapshot.LegacyMode : IsCityLegacyMode(line.m_gameState);
                bool legacyEdited = snapshot != null && snapshot.Tables != native;
                if (oldDown == null)
                    ImportWeeks(ToLegacyTables(native), split >= 0, legacyMode, out down, out up);
                else
                {
                    down = oldDown;
                    up = split < 0 ? null : EditableWeek(line, Direction.Up, snapshot) ?? CopyUpwardWeek(oldDown);
                    if (legacyEdited)
                        MergeLegacyChanges(down, up, ToLegacyTables(snapshot.Tables), ToLegacyTables(native),
                            legacyMode, out down, out up);
                }

                string error;
                if (!BusDualDispatch.TryRegister(line, down, up, out error))
                {
                    Debug.LogWarning("线路排班未启用：" + error);
                    Remember(line, false, native);
                    return;
                }
                if (oldDown == null && split >= 0 && line.m_lastDeparture > 0)
                    BusDualDispatch.RestoreCursor(line, Direction.Down, line.m_lastDeparture, -1);
                if (legacyMode) line.SetTimeTables(native);
                Remember(line, legacyMode, legacyEdited || snapshot == null ? native : snapshot.LegacyTables);
            }
            catch (ArgumentException error)
            {
                Debug.LogWarning("线路班表无法导入：" + error.Message);
                Remember(line, false, line.m_timeTables);
            }
        }

        public static void EnsureWorldRegistered(GameState state)
        {
            if (Object.ReferenceEquals(state, null) || Object.ReferenceEquals(state.m_transportManager, null)) return;
            for (LineData line = state.m_transportManager.m_firstLine; line != null; line = line.m_nextLine)
                EnsureRegistered(line);
        }

        private static NativeState GetNativeState(LineData line)
        {
            NativeState state;
            lock (CacheLock) return NativeStates.TryGetValue(line, out state) ? state : null;
        }

        private static void Remember(LineData line, bool legacyMode, LineData.TimeTable[] legacyTables)
        {
            BusDualDispatch.UseNativeTimetable(line, legacyMode);
            var state = new NativeState();
            state.City = line.m_gameState;
            state.Stops = line.m_stops;
            state.Depot = line.m_depot;
            state.Tables = line.m_timeTables;
            state.LegacyTables = legacyTables;
            state.LegacyMode = legacyMode;
            lock (CacheLock) NativeStates[line] = state;
        }

        private static DaySchedule[] EditableWeek(LineData line, Direction direction, NativeState snapshot)
        {
            if (snapshot != null && snapshot.UnfinishedDown != null)
                return direction == Direction.Down ? snapshot.UnfinishedDown : snapshot.UnfinishedUp;
            return ReadRegisteredWeek(line, direction);
        }

        private static void StoreUnfinished(LineData line, DaySchedule[] down, DaySchedule[] up,
            bool legacy, LineData.TimeTable[] archive, LineData.TimeTable[] visible)
        {
            if (!CanEditLine(line) || line.m_complete) throw new ArgumentException("线路状态已改变，请重新打开时刻表。");
            // Store the native projection only for compatibility. It is lossy,
            // so retain both precise weeks until the completed route can bind.
            var metadata = new NativeState();
            metadata.City = line.m_gameState;
            metadata.Stops = line.m_stops;
            metadata.Depot = line.m_depot;
            metadata.Tables = visible ?? (legacy ? archive : ToNativeTables(TimetableConversion.ProjectLegacy(down).Tables));
            metadata.LegacyTables = archive;
            metadata.LegacyMode = legacy;
            metadata.UnfinishedDown = (DaySchedule[])down.Clone();
            if (BusDualDispatch.SecondaryIndex(line) >= 0)
            {
                metadata.UnfinishedUp = up == null || up.Length == 0 ? CopyUpwardWeek(down) : (DaySchedule[])up.Clone();
                for (int day = 0; day < Calendar.DaysPerWeek; day++)
                {
                    int next = Calendar.NextDay(day);
                    if (!Calendar.ValidateOperatingDay(down[day], metadata.UnfinishedUp[day],
                        down[next], metadata.UnfinishedUp[next]).IsBalanced)
                        throw new ArgumentException(TimetableText.Local("上下行班次不平衡。", "Departure counts differ."));
                }
            }
            BusDualDispatch.Unregister(line);
            if (line.m_timeTables != metadata.Tables) line.SetTimeTables(metadata.Tables);
            lock (CacheLock) NativeStates[line] = metadata;
        }

        private static bool IsCityLegacyMode(GameState city)
        {
            lock (CacheLock)
            {
                bool mode;
                if (CityModes.TryGetValue(city, out mode)) return mode;
                foreach (NativeState state in NativeStates.Values)
                    if (Object.ReferenceEquals(state.City, city) && state.LegacyMode) return true;
            }
            return false;
        }

        private sealed class CityIdentity : IEqualityComparer<GameState>
        {
            public bool Equals(GameState first, GameState second) { return Object.ReferenceEquals(first, second); }
            public int GetHashCode(GameState city) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(city); }
        }
        private static readonly Dictionary<GameState, bool> CityModes = new Dictionary<GameState, bool>(new CityIdentity());

        private sealed class ModeChange
        {
            internal LineData Line;
            internal DaySchedule[] Down, Up, BeforeDown, BeforeUp;
            internal LineData.TimeTable[] Native, BeforeNative;
            internal NativeState Before;
            internal string ImportError;
        }

        private static void SwitchCityMode(GameState city, bool legacy, LineData editedLine,
            DaySchedule[] editedDown, LineData.TimeTable[] editedLegacy)
        {
            var changes = new List<ModeChange>();
            EnsureWorldRegistered(city);
            for (LineData line = city.m_transportManager.m_firstLine; line != null; line = line.m_nextLine)
            {
                if (!CanEditLine(line)) continue;
                NativeState before = GetNativeState(line);
                if (!line.m_complete && line != editedLine && before == null) continue;
                var change = new ModeChange();
                change.Line = line;
                change.Before = before;
                change.BeforeNative = line.m_timeTables;
                change.BeforeDown = EditableWeek(line, Direction.Down, before);
                change.BeforeUp = EditableWeek(line, Direction.Up, before);
                DaySchedule[] down = line == editedLine && editedDown != null ? editedDown : change.BeforeDown;
                change.Native = legacy && down != null ? ToNativeTables(TimetableConversion.ProjectLegacy(down).Tables)
                    : line == editedLine && editedLegacy != null ? editedLegacy : line.m_timeTables;
                try
                {
                    ImportWeeks(ToLegacyTables(change.Native), BusDualDispatch.SecondaryIndex(line) >= 0,
                        legacy, out change.Down, out change.Up);
                }
                catch (ArgumentException error) { change.ImportError = error.Message; }
                changes.Add(change);
            }
            int applied = 0;
            try
            {
                foreach (ModeChange change in changes)
                {
                    applied++;
                    string error = change.ImportError;
                    if (!change.Line.m_complete)
                    {
                        if (error != null) throw new ArgumentException(error);
                        StoreUnfinished(change.Line, change.Down, change.Up, legacy, change.Native, change.Native);
                        continue;
                    }
                    if (error != null || !BusDualDispatch.TryRegister(change.Line, change.Down, change.Up, out error))
                    {
                        if (change.Line == editedLine && !legacy && change.ImportError != null)
                            throw new ArgumentException("无法转换当前线路的时刻表：" + error);
                        BusDualDispatch.Unregister(change.Line);
                        Debug.LogWarning(change.Line.GetName() + " 暂用兼容时刻表：" + error);
                    }
                    if (legacy) change.Line.SetTimeTables(change.Native);
                    Remember(change.Line, legacy, change.Native);
                }
                lock (CacheLock) CityModes[city] = legacy;
            }
            catch
            {
                for (int i = applied - 1; i >= 0; i--)
                {
                    ModeChange change = changes[i];
                    string ignored;
                    if (!change.Line.m_complete)
                    {
                        change.Line.SetTimeTables(change.BeforeNative);
                        if (change.Before == null) ForgetLine(change.Line);
                        else
                        {
                            if (change.Before.UnfinishedDown == null && change.BeforeDown != null)
                            {
                                BusDualDispatch.TryRegister(change.Line, change.BeforeDown, change.BeforeUp, out ignored);
                                BusDualDispatch.UseNativeTimetable(change.Line, change.Before.LegacyMode);
                                change.Line.SetTimeTables(change.BeforeNative);
                            }
                            lock (CacheLock) NativeStates[change.Line] = change.Before;
                        }
                        continue;
                    }
                    if (change.BeforeDown == null) BusDualDispatch.Unregister(change.Line);
                    else BusDualDispatch.TryRegister(change.Line, change.BeforeDown, change.BeforeUp, out ignored);
                    change.Line.SetTimeTables(change.BeforeNative);
                    Remember(change.Line, change.Before != null && change.Before.LegacyMode,
                        change.Before == null ? change.BeforeNative : change.Before.LegacyTables);
                }
                throw;
            }
        }

        public static void ForgetLine(LineData line)
        {
            if (line == null) return;
            lock (CacheLock) NativeStates.Remove(line);
        }

        private static void ClearNativeStates(GameState state)
        {
            lock (CacheLock)
            {
                CityModes.Remove(state);
                var old = new List<LineData>();
                foreach (KeyValuePair<LineData, NativeState> entry in NativeStates)
                    if (Object.ReferenceEquals(entry.Value.City, state)) old.Add(entry.Key);
                foreach (LineData line in old) NativeStates.Remove(line);
            }
        }

        internal static LegacyTimetable[] ToLegacyTables(LineData.TimeTable[] native)
        {
            if (native == null || native.Length == 0) return new LegacyTimetable[0];
            var converted = new LegacyTimetable[native.Length];
            for (int tableIndex = 0; tableIndex < native.Length; tableIndex++)
            {
                LineData.TimeTable table = native[tableIndex];
                if (table == null)
                {
                    converted[tableIndex] = new LegacyTimetable(0, 0, 0, 0, 0, 0, new long[0]);
                    continue;
                }
                int count = table.m_rows == null ? 0 : table.m_rows.Length;
                var rows = new long[count];
                for (int i = 0; i < count; i++) rows[i] = table.m_rows[i].m_departure;
                converted[tableIndex] = new LegacyTimetable(table.m_activeDays, table.m_startTime, table.m_endTime,
                    table.m_interval, table.m_preferSize, table.m_trainConfiguration, rows);
            }
            return converted;
        }

        internal static LineData.TimeTable[] ToNativeTables(LegacyTimetable[] legacy)
        {
            var native = new LineData.TimeTable[legacy.Length];
            for (int i = 0; i < native.Length; i++)
            {
                LegacyTimetable source = legacy[i];
                long[] legacyRows = source.Rows;
                var table = new LineData.TimeTable();
                table.m_activeDays = source.ActiveDays;
                table.m_startTime = source.StartTicks;
                table.m_endTime = source.EndTicks;
                table.m_interval = source.IntervalTicks;
                table.m_preferSize = source.PreferSize;
                table.m_trainConfiguration = source.TrainConfiguration;
                table.m_rows = new LineData.TimeTableRow[legacyRows.Length];
                for (int row = 0; row < legacyRows.Length; row++) table.m_rows[row].m_departure = legacyRows[row];
                native[i] = table;
            }
            return native;
        }

        private static LineData.TimeTable[] CopyNativeTables(LineData.TimeTable[] original, bool fillEditorSlots)
        {
            LineData.TimeTable[] copy = ToNativeTables(ToLegacyTables(original));
            if (!fillEditorSlots || copy.Length >= 6) return copy;
            int originals = copy.Length;
            Array.Resize(ref copy, 6);
            for (int index = originals; index < copy.Length; index++)
                copy[index] = TimetableDialog.GenerateDefaultTimetable(-1);
            return copy;
        }

        internal static DaySchedule[] ReadRegisteredWeek(LineData line, Direction direction)
        {
            DaySchedule initial = BusDualDispatch.GetSchedule(line, direction, 0);
            if (initial == null) return null;
            var week = new DaySchedule[Calendar.DaysPerWeek];
            week[0] = initial;
            for (int day = 1; day < week.Length; day++)
            {
                week[day] = BusDualDispatch.GetSchedule(line, direction, day);
                if (week[day] == null) return null;
            }
            return week;
        }

        private static DaySchedule ImportDay(int day, Direction direction, LegacyTimetable[] native, bool preserveExact)
        {
            if (!preserveExact)
            {
                DaySchedule fit = TimetableConversion.ImportFittedDay(day, direction, native);
                if (fit != null) return fit;
            }
            DaySchedule nominal = TimetableConversion.ImportLegacy(day, direction, native).Schedule;
            if (!preserveExact)
                return TimetableConversion.UseEditablePeriods(nominal);

            ServicePeriod[] periods = nominal.Periods;
            var departures = new List<LegacyDeparture>[periods.Length];
            for (int period = 0; period < periods.Length; period++) departures[period] = new List<LegacyDeparture>();
            for (int index = 0; index < native.Length; index++)
            {
                LegacyTimetable table = native[index];
                if ((table.ActiveDays & (1 << day)) == 0) continue;
                foreach (long ticks in table.EffectiveRows)
                {
                    long minuteOfDay = (ticks % Calendar.TicksPerDay) / Calendar.TicksPerMinute;
                    for (int period = 0; period < periods.Length; period++)
                    {
                        if (minuteOfDay >= periods[period].EndMinute) continue;
                        departures[period].Add(new LegacyDeparture(ticks, table.PreferSize, table.TrainConfiguration, index));
                        break;
                    }
                }
            }
            for (int period = 0; period < periods.Length; period++)
            {
                if (departures[period].Count == 0) continue;
                ServicePeriod range = periods[period];
                periods[period] = ServicePeriod.Imported(range.StartMinute, range.EndMinute, Math.Max(1, range.IntervalMinutes), departures[period]);
            }
            return new DaySchedule(direction, day, periods);
        }

        internal static void ImportWeeks(LegacyTimetable[] native, bool dual, bool preserveExact, out DaySchedule[] down, out DaySchedule[] up)
        {
            down = new DaySchedule[Calendar.DaysPerWeek];
            for (int day = 0; day < down.Length; day++)
                down[day] = ImportDay(day, Direction.Down, native, preserveExact);
            if (!preserveExact) TimetableConversion.LinkFittedOperatingDays(down);
            up = dual ? CopyUpwardWeek(down) : null;
        }

        private static DaySchedule[] CopyUpwardWeek(DaySchedule[] down)
        {
            var up = new DaySchedule[Calendar.DaysPerWeek];
            for (int day = 0; day < up.Length; day++) up[day] = new DaySchedule(Direction.Up, day, down[day].Periods);
            return up;
        }

        internal static bool MergeLegacyChanges(DaySchedule[] savedDown, DaySchedule[] savedUp,
            LegacyTimetable[] baseline, LegacyTimetable[] actual, bool preserveExact, out DaySchedule[] down, out DaySchedule[] up)
        {
            down = (DaySchedule[])savedDown.Clone();
            bool dual = savedUp != null && savedUp.Length == Calendar.DaysPerWeek;
            up = dual ? (DaySchedule[])savedUp.Clone() : null;
            bool changed = false;
            for (int day = 0; day < down.Length; day++)
            {
                if (TimetableConversion.LegacyDayMatches(day, baseline, actual))
                {
                    if (preserveExact) continue;
                    down[day] = TimetableConversion.FitPreservedLegacyDay(down[day]);
                    if (dual) up[day] = TimetableConversion.FitPreservedLegacyDay(up[day]);
                    changed |= !Object.ReferenceEquals(savedDown[day], down[day]) || dual && !Object.ReferenceEquals(savedUp[day], up[day]);
                    continue;
                }
                down[day] = ImportDay(day, Direction.Down, actual, preserveExact);
                if (dual) up[day] = new DaySchedule(Direction.Up, day, down[day].Periods);
                changed = true;
            }
            return changed;
        }

        private static BusTimetableCopySource CopySource(LineData line, bool dual)
        {
            NativeState snapshot = GetNativeState(line);
            DaySchedule[] down = EditableWeek(line, Direction.Down, snapshot);
            bool sourceDual = BusDualDispatch.SecondaryIndex(line) >= 0;
            DaySchedule[] up = dual && sourceDual ? EditableWeek(line, Direction.Up, snapshot) : null;
            if (snapshot != null && snapshot.UnfinishedDown != null && snapshot.Tables != line.m_timeTables)
                MergeLegacyChanges(down, up, ToLegacyTables(snapshot.Tables), ToLegacyTables(line.m_timeTables),
                    snapshot.LegacyMode, out down, out up);
            if (down == null) ImportWeeks(ToLegacyTables(line.m_timeTables), dual, false, out down, out up);
            else if (dual && up == null) up = CopyUpwardWeek(down);
            return FromWeeks(down, up);
        }

        private static BusTimetableCopySource CopySchedule(LineData target, LineData source, bool dual)
        {
            if (!CanCopySchedule(target, source)) return null;
            // A dual preset can be opened even from a single-depot line.
            var draft = CopySource(source, dual || BusDualDispatch.SecondaryIndex(source) >= 0);
            if (!SameTransportType(target, source))
            {
                ClearTrainConfigurations(draft.Down);
                ClearTrainConfigurations(draft.Up);
            }
            return draft;
        }

        private static void ClearTrainConfigurations(ServicePeriod[][] week)
        {
            // DaySchedule.Periods returns a new array. Replace immutable
            // periods only in that detached copy, never in the live schedule.
            if (week == null) return;
            foreach (ServicePeriod[] day in week)
                for (int i = 0; i < day.Length; i++)
                    day[i] = day[i].WithoutTrainConfiguration();
        }

        private static BusTimetableCopySource FromWeeks(DaySchedule[] down, DaySchedule[] up)
        {
            var source = new BusTimetableCopySource();
            source.Down = WeekPeriods(down);
            source.Up = WeekPeriods(up);
            return source;
        }

        private static ServicePeriod[][] WeekPeriods(DaySchedule[] week)
        {
            if (week == null) return null;
            var periods = new ServicePeriod[week.Length][];
            for (int day = 0; day < week.Length; day++) periods[day] = week[day].Periods;
            return periods;
        }

        private sealed class EditorSession
        {
            private readonly TimetableDialog prefab;
            private readonly SelectionPanel panel;
            private readonly LineData line;
            private readonly GameState state;
            private LineData[] copyLines;
            private TimetableDialog legacyWindow;
            private BusTimetableWindow editor;
            private LineData.Stop[] stops;
            private DepotData depot;
            private LineData.TimeTable[] nativeAtOpen;
            private DaySchedule registeredAtOpen;
            private int split;
            private int networkRevision;
            private bool completeAtOpen;
            private uint idAtOpen;
            private OwnerBase ownerAtOpen;
            private uint[] stopIdsAtOpen;
            internal TimetableDialog VisibleWindow
            {
                get { return legacyWindow != null ? legacyWindow : (TimetableDialog)editor.NativeWindow; }
            }

            internal EditorSession(TimetableDialog prefab, SelectionPanel panel, LineData line)
            {
                this.prefab = prefab;
                this.panel = panel;
                this.line = line;
                state = line.m_gameState;
            }

            internal void AbortOpen()
            {
                if (legacyWindow != null)
                {
                    legacyWindow.gameObject.SetActive(false);
                    Object.Destroy(legacyWindow.gameObject);
                }
                if (editor != null) editor.Close();
            }

            internal BusTimetableWindow Open()
            {
                var binding = new BusTimetableBinding();
                state.EnterSimulationData();
                try
                {
                    EnsureRegistered(line);
                    networkRevision = BusTimetableSync.Revision(state,line.m_objectID);
                    stops = line.m_stops;
                    stopIdsAtOpen = GetStopIds(line);
                    completeAtOpen = line.m_complete;
                    idAtOpen = line.m_objectID;
                    ownerAtOpen = line.m_owner;
                    depot = line.m_depot;
                    split = BusDualDispatch.SecondaryIndex(line);
                    nativeAtOpen = line.m_timeTables;
                    registeredAtOpen = BusDualDispatch.GetSchedule(line, Direction.Down, 0);
                    BusTimetableCopySource source = CopySource(line, split >= 0);
                    binding.Down = source.Down;
                    binding.Up = source.Up;
                    NativeState native = GetNativeState(line);
                    binding.LegacyMode = native == null ? IsCityLegacyMode(state) : native.LegacyMode;
                    var candidates = new List<LineData>();
                    for (LineData item = state.m_transportManager.m_firstLine; item != null; item = item.m_nextLine)
                        if (CanCopySchedule(line, item))
                            candidates.Add(item);
                    copyLines = candidates.ToArray();
                    binding.CopySourceNames = new string[copyLines.Length];
                    binding.CopySourceNumbers = new string[copyLines.Length];
                    for (int index = 0; index < copyLines.Length; index++)
                    {
                        binding.CopySourceNames[index] = copyLines[index].GetName();
                        binding.CopySourceNumbers[index] = CopyLineNumbers(copyLines[index]);
                    }
                    binding.LineNumber = CopyLineNumbers(line);
                }
                finally { state.ExitSimulationData(); }

                binding.LineName = line.GetName();
                binding.AllowCustomTrain = line.m_type.m_id == "metro" && HasCustomMetro();
                binding.DualDispatch = split >= 0;
                binding.SecondaryDepotIndex = split;
                binding.Apply = Apply;
                binding.IsCurrent = IsCurrent;
                binding.OpenLegacy = OpenLegacy;
                binding.ReadCopySource = ReadCopySource;
                binding.ReadDefaults = ReadDefaults;
                binding.ReadTemplateNames = ReadTemplateNames;
                binding.ReadTemplate = ReadTemplate;
                binding.SaveTemplate = SaveTemplate;
                binding.ConfirmPrefab = panel.m_confirmDialogPrefab;
                binding.NameDialogPrefab = ReadNameDialog(panel);
                binding.PeriodIcons = ReadPeriodIcons(panel, prefab);
                editor = BusTimetableWindow.Open(prefab, binding);
                if (binding.LegacyMode) OpenLegacy();
                return editor;
            }

            private static string CopyLineNumbers(LineData source)
            {
                string id = source.m_type.m_id;
                string number = Convert.ToString(source.m_number, System.Globalization.CultureInfo.InvariantCulture);
                string mode = id == "bus" ? "公交" : (id == "trolley" || id == "trolleybus") ? "无轨" :
                    id == "tram" ? "有轨" : id == "metro" ? "地铁" : id == "monorail" ? "单轨" :
                    id == "waterbus" ? "水上巴士" : String.Empty;
                return number + " " + mode + number + " " + id + number + " " + source.m_name + " " +
                    Convert.ToString(source.m_objectID, System.Globalization.CultureInfo.InvariantCulture);
            }

            private static InputDialog ReadNameDialog(SelectionPanel panel)
            {
                InputDialog candidate=panel.m_infoTool == null ? null : panel.m_infoTool.m_inputDialog;
                if(candidate!=null && candidate.m_numberInput==null && candidate.m_textInput!=null)
                    return candidate;
                foreach(InputDialog dialog in Resources.FindObjectsOfTypeAll(typeof(InputDialog)))
                    if(dialog.m_numberInput==null && dialog.m_textInput!=null && dialog.m_titleLabel!=null)
                        return dialog;
                return null;
            }

            private static UISprite[] ReadPeriodIcons(SelectionPanel panel, TimetableDialog prefab)
            {
                string[] names = { null, "delete", "numberedit-up", "numberedit-down" };
                var icons = new[] {
                    (UISprite)null,
                    NativeTimetableControls.FindIcon(panel.m_itemGrid == null ? null : panel.m_itemGrid.m_prefab, names[1]),
                    NativeTimetableControls.FindIcon(prefab.m_startEdit.gameObject, names[2]),
                    NativeTimetableControls.FindIcon(prefab.m_startEdit.gameObject, names[3])
                };
                // Some native selection-panel variants do not instantiate their
                // item grid until its tab is opened. Reuse the already loaded
                // native image in that case, without depending on child names.
                if (icons[1] == null || icons[2] == null || icons[3] == null)
                    foreach (UISprite sprite in Resources.FindObjectsOfTypeAll(typeof(UISprite)))
                        for (int i = 1; i < icons.Length; i++)
                            if (icons[i] == null && sprite.spriteName == names[i]) icons[i] = sprite;
                for (int i = 1; i < icons.Length; i++)
                    if (icons[i] == null) throw new ArgumentException("无法读取原生时段图标：" + names[i]);
                return icons;
            }

            private bool IsCurrent()
            {
                return panel != null && Object.ReferenceEquals(panel.m_object, line)
                    && line.m_objectID == idAtOpen && idAtOpen != 0 && line.m_complete == completeAtOpen
                    && Object.ReferenceEquals(line.m_gameState, state) && line.m_owner == ownerAtOpen
                    && line.m_stops == stops && line.m_depot == depot;
            }

            private BusTimetableCopySource ReadCopySource(int index)
            {
                if (!IsCurrent() || index < 0 || index >= copyLines.Length) return null;
                LineData source = copyLines[index];
                state.EnterSimulationData();
                try
                {
                    return CopySchedule(line, source, split >= 0);
                }
                finally { state.ExitSimulationData(); }
            }

            private string[] ReadTemplateNames()
            {
                var names = new List<string>();
                try
                {
                    foreach (string name in BusTimetableTemplates.Names(TemplateDirectory))
                        if (name != "均衡" && name != "大客流") names.Add(name);
                }
                catch (ArgumentException error) { Debug.LogWarning(error.Message); }
                return names.ToArray();
            }

            private BusTimetableCopySource ReadTemplate(string name)
            {
                string[] names = BusTimetableTemplates.Names(TemplateDirectory);
                return Array.IndexOf(names, name) < 0 ? null : BusTimetableTemplates.Read(TemplateDirectory, name);
            }

            private string SaveTemplate(string name, BusTimetableDraft draft)
            {
                return BusTimetableTemplates.Save(TemplateDirectory, name, draft);
            }

            private BusTimetableCopySource ReadDefaults()
            {
                var down = new DaySchedule[Calendar.DaysPerWeek];
                var up = split >= 0 ? new DaySchedule[Calendar.DaysPerWeek] : null;
                for (int day = 0; day < down.Length; day++)
                {
                    down[day] = new DaySchedule(Direction.Down, day, Calendar.CreateOperatingDefaults(day));
                    if (up != null) up[day] = new DaySchedule(Direction.Up, day, down[day].Periods);
                }
                return FromWeeks(down, up);
            }

            private string Apply(BusTimetableDraft draft)
            {
                if (draft.LegacyMode) return CommitLegacy(null);
                var down = new DaySchedule[Calendar.DaysPerWeek];
                var up = split >= 0 ? new DaySchedule[Calendar.DaysPerWeek] : null;
                for (int day = 0; day < down.Length; day++)
                {
                    down[day] = draft.GetDay(Direction.Down, day);
                    if (up != null) up[day] = draft.GetDay(Direction.Up, day);
                }
                return Commit(down, up, false, null);
            }

            private void OpenLegacy()
            {
                if (!IsCurrent()) return;
                if (legacyWindow != null)
                {
                    legacyWindow.BringToFront(false);
                    return;
                }

                if (!IsCityLegacyMode(state))
                {
                    DaySchedule[] down = editor.ReadDownwardDraft();
                    state.EnterSimulationData();
                    try
                    {
                        SwitchCityMode(state, true, line, down, null);
                        RefreshOpeningState();
                    }
                    finally { state.ExitSimulationData(); }
                }

                var draft = new LineData();
                draft.m_type = line.m_type;
                draft.m_number = line.m_number;
                draft.m_name = line.m_name;
                draft.m_owner = line.m_owner;
                draft.m_depot = line.m_depot;
                draft.m_gameState = state;
                draft.m_timeTables = CopyNativeTables(LegacyEditTables(), true);
                bool previous = openingLegacy;
                openingLegacy = true;
                try { legacyWindow = prefab.CreateInstance(panel, draft); }
                finally { openingLegacy = previous; }

                var handler = (BusLegacyTimetableSession)legacyWindow.gameObject.AddComponent(typeof(BusLegacyTimetableSession));
                handler.IsCurrent = IsLegacyCurrent;
                handler.Line = line;
                handler.Apply = CommitLegacy;
                handler.Applied = CloseEditor;
                handler.OpenNew = OpenNew;
                handler.Closed = CloseEditor;
                handler.ConfirmPrefab = panel.m_confirmDialogPrefab;
                handler.Build(prefab, legacyWindow);
                editor.gameObject.SetActive(false);
            }

            private void OpenNew(LineData.TimeTable[] tables)
            {
                state.EnterSimulationData();
                BusTimetableCopySource source;
                try
                {
                    SwitchCityMode(state, false, line, null, tables);
                    RefreshOpeningState();
                    source = CopySource(line, split >= 0);
                }
                finally { state.ExitSimulationData(); }
                legacyWindow = null;
                editor.ShowNew(source);
            }

            private void RefreshOpeningState()
            {
                nativeAtOpen = line.m_timeTables;
                registeredAtOpen = BusDualDispatch.GetSchedule(line, Direction.Down, 0);
                networkRevision = BusTimetableSync.Revision(state, line.m_objectID);
            }

            private void CloseEditor()
            {
                if (editor != null) editor.Close();
            }

            private bool IsLegacyCurrent() { return editor != null && IsCurrent(); }

            private LineData.TimeTable[] LegacyEditTables()
            {
                NativeState native = GetNativeState(line);
                if (native != null && native.LegacyTables != null) return native.LegacyTables;
                DaySchedule[] down = ReadRegisteredWeek(line, Direction.Down);
                return down == null ? line.m_timeTables : ToNativeTables(TimetableConversion.ProjectLegacy(down).Tables);
            }

            private string CommitLegacy(LineData.TimeTable[] tables)
            {
                try
                {
                    if (tables == null) tables = LegacyEditTables();
                    DaySchedule[] down;
                    DaySchedule[] up;
                    ImportWeeks(ToLegacyTables(tables), split >= 0, true, out down, out up);
                    return Commit(down, up, true, CopyNativeTables(tables, false));
                }
                catch (ArgumentException error) { return error.Message; }
            }

            private string Commit(DaySchedule[] down, DaySchedule[] up, bool oldMode, LineData.TimeTable[] legacyTables)
            {
                state.EnterSimulationData();
                try
                {
                    if (!IsCurrent() || split != BusDualDispatch.SecondaryIndex(line)
                        || !SameStops(stopIdsAtOpen, GetStopIds(line))) return TimetableText.Local("线路站序已改变，请重新打开排班窗口。", "Stops changed. Reopen the timetable.");
                    if (nativeAtOpen != line.m_timeTables || registeredAtOpen != BusDualDispatch.GetSchedule(line, Direction.Down, 0))
                        return TimetableText.Local("线路班表在编辑期间已更新，请重新打开排班窗口。", "Timetable updated elsewhere. Reopen it.");
                    if(IsMultiplayer())
                    {
                        var draft=new SavedLineSchedule(line.m_objectID,DepotId(depot),SecondaryId(line,split),split,
                            GetStopIds(line),oldMode,down,up,oldMode ? ToLegacyTables(legacyTables) : null,
                            -1,-1,-1,-1,-1,-1,-1,-1,new int[0],new long[0],line.m_type.m_id);
                        return BusTimetableSync.Queue(line,draft,networkRevision);
                    }
                    NativeState previous = GetNativeState(line);
                    LineData.TimeTable[] original = previous != null && previous.LegacyTables != null
                        ? previous.LegacyTables : line.m_timeTables;
                    if (!line.m_complete)
                    {
                        StoreUnfinished(line, down, up, oldMode, oldMode ? legacyTables : original, null);
                        return null;
                    }
                    string error;
                    if (!BusDualDispatch.TryRegister(line, down, up, out error)) return error;
                    if (oldMode) line.SetTimeTables(legacyTables);
                    Remember(line, oldMode, oldMode ? legacyTables : original);
                    return null;
                }
                catch(ArgumentException ex) { return ex.Message; }
                finally { state.ExitSimulationData(); }
            }
        }

        internal static bool MatchesNetworkDraft(LineData line,SavedLineSchedule record)
        {
            if (!CanEditLine(line) || line.m_objectID != record.LineId ||
                !String.Equals(line.m_type.m_id, record.VehicleTypeId, StringComparison.Ordinal)) return false;
            if (!line.m_complete && (record.LegacyTripCount != 0 || record.DownLastDeparture != -1 ||
                record.UpLastDeparture != -1 || record.DownPendingDeparture != -1 || record.UpPendingDeparture != -1))
                return false;
            int split=BusDualDispatch.SecondaryIndex(line);
            return split==record.SplitStopIndex && DepotId(line.m_depot)==record.MainDepotId &&
                SecondaryId(line,split)==record.SecondaryDepotId && SameStops(record.StopIds,GetStopIds(line));
        }

        internal static bool ApplyNetworkDraft(LineData line,SavedLineSchedule record)
        {
            NativeState previous=GetNativeState(line);
            LineData.TimeTable[] archive=record.LegacyMode ? ToNativeTables(record.LegacyBaseline) :
                (previous!=null && previous.LegacyTables!=null ? previous.LegacyTables : line.m_timeTables);
            if (!line.m_complete)
            {
                StoreUnfinished(line, record.Down, record.Up, record.LegacyMode, archive, null);
                return true;
            }
            string error;
            if(!BusDualDispatch.TryRegister(line,record.Down,record.Up,out error)) return false;
            if(record.LegacyMode) line.SetTimeTables(archive);
            Remember(line,record.LegacyMode,archive);
            return true;
        }

        public static bool TryApplyLegacy(TimetableDialog window)
        {
            if (window == null) return false;
            var handler = (BusLegacyTimetableSession)window.GetComponent(typeof(BusLegacyTimetableSession));
            if (handler == null) return false;
            handler.Commit(window);
            return true;
        }

        // Bound to TimetableDialog's native source array by the game patcher.
        public static LineData[] LegacyCopySources(TimetableDialog window) { return null; }

        public static bool CanCopyLegacyTable(TimetableDialog window)
        {
            var handler = (BusLegacyTimetableSession)window.GetComponent(typeof(BusLegacyTimetableSession));
            if (handler == null) return true;
            LineData[] sources = LegacyCopySources(window);
            int sourceIndex = window.m_copyDropdown.m_selected;
            if (sources == null || sourceIndex < 0 || sourceIndex >= sources.Length) return true;
            LineData source = sources[sourceIndex];
            if (!SameTransportType(source, handler.Line))
            {
                handler.ShowStatus(window, TimetableText.Local("请选择同一交通方式的来源线路。", "Select a route of the same mode."));
                return false;
            }
            LineData.TimeTable[] tables = source == null ? null : source.m_timeTables;
            int index = window.m_timetableIndex;
            if (tables != null && index >= 0 && index < tables.Length && tables[index] != null) return true;
            handler.ShowStatus(window, TimetableText.Local("来源线路没有这一张原班表。", "The source route has no matching timetable."));
            return false;
        }
    }

    public delegate string ApplyLegacyBusTimetable(LineData.TimeTable[] tables);
    public delegate void LegacyBusTimetableApplied();
    public delegate void OpenNewBusTimetable(LineData.TimeTable[] tables);

    public sealed class BusLegacyTimetableSession : MonoBehaviour
    {
        internal LineData Line;
        internal IsBusTimetableCurrent IsCurrent;
        internal ApplyLegacyBusTimetable Apply;
        internal LegacyBusTimetableApplied Applied;
        internal LegacyBusTimetableApplied Closed;
        internal OpenNewBusTimetable OpenNew;
        private TimetableDialog window;
        private UILabel status;
        private bool closing;
        internal ConfirmDialog ConfirmPrefab;
        private ConfirmDialog confirmation;

        internal void Build(TimetableDialog prefab, TimetableDialog nativeWindow)
        {
            window = nativeWindow;
            // Retain the original editor and its bindings; only compact the
            // first control row enough to add the return button on the right.
            NativeTimetableControls.CompactLegacyHeader(window);
            NativeTimetableControls.Push(prefab, transform, 312, 201, 130,
                TimetableText.Local("使用新时刻表", "New Timetable"), gameObject, "OnBusNew", null);
        }

        private void OnBusNew()
        {
            if (closing || confirmation != null || ConfirmPrefab == null) return;
            confirmation = (ConfirmDialog)ConfirmPrefab.CreateInstance(gameObject, "ok=OnBusConfirmNew");
            var caption = (BusTimetableConfirmation)confirmation.gameObject.AddComponent(typeof(BusTimetableConfirmation));
            caption.Dialog = confirmation;
            caption.ToNew = true;
        }

        private void OnBusConfirmNew()
        {
            if (closing || OpenNew == null || (IsCurrent != null && !IsCurrent())) return;
            window.SendMessage("TimetableChanged", SendMessageOptions.DontRequireReceiver);
            OpenNew(window.m_line.m_timeTables);
            Close();
        }

        private void OnDestroy()
        {
            if (confirmation != null) Object.Destroy(confirmation.gameObject);
            if (!closing && Closed != null) Closed();
        }

        internal void Commit(TimetableDialog window)
        {
            if (closing) return;
            window.SendMessage("TimetableChanged", SendMessageOptions.DontRequireReceiver);
            string error = Apply(window.m_line.m_timeTables);
            if (String.IsNullOrEmpty(error))
            {
                Applied();
                Close();
                return;
            }
            ShowStatus(window, error);
        }

        internal void ShowStatus(TimetableDialog window, string message)
        {
            if (status == null)
            {
                status = NativeTimetableControls.Label(window.m_titleLabel, transform, -375, -192, String.Empty);
                status.color = new Color(1f, 0.7f, 0.52f, 1f);
            }
            status.text = message;
        }

        private void Update()
        {
            if (!closing && IsCurrent != null && !IsCurrent()) Close();
        }

        private void Close()
        {
            closing = true;
            gameObject.SetActive(false);
            Object.Destroy(gameObject);
        }
    }
}
