using System;
using System.IO;
using System.Text;
using System.Collections;
using System.Reflection;
using System.Threading;
using System.Diagnostics;
using System.Security.Cryptography;

// Original action bytes stay authoritative. No changes to saved data or action type IDs.
public static class CIM2MultiplayerSync
{
    public const int PatchVersion = 1;
    const int Protocol = 1;
    const long TimeoutMs = 30000;
    static readonly object GlobalLock = new object();
    static readonly Hashtable Members = new Hashtable();
    static readonly LocalDataStoreSlot PreviewSlot = Thread.AllocateDataSlot();
    static readonly LocalDataStoreSlot DecodeSlot = Thread.AllocateDataSlot();
    static Context Current;
    static WeakReference ClosingState;
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    sealed class Context
    {
        internal object State;
        internal readonly object Gate = new object();
        internal readonly Hashtable Packets = new Hashtable();
        internal readonly Hashtable Sent = new Hashtable();
        internal readonly Hashtable Hello = new Hashtable();
        internal readonly Hashtable Receipts = new Hashtable();
        internal readonly Hashtable ReceiptTimes = new Hashtable();
        internal readonly Hashtable PrunedPeers = new Hashtable();
        internal readonly Queue Outgoing = new Queue();
        internal readonly Queue Logs = new Queue();
        internal int Local = -1, WaitingFrame = -1, LastConfirmed = -1;
        internal long Started, WaitingSince, LastHello;
        internal string Identity, WaitingDigest, Fault, Path;
        internal bool Announced, FaultSent, HelloSent;
        internal long Sequence, DroppedLogs;
    }
    sealed class Packet
    {
        internal byte[] Bytes;
        internal object Player;
        internal string Hash, Type;
        internal int Frame;
    }
    sealed class Preview { internal int Frame; internal string Type; internal bool Seen; }
    sealed class PreviewComplete : Exception { }
    sealed class DecodeContext { internal Context Context; internal int Frame, Player; }
    sealed class Control
    {
        internal int Kind, Player, Frame;
        internal string Payload;
        internal Control(int kind, int player, int frame, string payload)
        { Kind = kind; Player = player; Frame = frame; Payload = payload; }
    }

    // Replaced with direct original game calls by the installer.
    public static byte[] Uncompress(byte[] data) { throw new NotSupportedException("CIM2 Uncompress bridge"); }
    public static object Deserialize(Stream stream, object player) { throw new NotSupportedException("CIM2 Deserialize bridge"); }

    static long Now() { return Stopwatch.GetTimestamp() / Math.Max(1, Stopwatch.Frequency / 1000); }
    static FieldInfo Field(Type type, string name)
    {
        lock (Members)
        {
            Hashtable fields = Members[type] as Hashtable;
            if (fields == null) { fields = new Hashtable(); Members[type] = fields; }
            FieldInfo f = fields[name] as FieldInfo;
            if (f != null) return f;
            for (Type t = type; t != null; t = t.BaseType)
            {
                f = t.GetField(name, Flags | BindingFlags.DeclaredOnly);
                if (f != null) { fields[name] = f; return f; }
            }
        }
        throw new MissingFieldException(type.FullName, name);
    }
    static object Get(object obj, string name) { return Field(obj.GetType(), name).GetValue(obj); }
    static void Set(object obj, string name, object value) { Field(obj.GetType(), name).SetValue(obj, value); }
    static object Call(object obj, string name, params object[] args)
    {
        Type type = obj.GetType();
        string key = type.AssemblyQualifiedName + ":m:" + name + ":" + args.Length;
        MethodInfo method;
        lock (Members)
        {
            method = Members[key] as MethodInfo;
            if (method == null)
            {
                foreach (MethodInfo m in type.GetMethods(Flags))
                    if (m.Name == name && m.GetParameters().Length == args.Length)
                    {
                        if (method != null) throw new AmbiguousMatchException(name);
                        method = m;
                    }
                if (method == null) throw new MissingMethodException(type.FullName, name);
                Members[key] = method;
            }
        }
        try { return method.Invoke(obj, args); }
        catch (TargetInvocationException e) { throw e.InnerException ?? e; }
    }
    static Array Players(object state) { return (Array)Get(state, "m_players"); }
    static int Index(object player) { return (int)Get(Get(player, "m_playerData"), "m_index"); }
    static bool Multi(object state)
    {
        if (state == null) return false;
        Type session = state.GetType().Assembly.GetType("SessionData");
        if (session == null || !(bool)Field(session, "m_multiPlayer").GetValue(null)) return false;
        Array players = Players(state);
        return players != null && players.Length > 1;
    }
    static Context Use(object state)
    {
        lock (GlobalLock)
        {
            if (ClosingState != null && Object.ReferenceEquals(ClosingState.Target, state)) return null;
            if (Current == null || !Object.ReferenceEquals(Current.State, state))
            {
                Current = new Context(); Current.State = state;
                object local = Get(state, "m_localPlayer");
                if (local != null) Current.Local = Index(local);
            }
            else if (Current.Local < 0)
            {
                object local = Get(state, "m_localPlayer");
                if (local != null) Current.Local = Index(local);
            }
            return Current;
        }
    }
    static bool IsClosing(object state)
    {
        lock (GlobalLock) return ClosingState != null && Object.ReferenceEquals(ClosingState.Target, state);
    }
    public static void BeginShutdown(object state)
    {
        lock (GlobalLock)
        {
            if ((Current == null || !Object.ReferenceEquals(Current.State, state)) && !Multi(state)) return;
            ClosingState = new WeakReference(state);
        }
    }
    static string Hash(byte[] bytes)
    {
        using (SHA256 hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }
    static string HashText(string value) { return Hash(Encoding.UTF8.GetBytes(value)); }
    static string HashFile(string path)
    {
        using (Stream stream = File.OpenRead(path))
        using (SHA256 hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }
    static string Escape(string value)
    {
        if (value == null) return "";
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }
    static void Log(Context c, string kind, int frame, int player, string detail)
    {
        lock (c.Gate)
        {
            // Diagnostic buffering is bounded independently of the gameplay packet queue.
            if (c.Logs.Count >= 4096) { c.Logs.Dequeue(); c.DroppedLogs++; }
            c.Logs.Enqueue("{\"seq\":" + (++c.Sequence) + ",\"event\":\"" + kind + "\",\"frame\":" + frame +
                ",\"player\":" + player + ",\"detail\":\"" + Escape(detail) + "\"}");
        }
    }
    static void Fail(Context c, int frame, string reason)
    {
        lock (c.Gate)
        {
            if (c.Fault != null) return;
            c.Fault = "frame=" + frame + " " + reason;
            Set(c.State, "m_simulationSpeed", 0);
            Log(c, "fault", frame, c.Local, c.Fault);
            if (!c.FaultSent)
            {
                c.FaultSent = true;
                c.Outgoing.Enqueue(new Control(3, c.Local, frame, c.Fault));
            }
            // No more actions can run in this session. Release large retained payloads.
            c.Packets.Clear(); c.Sent.Clear();
        }
    }
    public static void Peek(object action)
    {
        Preview p = Thread.GetData(PreviewSlot) as Preview;
        if (p == null) return;
        p.Frame = (int)Get(action, "m_frameIndex"); p.Type = action.GetType().FullName; p.Seen = true;
        throw new PreviewComplete();
    }
    public static bool Receive(object player, int type, int frame, byte[] compressed)
    {
        object state = Get(player, "m_gameState");
        if (IsClosing(state)) return true;
        if (!Multi(state)) return false;
        Context c = Use(state);
        if (c == null) return true;
        if ((bool)Get(player, "m_kicked")) return true;
        if (type == 1) return false; // Native empty-frame handling has no object references.
        if (type != 0) { Fail(c, frame, "unknown_packet_type=" + type); return true; }
        try
        {
            lock (c.Gate) if (c.Fault != null) return true;
            byte[] raw = Uncompress(compressed);
            Preview preview = new Preview();
            object previous = Thread.GetData(PreviewSlot);
            Thread.SetData(PreviewSlot, preview);
            try { using (MemoryStream stream = new MemoryStream(raw, false)) Deserialize(stream, player); }
            catch (PreviewComplete) { }
            finally { Thread.SetData(PreviewSlot, previous); }
            if (!preview.Seen || preview.Frame < 0) throw new InvalidDataException("Missing action frame header");
            if (preview.Frame < (int)Get(Get(state, "m_actionManager"), "m_outputFrame"))
                throw new InvalidDataException("Received action for an already completed frame");
            Packet packet = new Packet(); packet.Bytes = raw; packet.Player = player;
            packet.Frame = preview.Frame; packet.Type = preview.Type; packet.Hash = Hash(raw);
            Type group = state.GetType().Assembly.GetType("ActionManager+PlayerActionGroup", true);
            object wrapper = Activator.CreateInstance(group, Flags, null, new object[] { player }, null);
            Set(wrapper, "m_frameIndex", packet.Frame);
            lock (c.Gate)
            {
                if (c.Fault != null) return true;
                c.Packets[wrapper] = packet;
            }
            Log(c, "received", packet.Frame, Index(player), packet.Type + " sha256=" + packet.Hash + " bytes=" + raw.Length);
            Call(Get(state, "m_actionManager"), "AddAction", wrapper);
        }
        catch (Exception e) { Fail(c, frame, "receive " + e.GetType().Name + ": " + e.Message); }
        return true;
    }
    public static void TrackSent(byte[] raw, object player, object action)
    {
        object state = Get(player, "m_gameState");
        if (IsClosing(state)) return;
        if (!Multi(state)) return;
        Context c = Use(state);
        if (c == null) return;
        string digest = Hash(raw);
        lock (c.Gate) if (c.Fault == null) c.Sent[action] = digest;
        Log(c, "sent", (int)Get(action, "m_frameIndex"), Index(player), action.GetType().FullName + " sha256=" + digest + " bytes=" + raw.Length);
    }
    public static void RecordLookup(object result, object manager, uint id)
    {
        DecodeContext d = Thread.GetData(DecodeSlot) as DecodeContext;
        if (d == null) return;
        Log(d.Context, "reference", d.Frame, d.Player, "id=" + id + " actual=" + (result == null ? "null" : result.GetType().FullName));
    }
    static bool HasActions(object action)
    {
        if (action.GetType().FullName == "ActionManager+PlayerActionGroup") return Get(action, "m_firstAction") != null;
        return true;
    }
    public static bool TryApplyFrame(object manager)
    {
        object state = Get(manager, "m_gameState");
        if (IsClosing(state)) return true;
        if (!Multi(state)) return false;
        Context c = Use(state);
        if (c == null) return true;
        int frame = (int)Get(manager, "m_outputFrame");
        try
        {
            lock (c.Gate) if (c.Fault != null) return true;
            object head = null, tail = null;
            lock (Get(manager, "m_frameLock"))
            {
                if (frame >= 0)
                    foreach (object player in Players(state))
                        if (!(bool)Get(player, "m_kicked"))
                        {
                            object queue = Call(player, "get_actionQueue");
                            object[] args = new object[] { frame, head, tail };
                            Call(queue, "PopFrame", args); head = args[1]; tail = args[2];
                        }
            }
            bool nonempty = false;
            StringBuilder inputs = new StringBuilder();
            for (object action = head; action != null; )
            {
                object next = Get(action, "m_nextAction");
                Set(action, "m_nextAction", null);
                Packet packet;
                string digest;
                lock (c.Gate) { packet = c.Packets[action] as Packet; digest = c.Sent[action] as string; }
                object actual = action;
                if (packet != null)
                {
                    DecodeContext d = new DecodeContext(); d.Context = c; d.Frame = frame; d.Player = Index(packet.Player);
                    object previous = Thread.GetData(DecodeSlot); Thread.SetData(DecodeSlot, d);
                    try { using (MemoryStream stream = new MemoryStream(packet.Bytes, false)) actual = Deserialize(stream, packet.Player); }
                    finally { Thread.SetData(DecodeSlot, previous); }
                    if (actual == null || (int)Get(actual, "m_frameIndex") != frame)
                        throw new InvalidDataException("Decoded action frame differs from queued frame");
                    digest = packet.Hash;
                    // The queue owns outer linkage; reject hidden extra outer actions rather than lose them.
                    if (Get(actual, "m_nextAction") != null) throw new InvalidDataException("Unexpected outer action chain in packet");
                }
                if (packet == null && !HasActions(actual))
                {
                    action = next;
                    continue;
                }
                if (HasActions(actual))
                {
                    nonempty = true;
                    if (digest == null) throw new InvalidDataException("Local action was not recorded before execution");
                    inputs.Append(Index(Get(actual, "m_player"))).Append(':').Append(digest).Append(';');
                }
                Log(c, "checking", frame, Index(Get(actual, "m_player")), actual.GetType().FullName);
                if (!(bool)Call(actual, "CheckAction", state))
                {
                    Fail(c, frame, "CheckAction rejected " + actual.GetType().FullName + " player=" + Index(Get(actual, "m_player")));
                    return true;
                }
                lock (c.Gate) if (c.Fault != null) return true;
                Call(actual, "PreApplyAction", state);
                Call(actual, "ApplyAction", state);
                Log(c, "applied", frame, Index(Get(actual, "m_player")), actual.GetType().FullName + " sha256=" + digest);
                lock (c.Gate) { c.Packets.Remove(action); c.Sent.Remove(action); }
                action = next;
            }
            if (nonempty)
            {
                string topology = Topology(state);
                string receipt = HashText(inputs.ToString()) + ":" + topology;
                lock (c.Gate)
                {
                    if (c.Fault != null) return true;
                    if (c.WaitingFrame >= 0) throw new InvalidOperationException("Previous action frame is not confirmed");
                    c.WaitingFrame = frame; c.WaitingDigest = receipt; c.WaitingSince = Now();
                    c.Outgoing.Enqueue(new Control(2, c.Local, frame, receipt));
                    Log(c, "receipt_local", frame, c.Local, receipt);
                    Compare(c);
                }
            }
            else
            {
                lock (c.Gate)
                    foreach (object peer in Players(state))
                        if (Index(peer) != c.Local && !(bool)Get(peer, "m_kicked") && c.Receipts.ContainsKey(frame + ":" + Index(peer)))
                        { Fail(c, frame, "peer_executed_actions_but_local_frame_was_empty player=" + Index(peer)); return true; }
            }
            lock (c.Gate) if (c.Fault != null) return true;
            lock (Get(manager, "m_frameLock")) Set(manager, "m_outputFrame", frame + 1);
        }
        catch (Exception e) { Fail(c, frame, "apply " + e.GetType().Name + ": " + e.Message); }
        return true;
    }
    static string Topology(object state)
    {
        object tm = Get(state, "m_transportManager");
        StringBuilder b = new StringBuilder();
        b.Append(Get(tm, "m_lineCount")).Append('|');
        Hashtable visited = new Hashtable();
        for (object line = Get(tm, "m_firstLine"); line != null; line = Get(line, "m_nextLine"))
        {
            if (visited.ContainsKey(line)) throw new InvalidDataException("Line linked list cycle");
            visited[line] = true;
            Atom(b, Get(line, "m_objectID")); Atom(b, Get(line, "m_number")); Atom(b, Get(line, "m_name"));
            Atom(b, Get(line, "m_active")); Atom(b, Get(line, "m_disabled"));
            object type = Get(line, "m_type"); Atom(b, type == null ? null : Get(type, "m_id"));
            object owner = Get(line, "m_owner");
            Array companies = Get(state, "m_companies") as Array;
            int ownerIndex = -1;
            if (companies != null) for (int i = 0; i < companies.Length; i++) if (Object.ReferenceEquals(companies.GetValue(i), owner)) ownerIndex = i;
            Atom(b, ownerIndex);
            Array stops = Get(line, "m_stops") as Array;
            Atom(b, stops == null ? -1 : stops.Length);
            if (stops != null) foreach (object entry in stops)
            {
                object stop = entry == null ? null : Get(entry, "m_stop");
                Atom(b, stop == null ? null : Get(stop, "m_objectID"));
            }
            Array tables = Get(line, "m_timeTables") as Array;
            Atom(b, tables == null ? -1 : tables.Length);
            if (tables != null) foreach (object table in tables)
            {
                Atom(b, table == null ? null : "table");
                if (table == null) continue;
                foreach (string n in new string[] { "m_activeDays", "m_startTime", "m_endTime", "m_interval", "m_preferSize", "m_trainConfiguration" }) Atom(b, Get(table, n));
                Array rows = Get(table, "m_rows") as Array;
                Atom(b, rows == null ? -1 : rows.Length);
                if (rows != null) foreach (object row in rows) Atom(b, Get(row, "m_departure"));
            }
        }
        return HashText(b.ToString());
    }
    static void Atom(StringBuilder b, object value)
    {
        string text = value == null ? "" : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
        b.Append(text.Length).Append(':').Append(text).Append(';');
    }
    static void Compare(Context c)
    {
        if (c.WaitingFrame < 0 || c.Fault != null) return;
        bool all = true;
        foreach (object peer in Players(c.State))
        {
            int index = Index(peer);
            if (index == c.Local || (bool)Get(peer, "m_kicked")) continue;
            string key = c.WaitingFrame + ":" + index;
            string digest = c.Receipts[key] as string;
            if (digest == null) { all = false; continue; }
            if (digest != c.WaitingDigest) { Fail(c, c.WaitingFrame, "peer_receipt_mismatch player=" + index + " local=" + c.WaitingDigest + " peer=" + digest); return; }
        }
        if (all)
        {
            c.LastConfirmed = c.WaitingFrame;
            foreach (object peer in Players(c.State))
            {
                string key = c.WaitingFrame + ":" + Index(peer);
                c.Receipts.Remove(key); c.ReceiptTimes.Remove(key);
            }
            Log(c, "frame_confirmed", c.WaitingFrame, c.Local, c.WaitingDigest);
            c.WaitingFrame = -1; c.WaitingDigest = null;
        }
    }
    static bool Ready(Context c)
    {
        if (c.Identity == null) return false;
        foreach (object peer in Players(c.State))
            if (Index(peer) != c.Local && !(bool)Get(peer, "m_kicked") && c.Hello[Index(peer)] == null) return false;
        return true;
    }
    static void PruneKicked(Context c, object peer)
    {
        if (c.PrunedPeers.ContainsKey(peer)) return;
        c.PrunedPeers[peer] = true;
        ArrayList remove = new ArrayList();
        foreach (DictionaryEntry entry in c.Packets)
            if (Object.ReferenceEquals(((Packet)entry.Value).Player, peer)) remove.Add(entry.Key);
        foreach (object key in remove) c.Packets.Remove(key);
        remove.Clear();
        string suffix = ":" + Index(peer);
        foreach (DictionaryEntry entry in c.Receipts) if (((string)entry.Key).EndsWith(suffix)) remove.Add(entry.Key);
        foreach (object key in remove) { c.Receipts.Remove(key); c.ReceiptTimes.Remove(key); }
        c.Hello.Remove(Index(peer));
        Log(c, "peer_kicked", (int)Get(c.State, "m_currentFrame"), Index(peer), "released deferred packets and receipts");
    }
    public static bool BeforeStep(object state)
    {
        if (IsClosing(state)) { Set(state, "m_updateCounter", -1); return false; }
        if (!Multi(state)) return true;
        Context c = Use(state);
        if (c == null) { Set(state, "m_updateCounter", -1); return false; }
        bool allowed;
        lock (c.Gate)
        {
            if (!(bool)Get(state, "m_gameStarted")) return true;
            if (c.Started == 0) c.Started = Now();
            foreach (object peer in Players(state))
                if (Index(peer) != c.Local)
                {
                    if ((bool)Get(peer, "m_kicked")) PruneKicked(c, peer);
                    else if ((bool)Get(peer, "m_disconnected")) Fail(c, (int)Get(state, "m_currentFrame"), "peer_disconnected player=" + Index(peer));
                }
            Compare(c);
            CheckPendingReceipts(c);
            if (c.Fault == null && (!Ready(c) || c.WaitingFrame >= 0))
            {
                long since = c.WaitingFrame >= 0 ? c.WaitingSince : c.Started;
                if (Now() - since > TimeoutMs) Fail(c, c.WaitingFrame, c.WaitingFrame >= 0 ? "peer_receipt_timeout" : "peer_handshake_timeout: both peers must enable this patch");
            }
            allowed = c.Fault == null && Ready(c) && c.WaitingFrame < 0;
            if (c.Fault != null) Set(state, "m_simulationSpeed", 0);
        }
        if (!allowed) Thread.Sleep(1);
        return allowed;
    }
    public static bool ContinueStep(object state)
    {
        if (IsClosing(state)) return false;
        if (!Multi(state)) return true;
        Context c = Use(state);
        if (c == null) return false;
        lock (c.Gate) return c.Fault == null;
    }
    // Nonblocking admission for the optional autosave component. No locks are
    // retained across native save I/O or Unity calls. A negative frame asks
    // whether a new request may be queued; concrete frames require a receipt.
    public static int AutosaveStatus(object state, int frame)
    {
        if (IsClosing(state)) return -1;
        if (!Multi(state)) return 1;
        Context c = Use(state);
        if (c == null) return -1;
        lock (c.Gate)
        {
            if (c.Fault != null) return -1;
            foreach (object peer in Players(state))
            {
                if ((bool)Get(peer, "m_kicked")) continue;
                if ((bool)Get(peer, "m_disconnected")) return -1;
            }
            if (!Ready(c)) return 0;
            if (frame < 0) return c.WaitingFrame < 0 ? 1 : 0;
            return c.LastConfirmed >= frame ? 1 : 0;
        }
    }
    public static bool ContinueFrame(object manager)
    {
        object state = Get(manager, "m_gameState");
        if (IsClosing(state)) { Set(state, "m_updateCounter", -1); return false; }
        if (!Multi(state)) return true;
        Context c = Use(state);
        if (c == null) { Set(state, "m_updateCounter", -1); return false; }
        lock (c.Gate) return c.Fault == null && (int)Get(state, "m_updateCounter") >= 0;
    }
    static void CheckPendingReceipts(Context c)
    {
        if (c.Fault != null) return;
        int output = (int)Get(Get(c.State, "m_actionManager"), "m_outputFrame");
        foreach (DictionaryEntry entry in c.Receipts)
        {
            string key = (string)entry.Key;
            int frame = Int32.Parse(key.Substring(0, key.LastIndexOf(':')), System.Globalization.CultureInfo.InvariantCulture);
            if (frame == c.WaitingFrame || frame <= c.LastConfirmed) continue;
            if (frame < output) { Fail(c, frame, "peer_executed_actions_but_local_frame_was_empty " + key); return; }
            if (Now() - (long)c.ReceiptTimes[key] > TimeoutMs)
            { Fail(c, frame, "peer_receipt_without_local_frame_timeout " + key); return; }
        }
    }
    static string Identity(Context c)
    {
        string dll = HashFile(c.State.GetType().Assembly.Location);
        Type session = c.State.GetType().Assembly.GetType("SessionData");
        string map = Field(session, "m_mapToLoad").GetValue(null) as string;
        string save = !String.IsNullOrEmpty(map) && File.Exists(map) ? HashFile(map) : "unavailable";
        return Protocol + "|" + dll + "|" + save + "|" + Topology(c.State);
    }
    static object KnownPeer(Context c, int index)
    {
        foreach (object peer in Players(c.State)) if (Index(peer) == index && index != c.Local) return peer;
        return null;
    }
    public static void OnControl(object state, int kind, int player, int frame, string payload)
    {
        if (IsClosing(state)) return;
        if (!Multi(state)) return;
        Context c = Use(state);
        if (c == null) return;
        try
        {
            lock (c.Gate)
            {
                object peer = KnownPeer(c, player);
                if (peer == null) { Fail(c, frame, "control_unknown_player=" + player); return; }
                // Reliable RPCs already in flight can arrive after the native kick.
                if ((bool)Get(peer, "m_kicked")) return;
                if (payload == null || payload.Length > 8192) { Fail(c, frame, "invalid_control_payload"); return; }
                Log(c, "control_received_" + kind, frame, player, payload);
                if (kind == 1)
                {
                    c.Hello[player] = payload;
                    if (c.Identity != null && payload != c.Identity) Fail(c, frame, "peer_version_or_initial_state_mismatch player=" + player);
                }
                else if (kind == 2)
                {
                    if (frame <= c.LastConfirmed) return;
                    string key = frame + ":" + player;
                    string previous = c.Receipts[key] as string;
                    if (previous != null && previous != payload) { Fail(c, frame, "peer_changed_receipt player=" + player); return; }
                    if (c.Receipts.Count > 256) { Fail(c, frame, "unexpected_receipt_backlog"); return; }
                    c.Receipts[key] = payload;
                    if (!c.ReceiptTimes.ContainsKey(key)) c.ReceiptTimes[key] = Now();
                    Compare(c); CheckPendingReceipts(c);
                }
                else if (kind == 3) Fail(c, frame, "peer_fault player=" + player + " " + payload);
                else Fail(c, frame, "unknown_control_kind=" + kind);
            }
        }
        catch (Exception e) { Fail(c, frame, "control " + e.GetType().Name + ": " + e.Message); }
    }
    static void Send(Context c, Control message)
    {
        bool remote = false;
        foreach (object peer in Players(c.State)) if (Index(peer) != c.Local && !(bool)Get(peer, "m_kicked")) remote = true;
        if (!remote) return;
        object view = Get(c.State, "m_networkView");
        if (view == null) throw new InvalidOperationException("Missing multiplayer NetworkView");
        Type mode = view.GetType().Assembly.GetType("UnityEngine.RPCMode", true);
        MethodInfo rpc = view.GetType().GetMethod("RPC", new Type[] { typeof(string), mode, typeof(object[]) });
        if (rpc == null) throw new MissingMethodException("NetworkView.RPC");
        rpc.Invoke(view, new object[] { "CIM2SyncControl", Enum.Parse(mode, "Others"), new object[] { message.Kind, message.Player, message.Frame, message.Payload } });
        Log(c, "control_sent_" + message.Kind, message.Frame, c.Local, message.Payload);
    }
    static void Flush(Context c)
    {
        if (c.Path == null)
        {
            Type application = c.State.GetType().Assembly.GetType("UnityEngine.Application");
            if (application == null) foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            { application = a.GetType("UnityEngine.Application"); if (application != null) break; }
            if (application == null) throw new TypeLoadException("UnityEngine.Application");
            string profile = (string)application.GetProperty("persistentDataPath", Flags).GetValue(null, null);
            string dir = System.IO.Path.Combine(profile, "SyncDiagnostics"); Directory.CreateDirectory(dir);
            c.Path = System.IO.Path.Combine(dir, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-p" + Process.GetCurrentProcess().Id + "-peer" + c.Local + ".jsonl");
        }
        StringBuilder text = new StringBuilder();
        lock (c.Gate)
        {
            if (c.DroppedLogs != 0) { text.Append("{\"event\":\"diagnostic_buffer_overflow\",\"dropped\":").Append(c.DroppedLogs).Append("}\n"); c.DroppedLogs = 0; }
            while (c.Logs.Count != 0) text.Append((string)c.Logs.Dequeue()).Append('\n');
        }
        if (text.Length != 0) File.AppendAllText(c.Path, text.ToString(), Encoding.UTF8);
    }
    public static void Pump(object state)
    {
        if (IsClosing(state)) return;
        if (!Multi(state)) return;
        Context c = Use(state);
        if (c == null) return;
        try
        {
            lock (c.Gate)
            {
                if ((bool)Get(state, "m_gameStarted") && c.Identity == null)
                {
                    c.Identity = Identity(c);
                    Log(c, "session", (int)Get(state, "m_currentFrame"), c.Local, c.Identity);
                    foreach (DictionaryEntry entry in c.Hello) if ((string)entry.Value != c.Identity) Fail(c, -1, "peer_version_or_initial_state_mismatch player=" + entry.Key);
                }
                CheckPendingReceipts(c);
                // Mono's monotonic timestamp may have a negative origin.
                // The first hello must not depend on an absolute sentinel.
                if (c.Identity != null && c.Fault == null && (!c.HelloSent || Now() - c.LastHello > 2000))
                {
                    c.HelloSent = true; c.LastHello = Now(); c.Outgoing.Enqueue(new Control(1, c.Local, -1, c.Identity));
                }
            }
            // Unity network calls and dialog creation run only on the Unity main thread.
            while (true)
            {
                Control message;
                lock (c.Gate) { if (c.Outgoing.Count == 0) break; message = (Control)c.Outgoing.Dequeue(); }
                try { Send(c, message); }
                catch (Exception e) { Fail(c, message.Frame, "control_send " + e.GetType().Name + ": " + e.Message); break; }
            }
            Flush(c);
        }
        catch (Exception e) { Fail(c, -1, "diagnostics " + e.GetType().Name + ": " + e.Message); }
        lock (c.Gate)
        {
            if (c.Fault != null)
            {
                Set(state, "m_simulationSpeed", 0);
                if (!c.Announced)
                {
                    c.Announced = true;
                    Set(state, "m_errorMessage", "多人操作同步异常，游戏已暂停。\n" + c.Fault +
                        "\n请双方重新载入同一份存档；关闭此窗口不会恢复模拟。\n双端诊断日志：" + (c.Path ?? "SyncDiagnostics（日志写入失败）"));
                }
            }
        }
    }
    public static void Reset(object state)
    {
        Context c;
        lock (GlobalLock)
        {
            c = Current;
            if (c == null || !Object.ReferenceEquals(c.State, state)) return;
            Current = null;
        }
        lock (c.Gate) { c.Packets.Clear(); c.Sent.Clear(); c.Receipts.Clear(); c.ReceiptTimes.Clear(); c.Hello.Clear(); c.PrunedPeers.Clear(); c.Outgoing.Clear(); }
        try { Log(c, "session_end", -1, c.Local, c.Fault ?? "clean"); Flush(c); } catch { }
    }
}
