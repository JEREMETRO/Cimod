using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace CIM2.Bus
{
    public static class BusTimetableSync
    {
        const int Hello = unchecked((int)0xBA52D101);
        const int Receipt = unchecked((int)0xBA52D102);
        // Older peers reject otherwise valid timetable edits on an unfinished
        // line. Never let them join a lockstep session under the same revision.
        internal const int Protocol = 5;
        static readonly object Gate = new object();
        static readonly List<Session> Sessions = new List<Session>();
        static readonly string EmptyDigest=Convert.ToBase64String(new byte[32]);
        internal const int ChunkBytes=8192;

        sealed class Session
        {
            internal WeakReference City;
            internal WeakReference[] Members;
            internal bool[] Active, Sent;
            internal string[] Replies;
            internal int[] Heard,Previous;
            internal bool[] HasSuspended;
            internal int Roster;
            internal int Donor=-1,Outgoing,Attempt;
            internal string ExpectedDigest;
            internal byte[] Received;
            internal int ReceivedCount;
            internal bool TransferFinished,Verified;
            internal bool[] ReceiptSent;
            internal int[] Receipts;
            internal byte[] Saved, Digest = new byte[32];
            internal bool Ready;
            internal int Generation;
            internal long LoadedAt;
            internal Dictionary<uint,Dictionary<int,long>> LoadedFleet;
            internal readonly Dictionary<uint,int> Revisions = new Dictionary<uint,int>();
        }

        static Session Find(GameState state, bool create)
        {
            for (int i = Sessions.Count-1; i >= 0; --i)
            {
                object city = Sessions[i].City.Target;
                if (city == null) Sessions.RemoveAt(i);
                else if (Object.ReferenceEquals(city,state)) return Sessions[i];
            }
            if (!create || Object.ReferenceEquals(state,null)) return null;
            Session result = new Session();
            result.City = new WeakReference(state);
            Sessions.Add(result);
            return result;
        }

        internal static void Load(GameState state, byte[] bytes)
        {
            lock (Gate)
            {
                Session prior = Find(state,false);
                if (prior != null) Sessions.Remove(prior);
                Session s = Find(state,true);
                if (prior!=null) s.Generation=prior.Generation;
                s.Saved = bytes;
                s.LoadedAt = state.m_simulationTime.Ticks;
                if(bytes!=null) s.LoadedFleet=BusGameAdapter.CaptureLoadedFleet(state);
                if (bytes != null)
                    using (SHA256 hash = SHA256.Create()) s.Digest = hash.ComputeHash(bytes);
            }
        }

        internal static byte[] SavedWhileInactive(GameState state)
        {
            lock(Gate)
            {
                Session s=Find(state,false);
                return s!=null && !s.Ready ? s.Saved : null;
            }
        }

        static int RosterWord(PlayerBase[] players)
        {
            unchecked
            {
                int word=17;
                foreach(PlayerBase player in players)
                {
                    word=word*31+(Active(player)?1:0);
                    if(!Active(player) || player.m_playerData==null)continue;
                    string id=player.m_playerData.m_id ?? String.Empty;
                    word=word*31+id.Length;
                    foreach(char letter in id)word=word*31+letter;
                }
                return word;
            }
        }

        static bool Active(PlayerBase p)
        {
            // The native lockstep loop excludes kicked players. A temporary
            // disconnection is not a locally-authorized membership change.
            return !Object.ReferenceEquals(p,null) && !p.m_kicked && (p is LocalPlayer || p is RemotePlayer);
        }

        static bool SameRoster(Session s, PlayerBase[] players)
        {
            if (s.Members == null || s.Members.Length != players.Length) return false;
            for(int i=0; i<players.Length; ++i)
                if (s.Active[i] != Active(players[i]) || !Object.ReferenceEquals(s.Members[i].Target,players[i]))
                    return false;
            return true;
        }

        public static void BeginFrame(GameState state)
        {
            if (!BusGameAdapter.IsMultiplayer() || Object.ReferenceEquals(state,null) || state.m_players == null) return;
            lock(Gate)
            {
                Session s = Find(state,true);
                PlayerBase[] players = state.m_players;
                if (SameRoster(s,players)) return;
                if(s.Ready)
                {
                    s.Saved=BusGameAdapter.SuspendNetwork(state);
                    s.Digest=new byte[32];
                    if(s.Saved!=null)
                        using(SHA256 hash=SHA256.Create())s.Digest=hash.ComputeHash(s.Saved);
                    s.LoadedFleet=null;
                    s.LoadedAt=state.m_simulationTime.Ticks;
                }
                int[] previous=new int[players.Length];
                if(s.Members!=null)
                    for(int i=0;i<Math.Min(s.Members.Length,players.Length);i++)
                        if(Object.ReferenceEquals(s.Members[i].Target,players[i]))
                            previous[i]=Math.Max(s.Previous[i],s.Heard[i]);
                s.Previous=previous;
                s.Heard=new int[players.Length];
                s.HasSuspended=new bool[players.Length];
                s.Roster=RosterWord(players);
                s.Donor=-1;
                s.Outgoing=0;
                s.Attempt=0;
                s.Received=null;
                s.ReceivedCount=0;
                s.TransferFinished=false;
                s.Verified=false;
                s.ReceiptSent=new bool[players.Length];
                s.Receipts=new int[players.Length];
                s.Ready = false;
                s.Generation++;
                s.Revisions.Clear();
                s.Members = new WeakReference[players.Length];
                s.Active = new bool[players.Length];
                s.Sent = new bool[players.Length];
                s.Replies = new string[players.Length];
                for(int i=0; i<players.Length; ++i)
                {
                    s.Members[i] = new WeakReference(players[i]);
                    s.Active[i] = Active(players[i]);
                }
            }
        }

        static int Member(Session s, PlayerBase player)
        {
            if (s == null || s.Members == null) return -1;
            for (int i=0; i<s.Members.Length; ++i)
                if (s.Active[i] && Object.ReferenceEquals(s.Members[i].Target,player)) return i;
            return -1;
        }

        internal static ActionManager.PlayerActionGroup CreateHello(LocalPlayer player)
        {
            if (!BusGameAdapter.IsMultiplayer() || Object.ReferenceEquals(player,null)) return null;
            lock(Gate)
            {
                Session s = Find(player.m_gameState,false);
                int slot = Member(s,player);
                if (slot < 0) return null;
                if(s.TransferFinished)
                {
                    if(s.Ready || s.ReceiptSent[slot])return null;
                    var receipt=new ActionManager.PlayerActionGroup(player);
                    AddWord(receipt,Receipt);AddWord(receipt,Protocol);AddWord(receipt,s.Generation);
                    AddWord(receipt,s.Roster);AddWord(receipt,s.Verified ? 1 : 0);
                    AddWord(receipt,s.Attempt);
                    s.ReceiptSent[slot]=true;
                    return receipt;
                }
                if(s.Sent[slot])return null;
                var group = new ActionManager.PlayerActionGroup(player);
                AddWord(group,Hello);
                AddWord(group,Protocol);
                AddWord(group,s.Generation);
                AddWord(group,s.Roster);
                AddWord(group,BusGameAdapter.IsSuspended(s.Saved) ? 1 : 0);
                for (int i=0; i<s.Digest.Length; i+=4)
                    AddWord(group,s.Digest[i] | (s.Digest[i+1]<<8) | (s.Digest[i+2]<<16) | (s.Digest[i+3]<<24));
                s.Sent[slot]=true;
                return group;
            }
        }

        static void AddWord(ActionManager.PlayerActionGroup parent,int word)
        {
            var leaf = new ActionManager.PlayerActionGroup(parent.m_player);
            leaf.m_frameIndex = word;
            // AddAction sorts individual actions by frame. These are empty
            // children of a single scheduled group and carry ordered words.
            if(parent.m_lastAction==null) parent.m_firstAction=leaf;
            else parent.m_lastAction.m_nextAction=leaf;
            parent.m_lastAction=leaf;
        }

        public static void Announce(LocalPlayer player)
        {
            ActionManager.PlayerAction message = CreateHello(player);
            if(message==null && BusGameAdapter.IsMultiplayer() && !Object.ReferenceEquals(player,null))
                message=NextArchiveChunk(player);
            if (message != null) player.m_gameState.m_actionManager.AddAction(message);
        }

        static BusResumeChunkAction NextArchiveChunk(LocalPlayer player)
        {
            lock(Gate)
            {
                Session s=Find(player.m_gameState,false);
                if(s==null || s.Ready || s.Donor<0 || s.Donor!=Member(s,player) ||
                    s.Saved==null || s.Outgoing>=s.Saved.Length) return null;
                int count=Math.Min(ChunkBytes,s.Saved.Length-s.Outgoing);
                byte[] part=new byte[count];
                Buffer.BlockCopy(s.Saved,s.Outgoing,part,0,count);
                var action=new BusResumeChunkAction(player,s.Generation,s.Roster,s.Attempt,s.Saved.Length,s.Outgoing,part);
                s.Outgoing+=count;
                return action;
            }
        }

        public static void Observe(ActionManager.PlayerActionGroup group,GameState state)
        {
            if (!BusGameAdapter.IsMultiplayer() || group.m_firstAction == null) return;
            int code=group.m_firstAction.m_frameIndex;
            if(code!=Hello && code!=Receipt)return;
            var words = new int[code==Receipt ? 6 : 13];
            ActionManager.PlayerAction item = group.m_firstAction;
            for (int i=0; i<words.Length; ++i)
            {
                var leaf = item as ActionManager.PlayerActionGroup;
                if (leaf == null || leaf.GetType()!=typeof(ActionManager.PlayerActionGroup) ||
                    leaf.m_firstAction != null || leaf.m_lastAction != null) return;
                words[i] = leaf.m_frameIndex;
                if (i==words.Length-1 && leaf!=group.m_lastAction) return;
                item = leaf.m_nextAction;
            }
            if (item != null || words[1]!=Protocol || (words[4]!=0 && words[4]!=1)) return;
            if(code==Receipt){ObserveReceipt(state,group.m_player,words);return;}
            byte[] digest = new byte[32];
            for (int i=0; i<digest.Length; ++i) digest[i]=(byte)(words[5+i/4]>>(8*(i%4)));
            byte[] restore;
            long loadedAt;
            Dictionary<uint,Dictionary<int,long>> loadedFleet;
            lock(Gate)
            {
                Session s = Find(state,false);
                int slot = Member(s,group.m_player);
                if (slot<0 || s.Ready || s.Donor>=0 || s.Roster!=words[3] || words[2]<=s.Previous[slot] ||
                    s.Heard[slot]!=0) return;
                s.Heard[slot]=words[2];
                s.HasSuspended[slot]=words[4]==1;
                s.Replies[slot] = Convert.ToBase64String(digest);
                string first = null;
                bool agree = true;
                for (int i=0; i<s.Active.Length; ++i)
                {
                    if (!s.Active[i]) continue;
                    if (s.Replies[i]==null) return;
                    if (first==null) first=s.Replies[i];
                    else if (first!=s.Replies[i]) agree=false;
                }
                if(!agree)
                {
                    // A fresh patched peer may have no local copy of the
                    // suspended archive. Only share it if every nonempty
                    // response identifies that same suspended archive.
                    int donor=-1;
                    bool allSuspended=true;
                    for(int i=0;i<s.Active.Length;i++)
                    {
                        if(!s.Active[i] || s.Replies[i]==EmptyDigest) continue;
                        if(donor>=0 && s.Replies[i]!=s.Replies[donor]) return;
                        if(!s.HasSuspended[i]) allSuspended=false;
                        if(donor<0) donor=i;
                    }
                    if(donor>=0 && allSuspended)
                    {
                        s.Donor=donor; s.ExpectedDigest=s.Replies[donor];
                        return;
                    }
                }
                restore = agree ? s.Saved : null;
                loadedAt = s.LoadedAt;
                loadedFleet = s.LoadedFleet;
                s.LoadedFleet = null;
                s.Saved = null;
                s.Ready = true;
            }
            BusGameAdapter.ActivateNetwork(state,restore,loadedAt,loadedFleet);
        }

        internal static bool ReceiveChunk(GameState state,BusResumeChunkAction action,bool publish)
        {
            lock(Gate)
            {
                Session s=Find(state,false);
                if(s==null || s.Ready || s.Donor<0 || s.Donor!=Member(s,action.m_player) ||
                    action.Generation!=s.Heard[s.Donor] || action.Roster!=s.Roster || action.Attempt!=s.Attempt ||
                    action.Total<=0 || action.Total>SaveCarrier.MaximumPayloadBytes ||
                    action.Offset<0 || action.Offset>=action.Total || action.Offset%ChunkBytes!=0 || action.Part==null ||
                    action.Part.Length!=Math.Min(ChunkBytes,action.Total-action.Offset) ||
                    (s.Received!=null && s.Received.Length!=action.Total))return false;
                if(!publish)return true;
                if(s.TransferFinished || action.Offset!=s.ReceivedCount)return false;
                if(s.Received==null) s.Received=new byte[action.Total];
                Buffer.BlockCopy(action.Part,0,s.Received,action.Offset,action.Part.Length);
                s.ReceivedCount+=action.Part.Length;
                if(s.ReceivedCount!=action.Total)return true;
                using(SHA256 hash=SHA256.Create())
                    s.Verified=Convert.ToBase64String(hash.ComputeHash(s.Received))==s.ExpectedDigest &&
                        BusGameAdapter.IsSuspended(s.Received);
                s.TransferFinished=true;
                return true;
            }
        }

        static void ObserveReceipt(GameState state,PlayerBase sender,int[] words)
        {
            byte[] archive;
            lock(Gate)
            {
                Session s=Find(state,false);
                int slot=Member(s,sender);
                if(slot<0 || s.Ready || s.Donor<0 || !s.TransferFinished ||
                    s.Roster!=words[3] || s.Heard[slot]!=words[2] || s.Attempt!=words[5] || s.Receipts[slot]!=0) return;
                s.Receipts[slot]=words[4]==1 ? 1 : -1;
                bool unanimous=true;
                for(int i=0;i<s.Active.Length;i++)
                {
                    if(!s.Active[i])continue;
                    if(s.Receipts[i]==0)return;
                    if(s.Receipts[i]<0)unanimous=false;
                }
                if(!unanimous)
                {
                    // Retain the donor's original archive for mixed-mode saves
                    // even if a second transmission cannot be verified.
                    if(s.Attempt!=0)s.Donor=-1;
                    s.Attempt++;s.Outgoing=0;s.ReceivedCount=0;s.Received=null;
                    s.TransferFinished=false;s.Verified=false;
                    Array.Clear(s.Receipts,0,s.Receipts.Length);
                    Array.Clear(s.ReceiptSent,0,s.ReceiptSent.Length);
                    return;
                }
                archive=s.Received;
                s.Saved=null;
                s.Received=null;
                s.LoadedFleet=null;
                s.Donor=-1;
                s.Ready=true;
            }
            // Only the common frame containing the last verified receipt
            // publishes the restored plan on every peer.
            BusGameAdapter.ActivateNetwork(state,archive,state.m_simulationTime.Ticks,null);
        }

        public static bool Available(GameState state)
        {
            if (!BusGameAdapter.IsMultiplayer()) return true;
            lock(Gate)
            {
                Session s=Find(state,false);
                return s!=null && s.Ready;
            }
        }

        internal static int Revision(GameState state,uint lineId)
        {
            lock(Gate)
            {
                Session s=Find(state,false);
                int revision;
                return s!=null && s.Revisions.TryGetValue(lineId,out revision) ? revision : 0;
            }
        }

        internal static string Queue(LineData line,SavedLineSchedule draft,int expected)
        {
            GameState state=line.m_gameState;
            PlayerBase player=state.m_localPlayer;
            BusScheduleAction action;
            lock(Gate)
            {
                Session s=Find(state,false);
                if (s==null || !s.Ready || Member(s,player)<0) return "联机玩家尚未全部确认线路排班版本。";
                action=new BusScheduleAction(player,s.Generation,expected,draft);
            }
            if (!action.CheckAction(state)) return "线路、班表或所属公司已改变，请重新打开排班窗口。";
            state.m_actionManager.AddAction(action);
            return null;
        }

        internal static bool Accept(GameState state,BusScheduleAction action,SavedLineSchedule draft,bool publish)
        {
            if (Object.ReferenceEquals(state,null) || draft==null || draft.LegacyTripCount!=0 || Object.ReferenceEquals(action.m_player,null)) return false;
            lock(Gate)
            {
                Session s=Find(state,false);
                int slot=Member(s,action.m_player);
                if (s==null || !s.Ready || slot<0 || s.Heard[slot]!=action.Generation ||
                    action.Revision!=Revision(state,draft.LineId) || action.Revision==Int32.MaxValue) return false;
                LineData line=state.m_objectManager.GetObject(draft.LineId) as LineData;
                if (line==null || action.m_player.m_playerData==null ||
                    action.m_player.m_playerData.m_companyData!=line.m_owner ||
                    !BusGameAdapter.MatchesNetworkDraft(line,draft)) return false;
                if (!publish) return true;
                if (!BusGameAdapter.ApplyNetworkDraft(line,draft)) return false;
                s.Revisions[draft.LineId]=action.Revision+1;
                return true;
            }
        }
    }

    public sealed class BusResumeChunkAction : ActionManager.PlayerAction
    {
        internal int Generation,Roster,Attempt,Total,Offset;
        internal byte[] Part;
        public BusResumeChunkAction() {}
        internal BusResumeChunkAction(PlayerBase player,int generation,int roster,int attempt,int total,int offset,byte[] part):base(player)
        {Generation=generation;Roster=roster;Attempt=attempt;Total=total;Offset=offset;Part=part;}
        public override void Serialize(DataSerializer writer)
        {
            base.Serialize(writer);
            writer.WriteInt32(Generation);writer.WriteInt32(Roster);writer.WriteInt32(Attempt);writer.WriteInt32(Total);writer.WriteInt32(Offset);
            writer.WriteUInt16((uint)Part.Length);
            foreach(byte value in Part)writer.WriteUInt8(value);
        }
        public override void Deserialize(DataSerializer reader)
        {
            base.Deserialize(reader);
            Generation=reader.ReadInt32();Roster=reader.ReadInt32();Attempt=reader.ReadInt32();Total=reader.ReadInt32();Offset=reader.ReadInt32();
            int length=(int)reader.ReadUInt16();
            Part=length<=BusTimetableSync.ChunkBytes ? new byte[length] : null;
            for(int i=0;i<length;i++)
            {
                byte value=(byte)reader.ReadUInt8();
                if(Part!=null)Part[i]=value;
            }
        }
        public override bool CheckAction(GameState state){return BusTimetableSync.ReceiveChunk(state,this,false);}
        public override void ApplyAction(GameState state){BusTimetableSync.ReceiveChunk(state,this,true);}
    }

    // DataSerializer resolves this type by name inside Assembly-CSharp.
    // A group of ordinary empty native actions negotiates support first.
    public sealed class BusScheduleAction : ActionManager.PlayerAction
    {
        // DataSerializer.WriteByteArray reserves FF as its null high-length byte.
        const int MaximumNativeBytes=0xFEFFFF;
        internal int Generation, Revision;
        int protocol;
        byte[] payload;
        SavedLineSchedule draft;

        public BusScheduleAction() {}
        internal BusScheduleAction(PlayerBase player,int generation,int revision,SavedLineSchedule record) : base(player)
        {
            Generation=generation;
            Revision=revision;
            protocol=BusTimetableSync.Protocol;
            payload=TimetableSnapshot.Encode(new SavedLineSchedule[]{record});
            if(payload.Length>MaximumNativeBytes) throw new ArgumentException("班表超过原生联网动作的字节上限。");
            draft=record;
        }
        public override void Serialize(DataSerializer serializer)
        {
            base.Serialize(serializer);
            serializer.WriteInt32(protocol);
            serializer.WriteInt32(Generation);
            serializer.WriteInt32(Revision);
            serializer.WriteByteArray(payload);
        }
        public override void Deserialize(DataSerializer serializer)
        {
            base.Deserialize(serializer);
            protocol=serializer.ReadInt32();
            Generation=serializer.ReadInt32();
            Revision=serializer.ReadInt32();
            payload=serializer.ReadByteArray();
            draft=null;
            if(protocol!=BusTimetableSync.Protocol || payload==null) return;
            try
            {
                SavedLineSchedule[] records=TimetableSnapshot.Decode(payload);
                if(records.Length==1) draft=records[0];
            }
            catch(InvalidDataException) {}
            catch(IOException) {}
        }
        public override bool CheckAction(GameState state)
        {
            return protocol==BusTimetableSync.Protocol && BusTimetableSync.Accept(state,this,draft,false);
        }
        public override void ApplyAction(GameState state)
        {
            if(protocol==BusTimetableSync.Protocol) BusTimetableSync.Accept(state,this,draft,true);
        }
    }
}
