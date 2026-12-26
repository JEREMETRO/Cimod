using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CIM2.Bus
{
    public static partial class BusGameAdapter
    {
        private const uint EnvelopeMagic = 0x31534247;
        private const uint SuspendedMagic = 0x32534247;
        private const uint CityModeMagic = 0x314d5342;
        private const int MaximumArchivedTables = 8192;
        private const int MaximumArchivedRows = 2000000;
        [ThreadStatic] private static SaveContext saveContext;

        private sealed class SaveContext
        {
            internal bool LegacyMode;
            internal GameState State;
            internal string Map;
            internal long Time;
            internal SaveContext Previous;
            internal byte[] InactiveArchive;
            internal Dictionary<uint,Dictionary<int,long>> SuspendedFleet;
            internal readonly Dictionary<LineData, LineData.TimeTable[]> Native = new Dictionary<LineData, LineData.TimeTable[]>();
            internal readonly Dictionary<LineData, long> Last = new Dictionary<LineData, long>();
            internal readonly Dictionary<LineData, long> Next = new Dictionary<LineData, long>();
            internal readonly List<SavedLineSchedule> Schedules = new List<SavedLineSchedule>();
            internal readonly Dictionary<uint, LineData.TimeTable[]> Legacy = new Dictionary<uint, LineData.TimeTable[]>();
        }

        private sealed class LoadedContext
        {
            internal bool HasCityMode, LegacyMode;
            internal long Time;
            internal SavedLineSchedule[] Schedules;
            internal Dictionary<uint,Dictionary<int,long>> SuspendedFleet;
            internal readonly Dictionary<uint, LineData.TimeTable[]> Legacy = new Dictionary<uint, LineData.TimeTable[]>();
        }

        // Bound to the two private fields by the game patcher after original-reference compilation.
        public static Stream BaseStream(CloudStream stream) { throw new NotSupportedException(); }
        public static string OriginalMapName(GameState state) { return state.m_lastMapName; }

        public static void BeginSave(GameState state)
        {
            var context = new SaveContext();
            context.State = state;
            context.Map = OriginalMapName(state) ?? String.Empty;
            context.Time = state.m_simulationTime.Ticks;
            context.Previous = saveContext;
            saveContext = context;
            if (!BusTimetableSync.Available(state))
            {
                context.InactiveArchive=BusTimetableSync.SavedWhileInactive(state);
                return;
            }
            EnsureWorldRegistered(state);
            context.LegacyMode = IsCityLegacyMode(state);
            if (!UnityEngine.Object.ReferenceEquals(state.m_transportManager, null))
                for (LineData line = state.m_transportManager.m_firstLine; line != null; line = line.m_nextLine)
                    if (!line.m_complete && CanEditLine(line) && UnityEngine.Object.ReferenceEquals(line.m_gameState, state))
                        SaveUnfinished(context, line);

            foreach (LineData line in BusDualDispatch.GetRegisteredLines(state))
            {
                if (!IsEligibleLine(line) || !line.m_complete || line.m_objectID == 0 || !UnityEngine.Object.ReferenceEquals(line.m_gameState, state)) continue;
                DaySchedule[] down = ReadRegisteredWeek(line, Direction.Down);
                if (down == null) continue;
                int split = BusDualDispatch.SecondaryIndex(line);
                DaySchedule[] up = split < 0 ? null : ReadRegisteredWeek(line, Direction.Up);
                if (split >= 0 && up == null) continue;
                uint[] stops = GetStopIds(line);
                if (stops == null) continue;

                NativeState metadata = GetNativeState(line);
                bool legacyMode = metadata != null && metadata.LegacyMode;
                LineData.TimeTable[] original = metadata == null ? null : metadata.LegacyTables;
                LineData.TimeTable[] compatibility = legacyMode && original != null
                    ? CopyNativeTables(original, false) : ToNativeTables(TimetableConversion.ProjectLegacy(down).Tables);
                long downCursor = BusDualDispatch.GetLastDeparture(line, Direction.Down);
                context.Native.Add(line, compatibility);
                context.Last.Add(line, Math.Max(line.m_lastDeparture, downCursor));
                context.Next.Add(line, legacyMode ? line.m_nextDeparture : -1);
                int[] legacyIds; long[] legacyDepartures;
                BusDualDispatch.GetLegacyTrips(line,out legacyIds,out legacyDepartures);
                context.Schedules.Add(new SavedLineSchedule(line.m_objectID, DepotId(line.m_depot), SecondaryId(line, split),
                    split, stops, legacyMode, down, up, ToLegacyTables(compatibility),
                    downCursor, BusDualDispatch.GetLastDeparture(line, Direction.Up),
                    BusDualDispatch.GetLastOrdinal(line, Direction.Down), BusDualDispatch.GetLastOrdinal(line, Direction.Up),
                    BusDualDispatch.GetPendingDeparture(line, Direction.Down), BusDualDispatch.GetPendingDeparture(line, Direction.Up),
                    BusDualDispatch.GetPendingOrdinal(line, Direction.Down), BusDualDispatch.GetPendingOrdinal(line, Direction.Up),
                    legacyIds,legacyDepartures,line.m_type.m_id));
                if (!legacyMode && original != null) context.Legacy.Add(line.m_objectID, original);
            }
        }

        private static void SaveUnfinished(SaveContext context, LineData line)
        {
            NativeState metadata = GetNativeState(line);
            if (metadata == null || metadata.UnfinishedDown == null) return;
            uint[] stops = GetStopIds(line);
            if (stops == null) return;
            int split = BusDualDispatch.SecondaryIndex(line);
            DaySchedule[] down = metadata.UnfinishedDown;
            DaySchedule[] up = split < 0 ? null : metadata.UnfinishedUp ?? CopyUpwardWeek(down);
            if (metadata.Tables != line.m_timeTables)
                MergeLegacyChanges(down, up, ToLegacyTables(metadata.Tables), ToLegacyTables(line.m_timeTables),
                    metadata.LegacyMode, out down, out up);
            // Use the same extension as complete lines, but never create a
            // departure cursor, vehicle or routing plan while editing stops.
            context.Schedules.Add(new SavedLineSchedule(line.m_objectID, DepotId(line.m_depot), SecondaryId(line, split),
                split, stops, metadata.LegacyMode, down, up, ToLegacyTables(line.m_timeTables),
                -1, -1, -1, -1, -1, -1, -1, -1, new int[0], new long[0], line.m_type.m_id));
            if (!metadata.LegacyMode && metadata.LegacyTables != null)
                context.Legacy.Add(line.m_objectID, metadata.LegacyTables);
        }

        public static void EndSave()
        {
            if (saveContext != null) saveContext = saveContext.Previous;
        }

        public static LineData.TimeTable[] TablesForSerialization(LineData line)
        {
            if (saveContext == null || !UnityEngine.Object.ReferenceEquals(line.m_gameState, saveContext.State)) return line.m_timeTables;
            LineData.TimeTable[] tables;
            return saveContext.Native.TryGetValue(line, out tables) ? tables : line.m_timeTables;
        }

        public static long LastDepartureForSerialization(LineData line)
        {
            long planned;
            return saveContext != null && saveContext.Last.TryGetValue(line, out planned) ? planned : line.m_lastDeparture;
        }

        public static long NextDepartureForSerialization(LineData line)
        {
            long planned;
            return saveContext != null && saveContext.Next.TryGetValue(line, out planned) ? planned : line.m_nextDeparture;
        }

        public static void WriteExtension(GameState state, CloudStream stream)
        {
            SaveContext context = saveContext;
            if (context == null || !UnityEngine.Object.ReferenceEquals(context.State, state)) return;
            byte[] payload=PayloadForSave(context);
            if(payload!=null) SaveCarrier.Write(BaseStream(stream),payload);
        }

        private static byte[] PayloadForSave(SaveContext context)
        {
            if(context.InactiveArchive!=null) return context.InactiveArchive;
            return context.Schedules.Count==0 && !context.LegacyMode ? null : EncodeEnvelope(context);
        }

        internal static byte[] SuspendNetwork(GameState state)
        {
            BeginSave(state);
            try
            {
                SaveContext snapshot=saveContext;
                snapshot.SuspendedFleet=CaptureLoadedFleet(state);
                byte[] bytes=PayloadForSave(snapshot);
                foreach(KeyValuePair<LineData,LineData.TimeTable[]> entry in snapshot.Native)
                {
                    entry.Key.SetTimeTables(entry.Value);
                    entry.Key.m_lastDeparture=snapshot.Last[entry.Key];
                    entry.Key.m_nextDeparture=snapshot.Next[entry.Key];
                }
                BusDualDispatch.Reset(state);
                ClearNativeStates(state);
                return bytes;
            }
            finally { EndSave(); }
        }

        internal static bool IsSuspended(byte[] bytes)
        {
            return bytes!=null && bytes.Length>=4 && bytes[0]==0x47 && bytes[1]==0x42 && bytes[2]==0x53 && bytes[3]==0x32;
        }

        private static byte[] EncodeEnvelope(SaveContext context)
        {
            byte[] saved = TimetableSnapshot.Encode(context.Schedules);
            using (var envelope = new MemoryStream())
            using (var writer = new BinaryWriter(envelope))
            {
                writer.Write(context.SuspendedFleet==null ? EnvelopeMagic : SuspendedMagic);
                writer.Write(context.Map);
                writer.Write(context.Time);
                writer.Write(saved.Length);
                writer.Write(saved);
                writer.Write(context.Legacy.Count);
                int totalRows = 0;
                var archiveIds=new List<uint>(context.Legacy.Keys);
                archiveIds.Sort();
                foreach (uint id in archiveIds)
                {
                    writer.Write(id);
                    WriteArchivedTables(writer, context.Legacy[id], ref totalRows);
                }
                if(context.SuspendedFleet!=null) WriteSuspendedFleet(writer,context.SuspendedFleet);
                writer.Write(CityModeMagic);
                writer.Write(context.LegacyMode);
                if (envelope.Length > SaveCarrier.MaximumPayloadBytes)
                    throw new IOException("线路班表扩展超出容量。");
                return envelope.ToArray();
            }
        }

        // Route-only replay. The caller owns a fully hydrated, quiescent graph,
        // before worker queries. No Unity callbacks or vehicle dispatch are run.
        public static int RestoreOfflineTimetables(GameState state,Stream save,string mapName,long loadTicks,
            out uint[] registeredLineIds,out string error)
        {
            registeredLineIds=new uint[0];
            error=null;
            try
            {
                if (System.Object.ReferenceEquals(state,null) || mapName==null ||
                    loadTicks!=state.m_simulationTime.Ticks)
                    throw new ArgumentException("Offline graph, map name or simulation clock is invalid.");
                byte[] payload;
                if(!SaveCarrier.TryRead(save,out payload,out error))
                {
                    if(error!=null) return -1;
                    BusDualDispatch.PublishOffline(state,new List<BusDualDispatch.OfflineSchedule>());
                    return 0;
                }
                LoadedContext loaded=ReadEnvelope(payload,mapName);
                if(loaded.Time!=loadTicks) throw new InvalidDataException("Save and graph simulation times differ.");
                if(System.Object.ReferenceEquals(state.m_transportManager,null))
                    throw new ArgumentException("Offline transport manager is missing.");
                var lines=new Dictionary<uint,LineData>();
                var seen=new Dictionary<LineData,bool>();
                for(LineData line=state.m_transportManager.m_firstLine;line!=null;line=line.m_nextLine)
                {
                    if(seen.ContainsKey(line)) throw new InvalidDataException("Cyclic offline transport line list.");
                    seen.Add(line,true);
                    if(line.m_objectID==0) throw new InvalidDataException("Offline line has no persistent identity.");
                    lines.Add(line.m_objectID,line);
                }
                var schedules=new List<BusDualDispatch.OfflineSchedule>();
                var ids=new List<uint>();
                var unique=new Dictionary<uint,bool>();
                foreach(SavedLineSchedule record in loaded.Schedules)
                {
                    unique.Add(record.LineId,true);
                    LineData line;
                    if(!lines.TryGetValue(record.LineId,out line) ||
                        !System.Object.ReferenceEquals(line.m_gameState,state) || !MatchesNetworkDraft(line,record))
                        throw new InvalidDataException("Offline topology differs for line "+record.LineId);
                    if (!line.m_complete) continue;
                    if(line.m_stops.Length<2 || !System.Object.ReferenceEquals(line.m_stops[0].m_stop,line.m_depot) ||
                        !(line.m_owner is CompanyData))
                        throw new InvalidDataException("Offline primary depot or operator differs for line "+record.LineId);
                    bool depotTypeUnverified=false;
                    foreach(LineData.Stop slot in line.m_stops)
                    {
                        ObjectData stop=slot.m_stop as ObjectData;
                        if(stop==null || !System.Object.ReferenceEquals(stop.m_gameState,state))
                            throw new InvalidDataException("Offline stop belongs to a different city.");
                        DepotData depot=stop as DepotData;
                        if(depot!=null)
                        {
                            if(!System.Object.ReferenceEquals(depot.m_owner,line.m_owner))
                                throw new InvalidDataException("Offline depot owner differs for line "+record.LineId);
                            DepotObject prefab=depot.m_prefabObject as DepotObject;
                            if(System.Object.ReferenceEquals(prefab,null) || System.Object.ReferenceEquals(prefab.m_type,null))
                                depotTypeUnverified=true;
                            else if(!DepotTransfer.MatchesType(depot,line.m_type))
                                throw new InvalidDataException("Offline depot type differs for line "+record.LineId);
                        }
                    }
                    DaySchedule[] down,up;
                    MergeLegacyChanges(record.Down,record.Up,record.LegacyBaseline,
                        ToLegacyTables(BusDualDispatch.OfflineOriginalTables(line)),record.LegacyMode,out down,out up);
                    schedules.Add(new BusDualDispatch.OfflineSchedule {
                        Line=line,Down=down,Up=up,NativeOnly=record.LegacyMode,
                        DepotTypeUnverified=depotTypeUnverified });
                    ids.Add(record.LineId);
                }
                foreach(uint archived in loaded.Legacy.Keys)
                    if(!unique.ContainsKey(archived)) throw new InvalidDataException("Unknown archived timetable line.");
                ids.Sort();
                uint[] result=ids.ToArray();
                BusDualDispatch.PublishOffline(state,schedules);
                registeredLineIds=result;
                return 1;
            }
            catch(Exception failure)
            {
                if(failure is OutOfMemoryException || failure is StackOverflowException ||
                    failure is System.Threading.ThreadAbortException) throw;
                error=failure.Message;
                return -1;
            }
        }
        public static void ReadExtension(GameState state, CloudStream stream)
        {
            state.EnterSimulationData();
            try
            {
                BusDualDispatch.Reset(state);
                ClearNativeStates(state);
                byte[] payload;
                string error;
                bool found=SaveCarrier.TryRead(BaseStream(stream), out payload, out error);
                if (IsMultiplayer())
                {
                    BusTimetableSync.Load(state,found ? payload : null);
                    if (!String.IsNullOrEmpty(error)) Debug.LogWarning("线路班表扩展无法读取：" + error);
                    return;
                }
                if (found)
                {
                    try { Restore(state, ReadEnvelope(payload, OriginalMapName(state))); }
                    catch (IOException failure) { Debug.LogWarning("线路班表扩展无法读取：" + failure.Message); }
                    catch (InvalidDataException failure) { Debug.LogWarning("线路班表扩展无法读取：" + failure.Message); }
                    catch (FormatException failure) { Debug.LogWarning("线路班表扩展无法读取：" + failure.Message); }
                }
                else if (!String.IsNullOrEmpty(error)) Debug.LogWarning("线路班表扩展无法读取：" + error);
                EnsureWorldRegistered(state);
            }
            finally { state.ExitSimulationData(); }
        }

        private static LoadedContext ReadEnvelope(byte[] payload, string mapName)
        {
            var loaded = new LoadedContext();
            using (var stream = new MemoryStream(payload, false))
            using (var reader = new BinaryReader(stream))
            {
                uint magic=reader.ReadUInt32();
                if (magic!=EnvelopeMagic && magic!=SuspendedMagic) throw new InvalidDataException("无法识别线路班表扩展格式。");
                string savedMap = reader.ReadString();
                if (!String.Equals(savedMap, mapName ?? String.Empty, StringComparison.Ordinal))
                    throw new InvalidDataException("线路班表扩展与当前地图不一致。");
                loaded.Time = reader.ReadInt64();
                int bytes = ReadCount(reader, TimetableSnapshot.MaxPayloadBytes, 1);
                loaded.Schedules = TimetableSnapshot.Decode(reader.ReadBytes(bytes));
                int archiveCount = ReadCount(reader, loaded.Schedules.Length, sizeof(uint) + sizeof(int));
                int totalRows = 0;
                for (int i = 0; i < archiveCount; i++)
                {
                    uint id = reader.ReadUInt32();
                    if (loaded.Legacy.ContainsKey(id)) throw new InvalidDataException("线路旧班表重复。");
                    loaded.Legacy.Add(id, ReadArchivedTables(reader, ref totalRows));
                }
                if(magic==SuspendedMagic) loaded.SuspendedFleet=ReadSuspendedFleet(reader);
                if (stream.Position < stream.Length)
                {
                    if (reader.ReadUInt32() != CityModeMagic) throw new InvalidDataException("无法识别存档时刻表模式。");
                    loaded.LegacyMode = reader.ReadBoolean();
                    loaded.HasCityMode = true;
                }
                if (stream.Position != stream.Length) throw new InvalidDataException("线路班表扩展末尾有额外数据。");
            }
            return loaded;
        }

        internal static Dictionary<uint,Dictionary<int,long>> CaptureLoadedFleet(GameState state)
        {
            var fleet=new Dictionary<uint,Dictionary<int,long>>();
            if(!System.Object.ReferenceEquals(state.m_transportManager,null))
                for(LineData line=state.m_transportManager.m_firstLine;line!=null;line=line.m_nextLine)
                    if(IsEligibleLine(line) && BusDualDispatch.SecondaryIndex(line)>=0)
                        fleet[line.m_objectID]=BusDualDispatch.CaptureMainTrips(line);
            return fleet;
        }

        private static void WriteSuspendedFleet(BinaryWriter writer,Dictionary<uint,Dictionary<int,long>> fleet)
        {
            var lines=new List<uint>(fleet.Keys);
            lines.Sort(); writer.Write(lines.Count);
            foreach(uint id in lines)
            {
                var vehicles=new List<int>(fleet[id].Keys);
                vehicles.Sort(); writer.Write(id); writer.Write(vehicles.Count);
                foreach(int local in vehicles){writer.Write(local);writer.Write(fleet[id][local]);}
            }
        }

        private static Dictionary<uint,Dictionary<int,long>> ReadSuspendedFleet(BinaryReader reader)
        {
            var result=new Dictionary<uint,Dictionary<int,long>>();
            int n=ReadCount(reader,32768,8);
            for(int i=0;i<n;i++)
            {
                uint id=reader.ReadUInt32();
                if(result.ContainsKey(id)) throw new InvalidDataException("在途线路重复。");
                var fleet=new Dictionary<int,long>();
                int count=ReadCount(reader,65536,12);
                for(int j=0;j<count;j++)
                {
                    int local=reader.ReadInt32(); long ticks=reader.ReadInt64();
                    if(local<0 || ticks<0 || ticks>DateTime.MaxValue.Ticks || fleet.ContainsKey(local))
                        throw new InvalidDataException("在途车辆记录无效。");
                    fleet.Add(local,ticks);
                }
                result.Add(id,fleet);
            }
            return result;
        }

        internal static void ActivateNetwork(GameState state,byte[] sharedPayload,long loadedAt,Dictionary<uint,Dictionary<int,long>> loadedFleet)
        {
            if (sharedPayload!=null)
            {
                try { RestoreAt(state,ReadEnvelope(sharedPayload,OriginalMapName(state)),loadedAt,loadedFleet); }
                catch (IOException ex) { Debug.LogWarning("联机班表扩展无法读取：" + ex.Message); }
                catch (InvalidDataException ex) { Debug.LogWarning("联机班表扩展无法读取：" + ex.Message); }
                catch (FormatException ex) { Debug.LogWarning("联机班表扩展无法读取：" + ex.Message); }
            }
            EnsureWorldRegistered(state);
        }

        private static void Restore(GameState state, LoadedContext loaded)
        {
            RestoreAt(state,loaded,state.m_simulationTime.Ticks,null);
        }

        private static void RestoreAt(GameState state, LoadedContext loaded,long originalLoadTime,Dictionary<uint,Dictionary<int,long>> loadedFleet)
        {
            if (loaded.HasCityMode) lock (CacheLock) CityModes[state] = loaded.LegacyMode;
            if(loaded.SuspendedFleet!=null) {originalLoadTime=loaded.Time;loadedFleet=loaded.SuspendedFleet;}
            if (UnityEngine.Object.ReferenceEquals(state.m_transportManager, null)) return;
            var lines = new Dictionary<uint, LineData>();
            for (LineData line = state.m_transportManager.m_firstLine; line != null; line = line.m_nextLine)
                if (CanEditLine(line)) lines[line.m_objectID] = line;

            foreach (SavedLineSchedule record in loaded.Schedules)
            {
                LineData line;
                if (!lines.TryGetValue(record.LineId, out line)) continue;
                if (String.Equals(line.m_type.m_id, record.VehicleTypeId, StringComparison.Ordinal)
                    && BusDualDispatch.CanonicalizeMain(line)) line.StopsUpdated();
                if (!MatchesNetworkDraft(line, record))
                {
                    Debug.LogWarning("线路 " + record.LineId + " 的交通方式、车库或站序已改变，采用现存兼容班表。");
                    continue;
                }
                int split = record.SplitStopIndex;

                try
                {
                    LineData.TimeTable[] native = line.m_timeTables;
                    LegacyTimetable[] actual = ToLegacyTables(native);
                    DaySchedule[] down;
                    DaySchedule[] up;
                    bool changed = MergeLegacyChanges(record.Down, record.Up, record.LegacyBaseline, actual,
                        record.LegacyMode, out down, out up);
                    if (!line.m_complete)
                    {
                        LineData.TimeTable[] archive;
                        if (record.LegacyMode || changed || !loaded.Legacy.TryGetValue(record.LineId, out archive))
                            archive = native;
                        StoreUnfinished(line, down, up, record.LegacyMode, archive, native);
                        continue;
                    }
                    string error;
                    if (!BusDualDispatch.TryRegister(line, down, up, out error))
                    {
                        Debug.LogWarning("线路 " + record.LineId + " 的扩展班表未恢复：" + error);
                        continue;
                    }
                    if (record.LegacyMode) line.SetTimeTables(native);
                    LineData.TimeTable[] oldTables;
                    if (record.LegacyMode || changed || !loaded.Legacy.TryGetValue(record.LineId, out oldTables)) oldTables = native;
                    Remember(line, record.LegacyMode, oldTables);
                    if (split >= 0 && loaded.Time == originalLoadTime)
                    {
                        Dictionary<int,long> before=null;
                        if(loadedFleet!=null) loadedFleet.TryGetValue(line.m_objectID,out before);
                        BusDualDispatch.RestoreLoadedTrips(line,record.LegacyTripIds,record.LegacyTripDepartures,before);
                    }
                    if (!changed && loaded.Time == originalLoadTime)
                    {
                        // A native down service may leave during negotiation.
                        bool nativeAdvanced=originalLoadTime!=state.m_simulationTime.Ticks &&
                            line.m_lastDeparture>=originalLoadTime && line.m_lastDeparture>record.DownLastDeparture;
                        BusDualDispatch.RestoreCursor(line, Direction.Down, nativeAdvanced ? line.m_lastDeparture : record.DownLastDeparture,
                            nativeAdvanced ? -1 : record.DownLastOrdinal);
                        if (split >= 0)
                        {
                            BusDualDispatch.RestoreCursor(line, Direction.Up, record.UpLastDeparture, record.UpLastOrdinal);
                            if (!nativeAdvanced || record.DownPendingDeparture>line.m_lastDeparture)
                                BusDualDispatch.RestorePending(line, Direction.Down, record.DownPendingDeparture, record.DownPendingOrdinal);
                            BusDualDispatch.RestorePending(line, Direction.Up, record.UpPendingDeparture, record.UpPendingOrdinal);
                        }
                    }
                }
                catch (ArgumentException failure)
                {
                    Debug.LogWarning("线路 " + record.LineId + " 的扩展班表无法恢复：" + failure.Message);
                }
            }
        }

        private static uint DepotId(DepotData depot) { return depot == null ? 0 : depot.m_objectID; }

        private static uint SecondaryId(LineData line, int split)
        {
            return split < 0 ? 0 : DepotId(line.m_stops[split].m_stop as DepotData);
        }

        private static uint[] GetStopIds(LineData line)
        {
            var stops = line.m_stops;
            if (stops == null || stops.Length == 0) return line.m_complete ? null : new uint[0];
            var ids = new uint[stops.Length];
            for (int index = 0; index < stops.Length; index++)
            {
                ObjectData stop = stops[index] == null ? null : stops[index].m_stop as ObjectData;
                if (stop == null || stop.m_objectID == 0) return null;
                ids[index] = stop.m_objectID;
            }
            return ids;
        }

        private static bool SameStops(uint[] first, uint[] second)
        {
            if (first == null || second == null || first.Length != second.Length) return false;
            for (int index = 0; index < first.Length; index++) if (first[index] != second[index]) return false;
            return true;
        }

        private static void WriteArchivedTables(BinaryWriter writer, LineData.TimeTable[] tables, ref int totalRows)
        {
            LegacyTimetable[] archive = ToLegacyTables(tables);
            if (archive.Length > MaximumArchivedTables) throw new IOException("线路旧班表数量超出容量。");
            writer.Write(archive.Length);
            foreach (LegacyTimetable table in archive)
            {
                long[] rows = table.Rows;
                if (rows.Length > MaximumArchivedRows - totalRows
                    || writer.BaseStream.Length + 40 + (long)rows.Length * sizeof(long) > SaveCarrier.MaximumPayloadBytes)
                    throw new IOException("线路班表扩展超出容量。");
                totalRows += rows.Length;
                writer.Write(table.ActiveDays);
                writer.Write(table.StartTicks);
                writer.Write(table.EndTicks);
                writer.Write(table.IntervalTicks);
                writer.Write(table.PreferSize);
                writer.Write(table.TrainConfiguration);
                writer.Write(rows.Length);
                foreach (long departure in rows) writer.Write(departure);
            }
        }

        private static LineData.TimeTable[] ReadArchivedTables(BinaryReader reader, ref int totalRows)
        {
            int tables = ReadCount(reader, MaximumArchivedTables, 40);
            var archived = new LegacyTimetable[tables];
            for (int index = 0; index < tables; index++)
            {
                int days = reader.ReadInt32();
                long start = reader.ReadInt64();
                long end = reader.ReadInt64();
                long interval = reader.ReadInt64();
                int preference = reader.ReadInt32();
                uint configuration = reader.ReadUInt32();
                int count = ReadCount(reader, MaximumArchivedRows - totalRows, sizeof(long));
                totalRows += count;
                var rows = new long[count];
                for (int row = 0; row < rows.Length; row++) rows[row] = reader.ReadInt64();
                try { archived[index] = new LegacyTimetable(days, start, end, interval, preference, configuration, rows); }
                catch (ArgumentException error) { throw new InvalidDataException("线路旧班表档案含有无效时刻。", error); }
            }
            return ToNativeTables(archived);
        }

        private static int ReadCount(BinaryReader reader, int maximum, int recordSize)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > maximum || reader.BaseStream.Length - reader.BaseStream.Position < (long)count * recordSize)
                throw new InvalidDataException("线路班表扩展记录数量无效。");
            return count;
        }
    }
}
