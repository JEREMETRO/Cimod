using System;
using System.Reflection;
using System.Runtime.Serialization;
using CIM2.Bus;

public static class BusDepotTransferHarness
{
    static T Blank<T>() where T : class
    {
        return (T)FormatterServices.GetUninitializedObject(typeof(T));
    }
    static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
    }
    sealed class City
    {
        public DepotData A = Blank<DepotData>(), B = Blank<DepotData>();
        public GameState State = Blank<GameState>();
        public DepotData.Vehicle Bus, Local;
        public LineData.Vehicle Trip = Blank<LineData.Vehicle>();
        public VehicleObject Prefab = Blank<VehicleObject>();
        public City()
        {
            CompanyData owner = Blank<CompanyData>();
            VehicleTypeObject type = Blank<VehicleTypeObject>();
            type.m_id = "bus";
            State.m_simulationTime = new DateTime(2026,12,1,6,0,0);
            uint id=20;
            foreach (DepotData depot in new DepotData[] { A, B })
            {
                depot.m_objectID=id--;
                depot.m_gameState=State; depot.m_owner=owner; depot.m_capacity=8;
                DepotObject depotPrefab=Blank<DepotObject>();
                depotPrefab.m_type=type; depot.m_prefabObject=depotPrefab;
            }
            Prefab.m_type=type; Prefab.m_sizeClass=VehicleObject.SizeClass.Medium;
            A.InsertVehicle(-1,Prefab,null,7,784);
            B.InsertVehicle(-1,Prefab,null,7,39);
            Bus=A.m_vehicles[0]; Local=B.m_vehicles[0];
            Bus.m_name="same passenger bus"; Bus.m_condition=900000000;
            Local.m_condition=200000000;
            Check(Object.ReferenceEquals(A.DepartVehicle(VehicleObject.SizeClass.None,0,false),Bus),"native origin dispatch");
            Bus.m_lineVehicle=Trip; Trip.m_depotVehicle=Bus;
            // Deliberately stale destination next-ID collides with existing bus.
            B.m_nextID=7;
            A.m_outOfVehicles=1; B.m_outOfVehicles=2;
            State.m_simulationTime=State.m_simulationTime.AddMinutes(32);
        }
    }
    static void Refuse(City city, DepotData source, DepotData target, string label)
    {
        string error;
        DepotData.Vehicle[] first=city.A.m_vehicles, second=city.B.m_vehicles;
        Check(!DepotTransfer.TryArrive(source,target,city.Bus,out error) && !String.IsNullOrEmpty(error),label);
        Check(first==city.A.m_vehicles && second==city.B.m_vehicles &&
              city.A.m_totalVehicles==1 && city.B.m_totalVehicles==1 &&
              city.A.m_freeVehicles==0 && city.B.m_freeVehicles==1 &&
              city.Bus.m_id==7 && city.Bus.m_entryTime==-1 &&
              city.Bus.m_depot==city.A && city.Bus.m_lineVehicle==city.Trip,label+" kept in-flight state");
    }
    static void TrainTransfer(string failMethod)
    {
        City city=new City();
        city.Prefab.m_type.m_id="metro";
        // Keep unrelated vehicles before and between the persistent train members.
        int[] sizes={4,5,6,4};
        for(int i=0;i<sizes.Length;i++)
        {
            var prefab=Blank<VehicleObject>();
            prefab.m_type=city.Prefab.m_type;prefab.m_sizeClass=(VehicleObject.SizeClass)sizes[i];
            city.A.InsertVehicle(-1,prefab,null,11+i,250+i);
        }
        const uint config=1U | (2U<<2) | (3U<<4) | (1U<<6);
        var train=city.A.DepartVehicle(VehicleObject.SizeClass.None,config,false);
        Check(train!=null && train.m_id==-1 && train.m_cars.Length==4,"native custom consist");
        var members=train.m_cars;
        var trip=Blank<LineData.Vehicle>();
        trip.m_depotVehicle=train;train.m_lineVehicle=trip;
        foreach(var car in members)car.m_lineVehicle=trip;
        var first=city.A.m_vehicles;var second=city.B.m_vehicles;
        int beforeId=city.B.m_nextID;
        int[] ids=new int[members.Length];
        for(int i=0;i<ids.Length;i++)ids[i]=members[i].m_id;
        string error;
        city.B.m_capacity=2;
        Check(!DepotTransfer.TryArrive(city.A,city.B,train,out error) && city.B.m_tooManyVehicles &&
            city.A.m_vehicles==first && city.B.m_vehicles==second,"two locomotives need two free receiving slots");
        city.B.m_capacity=3;
        if(failMethod!=null)
        {
            typeof(DepotData).GetField("TestFail"+failMethod).SetValue(null,2);
            Check(!DepotTransfer.TryArrive(city.A,city.B,train,out error) && city.A.m_vehicles==first &&
                city.B.m_vehicles==second && city.B.m_nextID==beforeId && train.m_lineVehicle==trip &&
                train.m_entryTime==-1 && city.A.m_totalVehicles==3 && city.A.m_freeVehicles==0 &&
                city.B.m_totalVehicles==1 && city.B.m_freeVehicles==1,"rollback during second member "+failMethod);
            for(int i=0;i<members.Length;i++)Check(members[i].m_depot==city.A && members[i].m_id==ids[i] &&
                members[i].m_entryTime==-1 && members[i].m_lineVehicle==trip,"restore individual member state");
        }
        Check(DepotTransfer.TryArrive(city.A,city.B,train,out error),error);
        Check(city.A.m_vehicles.Length==1 && city.A.m_vehicles[0]==city.Bus && city.A.m_totalVehicles==1 &&
            city.B.m_totalVehicles==3 && city.B.m_freeVehicles==3 && city.B.m_vehicles.Length==5,
            "transfer all purchased vehicles and count only locomotives");
        for(int i=0;i<members.Length;i++)Check(members[i].m_depot==city.B && members[i].m_lineVehicle==null &&
            members[i].m_entryTime==city.State.m_simulationTime.Ticks && city.B.GetVehicleIndex(members[i].m_id)>=0 &&
            members[i].m_number>=250 && members[i].m_number<=253,"preserve each purchased inventory object");
        Check(DepotTransfer.TryArrive(city.A,city.B,train,out error) && city.B.m_vehicles.Length==5,"repeat completed consist handling");
        var rebuilt=city.B.DepartVehicle(VehicleObject.SizeClass.None,config,false);
        Check(rebuilt!=null && rebuilt!=train && rebuilt.m_cars.Length==4,"native re-formation at opposite depot");
        for(int i=0;i<sizes.Length;i++)Check((int)rebuilt.m_cars[i].m_prefab.m_sizeClass==sizes[i],"requested consist configuration");
        Check(!DepotTransfer.TryArrive(city.A,city.B,train,out error),"stale completed wrapper cannot steal redeparted cars");
        Check(DepotTransfer.TryArrive(city.B,city.A,rebuilt,out error) && city.A.m_totalVehicles==3 &&
            city.B.m_totalVehicles==1,"return native re-formed consist");
    }
    static int Main(string[] args)
    {
        try { Run(args);return 0; }
        catch(Exception ex){System.Console.Error.WriteLine(ex);return 1;}
    }
    static void Run(string[] args)
    {
        if (args.Length>0)
        {
            foreach(string method in new string[]{"RemoveVehicle","InsertVehicle"})
            {
                City trial=new City();
                FieldInfo seam=typeof(DepotData).GetField("TestFail"+method);
                seam.SetValue(null,1);
                Refuse(trial,trial.A,trial.B,"fault after "+method);
                Check(trial.A.m_nextID==8 && trial.B.m_nextID==7 &&
                      trial.A.m_outOfVehicles==1 && trial.B.m_outOfVehicles==2,"restored counters");
                seam.SetValue(null,0);
                string fault;
                Check(DepotTransfer.TryArrive(trial.A,trial.B,trial.Bus,out fault),"retry after "+method);
                TrainTransfer(method);
            }
            System.Console.WriteLine("PASS native Remove/Insert post-mutation exceptions restore both rosters, references and counters; retry");
            return;
        }
        City c=new City();
        long bought=c.Bus.m_purchaseTime;
        string error;
        Check(DepotTransfer.TryArrive(c.A,c.B,c.Bus,out error) && error==null,"first transfer");
        Check(c.A.m_totalVehicles==0 && c.A.m_freeVehicles==0 && c.A.m_vehicles.Length==0,"origin");
        Check(c.B.m_totalVehicles==2 && c.B.m_freeVehicles==2 &&
              c.Bus.m_depot==c.B && c.Bus.m_entryTime==c.State.m_simulationTime.Ticks &&
              c.Bus.m_lineVehicle==null && c.Bus.m_id==8 && c.B.m_nextID==9 &&
              c.B.GetVehicleIndex(7)==0 && c.B.GetVehicleIndex(8)==1,"arrival and local identity");
        Check(c.Bus.m_number==784 && c.Bus.m_name=="same passenger bus" &&
              c.Bus.m_condition==900000000 && c.Bus.m_purchaseTime==bought,"unchanged vehicle");
        c.B.m_capacity=2;
        Check(DepotTransfer.TryArrive(c.A,c.B,c.Bus,out error) && c.B.m_freeVehicles==2 &&
              c.B.m_totalVehicles==2 && c.B.m_nextID==9,"idempotent with already full depot");
        Check(c.B.DepartVehicle(VehicleObject.SizeClass.None,0,false)==c.Bus,"receiving depot dispatch");
        Check(!DepotTransfer.TryArrive(c.A,c.B,c.Bus,out error) && c.Bus.m_entryTime==-1,"late stale callback");
        Check(DepotTransfer.TryArrive(c.B,c.A,c.Bus,out error) && c.A.m_vehicles[0]==c.Bus &&
              c.A.m_freeVehicles==1 && c.B.m_freeVehicles==1,"return trip / opposite lock order");
        c=new City(); c.B.m_capacity=1; Refuse(c,c.A,c.B,"full"); Check(c.B.m_tooManyVehicles,"full warning");
        c=new City(); Refuse(c,c.A,c.A,"same depot");
        c=new City(); c.B.m_owner=Blank<CompanyData>(); Refuse(c,c.A,c.B,"other company");
        c=new City(); c.B.m_gameState=Blank<GameState>(); Refuse(c,c.A,c.B,"other world");
        c=new City(); c.A.m_vehicles=null; Refuse(c,c.A,c.B,"empty origin roster");
        c=new City(); c.A.m_vehicles=new DepotData.Vehicle[]{c.Local}; Refuse(c,c.A,c.B,"foreign origin member");
        c=new City(); var incompatible=Blank<VehicleTypeObject>();incompatible.m_id="tram";
        ((DepotObject)c.B.m_prefabObject).m_type=incompatible;Refuse(c,c.A,c.B,"foreign transport mode");
        c=new City(); c.Bus.m_cars=new DepotData.Vehicle[]{c.Local}; Refuse(c,c.A,c.B,"composite");
        c=new City(); c.B.m_nextID=Int32.MaxValue; Refuse(c,c.A,c.B,"local id overflow");
        TrainTransfer(null);
        foreach(string mode in new[]{"bus","trolley","tram","waterbus","metro","monorail"})
        {
            c=new City();c.Prefab.m_type.m_id=mode;
            Check(DepotTransfer.TryArrive(c.A,c.B,c.Bus,out error),"ordinary vehicle of mode "+mode);
        }
        System.Console.WriteLine("PASS real native ordinary bus: inventory, id collision, public pool, retry, capacity, wrong depot/world/company/mode");
    }
}
