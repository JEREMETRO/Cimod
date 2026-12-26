using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
#if ORIGINAL_RECEIVER
public static class OriginalHelloReceiver
{
    static int Main(string[] args)
    {
        try
        {
            var receiver=(RemotePlayer)FormatterServices.GetUninitializedObject(typeof(RemotePlayer));
            using(var stream=File.OpenRead(args[0]))
            {
                var action=(ActionManager.PlayerActionGroup)DataSerializer.Deserialize(stream,true,128,receiver);
                if(!action.CheckAction(null)) return 1;
                action.PreApplyAction(null);
                action.ApplyAction(null);
            }
            System.Console.WriteLine("PASS unmodified game serializer and native Check/PreApply/Apply accept the version probe as an inert action group");
            return 0;
        }
        catch(Exception error){System.Console.Error.WriteLine(error);return 1;}
    }
}
#else
using CIM2.Bus;

public static class BusTimetableSyncHarness
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
    const long Minute=TimeSpan.TicksPerMinute;
    static bool nativeTransport=true;
    static T Blank<T>() where T:class { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }
    static void Assert(bool condition,string name){ if(!condition) throw new Exception(name); }
    static object Call(Type t,string name,params object[] args)
    { return t.GetMethod(name,BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args); }
    static void Set(object instance,string field,object value)
    { instance.GetType().GetField(field,Hidden).SetValue(instance,value); }
    sealed class City
    {
        public GameState State=Blank<GameState>();
        public LineData Line=Blank<LineData>();
        public CompanyData Owner=Blank<CompanyData>();
        public PlayerBase[] Players;
        public City(int local) : this(local, "bus") { }
        public City(int local,string transportMode)
        {
            State.m_simulationTime=new DateTime(2026,12,1,6,0,0);
            Players=new PlayerBase[2];
            for(int i=0;i<2;++i)
            {
                Players[i]=i==local ? (PlayerBase)Blank<LocalPlayer>() : Blank<RemotePlayer>();
                Players[i].m_gameState=State;
                Players[i].m_playerData=Blank<PlayerData>();
                Players[i].m_playerData.m_name="Player "+i;
                Players[i].m_playerData.m_index=i;
                Players[i].m_playerData.m_companyData=Owner;
            }
            State.m_localPlayer=Players[local];
            State.m_players=Players;
            State.m_objectManager=Blank<ObjectManager>();
            Set(State.m_objectManager,"m_objects",new Dictionary<uint,ObjectData>{{123,Line}});
            State.m_actionManager=Blank<ActionManager>();
            Set(State.m_actionManager,"m_frameLock",new object());
            Set(State.m_actionManager,"m_gameState",State);
            Set(State,"m_playerDataBufferLock",new object());
            State.m_transportManager=Blank<TransportManager>();
            State.m_transportManager.m_firstLine=Line;
            Line.m_owner=Owner;Line.m_objectID=123;Line.m_gameState=State;Line.m_complete=true;
            Line.m_type=Blank<VehicleTypeObject>(); Line.m_type.m_id=transportMode;
            Line.m_stops=new LineData.Stop[4];
            for(int i=0;i<4;++i)
            {
                ObjectData stop;
                if(i%2==0)
                {
                    DepotData garage=Blank<DepotData>();
                    DepotObject prefab=Blank<DepotObject>();prefab.m_type=Line.m_type;
                    garage.m_prefabObject=prefab;stop=garage;
                    if(i==0)Line.m_depot=garage;
                }
                else
                {
                    StopData station=Blank<StopData>();
                    station.m_prefabObject=Blank<StopObject>();
                    stop=station;
                }
                stop.m_owner=Owner;stop.m_gameState=State;stop.m_objectID=(uint)(100+i);
                Line.m_stops[i]=new LineData.Stop();Line.m_stops[i].m_stop=(IStopData)stop;
            }
            Line.m_timeTables=new LineData.TimeTable[0];
            BusTimetableSync.BeginFrame(State);
        }
        public ActionManager.PlayerActionGroup Hello()
        {
            BusTimetableSync.Announce((LocalPlayer)State.m_localPlayer);
            ActionManager.PlayerAction first=null,last=null;
            State.m_localPlayer.actionQueue.PopFrame(0,ref first,ref last);
            Assert(first==last&&first!=null,"announced one native action");
            return (ActionManager.PlayerActionGroup)first;
        }
    }

    static ActionManager.PlayerAction Send(ActionManager.PlayerAction action,PlayerBase receiver)
    {
        byte[] raw;
        using(var stream=new MemoryStream())
        {
            DataSerializer.Serialize(stream,true,128,GameState.FILE_VERSION,action.m_player,action);
            raw=stream.ToArray();
        }
        var group=action as ActionManager.PlayerActionGroup;
        if(group!=null && group.m_firstAction!=null && group.m_firstAction.m_frameIndex==unchecked((int)0xBA52D101))
            File.WriteAllBytes("old-hello.bin",raw);
        if(nativeTransport)
        {
            try { typeof(LocalPlayer).GetMethod("SendAction",Hidden).Invoke(action.m_player,new object[]{action}); }
            catch(TargetInvocationException ex)
            {
                if(!(ex.InnerException is FileLoadException) || Environment.GetEnvironmentVariable("CIM2_REQUIRE_GAME_TRANSPORT")=="1") throw;
                nativeTransport=false;
                System.Console.WriteLine("CLR denied the game's signed Ionic library in this sandbox; testing the original DataSerializer wire bytes directly");
            }
        }
        if(!nativeTransport)
        {
            using(var stream=new MemoryStream(raw))
                return (ActionManager.PlayerAction)DataSerializer.Deserialize(stream,true,128,receiver);
        }
        var buffered=typeof(GameState).GetField("m_lastBufferedData",Hidden).GetValue(action.m_player.m_gameState);
        byte[] packet=(byte[])buffered.GetType().GetField("m_data",Hidden).GetValue(buffered);
        receiver.DataAvailable(0,0,packet);
        Assert(String.IsNullOrEmpty(receiver.m_gameState.m_errorMessage),"native remote receiver: "+receiver.m_gameState.m_errorMessage);
        ActionManager.PlayerAction first=null,last=null;
        receiver.actionQueue.PopFrame(action.m_frameIndex,ref first,ref last);
        Assert(first!=null && first==last,"remote queued exactly one native frame action");
        return first;
    }

    static void Handshake(City left,City right)
    {
        ActionManager.PlayerActionGroup a=left.Hello(),b=right.Hello();
        var receivedA=(ActionManager.PlayerActionGroup)Send(a,right.Players[0]);
        var receivedB=(ActionManager.PlayerActionGroup)Send(b,left.Players[1]);
        Assert(a.CheckAction(left.State)&&receivedA.CheckAction(right.State),"old native group is a valid no-op");
        a.ApplyAction(left.State);receivedA.ApplyAction(right.State);
        Assert(!BusTimetableSync.Available(left.State)&&!BusTimetableSync.Available(right.State),
               "an unpatched or absent peer keeps both worlds on native behavior");
        receivedB.ApplyAction(left.State);b.ApplyAction(right.State);
        Assert(BusTimetableSync.Available(left.State)&&BusTimetableSync.Available(right.State),"common frame enables both peers");
    }

    static SavedLineSchedule Draft(int downMinute,int upMinute)
    { return Draft(downMinute,upMinute,"bus",0); }

    static SavedLineSchedule Draft(int downMinute,int upMinute,string transportMode,uint configuration)
    {
        DaySchedule[] down=new DaySchedule[7],up=new DaySchedule[7];
        for(int d=0;d<7;++d)
        {
            ServicePeriod first=ServicePeriod.Single(downMinute*Minute);
            if(configuration!=0) first=first.WithVehiclePreference(4,configuration);
            down[d]=new DaySchedule(Direction.Down,d,new ServicePeriod[]{first});
            up[d]=new DaySchedule(Direction.Up,d,new ServicePeriod[]{ServicePeriod.Single(upMinute*Minute)});
        }
        return new SavedLineSchedule(123,100,102,2,new uint[]{100,101,102,103},false,down,up,null,
            -1,-1,-1,-1,-1,-1,-1,-1,new int[0],new long[0],transportMode);
    }

    static BusScheduleAction Submit(City city,SavedLineSchedule draft,int revision)
    {
        string error=(string)Call(typeof(BusTimetableSync),"Queue",city.Line,draft,revision);
        Assert(error==null,error);
        ActionManager.PlayerAction first=null,last=null;
        city.State.m_localPlayer.actionQueue.PopFrame(0,ref first,ref last);
        Assert(first==last&&first is BusScheduleAction,"one action carries entire timetable");
        return (BusScheduleAction)first;
    }
    static long Head(City city,Direction dir)
    {
        return Calendar.ExpandDay(BusDualDispatch.GetSchedule(city.Line,dir,2))[0].Ticks;
    }

    static void MultiTransportFrame()
    {
        var sender=new City(0,"metro");
        var receiver=new City(1,"metro");
        Handshake(sender,receiver);
        string mismatch=(string)Call(typeof(BusTimetableSync),"Queue",sender.Line,Draft(362,389,"tram",3833),0);
        Assert(mismatch!=null,"the action rejected another transport mode with the same native line and stop IDs");
        BusScheduleAction local=Submit(sender,Draft(362,389,"metro",3833),0);
        var remote=(BusScheduleAction)Send(local,receiver.Players[0]);
        Assert(local.CheckAction(sender.State)&&remote.CheckAction(receiver.State),"the metro schedule survived the native wire serializer");
        local.ApplyAction(sender.State);
        remote.ApplyAction(receiver.State);
        Assert(Calendar.ExpandDay(BusDualDispatch.GetSchedule(receiver.Line,Direction.Down,2))[0].TrainConfiguration==3833,
            "the peer retained the exact custom metro formation");
        Assert(Head(receiver,Direction.Up)==389*Minute,"the peer received the independent metro departure time");
    }
    static void NegotiatedSave(City source)
    {
        byte[] payload;
        LineData.TimeTable[] projection;
        long last=source.State.m_simulationTime.Ticks-Minute;
        BusDualDispatch.RestoreCursor(source.Line,Direction.Up,last,0);
        BusGameAdapter.BeginSave(source.State);
        try
        {
            object ctx=typeof(BusGameAdapter).GetField("saveContext",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null);
            payload=(byte[])Call(typeof(BusGameAdapter),"EncodeEnvelope",ctx);
            projection=BusGameAdapter.TablesForSerialization(source.Line);
        }
        finally { BusGameAdapter.EndSave(); }
        for(int variant=0;variant<2;++variant)
        {
            City a=new City(0),b=new City(1);
            a.Line.m_timeTables=projection;b.Line.m_timeTables=projection;
            Call(typeof(BusTimetableSync),"Load",a.State,payload);
            Call(typeof(BusTimetableSync),"Load",b.State,variant==0 ? payload : null);
            foreach(City city in new City[]{a,b})
            {
                city.State.m_simulationTime=city.State.m_simulationTime.AddSeconds(1);
                BusTimetableSync.BeginFrame(city.State);
                Assert(BusDualDispatch.GetSchedule(city.Line,Direction.Up,2)==null,"dormant extension before consensus");
            }
            Handshake(a,b);
            Assert(Head(a,Direction.Down)==Head(b,Direction.Down)&&Head(a,Direction.Up)==Head(b,Direction.Up),
                   "different local extension availability must never split the world schedules");
            if(variant==0)
                Assert(Head(a,Direction.Up)==386*Minute&&BusDualDispatch.GetLastDeparture(a.Line,Direction.Up)==last,
                       "same save SHA restores fine upward timetable and cursor after handshake delay");
            else
                Assert(Head(a,Direction.Up)==Head(a,Direction.Down)&&BusDualDispatch.GetLastDeparture(a.Line,Direction.Up)==-1,
                       "disagreeing save SHA deterministically imports the common native projection");
        }
    }
    static void UnfinishedFrame()
    {
        var a = new City(0);
        var b = new City(1);
        a.Line.m_complete = b.Line.m_complete = false;
        Handshake(a,b);
        BusScheduleAction local = Submit(a, Draft(368,395), 0);
        var remote = (BusScheduleAction)Send(local,b.Players[0]);
        Assert(local.CheckAction(a.State) && remote.CheckAction(b.State),"unfinished line edits must pass both checks");
        local.ApplyAction(a.State);
        remote.ApplyAction(b.State);
        foreach (City city in new[] { a,b })
        {
            Assert(BusDualDispatch.GetSchedule(city.Line,Direction.Down,2)==null,"unfinished network line was dispatched");
            city.Line.m_complete = true;
            BusGameAdapter.EnsureRegistered(city.Line);
            Assert(Head(city,Direction.Down)==368*Minute && Head(city,Direction.Up)==395*Minute,
                "completion did not apply the same timetable on both peers");
        }
    }

    static void Run()
    {
        UnfinishedFrame();
        MultiTransportFrame();
        City left=new City(0),right=new City(1);
        Handshake(left,right);
        BusScheduleAction a=Submit(left,Draft(365,386),0);
        BusScheduleAction b=Submit(right,Draft(370,390),0);
        var incomingA=(BusScheduleAction)Send(a,right.Players[0]);
        var incomingB=(BusScheduleAction)Send(b,left.Players[1]);
        Assert(a.CheckAction(left.State)&&b.CheckAction(right.State)&&incomingA.CheckAction(right.State),"both drafts valid at shared revision");
        a.PreApplyAction(left.State);
        Assert(Calendar.ExpandDay(BusDualDispatch.GetSchedule(left.Line,Direction.Down,2)).Length==0,"preapply kept old timetable");
        // Use the original per-player frame ordering on both peers. The
        // second player's edit races the first with the same base revision.
        left.State.m_actionManager.AddAction(a);
        left.State.m_actionManager.AddAction(incomingB);
        right.State.m_actionManager.AddAction(incomingA);
        right.State.m_actionManager.AddAction(b);
        left.State.m_actionManager.ApplyFrame();
        right.State.m_actionManager.ApplyFrame();
        Assert((int)typeof(GameState).Assembly.GetType("CODebug").GetField("BusTestWarnings").GetValue(null)==2,
               "both native frame loops reported exactly one conflict each");
        Assert(!b.CheckAction(right.State)&&!incomingB.CheckAction(left.State),"same-frame losing revision rejected");
        b.ApplyAction(right.State);incomingB.ApplyAction(left.State);
        Assert(Head(left,Direction.Down)==365*Minute&&Head(left,Direction.Up)==386*Minute&&
               Head(right,Direction.Down)==365*Minute&&Head(right,Direction.Up)==386*Minute,"both directions committed identically on both peers");
        NegotiatedSave(left);
        ConflictingSuspendedSaves();
        SuspendedSaveAndJoin(true,false);
        SuspendedSaveAndJoin(false,false);
        SuspendedSaveAndJoin(false,true);
        BusScheduleAction stale=Submit(left,Draft(371,389),1);
        var remoteStale=(BusScheduleAction)Send(stale,right.Players[0]);
        right.Players[0].m_playerData.m_companyData=Blank<CompanyData>();
        Assert(!remoteStale.CheckAction(right.State),"reject action for another company");
        right.Players[0].m_playerData.m_companyData=right.Owner;
        ((ObjectData)right.Line.m_stops[1].m_stop).m_objectID=999;
        Assert(!remoteStale.CheckAction(right.State),"reject changed route identity");
        ((ObjectData)right.Line.m_stops[1].m_stop).m_objectID=101;
        Assert(remoteStale.CheckAction(right.State),"restored route accepts the original bytes");
        Set(stale,"payload",new byte[]{1,2,3});
        Assert(!Send(stale,right.Players[0]).CheckAction(right.State),"invalid wire draft cannot publish");
        right.Players[0].m_kicked=true;BusTimetableSync.BeginFrame(right.State);
        Assert(!BusTimetableSync.Available(right.State)&&!remoteStale.CheckAction(right.State)&&
               BusDualDispatch.GetSchedule(right.Line,Direction.Up,2)==null,"roster change removes old pending action and dispatch plan");
        var remaining=right.Hello();
        remaining.m_frameIndex=(int)typeof(ActionManager).GetField("m_outputFrame",Hidden).GetValue(right.State.m_actionManager);
        right.State.m_actionManager.AddAction(remaining);
        right.State.m_actionManager.ApplyFrame();
        Assert(BusTimetableSync.Available(right.State),"surviving peer finished native second handshake");
        Assert(Head(right,Direction.Down)==365*Minute &&
            Head(right,Direction.Up)==386*Minute,"surviving patched peer must retain its independent upward week after a kick");
        System.Console.WriteLine("PASS native group wire negotiation and revisioned dual-direction action on two game worlds, same-frame conflicts, ownership, topology, roster reset");
        if(nativeTransport) System.Console.WriteLine("PASS real LocalPlayer.SendAction, Ionic compression, RemotePlayer.DataAvailable and native frame queue");
    }

    static void ApplyFrame(City city,ActionManager.PlayerAction action)
    {
        action.m_frameIndex=(int)typeof(ActionManager).GetField("m_outputFrame",Hidden).GetValue(city.State.m_actionManager);
        city.State.m_actionManager.AddAction(action);
        city.State.m_actionManager.ApplyFrame();
    }
    static byte[] InactiveSave(City city)
    {
        using(var stream=new MemoryStream())
        {
            var cloud=Blank<CloudStream>();
            Set(cloud,"m_stream",stream);
            BusGameAdapter.BeginSave(city.State);
            try
            {
                Assert(BusGameAdapter.TablesForSerialization(city.Line)==city.Line.m_timeTables,"live old tables are serialized during mixed play");
                BusGameAdapter.WriteExtension(city.State,cloud);
            }
            finally{BusGameAdapter.EndSave();}
            byte[] raw;string error;
            Assert(SaveCarrier.TryRead(stream,out raw,out error),"mixed-mode save contains the precise suspended archive");
            return raw;
        }
    }
    static byte[] SuspendEditedWeek(int upMinute)
    {
        var host=new City(0);var peer=new City(1);
        Handshake(host,peer);
        var edit=Submit(host,Draft(365,upMinute),0);
        var received=Send(edit,peer.Players[0]);
        ApplyFrame(host,edit);ApplyFrame(peer,received);
        host.Players[1].m_kicked=true;
        BusTimetableSync.BeginFrame(host.State);
        return InactiveSave(host);
    }
    static void ConflictingSuspendedSaves()
    {
        byte[] first= SuspendEditedWeek(386),second=SuspendEditedWeek(405);
        var a=new City(0);var b=new City(1);
        Call(typeof(BusTimetableSync),"Load",a.State,first);
        Call(typeof(BusTimetableSync),"Load",b.State,second);
        BusTimetableSync.BeginFrame(a.State);BusTimetableSync.BeginFrame(b.State);
        var left=a.Hello();var right=b.Hello();
        var leftCopy=Send(left,b.Players[0]);var rightCopy=Send(right,a.Players[1]);
        ApplyFrame(a,left);ApplyFrame(b,leftCopy);ApplyFrame(a,rightCopy);ApplyFrame(b,right);
        Assert(!BusTimetableSync.Available(a.State)&&!BusTimetableSync.Available(b.State),
            "conflicting nonempty suspended archives keep both peers in native mode");
        Assert(Convert.ToBase64String(InactiveSave(a))==Convert.ToBase64String(first) &&
            Convert.ToBase64String(InactiveSave(b))==Convert.ToBase64String(second),
            "each peer can save its original suspended upward timetable after conflicting replies");
    }
    static void PlaceCurrentDownTrip(City city)
    {
        var bus=Blank<DepotData.Vehicle>();
        bus.m_depot=city.Line.m_depot;bus.m_id=42;bus.m_entryTime=-1;
        var trip=Blank<LineData.Vehicle>();
        trip.m_depotVehicle=bus;trip.m_vehicle=Blank<VehicleData>();trip.m_line=city.Line;
        trip.m_departure=city.State.m_simulationTime.Ticks-3*Minute;
        bus.m_lineVehicle=trip;city.Line.m_vehicles=new[]{trip};
    }
    static void SuspendedSaveAndJoin(bool arrivesWithArchive,bool corruptFirstChunk)
    {
        var host=new City(0);var former=new City(1);
        var large=new LineData.TimeTable();
        large.m_activeDays=1;large.m_interval=Minute;large.m_endTime=1099*Minute;
        large.m_rows=new LineData.TimeTableRow[1100];
        for(int i=0;i<large.m_rows.Length;i++)large.m_rows[i].m_departure=i*Minute;
        host.Line.m_timeTables=new[]{large};former.Line.m_timeTables=new[]{large};
        Handshake(host,former);
        var edit=Submit(host,Draft(365,386),0);
        var peerEdit=Send(edit,former.Players[0]);
        ApplyFrame(host,edit);ApplyFrame(former,peerEdit);
        foreach(City city in new[]{host,former})
        {
            PlaceCurrentDownTrip(city);
            Assert(!BusDualDispatch.IsLegacyTrip(city.Line,city.Line.m_vehicles[0]),
                "down trip started under the two-depot schedule before suspension");
            var third=Blank<RemotePlayer>();
            third.m_gameState=city.State;third.m_playerData=Blank<PlayerData>();
            third.m_playerData.m_id="unpatched";third.m_playerData.m_index=2;
            city.State.m_players=new[]{city.Players[0],city.Players[1],third};
            BusTimetableSync.BeginFrame(city.State);
            Assert(!BusTimetableSync.Available(city.State),"added older peer suspends precise dispatch");
            var prior=city.Line.m_timeTables;
            var edited=new LineData.TimeTable[prior.Length+1];Array.Copy(prior,edited,prior.Length);
            var friday=new LineData.TimeTable();friday.m_activeDays=1<<5;
            friday.m_startTime=friday.m_endTime=420*Minute;friday.m_interval=5*Minute;
            friday.m_rows=new LineData.TimeTableRow[1];friday.m_rows[0].m_departure=friday.m_startTime;
            edited[prior.Length]=friday;city.Line.SetTimeTables(edited);
        }
        byte[] suspended=InactiveSave(host), other=InactiveSave(former);
        Assert(Convert.ToBase64String(suspended)==Convert.ToBase64String(other) && suspended.Length>8192,
               "both independent hosts saved identical multi-chunk precision archives and fleet baselines");
        var fresh=new City(1);
        fresh.Line.m_timeTables=host.Line.m_timeTables;
        PlaceCurrentDownTrip(fresh);
        host.State.m_players=host.Players;
        Call(typeof(BusTimetableSync),"Load",fresh.State,arrivesWithArchive ? suspended : null);
        BusTimetableSync.BeginFrame(host.State);BusTimetableSync.BeginFrame(fresh.State);
        var hostHello=host.Hello();var freshHello=fresh.Hello();
        var receivedHost=Send(hostHello,fresh.Players[0]);var receivedFresh=Send(freshHello,host.Players[1]);
        ApplyFrame(host,hostHello);ApplyFrame(fresh,receivedHost);
        ApplyFrame(host,receivedFresh);ApplyFrame(fresh,freshHello);
        int chunks=0,receipts=0;
        while(!BusTimetableSync.Available(host.State))
        {
            Assert(!arrivesWithArchive && !BusTimetableSync.Available(fresh.State) && chunks<12,"no peer dispatches early during bounded archive delivery");
            BusTimetableSync.Announce((LocalPlayer)host.State.m_localPlayer);
            ActionManager.PlayerAction first=null,last=null;
            host.State.m_localPlayer.actionQueue.PopFrame(0,ref first,ref last);
            Assert(first!=null && first==last,"elected peer sent one native frame action");
            if(first is ActionManager.PlayerActionGroup)
            {
                var donorReceipt=Send(first,fresh.Players[0]);
                ApplyFrame(host,first);ApplyFrame(fresh,donorReceipt);
                Assert(!BusTimetableSync.Available(host.State) && !BusTimetableSync.Available(fresh.State),
                       "validated donor receipt alone does not activate either peer");
                var peerReceipt=fresh.Hello();
                var decodedReceipt=Send(peerReceipt,host.Players[1]);
                ApplyFrame(host,decodedReceipt);ApplyFrame(fresh,peerReceipt);
                receipts++;
                if(corruptFirstChunk && receipts==1)
                    Assert(!BusTimetableSync.Available(host.State) && !BusTimetableSync.Available(fresh.State),
                        "a remote hash mismatch keeps every peer in native mode until retry consensus");
                continue;
            }
            Assert(first is BusResumeChunkAction,"elected peer sent a bounded native action chunk");
            var received=Send(first,fresh.Players[0]);
            if(corruptFirstChunk && chunks==0)
            {
                byte[] corrupted=(byte[])typeof(BusResumeChunkAction).GetField("Part",Hidden).GetValue(received);
                corrupted[corrupted.Length-1]^=1;
            }
            ApplyFrame(host,first);ApplyFrame(fresh,received);chunks++;
        }
        Assert(arrivesWithArchive ? chunks==0 : chunks>=2,"common suspended file avoids transfer; missing file uses multiple native frames");
        Assert(receipts==(arrivesWithArchive ? 0 : corruptFirstChunk ? 2 : 1),"all receivers acknowledged each transfer attempt");
        foreach(City city in new[]{host,fresh})
        {
            Assert(BusTimetableSync.Available(city.State)&&Head(city,Direction.Up)==386*Minute,"new and old peers kept unchanged-day independent upward times");
            Departure[] fri=Calendar.ExpandDay(BusDualDispatch.GetSchedule(city.Line,Direction.Up,5));
            Assert(fri.Length==2&&fri[0].Ticks==365*Minute&&fri[1].Ticks==420*Minute,"only Friday re-paired after mixed native edit");
            Assert(!BusDualDispatch.IsLegacyTrip(city.Line,city.Line.m_vehicles[0]),
                "Friday edit preserves the active down trip's planned termination at the secondary depot");
        }
        var newPlayerEdit=Submit(fresh,Draft(380,399),0);
        var wireEdit=Send(newPlayerEdit,host.Players[1]);
        Assert(wireEdit.CheckAction(host.State),"fresh player's epoch is accepted after joining a more advanced roster");
    }

    static int Main(){try{Run();return 0;}catch(Exception ex){System.Console.Error.WriteLine(ex);return 1;}}
}
#endif


