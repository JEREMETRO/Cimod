using System;
using System.IO;
using System.Collections.Generic;

public struct TestHandle {
    private ulong value;
    public TestHandle(ulong n) { value = n; }
    public ulong AsUInt64 { get { return value; } }
}
public class TestDetails {
    public int Result { get { return 1; } }
    public ulong Id = 123;
    public TestHandle PublishedFileId { get { return new TestHandle(Id); } }
    public uint ConsumerAppID { get { return 225420; } }
    public string Title { get { return "Exact map: city"; } }
    public string Description { get { return "fixture description"; } }
    public TestHandle File { get; set; }
    public TestHandle SteamIDOwner { get { return new TestHandle(765); } }
    public uint TimeUpdated { get; set; }
    public int FileSize { get; set; }
    public string FileName { get { return "workshop/765/exact.map"; } }
    public string Tags { get { return "map"; } }
    public bool Banned { get { return false; } }
}
public class TestDownload {
    public int Result { get; set; }
    public TestHandle Handle { get; set; }
    public uint AppValue = 225420;
    public uint AppID { get { return AppValue; } }
    public int Size { get; set; }
    public string FileName { get { return "workshop/765/exact.map"; } }
    public ulong OwnerValue = 765;
    public TestHandle CreatorID { get { return new TestHandle(OwnerValue); } }
}
public class TestSubscriptions {
    public int Result { get; set; }
    public int ResultsReturned { get; set; }
    public int TotalResultCount { get; set; }
    public TestHandle[] PublishedFileId { get; set; }
}
public class TestCloud {
    public string Source;
    public bool ReadFailure;
    public int Downloads, Reads;
    // Steam's legacy UGCRead closes the client handle at EOF. Reopening is a
    // download request, even when the same payload is already cached on disk.
    public bool ReadOpen = true;
    public void UGCDownload(TestHandle handle, uint priority) { Downloads++; ReadOpen = true; }
    public int UGCRead(TestHandle handle, byte[] buffer, uint offset) {
        Reads++; if (ReadFailure || !ReadOpen) return 0;
        using (FileStream stream = File.OpenRead(Source)) {
            stream.Position = offset; int count = stream.Read(buffer, 0, buffer.Length);
            if (offset + count == stream.Length) ReadOpen = false;
            return count;
        }
    }
}
public class TestSteam { public TestCloud Cloud { get; set; } }
public class SteamManager : Singleton<SteamManager> {
    public struct WorkshopFile {
        public TestHandle m_handle;
        public string m_name, m_desc, m_file, m_previewFile, m_tags;
        public int m_publishState, m_visibility;
        public ulong m_publishID;
    }
    public Dictionary<ulong, WorkshopFile> SubscriptedFiles { get; set; }
    public Dictionary<TestHandle, int> FileSizes { get; set; }
    public TestSteam SteamInterface { get; set; }
    public bool Failed { get; set; }
    public SteamManager() { SubscriptedFiles = new Dictionary<ulong, WorkshopFile>(); FileSizes = new Dictionary<TestHandle, int>(); }
}
public static class WorkshopCacheTests {
    static void Check(bool value, string detail) { if (!value) { Console.WriteLine("FAIL " + detail); Environment.Exit(2); } }
    static TestSubscriptions Sub(int count, int total, int result) { return new TestSubscriptions { Result = result, ResultsReturned = count, TotalResultCount = total, PublishedFileId = count == 0 ? new TestHandle[0] : new TestHandle[] { new TestHandle(123) } }; }
    public static void Main(string[] args) {
        string profile = args[0], mode = args[1]; Directory.CreateDirectory(profile);
        UnityEngine.Application.persistentDataPath = profile; UnityEngine.Application.dataPath = profile;
        var manager = SteamManager.instance; var cloud = new TestCloud(); manager.SteamInterface = new TestSteam { Cloud = cloud };
        string source = Path.Combine(profile, "source.map"); cloud.Source = source;
        CIM2MapRecoveryV1.RestoreSubscriptions(manager);
        if (mode == "nocache") {
            Check(manager.SubscriptedFiles.Count == 0 && CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0) == null, "missing cache manufactured a map");
        } else if (mode == "preview") {
            var info = new TestDetails { File = new TestHandle(202), TimeUpdated = 20 };
            File.WriteAllText(source, "2014021800||Default|True\ncomplete preview and terrain");
            info.FileSize = (int)new FileInfo(source).Length;
            Check(CIM2MapRecoveryV1.ObserveSubscriptions(manager, Sub(1, 1, 1), false), "subscription refused");
            CIM2MapRecoveryV1.ObserveDetails(manager, info, false);
            CIM2MapRecoveryV1.CompleteDownload(manager, new TestDownload { Result = 1, Handle = info.File, Size = info.FileSize }, false);
            Check(CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 8) == null, "cold menu preview ran full synchronous validation");
            Stream preview = null;
            for (int retry = 0; retry < 300 && preview == null; retry++) {
                System.Threading.Thread.Sleep(10);
                preview = CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 8) as Stream;
            }
            Check(preview != null, "verified preview never became readable");
            using (preview) {
                byte[] bytes = new byte[16];
                Check(preview.Read(bytes, 0, bytes.Length) == 8 && preview.ReadByte() == -1, "preview exceeded caller bound");
                Check(System.Text.Encoding.ASCII.GetString(bytes, 0, 8) == "20140218", "preview bytes differ");
            }
            string cachedPath = Directory.GetFiles(Path.Combine(profile, "CIM2MapCacheV1"), "*.map")[0];
            byte[] corrupted = File.ReadAllBytes(cachedPath);
            corrupted[corrupted.Length-1] ^= 1;
            File.WriteAllBytes(cachedPath, corrupted);
            Check(CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0) == null, "preview verification weakened full terrain validation");
        } else if (mode == "native-first" || mode == "callback-first") {
            File.WriteAllText(source, "2014021800||Default|True\ncomplete one-shot native terrain");
            Check(CIM2MapRecoveryV1.ObserveSubscriptions(manager, Sub(1, 1, 1), false), "one-shot subscription refused");
            var info = new TestDetails { File = new TestHandle(202), TimeUpdated = 20, FileSize = (int)new FileInfo(source).Length };
            var result = new TestDownload { Result = 1, Handle = info.File, Size = info.FileSize };
            CIM2MapRecoveryV1.ObserveDetails(manager, info, false);
            CIM2MapRecoveryV1.DownloadIfNeeded(cloud, info.File, 0);
            if (mode == "native-first") {
                byte[] native = new byte[info.FileSize];
                Check(cloud.UGCRead(info.File, native, 0) == native.Length && !cloud.ReadOpen, "native full read did not close legacy UGC handle");
                CIM2MapRecoveryV1.CompleteDownload(manager, result, false);
                if (cloud.Downloads == 2) {
                    Check(CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0) == null, "async reopen published content before its completion callback");
                    CIM2MapRecoveryV1.CompleteDownload(manager, result, false);
                }
                Stream cached = CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0) as Stream;
                Check(cached != null, "successful native full read followed by download callback lost persistent map cache"); cached.Close();
                Check(cloud.Downloads == 2, "closed native handle did not receive exactly one asynchronous reopen");
            } else {
                CIM2MapRecoveryV1.CompleteDownload(manager, result, false);
                int reads = cloud.Reads;
                // Duplicate callbacks must not consume the now-closed handle.
                CIM2MapRecoveryV1.CompleteDownload(manager, result, false);
                Check(cloud.Reads == reads && cloud.Downloads == 1, "matching entry consumed SDK handle on repeated callback");
                Stream cached = CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0) as Stream;
                Check(cached != null && cloud.Reads == reads, "callback-first cache cannot serve native loader without another closed-handle read"); cached.Close();
            }
        } else if (mode == "late-shared") {
            File.WriteAllText(source, "2014021800||Default|True\nshared one-shot native terrain");
            Check(CIM2MapRecoveryV1.ObserveSubscriptions(manager, new TestSubscriptions {
                Result = 1, ResultsReturned = 2, TotalResultCount = 2,
                PublishedFileId = new TestHandle[] { new TestHandle(123), new TestHandle(124) }
            }, false), "late shared subscription refused");
            int size = (int)new FileInfo(source).Length;
            var first = new TestDetails { File = new TestHandle(777), TimeUpdated = 12, FileSize = size };
            var second = new TestDetails { Id = 124, File = new TestHandle(777), TimeUpdated = 13, FileSize = size };
            var result = new TestDownload { Result = 1, Handle = first.File, Size = size };
            CIM2MapRecoveryV1.ObserveDetails(manager, first, false);
            CIM2MapRecoveryV1.DownloadIfNeeded(cloud, first.File, 0);
            CIM2MapRecoveryV1.CompleteDownload(manager, result, false);
            int reads = cloud.Reads, downloads = cloud.Downloads;
            CIM2MapRecoveryV1.ObserveDetails(manager, second, false);
            CIM2MapRecoveryV1.CompleteDownload(manager, result, false);
            Stream late = CIM2MapRecoveryV1.ReadCachedWorkshop(":124:late shared", 0) as Stream;
            Check(late != null, "late shared published ID was not bound from verified content"); late.Close();
            Check(cloud.Reads == reads && cloud.Downloads == downloads, "late shared callback unnecessarily re-read or reopened Steam UGC");
            string cache = Path.Combine(profile, "CIM2MapCacheV1");
            string[] a = File.ReadAllLines(Path.Combine(cache, "123.entry")), b = File.ReadAllLines(Path.Combine(cache, "124.entry"));
            Check(a[1] == "123" && b[1] == "124" && a[8] == "12" && b[8] == "13" && a[10] == b[10], "late shared descriptor metadata was replaced by another published ID");
        } else if (mode == "retry-limit") {
            File.WriteAllText(source, "2014021800||Default|True\ncomplete retry-limit terrain");
            Check(CIM2MapRecoveryV1.ObserveSubscriptions(manager, Sub(1, 1, 1), false), "retry subscription refused");
            var info = new TestDetails { File = new TestHandle(202), TimeUpdated = 20, FileSize = (int)new FileInfo(source).Length };
            CIM2MapRecoveryV1.ObserveDetails(manager, info, false);
            CIM2MapRecoveryV1.DownloadIfNeeded(cloud, info.File, 0);
            cloud.ReadFailure = true;
            CIM2MapRecoveryV1.CompleteDownload(manager, new TestDownload { Result = 1, Handle = info.File, Size = info.FileSize, AppValue = 17 }, false);
            CIM2MapRecoveryV1.CompleteDownload(manager, new TestDownload { Result = 1, Handle = info.File, Size = info.FileSize, OwnerValue = 999 }, false);
            CIM2MapRecoveryV1.CompleteDownload(manager, new TestDownload { Result = 1, Handle = info.File, Size = info.FileSize - 1 }, false);
            Check(cloud.Downloads == 1 && cloud.Reads == 0, "untrusted download callback triggered transport recovery");
            for (int attempt = 0; attempt < 100; attempt++)
                CIM2MapRecoveryV1.CompleteDownload(manager, new TestDownload { Result = 1, Handle = info.File, Size = info.FileSize }, false);
            Check(cloud.Downloads == 2, "failed handle recovery loop is not bounded to one reopen");
            Check(CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0) == null, "failed recovery manufactured a cache entry");
            Check(Directory.GetFiles(Path.Combine(profile, "CIM2MapCacheV1"), "*.tmp").Length == 0, "failed retries leaked staged files");
            for (ulong handle = 300; handle < 370; handle++) {
                info.File = new TestHandle(handle);
                CIM2MapRecoveryV1.ObserveDetails(manager, info, false);
                CIM2MapRecoveryV1.DownloadIfNeeded(cloud, info.File, 0);
                CIM2MapRecoveryV1.CompleteDownload(manager, new TestDownload { Result = 1, Handle = info.File, Size = info.FileSize }, false);
            }
            Check(cloud.Downloads == 135, "session recovery requests exceeded or failed the 64-handle bound");
        } else if (mode == "seed") {
            File.WriteAllText(source, "2014021800||Default|True\ncomplete terrain one");
            Check(CIM2MapRecoveryV1.ObserveSubscriptions(manager, Sub(1, 1, 1), false), "valid subscription refused");
            var info = new TestDetails { File = new TestHandle(101), TimeUpdated = 10, FileSize = (int)new FileInfo(source).Length };
            CIM2MapRecoveryV1.ObserveDetails(manager, info, false);
            CIM2MapRecoveryV1.DownloadIfNeeded(cloud, info.File, 0); Check(cloud.Downloads == 1, "initial download not requested");
            CIM2MapRecoveryV1.CompleteDownload(manager, new TestDownload { Result = 1, Handle = info.File, Size = info.FileSize }, false);
            var stream = (Stream)CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map: city", 0);
            Check(stream != null && new StreamReader(stream).ReadToEnd().Contains("complete terrain one"), "first content not preserved"); stream.Close();
            CIM2MapRecoveryV1.DownloadIfNeeded(cloud, info.File, 0); Check(cloud.Downloads == 1, "unchanged verified version re-downloaded");
            Check(UnityEngine.Debug.Messages.Exists(delegate(string text) { return text.StartsWith("LOG CIM2_MAP_CACHE event=cache_commit ") && text.Contains("id=123"); }), "cache commit has no technical diagnostic");
            int hits = UnityEngine.Debug.Messages.FindAll(delegate(string text) { return text.Contains("event=cache_hit "); }).Count;
            var repeated = (Stream)CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0); repeated.Close();
            Check(hits == 1 && UnityEngine.Debug.Messages.FindAll(delegate(string text) { return text.Contains("event=cache_hit "); }).Count == 1, "cache hit diagnostic not deduplicated");
        } else if (mode == "restart") {
            manager.Failed = true; manager.SteamInterface = null;
            Check(manager.SubscriptedFiles.ContainsKey(123) && manager.SubscriptedFiles[123].m_name == "Exact map: city", "offline persisted list absent");
            var stream = (Stream)CIM2MapRecoveryV1.ReadCachedWorkshop(":123:old saved title", 0);
            Check(stream != null, "offline exact published ID not readable"); stream.Close();
            Check(cloud.Reads == 0 && cloud.Downloads == 0, "offline path used SDK");
        } else if (mode == "early") {
            // Owned items can return details before subscribed enumeration.
            var info = new TestDetails { File = new TestHandle(102), TimeUpdated = 11, FileSize = (int)new FileInfo(source).Length };
            CIM2MapRecoveryV1.ObserveDetails(manager, info, false);
            Check(CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0) == null, "early trusted details did not invalidate old revision");
        } else if (mode == "failures") {
            Check(!CIM2MapRecoveryV1.ObserveSubscriptions(manager, Sub(0, 0, 2), true), "failed query accepted");
            Check(!CIM2MapRecoveryV1.ObserveSubscriptions(manager, Sub(0, 20, 1), false), "unfinished empty page accepted");
            var after = new SteamManager(); CIM2MapRecoveryV1.RestoreSubscriptions(after); Check(after.SubscriptedFiles.ContainsKey(123), "query failure cleared list");
            string cache = Path.Combine(profile, "CIM2MapCacheV1"), map = Directory.GetFiles(cache, "*.map")[0], entry = Path.Combine(cache, "123.entry");
            string original = File.ReadAllText(entry); byte[] bytes = File.ReadAllBytes(map);
            File.Delete(map); Check(CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0) == null, "list treated as present content");
            File.WriteAllBytes(map, bytes); File.AppendAllText(map, "corrupt"); Check(CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0) == null, "bad content accepted");
            File.WriteAllBytes(map, bytes); Check(File.ReadAllText(entry) == original, "failed read polluted list");
        } else if (mode == "readonly") {
            string list = Path.Combine(profile, "CIM2MapCacheV1/subscriptions.list"), original = File.ReadAllText(list);
            using (Stream locked = new FileStream(list, FileMode.Open, FileAccess.Read, FileShare.None)) {
                Check(CIM2MapRecoveryV1.ObserveSubscriptions(manager, Sub(1, 1, 1), false), "cache write failure suppressed native successful callback");
            }
            Check(File.ReadAllText(list) == original, "failed list write changed persisted list");
        } else if (mode == "update") {
            string entry = Path.Combine(profile, "CIM2MapCacheV1/123.entry"), original = File.ReadAllText(entry);
            Check(CIM2MapRecoveryV1.ObserveSubscriptions(manager, Sub(1, 1, 1), false), "subscription refresh refused");
            File.WriteAllText(source, "2014021800||Default|True\ncomplete updated terrain two");
            var info = new TestDetails { File = new TestHandle(102), TimeUpdated = 11, FileSize = (int)new FileInfo(source).Length };
            CIM2MapRecoveryV1.ObserveDetails(manager, info, false);
            Check(CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0) == null, "online confirmed new version served frozen old map");
            CIM2MapRecoveryV1.DownloadIfNeeded(cloud, info.File, 0); Check(cloud.Downloads == 1, "new version not downloaded");
            cloud.ReadFailure = true;
            CIM2MapRecoveryV1.CompleteDownload(manager, new TestDownload { Result = 1, Handle = info.File, Size = info.FileSize }, false);
            Check(File.ReadAllText(entry) == original, "failed partial download replaced trusted entry");
            Check(UnityEngine.Debug.Messages.Exists(delegate(string text) { return text.StartsWith("WARNING CIM2_MAP_CACHE event=cache_failure phase=download.read id=123 ") && text.Contains("error_type=System.IO.IOException"); }), "failed complete read has no phase diagnostic");
            cloud.ReadFailure = false;
            CIM2MapRecoveryV1.CompleteDownload(manager, new TestDownload { Result = 1, Handle = info.File, Size = info.FileSize }, false);
            var stream = (Stream)CIM2MapRecoveryV1.ReadCachedWorkshop(":123:Exact map", 0);
            Check(stream != null && new StreamReader(stream).ReadToEnd().Contains("updated terrain two"), "new version not committed"); stream.Close();
        } else if (mode == "shared") {
            File.WriteAllText(source, "2014021800||Default|True\nshared complete terrain");
            Check(CIM2MapRecoveryV1.ObserveSubscriptions(manager, new TestSubscriptions {
                Result = 1, ResultsReturned = 2, TotalResultCount = 2,
                PublishedFileId = new TestHandle[] { new TestHandle(123), new TestHandle(124) }
            }, false), "shared subscriptions refused");
            int size = (int)new FileInfo(source).Length;
            var first = new TestDetails { File = new TestHandle(777), TimeUpdated = 12, FileSize = size };
            var second = new TestDetails { Id = 124, File = first.File, TimeUpdated = 12, FileSize = size };
            var result = new TestDownload { Result = 1, Handle = first.File, Size = size };
            CIM2MapRecoveryV1.ObserveDetails(manager, first, false);
            CIM2MapRecoveryV1.CompleteDownload(manager, result, false);
            CIM2MapRecoveryV1.ObserveDetails(manager, second, false);
            CIM2MapRecoveryV1.DownloadIfNeeded(cloud, second.File, 0);
            Check(cloud.Downloads == 1, "shared handle suppressed uncached published ID");
            CIM2MapRecoveryV1.CompleteDownload(manager, result, false);
            foreach (ulong id in new ulong[] { 123, 124 }) {
                var stream = (Stream)CIM2MapRecoveryV1.ReadCachedWorkshop(":" + id + ":shared", 0);
                Check(stream != null, "shared payload did not register every ID: " + id); stream.Close();
            }
            var restarted = new SteamManager(); CIM2MapRecoveryV1.RestoreSubscriptions(restarted);
            Check(restarted.SubscriptedFiles.Count == 2, "shared IDs not restored offline");
        } else if (mode == "diagnostics") {
            for (ulong id = 1000; id < 1400; id++)
                CIM2MapRecoveryV1.ObserveDetails(manager, new TestDetails { Id = id, File = new TestHandle(101), TimeUpdated = 10, FileSize = 40 }, false);
            Check(UnityEngine.Debug.Messages.Count == 128, "technical diagnostics are not bounded per session");
            foreach (string text in UnityEngine.Debug.Messages)
                Check(text.Contains("CIM2_MAP_CACHE event=") && text.Contains(" phase=") && text.Contains(" id=") && text.Contains(" bytes=") && text.Contains(" error_type=") && !text.Contains("fixture description") && !text.Contains("Exact map"), "technical diagnostics contain content or lack machine fields");
        } else if (mode == "unsubscribe") {
            Check(manager.SubscriptedFiles.Count == 2, "unsubscribe fixture missing restored items");
            Check(CIM2MapRecoveryV1.ObserveSubscriptions(manager, Sub(1, 1, 1), false), "completed reduced list refused");
            Check(manager.SubscriptedFiles.ContainsKey(123) && !manager.SubscriptedFiles.ContainsKey(124), "unsubscribed restored item remained visible");
            Check(CIM2MapRecoveryV1.ReadCachedWorkshop(":124:shared", 0) == null, "unsubscribed cache still readable");
            Check(File.Exists(Path.Combine(profile, "CIM2MapCacheV1/124.entry")), "unsubscribe destroyed historical cache");
        }
        Console.WriteLine("PASS persistent workshop cache " + mode);
    }
}
