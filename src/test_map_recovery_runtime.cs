using System;
using System.IO;
using System.Collections.Generic;

namespace UnityEngine {
    public static class Application { public static string persistentDataPath; public static string dataPath; }
    public static class Debug {
        public static List<string> Messages = new List<string>();
        public static void Log(object message) { Messages.Add("LOG " + message); }
        public static void LogWarning(object message) { Messages.Add("WARNING " + message); }
    }
}
public class Singleton<T> where T : new() { public static T instance = new T(); }
public class CloudManager : Singleton<CloudManager> {
    public Dictionary<string, string> Maps = new Dictionary<string, string>();
    public int MapReads;
    public bool MapCloud, SaveCloud;
    public CloudStream ReadFile(string name, int size) {
        if (name.EndsWith(".map") || name.StartsWith(":")) { MapReads++; return Maps.ContainsKey(name) ? new CloudStream(Maps[name], MapCloud, false, false) : null; }
        return File.Exists(name) ? new CloudStream(name, SaveCloud, false, false) : null;
    }
}
public class CloudStream : Stream {
    private Stream m_stream;
    private bool m_cloud;
    public CloudStream(string name, bool cloud, bool write, bool temporary) { m_cloud = cloud; m_stream = new FileStream(name, FileMode.Open, FileAccess.Read, FileShare.Read); }
    public override int Read(byte[] b, int o, int n) { return m_stream.Read(b, o, n); }
    public override bool CanRead { get { return true; } } public override bool CanSeek { get { return false; } } public override bool CanWrite { get { return false; } }
    public override long Length { get { throw new NotSupportedException(); } } public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
    public override void Flush() {} public override long Seek(long p, SeekOrigin o) { throw new NotSupportedException(); }
    public override void SetLength(long n) { throw new NotSupportedException(); } public override void Write(byte[] b, int o, int n) { throw new NotSupportedException(); }
    public override void Close() { m_stream.Close(); base.Close(); }
}
public class PlayerBase {}
public class GameState {
    public const uint FILE_VERSION = 2014021800;
    public class SerializableMetaData { public uint m_dataFormatVersion; public string m_originalMapName, m_environment; public bool m_hasTerrainData; }
}
public static class DataSerializer {
    public static object Deserialize(Stream stream, bool compressed, int max, PlayerBase player) {
        var line = new StreamReader(stream).ReadLine().Split('|');
        return new GameState.SerializableMetaData { m_dataFormatVersion = uint.Parse(line[0]), m_originalMapName = line[1], m_environment = line[2], m_hasTerrainData = bool.Parse(line[3]) };
    }
}
public class ErrorDialog { public string Last; public object CreateInstance(object receiver, string args) { Last = args; return this; } }
public class MainMenu { public ErrorDialog m_errorDialog = new ErrorDialog(); public object gameObject { get { return this; } } }
public static class SessionData { public static int m_loadingState = 99; }
public static class MapRecoveryTests {
    static void Check(bool value, string detail) { if (!value) { Console.WriteLine("FAIL: " + detail); throw new Exception(detail); } }
    public static void Main(string[] args) {
        string home = Path.Combine(args[0], Guid.NewGuid().ToString("N")); Directory.CreateDirectory(home);
        UnityEngine.Application.persistentDataPath = home; UnityEngine.Application.dataPath = home;
        string save = Path.Combine(home, "city.save"), map = Path.Combine(home, "native.map");
        File.WriteAllText(save, "2014021800|*Exact map|Default|False\ncity revision one");
        File.WriteAllText(map, "2014021800||Default|True\nall terrain payload");
        CloudManager.instance.Maps.Add(Path.Combine(Path.Combine(home, "Maps"), "Exact map.map"), map);
        Check(CIM2MapRecoveryV1.CheckSave(save) == null, "native dependency refused");
        CIM2MapRecoveryV1.Reset();
        int priorityReads = CloudManager.instance.MapReads;
        Check(CIM2MapRecoveryV1.CheckSave(save) == null, "known exact binding refused");
        Check(CloudManager.instance.MapReads == priorityReads, "known exact binding re-read the original map");
        Check(CIM2MapRecoveryV1.ReadCachedWorkshop(Path.Combine(Path.Combine(home, "Maps"), "Exact map.map"), 4096) == null, "metadata read consumed prepared terrain");
        Check(CIM2MapRecoveryV1.ReadCachedWorkshop(Path.Combine(Path.Combine(home, "Maps"), "Other map.map"), 0) == null, "different identity consumed prepared terrain");
        Check(CIM2MapRecoveryV1.ReadCachedWorkshop("Maps/Exact map.map", 0) == null, "relative path consumed prepared terrain");
        Check(CIM2MapRecoveryV1.ReadCachedWorkshop(home.Substring(0, 2) + "Maps/Exact map.map", 0) == null, "drive-relative path consumed prepared terrain");
        Check(CIM2MapRecoveryV1.ReadCachedWorkshop("/Maps/Exact map.map", 0) == null, "root-relative path consumed prepared terrain");
        Stream prepared = CIM2MapRecoveryV1.ReadCachedWorkshop(home.Replace('\\', '/') + "/Maps/Exact map.map", 0) as Stream;
        Check(prepared != null, "preflight map was not delivered before another native read");
        Check(new StreamReader(prepared).ReadLine().Contains("Default|True"), "prepared map bytes changed"); prepared.Close();
        Check(CIM2MapRecoveryV1.ReadCachedWorkshop(Path.Combine(Path.Combine(home, "Maps"), "Exact map.map"), 0) == null, "prepared map consumed twice");
        Check(CIM2MapRecoveryV1.CheckSave(save) == null, "binding refused on case-equivalent scene path");
        Stream cased = CIM2MapRecoveryV1.ReadCachedWorkshop(Path.Combine(Path.Combine(home, "Maps"), "Exact map.map").ToUpperInvariant(), 0) as Stream;
        Check(cased != null, "case-equivalent absolute path did not receive prepared terrain"); cased.Close();
        object original = new object(); Check(object.ReferenceEquals(original, CIM2MapRecoveryV1.Fallback(original, "*Exact map")), "native success replaced");
        CloudManager.instance.Maps.Clear();
        Check(CIM2MapRecoveryV1.CheckSave(save) == null, "learned exact dependency unavailable offline");
        CIM2MapRecoveryV1.Reset(); CloudManager.instance.SaveCloud = true;
        Check(CIM2MapRecoveryV1.CheckSave(save) != null, "segmented cloud save reused independent local file binding");
        CloudManager.instance.SaveCloud = false;
        Check(CIM2MapRecoveryV1.CheckSave(save) == null, "local transport retry failed");
        Check(CIM2MapRecoveryV1.Fallback(null, "*similar map") == null, "similar identity accepted");
        var restored = (Stream)CIM2MapRecoveryV1.Fallback(null, "*Exact map");
        Check(restored != null && new StreamReader(restored).ReadToEnd().Contains("all terrain payload"), "payload not preserved"); restored.Close();
        File.AppendAllText(save, "different saved content");
        var menu = new MainMenu();
        Check(!CIM2MapRecoveryV1.BeginLoad(menu, save), "unbound revision allowed");
        Check(SessionData.m_loadingState == 99 && menu.m_errorDialog.Last.Contains("message="), "failure mutated loading state or no recoverable dialog");
        File.WriteAllText(save, "2014021800|*Exact map|Default|False\ncity revision one");
        string cache = Path.Combine(home, "CIM2MapCacheV1");
        foreach (string path in Directory.GetFiles(cache, "*.map")) File.AppendAllText(path, "tamper");
        Check(CIM2MapRecoveryV1.CheckSave(save) != null, "corrupt content accepted");
        CloudManager.instance.Maps.Add(Path.Combine(Path.Combine(home, "Maps"), "Exact map.map"), map);
        Check(CIM2MapRecoveryV1.CheckSave(save) == null, "native retry did not recover");
        CIM2MapRecoveryV1.Reset();
        File.AppendAllText(save, "cloud map test revision");
        int bindings = Directory.GetFiles(cache, "*.binding").Length;
        CloudManager.instance.MapCloud = true;
        Check(CIM2MapRecoveryV1.CheckSave(save) == null, "successful cloud map refused");
        CIM2MapRecoveryV1.Reset();
        Check(Directory.GetFiles(cache, "*.binding").Length == bindings, "segmented cloud map part registered as whole map");
        CloudManager.instance.MapCloud = false;
        CloudManager.instance.Maps.Clear();
        Check(CIM2MapRecoveryV1.CheckSave(save) != null, "unregistered segmented map recovered from incomplete transport");
        CloudManager.instance.Maps.Add(Path.Combine(Path.Combine(home, "Maps"), "Exact map.map"), map);
        int reads = CloudManager.instance.MapReads;
        File.WriteAllText(save, "2014021800|:999:missing|Default|True\nembedded terrain");
        Check(CIM2MapRecoveryV1.CheckSave(save) == null && CloudManager.instance.MapReads == reads, "embedded terrain requested external map");
        File.WriteAllText(save, "4294967295|*Exact map|Default|False\nunsupported future format");
        Check(CIM2MapRecoveryV1.CheckSave(save) != null, "unknown format accepted");
        File.WriteAllText(save, "2014021800|*Exact map|Default|False\ncity revision one");
        // A new save revision has no binding and must validate the native map.
        File.WriteAllText(save, "2014021800|*Exact map|Default|False\nunbound environment revision");
        File.WriteAllText(map, "2014021800||Wrong environment|True\nwrong version payload");
        Check(CIM2MapRecoveryV1.CheckSave(save) != null, "different environment accepted");
        File.WriteAllText(map, "2014021800||Default|True\nall terrain payload");
        CloudManager.instance.Maps.Add(":123:City: downtown", map);
        File.WriteAllText(save, "2014021800|:123:City: downtown|Default|False\ncolon in valid workshop title");
        Check(CIM2MapRecoveryV1.CheckSave(save) == null, "successful native workshop title with colon refused");
        CIM2MapRecoveryV1.Reset();
        Console.WriteLine("map runtime: cache priority, exact save/alias/content, offline recovery, segmented cloud rejection, corruption, retry, embedded terrain, version/environment, menu failure passed");
    }
}
