using System;
using System.IO;
using System.Collections;
using System.Reflection;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

public static partial class CIM2MapRecoveryV1 {
    private static readonly Hashtable onlineMaps = new Hashtable();
    private static readonly Hashtable subscribedIds = new Hashtable();
    private static int enumerationTotal = -1, enumerationCount;
    private static string lastCacheProblem;
    private static readonly Hashtable cacheEvents = new Hashtable();
    private static readonly Hashtable downloadReopens = new Hashtable();
    private const int PreviewBytes = 512 * 1024, PreviewCapacity = 64;
    private static readonly Hashtable verifiedPreviews = new Hashtable();
    private static readonly Hashtable pendingPreviews = new Hashtable();
    private static readonly Queue previewEviction = new Queue();
    private static readonly Queue previewRequests = new Queue();
    private static bool previewWorkerRunning;

    private static void CacheTrace(string name, string phase, string id, long bytes, string errorType, bool warning) {
        try {
            string key = name + "\n" + phase + "\n" + id;
            lock (cacheEvents) {
                if (cacheEvents.Count >= 128 || cacheEvents.ContainsKey(key)) return;
                cacheEvents[key] = true;
            }
            string message = "CIM2_MAP_CACHE event=" + name + " phase=" + phase + " id=" + id +
                " bytes=" + bytes.ToString(CultureInfo.InvariantCulture) + " error_type=" + errorType;
            GameType("UnityEngine.Debug").GetMethod(warning ? "LogWarning" : "Log", Flags, null,
                new Type[] { typeof(object) }, null).Invoke(null, new object[] { message });
        } catch { /* Diagnostics must never affect native or cache processing. */ }
    }
    private static void CacheFailure(string phase, string id, long bytes, Exception error) {
        while (error.InnerException != null) error = error.InnerException;
        CacheTrace("cache_failure", phase, id, bytes, error.GetType().FullName, true);
    }
    private static void ReopenIncompleteDownload(object cloud, object handle, string id, long bytes) {
        try {
            string key = Number(handle).ToString(CultureInfo.InvariantCulture);
            lock (downloadReopens) {
                if (downloadReopens.Count >= 64 || downloadReopens.ContainsKey(key)) return;
                downloadReopens[key] = true;
            }
            // Legacy UGCRead closes the Steam handle at EOF. A native full
            // read may have consumed it before this asynchronous callback.
            // Wait for a new completion callback rather than reading eagerly.
            CloudMethod(cloud, "UGCDownload").Invoke(cloud, new object[] { handle, 0U });
            CacheTrace("cache_retry", "download.reopen", id, bytes, "none", false);
        } catch (Exception error) { CacheFailure("download.reopen", id, bytes, error); }
    }

    private static object Property(object value, string name) { return value.GetType().GetProperty(name, Flags).GetValue(value, null); }
    private static ulong Number(object value) {
        PropertyInfo p = value.GetType().GetProperty("AsUInt64", Flags);
        if (p == null) p = value.GetType().GetProperty("AsUInt32", Flags);
        return Convert.ToUInt64(p == null ? value : p.GetValue(value, null), CultureInfo.InvariantCulture);
    }
    private static string Enc(string text) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(text ?? "")); }
    private static string Dec(string text) { return Encoding.UTF8.GetString(Convert.FromBase64String(text)); }
    private static string Id(string reference) {
        if (String.IsNullOrEmpty(reference) || !reference.StartsWith(":")) return null;
        int end = reference.IndexOf(':', 1); ulong id;
        string number = end < 0 ? reference.Substring(1) : reference.Substring(1, end - 1);
        return UInt64.TryParse(number, out id) && id != 0 ? id.ToString(CultureInfo.InvariantCulture) : null;
    }
    private static void AtomicText(string path, string text) {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string staged = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.WriteAllText(staged, text, Encoding.UTF8);
            if (File.Exists(path)) File.Replace(staged, path, null);
            else File.Move(staged, path);
        } finally { if (File.Exists(staged)) File.Delete(staged); }
    }
    private static string[] Entry(string id) {
        try {
            string path = Path.Combine(Home(), id + ".entry");
            if (!File.Exists(path) || new FileInfo(path).Length > 65536) return null;
            string[] record = File.ReadAllLines(path, Encoding.UTF8); ulong number; long length; uint format;
            if (record.Length != 14 || record[0] != "CIM2WorkshopCacheV1" || record[1] != id ||
                !UInt64.TryParse(id, out number) || number == 0 || !UInt64.TryParse(record[2], out number) || number == 0 ||
                !UInt64.TryParse(record[3], out number) || number == 0 || !Int64.TryParse(record[9], out length) || length <= 0 || length > MaxMapBytes ||
                !Digest(record[10]) || !UInt32.TryParse(record[11], out format)) return null;
            for (int i = 4; i <= 7; i++) Dec(record[i]); Dec(record[12]);
            return record;
        } catch { return null; }
    }
    private static bool SameRevision(string[] a, string[] b) {
        return a != null && b != null && a[1] == b[1] && a[2] == b[2] && a[3] == b[3] && a[4] == b[4] && a[8] == b[8] && a[9] == b[9];
    }
    private static string Content(string[] record) {
        if (record == null) return null;
        string path = Path.Combine(Home(), record[10] + ".map");
        if (!File.Exists(path)) {
            lastCacheProblem = "缓存名单中有此地图，但地图文件缺失。";
            CacheTrace("cache_missing", "cache.validate", record[1], 0, "missing_file", true); return null;
        }
        if (new FileInfo(path).Length != Int64.Parse(record[9], CultureInfo.InvariantCulture) || Hash(path) != record[10]) {
            lastCacheProblem = "缓存名单中有此地图，但地图文件损坏。";
            CacheTrace("cache_corrupt", "cache.validate", record[1], 0, "content_mismatch", true); return null;
        }
        return path;
    }
    private static byte[] CachedPreview(string path, string digest, long length) {
        lock (previewRequests) {
            byte[] preview = (byte[])verifiedPreviews[digest];
            if (preview != null) return preview;
            if (pendingPreviews.Count >= PreviewCapacity || pendingPreviews.ContainsKey(digest)) return null;
            pendingPreviews[digest] = true;
            previewRequests.Enqueue(new object[] { path, digest, length });
            if (!previewWorkerRunning) {
                previewWorkerRunning = true;
                ThreadPool.QueueUserWorkItem(VerifyPreviews);
            }
            return null;
        }
    }
    private static void VerifyPreviews(object state) {
        for (;;) {
            object[] request;
            lock (previewRequests) {
                if (previewRequests.Count == 0) { previewWorkerRunning = false; return; }
                request = (object[])previewRequests.Dequeue();
            }
            string digest = (string)request[1];
            byte[] preview = null;
            try {
                // Cache writes may replace the file while a preview is being
                // prepared. Hash the same bytes copied into the prefix in one
                // pass, so no second read can observe different content.
                using (Stream file = new FileStream((string)request[0], FileMode.Open, FileAccess.Read,
                                                    FileShare.ReadWrite | FileShare.Delete))
                using (SHA256 hash = SHA256.Create()) {
                    long length = (long)request[2];
                    if (file.Length == length) {
                        byte[] prefix = new byte[(int)Math.Min(length, PreviewBytes)];
                        byte[] buffer = new byte[65536];
                        long offset = 0;
                        while (offset < length) {
                            int count = file.Read(buffer, 0, (int)Math.Min(buffer.Length, length - offset));
                            if (count == 0) break;
                            if (offset < prefix.Length)
                                Buffer.BlockCopy(buffer, 0, prefix, (int)offset, Math.Min(count, prefix.Length - (int)offset));
                            hash.TransformBlock(buffer, 0, count, buffer, 0);
                            offset += count;
                        }
                        hash.TransformFinalBlock(buffer, 0, 0);
                        if (offset == length && file.ReadByte() == -1 && Hex(hash.Hash) == digest) preview = prefix;
                    }
                }
            } catch (IOException) { } catch (UnauthorizedAccessException) { } catch (CryptographicException) { }
            lock (previewRequests) {
                pendingPreviews.Remove(digest);
                if (preview != null) {
                    if (verifiedPreviews.Count == PreviewCapacity) verifiedPreviews.Remove(previewEviction.Dequeue());
                    verifiedPreviews[digest] = preview;
                    previewEviction.Enqueue(digest);
                }
            }
        }
    }
    private static object OpenPreview(string path, byte[] preview, int maximum) {
        object result = OpenLocal(path);
        try {
            Stream file = (Stream)Field(result, "m_stream");
            // Only serve the in-memory bytes captured during the full digest
            // check. A later file change cannot
            // alter these bytes; full terrain loads still check the disk file.
            Set(result, "m_stream", new MemoryStream(preview, 0, Math.Min(preview.Length, maximum), false));
            file.Close();
            return result;
        } catch { try { Close(result); } catch { } throw; }
    }
    private static Hashtable ActiveIds() {
        string path = Path.Combine(Home(), "subscriptions.list");
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 131072) return new Hashtable();
        string[] lines = File.ReadAllLines(path, Encoding.UTF8);
        if (lines.Length == 0 || lines[0] != "CIM2WorkshopListV1") return new Hashtable();
        Hashtable ids = new Hashtable(); ulong id;
        for (int i = 1; i < lines.Length; i++) {
            if (!UInt64.TryParse(lines[i], out id) || id == 0 || ids.ContainsKey(lines[i]) || id.ToString(CultureInfo.InvariantCulture) != lines[i]) return new Hashtable();
            ids[lines[i]] = true;
        }
        return ids;
    }
    private static void Set(object record, string name, object value) { record.GetType().GetField(name, Flags).SetValue(record, value); }
    public static void RestoreSubscriptions(object manager) {
        Reset(); onlineMaps.Clear(); subscribedIds.Clear(); enumerationTotal = -1; enumerationCount = 0;
        lock (downloadReopens) { downloadReopens.Clear(); }
        try {
            if (!Directory.Exists(Home())) return;
            Hashtable active = ActiveIds();
            IDictionary files = (IDictionary)Property(manager, "SubscriptedFiles"), sizes = (IDictionary)Property(manager, "FileSizes");
            Type itemType = manager.GetType().GetNestedType("WorkshopFile", Flags);
            Type handleType = itemType.GetField("m_handle", Flags).FieldType;
            foreach (string path in Directory.GetFiles(Home(), "*.entry")) {
                string id = Path.GetFileNameWithoutExtension(path); string[] entry = Entry(id);
                if (entry == null || (active != null && !active.ContainsKey(id))) continue;
                object item = Activator.CreateInstance(itemType), handle = Activator.CreateInstance(handleType, new object[] { UInt64.Parse(entry[2], CultureInfo.InvariantCulture) });
                Set(item, "m_handle", handle); Set(item, "m_name", Dec(entry[5])); Set(item, "m_desc", Dec(entry[6])); Set(item, "m_tags", Dec(entry[7]));
                Set(item, "m_file", Path.Combine(Home(), entry[10] + ".map")); Set(item, "m_previewFile", ""); Set(item, "m_publishState", 3); Set(item, "m_publishID", 0UL);
                FieldInfo visibility = itemType.GetField("m_visibility", Flags);
                visibility.SetValue(item, visibility.FieldType.IsEnum ? Enum.ToObject(visibility.FieldType, Int32.Parse(entry[13], CultureInfo.InvariantCulture)) : (object)Int32.Parse(entry[13], CultureInfo.InvariantCulture));
                files[UInt64.Parse(id, CultureInfo.InvariantCulture)] = item;
                sizes[handle] = Int32.Parse(entry[9], CultureInfo.InvariantCulture);
            }
        } catch (Exception error) { CacheFailure("subscriptions.restore", "0", 0, error); }
    }
    public static bool ObserveSubscriptions(object manager, object result, bool ioError) {
        try {
            if (ioError || Convert.ToInt32(Property(result, "Result"), CultureInfo.InvariantCulture) != 1) {
                CacheTrace("callback_rejected", "subscriptions.callback", "0", 0, ioError ? "io_error" : "result_failed", true); return false;
            }
            int count = (int)Property(result, "ResultsReturned"), total = (int)Property(result, "TotalResultCount");
            Array ids = (Array)Property(result, "PublishedFileId");
            FieldInfo start = manager.GetType().GetField("m_subscriptedFilesEnumIndex", Flags);
            if (start != null && (int)start.GetValue(manager) == 0 && enumerationTotal != -1) {
                enumerationTotal = -1; enumerationCount = 0; subscribedIds.Clear();
            }
            if (count < 0 || total < 0 || count > ids.Length || count > total || (count == 0 && total > enumerationCount)) {
                CacheTrace("callback_rejected", "subscriptions.page", "0", 0, "invalid_page", true); return false;
            }
            if (enumerationTotal == -1) enumerationTotal = total;
            if (enumerationTotal != total || enumerationCount + count > total) {
                CacheTrace("callback_rejected", "subscriptions.page", "0", 0, "enumeration_changed", true); return false;
            }
            for (int i = 0; i < count; i++) {
                string id = Number(ids.GetValue(i)).ToString(CultureInfo.InvariantCulture);
                if (id == "0" || subscribedIds.ContainsKey(id)) {
                    CacheTrace("callback_rejected", "subscriptions.page", id, 0, "invalid_or_duplicate_id", true); return false;
                }
                subscribedIds[id] = true;
            }
            enumerationCount += count;
            if (enumerationCount == total) {
                string text = "CIM2WorkshopListV1\n";
                foreach (string id in subscribedIds.Keys) text += id + "\n";
                try { AtomicText(Path.Combine(Home(), "subscriptions.list"), text); }
                catch (Exception error) { CacheFailure("subscriptions.publish", "0", text.Length, error); }
                IDictionary files = (IDictionary)Property(manager, "SubscriptedFiles");
                ArrayList removed = new ArrayList();
                foreach (object key in files.Keys)
                    if (!subscribedIds.ContainsKey(Number(key).ToString(CultureInfo.InvariantCulture))) removed.Add(key);
                foreach (object key in removed) files.Remove(key);
            }
            return true;
        } catch (Exception error) { CacheFailure("subscriptions.callback", "0", 0, error); return false; }
    }
    public static void ObserveDetails(object manager, object result, bool ioError) {
        string observedId = "0";
        try {
            if (ioError || Convert.ToInt32(Property(result, "Result"), CultureInfo.InvariantCulture) != 1 || Number(Property(result, "ConsumerAppID")) != 225420 || (bool)Property(result, "Banned")) {
                CacheTrace("callback_rejected", "details.callback", observedId, 0, ioError ? "io_error" : "untrusted_details", true); return;
            }
            string id = Number(Property(result, "PublishedFileId")).ToString(CultureInfo.InvariantCulture);
            observedId = id;
            if (!subscribedIds.ContainsKey(id)) {
                // Published-item details can arrive before subscription pages.
                // A previously trusted active ID must learn its new revision.
                Hashtable active = ActiveIds();
                if (Entry(id) == null || (active != null && !active.ContainsKey(id))) {
                    CacheTrace("details_untracked", "details.identity", id, 0, "subscription_not_confirmed", false); return;
                }
            }
            string filename = (string)Property(result, "FileName");
            if (filename == null || !filename.EndsWith(".map", StringComparison.OrdinalIgnoreCase)) return;
            int size = (int)Property(result, "FileSize");
            if (size <= 0 || size > MaxMapBytes) {
                CacheTrace("callback_rejected", "details.identity", id, size, "invalid_size", true); return;
            }
            string[] record = new string[14]; record[0] = "CIM2WorkshopCacheV1"; record[1] = id;
            record[2] = Number(Property(result, "File")).ToString(CultureInfo.InvariantCulture);
            record[3] = Number(Property(result, "SteamIDOwner")).ToString(CultureInfo.InvariantCulture);
            record[4] = Enc(filename); record[5] = Enc((string)Property(result, "Title")); record[6] = Enc((string)Property(result, "Description")); record[7] = Enc((string)Property(result, "Tags"));
            record[8] = Number(Property(result, "TimeUpdated")).ToString(CultureInfo.InvariantCulture); record[9] = size.ToString(CultureInfo.InvariantCulture);
            PropertyInfo visibility = result.GetType().GetProperty("Visibility", Flags);
            record[13] = visibility == null ? "0" : Convert.ToInt32(visibility.GetValue(result, null), CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            onlineMaps[id] = record;
            CacheTrace("details_trusted", "details.identity", id, size, "none", false);
            string[] old = Entry(id);
            if (SameRevision(old, record) && Content(old) != null) {
                IDictionary sizes = (IDictionary)Property(manager, "FileSizes"); sizes[Property(result, "File")] = size;
            }
        } catch (Exception error) { CacheFailure("details.callback", observedId, 0, error); }
    }
    public static void DownloadIfNeeded(object cloud, object handle, uint priority) {
        try {
            string number = Number(handle).ToString(CultureInfo.InvariantCulture);
            bool matched = false, complete = true;
            foreach (string[] record in onlineMaps.Values) {
                if (record[2] != number) continue;
                matched = true;
                string[] old = Entry(record[1]);
                if (!SameRevision(old, record) || Content(old) == null) complete = false;
            }
            if (matched && complete) return;
        } catch { }
        // Retain native downloads for non-map content and missing/new versions.
        CloudMethod(cloud, "UGCDownload").Invoke(cloud, new object[] { handle, priority });
    }
    private static MethodInfo CloudMethod(object cloud, string name) {
        MethodInfo method = cloud.GetType().GetMethod(name, Flags);
        if (method != null) return method;
        foreach (Type contract in cloud.GetType().GetInterfaces()) {
            if (contract.Name == "ICloud") return contract.GetMethod(name);
        }
        throw new MissingMethodException("Steam Cloud method is unavailable");
    }
    private static void PublishWorkshopEntries(string[] identity, string[] payload, long bytes) {
        foreach (string[] matching in onlineMaps.Values) {
            if (matching[2] != identity[2] || matching[3] != identity[3] || matching[4] != identity[4] || matching[9] != identity[9]) continue;
            string[] entry = (string[])matching.Clone();
            entry[10] = payload[10]; entry[11] = payload[11]; entry[12] = payload[12];
            AtomicText(Path.Combine(Home(), entry[1] + ".entry"), String.Join("\n", entry) + "\n");
            CacheTrace("cache_commit", "cache.publish", entry[1], bytes, "none", false);
        }
    }
    public static void CompleteDownload(object manager, object result, bool ioError) {
        string staged = null; object map = null;
        string phase = "download.callback", observedId = "0"; long observedBytes = 0;
        object activeCloud = null, activeHandle = null; bool incompleteRead = false;
        try {
            if (ioError || Convert.ToInt32(Property(result, "Result"), CultureInfo.InvariantCulture) != 1 || Number(Property(result, "AppID")) != 225420) {
                CacheTrace("callback_rejected", phase, observedId, 0, ioError ? "io_error" : "untrusted_download", true); return;
            }
            object handle = Property(result, "Handle"); string number = Number(handle).ToString(CultureInfo.InvariantCulture);
            foreach (string[] current in onlineMaps.Values) {
                if (current[2] != number) continue;
                observedId = current[1]; observedBytes = Int64.Parse(current[9], CultureInfo.InvariantCulture);
                if (current[3] != Number(Property(result, "CreatorID")).ToString(CultureInfo.InvariantCulture) || Dec(current[4]) != (string)Property(result, "FileName") || current[9] != ((int)Property(result, "Size")).ToString(CultureInfo.InvariantCulture)) {
                    CacheTrace("callback_rejected", "download.identity", observedId, observedBytes, "identity_mismatch", true); continue;
                }
                // Do not consume a closed Steam handle again for duplicate
                // callbacks. All published IDs sharing it must be complete.
                bool alreadyComplete = true;
                string[] reusable = null; string reusablePath = null;
                foreach (string[] matching in onlineMaps.Values) {
                    if (matching[2] != current[2] || matching[3] != current[3] || matching[4] != current[4] || matching[9] != current[9]) continue;
                    string[] old = Entry(matching[1]);
                    string verified = SameRevision(old, matching) ? Content(old) : null;
                    if (verified == null) alreadyComplete = false;
                    else if (reusable == null) { reusable = old; reusablePath = verified; }
                }
                if (alreadyComplete) return;
                if (reusable != null) {
                    phase = "cache.rebind";
                    using (Stream locked = new FileStream(reusablePath, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                        if (Hash(reusablePath) != reusable[10]) throw new InvalidDataException("Shared map changed during verification");
                        PublishWorkshopEntries(current, reusable, observedBytes);
                    }
                    return;
                }
                phase = "cache.directory";
                Directory.CreateDirectory(Home()); staged = Path.Combine(Home(), Guid.NewGuid().ToString("N") + ".tmp");
                phase = "download.read";
                object cloud = Property(Property(manager, "SteamInterface"), "Cloud"); MethodInfo read = CloudMethod(cloud, "UGCRead");
                activeCloud = cloud; activeHandle = handle;
                int size = Int32.Parse(current[9], CultureInfo.InvariantCulture), offset = 0; byte[] buffer = new byte[Math.Min(32768, size)];
                using (Stream output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    while (offset < size) {
                        if (size - offset < buffer.Length) buffer = new byte[size - offset];
                        int count = (int)read.Invoke(cloud, new object[] { handle, buffer, (uint)offset });
                        if (count != buffer.Length) { incompleteRead = true; throw new IOException("Incomplete UGC read"); }
                        output.Write(buffer, 0, count); offset += count;
                    }
                }
                phase = "download.metadata";
                map = OpenLocal(staged); object meta = Meta(map); uint version = Version(meta);
                if (!(bool)Field(meta, "m_hasTerrainData")) throw new InvalidDataException("Downloaded item has no terrain");
                string environment = Environment(meta); Close(map); map = null;
                string[] record = (string[])current.Clone(); record[10] = Hash(staged); record[11] = version.ToString(CultureInfo.InvariantCulture); record[12] = Enc(environment);
                phase = "cache.publish";
                string target = Path.Combine(Home(), record[10] + ".map");
                if (File.Exists(target)) {
                    if (Hash(target) != record[10]) File.Replace(staged, target, null);
                } else File.Move(staged, target);
                // One complete payload may belong to several published IDs.
                // Register each trusted descriptor, retaining its own metadata.
                PublishWorkshopEntries(current, record, observedBytes);
                return;
            }
            if (observedId == "0") CacheTrace("download_untracked", "download.identity", "0", 0, "trusted_details_absent", false);
        } catch (Exception error) {
            CacheFailure(phase, observedId, observedBytes, error);
            if (incompleteRead && activeCloud != null && activeHandle != null)
                ReopenIncompleteDownload(activeCloud, activeHandle, observedId, observedBytes);
        }
        finally { try { Close(map); } catch { } try { if (staged != null && File.Exists(staged)) File.Delete(staged); } catch { } }
    }
    private static bool PreparedReference(string reference) {
        if (readyAlias == null || String.IsNullOrEmpty(reference)) return false;
        if (readyAlias.StartsWith(":")) return readyAlias == reference;
        // Native terrain loading concatenates forward slashes while Path.Combine
        // uses backslashes on Windows. Compare only fully rooted drive paths to
        // the already verified alias; drive-relative and root-relative paths fail.
        if (reference.Length < 3 || reference[1] != ':' || (reference[2] != '/' && reference[2] != '\\')) return false;
        return String.Equals(Path.GetFullPath(MapPath(readyAlias)), Path.GetFullPath(reference), StringComparison.OrdinalIgnoreCase);
    }
    public static object ReadCachedWorkshop(string reference, int maximum) {
        object stream = null;
        try {
            // Deliver the exact terrain stream pinned by the menu preflight.
            // Metadata-only requests must not consume the scene handoff.
            if (maximum == 0 && readyStream != null && PreparedReference(reference)) {
                CacheTrace("cache_hit", "cache.prepared", Id(readyAlias) ?? "local", 0, "none", false);
                object prepared = readyStream; readyStream = null; readyAlias = null;
                return prepared;
            }
            string id = Id(reference); if (id == null) return null;
            Hashtable active = ActiveIds(); if (active != null && !active.ContainsKey(id)) return null;
            string[] record = Entry(id); if (record == null) return null;
            string[] online = (string[])onlineMaps[id];
            if (online != null && !SameRevision(record, online)) { lastCacheProblem = "地图已有更新，新版本尚未获取。"; return null; }
            if (maximum > 0 && maximum <= PreviewBytes && Dec(record[7]) == "map") {
                string previewPath = Path.Combine(Home(), record[10] + ".map");
                long length = Int64.Parse(record[9], CultureInfo.InvariantCulture);
                if (new FileInfo(previewPath).Length != length) return null;
                byte[] preview = CachedPreview(previewPath, record[10], length);
                // Before verification finishes, let the native limited
                // preview path run. A later selection/reopen can use cache.
                return preview == null ? null : OpenPreview(previewPath, preview, maximum);
            }
            string path = Content(record); if (path == null) return null;
            stream = OpenLocal(path);
            // Recheck with the read-only handle held so a file replacement
            // cannot race the integrity test and the actual terrain read.
            if (Hash(path) != record[10]) { Close(stream); return null; }
            CacheTrace("cache_hit", "cache.read", id, Int64.Parse(record[9], CultureInfo.InvariantCulture), "none", false);
            return stream;
        } catch (Exception error) { CacheFailure("cache.read", "0", 0, error); try { Close(stream); } catch { } return null; }
    }
}
