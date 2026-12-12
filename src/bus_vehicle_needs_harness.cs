using System;
using System.Runtime.Serialization;
using CIM2.Bus;

public static class BusVehicleNeedsHarness
{
    const long Minute = TimeSpan.TicksPerMinute;
    const long HalfMinute = Minute / 2;
    const long Loop = 10 * Minute;
    const long Week = 7 * TimeSpan.TicksPerDay;

    static T Blank<T>() where T : class
    {
        return (T)FormatterServices.GetUninitializedObject(typeof(T));
    }

    static void Need(bool condition, string reason)
    {
        if (!condition) throw new Exception(reason);
    }

    static DepotData Depot(LineData line)
    {
        DepotData depot = Blank<DepotData>();
        DepotObject prefab = Blank<DepotObject>();
        prefab.m_type = line.m_type;
        depot.m_prefabObject = prefab;
        depot.m_gameState = line.m_gameState;
        depot.m_owner = line.m_owner;
        return depot;
    }

    static StopData Passenger()
    {
        StopData stop = Blank<StopData>();
        stop.m_prefabObject = Blank<StopObject>();
        return stop;
    }

    static RoadPathSegment[] Path(int distance)
    {
        RoadData road = Blank<RoadData>();
        road.m_type = Blank<RoadType>();
        road.m_length = distance;
        RoadPathSegment leg = Blank<RoadPathSegment>();
        leg.m_road = road;
        return new RoadPathSegment[] { leg, Blank<RoadPathSegment>() };
    }

    static LineData.Stop Stop(IStopData stop, int distance)
    {
        LineData.Stop slot = Blank<LineData.Stop>();
        slot.m_stop = stop;
        slot.m_path = Path(distance);
        return slot;
    }

    static LineData Fixture()
    {
        LineData line = Blank<LineData>();
        line.m_complete = true;
        line.m_gameState = Blank<GameState>();
        line.m_gameState.m_frameTimeSpan = (int)(HalfMinute / 16);
        line.m_owner = Blank<CompanyData>();
        line.m_type = Blank<VehicleTypeObject>();
        line.m_type.m_id = "bus";
        line.m_type.m_averageSpeed = 1;
        line.m_depot = Depot(line);
        line.m_stops = new[] { Stop(line.m_depot, 2), Stop(Passenger(), 3), Stop(Depot(line), 2), Stop(Passenger(), 4) };
        line.m_departureOffset = Minute;
        line.m_timeTables = new LineData.TimeTable[0];
        return line;
    }

    static DaySchedule[] Days(Direction direction, long dailyDeparture)
    {
        DaySchedule[] days = new DaySchedule[7];
        for (int day = 0; day < days.Length; ++day)
            days[day] = new DaySchedule(direction, day, dailyDeparture < 0 ?
                new ServicePeriod[0] : new[] { ServicePeriod.Single(dailyDeparture) });
        return days;
    }

    static bool TryNeeds(LineData line, out int top, out int average1024)
    {
        return BusVehicleNeeds.TryCalculate(line, Loop, out top, out average1024);
    }

    static void Expect(LineData line, int peak, long occupied, string reason)
    {
        int top, average;
        Need(TryNeeds(line, out top, out average), reason + " must use the live dual-depot plan");
        Need(top == peak, reason + " expected peak " + peak + ", got " + top);
        int expectedAverage = (int)(occupied * 1024 / Week);
        Need(average == expectedAverage, reason + " expected mean*1024 " + expectedAverage + ", got " + average);
    }

    static void Register(LineData line, DaySchedule[] down, DaySchedule[] up)
    {
        string error;
        Need(BusDualDispatch.TryRegister(line, down, up, out error), error);
    }

    static int Main()
    {
        try
        {
            Run();
            return 0;
        }
        catch (Exception error)
        {
            System.Console.Error.WriteLine(error);
            return 1;
        }
    }

    static void Run()
    {
        DirectionalDepotEstimates();
        LineData line = Fixture();
        int peak, average;
        Need(!TryNeeds(line, out peak, out average), "unregistered lines use the original estimator");

        DaySchedule[] down = Days(Direction.Down, Minute), up = Days(Direction.Up, 3 * Minute + HalfMinute);
        Register(line, down, up);
        Need(line.m_timeTables.Length == 0, "native compatibility timetable is still empty");
        Expect(line, 1, 7 * (5 * Minute + HalfMinute), "precise departures, releases before checkouts at equal ticks");
        int calls = LineData.TestSegmentCalls;
        Need(calls > 0, "estimating a new schedule reads native geometry");
        Expect(line, 1, 7 * (5 * Minute + HalfMinute), "repeated panel refresh");
        Need(LineData.TestSegmentCalls == calls, "repeated panel refresh uses cached estimate");

        line.m_departureOffset = 0;
        Expect(line, 2, 7 * (5 * Minute + HalfMinute), "departure offset changed without a timetable edit");
        line.m_departureOffset = Minute;
        line.m_stops[1].m_path = Path(4);
        Expect(line, 2, 42 * Minute, "live geometry changed without a new timetable or native rounded duration");
        line.m_stops[1].m_pathDirty = true;
        Need(!TryNeeds(line, out peak, out average), "unresolved road route must use native fallback");
        line.m_stops[1].m_pathDirty = false;
        line.m_stops[1].m_path = Path(3);

        up = Days(Direction.Up, Minute);
        Register(line, down, up);
        Expect(line, 2, 7 * (5 * Minute + HalfMinute), "an applied upstream edit invalidates the previous weekly estimate");

        down = Days(Direction.Down, -1);
        up = Days(Direction.Up, -1);
        long day = TimeSpan.TicksPerDay;
        down[0] = new DaySchedule(Direction.Down, 0, new[] { ServicePeriod.Single(day - HalfMinute) });
        up[0] = new DaySchedule(Direction.Up, 0, new[] { ServicePeriod.Single(60 * Minute) });
        down[1] = new DaySchedule(Direction.Down, 1, new[] { ServicePeriod.Single(60 * Minute) });
        up[1] = new DaySchedule(Direction.Up, 1, new[] { ServicePeriod.Single(Minute) });
        // An overnight Tuesday row remains a Tuesday service even on Wednesday's clock.
        down[2] = new DaySchedule(Direction.Down, 2, new[] { ServicePeriod.Single(day + Minute) });
        up[2] = new DaySchedule(Direction.Up, 2, new[] { ServicePeriod.Single(60 * Minute) });
        Register(line, down, up);
        Expect(line, 2, 3 * (5 * Minute + HalfMinute), "the only overlap crosses the Sun/Mon week boundary");

        LineData draft = Blank<LineData>();
        draft.m_complete = true;
        draft.m_stops = new[] { Stop(line.m_stops[0].m_stop, 2), Stop(line.m_stops[1].m_stop, 3),
            Stop(line.m_stops[2].m_stop, 2), Stop(line.m_stops[3].m_stop, 4) };
        Need(BusVehicleNeeds.SameTopology(line, draft), "native draft clones stop wrappers");
        Array.Reverse(draft.m_stops);
        Need(!BusVehicleNeeds.SameTopology(line, draft), "edited route is native draft fallback");

        Register(line, Days(Direction.Down, -1), Days(Direction.Up, -1));
        line.m_stops[1].m_path = null;
        Expect(line, 0, 0, "known stoppage needs no estimated road duration");
        line.m_stops = new[] { Stop(line.m_depot, 2), Stop(Passenger(), 3) };
        Register(line, Days(Direction.Down, Minute), null);
        Need(!TryNeeds(line, out peak, out average), "ordinary single-depot bus uses native fallback");
        System.Console.WriteLine("Directional bus vehicle-needs fixtures passed.");
    }

    static void DirectionalDepotEstimates()
    {
        LineData line=Fixture(); line.m_name="812-E";line.m_vehiclesNeededTop=99;
        DepotData a=line.m_depot,b=(DepotData)line.m_stops[2].m_stop;
        DaySchedule[] down=new DaySchedule[7],up=new DaySchedule[7];
        for(int d=0;d<7;d++) {
            down[d]=new DaySchedule(Direction.Down,d,new[]{ServicePeriod.Single(Minute),ServicePeriod.Single(Minute+HalfMinute),ServicePeriod.Single(2*Minute)});
            up[d]=new DaySchedule(Direction.Up,d,new[]{ServicePeriod.Single(10*Minute),ServicePeriod.Single(20*Minute),ServicePeriod.Single(30*Minute)});
        }
        Register(line,down,up);int peak,average;
        Need(TryNeeds(line,out peak,out average)&&peak==3,"whole peak does not sum separate directional maxima");
        int calls=LineData.TestSegmentCalls;
        Need(BusVehicleNeeds.TryCalculateDirection(line,Direction.Down,Loop,out peak,out average)&&peak==3,"down peak uses only down departures");
        Need(BusVehicleNeeds.TryCalculateDirection(line,Direction.Up,Loop,out peak,out average)&&peak==1,"up peak uses its independent departures");
        Need(LineData.TestSegmentCalls==calls,"direction views share cached geometry and events");
        Need(BusVehicleNeeds.ServesDepot(line,a)&&BusVehicleNeeds.ServesDepot(line,b),"both departure depots list the line");
        Need(!BusVehicleNeeds.ServesDepot(line,Depot(line)),"an unrelated depot does not list it");
        string name="812-E";
        var english=typeof(BusVehicleNeeds).Assembly.GetType("CIM2.Bus.TimetableText").GetField("TestEnglish",
            System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static);
        english.SetValue(null,false);
        Need(BusVehicleNeeds.NameForDepot(name,line,a)==name+"\u4e0b\u884c","main name marks down");
        Need(BusVehicleNeeds.NameForDepot(name,line,b)==name+"\u4e0a\u884c","secondary name marks up");
        Need(line.m_name=="812-E","display suffix never edits the saved route name");
        line.m_estimatedDuration=Loop;
        Need(BusVehicleNeeds.NeedForDepot(line,a)==3&&BusVehicleNeeds.NeedForDepot(line,b)==1,"depot demand is directional");
        line.m_stops[1].m_pathDirty=true;
        Need(BusVehicleNeeds.NeedForDepot(line,b)==-1,"unknown directional need must never become the whole-line cached peak");
        Need(BusVehicleNeeds.CountsForDepot("2/99",line,b,2,-1).Contains("\u5f85\u4f30\u7b97"),"unresolved directional count is explicitly unavailable");
        english.SetValue(null,true);
        Need(BusVehicleNeeds.NameForDepot(name,line,a)==name+" Outbound","English main depot name marks outbound");
        Need(BusVehicleNeeds.NameForDepot(name,line,b)==name+" Inbound","English secondary depot name marks inbound");
        Need(BusVehicleNeeds.CountsForDepot("2/99",line,b,2,-1).Contains("Pending estimate"),"English unresolved demand is labeled");
        english.SetValue(null,false);
        line.m_stops[1].m_pathDirty=false;
        Need(BusVehicleNeeds.NeedForDepot(line,b)==1,"restored path restores the directional value");
        var va=Blank<DepotData.Vehicle>();va.m_depot=a;var vb=Blank<DepotData.Vehicle>();vb.m_depot=b;
        var ta=Blank<LineData.Vehicle>();ta.m_depotVehicle=va;var tb=Blank<LineData.Vehicle>();tb.m_depotVehicle=vb;
        line.m_vehicles=new[]{ta,tb,tb};
        Need(BusVehicleNeeds.RunningForDepot(line,a,3)==1&&BusVehicleNeeds.RunningForDepot(line,b,3)==2,"running count excludes the other direction");
        BusDualDispatch.Unregister(line);
        Need(BusVehicleNeeds.ServesDepot(line,a)&&!BusVehicleNeeds.ServesDepot(line,b),"unregistered line retains native depot filter");
        Need(BusVehicleNeeds.NameForDepot(name,line,a)==name&&BusVehicleNeeds.NeedForDepot(line,a)==99,"native name and demand fallback");
        Need(BusVehicleNeeds.RunningForDepot(line,a,3)==3,"native running fallback");
        Need(BusVehicleNeeds.CountsForDepot("native",line,a,3,-1)=="native","native formatting fallback remains unchanged");
    }
}
