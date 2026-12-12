using System;

namespace CIM2.Bus
{
    public static class BusVehicleNeeds
    {
        const long Week = 7 * TimeSpan.TicksPerDay;

        // Each published timetable owns this cache. The two panels read and
        // refresh it on the UI thread without touching the dispatch cursors.
        internal sealed class Cache
        {
            public RoadPathSegment[][] Paths;
            public IStopData[] Stops;
            public long LoopDuration, DownLead;
            public int Speed, StopTime, FrameTime, Top, Average1024;
            public int DownTop, UpTop, DownAverage1024, UpAverage1024;
        }

        public static bool SameTopology(LineData actual, LineData temporary)
        {
            if (actual == null || temporary == null || !actual.m_complete || !temporary.m_complete)
                return false;
            LineData.Stop[] live = actual.m_stops, draft = temporary.m_stops;
            if (live == null || draft == null || live.Length != draft.Length)
                return false;
            for (int i = 0; i < live.Length; ++i)
                if (live[i] == null || draft[i] == null || live[i].m_stop == null ||
                    !Object.ReferenceEquals(live[i].m_stop, draft[i].m_stop))
                    return false;
            return true;
        }

        public static bool TryCalculate(LineData line, long loopDuration, out int top, out int average1024)
        {
            return BusDualDispatch.TryCalculateVehicleNeeds(line, loopDuration, out top, out average1024);
        }

        public static bool TryCalculateDirection(LineData line, Direction direction, long loopDuration,
            out int top, out int average1024)
        {
            return BusDualDispatch.TryCalculateDirectionalVehicleNeeds(line,direction,loopDuration,out top,out average1024);
        }

        public static bool ServesDepot(LineData line,DepotData depot)
        {
            Direction direction;
            return BusDualDispatch.TryDirectionAtDepot(line,depot,out direction) ||
                (line!=null && Object.ReferenceEquals(line.m_depot,depot));
        }

        public static string NameForDepot(string name,LineData line,DepotData depot)
        {
            Direction direction;
            if (!BusDualDispatch.TryDirectionAtDepot(line,depot,out direction)) return name;
            return name + (direction == Direction.Down
                ? TimetableText.Local("下行", " Outbound") : TimetableText.Local("上行", " Inbound"));
        }

        public static int RunningForDepot(LineData line,DepotData depot,int nativeCount)
        {
            Direction direction;
            if(!BusDualDispatch.TryDirectionAtDepot(line,depot,out direction))return nativeCount;
            int count=0;
            if(line.m_vehicles!=null)foreach(LineData.Vehicle trip in line.m_vehicles)
                if(trip!=null && trip.m_depotVehicle!=null && Object.ReferenceEquals(trip.m_depotVehicle.m_depot,depot))count++;
            return count;
        }

        public static int NeedForDepot(LineData line,DepotData depot)
        {
            Direction direction;int top,average;
            if(!BusDualDispatch.TryDirectionAtDepot(line,depot,out direction))return line.m_vehiclesNeededTop;
            return TryCalculateDirection(line,direction,line.m_estimatedDuration,out top,out average)?top:-1;
        }

        public static string CountsForDepot(string nativeCounts,LineData line,DepotData depot,int running,int needed)
        {
            Direction direction;
            return needed<0 && BusDualDispatch.TryDirectionAtDepot(line,depot,out direction)
                ? "[A0A0A0]" + running.ToString() + " / " + TimetableText.Local("待估算", "Pending estimate") + "[-]" : nativeCounts;
        }

        internal static bool Calculate(LineData line, LineData.Stop[] stops, int split,
            BusDualDispatch.Phase[] down, BusDualDispatch.Phase[] up, Cache cache, long loopDuration,
            out int top, out int average1024)
        {
            top = average1024 = 0;
            if (down.Length == 0 && up.Length == 0)
                return true;

            VehicleTypeObject type = line.m_type;
            int frameTime = line.m_gameState.m_frameTimeSpan;
            long downLead = line.m_departureOffset;
            if (Object.ReferenceEquals(type, null) || type.m_averageSpeed <= 0 ||
                type.m_stopTime < 0 || frameTime <= 0 || downLead < 0)
                return false;

            bool matches = cache.Paths != null && cache.LoopDuration == loopDuration &&
                cache.DownLead == downLead && cache.Speed == type.m_averageSpeed &&
                cache.StopTime == type.m_stopTime && cache.FrameTime == frameTime;
            for (int i = 0; i < stops.Length; ++i)
            {
                LineData.Stop stop = stops[i];
                if (stop == null || stop.m_stop == null || stop.m_pathDirty ||
                    stop.m_path == null || stop.m_path.Length == 0)
                    return false;
                matches = matches && cache.Paths[i] == stop.m_path &&
                    Object.ReferenceEquals(cache.Stops[i], stop.m_stop);
            }
            if (matches)
            {
                top = cache.Top;
                average1024 = cache.Average1024;
                return true;
            }

            // The panels' original loop estimate is rounded to five minutes.
            // Estimate instead each depot-to-depot leg with its own path length
            // and intermediate stop dwell, including both deadhead portions.
            long downDuration = Duration(line, stops, 0, split, type, frameTime);
            long upDuration = Duration(line, stops, split, stops.Length, type, frameTime);
            long upLead = BusDualDispatch.NativeLead(line, split);
            if (downDuration <= 0 || upDuration <= 0 || upLead < 0 ||
                !Occupancy(down, up, downLead, upLead, downDuration, upDuration, out top, out average1024))
                return false;
            var empty=new BusDualDispatch.Phase[0];
            if(!Occupancy(down,empty,downLead,0,downDuration,0,out cache.DownTop,out cache.DownAverage1024) ||
                !Occupancy(empty,up,0,upLead,0,upDuration,out cache.UpTop,out cache.UpAverage1024))return false;

            cache.Paths = new RoadPathSegment[stops.Length][];
            cache.Stops = new IStopData[stops.Length];
            for (int i = 0; i < stops.Length; ++i)
            {
                cache.Paths[i] = stops[i].m_path;
                cache.Stops[i] = stops[i].m_stop;
            }
            cache.LoopDuration = loopDuration;
            cache.DownLead = downLead;
            cache.Speed = type.m_averageSpeed;
            cache.StopTime = type.m_stopTime;
            cache.FrameTime = frameTime;
            cache.Top = top;
            cache.Average1024 = average1024;
            return true;
        }

        static long Duration(LineData line, LineData.Stop[] stops, int start, int end,
            VehicleTypeObject type, int frameTime)
        {
            long duration = 0;
            for (int i = start; i < end; ++i)
            {
                int distance = (int)BusDualDispatch.NativeSegmentLength(line, i);
                int dwell = i + 1 < end && stops[i + 1].m_stop.CanStopHere() ? 1 : 0;
                duration += type.CalculateDuration(distance, dwell, frameTime);
            }
            return duration;
        }

        static bool Occupancy(BusDualDispatch.Phase[] down, BusDualDispatch.Phase[] up,
            long downLead, long upLead, long downDuration, long upDuration, out int top, out int average1024)
        {
            top = average1024 = 0;
            decimal occupiedTicks = (decimal)down.Length * downDuration + (decimal)up.Length * upDuration;
            decimal average = occupiedTicks / Week * 1024;
            if (average >= (decimal)Int32.MaxValue + 1)
                return false;
            long[] changes = new long[2 * (down.Length + up.Length)];
            int used = 0;
            long active = AddChanges(down, downLead, downDuration, changes, ref used);
            active += AddChanges(up, upLead, upDuration, changes, ref used);
            Array.Sort(changes, 0, used);
            long peak = active;
            for (int i = 0; i < used; ++i)
            {
                active += (changes[i] & 1) == 0 ? -1 : 1;
                if (active > peak) peak = active;
            }
            if (peak > Int32.MaxValue)
                return false;
            top = (int)peak;
            average1024 = (int)average;
            return true;
        }

        static long AddChanges(BusDualDispatch.Phase[] departures, long lead, long duration,
            long[] changes, ref int used)
        {
            long activeBeforeWeek = (duration / Week) * departures.Length;
            long remainder = duration % Week;
            if (remainder == 0)
                return activeBeforeWeek;
            lead %= Week;
            foreach (BusDualDispatch.Phase departure in departures)
            {
                long start = departure.Time - lead;
                if (start < 0) start += Week;
                long end = start + remainder;
                if (end >= Week)
                {
                    ++activeBeforeWeek;
                    end -= Week;
                }
                // Use the low bit for the start so releases sort first at
                // equal ticks, giving half-open occupancy [checkout, return).
                changes[used++] = (start << 1) | 1;
                changes[used++] = end << 1;
            }
            return activeBeforeWeek;
        }
    }
}
