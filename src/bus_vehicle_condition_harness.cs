using System;
public class RoadPathSegment { public RoadData m_road; public int m_minLane,m_maxLane; }
public class RoadData { public RoadLane[] m_lanes; }
public class RoadLane { public int m_length; public RoadLaneDestination m_destinations; }
public class RoadLaneDestination { public RoadData m_road; public int m_lane,m_length; public RoadLaneDestination m_next; }
public class VehicleObject { public int m_maxSpeed; }
public class VehicleTypeObject { public bool m_waterVehicle; }
public class VehicleData { public int m_distance; }
public class DepotData {
    public class Vehicle { public VehicleObject m_prefab; public int m_condition; public Vehicle[] m_cars; }
}
public class LineData {
    public VehicleTypeObject m_type; public uint m_objectID; public Stop[] m_stops; public Vehicle[] m_vehicles;
    public class Stop {
        public IStopData m_stop; public RoadPathSegment[] m_path; public bool m_pathDirty;
        public uint Length; public Vehicle m_stoppedVehicle;
    }
    public class Vehicle {
        public DepotData.Vehicle m_depotVehicle; public VehicleData m_vehicle;
        public int m_nextStopIndex, m_waitingForPath, m_lastDistance;
    }
}
public interface IStopData { int GetLaneIndex(RoadData road,bool end); int GetLanePosition(RoadData road,bool end); }
namespace CIM2.Bus {
    public static class ConditionHarness {
        static int reads;
        class Stop : IStopData {
            public int Entry, Exit=10;
            public int GetLanePosition(RoadData road,bool end) { reads++; return end ? Exit : Entry; }
            public int GetLaneIndex(RoadData road,bool end) {return 0;}
        }
        static RoadPathSegment Segment(int length) {
            return new RoadPathSegment {m_road=new RoadData {m_lanes=new RoadLane[]{new RoadLane {m_length=length}}}};
        }
        static DepotData.Vehicle Car(int condition,int speed) {
            return new DepotData.Vehicle { m_condition=condition,m_prefab=new VehicleObject {m_maxSpeed=speed} };
        }
        static void Check(bool ok,string title) { if (!ok) throw new Exception(title); }
        static bool Allowed(LineData line) { long[] cache=null; return BusVehicleCondition.AllowsContinuation(line,0,1,3,ref cache); }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static WeakReference[] AbandonWorld(LineData template)
        {
            var stop=new Stop();
            var path=new RoadPathSegment[]{Segment(10)};
            var line=new LineData {m_objectID=17,m_stops=new LineData.Stop[5],m_vehicles=template.m_vehicles};
            for(int i=0;i<5;i++) line.m_stops[i]=new LineData.Stop {m_stop=stop,m_path=path,Length=10};
            Allowed(line);
            return new WeakReference[]{new WeakReference(line),new WeakReference(stop),new WeakReference(path)};
        }
        public static void Main() {
            int floor=BusVehicleCondition.BreakdownCondition;
            Check(BusVehicleCondition.Project(1000,30000,10)==960,"integer divide first");
            Check(BusVehicleCondition.Project(1000,1,long.MaxValue)==0,"saturating projection");
            var a=Segment(100); var b=Segment(90);
            a.m_road.m_lanes[0].m_destinations=new RoadLaneDestination {m_road=b.m_road,m_length=17};
            var src=new Stop {Entry=23}; var dst=new Stop {Exit=41};
            Check(BusVehicleCondition.PhysicalLeg(new RoadPathSegment[]{a,b},src,dst)==135,"partial lanes plus physical turn");
            a.m_road.m_lanes[0].m_destinations=null;
            Check(BusVehicleCondition.PhysicalLeg(new RoadPathSegment[]{a,b},src,dst)<0,"missing road connection");
            reads=0;
            var depot=new Stop(); var terminal=new Stop(); var other=new Stop();
            var ids=new Stop[]{depot,terminal,other,terminal,depot};
            var line=new LineData {m_stops=new LineData.Stop[5]};
            for(int i=0;i<5;i++)line.m_stops[i]=new LineData.Stop {m_stop=ids[i],
                m_path=i<4 ? new RoadPathSegment[]{Segment(10)}:null,Length=10};
            var trip=new LineData.Vehicle {m_nextStopIndex=3,m_waitingForPath=-1,m_vehicle=new VehicleData {m_distance=12},m_lastDistance=10,
                m_depotVehicle=Car(floor+42,131072)};
            line.m_vehicles=new LineData.Vehicle[]{trip};
            Check(Allowed(line),"exact threshold, closed depot zero leg");
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            trip.m_depotVehicle.m_condition--;
            Check(!Allowed(line),"one below projected threshold");
            Check(reads==8,"geometry reused across scans");
            line.m_stops[3].m_stoppedVehicle=trip;
            Check(Allowed(line),"at terminal no active leg");
            trip.m_depotVehicle.m_cars=new DepotData.Vehicle[]{Car(floor+32+1,131072),Car(floor+32-1,131072)};
            Check(!Allowed(line),"divide each car then add");
            trip.m_depotVehicle.m_cars[1].m_condition+=1;
            Check(Allowed(line),"aggregate exactly threshold");
            line.m_stops[1].m_pathDirty=true; Check(Allowed(line),"dirty geometry retains native eligibility");
            line.m_stops[1].m_pathDirty=false; line.m_stops[1].m_path=null; Check(Allowed(line),"unknown distance retains native eligibility");
            other.Exit=10000; line.m_stops[1].m_path=new RoadPathSegment[]{Segment(10000)};
            Check(!Allowed(line),"new path changes projection");
            line.m_type=new VehicleTypeObject {m_waterVehicle=true};
            Check(Allowed(line),"water keeps native eligibility");
            WeakReference[] abandoned=AbandonWorld(line);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            foreach(WeakReference reference in abandoned) Check(!reference.IsAlive,"cache released world");
            Console.WriteLine("Condition and continuation checks passed.");
        }
    }
}
