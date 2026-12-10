using System;
public class PlayerData {public int m_index;}
public class PlayerBase {public PlayerData m_playerData;public bool m_kicked,m_disconnected;}
public class ActionManager {public class PlayerAction {public PlayerBase m_player;public int m_frameIndex;} public void AddAction(PlayerAction action){} }
public class SaveGameAction:ActionManager.PlayerAction {public string m_filename;public SaveGameAction(string filename,PlayerBase player){} }
public class GameState {
 public bool m_gameStarted,m_saveRequested;
 public Threading.ActionThread m_loadingThread;
 public DialogWindow m_progressDialog;
 public int m_simulationSpeed;
 public DateTime m_simulationTime;
 public PlayerBase m_localPlayer;
 public PlayerBase[] m_players;
 public ActionManager m_actionManager;
 public string m_lastMapName,m_saveFileName;
 public string SaveToFile(string path){return null;}
}
public class DialogWindow {}
namespace Threading {public class ActionThread {}}
public static class SessionData {public static bool m_editorMode,m_multiPlayer;public static int m_loadingState;}
