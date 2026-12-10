using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Globalization;

// Merged into Assembly-CSharp. Uses only .NET 2 APIs; no helper DLL is deployed.
public static partial class CIM2MapRecoveryV1 {
    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static object readyStream;
    private static string readyAlias;
    private const long MaxMapBytes = 512L * 1024 * 1024;

    private static Type GameType(string name) {
        Type found = typeof(CIM2MapRecoveryV1).Assembly.GetType(name, false);
        return found != null ? found : Type.GetType(name + ", UnityEngine", true);
    }
    private static object Field(object value, string name) { return value.GetType().GetField(name, Flags).GetValue(value); }
    private static string AppPath(string name) {
        Type t = GameType("UnityEngine.Application");
        PropertyInfo property = t.GetProperty(name, Flags);
        return (string)(property != null ? property.GetValue(null, null) : t.GetField(name, Flags).GetValue(null));
    }
    private static object Cloud() {
        Type t = GameType("CloudManager").BaseType;
        PropertyInfo property = t.GetProperty("instance", Flags);
        if (property != null) return property.GetValue(null, null);
        return t.GetField("instance", Flags).GetValue(null);
    }
    private static object Read(string path) {
        object cached = ReadCachedWorkshop(path, 0);
        if (cached != null) return cached;
        object manager = Cloud();
        return manager.GetType().GetMethod("ReadFile", Flags, null, new Type[] { typeof(string), typeof(int) }, null).Invoke(manager, new object[] { path, 0 });
    }
    private static void Close(object stream) { if (stream != null) ((Stream)stream).Close(); }
    private static object Meta(object stream) {
        MethodInfo found = null;
        foreach (MethodInfo m in GameType("DataSerializer").GetMethods(Flags)) {
            ParameterInfo[] p = m.GetParameters();
            if (m.Name == "Deserialize" && p.Length == 4 && p[0].ParameterType == typeof(Stream) && p[1].ParameterType == typeof(bool) && p[2].ParameterType == typeof(int)) found = m;
        }
        object result = found.Invoke(null, new object[] { stream, true, 4096, null });
        if (result == null || result.GetType().FullName != "GameState+SerializableMetaData") throw new InvalidDataException("Invalid map/save metadata");
        return result;
    }
    private static uint Version(object meta) {
        uint version = (uint)Field(meta, "m_dataFormatVersion");
        uint maximum = (uint)GameType("GameState").GetField("FILE_VERSION", Flags).GetValue(null);
        if (version < 2012100300U || version > maximum) throw new InvalidDataException("Unsupported map/save format");
        return version;
    }
    private static string Environment(object meta) {
        string environment = (string)Field(meta, "m_environment");
        return String.IsNullOrEmpty(environment) ? "Default" : environment;
    }
    private static string MapPath(string alias) {
        if (String.IsNullOrEmpty(alias) || alias.IndexOf('\n') >= 0 || alias.IndexOf('\r') >= 0) throw new InvalidDataException("Missing map identity");
        if (alias.StartsWith(":")) {
            int separator = alias.IndexOf(':', 1); ulong id;
            string number = separator < 0 ? alias.Substring(1) : alias.Substring(1, separator - 1);
            if (!UInt64.TryParse(number, out id) || id == 0) throw new InvalidDataException("Invalid workshop identity");
            return alias;
        }
        string name = alias.StartsWith("*") ? alias.Substring(1) : alias;
        if (name.Length == 0 || name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || name.IndexOf(':') >= 0 || name.IndexOf('\0') >= 0 || name == "." || name == "..") throw new InvalidDataException("Invalid map identity");
        return alias.StartsWith("*") ? Path.Combine(Path.Combine(AppPath("persistentDataPath"), "Maps"), name + ".map")
                                      : Path.Combine(Path.Combine(AppPath("dataPath"), "Data/Maps"), name + ".map");
    }
    private static string Hex(byte[] bytes) { return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant(); }
    private static string Hash(string path) {
        using (Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (SHA256 hash = SHA256.Create()) return Hex(hash.ComputeHash(stream));
    }
    private static bool Digest(string text) {
        if (text == null || text.Length != 64) return false;
        foreach (char c in text) if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
        return true;
    }
    private static string Home() { return Path.Combine(AppPath("persistentDataPath"), "CIM2MapCacheV1"); }
    private static object OpenLocal(string path) {
        return Activator.CreateInstance(GameType("CloudStream"), new object[] { path, false, false, false });
    }
    private static void ValidateMap(object map, object save) {
        object meta = Meta(map); Version(meta);
        if (!(bool)Field(meta, "m_hasTerrainData") || Environment(meta) != Environment(save)) throw new InvalidDataException("Missing terrain or different map environment");
    }
    public static void Reset() {
        object old = readyStream; readyStream = null; readyAlias = null;
        try { Close(old); } catch { }
    }
    // The binding is immutable save bytes + exact original reference + map bytes.
    // It never infers identity from a title, filename, or UGC directory number.
    private static string Pin(object stream, string saveHash, string alias, uint saveVersion) {
        // Remote Steam Cloud reads expose one -partN stream at a time.
        // That backing stream is not a complete map transport.
        if ((bool)Field(stream, "m_cloud")) throw new InvalidDataException("Segmented cloud map is not cacheable");
        Stream raw = (Stream)Field(stream, "m_stream");
        if (!raw.CanSeek || raw.Length <= 0 || raw.Length > MaxMapBytes) throw new InvalidDataException("Map transport is not a complete bounded seekable file");
        string home = Home(); Directory.CreateDirectory(home);
        string temporary = Path.Combine(home, Guid.NewGuid().ToString("N") + ".tmp");
        long position = raw.Position;
        try {
            raw.Position = 0;
            using (Stream output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                byte[] buffer = new byte[32768]; int count;
                while ((count = raw.Read(buffer, 0, buffer.Length)) != 0) output.Write(buffer, 0, count);
            }
            string digest = Hash(temporary), target = Path.Combine(home, digest + ".map");
            if (File.Exists(target) && Hash(target) != digest) File.Delete(target);
            if (!File.Exists(target)) File.Move(temporary, target);
            string binding = Path.Combine(home, saveHash + ".binding");
            string record = "CIM2MapCacheV1\n" + saveHash + "\n" + alias + "\n" + digest + "\n" + new FileInfo(target).Length.ToString(CultureInfo.InvariantCulture) + "\n" + saveVersion.ToString(CultureInfo.InvariantCulture) + "\n";
            string staged = Path.Combine(home, Guid.NewGuid().ToString("N") + ".tmp");
            try { File.WriteAllText(staged, record); if (File.Exists(binding)) File.Delete(binding); File.Move(staged, binding); }
            finally { if (File.Exists(staged)) File.Delete(staged); }
            return target;
        } finally { raw.Position = position; if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static string Cached(string saveHash, string alias, uint saveVersion) {
        string binding = Path.Combine(Home(), saveHash + ".binding");
        if (!File.Exists(binding) || new FileInfo(binding).Length > 4096) return null;
        string[] lines = File.ReadAllLines(binding); long size; uint version;
        if (lines.Length != 6 || lines[0] != "CIM2MapCacheV1" || lines[1] != saveHash || lines[2] != alias || !Digest(lines[3]) || !Int64.TryParse(lines[4], out size) || size <= 0 || size > MaxMapBytes || !UInt32.TryParse(lines[5], out version) || version != saveVersion) return null;
        string map = Path.Combine(Home(), lines[3] + ".map");
        if (!File.Exists(map) || new FileInfo(map).Length != size || Hash(map) != lines[3]) return null;
        return map;
    }
    public static string CheckSave(string filename) {
        Reset(); lastCacheProblem = null; object stream = null, native = null, validation = null;
        try {
            stream = Read(filename); if (stream == null) throw new FileNotFoundException("Save is unavailable");
            object save = Meta(stream); uint version = Version(save);
            if ((bool)Field(save, "m_hasTerrainData") || version < 2012102200U) return null;
            string saveHash = null;
            // Bind the bytes actually returned by native reading, rather than
            // a potentially older local file alongside a newer cloud save.
            if (!(bool)Field(stream, "m_cloud") && File.Exists(filename)) {
                Stream raw = (Stream)Field(stream, "m_stream");
                if (raw.CanSeek) {
                    long position = raw.Position;
                    try { raw.Position = 0; using (SHA256 hash = SHA256.Create()) saveHash = Hex(hash.ComputeHash(raw)); }
                    finally { raw.Position = position; }
                    if (saveHash != Hash(filename)) saveHash = null;
                }
            }
            string alias = (string)Field(save, "m_originalMapName"), path = MapPath(alias);
            // A binding identifies the original terrain for these exact save
            // bytes. Reuse its locked, validated content before asking the
            // native loader to read or copy the same local map again.
            string bound = !alias.StartsWith(":") && saveHash != null ? Cached(saveHash, alias, version) : null;
            if (bound != null) {
                readyStream = OpenLocal(bound);
                validation = OpenLocal(bound); ValidateMap(validation, save);
                if (Hash(bound) != Path.GetFileNameWithoutExtension(bound)) throw new InvalidDataException("Map changed during preflight");
                readyAlias = alias;
                return null;
            }
            native = Read(path);
            if (native != null) {
                ValidateMap(native, save);
                // If caching is unavailable, keep the confirmed native stream
                // opened at the start for the later fallback; native success
                // must not depend on write access to the cache directory.
                string copy = null;
                try { if (saveHash != null) copy = Pin(native, saveHash, alias, version); } catch { }
                if (copy != null) {
                    readyStream = OpenLocal(copy);
                } else {
                    Close(native); native = null; readyStream = Read(path);
                    if (readyStream == null) throw new IOException("Map became unavailable before loading");
                }
            } else {
                // Workshop identity is now persisted from successful SDK
                // details/download callbacks. A legacy per-save binding must
                // never override an online-confirmed version change.
                if (alias.StartsWith(":")) throw new FileNotFoundException("No verified current workshop content");
                if (saveHash == null) throw new IOException("No exact complete local save binding");
                string copy = Cached(saveHash, alias, version);
                if (copy == null) throw new FileNotFoundException("No verified map for this exact save");
                // Open before validation/hash checks, then hold the read-only
                // handle across the scene transition; FileShare.Read blocks
                // replacing the terrain between preflight and actual loading.
                readyStream = OpenLocal(copy);
                validation = OpenLocal(copy); ValidateMap(validation, save);
                if (Hash(copy) != Path.GetFileNameWithoutExtension(copy)) throw new InvalidDataException("Map changed during preflight");
            }
            readyAlias = alias;
            return null;
        } catch (Exception) {
            Reset();
            return "无法加载：缺少此存档的正确原地图，或地图无法验证。\n\n" +
                (String.IsNullOrEmpty(lastCacheProblem) ? "" : lastCacheProblem + "\n\n") +
                "请恢复原地图/创意工坊订阅后重试。";
        } finally { try { Close(validation); } catch { } try { Close(native); } catch { } try { Close(stream); } catch { } }
    }
    public static object Fallback(object native, string alias) {
        if (native != null) { Reset(); return native; }
        if (alias != readyAlias || readyStream == null) return null;
        object result = readyStream; readyStream = null; readyAlias = null;
        return result;
    }
    private static void DialogVector(object target, string property, float x, float y) {
        PropertyInfo member = target.GetType().GetProperty(property, Flags);
        object old = member.GetValue(target, null);
        float z = (float)old.GetType().GetField("z", Flags).GetValue(old);
        member.SetValue(target, Activator.CreateInstance(member.PropertyType, new object[] { x, y, z }), null);
    }
    private static object DialogTransform(object component) {
        return component.GetType().GetProperty("transform", Flags).GetValue(component, null);
    }
    private static void LayoutMapDialog(object dialog) {
        // Resize this instance only; other native error dialogs keep their layout.
        object background = Field(dialog, "m_background");
        DialogVector(DialogTransform(background), "localScale", 600f, 300f);
        object collider = dialog.GetType().GetProperty("collider", Flags).GetValue(dialog, null);
        DialogVector(collider, "size", 580f, 280f);
        object text = Field(dialog, "m_textLabel"), title = Field(dialog, "m_titleLabel");
        text.GetType().GetProperty("lineWidth", Flags).SetValue(text, 540, null);
        text.GetType().GetProperty("multiLine", Flags).SetValue(text, true, null);
        DialogVector(DialogTransform(text), "localPosition", -270f, 80f);
        title.GetType().GetProperty("lineWidth", Flags).SetValue(title, 520, null);
        DialogVector(DialogTransform(title), "localPosition", 0f, 119f);
        object root = DialogTransform(dialog);
        MethodInfo find = root.GetType().GetMethod("Find", Flags, null, new Type[] { typeof(string) }, null);
        DialogVector(find.Invoke(root, new object[] { "Close Button" }), "localPosition", 278f, 128f);
        DialogVector(find.Invoke(root, new object[] { "OK Button" }), "localPosition", 0f, -120f);
        dialog.GetType().GetMethod("CheckBounds", Flags).Invoke(dialog, null);
    }
    public static bool BeginLoad(object menu, string filename) {
        string error = CheckSave(filename);
        if (error == null) return true;
        try {
            object prefab = Field(menu, "m_errorDialog");
            object receiver = menu.GetType().GetProperty("gameObject", Flags).GetValue(menu, null);
            foreach (MethodInfo m in prefab.GetType().GetMethods(Flags)) {
                ParameterInfo[] p = m.GetParameters();
                if (m.Name == "CreateInstance" && p.Length == 2 && p[1].ParameterType == typeof(string)) {
                    object dialog = m.Invoke(prefab, new object[] { receiver, "message=" + error });
                    try { LayoutMapDialog(dialog); } catch { /* Keep native OK available even if layout differs. */ }
                    break;
                }
            }
        } catch { }
        return false;
    }
}
