using System;
using System.Collections.Generic;
using System.Threading;

namespace CIM2.Bus
{
    public static class BusDualDispatch
    {
        const long Day = TimeSpan.TicksPerDay, Minute = TimeSpan.TicksPerMinute, Week = 7 * Day;
        static readonly object Gate = new object();
        // Readers include route workers. Only publish complete immutable maps,
        // weekly patterns and stop arrays; cursors belong to the simulation thread.
        static object publishedPlans = new PlanRegistry(new Dictionary<LineData, Plan>());
        static Dictionary<LineData, Plan> plans
        {
            get { return ((PlanRegistry)Thread.VolatileRead(ref publishedPlans)).ByLine; }
            set { Thread.VolatileWrite(ref publishedPlans,new PlanRegistry(value)); }
        }

        sealed class PlanRegistry
        {
            internal readonly Dictionary<LineData, Plan> ByLine;
            internal readonly Dictionary<DepotData, List<Plan>> ByDepot = new Dictionary<DepotData, List<Plan>>();

            // A hit proves only registry membership. NativeOnly, stop contents,
            // offsets and path dirtiness must still be read from the live objects.
            internal readonly Plan[] Direct = new Plan[1024];
            internal Plan Lookup(LineData line)
            {
                if(line==null)return null;
                Plan p=Direct[line.m_objectID & 1023u];
                if(p!=null && Object.ReferenceEquals(p.Line,line))return p;
                return ByLine.TryGetValue(line,out p) ? p : null;
            }
            internal PlanRegistry(Dictionary<LineData, Plan> byLine)
            {
                ByLine = byLine;
                foreach (Plan plan in byLine.Values)
                {
                    Direct[plan.Line.m_objectID & 1023u]=plan;
                    if (plan.Split < 0 || plan.Offline) continue;
                    AddDepot(plan.Main, plan);
                    AddDepot(plan.Secondary, plan);
                }
            }

            void AddDepot(DepotData depot, Plan plan)
            {
                List<Plan> list;
                if (!ByDepot.TryGetValue(depot, out list))
                {
                    list = new List<Plan>();
                    ByDepot.Add(depot, list);
                }
                list.Add(plan);
            }
        }

        internal sealed class Phase
        {
            public long Time;
            public int Size, SourceOrder;
            public uint Config;
        }
        sealed class Timetable
        {
            public DaySchedule[] Days;
            public Phase[] Events;
        }
        sealed class Cursor
        {
            public long Last = -1, Pending = -1;
            public int Ordinal = -1, PendingIndex;
            public bool Warned;
            public RoadPathSegment[] LeadPath;
            public long Lead = -1, FrameTime = -1;
            public int StopTime, AverageSpeed;
        }
        sealed class Plan
        {
            public LineData Line;
            public LineData.Stop[] Stops;
            public int Split;
            public int DownUnload, UpUnload;
            public DepotData Main, Secondary;
            public Timetable[] Tables;
            public Cursor[] Cursors = new Cursor[] { new Cursor(), new Cursor() };
            public object Legacy = new Dictionary<int, WeakReference>();
            public readonly BusVehicleNeeds.Cache VehicleNeeds = new BusVehicleNeeds.Cache();
            internal bool Offline;
            internal bool OfflineDepotTypeUnverified;
            internal LineData.TimeTable[] OfflineBase, OfflineProjection;
            private int nativeOnly;
            public bool NativeOnly
            {
                get { return Thread.VolatileRead(ref nativeOnly) != 0; }
                set { Thread.VolatileWrite(ref nativeOnly, value ? 1 : 0); }
            }
        }
        static Plan FindRaw(LineData line)
        {
            return ((PlanRegistry)Thread.VolatileRead(ref publishedPlans)).Lookup(line);
        }
        // All the segment restrictions are specific to split plans. A single
        // registry read covers both ends. A split plan always takes the full path.
        internal static bool NeedsBoundaryCheck(LineData first,LineData second)
        {
            PlanRegistry registry=(PlanRegistry)Thread.VolatileRead(ref publishedPlans);
            Plan p=registry.Lookup(first);
            if(p!=null && p.Split>=0)return true;
            if(Object.ReferenceEquals(first,second))return false;
            p=registry.Lookup(second);
            return p!=null && p.Split>=0;
        }
        static Plan Find(LineData line)
        {
            Plan plan = FindRaw(line);
            return plan != null && !plan.NativeOnly ? plan : null;
        }
        internal static void UseNativeTimetable(LineData line, bool nativeOnly)
        {
            Plan plan = FindRaw(line);
            if (plan != null) plan.NativeOnly = nativeOnly;
        }
        public static int SecondaryIndex(LineData line)
        {
            if (line == null || line.m_stops == null || line.m_stops.Length < 2 || line.m_stops[0] == null) return -1;
            DepotData first=line.m_stops[0].m_stop as DepotData;
            if(first==null)return -1;
            for (int i=1; i<line.m_stops.Length; i++)
            {
                DepotData candidate = line.m_stops[i] == null ? null : line.m_stops[i].m_stop as DepotData;
                if (candidate != null && candidate != first) return i;
            }
            return -1;
        }
        public static bool CanonicalizeMain(LineData line)
        {
            if(line==null || !DepotTransfer.IsSupportedType(line.m_type) ||
                line.m_stops==null || line.m_stops.Length==0 || line.m_stops[0]==null)return false;
            DepotData first=line.m_stops[0].m_stop as DepotData;
            if(first==null || first==line.m_depot || !DepotTransfer.MatchesType(first,line.m_type) ||
                first.m_owner!=line.m_owner || !Object.ReferenceEquals(first.m_gameState,line.m_gameState))return false;
            // Each physical slot already calls AddToLine / RemoveFromLine; its
            // counter is independent of this native primary-depot pointer.
            line.m_depot=first;
            return true;
        }

        static int ComparePhases(Phase a, Phase b)
        {
            int comparison = a.Time.CompareTo(b.Time);
            return comparison != 0 ? comparison : a.SourceOrder.CompareTo(b.SourceOrder);
        }
        static Timetable Compile(DaySchedule[] days, Direction direction)
        {
            if (days == null || days.Length != 7) throw new ArgumentException("Each direction requires seven operating days.");
            Timetable result = new Timetable();
            result.Days = (DaySchedule[])days.Clone();
            List<Phase> events = new List<Phase>();
            for (int day=0; day<7; day++)
            {
                if (days[day] == null || days[day].Direction != direction || days[day].OperatingDay != day)
                    throw new ArgumentException("The timetable has a wrong direction or operating day.");
                foreach (Departure row in Calendar.ExpandDay(days[day], days[Calendar.NextDay(day)]))
                {
                    Phase e = new Phase();
                    // DateTime.Ticks epoch is Monday; DayOfWeek.Sunday == 0.
                    e.Time = (((day + 6) % 7) * Day + row.Ticks) % Week;
                    e.Size = row.PreferSize; e.Config = row.TrainConfiguration;
                    e.SourceOrder = events.Count;
                    events.Add(e);
                }
            }
            events.Sort(ComparePhases);
            result.Events = events.ToArray();
            return result;
        }
        static bool SameWeek(Timetable a, Timetable b)
        {
            if (a == null || b == null || a.Events.Length != b.Events.Length) return false;
            for (int i=0; i<a.Events.Length; i++)
                if (a.Events[i].Time != b.Events[i].Time || a.Events[i].Size != b.Events[i].Size ||
                    a.Events[i].Config != b.Events[i].Config) return false;
            return true;
        }
        public static bool TryRegister(LineData line, DaySchedule[] down, DaySchedule[] up, out string error)
        {
            error = null;
            if (line == null || Object.ReferenceEquals(line.m_gameState,null) || !DepotTransfer.IsSupportedType(line.m_type) ||
                line.m_stops == null || line.m_stops.Length < 2 || line.m_stops[0] == null)
            { error = "The transport line needs a valid route and transport mode."; return false; }
            if (line.m_depot != null && !DepotTransfer.MatchesType(line.m_depot,line.m_type))
            { error = "The main depot does not serve this transport mode."; return false; }
            Plan next = new Plan();
            next.Line=line; next.Stops=line.m_stops; next.Main=line.m_depot; next.Split=SecondaryIndex(line);
            next.Secondary=next.Split<0 ? null : (DepotData)next.Stops[next.Split].m_stop;
            if (next.Split >= 0)
            {
                next.DownUnload = LastPassengerStop(next, 1, next.Split);
                next.UpUnload = LastPassengerStop(next, next.Split + 1, next.Stops.Length);
            }
            LineData.TimeTable[] native = null;
            try
            {
                next.Tables = new Timetable[] { Compile(down,Direction.Down), null };
                if (next.Split >= 0)
                {
                    if (!Object.ReferenceEquals(next.Main,next.Stops[0].m_stop) ||
                        !DepotTransfer.MatchesType(next.Main,line.m_type) || !DepotTransfer.MatchesType(next.Secondary,line.m_type) ||
                        !(line.m_owner is CompanyData) || next.Secondary.m_owner != line.m_owner || next.Main.m_owner != line.m_owner ||
                        !Object.ReferenceEquals(next.Secondary.m_gameState,line.m_gameState) ||
                        !Object.ReferenceEquals(next.Main.m_gameState,line.m_gameState))
                        throw new ArgumentException("Both depots must serve this company's transport mode in the same city.");
                    next.Tables[1] = Compile(up,Direction.Up);
                    for (int d=0; d<7; d++)
                    {
                        int nextDay = Calendar.NextDay(d);
                        BalanceResult b = Calendar.ValidateOperatingDay(down[d],up[d],down[nextDay],up[nextDay]);
                        if (!b.IsBalanced) throw new ArgumentException("Operating day "+d+": down "+b.DownCount+", up "+b.UpCount+".");
                    }
                }
                else native = MakeNativeTables(down);
            }
            catch (ArgumentException ex) { error=ex.Message; return false; }
            lock (Gate)
            {
                Plan old = FindRaw(line);
                next.NativeOnly = old != null && old.NativeOnly;
                if (line.m_stops != next.Stops || line.m_depot != next.Main)
                { error="The line changed while applying its timetable."; return false; }
                if (old != null)
                    for (int dir=0; dir<2; dir++)
                    {
                        if (old.Split==next.Split && old.Stops==next.Stops && SameWeek(old.Tables[dir],next.Tables[dir]))
                            next.Cursors[dir]=old.Cursors[dir];
                        else
                        {
                            // An edit cannot replay previously completed or already past departures.
                            next.Cursors[dir].Last=Math.Max(old.Cursors[dir].Last,line.m_gameState.m_simulationTime.Ticks-1);
                        }
                    }
                Dictionary<LineData,Plan> replacement=new Dictionary<LineData,Plan>(plans);
                if(next.Split>=0)
                {
                    // Changing the secondary garage creates a new boundary for
                    // passengers already committed to the previous service.
                    if(old!=null && !old.NativeOnly && old.Main==next.Main && old.Secondary==next.Secondary)
                        next.Legacy=Thread.VolatileRead(ref old.Legacy);
                    else
                        SetLegacy(next,null,null);
                }
                replacement[line]=next;
                if (native != null) line.SetTimeTables(native);
                plans=replacement;
            }
            return true;
        }

        // For a single depot, retain native waiting/turnaround logic. Pack
        // service-day rows by source table and vehicle preference, preserving
        // simultaneous native extra services. The save writer projects separately.
        sealed class NativeGroup
        {
            public int Source,Size;
            public uint Config;
            public List<LineData.TimeTableRow> Rows=new List<LineData.TimeTableRow>();
        }
        static LineData.TimeTable[] MakeNativeTables(DaySchedule[] days)
        {
            List<LineData.TimeTable> result=new List<LineData.TimeTable>();
            for (int day=0;day<7;day++)
            {
                List<NativeGroup> groups=new List<NativeGroup>();
                foreach (Departure departure in Calendar.ExpandDay(days[day], days[Calendar.NextDay(day)]))
                {
                    NativeGroup group=null;
                    foreach (NativeGroup candidate in groups)
                        if (candidate.Source==departure.LegacyTableIndex && candidate.Size==departure.PreferSize &&
                            candidate.Config==departure.TrainConfiguration) { group=candidate; break; }
                    if(group==null)
                    {
                        group=new NativeGroup(); group.Source=departure.LegacyTableIndex;
                        group.Size=departure.PreferSize; group.Config=departure.TrainConfiguration; groups.Add(group);
                    }
                    LineData.TimeTableRow row=new LineData.TimeTableRow(); row.m_departure=departure.Ticks;
                    group.Rows.Add(row);
                }
                foreach(NativeGroup group in groups)
                {
                    LineData.TimeTable t=new LineData.TimeTable(); t.m_activeDays=1<<day;
                    t.m_preferSize=group.Size; t.m_trainConfiguration=group.Config; t.m_rows=group.Rows.ToArray();
                    t.m_startTime=t.m_rows[0].m_departure; t.m_endTime=t.m_rows[t.m_rows.Length-1].m_departure;
                    t.m_interval=t.m_rows.Length>1 ? t.m_rows[1].m_departure-t.m_startTime : Minute;
                    result.Add(t);
                }
            }
            return result.ToArray();
        }
        public static void Unregister(LineData line)
        {
            if(line==null)return;
            lock(Gate)
            {
                if(!plans.ContainsKey(line))return;
                Dictionary<LineData,Plan> next=new Dictionary<LineData,Plan>(plans); next.Remove(line); plans=next;
            }
        }
        internal sealed class OfflineSchedule
        {
            internal LineData Line;
            internal DaySchedule[] Down, Up;
            internal bool NativeOnly;
            internal bool DepotTypeUnverified;
        }

        internal static LineData.TimeTable[] OfflineOriginalTables(LineData line)
        {
            Plan old=FindRaw(line);
            return old!=null && old.Offline && Object.ReferenceEquals(old.OfflineProjection,line.m_timeTables)
                ? old.OfflineBase : line.m_timeTables;
        }

        // Replay callers finish building the graph and suspend queries until return.
        // Stage every allocation and validation before the field-only commit.
        internal static void PublishOffline(GameState city,List<OfflineSchedule> schedules)
        {
            lock (Gate)
            {
                var next=new Dictionary<LineData,Plan>();
                var writes=new Dictionary<LineData,LineData.TimeTable[]>();
                foreach (KeyValuePair<LineData,Plan> entry in plans)
                {
                    if (!Object.ReferenceEquals(entry.Key.m_gameState,city))
                        next.Add(entry.Key,entry.Value);
                    else if (entry.Value.Offline &&
                        Object.ReferenceEquals(entry.Key.m_timeTables,entry.Value.OfflineProjection))
                        writes.Add(entry.Key,entry.Value.OfflineBase);
                }
                foreach (OfflineSchedule schedule in schedules)
                {
                    LineData line=schedule.Line;
                    var plan=new Plan();
                    plan.Line=line; plan.Stops=line.m_stops; plan.Main=line.m_depot;
                    plan.Split=SecondaryIndex(line);
                    plan.Secondary=plan.Split<0 ? null : plan.Stops[plan.Split].m_stop as DepotData;
                    plan.Tables=new Timetable[]{Compile(schedule.Down,Direction.Down),null};
                    if (plan.Split>=0)
                    {
                        plan.Tables[1]=Compile(schedule.Up,Direction.Up);
                        for(int day=0;day<Calendar.DaysPerWeek;day++)
                            if(!Calendar.ValidateOperatingDay(schedule.Down[day],schedule.Up[day],
                                schedule.Down[Calendar.NextDay(day)],schedule.Up[Calendar.NextDay(day)]).IsBalanced)
                                throw new ArgumentException("Unbalanced directional schedule on line "+line.m_objectID);
                    }
                    plan.NativeOnly=schedule.NativeOnly;
                    plan.Offline=true;
                    plan.OfflineDepotTypeUnverified=schedule.DepotTypeUnverified;
                    plan.OfflineBase=OfflineOriginalTables(line);
                    plan.OfflineProjection=!schedule.NativeOnly && plan.Split<0 ?
                        MakeNativeTables(schedule.Down) : plan.OfflineBase;
                    writes[line]=plan.OfflineProjection;
                    next.Add(line,plan);
                }
                foreach (KeyValuePair<LineData,LineData.TimeTable[]> edit in writes)
                    edit.Key.m_timeTables=edit.Value;
                plans=next;
            }
        }
        public static void Reset(GameState state)
        {
            lock(Gate)
            {
                Dictionary<LineData,Plan> keep=new Dictionary<LineData,Plan>();
                if(!Object.ReferenceEquals(state,null))
                    foreach(KeyValuePair<LineData,Plan> item in plans)
                        if(!Object.ReferenceEquals(item.Key.m_gameState,state))keep.Add(item.Key,item.Value);
                plans=keep;
            }
        }
        static int CompareLines(LineData a,LineData b) { return a.m_objectID.CompareTo(b.m_objectID); }
        public static LineData[] GetRegisteredLines(GameState state)
        {
            List<LineData> result=new List<LineData>();
            foreach(KeyValuePair<LineData,Plan> item in plans)
                if(Object.ReferenceEquals(item.Key.m_gameState,state))result.Add(item.Key);
            result.Sort(CompareLines); return result.ToArray();
        }
        public static DaySchedule GetSchedule(LineData line,Direction dir,int day)
        {
            Plan p=FindRaw(line); int d=(int)dir;
            return p==null || d<0 || d>1 || day<0 || day>6 || p.Tables[d]==null ? null : p.Tables[d].Days[day];
        }
        public static long GetLastDeparture(LineData line,Direction dir)
        {
            Plan p=FindRaw(line);
            if(!HasDirection(p,dir))return -1;
            if(p.NativeOnly)return dir==Direction.Down && line.m_lastDeparture>0 ? line.m_lastDeparture : -1;
            if(p.Split<0)return line.m_lastDeparture>0 ? line.m_lastDeparture : -1;
            return p.Cursors[(int)dir].Last;
        }
        public static int GetLastOrdinal(LineData line,Direction dir)
        {
            Plan p=Find(line); return HasDirection(p,dir) && p.Split>=0 ? p.Cursors[(int)dir].Ordinal : -1;
        }
        static bool HasDirection(Plan p,Direction dir)
        {
            return p!=null && (dir==Direction.Down || (dir==Direction.Up && p.Split>=0));
        }
        public static void RestoreLastDeparture(LineData line,Direction dir,long last) { RestoreCursor(line,dir,last,-1); }
        public static void RestoreCursor(LineData line,Direction dir,long last,int ordinal)
        {
            Plan p=Find(line);
            if(!HasDirection(p,dir) || last < -1 || last>DateTime.MaxValue.Ticks || ordinal < -1)return;
            if(p.Split<0)
            {
                if(last>=0)line.m_lastDeparture=last;
                return;
            }
            Cursor cursor=p.Cursors[(int)dir]; cursor.Last=last; cursor.Ordinal=ordinal; cursor.Pending=-1; cursor.Warned=false;
        }
        public static long GetPendingDeparture(LineData line,Direction dir)
        {
            Plan p=Find(line); return HasDirection(p,dir) && p.Split>=0 ? p.Cursors[(int)dir].Pending : -1;
        }
        public static int GetPendingOrdinal(LineData line,Direction dir)
        {
            Plan p=Find(line);
            if(!HasDirection(p,dir) || p.Split<0)return -1;
            Cursor c=p.Cursors[(int)dir];
            return c.Pending<0 ? -1 : c.PendingIndex-Lower(p.Tables[(int)dir].Events,c.Pending%Week);
        }
        public static bool RestorePending(LineData line,Direction dir,long pending,int ordinal)
        {
            Plan p=Find(line);
            if(!HasDirection(p,dir) || p.Split<0)return false;
            Cursor c=p.Cursors[(int)dir];
            if(pending==-1 && ordinal==-1){c.Pending=-1;c.Warned=false;return true;}
            if(pending<0 || pending>DateTime.MaxValue.Ticks || ordinal<0 || pending<c.Last ||
                (pending==c.Last && (c.Ordinal<0 || ordinal<=c.Ordinal)))return false;
            Phase[] events=p.Tables[(int)dir].Events;
            long phase=pending%Week, at=(long)Lower(events,phase)+ordinal;
            if(at>=events.Length || events[(int)at].Time!=phase)return false;
            c.Pending=pending;c.PendingIndex=(int)at;c.Warned=false;
            return true;
        }
        static int Lower(Phase[] events,long time)
        {
            int lo=0,hi=events.Length;
            while(lo<hi){int mid=lo+(hi-lo)/2;if(events[mid].Time<time)lo=mid+1;else hi=mid;}
            return lo;
        }
        static bool Next(Phase[] events,long threshold,out int index,out long stamp)
        {
            index=0;stamp=-1;
            if(events.Length==0 || threshold<0 || threshold>DateTime.MaxValue.Ticks)return false;
            long phase=threshold%Week,baseTime=threshold-phase;
            index=Lower(events,phase);
            if(index==events.Length){index=0;baseTime+=Week;}
            stamp=baseTime+events[index].Time;
            return stamp<=DateTime.MaxValue.Ticks;
        }
        static bool Bound(Plan plan)
        {
            return plan.Line.m_stops==plan.Stops && plan.Line.m_depot==plan.Main &&
                plan.Stops[0]!=null && Object.ReferenceEquals(plan.Stops[0].m_stop,plan.Main) &&
                (plan.Split<0 || (plan.Stops[plan.Split]!=null && Object.ReferenceEquals(plan.Stops[plan.Split].m_stop,plan.Secondary)));
        }
        static int Side(Plan plan,int stop) { return plan.Split>=0 && stop>=plan.Split ? 1 : 0; }
        internal static bool TryCalculateVehicleNeeds(LineData line,long loopDuration,out int top,out int average1024)
        {
            top=average1024=0;
            Plan p=Find(line);
            return p!=null && p.Split>=0 && line.m_complete && Bound(p) &&
                BusVehicleNeeds.Calculate(line,p.Stops,p.Split,p.Tables[0].Events,p.Tables[1].Events,
                    p.VehicleNeeds,loopDuration,out top,out average1024);
        }

        internal static bool TryCalculateDirectionalVehicleNeeds(LineData line,Direction direction,long loopDuration,
            out int top,out int average1024)
        {
            top=average1024=0;
            if(direction!=Direction.Down && direction!=Direction.Up)return false;
            Plan p=Find(line);int total,mean;
            if(p==null || p.Split<0 || !line.m_complete || !Bound(p) ||
                !BusVehicleNeeds.Calculate(line,p.Stops,p.Split,p.Tables[0].Events,p.Tables[1].Events,
                    p.VehicleNeeds,loopDuration,out total,out mean))return false;
            top=direction==Direction.Down?p.VehicleNeeds.DownTop:p.VehicleNeeds.UpTop;
            average1024=direction==Direction.Down?p.VehicleNeeds.DownAverage1024:p.VehicleNeeds.UpAverage1024;
            return true;
        }

        internal static bool TryDirectionAtDepot(LineData line,DepotData depot,out Direction direction)
        {
            direction=Direction.Down;Plan p=Find(line);
            if(p==null || p.Split<0 || !line.m_complete || !Bound(p))return false;
            if(Object.ReferenceEquals(p.Main,depot))return true;
            direction=Direction.Up;
            return Object.ReferenceEquals(p.Secondary,depot);
        }

        static long Lead(Plan p,int dir)
        {
            if(dir==0)return p.Line.m_departureOffset;
            Cursor c=p.Cursors[1]; LineData.Stop first=p.Stops[p.Split];
            if(first.m_pathDirty)return -1;
            long ft=p.Line.m_gameState.m_frameTimeSpan;
            if(c.Lead<0 || c.LeadPath!=first.m_path || c.FrameTime!=ft ||
                c.StopTime!=p.Line.m_type.m_stopTime || c.AverageSpeed!=p.Line.m_type.m_averageSpeed)
            {
                c.Lead=NativeLead(p.Line,p.Split); c.LeadPath=first.m_path; c.FrameTime=ft; c.StopTime=p.Line.m_type.m_stopTime;
                c.AverageSpeed=p.Line.m_type.m_averageSpeed;
            }
            return c.Lead;
        }
        static void Dispatch(Plan p,int dir,long now)
        {
            Phase[] events=p.Tables[dir].Events;
            if(events.Length==0)return;
            long lead=Lead(p,dir);
            if(lead<0 || lead>DateTime.MaxValue.Ticks-now)return;
            Cursor c=p.Cursors[dir];
            if(c.Pending<0)
            {
                long floor=Math.Max(0,now+lead-10*Minute+1);
                int at;
                if(c.Last>=floor && c.Ordinal>=0)
                {
                    int first=Lower(events,c.Last%Week);
                    long candidate=(long)first+c.Ordinal+1;
                    if(candidate<events.Length && events[(int)candidate].Time==c.Last%Week)
                    { c.Pending=c.Last; c.PendingIndex=(int)candidate; }
                }
                if(c.Pending<0)
                {
                    long stamp;
                    if(!Next(events,Math.Max(floor,c.Last+1),out at,out stamp))return;
                    c.Pending=stamp;c.PendingIndex=at;
                }
                c.Warned=false;
            }
            if(now+lead<c.Pending)return;
            int start=dir==0 ? 0 : p.Split,next=(start+1)%p.Stops.Length;
            Phase row=events[c.PendingIndex];
            if(NativeSpawn(p.Line,dir==0?p.Main:p.Secondary,start,next,lead,now,c.Pending,row.Size,row.Config,ref c.Warned))
            {
                c.Last=c.Pending;c.Ordinal=c.PendingIndex-Lower(events,row.Time);c.Pending=-1;
                if(dir==0)p.Line.m_lastDeparture=c.Last;
            }
        }
        // Native final-stop priority compares only m_nextDeparture reservations.
        // A depot trip approaching the same platform owns its slot in m_departure.
        // Check once, after the native size, condition and ETA gates, before either
        // the returner's reservation or the line's departure cursor is advanced.
        public static bool CanReserveLoop(LineData line,LineData.Vehicle candidate,int first,int last,
            long nativeArrival,long[] lengths)
        {
            Plan p=Find(line);
            if(p==null || p.Split>=0 || p.Offline || !Bound(p) || line.m_type.m_waterVehicle ||
                first<=0 || last<=first || last>=p.Stops.Length ||
                !Object.ReferenceEquals(p.Stops[first].m_stop,p.Stops[last].m_stop))return true;
            // Native adds the source table index in ticks to break simultaneous ties.
            long slot=line.m_nextDeparture/TimeSpan.TicksPerSecond;
            bool newerTrip=false;
            foreach(LineData.Vehicle v in line.m_vehicles)
            {
                if(v==null || v==candidate || v.m_departure<=0 ||
                    v.m_departure/TimeSpan.TicksPerSecond>=slot || !IsTripFrom(line,v,p.Main))continue;
                // Include any exit waypoints and the normal dwell at the first
                // passenger stop. Do not count trips on the return leg to the depot.
                if((v.m_nextStopIndex>0 && v.m_nextStopIndex<=first) || v.m_waitingForPath==first)return false;
                if(v.m_nextStopIndex>first && v.m_nextStopIndex<=last &&
                    v.m_departure/TimeSpan.TicksPerSecond>candidate.m_departure/TimeSpan.TicksPerSecond)
                    newerTrip=true;
            }
            // Once a newer service has cleared the platform, native may substitute
            // a much more distant bus. Its terminal offset can belong to an older
            // traversal. Reuse the condition check's distance prefix, omitting the
            // partly travelled leg. Never change the offsets used by passengers.
            if(!newerTrip || p.Main.m_freeVehicles<=0 || line.m_departureOffset<=0)return true;
            long now=line.m_gameState.m_simulationTime.Ticks;
            long budget=Math.Max(line.m_nextDeparture-now,line.m_departureOffset);
            if(nativeArrival-now<=budget)
            {
                int next=candidate.m_nextStopIndex;
                if(lengths==null || lengths.Length!=p.Stops.Length+1 || next<=0 || next>=last ||
                    line.m_type.m_averageSpeed<=0 || line.m_type.m_stopTime<0 ||
                    line.m_gameState.m_frameTimeSpan<=0)return true;
                long distance=lengths[last]-lengths[next];
                if(distance<=0 || distance>Int32.MaxValue)return true;
                int dwell=0;
                for(int i=next;i<last;i++)if(p.Stops[i].m_stop.CanStopHere())dwell++;
                long remaining=line.m_type.CalculateDuration((int)distance,dwell,line.m_gameState.m_frameTimeSpan);
                if(remaining<=budget)return true;
            }
            // Test mode requires a matching, usable spare and never removes it.
            // Leave the departure pending for the native lead-time check; if the
            // spare disappears on a later tick the normal fallback is available.
            return p.Main.DepartVehicle((VehicleObject.SizeClass)line.m_nextSizeClass,
                line.m_nextTrainConfiguration,true)==null;
        }

        public static bool TryTickSpawning(LineData line)
        {
            Plan p=Find(line);
            if(p==null || p.Split<0)return false;
            if(!line.m_active || !line.m_complete || !Bound(p))return true;
            long now=line.m_gameState.m_simulationTime.Ticks;
            Dispatch(p,0,now); Dispatch(p,1,now);
            return true;
        }

        static int ReceivingTerminal(Plan plan, LineData.Vehicle trip)
        {
            if (trip == null || trip.m_vehicle == null || trip.m_depotVehicle == null) return -1;
            DepotData origin = trip.m_depotVehicle.m_depot;
            if (origin != plan.Main && origin != plan.Secondary) return -1;
            return origin == plan.Main ? plan.Split : 0;
        }

        static bool StoppedAt(Plan plan, LineData.Vehicle trip, int index)
        {
            return index >= 0 && trip.m_nextStopIndex == index && trip.m_waitingForPath == -1 &&
                plan.Stops[index].m_stoppedVehicle == trip;
        }

        static int LastPassengerStop(Plan plan, int first, int end)
        {
            for (int slot = end - 1; slot >= first; slot--)
                if (IsPassengerSlot(plan, slot)) return slot;
            return -1;
        }

        public static bool NeedsTerminalAlight(LineData.Vehicle trip)
        {
            Plan plan = trip == null ? null : Find(trip.m_line);
            if (plan == null || plan.Split < 0 || plan.Offline || !Bound(plan)) return false;
            int terminal = ReceivingTerminal(plan, trip);
            return terminal >= 0 && (StoppedAt(plan, trip, terminal) ||
                StoppedAt(plan, trip, terminal == plan.Split ? plan.DownUnload : plan.UpUnload));
        }

        public static bool TryCompleteAtDepot(LineData line,int vehicleIndex)
        {
            Plan p=Find(line);
            if(p==null || p.Split<0 || !Bound(p) || line.m_vehicles==null || vehicleIndex<0 ||
                vehicleIndex>=line.m_vehicles.Length)return false;
            LineData.Vehicle trip=line.m_vehicles[vehicleIndex];
            int terminal=ReceivingTerminal(p,trip);
            if(terminal<0)return false;
            bool atDepot=StoppedAt(p,trip,terminal);
            if(!atDepot && !StoppedAt(p,trip,terminal==p.Split ? p.DownUnload : p.UpUnload))return false;
            DepotData origin=trip.m_depotVehicle.m_depot;
            trip.m_nextDeparture=0;
            // Ordinary articulated buses can have prefab trailers even when
            // there is only one persistent DepotData.Vehicle inventory entry.
            for(VehicleData body=trip.m_vehicle; body!=null; body=body.m_trailer)
                if(body.m_passengerCount!=0)return true;
            if(!atDepot)return false; // Empty vehicle continues to the receiving depot on its native path.
            string error;
            if(DepotTransfer.TryArrive(origin,terminal==0?p.Main:p.Secondary,trip.m_depotVehicle,out error))
                line.RemoveVehicle(vehicleIndex);
            return true;
        }
        static bool IsMainTrip(LineData line,LineData.Vehicle trip)
        {
            return IsTripFrom(line,trip,line.m_depot);
        }
        static bool IsTripFrom(LineData line,LineData.Vehicle trip,DepotData main)
        {
            if(trip==null || trip.m_line!=line || trip.m_vehicle==null || trip.m_depotVehicle==null)return false;
            DepotData.Vehicle bus=trip.m_depotVehicle;
            return main!=null && bus.m_depot==main && bus.m_lineVehicle==trip && bus.m_entryTime==-1;
        }

        public static int DisplayedDepotTotal(DepotData depot)
        {
            // Native ownership stays with the source until a successful transfer.
            // Attribute each live departure to its receiving depot for display only.
            long total = depot.m_totalVehicles;
            List<Plan> linkedPlans;
            var registry = (PlanRegistry)Thread.VolatileRead(ref publishedPlans);
            if (!registry.ByDepot.TryGetValue(depot, out linkedPlans)) return (int)total;
            foreach (Plan plan in linkedPlans)
            {
                LineData.Vehicle[] trips = plan.Line.m_vehicles;
                if (trips == null || plan.NativeOnly || !Bound(plan)) continue;
                foreach (LineData.Vehicle trip in trips)
                {
                    int terminal = ReceivingTerminal(plan, trip);
                    if (terminal < 0 || IsLegacy(plan, trip)) continue;
                    DepotData.Vehicle vehicle = trip.m_depotVehicle;
                    DepotData origin = vehicle.m_depot;
                    if (!IsTripFrom(plan.Line, trip, origin)) continue;
                    int next = trip.m_nextStopIndex;
                    bool down = terminal == plan.Split;
                    bool onDirection = down ? next > 0 && next <= plan.Split :
                        next == 0 || (next > plan.Split && next < plan.Stops.Length);
                    if (!onDirection) continue;

                    int amount = 1;
                    DepotData.Vehicle[] cars = vehicle.m_cars;
                    if (cars != null && cars.Length != 0)
                    {
                        amount = 0;
                        foreach (DepotData.Vehicle car in cars)
                            if (car != null && !Object.ReferenceEquals(car.m_prefab, null) &&
                                (int)car.m_prefab.m_sizeClass == 4) amount++;
                    }
                    total += origin == depot ? -amount : amount;
                }
            }
            return (int)Math.Max(depot.m_freeVehicles, Math.Min(Int32.MaxValue, total));
        }

        static bool IsLegacy(Plan plan,LineData.Vehicle trip)
        {
            if(!IsMainTrip(plan.Line,trip))return false;
            var marked=(Dictionary<int,WeakReference>)Thread.VolatileRead(ref plan.Legacy);
            WeakReference old;
            return marked.TryGetValue(PersistentTripId(trip),out old) && Object.ReferenceEquals(old.Target,trip);
        }

        // Native train wrappers all use -1; their leading purchased member
        // retains its depot-local ID throughout the in-flight trip and reload.
        static int PersistentTripId(LineData.Vehicle trip)
        {
            DepotData.Vehicle vehicle=trip.m_depotVehicle;
            DepotData.Vehicle[] cars=vehicle.m_cars;
            return cars!=null && cars.Length>0 && cars[0]!=null ? cars[0].m_id : vehicle.m_id;
        }

        public static bool IsLegacyTrip(LineData line,LineData.Vehicle trip)
        {
            Plan plan=Find(line);
            return plan!=null && plan.Split>=0 && IsLegacy(plan,trip);
        }

        internal static Dictionary<int,long> CaptureMainTrips(LineData line)
        {
            var result=new Dictionary<int,long>();
            DepotData first=line.m_stops!=null && line.m_stops.Length!=0 && line.m_stops[0]!=null ?
                line.m_stops[0].m_stop as DepotData : null;
            if(line.m_vehicles!=null)
                foreach(LineData.Vehicle trip in line.m_vehicles)
                    if(IsTripFrom(line,trip,first))result[PersistentTripId(trip)]=trip.m_departure;
            return result;
        }

        static void SetLegacy(Plan plan,Dictionary<int,long> saved,Dictionary<int,long> presentAtLoad)
        {
            var marked=new Dictionary<int,WeakReference>();
            if(plan.Line.m_vehicles!=null)
                foreach(LineData.Vehicle trip in plan.Line.m_vehicles)
                {
                    if(!IsMainTrip(plan.Line,trip))continue;
                    int id=PersistentTripId(trip);
                    long departure;
                    bool wasSaved=saved==null || (saved.TryGetValue(id,out departure) && departure==trip.m_departure);
                    bool startedDuringHandshake=presentAtLoad!=null &&
                        (!presentAtLoad.TryGetValue(id,out departure) || departure!=trip.m_departure);
                    if(!wasSaved && !startedDuringHandshake)continue;
                    marked[id]=new WeakReference(trip);
                    // Cancel any reserved next native short turn. This vehicle
                    // completes its current loop through B, then returns to A.
                    trip.m_nextDeparture=0;
                }
            Thread.VolatileWrite(ref plan.Legacy,marked);
        }

        public static void GetLegacyTrips(LineData line,out int[] localIds,out long[] departures)
        {
            var current=new Dictionary<int,long>();
            Plan plan=Find(line);
            if(plan!=null && plan.Split>=0 && line.m_vehicles!=null)
                foreach(LineData.Vehicle trip in line.m_vehicles)
                    if(IsLegacy(plan,trip))current[PersistentTripId(trip)]=trip.m_departure;
            var sorted=new List<int>(current.Keys);
            sorted.Sort();
            localIds=sorted.ToArray();
            departures=new long[localIds.Length];
            for(int i=0;i<localIds.Length;i++)departures[i]=current[localIds[i]];
        }

        public static void RestoreLegacyTrips(LineData line,int[] localIds,long[] departures)
        {
            RestoreLoadedTrips(line,localIds,departures,null);
        }

        internal static void RestoreLoadedTrips(LineData line,int[] localIds,long[] departures,Dictionary<int,long> presentAtLoad)
        {
            if(localIds==null || departures==null || localIds.Length!=departures.Length)
                throw new ArgumentException("Invalid original trip identities.");
            var saved=new Dictionary<int,long>();
            for(int i=0;i<localIds.Length;i++)saved.Add(localIds[i],departures[i]);
            lock(Gate)
            {
                Plan plan=Find(line);
                if(plan!=null && plan.Split>=0) SetLegacy(plan,saved,presentAtLoad);
            }
        }
        static bool IsPassengerSlot(Plan p,int index)
        {
            if(!Bound(p) || index<0 || index>=p.Stops.Length || p.Stops[index]==null)return false;
            IStopData stop=p.Stops[index].m_stop;
            return stop!=null && !(stop is DepotData) && stop.CanStopHere();
        }
        public static bool IsPassengerStop(LineData line,int index)
        {
            Plan p=Find(line);
            return p==null || p.Split<0 || IsPassengerSlot(p,index);
        }
        static bool LocalOffset(Plan p,int index,out long offset)
        {
            offset=-1;
            if(!IsPassengerSlot(p,index))return false;
            int dir=Side(p,index),first=dir==1 ? p.Split+1 : 1;
            if(index<first || first>=p.Stops.Length || p.Stops[first]==null)return false;
            long reference=dir==1 ? Interlocked.Read(ref p.Stops[first].m_timeOffset) : 0;
            long current=Interlocked.Read(ref p.Stops[index].m_timeOffset);
            if(reference<0 || current<reference)return false;
            // Only a zero offset depends on whether a passenger stop precedes
            // this slot. Positive offsets still require every path to be clean.
            bool zero=current==reference;
            for(int i=first;i<index;i++)
            {
                LineData.Stop s=p.Stops[i];
                if(s==null || s.m_stop==null || s.m_pathDirty || s.m_timeOffset<0)return false;
                if(zero && !(s.m_stop is DepotData) && s.m_stop.CanStopHere())return false;
            }
            offset=current-reference;
            return true;
        }
        public static bool HasRoutingSchedule(LineData line)
        {
            Plan p=Find(line);
            return p!=null && line.m_complete && Bound(p);
        }
        // True means identity/topology are checked, but routing-only restore
        // had no real prefab type for at least one depot. Never authorizes dispatch.
        public static bool HasUnverifiedOfflineDepotType(LineData line)
        {
            Plan p=FindRaw(line);
            return p!=null && p.Offline && p.OfflineDepotTypeUnverified;
        }
        public static bool TryVehicleDeparture(LineData line,int index,LineData.Vehicle vehicle,long now,out long departure)
        {
            departure=-1; Plan p=Find(line);
            if(p==null || (p.Split>=0 && IsLegacy(p,vehicle)))return false;
            long offset;
            if(vehicle==null || vehicle.m_depotVehicle==null || !LocalOffset(p,index,out offset))return true;
            if(vehicle.m_depotVehicle.m_depot!=(Side(p,index)==0?p.Main:p.Secondary))return true;
            long basis=vehicle.m_nextDeparture!=0 ? vehicle.m_nextDeparture : vehicle.m_departure;
            if(basis>0 && basis<=DateTime.MaxValue.Ticks-offset)departure=Math.Max(now,basis+offset);
            return true;
        }
        public static bool IsContinuationAllowed(LineData line,int from,int to)
        {
            Plan p=Find(line);
            if(p==null || p.Split<0)return true;
            return Bound(p) && from>0 && to>0 && from<p.Stops.Length && to<p.Stops.Length &&
                from!=p.Split && to!=p.Split && p.Stops[from]!=null && p.Stops[to]!=null &&
                p.Stops[from].m_stop!=null && p.Stops[to].m_stop!=null && Side(p,from)==Side(p,to);
        }
        public static bool TryNextBoard(LineData line,int index,long arrival,int gap,int buffer,out long boarding)
        {
            boarding=-1; Plan p=Find(line);
            if(p==null)return false;
            long offset;
            if(arrival<0 || !LocalOffset(p,index,out offset) || arrival<offset)return true;
            Phase[] e=p.Tables[Side(p,index)].Events;
            int first; long relative;
            if(!Next(e,arrival-offset,out first,out relative) || relative>DateTime.MaxValue.Ticks-offset)return true;
            if(gap<0){boarding=relative+offset;return true;}
            // Same 10-minute continuous-service and opening-buffer criteria as
            // TransitTimingShared. Evaluate existing weekly events without allocating.
            int i=first,remaining=e.Length*2;
            long current=relative+offset;
            long previous=current-(i==0 ? Week-e[e.Length-1].Time+e[0].Time : e[i].Time-e[i-1].Time);
            while(remaining>0 && current<=DateTime.MaxValue.Ticks)
            {
                long candidate=current;
                if(current-previous>(long)gap*Minute && current-arrival>(long)buffer*Minute)return true;
                while(remaining>0)
                {
                    if(current-arrival>=10*Minute){boarding=candidate;return true;}
                    int next=(i+1)%e.Length;
                    long delta=next==0 ? Week-e[i].Time+e[0].Time : e[next].Time-e[i].Time;
                    previous=current;current+=delta;i=next;remaining--;
                    if(current>DateTime.MaxValue.Ticks)return true;
                    if(delta>(long)gap*Minute)break;
                }
            }
            return true;
        }
        // Bound by tools/bus_native_spawning.py after the CLR2 helpers are merged.
        internal static long NativeLead(LineData line,int start) { throw new NotSupportedException("Native lead bridge"); }
        internal static uint NativeSegmentLength(LineData line,int start) { throw new NotSupportedException("Native segment length bridge"); }
        static bool NativeSpawn(LineData line,DepotData depot,int start,int next,long lead,long now,long departure,
                                int size,uint config,ref bool warned) { throw new NotSupportedException("Native bus spawning bridge"); }
    }
}
