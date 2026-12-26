using System;
using System.Reflection;
using System.Runtime.Serialization;
using CIM2.Bus;

public static class BusDualDispatchHarness
{
    const long Minute=TimeSpan.TicksPerMinute;
    static T Blank<T>() where T:class {return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static void Need(bool value,string reason){if(!value)throw new Exception(reason);}
    static LineData.Stop At(IStopData target,long offset)
    {
        LineData.Stop s=Blank<LineData.Stop>();s.m_stop=target;s.m_timeOffset=offset*Minute;return s;
    }
    static StopData Passenger()
    {
        StopData stop=Blank<StopData>();stop.m_prefabObject=Blank<StopObject>();return stop;
    }
    static DaySchedule[] Days(Direction dir,int clock,int count)
    {
        DaySchedule[] days=new DaySchedule[7];
        for(int d=0;d<7;d++)
        {
            ServicePeriod[] periods=new ServicePeriod[0];
            if(d==1)
            {
                periods=new ServicePeriod[count];
                for(int i=0;i<count;i++)periods[i]=ServicePeriod.Single((clock+i*30)*Minute);
            }
            days[d]=new DaySchedule(dir,d,periods);
        }
        return days;
    }
    static DepotData Depot(GameState state,CompanyData owner,VehicleTypeObject type,uint id)
    {
        DepotData depot=Blank<DepotData>();depot.m_gameState=state;depot.m_owner=owner;depot.m_objectID=id;
        DepotObject prefab=Blank<DepotObject>(); prefab.m_type=type;depot.m_prefabObject=prefab;depot.m_capacity=8;
        return depot;
    }
    static int Main()
    {
        try { Run(); return 0; }
        catch(Exception ex){ System.Console.Error.WriteLine(ex.ToString());return 1; }
    }
    static void Run()
    {
        DateTime monday=new DateTime(2026,11,30);
        GameState state=Blank<GameState>();state.m_simulationTime=monday.AddHours(6);state.m_frameTimeSpan=1;
        ObjectManager objects=Blank<ObjectManager>();
        typeof(ObjectManager).GetField("m_vehicleUpdateLock",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(objects,new object());
        objects.m_divisions=new MapDivision[128,128];objects.m_divisions[64,64]=Blank<MapDivision>();
        state.m_objectManager=objects;
        CompanyData owner=Blank<CompanyData>();VehicleTypeObject type=Blank<VehicleTypeObject>();
        type.m_id="bus";type.m_averageSpeed=1;
        DepotData a=Depot(state,owner,type,10),b=Depot(state,owner,type,20),other=Depot(state,owner,type,30);
        VehicleObject prefab=Blank<VehicleObject>();prefab.m_type=type;prefab.m_sizeClass=VehicleObject.SizeClass.Medium;
        prefab.m_trailers=new VehicleObject[0];
        a.InsertVehicle(-1,prefab,null,0,1);b.InsertVehicle(-1,prefab,null,0,2);
        LineData line=Blank<LineData>();line.m_objectID=444;line.m_gameState=state;line.m_owner=owner;
        line.m_type=type;line.m_depot=a;line.m_complete=true;line.m_active=true;
        line.m_stops=new LineData.Stop[]{At(a,0),At(Passenger(),0),At(Passenger(),4),
            At(b,12),At(Passenger(),17),At(Passenger(),22),At(other,26),At(Passenger(),32)};
        // Native CalculateSegmentLength uses placement coordinates as fallback
        // when the origin slot has no live road path. Co-located stub stops yield zero.
        string error; long next; long tick=state.m_simulationTime.Ticks;
        DaySchedule[] down=Days(Direction.Down,360,2), up=Days(Direction.Up,365,2);
        type.m_id="metro";
        Need(BusDualDispatch.TryRegister(line,down,up,out error),"metro accepts matching primary and secondary depots");
        var twins=new LineData.Vehicle[2];
        for(int i=0;i<twins.Length;i++)
        {
            var head=Blank<DepotData.Vehicle>();head.m_id=-1;head.m_depot=a;head.m_entryTime=-1;
            var car=Blank<DepotData.Vehicle>();car.m_id=42+i;car.m_depot=a;head.m_cars=new[]{car};
            var trip=Blank<LineData.Vehicle>();trip.m_line=line;trip.m_departure=tick;
            trip.m_vehicle=Blank<VehicleData>();head.m_lineVehicle=trip;trip.m_depotVehicle=head;twins[i]=trip;
        }
        BusDualDispatch.Unregister(line);line.m_vehicles=twins;
        Need(BusDualDispatch.TryRegister(line,down,up,out error),error);
        int[] savedIds;long[] savedTimes;BusDualDispatch.GetLegacyTrips(line,out savedIds,out savedTimes);
        Need(savedIds.Length==2 && savedIds[0]==42 && savedIds[1]==43,
            "simultaneous native train wrappers have independent persistent trip identities");
        BusDualDispatch.RestoreLegacyTrips(line,new[]{43},new[]{tick});
        Need(!BusDualDispatch.IsLegacyTrip(line,twins[0]) && BusDualDispatch.IsLegacyTrip(line,twins[1]),
            "restore only the correct train on the original loop");
        BusDualDispatch.Unregister(line);line.m_vehicles=null;type.m_id="bus";
        Need(!BusDualDispatch.TryTickSpawning(line),"unregistered native fallback");
        Need(BusDualDispatch.SecondaryIndex(line)==3,"first non-main depot is secondary");
        Need(BusDualDispatch.TryRegister(line,down,up,out error),error);
        DepotObject originalDepotPrefab=(DepotObject)b.m_prefabObject;
        DepotObject railDepot=Blank<DepotObject>();railDepot.m_type=Blank<VehicleTypeObject>();railDepot.m_type.m_id="train";
        b.m_prefabObject=railDepot;
        Need(!BusDualDispatch.TryRegister(line,down,up,out error),"foreign transport class must not dispatch into a bus line");
        b.m_prefabObject=originalDepotPrefab;
        Need(!BusDualDispatch.TryRegister(line,down,Days(Direction.Up,365,1),out error) &&
             BusDualDispatch.GetSchedule(line,Direction.Up,1)==up[1],"unbalanced edit preserves old week");
        Need(BusDualDispatch.TryNextBoard(line,1,tick,-1,0,out next) && next==tick,"down first passenger");
        Need(BusDualDispatch.TryNextBoard(line,5,tick,-1,0,out next) && next==tick+10*Minute,"up direction plus local 5min");
        Need(BusDualDispatch.TryNextBoard(line,3,tick,-1,0,out next) && next==-1,"depot is not a passenger boarding point");
        Need(!BusDualDispatch.IsContinuationAllowed(line,2,3) && BusDualDispatch.IsContinuationAllowed(line,5,6),
             "secondary stops through-rides but third depot is not a dispatch endpoint");
        Need(BusDualDispatch.IsPassengerStop(line,5) && !BusDualDispatch.IsPassengerStop(line,6) &&
             !BusDualDispatch.IsPassengerStop(line,3) && !BusDualDispatch.IsPassengerStop(line,0),
             "all garages reject boarding while a third garage can be passed on board");
        // IDs select a bucket only, including after in-place edits and collisions.
        LineData alias=Blank<LineData>();alias.m_objectID=line.m_objectID;
        Need(!BusDualDispatch.TryNextBoard(alias,1,tick,-1,0,out next),"same id unrelated line");
        line.m_objectID++;
        Need(BusDualDispatch.TryNextBoard(line,1,tick,-1,0,out next) && next==tick,"id changed on registered object");
        line.m_objectID--;
        var prior=line.m_stops[4];var dest=line.m_stops[5];
        prior.m_pathDirty=true;
        Need(BusDualDispatch.TryNextBoard(line,5,tick,-1,0,out next) && next==-1,"dirty prefix");
        prior.m_pathDirty=false;
        dest.m_timeOffset=prior.m_timeOffset;
        Need(BusDualDispatch.TryNextBoard(line,5,tick,-1,0,out next) && next==-1,"second passenger zero offset");
        line.m_stops[4]=At(other,17);
        Need(BusDualDispatch.TryNextBoard(line,5,tick,-1,0,out next) && next==tick+5*Minute,"first passenger zero offset");
        line.m_stops[4]=prior;dest.m_timeOffset=22*Minute;
        Need(BusDualDispatch.TryNextBoard(line,5,tick,-1,0,out next) && next==tick+10*Minute,"offset restoration");
        Need(BusDualDispatch.TryTickSpawning(line) && line.m_vehicles.Length==1,"down created one native road vehicle");
        Need(line.m_vehicles[0].m_nextStopIndex==1 && line.m_vehicles[0].m_waitingForPath==0 &&
             LineData.TestStartPath==0 && line.m_vehicles[0].m_departure==tick,"native downstream start");
        state.m_simulationTime=state.m_simulationTime.AddMinutes(5);
        Need(BusDualDispatch.TryTickSpawning(line) && line.m_vehicles.Length==2,"up created native vehicle");
        LineData.Vehicle fromB=line.m_vehicles[1];
        Need(fromB.m_depotVehicle.m_depot==b && fromB.m_nextStopIndex==4 && fromB.m_waitingForPath==3 &&
             LineData.TestStartPath==3 && fromB.m_departure==tick+5*Minute,"native upstream start");
        Need(BusDualDispatch.TryVehicleDeparture(line,5,fromB,tick,out next) && next==tick+10*Minute,"real vehicle local timing");
        Need(BusDualDispatch.TryTickSpawning(line) && line.m_vehicles.Length==2,"no duplicate dispatch");
        Need(BusDualDispatch.GetLastOrdinal(line,Direction.Up)==0 &&
             BusDualDispatch.GetLastDeparture(line,Direction.Up)==tick+5*Minute,"persistent directional cursor");
        Need(!BusDualDispatch.TryCompleteAtDepot(line,1),"in transit never transferred");
        Need(!BusDualDispatch.NeedsTerminalAlight(fromB),"passengers cannot be removed in transit");
        fromB.m_nextStopIndex=0;fromB.m_waitingForPath=-1;line.m_stops[0].m_stoppedVehicle=fromB;
        fromB.m_vehicle.m_passengerCount=1;
        fromB.m_nextDeparture=tick+20*Minute;
        Need(BusDualDispatch.NeedsTerminalAlight(fromB),"a receiving garage must request the native forced unload");
        Need(BusDualDispatch.TryCompleteAtDepot(line,1) && line.m_vehicles.Length==2,"wait for unloading");
        Need(fromB.m_nextDeparture==0,"terminal arrival clears a native through-trip reservation");
        fromB.m_vehicle.m_passengerCount=0;
        fromB.m_vehicle.m_trailer=Blank<VehicleData>();fromB.m_vehicle.m_trailer.m_passengerCount=1;
        Need(BusDualDispatch.TryCompleteAtDepot(line,1) && line.m_vehicles.Length==2,
             "passenger in articulated trailer must alight before removing vehicle");
        fromB.m_vehicle.m_trailer=null;a.m_capacity=0;
        Need(BusDualDispatch.TryCompleteAtDepot(line,1) && a.m_tooManyVehicles && line.m_vehicles.Length==2,"full destination retains bus");
        a.m_capacity=8;
        Need(BusDualDispatch.TryCompleteAtDepot(line,1) && line.m_vehicles.Length==1 && a.m_freeVehicles==1 &&
             b.m_totalVehicles==0 && line.m_stops[0].m_stoppedVehicle==null,"arrival moves real bus and removes line vehicle exactly once");
        state.m_simulationTime=monday.AddHours(6).AddMinutes(35);
        Need(BusDualDispatch.TryTickSpawning(line),"schedule second up trip despite an empty garage");
        long pending=BusDualDispatch.GetPendingDeparture(line,Direction.Up);
        int pendingOrdinal=BusDualDispatch.GetPendingOrdinal(line,Direction.Up);
        Need(pending==tick+35*Minute && pendingOrdinal==0,"unserved trip retains its due time");
        long last=BusDualDispatch.GetLastDeparture(line,Direction.Up);
        int lastOrdinal=BusDualDispatch.GetLastOrdinal(line,Direction.Up);
        BusDualDispatch.Reset(state);
        state.m_simulationTime=monday.AddHours(6).AddMinutes(55);
        Need(BusDualDispatch.TryRegister(line,down,up,out error),error);
        BusDualDispatch.RestoreLegacyTrips(line,new int[0],new long[0]);
        BusDualDispatch.RestoreCursor(line,Direction.Up,last,lastOrdinal);
        Need(!BusDualDispatch.RestorePending(line,Direction.Up,pending,1),"reject impossible duplicate ordinal");
        Need(BusDualDispatch.RestorePending(line,Direction.Up,pending,pendingOrdinal),"restore outstanding request");
        b.InsertVehicle(-1,prefab,null,9,9);
        int active=line.m_vehicles.Length;
        Need(BusDualDispatch.TryTickSpawning(line) && line.m_vehicles.Length==active+1 &&
             BusDualDispatch.GetLastDeparture(line,Direction.Up)==pending &&
             BusDualDispatch.GetPendingDeparture(line,Direction.Up)==-1,"restored delayed trip retains its original timetable slot");
        // Feed the native running loop consecutive road frames. Its own stop
        // detection must claim B before the arrival hook is allowed to transfer.
        foreach(LineData.Vehicle moving in line.m_vehicles)
        {
            moving.m_waitingForPath=-1;moving.m_vehicle.m_path=new RoadPathSegment[]{Blank<RoadPathSegment>()};
            moving.m_vehicle.m_errorState=(VehicleData.ErrorState)1;
        }
        LineData.Vehicle fromA=line.m_vehicles[0];
        fromA.m_nextStopIndex=3;fromA.m_vehicle.m_errorState=(VehicleData.ErrorState)0;
        fromA.m_vehicle.m_frameData2.m_segmentPos=65536;fromA.m_vehicle.m_frameData2.m_segmentIndex=0;
        fromA.m_vehicle.m_frameData2.m_targetLane=-1;fromA.m_vehicle.m_frameData2.m_speed=0;
        MethodInfo running=typeof(LineData).GetMethod("TickRunningVehicles",BindingFlags.Instance|BindingFlags.NonPublic);
        running.Invoke(line,null);
        Need(line.m_stops[3].m_stoppedVehicle==fromA && fromA.m_vehicle.m_stopTimer==300,
             "native road loop identified physical arrival at the intermediate depot");
        active=line.m_vehicles.Length;
        running.Invoke(line,null);
        Need(line.m_vehicles.Length==active-1 && fromA.m_depotVehicle.m_depot==b &&
             line.m_stops[3].m_stoppedVehicle==null,"native running loop transfers at B before advancing to next stop");
        DaySchedule[] nightDown=Days(Direction.Down,0,0), nightUp=Days(Direction.Up,0,0);
        // Sunday carryover and Monday departures share one real Monday 00:03 instant.
        foreach(DaySchedule[] week in new DaySchedule[][]{nightDown,nightUp})
        {
            Direction direction=week[0].Direction;
            week[0]=new DaySchedule(direction,0,new ServicePeriod[]{ServicePeriod.Single((1440+3)*Minute)});
            week[1]=new DaySchedule(direction,1,new ServicePeriod[]{ServicePeriod.Single(3*Minute)});
        }
        state.m_simulationTime=monday.AddDays(7).AddMinutes(3);
        BusDualDispatch.Reset(state);
        Need(BusDualDispatch.TryRegister(line,nightDown,nightUp,out error),error);
        a.InsertVehicle(-1,prefab,null,15,15);a.InsertVehicle(-1,prefab,null,16,16);
        Need(BusDualDispatch.TryNextBoard(line,1,state.m_simulationTime.Ticks,-1,0,out next) &&
             next==state.m_simulationTime.Ticks,"Sunday crosses the week boundary continuously");
        Need(BusDualDispatch.TryTickSpawning(line) && BusDualDispatch.GetLastOrdinal(line,Direction.Down)==0,
             "first of two trips at a Sunday/Monday boundary");
        last=BusDualDispatch.GetLastDeparture(line,Direction.Down);
        BusDualDispatch.Reset(state);
        Need(BusDualDispatch.TryRegister(line,nightDown,nightUp,out error),error);
        BusDualDispatch.RestoreCursor(line,Direction.Down,last,0);
        BusDualDispatch.RestoreCursor(line,Direction.Up,last,0);
        Need(BusDualDispatch.TryTickSpawning(line) && BusDualDispatch.GetLastOrdinal(line,Direction.Down)==1 &&
             BusDualDispatch.GetLastDeparture(line,Direction.Down)==last,"reload dispatches the remaining simultaneous trip once");
        active=line.m_vehicles.Length;
        Need(BusDualDispatch.TryTickSpawning(line) && line.m_vehicles.Length==active,"completed simultaneous trips do not replay");
        Need(BusDualDispatch.GetRegisteredLines(state).Length==1,"world snapshot");
        BusDualDispatch.Reset(state);
        Need(BusDualDispatch.GetRegisteredLines(state).Length==0 && !BusDualDispatch.TryTickSpawning(line),"reset");
        line.m_stops=new LineData.Stop[]{At(a,0),At(Passenger(),0),At(Passenger(),3)};
        Need(BusDualDispatch.TryRegister(line,down,null,out error) && !BusDualDispatch.TryTickSpawning(line) &&
             line.m_timeTables.Length==1 && line.m_timeTables[0].m_rows.Length==2,"single retains original dispatch with exact native rows");
        LegacyLoop(line,a,Depot(state,owner,type,40),down,up);
        ModeRoundTrip(state,owner,false);
        ModeRoundTrip(state,owner,true);
        System.Console.WriteLine("PASS native road, water and custom train creation/arrival/return, single-depot train configuration, trip identities; path submission is a recorder");
    }

    static void ModeRoundTrip(GameState state,CompanyData owner,bool water)
    {
        // Each trailer starts at its native staging position before the path is set.
        var divisions=state.m_objectManager.m_divisions;
        for(int x=0;x<divisions.GetLength(0);x++)
            for(int z=0;z<divisions.GetLength(1);z++)
                if(divisions[x,z]==null)divisions[x,z]=Blank<MapDivision>();
        var type=Blank<VehicleTypeObject>();type.m_averageSpeed=1;
        type.m_id=water ? "waterbus" : "metro";type.m_waterVehicle=water;type.m_trackVehicle=!water;
        var a=Depot(state,owner,type,81);var b=Depot(state,owner,type,82);
        var line=Blank<LineData>();line.m_objectID=420;line.m_gameState=state;line.m_owner=owner;
        line.m_type=type;line.m_depot=a;line.m_complete=true;line.m_active=true;
        line.m_stops=new[]{At(a,0),At(Passenger(),0),At(b,4),At(Passenger(),6)};
        int[] sizes=water ? new[]{2} : new[]{4,5,6,4};
        uint config=water ? 0U : 121U; // 1,2,3,1 packed into consecutive two-bit slots.
        for(int i=0;i<sizes.Length;i++)
        {
            var prefab=Blank<VehicleObject>();prefab.m_type=type;prefab.m_sizeClass=(VehicleObject.SizeClass)sizes[i];
            prefab.m_generatedInfo=Blank<GeneratedVehicleInfo>();prefab.m_generatedInfo.m_length=2048;
            prefab.m_trailers=new VehicleObject[0];a.InsertVehicle(-1,prefab,null,20+i,100+i);
        }
        state.m_simulationTime=new DateTime(2026,11,30,6,0,0);
        var down=Days(Direction.Down,360,1);var up=Days(Direction.Up,365,1);
        down[1]=new DaySchedule(Direction.Down,1,new[]{new ServicePeriod(360,360,1,0,config)});
        up[1]=new DaySchedule(Direction.Up,1,new[]{new ServicePeriod(365,365,1,0,config)});
        string error;
        Need(BusDualDispatch.TryRegister(line,down,up,out error),error);
        for(int dir=0;dir<2;dir++)
        {
            Need(BusDualDispatch.TryTickSpawning(line) && line.m_vehicles.Length==1,"native departure for "+type.m_id);
            var trip=line.m_vehicles[0];
            Need((trip.m_vehicle is WaterVehicleData)==water && trip.m_depotVehicle.m_depot==(dir==0?a:b),
                "native selected the mode-specific vehicle from the scheduled origin");
            VehicleData body=trip.m_vehicle;
            for(int i=0;i<sizes.Length;i++)
            {
                Need(body!=null && (int)body.m_prefabObject.m_sizeClass==sizes[i],"ordered consist on the map");
                body=body.m_trailer;
            }
            Need(body==null,"exact native consist length");
            int terminal=dir==0 ? 2 : 0;
            trip.m_nextStopIndex=terminal;trip.m_waitingForPath=-1;line.m_stops[terminal].m_stoppedVehicle=trip;
            Need(BusDualDispatch.TryCompleteAtDepot(line,0) && line.m_vehicles.Length==0,"complete native "+type.m_id+" trip");
            state.m_simulationTime=state.m_simulationTime.AddMinutes(5);
        }
        BusDualDispatch.Unregister(line);
        line.m_stops=new[]{At(a,0),At(Passenger(),0)};
        Need(BusDualDispatch.TryRegister(line,down,null,out error) && !BusDualDispatch.TryTickSpawning(line) &&
            line.m_timeTables.Length==1 && line.m_timeTables[0].m_trainConfiguration==config &&
            line.m_timeTables[0].m_rows[0].m_departure==360*Minute,"native single-depot timetable keeps the configuration");
        BusDualDispatch.Unregister(line);
    }
    static void LegacyLoop(LineData line,DepotData main,DepotData second,DaySchedule[] down,DaySchedule[] up)
    {
        string error; int[] ids; long[] departures;
        line.m_stops=new LineData.Stop[]{At(main,0),At(Passenger(),0),At(Passenger(),20)};
        line.m_stops[0].m_line=line;main.AddToLine(line.m_stops[0]);
        int mainCount=main.m_lineCount,secondCount=second.m_lineCount+1;
        line.m_active=false; // native edit on a paused route needs no scene graph.
        line.InsertStop(2,second);
        line.m_active=true;
        Need(line.m_stops[0].m_stop==main && line.m_depot==second,"native InsertStop selected the most recently added depot");
        Need(BusDualDispatch.SecondaryIndex(line)==2 && BusDualDispatch.CanonicalizeMain(line) &&
             line.m_depot==main && !BusDualDispatch.CanonicalizeMain(line) &&
             main.m_lineCount==mainCount && second.m_lineCount==secondCount,
             "native most-recent depot pointer normalizes to slot zero without re-counting either stop");
        LineData.Vehicle old=null;
        foreach (LineData.Vehicle trip in line.m_vehicles)
        {
            trip.m_waitingForPath=-1;
            trip.m_vehicle.m_path=new RoadPathSegment[]{Blank<RoadPathSegment>()};
            trip.m_vehicle.m_errorState=(VehicleData.ErrorState)1;
            if(trip.m_depotVehicle.m_depot==main) old=trip;
        }
        Need(old!=null,"old main-depot service exists at activation");
        old.m_nextDeparture=old.m_departure+60*Minute;
        Need(BusDualDispatch.TryRegister(line,down,up,out error),error);
        Need(BusDualDispatch.IsLegacyTrip(line,old) && old.m_nextDeparture==0,"cancel pending native short turn for an existing old trip");
        BusDualDispatch.GetLegacyTrips(line,out ids,out departures);
        Need(ids.Length>0 && ids.Length==departures.Length,"persist only identifiable old trips");
        BusDualDispatch.RestoreLegacyTrips(line,new int[0],new long[0]);
        Need(!BusDualDispatch.IsLegacyTrip(line,old),"empty new snapshot does not grandfather every active down bus");
        BusDualDispatch.RestoreLegacyTrips(line,new int[]{old.m_depotVehicle.m_id},new long[]{old.m_departure+1});
        Need(!BusDualDispatch.IsLegacyTrip(line,old),"wrong trip with same local vehicle number does not match");
        BusDualDispatch.RestoreLegacyTrips(line,ids,departures);
        Need(BusDualDispatch.TryRegister(line,down,up,out error)&&BusDualDispatch.IsLegacyTrip(line,old),"editing preserves the old active trip");
        old.m_nextStopIndex=1;old.m_vehicle.m_errorState=(VehicleData.ErrorState)4;
        old.m_vehicle.m_passengerCount=1;line.m_stops[1].m_stoppedVehicle=old;
        MethodInfo running=typeof(LineData).GetMethod("TickRunningVehicles",BindingFlags.Instance|BindingFlags.NonPublic);
        Need(second.m_freeVehicles==0 && second.m_totalVehicles==0,"new secondary stock starts empty");
        running.Invoke(line,null);
        Need(old.m_nextStopIndex==1 && old.m_waitingForPath==-1 && BusDualDispatch.NeedsTerminalAlight(old),
             "old trip unloads at the final passenger stop rather than entering the secondary with riders");
        old.m_vehicle.m_passengerCount=0;
        running.Invoke(line,null);
        Need(old.m_nextStopIndex==2 && old.m_waitingForPath==1 && second.m_freeVehicles==0,
             "the empty vehicle takes the native path to the depot");
        line.m_stops[1].m_stoppedVehicle=null;
        old.m_waitingForPath=-1;line.m_stops[2].m_stoppedVehicle=old;
        int vehicles=line.m_vehicles.Length;
        DepotData.Vehicle transferred=old.m_depotVehicle;
        running.Invoke(line,null);
        Need(line.m_vehicles.Length==vehicles-1 && second.m_freeVehicles==1 && transferred.m_depot==second &&
             transferred.m_entryTime>=0 && transferred.m_lineVehicle==null,
             "after clearing passengers the original trip ends inside the new secondary");
        line.m_stops[2].m_pathDirty=false; // The harness replaces asynchronous road submission with a recorder.
        line.m_gameState.m_simulationTime=line.m_gameState.m_simulationTime.Date.AddHours(5);
        Need(BusDualDispatch.TryTickSpawning(line) && second.m_freeVehicles==1 &&
             transferred.m_lineVehicle==null,"no departure from the new depot before the next inbound timetable");
        line.m_gameState.m_simulationTime=line.m_gameState.m_simulationTime.Date.AddHours(6).AddMinutes(5);
        Need(BusDualDispatch.TryTickSpawning(line) && transferred.m_lineVehicle!=null &&
             !Object.ReferenceEquals(old,transferred.m_lineVehicle) &&
             transferred.m_lineVehicle.m_departure==line.m_gameState.m_simulationTime.Ticks,
             "the transferred vehicle starts a new trip only at its scheduled departure");
    }
}
