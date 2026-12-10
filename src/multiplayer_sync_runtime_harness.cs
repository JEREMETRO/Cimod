using System;
using System.IO;
using System.Collections;
using System.Reflection;
namespace UnityEngine
{
    public enum RPCMode { Others }
    public static class Application { public static string persistentDataPath { get { return Path.Combine(Environment.CurrentDirectory, "profile"); } } }
    public class NetworkView
    {
        public static Queue Controls = new Queue();
        public void RPC(string name, RPCMode mode, object[] args) { Controls.Enqueue(args); }
    }
}

public static class SessionData { public static bool m_multiPlayer = true; public static string m_mapToLoad; }
public class PlayerData { public int m_index; }
public class PlayerBase
{
    public PlayerData m_playerData = new PlayerData(); public GameState m_gameState;
    public bool m_kicked, m_disconnected; public ActionManager.PlayerActionQueue m_actionQueue = new ActionManager.PlayerActionQueue();
    public ActionManager.PlayerActionQueue get_actionQueue() { return m_actionQueue; }
}
public class GameState
{
    public PlayerBase[] m_players; public PlayerBase m_localPlayer; public ActionManager m_actionManager;
    public TransportManager m_transportManager = new TransportManager(); public object[] m_companies;
    public int m_simulationSpeed = 3, m_currentFrame, m_updateCounter; public bool m_gameStarted = true;
    public object m_networkView; public string m_errorMessage;
}
public class TransportManager { public int m_lineCount; public object m_firstLine; }
public class ActionManager
{
    public GameState m_gameState; public int m_outputFrame; public object m_frameLock = new object();
    public void AddAction(PlayerAction a) { a.m_player.m_actionQueue.Items.Enqueue(a); }
    public class PlayerAction
    {
        public PlayerBase m_player; public int m_frameIndex; public PlayerAction m_nextAction;
        public virtual bool CheckAction(GameState g) { return true; }
        public virtual void PreApplyAction(GameState g) { }
        public virtual void ApplyAction(GameState g) { }
    }
    public class PlayerActionGroup : PlayerAction
    {
        public PlayerAction m_firstAction;
        public PlayerActionGroup(PlayerBase p) { m_player = p; }
        public override bool CheckAction(GameState g) { return m_firstAction == null || m_firstAction.CheckAction(g); }
        public override void ApplyAction(GameState g) { if (m_firstAction != null) m_firstAction.ApplyAction(g); }
    }
    public class PlayerActionQueue
    {
        public Queue Items = new Queue();
        public void PopFrame(int f, ref PlayerAction head, ref PlayerAction tail)
        {
            while (Items.Count > 0 && ((PlayerAction)Items.Peek()).m_frameIndex == f)
            {
                PlayerAction a = (PlayerAction)Items.Dequeue();
                if (head == null) head = a; else tail.m_nextAction = a; tail = a;
            }
        }
    }
}
public class Change : ActionManager.PlayerAction
{
    public bool Valid = true, NeedsReference, CreatesReference; public static bool Available; public static int Count;
    public override bool CheckAction(GameState g) { return Valid && (!NeedsReference || Available); }
    public override void ApplyAction(GameState g) { Count++; if (CreatesReference) Available = true; }
}
public static class SyncRuntimeHarness
{
    static Hashtable Wire = new Hashtable(); static int token;
    static bool ManualClock; static long ClockValue;
    public static long Clock() { return ManualClock ? ClockValue : System.Diagnostics.Stopwatch.GetTimestamp() / Math.Max(1, System.Diagnostics.Stopwatch.Frequency / 1000); }
    static BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static object Ctx() { return typeof(CIM2MultiplayerSync).GetField("Current", F).GetValue(null); }
    static object Get(object o, string n) { return o.GetType().GetField(n, F).GetValue(o); }
    static void Set(object o, string n, object v) { o.GetType().GetField(n, F).SetValue(o, v); }
    static void Need(bool b, string s) { if (!b) { Console.WriteLine("FAIL " + s); throw new Exception(s); } }
    static GameState UnmatchedState()
    {
        Wire.Clear();
        GameState s = new GameState(); s.m_actionManager = new ActionManager(); s.m_actionManager.m_gameState = s;
        s.m_networkView = new UnityEngine.NetworkView();
        s.m_players = new PlayerBase[] { new PlayerBase(), new PlayerBase() }; s.m_localPlayer = s.m_players[0];
        for (int i = 0; i < 2; i++) { s.m_players[i].m_gameState = s; s.m_players[i].m_playerData.m_index = i; }
        Change.Count = 0; Change.Available = false;
        return s;
    }
    static GameState State()
    {
        GameState s = UnmatchedState();
        Need(!CIM2MultiplayerSync.BeforeStep(s), "startup must wait for peer identity");
        Set(Ctx(), "Identity", "test-v1"); CIM2MultiplayerSync.OnControl(s, 1, 1, -1, "test-v1");
        Need(CIM2MultiplayerSync.BeforeStep(s), "matching peer must unlock startup");
        return s;
    }
    public static object Decode(Stream stream, object p)
    {
        byte[] b = new byte[4]; stream.Read(b, 0, 4); Change a = (Change)Wire[BitConverter.ToInt32(b, 0)];
        CIM2MultiplayerSync.Peek(a);
        // Resolve at decode time, just as native InsertStopAction does.
        Change d = new Change(); d.m_player = (PlayerBase)p; d.m_frameIndex = a.m_frameIndex;
        d.Valid = a.Valid && (!a.NeedsReference || Change.Available); d.CreatesReference = a.CreatesReference;
        return d;
    }
    static byte[] Raw(Change a) { int id = ++token; Wire[id] = a; return BitConverter.GetBytes(id); }
    static Change Action(GameState s, int peer) { Change a = new Change(); a.m_player = s.m_players[peer]; return a; }
    static void Sent(GameState s, Change a)
    { CIM2MultiplayerSync.TrackSent(Raw(a), a.m_player, a); s.m_actionManager.AddAction(a); }
    static void Confirm(GameState s)
    { CIM2MultiplayerSync.OnControl(s, 2, 1, (int)Get(Ctx(), "WaitingFrame"), (string)Get(Ctx(), "WaitingDigest")); }
    static void ClockCases()
    {
        ManualClock = true;
        foreach (long baseline in new long[] { -14981201L, 14981201L })
        {
            ClockValue = baseline; UnityEngine.NetworkView.Controls.Clear();
            GameState s = UnmatchedState();
            Need(!CIM2MultiplayerSync.BeforeStep(s), "new clock session must await peer");
            CIM2MultiplayerSync.Pump(s);
            Need(UnityEngine.NetworkView.Controls.Count == 1 && (int)((object[])UnityEngine.NetworkView.Controls.Peek())[0] == 1,
                 "first Pump must send hello at positive or actual Mono negative clock baseline=" + baseline);
            CIM2MultiplayerSync.Pump(s);
            Need(UnityEngine.NetworkView.Controls.Count == 1, "same-clock Pump cannot duplicate initial hello");
            ClockValue = baseline + 2000; CIM2MultiplayerSync.Pump(s);
            Need(UnityEngine.NetworkView.Controls.Count == 1, "hello retains existing strict two-second resend boundary");
            ClockValue = baseline + 2001; CIM2MultiplayerSync.Pump(s);
            Need(UnityEngine.NetworkView.Controls.Count == 2, "hello resend uses elapsed time across either clock origin");
            ClockValue = baseline + 30000;
            Need(!CIM2MultiplayerSync.BeforeStep(s) && Get(Ctx(), "Fault") == null, "handshake must retain 30-second allowance");
            ClockValue++;
            Need(!CIM2MultiplayerSync.BeforeStep(s) && ((string)Get(Ctx(), "Fault")).Contains("handshake_timeout"), "handshake timeout uses elapsed time at either clock origin");
            CIM2MultiplayerSync.Reset(s);
            ClockValue = baseline; s = State(); Sent(s, Action(s, 0)); CIM2MultiplayerSync.TryApplyFrame(s.m_actionManager);
            ClockValue = baseline + 30000;
            Need(!CIM2MultiplayerSync.BeforeStep(s) && Get(Ctx(), "Fault") == null, "receipt must retain 30-second allowance");
            ClockValue++;
            Need(!CIM2MultiplayerSync.BeforeStep(s) && ((string)Get(Ctx(), "Fault")).Contains("receipt_timeout"), "receipt timeout uses elapsed time at either clock origin");
            CIM2MultiplayerSync.Reset(s);
            Console.WriteLine("PASS hello first send/resend and 30-second handshake/receipt boundaries baseline=" + baseline);
        }
        ManualClock = false; UnityEngine.NetworkView.Controls.Clear();
    }
    public static void Main()
    {
        ClockCases();
        GameState s = State();
        Change insert = Action(s, 1); insert.NeedsReference = true;
        Need(CIM2MultiplayerSync.Receive(s.m_players[1], 0, 0, Raw(insert)), "remote packet handled");
        Need(!Change.Available && Change.Count == 0, "receive must not apply anything");
        Change create = Action(s, 0); create.CreatesReference = true; Sent(s, create);
        Need(CIM2MultiplayerSync.TryApplyFrame(s.m_actionManager), "MP apply intercepted");
        Need(Change.Count == 2, "late reference must resolve after preceding player's creation");
        Need(s.m_actionManager.m_outputFrame == 1, "successful output frame advances once");
        Need(!CIM2MultiplayerSync.BeforeStep(s), "wait for peer receipt before next step");
        Need(CIM2MultiplayerSync.ContinueStep(s), "normal receipt wait must finish the current simulation step");
        Confirm(s); Need(CIM2MultiplayerSync.BeforeStep(s), "matching receipt resumes");
        Need(((Hashtable)Get(Ctx(), "Packets")).Count == 0 && ((Hashtable)Get(Ctx(), "Sent")).Count == 0, "successful packets released");
        CIM2MultiplayerSync.Reset(s);
        Console.WriteLine("PASS deferred references, player order, receipt barrier, cleanup");

        s = State(); Change bad = Action(s, 0); bad.Valid = false; Sent(s, bad);
        Change later = Action(s, 1); Sent(s, later);
        CIM2MultiplayerSync.TryApplyFrame(s.m_actionManager);
        Need(Change.Count == 0 && s.m_actionManager.m_outputFrame == 0, "failed group cannot be discarded/advance output");
        Need(s.m_simulationSpeed == 0 && !CIM2MultiplayerSync.ContinueStep(s), "fault stops the current simulation step");
        s.m_simulationSpeed = 3; Need(!CIM2MultiplayerSync.BeforeStep(s) && s.m_simulationSpeed == 0, "speed button cannot clear fault latch");
        Need(((Hashtable)Get(Ctx(), "Packets")).Count == 0, "fault releases payloads"); CIM2MultiplayerSync.Reset(s);
        Console.WriteLine("PASS fail-stop, no silent discard, resume blocked");

        s = State(); Sent(s, Action(s, 0)); CIM2MultiplayerSync.TryApplyFrame(s.m_actionManager);
        CIM2MultiplayerSync.OnControl(s, 2, 1, 0, "wrong");
        Need(!CIM2MultiplayerSync.ContinueStep(s) && s.m_simulationSpeed == 0, "mismatched peer topology must stop");
        Need(((string)Get(Ctx(), "Fault")).Contains("mismatch"), "diagnostic reason retained"); CIM2MultiplayerSync.Reset(s);
        Console.WriteLine("PASS peer digest mismatch");

        s = State(); CIM2MultiplayerSync.OnControl(s, 3, 1, 44, "remote validation failed");
        Need(!CIM2MultiplayerSync.ContinueStep(s), "peer fault broadcasts pause"); CIM2MultiplayerSync.Reset(s);
        s = State(); s.m_players[1].m_disconnected = true;
        Need(!CIM2MultiplayerSync.BeforeStep(s), "disconnect fail-stops"); CIM2MultiplayerSync.Reset(s);
        s = State(); CIM2MultiplayerSync.Receive(s.m_players[1], 0, 0, Raw(Action(s, 1)));
        Need(((Hashtable)Get(Ctx(), "Packets")).Count == 1, "deferred packet retained before kick");
        s.m_players[1].m_disconnected = true; s.m_players[1].m_kicked = true;
        CIM2MultiplayerSync.OnControl(s, 1, 1, -1, "obsolete-kicked-peer-hello");
        CIM2MultiplayerSync.OnControl(s, 3, 1, -1, "obsolete-kicked-peer-fault");
        Need(CIM2MultiplayerSync.BeforeStep(s), "intentionally kicked peer is excluded consistently");
        Need(((Hashtable)Get(Ctx(), "Packets")).Count == 0, "kicked peer payload released without waiting for scene exit");
        CIM2MultiplayerSync.Receive(s.m_players[1], 0, 0, Raw(Action(s, 1)));
        Need(((Hashtable)Get(Ctx(), "Packets")).Count == 0, "late kicked peer packets ignored");
        CIM2MultiplayerSync.Pump(s); Need(CIM2MultiplayerSync.ContinueStep(s), "no RPC required when all remote peers intentionally kicked");
        CIM2MultiplayerSync.Reset(s);
        s = State(); CIM2MultiplayerSync.Receive(s.m_players[1], 0, 0, new byte[0]);
        Need(!CIM2MultiplayerSync.ContinueStep(s), "bad packet cannot fall through and be ignored"); CIM2MultiplayerSync.Reset(s);
        Console.WriteLine("PASS peer fault, disconnect, malformed packet");

        s = State(); CIM2MultiplayerSync.OnControl(s, 2, 1, 0, "peer-had-an-action");
        CIM2MultiplayerSync.TryApplyFrame(s.m_actionManager);
        Need(!CIM2MultiplayerSync.ContinueStep(s), "early receipt cannot be ignored when local frame is empty"); CIM2MultiplayerSync.Reset(s);
        s = State(); CIM2MultiplayerSync.TryApplyFrame(s.m_actionManager);
        CIM2MultiplayerSync.OnControl(s, 2, 1, 0, "peer-had-an-action");
        Need(!CIM2MultiplayerSync.ContinueStep(s), "late receipt detects already completed empty local frame"); CIM2MultiplayerSync.Reset(s);
        s = State(); CIM2MultiplayerSync.OnControl(s, 2, 1, 0, "peer-had-an-action");
        ((Hashtable)Get(Ctx(), "ReceiptTimes"))["0:1"] = 1L;
        Need(!CIM2MultiplayerSync.BeforeStep(s), "missing action cannot block unnoticed after peer receipt");
        Need(!CIM2MultiplayerSync.ContinueFrame(s.m_actionManager), "fault cancels a native frame wait"); CIM2MultiplayerSync.Reset(s);
        s = State(); s.m_updateCounter = -1;
        Need(!CIM2MultiplayerSync.ContinueFrame(s.m_actionManager), "shutdown cancels a native frame wait"); CIM2MultiplayerSync.Reset(s);
        s = State(); SessionData.m_multiPlayer = false; // Menu teardown may clear session first.
        CIM2MultiplayerSync.BeginShutdown(s); CIM2MultiplayerSync.Reset(s);
        s.m_updateCounter = 0; // Native Monitor.Wait wake can overwrite -1.
        Need(!CIM2MultiplayerSync.ContinueFrame(s.m_actionManager) && s.m_updateCounter == -1, "shutdown tombstone survives native counter overwrite and Reset");
        Need(Ctx() == null, "late shutdown worker must not recreate a map context");
        Need(!CIM2MultiplayerSync.BeforeStep(s) && Ctx() == null, "closing state cannot begin another step");
        SessionData.m_multiPlayer = true;
        Console.WriteLine("PASS empty-frame divergence, missing action timeout and wait cancellation");

        s = State(); Set(Ctx(), "Started", 1L); ((Hashtable)Get(Ctx(), "Hello")).Clear();
        Need(!CIM2MultiplayerSync.BeforeStep(s) && ((string)Get(Ctx(), "Fault")).Contains("handshake_timeout"), "unpatched/missing peer rejected"); CIM2MultiplayerSync.Reset(s);
        s = State(); Sent(s, Action(s, 0)); CIM2MultiplayerSync.TryApplyFrame(s.m_actionManager); Set(Ctx(), "WaitingSince", 1L);
        Need(!CIM2MultiplayerSync.BeforeStep(s) && ((string)Get(Ctx(), "Fault")).Contains("receipt_timeout"), "missing receipt timeout"); CIM2MultiplayerSync.Reset(s);
        s = State(); CIM2MultiplayerSync.OnControl(s, 1, 1, -1, "different-version");
        Need(!CIM2MultiplayerSync.ContinueStep(s), "different patch/version must reject");
        CIM2MultiplayerSync.Pump(s);
        Need(s.m_errorMessage != null && s.m_errorMessage.Contains("多人操作同步异常"), "fault must reach native error dialog flow");
        string log = (string)Get(Ctx(), "Path");
        Need(File.Exists(log) && File.ReadAllText(log).Contains("peer_version_or_initial_state_mismatch"), "fault evidence must be on disk");
        Need(UnityEngine.NetworkView.Controls.Count > 0, "fault sent using native RPC surface");
        CIM2MultiplayerSync.Reset(s);
        Console.WriteLine("PASS native dialog message, fault broadcast and diagnostic file");
        s = State(); SessionData.m_multiPlayer = false;
        Need(CIM2MultiplayerSync.BeforeStep(s) && !CIM2MultiplayerSync.TryApplyFrame(s.m_actionManager), "singleplayer retains original execution");
        Need(!CIM2MultiplayerSync.Receive(s.m_players[1], 0, 0, new byte[0]), "singleplayer native receive");
        Console.WriteLine("PASS protocol timeouts and singleplayer fallback");
        SessionData.m_multiPlayer = true; s = State();
        Need(CIM2MultiplayerSync.AutosaveStatus(s, -1) == 1, "autosave can queue after matching handshake");
        Need(CIM2MultiplayerSync.AutosaveStatus(s, 0) == 0, "autosave cannot use an unconfirmed frame");
        Sent(s, Action(s, 0)); CIM2MultiplayerSync.TryApplyFrame(s.m_actionManager);
        Need(CIM2MultiplayerSync.AutosaveStatus(s, -1) == 0 && CIM2MultiplayerSync.AutosaveStatus(s, 0) == 0, "autosave waits for specific action receipt");
        CIM2MultiplayerSync.OnControl(s, 2, 1, 0, (string)Get(Ctx(), "WaitingDigest"));
        Need(CIM2MultiplayerSync.AutosaveStatus(s, 0) == 1, "confirmed action frame permits autosave");
        s.m_players[1].m_kicked = true; s.m_players[1].m_disconnected = true;
        Need(CIM2MultiplayerSync.AutosaveStatus(s, 0) == 1 && CIM2MultiplayerSync.AutosaveStatus(s, -1) == 1, "kicked peer is excluded from continued-session autosave admission");
        s.m_players[1].m_kicked = false;
        s.m_players[1].m_disconnected = true;
        Need(CIM2MultiplayerSync.AutosaveStatus(s, 0) == -1, "disconnect forbids snapshot even after prior confirmation");
        s.m_players[1].m_disconnected = false; CIM2MultiplayerSync.BeginShutdown(s);
        Need(CIM2MultiplayerSync.AutosaveStatus(s, 0) == -1, "shutdown forbids autosave"); CIM2MultiplayerSync.Reset(s);
        s = State(); CIM2MultiplayerSync.OnControl(s, 1, 1, -1, "wrong");
        Need(CIM2MultiplayerSync.AutosaveStatus(s, 0) == -1, "sync fault forbids autosave"); CIM2MultiplayerSync.Reset(s);
        Console.WriteLine("PASS optional autosave handshake, receipt, disconnect, fault and close admission");
    }
}
