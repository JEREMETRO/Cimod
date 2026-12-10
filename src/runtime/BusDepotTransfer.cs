using System;
using System.Collections.Generic;

namespace CIM2.Bus
{
    public static class DepotTransfer
    {
        // Call on the simulation thread after passenger unloading and physical
        // depot arrival. The caller owns the single native LineData.RemoveVehicle.
        public static bool TryArrive(DepotData source, DepotData destination,
            DepotData.Vehicle bus, out string error)
        {
            error = null;
            if (source == null || destination == null || bus == null || source == destination)
                return Fail("A transfer requires two distinct depots and a vehicle.", out error);
            uint sourceId = source.m_objectID, destinationId = destination.m_objectID;
            if (sourceId == 0 || destinationId == 0 || sourceId == destinationId)
                return Fail("Depot object identities are unavailable or identical.", out error);
            DepotData first = sourceId < destinationId ? source : destination;
            DepotData second = sourceId < destinationId ? destination : source;
            lock (first) lock (second)
            {
                if (source.m_objectID != sourceId || destination.m_objectID != destinationId ||
                    Object.ReferenceEquals(source.m_gameState, null) ||
                    !Object.ReferenceEquals(source.m_gameState, destination.m_gameState) ||
                    !(source.m_owner is CompanyData) || source.m_owner != destination.m_owner)
                    return Fail("The depots must belong to the same company and world.", out error);
                VehicleTypeObject type = Object.ReferenceEquals(bus.m_prefab, null) ? null : bus.m_prefab.m_type;
                if (!MatchesType(source, type) || !MatchesType(destination, type))
                    return Fail("The vehicle and both depots must serve the same transport mode.", out error);
                if (bus.m_cars != null && bus.m_cars.Length != 0)
                    return MoveConsist(source, destination, bus, type, out error);
                if ((int)bus.m_prefab.m_sizeClass < 0 || (int)bus.m_prefab.m_sizeClass > 4)
                    return Fail("An individual rail carriage must arrive as part of its native consist.", out error);
                int sourceSlot = UniqueSlot(source.m_vehicles, bus);
                int destinationSlot = UniqueSlot(destination.m_vehicles, bus);
                if (bus.m_depot == destination && sourceSlot == -1 && destinationSlot >= 0 &&
                    bus.m_lineVehicle == null && bus.m_entryTime >= 0)
                    return true;
                if (bus.m_depot != source || sourceSlot < 0 || destinationSlot != -1 ||
                    bus.m_entryTime != -1 || source.m_freeVehicles < 0 ||
                    source.m_totalVehicles <= source.m_freeVehicles ||
                    destination.m_freeVehicles < 0 || destination.m_totalVehicles < destination.m_freeVehicles ||
                    destination.m_totalVehicles == Int32.MaxValue)
                    return Fail("Vehicle ownership, in-flight status or depot counts are inconsistent.", out error);
                if (destination.m_freeVehicles >= destination.m_capacity)
                {
                    destination.m_tooManyVehicles = true;
                    return Fail("The receiving depot is full.", out error);
                }
                int localId;
                if (!TryNextId(destination, out localId))
                    return Fail("No valid receiving-depot vehicle ID is available.", out error);

                DepotState beforeSource = new DepotState(source);
                DepotState beforeDestination = new DepotState(destination);
                int previousId = bus.m_id;
                long previousEntry = bus.m_entryTime;
                LineData.Vehicle previousTrip = bus.m_lineVehicle;
                try
                {
                    // For a single inventory unit this clears only its line pointer,
                    // records the time and updates source counters. This keeps
                    // RemoveVehicle out of its active-line/physical removal path.
                    source.EnterVehicle(bus);
                    long arrival = bus.m_entryTime;
                    source.RemoveVehicle(sourceSlot);
                    bus.m_id = localId;
                    destination.InsertVehicle(-1, bus.m_prefab, bus, localId, bus.m_number);
                    bus.m_entryTime = arrival;
                    destination.m_tooManyVehicles = false;
                    return true;
                }
                catch (Exception ex)
                {
                    // These native methods replace arrays, leaving their original
                    // contents intact. Composite vehicles are excluded above.
                    beforeSource.Restore(source);
                    beforeDestination.Restore(destination);
                    bus.m_depot = source;
                    bus.m_id = previousId;
                    bus.m_entryTime = previousEntry;
                    bus.m_lineVehicle = previousTrip;
                    return Fail("Depot transfer rolled back: " + ex.Message, out error);
                }
            }
        }

        public static bool IsSupportedType(VehicleTypeObject type)
        {
            return !Object.ReferenceEquals(type, null) && !String.IsNullOrEmpty(type.m_id);
        }
        public static bool MatchesType(DepotData depot, VehicleTypeObject type)
        {
            DepotObject prefab = depot == null ? null : depot.m_prefabObject as DepotObject;
            return !Object.ReferenceEquals(prefab, null) && SameType(prefab.m_type, type);
        }
        static bool SameType(VehicleTypeObject a, VehicleTypeObject b)
        {
            return IsSupportedType(a) && IsSupportedType(b) && a.m_id == b.m_id;
        }

        struct VehicleState
        {
            readonly DepotData.Vehicle vehicle;
            readonly DepotData depot;
            readonly int id;
            readonly long entry;
            readonly LineData.Vehicle trip;
            public VehicleState(DepotData.Vehicle v)
            {
                vehicle=v; depot=v.m_depot; id=v.m_id; entry=v.m_entryTime; trip=v.m_lineVehicle;
            }
            public void Restore()
            {
                vehicle.m_depot=depot; vehicle.m_id=id; vehicle.m_entryTime=entry; vehicle.m_lineVehicle=trip;
            }
        }

        // The native trip has a temporary wrapper, id -1, over up to sixteen
        // individually purchased cars. EnterVehicle removes the wrapper while
        // leaving the members in the source roster. Only class 4 costs a slot.
        static bool MoveConsist(DepotData source, DepotData destination, DepotData.Vehicle train,
            VehicleTypeObject type, out string error)
        {
            error=null;
            DepotData.Vehicle[] cars=train.m_cars;
            if(cars.Length>16 || train.m_id!=-1 || train.m_depot!=source || source.m_vehicles==null)
                return Fail("Invalid native train or source depot.",out error);
            int wrapperSlot=UniqueSlot(source.m_vehicles,train);
            if(UniqueSlot(destination.m_vehicles,train)!=-1)
                return Fail("The temporary train wrapper cannot belong to the receiving depot.",out error);
            bool alreadyArrived=train.m_entryTime>=0 && train.m_lineVehicle==null && wrapperSlot==-1;
            if(!alreadyArrived && (train.m_entryTime!=-1 || wrapperSlot<0))
                return Fail("Train wrapper is not in flight.",out error);
            var memberIndex=new Dictionary<DepotData.Vehicle,int>(cars.Length);
            int powered=0;
            for(int i=0;i<cars.Length;i++)
            {
                DepotData.Vehicle car=cars[i];
                if(car==null || car==train || car.m_id<0 || memberIndex.ContainsKey(car) ||
                    Object.ReferenceEquals(car.m_prefab,null) || !SameType(car.m_prefab.m_type,type) ||
                    (car.m_cars!=null && car.m_cars.Length!=0))
                    return Fail("The train contains an invalid or repeated member.",out error);
                int size=(int)car.m_prefab.m_sizeClass;
                if(size<4 || size>6 || car.m_depot!=(alreadyArrived ? destination : source) ||
                    car.m_entryTime!=(alreadyArrived ? train.m_entryTime : -1) ||
                    (car.m_lineVehicle!=null && car.m_lineVehicle!=train.m_lineVehicle))
                    return Fail("Train member ownership or running state is inconsistent.",out error);
                if(size==4)powered++;
                memberIndex.Add(car,i);
            }
            var slots=new int[cars.Length];
            int found=0;
            DepotData.Vehicle[] owned=alreadyArrived ? destination.m_vehicles : source.m_vehicles;
            DepotData.Vehicle[] foreign=alreadyArrived ? source.m_vehicles : destination.m_vehicles;
            if(owned==null)return Fail("Missing train inventory.",out error);
            for(int i=0;i<owned.Length;i++)
            {
                int index;
                if(owned[i]==null)return Fail("Invalid depot inventory slot.",out error);
                if(!memberIndex.TryGetValue(owned[i],out index))continue;
                if(slots[index]!=0)return Fail("Repeated car in the depot roster.",out error);
                slots[index]=i+1;
                found++;
            }
            if(found!=cars.Length)return Fail("Train members are missing from the depot roster.",out error);
            var ids=new Dictionary<int,bool>();
            if(foreign!=null)
                foreach(DepotData.Vehicle resident in foreign)
                {
                    if(resident==null || memberIndex.ContainsKey(resident))return Fail("Car in both depots.",out error);
                    if(!alreadyArrived)ids[resident.m_id]=true;
                }
            if(alreadyArrived)return true;
            if(source.m_freeVehicles<0 || (long)source.m_totalVehicles-source.m_freeVehicles<powered ||
                destination.m_freeVehicles<0 || destination.m_totalVehicles<destination.m_freeVehicles ||
                (long)destination.m_totalVehicles+powered>Int32.MaxValue)
                return Fail("Train depot counts are inconsistent.",out error);
            if(destination.m_freeVehicles>=destination.m_capacity ||
                (long)destination.m_freeVehicles+powered>destination.m_capacity)
            {
                destination.m_tooManyVehicles=true;
                return Fail("The receiving depot has insufficient locomotive capacity.",out error);
            }
            int id=destination.m_nextID;
            var newIds=new int[cars.Length];
            var beforeCars=new VehicleState[cars.Length];
            for(int i=0;i<cars.Length;i++)
            {
                while(id>=0 && id<Int32.MaxValue && ids.ContainsKey(id))id++;
                if(id<0 || id==Int32.MaxValue)return Fail("Receiving-depot vehicle IDs are exhausted.",out error);
                newIds[i]=id++;
                beforeCars[i]=new VehicleState(cars[i]);
                int originalSlot=slots[i]-1;
                slots[i]=originalSlot>wrapperSlot ? originalSlot-1 : originalSlot;
            }
            Array.Sort(slots);
            DepotState beforeSource=new DepotState(source),beforeDestination=new DepotState(destination);
            VehicleState beforeTrain=new VehicleState(train);
            try
            {
                source.EnterVehicle(train);
                for(int i=slots.Length-1;i>=0;i--)source.RemoveVehicle(slots[i]);
                for(int i=0;i<cars.Length;i++)
                {
                    DepotData.Vehicle car=cars[i];
                    car.m_id=newIds[i];
                    destination.InsertVehicle(-1,car.m_prefab,car,newIds[i],car.m_number);
                    car.m_entryTime=train.m_entryTime;
                }
                destination.m_tooManyVehicles=false;
                return true;
            }
            catch(Exception ex)
            {
                beforeSource.Restore(source); beforeDestination.Restore(destination); beforeTrain.Restore();
                for(int i=0;i<beforeCars.Length;i++)beforeCars[i].Restore();
                return Fail("Train transfer rolled back: "+ex.Message,out error);
            }
        }

        // Invoked only at a transfer, never on a per-tick per-vehicle scan.
        static int UniqueSlot(DepotData.Vehicle[] roster, DepotData.Vehicle bus)
        {
            int slot = -1;
            if (roster != null)
                for (int i = 0; i < roster.Length; i++)
                    if (roster[i] == bus)
                    {
                        if (slot >= 0) return -2;
                        slot = i;
                    }
            return slot;
        }

        static bool TryNextId(DepotData depot, out int id)
        {
            id = depot.m_nextID;
            if (id < 0 || id == Int32.MaxValue) return false;
            DepotData.Vehicle[] roster = depot.m_vehicles;
            if (roster == null) return true;
            bool collision = false;
            for (int i = 0; i < roster.Length; i++)
            {
                if (roster[i] == null) return false;
                if (roster[i].m_id == id) collision = true;
            }
            if (!collision) return true;

            // Older or edited rosters can have a stale next-ID cursor. Visit
            // the roster once to skip any contiguous run without quadratic work.
            Dictionary<int, bool> used = new Dictionary<int, bool>(roster.Length);
            foreach (DepotData.Vehicle resident in roster) used[resident.m_id] = true;
            while (id < Int32.MaxValue && used.ContainsKey(id)) id++;
            return id < Int32.MaxValue;
        }

        static bool Fail(string message, out string error)
        {
            error = message;
            return false;
        }

        struct DepotState
        {
            readonly DepotData.Vehicle[] roster;
            readonly int total, free, nextId, outOfVehicles;
            readonly bool tooMany;

            public DepotState(DepotData depot)
            {
                roster = depot.m_vehicles;
                total = depot.m_totalVehicles;
                free = depot.m_freeVehicles;
                nextId = depot.m_nextID;
                outOfVehicles = depot.m_outOfVehicles;
                tooMany = depot.m_tooManyVehicles;
            }

            public void Restore(DepotData depot)
            {
                depot.m_vehicles = roster;
                depot.m_totalVehicles = total;
                depot.m_freeVehicles = free;
                depot.m_nextID = nextId;
                depot.m_outOfVehicles = outOfVehicles;
                depot.m_tooManyVehicles = tooMany;
            }
        }
    }
}
