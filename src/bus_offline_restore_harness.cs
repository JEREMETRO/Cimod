using System;
using System.IO;
using System.Runtime.Serialization;
using CIM2.Bus;

public static class OfflineRestoreHarness
{
    static readonly DateTime Day=new DateTime(2026,11,30);
    const long Minute=TimeSpan.TicksPerMinute;
    static T Blank<T>() where T:class {return (T)FormatterServices.GetUninitializedObject(typeof(T));}
    static void Check(bool condition,string name) {if(!condition) throw new Exception(name);}
    static GameState City()
    {
        GameState state=Blank<GameState>(); state.m_simulationTime=Day;
        state.m_transportManager=Blank<TransportManager>(); return state;
    }
    static LineData Line(GameState city,uint id,bool dual)
    {
        var line=Blank<LineData>(); var owner=Blank<CompanyData>(); var type=Blank<VehicleTypeObject>();
        type.m_id="bus"; line.m_type=type; line.m_gameState=city; line.m_owner=owner;
        line.m_objectID=id; line.m_complete=true; line.m_active=true;
        var stops=new LineData.Stop[dual ? 6 : 3];
        for(int i=0;i<stops.Length;i++)
        {
            ObjectData physical;
            if(i==0 || i==3)
            {
                var depot=Blank<DepotData>(); var prefab=Blank<DepotObject>(); prefab.m_type=type;
                depot.m_prefabObject=prefab; depot.m_owner=owner; physical=depot;
                if(i==0)line.m_depot=depot;
            }
            else
            {
                var stop=Blank<StopData>(); stop.m_prefabObject=Blank<StopObject>();physical=stop;
            }
            physical.m_objectID=id*10+(uint)i+1;physical.m_gameState=city;
            stops[i]=Blank<LineData.Stop>(); stops[i].m_stop=(IStopData)physical;
            stops[i].m_timeOffset=(i<=2 ? i-1 : i+1)*Minute;
        }
        line.m_stops=stops; line.m_timeTables=new LineData.TimeTable[0];
        line.m_lastDeparture=123;line.m_nextDeparture=456;
        line.m_vehicles=new[]{Blank<LineData.Vehicle>()};line.m_vehicles[0].m_nextDeparture=789;
        line.m_nextLine=city.m_transportManager.m_firstLine;city.m_transportManager.m_firstLine=line;
        return line;
    }
    static DaySchedule[] Week(Direction direction,int shift)
    {
        var week=new DaySchedule[7];
        for(int day=0;day<7;day++)
            week[day]=new DaySchedule(direction,day,new[]{ServicePeriod.Single((328+shift)*Minute),
                ServicePeriod.Single((331+shift)*Minute),ServicePeriod.Single((337+shift)*Minute)});
        return week;
    }
    static SavedLineSchedule Record(LineData line,bool legacy)
    {
        var ids=new uint[line.m_stops.Length];for(int i=0;i<ids.Length;i++) ids[i]=((ObjectData)line.m_stops[i].m_stop).m_objectID;
        bool dual=ids.Length==6;
        return new SavedLineSchedule(line.m_objectID,ids[0],dual?ids[3]:0,dual?3:-1,ids,legacy,
            Week(Direction.Down,0),dual?Week(Direction.Up,1):null,new LegacyTimetable[0],-1,-1);
    }
    static MemoryStream Save(params SavedLineSchedule[] records)
    {
        var file=new MemoryStream();file.WriteByte(42);
        byte[] fine=TimetableSnapshot.Encode(records);
        using(var envelope=new MemoryStream())
        {
            var w=new BinaryWriter(envelope); w.Write(0x31534247u);w.Write("Map");w.Write(Day.Ticks);
            w.Write(fine.Length);w.Write(fine);w.Write(0);w.Flush();SaveCarrier.Write(file,envelope.ToArray());
        }
        file.Position=1;return file;
    }
    static int Restore(GameState state,Stream file,string map,long ticks,out uint[] ids)
    {
        long before=file.Position;string error;
        int code=BusGameAdapter.RestoreOfflineTimetables(state,file,map,ticks,out ids,out error);
        Check(before==file.Position,"stream cursor");Check(code<0 ? ids.Length==0 && !String.IsNullOrEmpty(error) : error==null,"status");
        return code;
    }
    static void Boarding(LineData line,int stop,int at,int expected)
    {
        long actual;
        Check(BusDualDispatch.TryNextBoard(line,stop,Day.Ticks+at*Minute,-1,0,out actual),"handled");
        Check(actual==Day.Ticks+expected*Minute,"exact directional departure: "+actual);
    }
    public static void Main()
    {
        var validate = typeof(Calendar).GetMethod("ValidateServiceDayChange",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        Check(validate != null, "missing injected overnight validator");
        validate.Invoke(null, new object[] {
            new DaySchedule(Direction.Down, 1, new[] { new ServicePeriod(1380, 1440, 15) }),
            new DaySchedule(Direction.Down, 2, new[] { new ServicePeriod(0, 60, 15) }) });
        uint[] ids;
        var city=City();var single=Line(city,1,false);var dual=Line(city,2,true);var legacy=Line(city,3,false);
        var originals=single.m_timeTables;var legacyTables=legacy.m_timeTables;
        var other=City(); var otherLine=Line(other,99,false); var otherSave=Save(Record(otherLine,false));
        Check(Restore(other,otherSave,"Map",Day.Ticks,out ids)==1,"other city");
        var empty=Line(city,4,false);
        empty.m_complete=false;empty.m_stops=null;empty.m_depot=null;
        var pending=Line(city,5,true);pending.m_complete=false;
        var emptyRecord=new SavedLineSchedule(4,0,0,-1,new uint[0],false,Week(Direction.Down,0),null,
            new LegacyTimetable[0],-1,-1);
        var save=Save(Record(single,false),Record(dual,false),Record(legacy,true),emptyRecord,Record(pending,false));
        Check(Restore(city,save,"Map",Day.Ticks,out ids)==1 && ids.Length==3 && ids[0]==1 && ids[2]==3,"restored all");
        Check(BusDualDispatch.HasRoutingSchedule(single) && BusDualDispatch.HasRoutingSchedule(dual) &&
            !BusDualDispatch.HasRoutingSchedule(legacy) && legacy.m_timeTables==legacyTables,"modes");
        Boarding(single,1,332,337);Boarding(dual,1,327,328);Boarding(dual,4,327,329);
        long missing;Check(BusDualDispatch.TryNextBoard(single,-1,-1,-1,0,out missing) && missing==-1,"handled invalid stop");
        Check(BusDualDispatch.GetSchedule(empty,Direction.Down,1)==null &&
            BusDualDispatch.GetSchedule(pending,Direction.Down,1)==null &&
            !BusDualDispatch.HasRoutingSchedule(empty) && !BusDualDispatch.HasRoutingSchedule(pending),
            "empty or unfinished service published");
        var cursor=new SavedLineSchedule(4,0,0,-1,new uint[0],false,Week(Direction.Down,0),null,
            new LegacyTimetable[0],Day.Ticks,-1);
        Check(Restore(city,Save(Record(dual,false),cursor),"Map",Day.Ticks,out ids)<0,
            "unfinished line cannot restore a vehicle departure cursor");
        Boarding(dual,4,327,329);
        var vehicle=single.m_vehicles[0]; vehicle.m_depotVehicle=Blank<DepotData.Vehicle>();
        vehicle.m_depotVehicle.m_depot=single.m_depot;vehicle.m_departure=Day.Ticks+328*Minute;
        long time;vehicle.m_nextDeparture=0;
        Check(BusDualDispatch.TryVehicleDeparture(single,2,vehicle,Day.Ticks,out time) && time==Day.Ticks+329*Minute,"single vehicle offset");
        vehicle.m_nextDeparture=789;
        Check(Restore(city,save,"Map",Day.Ticks,out ids)==1,"repeat");Boarding(single,1,332,337);
        var depotPrefab=(DepotObject)dual.m_depot.m_prefabObject;
        var depotType=depotPrefab.m_type;depotPrefab.m_type=null;
        Check(Restore(city,save,"Map",Day.Ticks,out ids)==1 &&
            BusDualDispatch.HasUnverifiedOfflineDepotType(dual),"missing prefab type is explicit routing-only state");
        Boarding(dual,4,327,329);
        var beforeTypeFailure=single.m_timeTables;
        var wrongType=Blank<VehicleTypeObject>();wrongType.m_id="tram";depotPrefab.m_type=wrongType;
        Check(Restore(city,save,"Map",Day.Ticks,out ids)<0 && single.m_timeTables==beforeTypeFailure,
            "known depot type mismatch fails atomically");
        depotPrefab.m_type=null;
        var depotOwner=dual.m_depot.m_owner;dual.m_depot.m_owner=Blank<CompanyData>();
        Check(Restore(city,save,"Map",Day.Ticks,out ids)<0,"missing type cannot bypass owner");
        dual.m_depot.m_owner=depotOwner;
        dual.m_depot.m_objectID++;
        Check(Restore(city,save,"Map",Day.Ticks,out ids)<0,"missing type cannot bypass depot identity");
        dual.m_depot.m_objectID--;
        depotPrefab.m_type=depotType;
        Check(Restore(city,save,"Map",Day.Ticks,out ids)==1 &&
            !BusDualDispatch.HasUnverifiedOfflineDepotType(dual),"real prefab validation restored");
        var committed=single.m_timeTables;
        Check(Restore(city,save,"map",Day.Ticks,out ids)<0,"map");
        city.m_simulationTime=Day.AddTicks(1);
        Check(Restore(city,save,"Map",Day.Ticks+1,out ids)<0,"time");city.m_simulationTime=Day;
        var bad=save.ToArray();bad[1]^=64;Check(Restore(city,new MemoryStream(bad),"Map",Day.Ticks,out ids)<0,"digest");
        var originalStop=(ObjectData)dual.m_stops[1].m_stop;originalStop.m_objectID++;
        Check(Restore(city,save,"Map",Day.Ticks,out ids)<0,"second topology");originalStop.m_objectID--;
        Check(single.m_timeTables==committed && single.m_lastDeparture==123 && single.m_nextDeparture==456 &&
            single.m_vehicles[0]==vehicle && vehicle.m_nextDeparture==789,"failure is atomic");
        Boarding(dual,4,327,329);Boarding(otherLine,1,327,328);
        Check(Restore(city,new MemoryStream(new byte[]{42}),"Map",Day.Ticks,out ids)==0 &&
            ids.Length==0 && single.m_timeTables==originals && !BusDualDispatch.HasRoutingSchedule(dual),"native reset");
        Boarding(otherLine,1,327,328);
        System.Console.WriteLine("Offline restore fixtures passed.");
    }
}
