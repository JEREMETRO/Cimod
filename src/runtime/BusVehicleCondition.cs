using System;

namespace CIM2.Bus
{
    public static class BusVehicleCondition
    {
        internal const int BreakdownCondition = 67108864;
        private const int FullCondition = 1073741824;

        internal static int Project(int condition, int speed, long distance)
        {
            if (condition < 0 || condition > FullCondition || speed <= 0 || distance < 0) return -1;
            int rate = 131072 / speed;
            if (rate == 0) return condition;
            return distance > condition / rate ? 0 : condition - (int)(distance * rate);
        }

        const int CacheSize = 256;
        static readonly Route[] routes = new Route[CacheSize];
        static readonly long[] Missing = new long[0];

        sealed class Route
        {
            internal WeakReference Line;
            internal WeakReference[] Stops;
            internal WeakReference[] Paths;
            internal long[] Lengths;
        }

        static int Bucket(LineData line)
        {
            return (int)(line.m_objectID % CacheSize);
        }

        public static void Invalidate(LineData line)
        {
            if (line != null) routes[Bucket(line)] = null;
        }

        static long[] GetDistances(LineData line)
        {
            LineData.Stop[] stops = line.m_stops;
            int bucket = Bucket(line);
            Route cache = routes[bucket];
            bool matches = cache != null && Object.ReferenceEquals(cache.Line.Target,line) && cache.Stops.Length == stops.Length;
            for (int i=0; i<stops.Length; ++i)
            {
                LineData.Stop stop = stops[i], next = stops[(i+1)%stops.Length];
                if (stop == null || next == null || stop.m_stop == null || next.m_stop == null) return Missing;
                if (!Object.ReferenceEquals(stop.m_stop,next.m_stop) &&
                    (stop.m_pathDirty || stop.m_path == null || stop.m_path.Length == 0)) return Missing;
                if (stop.m_pathDirty && stop.m_path != null && stop.m_path.Length != 0) return Missing;
                matches = matches && Object.ReferenceEquals(cache.Stops[i].Target,stop.m_stop) &&
                    (cache.Paths[i] == null ? stop.m_path == null : stop.m_path != null && Object.ReferenceEquals(cache.Paths[i].Target,stop.m_path));
            }
            if (matches) return cache.Lengths;
            cache = new Route { Line=new WeakReference(line), Stops=new WeakReference[stops.Length],
                Paths=new WeakReference[stops.Length], Lengths=new long[stops.Length+1] };
            for (int i=0; i<stops.Length; ++i)
            {
                LineData.Stop stop = stops[i];
                cache.Stops[i] = new WeakReference(stop.m_stop);
                cache.Paths[i] = stop.m_path == null ? null : new WeakReference(stop.m_path);
                long length = stop.m_path == null || stop.m_path.Length == 0 ? 0 :
                    PhysicalLeg(stop.m_path, stop.m_stop, stops[(i+1)%stops.Length].m_stop);
                if (length < 0 || length > Int64.MaxValue-cache.Lengths[i]) return Missing;
                cache.Lengths[i+1] = cache.Lengths[i] + length;
            }
            routes[bucket] = cache;
            return cache.Lengths;
        }

        // Distances here are lane and turn lengths used by UpdatePosition,
        // independent of the traffic-delay costs used for timetable estimates.
        internal static long PhysicalLeg(RoadPathSegment[] path,IStopData start,IStopData end)
        {
            long total=0;
            for (int i=0;i<path.Length;i++)
            {
                RoadPathSegment segment=path[i];
                if (!ValidSegment(segment)) return -1;
                RoadData road=segment.m_road;
                bool first=i==0, last=i==path.Length-1;
                int left=segment.m_minLane,right=segment.m_maxLane;
                int entry=first ? start.GetLanePosition(road,false) : 0;
                int exit=last ? end.GetLanePosition(road,true) : 0;
                if (entry<0 || exit<0) return -1;
                int maximum=0;
                for (int laneIndex=left;laneIndex<=right;laneIndex++)
                {
                    RoadLane lane=road.m_lanes[laneIndex];
                    if (lane==null || lane.m_length<0) return -1;
                    maximum=Math.Max(maximum,lane.m_length);
                }
                if (first && last)
                {
                    int a=start.GetLaneIndex(road,false),b=end.GetLaneIndex(road,true);
                    if (a<0 || b<0 || a>=road.m_lanes.Length || b>=road.m_lanes.Length ||
                        road.m_lanes[a]==null || road.m_lanes[b]==null ||
                        entry>road.m_lanes[a].m_length || exit>road.m_lanes[b].m_length) return -1;
                    // For different lanes the two curvilinear coordinates need
                    // not share an origin; retain the whole road as an estimate.
                    if (a==b)
                    {
                        if (exit<entry) return -1;
                        maximum=exit-entry;
                    }
                }
                else if (first)
                {
                    int startLane=start.GetLaneIndex(road,false);
                    if (startLane<0 || startLane>=road.m_lanes.Length || road.m_lanes[startLane]==null ||
                        road.m_lanes[startLane].m_length<entry) return -1;
                    maximum=Math.Max(maximum,road.m_lanes[startLane].m_length)-entry;
                }
                else if (last)
                {
                    int endLane=end.GetLaneIndex(road,true);
                    if (endLane<0 || endLane>=road.m_lanes.Length || road.m_lanes[endLane]==null ||
                        road.m_lanes[endLane].m_length<exit) return -1;
                    maximum=exit;
                }
                total+=maximum;
                if (last) break;
                RoadPathSegment next=path[i+1];
                if (!ValidSegment(next)) return -1;
                int turn=-1;
                for (int j=left;j<=right;j++)
                    for (RoadLaneDestination d=road.m_lanes[j].m_destinations;d!=null;d=d.m_next)
                        if (Object.ReferenceEquals(d.m_road,next.m_road) &&
                            d.m_lane>=next.m_minLane && d.m_lane<=next.m_maxLane)
                            turn=Math.Max(turn,d.m_length);
                if (turn<0) return -1;
                total+=turn;
            }
            return total;
        }

        static bool ValidSegment(RoadPathSegment segment)
        {
            return segment!=null && segment.m_road!=null && segment.m_road.m_lanes!=null &&
                segment.m_minLane>=0 && segment.m_maxLane>=segment.m_minLane &&
                segment.m_maxLane<segment.m_road.m_lanes.Length;
        }
        // Reuse one prefix array for the entire native candidate scan.
        public static bool AllowsContinuation(LineData line, int index, int first, int last, ref long[] lengths)
        {
            if (line == null || line.m_stops == null || line.m_vehicles == null ||
                index < 0 || index >= line.m_vehicles.Length) return false;
            // Boats can navigate without road paths and use a separate movement model.
            if (line.m_type != null && line.m_type.m_waterVehicle) return true;
            LineData.Vehicle trip = line.m_vehicles[index];
            if (trip == null || trip.m_depotVehicle == null || trip.m_vehicle == null) return false;
            if (lengths == null) lengths = GetDistances(line);
            // Missing geometry cannot justify overriding the native candidate choice.
            if (lengths.Length == 0) return true;
            int from = trip.m_nextStopIndex - 1;
            if (from < 0 || from >= last || first <= 0 || first >= last || last >= lengths.Length-1) return false;
            if (line.m_stops[last].m_stoppedVehicle == trip && trip.m_waitingForPath == -1 &&
                trip.m_nextStopIndex == last) from = last;
            int unsettled = unchecked(trip.m_vehicle.m_distance - trip.m_lastDistance);
            if (unsettled < 0) return false;
            long distance = unsettled + (lengths[last]-lengths[from]) +
                (lengths[last]-lengths[first]) + (lengths[lengths.Length-1]-lengths[last]);
            DepotData.Vehicle bus = trip.m_depotVehicle;
            if (bus.m_cars == null || bus.m_cars.Length == 0)
                return bus.m_prefab != null && Project(bus.m_condition,bus.m_prefab.m_maxSpeed,distance) >= BreakdownCondition;
            int aggregate = 0;
            foreach (DepotData.Vehicle car in bus.m_cars)
            {
                if (car == null || car.m_prefab == null) return false;
                int projected = Project(car.m_condition,car.m_prefab.m_maxSpeed,distance);
                if (projected < 0) return false;
                aggregate += projected / bus.m_cars.Length;
            }
            return aggregate >= BreakdownCondition;
        }
    }
}
