using System;
using System.Collections;
using S=PathManager.Segment;

// Station decisions run on the simulation thread. Loading registers only
// bounded, temporary repair records for passengers with a proven saved cycle.
public static partial class CIM2StageTransit {
 public const int MaxActiveStops=32768;
 static GameState World;
 static readonly Hashtable Stations=new Hashtable(), Entries=new Hashtable();
 static bool Built;
 public static long Queries,EmptyQueries,CandidateChecks,RoadChecks,Normalizations,Replacements,AllocatedNodes,Overflows;
 public static int ActiveStops {get{return Entries.Count;}}
 public static int ActiveStations {get{return Stations.Count;}}
 // Isolated configuration copy. Injector rebinds only this validated getter.
 public static int TimingOptions(){return (180<<1)|(45<<12);}
 static long VehicleDeparture(LineData line,int index,LineData.Vehicle vehicle,long now){
  long busDeparture;if(BusTryVehicleDeparture(line,index,vehicle,now,out busDeparture))return busDeparture;
  if(vehicle==null || !TimingReady(line,index))return -1;
  long basis=vehicle.m_nextDeparture!=0?vehicle.m_nextDeparture:vehicle.m_departure;
  long offset=line.m_stops[index].m_timeOffset;
  if(basis<=0 || basis>DateTime.MaxValue.Ticks-offset)return -1;
  return Math.Max(now,basis+offset);
 }
 static long Forecast(CitizenData citizen,LineData line,int index,int count,LineData.Vehicle vehicle,bool ignoreService=false,object publishedWalk=null){
  long joined;long eta=ForecastAtTransfer(citizen,line,index,count,vehicle,ignoreService,-1,out joined,publishedWalk);
  return eta<0?-1:eta;
 }
 static long ForecastAtTransfer(CitizenData citizen,LineData line,int index,int count,LineData.Vehicle vehicle,bool ignoreService,int transfer,out long joined,object publishedWalk=null){
  joined=-1;
  var data=citizen.m_transportPath;long now=citizen.m_gameState.m_simulationTime.Ticks;
  long departure=vehicle==null?-1:VehicleDeparture(line,index,vehicle,now);
  if(vehicle!=null && departure<0)return -1;
  int options=TimingOptions();
  return StageTimingArrival(data.m_path,citizen.m_transportIndex,count,line,index,citizen.m_gameState,now,departure,
                            !ignoreService&&(options&1)!=0,(options>>1)&2047,(options>>12)&2047,transfer,out joined,publishedWalk);
 }
 static long OriginalForecast(CitizenData citizen,TransportPathSegment original,object publishedWalk=null){
  var line=original.m_line;int index=original.m_stopIndex;var vehicle=line.m_stops[index].m_stoppedVehicle;
  long eta=Forecast(citizen,line,index,0,vehicle,false,publishedWalk);
  // A finite unfiltered forecast proves this route is known and the
  // configured service window was what prevented a usable original ETA.
  if(eta<0 && (TimingOptions()&1)!=0 && Forecast(citizen,line,index,0,vehicle,true,publishedWalk)>=0)return long.MaxValue;
  return eta;
 }
 static bool StoppedServiceClosed(LineData line,int index,long now){
  int options=TimingOptions();if((options&1)==0)return false;
  int gap=(options>>1)&2047,buffer=(options>>12)&2047;
  return TimingBoard(line,index,now,true,gap,buffer)<0 && TimingBoard(line,index,now,false,gap,buffer)>=0;
 }
 class Arrival {public LineData.Stop Stop;public IStopData Point;public LineData.Vehicle Vehicle;public long Time;public int Index;}
 static void ClearStationIndex(){Stations.Clear();Entries.Clear();ClearTimingPatterns();World=null;Built=false;}
 public static void Reset(){ClearStationIndex();SavedCycles.Clear();}
 public static void Invalidate(){Built=false;ClearTimingPatterns();}
 static void Ensure(GameState state){
  if(World!=state){ClearStationIndex();World=state;}
  if(Built||state==null||state.m_transportManager==null)return;
  Built=true;
  // A topology edit must not erase observed arrival order at unrelated stops.
  Hashtable previous=(Hashtable)Entries.Clone();Stations.Clear();Entries.Clear();
  Hashtable seen=new Hashtable();
  for(LineData line=state.m_transportManager.m_firstLine;line!=null&&!seen.ContainsKey(line);line=line.m_nextLine){
   seen.Add(line,true);if(line.m_stops==null)continue;
   for(int i=1;i<line.m_stops.Length;i++){
    var stop=line.m_stops[i];
    if(stop!=null&&stop.m_stoppedVehicle!=null){
     var old=previous[stop] as Arrival;
     long time=old!=null&&old.Vehicle==stop.m_stoppedVehicle&&old.Point==stop.m_stop?old.Time:long.MinValue;
     Add(stop,stop.m_stoppedVehicle,time,i);
    }
   }
  }
 }
 static void Remove(LineData.Stop stop){
  var entry=Entries[stop] as Arrival;if(entry==null)return;
  Entries.Remove(stop); // Use original physical point even after an edited Stop.
  var list=Stations[entry.Point] as ArrayList;
  if(list!=null){list.Remove(entry);if(list.Count==0)Stations.Remove(entry.Point);}
 }
 static void Add(LineData.Stop stop,LineData.Vehicle vehicle,long time,int index){
  if(stop.m_stop==null||Entries.Count>=MaxActiveStops){Overflows++;return;}
  var list=Stations[stop.m_stop] as ArrayList;if(list==null){list=new ArrayList(2);Stations.Add(stop.m_stop,list);}
  var entry=new Arrival();entry.Stop=stop;entry.Point=stop.m_stop;entry.Vehicle=vehicle;entry.Time=time;entry.Index=index;
  list.Add(entry);Entries.Add(stop,entry);
 }
 // Replaces precisely the seven native simulation stfld sites; retains assignment.
 public static void SetStoppedVehicle(LineData.Stop stop,LineData.Vehicle vehicle){
  var old=stop.m_stoppedVehicle;stop.m_stoppedVehicle=vehicle;
  if(old==vehicle||World==null||stop.m_line==null||stop.m_line.m_gameState!=World)return;
  Remove(stop);if(vehicle==null)return;
  var line=stop.m_line;if(line.m_stops==null)return;
  for(int i=1;i<line.m_stops.Length;i++)if(line.m_stops[i]==stop){Add(stop,vehicle,World.m_simulationTime.Ticks,i);return;}
 }
 static bool Valid(LineData line,int i){
  return line!=null&&line.m_objectID!=0&&line.m_stops!=null&&i>=1&&i+1<line.m_stops.Length&&
   line.m_stops[i]!=null&&line.m_stops[i+1]!=null&&line.m_stops[i].m_segment!=null&&
   line.m_stops[i].m_segment.m_line==line&&line.m_stops[i].m_segment.m_stopIndex==i&&
   !line.m_stops[i].m_pathDirty&&line.m_stops[i].m_stop!=null&&line.m_stops[i+1].m_stop!=null;
 }
 static bool SameRoads(RoadPathSegment[] a,RoadPathSegment[] b){
  if(a==null||b==null||a.Length==0||a.Length!=b.Length)return false;
  for(int i=0;i<a.Length;i++){
   RoadChecks++;var x=a[i];var y=b[i];if(x==null||y==null||x.m_road!=y.m_road||
    x.m_minLane!=y.m_minLane||x.m_maxLane!=y.m_maxLane||x.m_typeMask!=y.m_typeMask)return false;
  }
  return true;
 }
 // Both endpoints and directed road/lane sequence must match. No ring wrap guess.
 public static int Match(S[] path,int start,LineData line,int index){
  int count=0;
  for(int p=start;p<path.Length;p++,index++){
   var original=path[p] as TransportPathSegment;
   if(original==null||!Valid(line,index)||!Valid(original.m_line,original.m_stopIndex))break;
   var other=original.m_line;int j=original.m_stopIndex;
   // Preserve the original fare quote and native company/type-specific boarding.
   if(line.m_owner!=other.m_owner||line.m_type==null||other.m_type==null||String.IsNullOrEmpty(line.m_type.m_id)||line.m_type.m_id!=other.m_type.m_id||line.m_stops[index].m_stop!=other.m_stops[j].m_stop||
    line.m_stops[index+1].m_stop!=other.m_stops[j+1].m_stop||
    !SameRoads(line.m_stops[index].m_path,other.m_stops[j].m_path))break;
   count++;
  }
  return count;
 }
 static int NativeRun(S[] path,int start){
  var first=path[start] as TransportPathSegment;if(first==null)return 0;
  int n=1;
  while(start+n<path.Length){var next=path[start+n] as TransportPathSegment;
   if(next==null||next.m_line!=first.m_line||next.m_stopIndex!=first.m_stopIndex+n)break;n++;}
  return n;
 }
 static bool Contiguous(S[] path,int start,long found){
  for(int i=start;i<path.Length;i++){
   var next=path[i] as TransportPathSegment;
   // Do not erase a changed future line and its native revalidation trigger.
   if(next!=null&&(next.m_line==null||next.m_line.m_lineEditTime>=found))return false;
   if(i==start)continue;var previous=path[i-1] as TransportPathSegment;
   if(previous!=null&&next!=null&&previous.m_line==next.m_line&&next.m_stopIndex!=previous.m_stopIndex+1)return false;
  }
  return true;
 }
 static int RequiredRun(S[] path,int start){
  int run=NativeRun(path,start);if(run==0||start+run==path.Length)return run;
  var first=(TransportPathSegment)path[start];
  // Keep the complete geometric interval to the existing ride boundary.
  return PreferredRun(path,start,run,run+Match(path,start+run,first.m_line,first.m_stopIndex+run));
 }
 static int JoinedRun(S[] path,int start,LineData line,int index,int count){
  while(start+count<path.Length){
   var next=path[start+count] as TransportPathSegment;if(next==null||next.m_line!=line)break;
   if(next.m_stopIndex!=index+count)return -1;count++;
  }
  return count;
 }
 static int PreferredRun(S[] path,int start,int required,int covered){
  // Optional extension ends at an original ride boundary, never midway
  // through a different line's ride and creating a new transfer location.
  while(covered>required&&start+covered<path.Length){
   var previous=path[start+covered-1] as TransportPathSegment;
   var next=path[start+covered] as TransportPathSegment;
   if(previous==null||next==null||previous.m_line!=next.m_line)break;covered--;
  }
  return covered;
 }
 // Every inserted ride is a contiguous slice of one line. Only the retained
 // prefix and suffix can already contain one of its directed segments.
 static bool RideRevisits(S[] path,int start,int removed,LineData line,int index,int count){
  for(int i=0;i<path.Length;i++){
   if(i==start)i+=removed;
   if(i>=path.Length)break;
   var node=path[i] as TransportPathSegment;
   if(node!=null && node.m_line==line && node.m_stopIndex>=index && node.m_stopIndex<index+count)return true;
  }
  return false;
 }
 static bool Prepare(CitizenData citizen,LineData line,int index,int count){
  var data=citizen.m_transportPath;int start=citizen.m_transportIndex;
  if(count<=0||data==null||data.m_path==null||data.m_segmentCost==null||
   data.m_segmentCost.Length!=data.m_path.Length||line.m_lineEditTime>=data.m_pathFindTime)return false;
  // Resolve only at a known common boarding point. Walking citizens retain
  // their plan until Choose observes their actual arrival.
  if(citizen.m_timer>0 || citizen.m_currentStop==null || citizen.m_character==null || !citizen.m_character.m_atDestination)return false;
  var first=data.m_path[start] as TransportPathSegment;if(first==null)return false;
  if(first.m_line.m_stops[first.m_stopIndex].m_stop!=citizen.m_currentStop.m_stop || line.m_stops[index].m_stop!=citizen.m_currentStop.m_stop)return false;
  // Native boarding charges only the first quote of a same-line ride block.
  // A rewritten prefix may join an existing suffix on the selected line.
  int chargedCount=JoinedRun(data.m_path,start,line,index,count);
  if(chargedCount<0 || RideRevisits(data.m_path,start,count,line,index,count))return false;
  long fare=0;
  for(int k=0;k<chargedCount;k++){
   long quoted=data.m_segmentCost[start+k];if(quoted<0||fare>Int64.MaxValue-quoted)return false;
   fare+=quoted;
  }
  var path=(S[])data.m_path.Clone();var costs=(long[])data.m_segmentCost.Clone();
  for(int k=0;k<count;k++)path[start+k]=line.m_stops[index+k].m_segment;
  for(int k=0;k<chargedCount;k++)costs[start+k]=0;
  costs[start]=fare;
  // This citizen owns PathData. Native serialization stores each real segment.
  // Commit after geometry and fare checks.
  S oldFirst=data.m_path[start],oldLast=data.m_path[start+count-1];
  if(data.m_startSegment1==oldFirst)data.m_startSegment1=path[start];
  if(data.m_startSegment2==oldFirst)data.m_startSegment2=path[start];
  if(data.m_endSegment1==oldLast)data.m_endSegment1=path[start+count-1];
  if(data.m_endSegment2==oldLast)data.m_endSegment2=path[start+count-1];
  data.m_path=path;data.m_segmentCost=costs;AllocatedNodes+=path.Length;Replacements++;
  return true;
 }
 public static void Normalize(CitizenData citizen){
  // TickTransport enters the next stage before TickInitTransport clears the
  // old vehicle reservation. The remaining index, not that old reference,
  // determines the new stage; native setters still own the release.
  if(citizen==null||citizen.m_timer!=2)return;
  NormalizeTransfer(citizen);
  NormalizeRemaining(citizen);
 }
 public static void NormalizeRemaining(CitizenData citizen){
  if(citizen==null || citizen.m_timer>0 || citizen.m_currentStop==null || citizen.m_character==null || !citizen.m_character.m_atDestination)return;
  var data=citizen.m_transportPath;int start=citizen.m_transportIndex;
  if(data==null||data.m_path==null||start<0||start>=data.m_path.Length||citizen.m_gameState==null)return;
  if(!Contiguous(data.m_path,start,data.m_pathFindTime))return;
  Normalizations++;var first=data.m_path[start] as TransportPathSegment;if(first==null)return;
  if(first.m_line==null||first.m_line.m_lineEditTime>=data.m_pathFindTime)return;
  int run=NativeRun(data.m_path,start);if(start+run==data.m_path.Length)return;
  // The current run is already on one concrete line. Prove only its first
  // cross-line boundary; no per-passenger cache or repeated own-road scan.
  int count=PreferredRun(data.m_path,start,run,run+Match(data.m_path,start+run,first.m_line,first.m_stopIndex+run));
  if(count>run){
   var line=first.m_line;int index=first.m_stopIndex;
   long baseline=OriginalForecast(citizen,first);
   if(baseline<0 || baseline==long.MaxValue)return;
   long eta=Forecast(citizen,line,index,count,line.m_stops[index].m_stoppedVehicle);
   if(eta>=0 && eta<=baseline)Prepare(citizen,line,index,count);
  }
 }
 static bool Boardable(Arrival a){
  var stop=a.Stop;var v=a.Vehicle;var line=stop.m_line;
  if(stop.m_stoppedVehicle!=v||v==null||v.m_vehicle==null||v.m_line!=line||!line.m_active||!line.m_complete||
   line.m_objectID==0||line.m_stops==null||a.Index>=line.m_stops.Length||line.m_stops[a.Index]!=stop||
   (v.m_waitingForPath==-1&&v.m_nextDeparture==0)||(int)v.m_vehicle.m_errorState==2||
   v.m_nextStopIndex==0||v.m_nextStopIndex>=line.m_stops.Length||v.m_vehicle.m_stopTimer>=200)return false;
  var company=line.m_owner as CompanyData;if(company==null)return false;
  long capacity=((long)v.m_vehicle.GetCapacity()*(100+company.m_overcrowding)+50)/100;
  return capacity>v.m_vehicle.m_passengerCount;
 }
 static bool EqualQuality(Arrival a,int count,Arrival b,int otherCount){
  if(count!=otherCount)return false;
  for(int i=0;i<count;i++)if(a.Stop.m_line.m_stops[a.Index+i].m_segment.m_quality!=b.Stop.m_line.m_stops[b.Index+i].m_segment.m_quality)return false;
  return true;
 }
 struct OriginalTransfer {public int Index;public long ETA,Board;}
 static long ExactBoardingETA(CitizenData citizen,TransportPathSegment original,Arrival a,int count,ref long baseline,ref OriginalTransfer comparison){
  var line=a.Stop.m_line;var path=citizen.m_transportPath.m_path;int start=citizen.m_transportIndex,tail=start+count;
  bool sameOrBetter=true;
  for(int k=0;k<count;k++)if(line.m_stops[a.Index+k].m_segment.m_quality>path[start+k].m_quality){sameOrBetter=false;break;}
  if(sameOrBetter){
   if(tail==path.Length){
    // Match proved the entire remaining ride, including its final stop. Only
    // actual vehicles at this platform compete for this equivalent ride.
    long now=citizen.m_gameState.m_simulationTime.Ticks;
    if(StoppedServiceClosed(line,a.Index,now))return -1;
    long departure=VehicleDeparture(line,a.Index,a.Vehicle,now);
    int end=a.Index+count;
    if(departure>=0 && TimingReady(line,end) &&
       TimingAdd(ref departure,line.m_stops[end].m_timeOffset-line.m_stops[a.Index].m_timeOffset))return departure;
    // It is physically boardable, with an unknown ETA for ranking.
    return long.MaxValue;
   }
   long joined;long eta=ForecastAtTransfer(citizen,line,a.Index,count,a.Vehicle,false,tail,out joined);
   if(eta<0 && (eta!=StageTimeUnknown || joined<0))return -1;
   if(comparison.Index!=tail){
    comparison.Index=tail;var originalLine=original.m_line;int index=original.m_stopIndex;
    comparison.ETA=ForecastAtTransfer(citizen,originalLine,index,0,originalLine.m_stops[index].m_stoppedVehicle,false,tail,out comparison.Board);
   }
   if(eta>=0){
    // A known, feasible onward ride competes with other vehicles actually
    // present. Keep the original protection against missing the last run of
    // an operating period, including when service filtering is switched off.
    long gap=((TimingOptions()>>1)&2047)*TimingMinute;
    if(comparison.Board>=0 && joined>comparison.Board && joined-comparison.Board>gap &&
       comparison.ETA>=0 && eta>comparison.ETA)return -1;
    return eta;
   }
   return comparison.ETA==StageTimeUnknown && comparison.Board==joined?long.MaxValue:-1;
  }
  if(baseline==long.MinValue)baseline=OriginalForecast(citizen,original);
  if(baseline<0 || (baseline==long.MaxValue && line==original.m_line))return -1;
  long rated=Forecast(citizen,line,a.Index,count,a.Vehicle);
  return rated>baseline?-1:rated;
 }
 // Stable passenger-specific lottery for equal ETA, geometry and quality.
 // Weight by remaining capacity; no reservations or shared random stream.
 static double BoardingRace(CitizenData citizen,Arrival arrival){
  ulong value;
  unchecked{
   value=(uint)citizen.m_citizenID^((ulong)citizen.m_transportPath.m_pathFindTime*6364136223846793005UL);
   value^=((ulong)arrival.Stop.m_line.m_objectID<<32)^(uint)arrival.Index;
   value+=0x9e3779b97f4a7c15UL;value=(value^(value>>30))*0xbf58476d1ce4e5b9UL;
   value=(value^(value>>27))*0x94d049bb133111ebUL;value^=value>>31;
  }
  var vehicle=arrival.Vehicle.m_vehicle;var company=(CompanyData)arrival.Stop.m_line.m_owner;
  long capacity=((long)vehicle.GetCapacity()*(100+company.m_overcrowding)+50)/100;
  double free=Math.Max(1L,capacity-vehicle.m_passengerCount),uniform=((double)(uint)(value>>32)+.5)/4294967296.0;
  return -Math.Log(uniform)/free;
 }
 public static bool Choose(CitizenData citizen){
  if(citizen==null||citizen.m_currentTransport!=null||citizen.m_currentStop==null||citizen.m_timer>0||
   citizen.m_character==null||!citizen.m_character.m_atDestination)return true;
  var data=citizen.m_transportPath;int start=citizen.m_transportIndex;
  if(data==null||data.m_path==null||start<0||start>=data.m_path.Length||citizen.m_gameState==null||citizen.m_currentStop.m_stop==null)return true;
  Queries++;Ensure(citizen.m_gameState);
  if(SavedCycles.Count!=0 && !ApplySavedCycle(citizen))return false;
  var list=Stations[citizen.m_currentStop.m_stop] as ArrayList;if(list==null){EmptyQueries++;return true;}
  if(!Contiguous(data.m_path,start,data.m_pathFindTime))return true;
  // Saved waiting citizens can bypass TickInitTransport after enabling Stage.
  NormalizeRemaining(citizen);
  int required=RequiredRun(data.m_path,start);if(required==0)return true;
  var original=data.m_path[start] as TransportPathSegment;if(original==null)return true;
  long baseline=long.MinValue;
  var comparison=new OriginalTransfer();
  NearbyOriginal nearbyOriginal=null;bool nearbyOriginalChecked=false;
  Arrival best=null;int bestCount=0;long bestETA=long.MaxValue;NearbyPlan bestNearby=null;
  for(int i=0;i<list.Count;i++){
   var a=(Arrival)list[i];CandidateChecks++;if(!Boardable(a)||a.Stop.m_line.m_lineEditTime>=data.m_pathFindTime)continue;
   int covered=Match(data.m_path,start,a.Stop.m_line,a.Index);
   if(covered>=required){
    int minimum=JoinedRun(data.m_path,start,a.Stop.m_line,a.Index,required);
    if(minimum>=required && minimum<=covered){
     int selected=JoinedRun(data.m_path,start,a.Stop.m_line,a.Index,PreferredRun(data.m_path,start,required,covered));
     if(selected<minimum || selected>covered)selected=minimum;
     if(list.Count==1 && a.Stop==citizen.m_currentStop && NativeRun(data.m_path,start)>=selected)return true;
     long eta=RideRevisits(data.m_path,start,selected,a.Stop.m_line,a.Index,selected)?-1:
              ExactBoardingETA(citizen,original,a,selected,ref baseline,ref comparison);
     if(eta>=0){
      bool take=best==null || eta<bestETA || (eta==bestETA && bestNearby!=null);
      if(best!=null && eta==bestETA && bestNearby==null){
       if(EqualQuality(a,selected,best,bestCount))take=BoardingRace(citizen,a)<BoardingRace(citizen,best);
       else take=a.Time<best.Time || (a.Time==best.Time && (a.Stop.m_line.m_objectID<best.Stop.m_line.m_objectID ||
        (a.Stop.m_line.m_objectID==best.Stop.m_line.m_objectID && a.Index<best.Index)));
      }
      if(take){best=a;bestCount=selected;bestETA=eta;bestNearby=null;}
      if(start+selected==data.m_path.Length)continue;
     }
    }
   }
   var nearby=NearbyEvaluate(citizen,a.Stop.m_line,a.Index,a.Vehicle,ref nearbyOriginal,ref nearbyOriginalChecked);
   if(nearby!=null && (best==null || nearby.ETA<bestETA || (nearby.ETA==bestETA&&bestNearby!=null&&NearbyTieTake(citizen,a,nearby.Walk,best,bestNearby.Walk)))){best=a;bestCount=nearby.Count;bestETA=nearby.ETA;bestNearby=nearby;}
  }
  if(best==null)return true;
  if(best.Stop==citizen.m_currentStop&&NativeRun(data.m_path,start)>=bestCount)return true;
  if(bestNearby!=null?PrepareNearby(citizen,best.Stop.m_line,best.Index,bestNearby):Prepare(citizen,best.Stop.m_line,best.Index,bestCount)){
   if(best.Stop!=citizen.m_currentStop)citizen.SetCurrentStop(best.Stop);return true;
  }
  return true;
 }
}

public static partial class CIM2StageTransit {
 public static long TransferChecks,TransferReplacements;
 static ulong TransferTie(CitizenData citizen,int slot){
  unchecked{ulong x=(uint)citizen.m_citizenID^((ulong)citizen.m_transportPath.m_pathFindTime*6364136223846793005UL)^(uint)slot;
   x^=x>>30;x*=0xbf58476d1ce4e5b9UL;x^=x>>27;x*=0x94d049bb133111ebUL;return x^(x>>31);}
 }
 static bool TransferZoneValue(LineData line,int slot,out int zone){
  zone=-1;if(line==null || !(line.m_owner is CompanyData) || line.m_stops==null || slot<0 || slot>=line.m_stops.Length || line.m_stops[slot]==null || line.m_stops[slot].m_stop==null)return false;
  try{zone=line.GetZone(slot);return zone>=0 && zone<32;}catch(NullReferenceException){return false;}
 }
 static bool TransferZone(LineData line,int slot,ref int zones){int zone;if(!TransferZoneValue(line,slot,out zone))return false;zones|=1<<zone;return true;}
 static bool TransferCross(LineData line,int slot,out bool crosses){int a,b;crosses=false;if(!TransferZoneValue(line,slot,out a)||!TransferZoneValue(line,slot+1,out b))return false;crosses=a!=b;return true;}
 // Only a positive result from a deserialized, unboarded plan is retained.
 // Normal frame processing never scans passenger paths for saved cycles.
 sealed class SavedCycle {
  public CitizenData.PathData Data;public S[] Path;public long[] Quotes;public int Start;public long Found;
  public S[] Result;public long[] Costs;public uint Length,OriginalLength;
  public long CheckAfter,Until,LastStamp;public LineData.Vehicle LastVehicle;
 }
 static readonly Hashtable SavedCycles=Hashtable.Synchronized(new Hashtable());
 const int MaxSavedCycles=8192;
 public static long SavedPlansChecked,SavedCyclesQueued,SavedCyclesRepaired,SavedCycleLimitHits,SavedCycleTimingRejected,SavedCycleWaits,SavedCycleUnresolved;
 public static void InspectSavedPlan(CitizenData citizen){
  if(citizen==null || citizen.m_currentTransport!=null)return;
  var data=citizen.m_transportPath;int start=citizen.m_transportIndex;
  if(data==null || data.m_path==null || data.m_segmentCost==null || data.m_path.Length!=data.m_segmentCost.Length ||
     start<0 || start+1>=data.m_path.Length || data.m_path.Length>8192)return;
  SavedPlansChecked++;var seen=new Hashtable();
  for(int i=start;i<data.m_path.Length;i++){
   var node=data.m_path[i] as TransportPathSegment;if(node==null)continue;
   if(seen.ContainsKey(node)){
    lock(SavedCycles.SyncRoot){
     if(SavedCycles.Count<MaxSavedCycles){
      SavedCycles[citizen]=new SavedCycle(){Data=data,Path=data.m_path,Quotes=data.m_segmentCost,Start=start,Found=data.m_pathFindTime};
      SavedCyclesQueued++;
     }else SavedCycleLimitHits++;
    }
    return;
   }
   seen.Add(node,node);
  }
 }
 static bool PhysicalStageWalk(object handle,GameState state,object layout,TransportPathSegment node,
                               TransportPathSegment target,int index,out uint distance){
  if(layout!=null){
   long walk;int publishedStatus=CIM2WalkTiming.TryGetPublishedStageTransferWalk(handle,state,node,target,out walk);
   distance=publishedStatus==1 && walk>=0 && walk<=uint.MaxValue/2?(uint)walk*2:uint.MaxValue;
   return publishedStatus==4 || distance!=uint.MaxValue;
  }
  distance=uint.MaxValue;
  var native=node.m_connectedTo;
  if(native==null || index<0 || index>=native.Length || !Object.ReferenceEquals(native[index],target))return false;
  if(CIM2WalkTiming.InspectStatus(handle,state)==1){
   distance=CIM2WalkTiming.To(handle,CIM2WalkTiming.Row(handle,node),index);return true;
  }
  int pair;int row=CIM2WalkTiming.StationReadRow(handle,state,node);
  int status=CIM2WalkTiming.TryReadStationDistance(handle,state,row,index,false,out pair,out distance);
  if(status==0 && pair>=0)CIM2WalkTiming.PrioritizeStationPair(handle,state,pair);
  if(status==4){distance=uint.MaxValue;return true;}
  return status==1;
 }
 static bool SavedEdge(S from,S to,out uint length){
  length=0;if(from==null || from.m_connectedTo==null)return false;bool found=false;
  for(int i=0;i<from.m_connectedTo.Length;i++)if(from.m_connectedTo[i]==to){
   uint next=from.GetConnectionLengthTo(i);if(found && next!=length)return false;length=next;found=true;
  }
  return found;
 }
 // The native transfer walk starts at the physical alighting stop. Two
 // exact rides can share it while only the planned segment has a graph edge.
 static bool InheritTransferWalk(TransportPathSegment planned,TransportPathSegment alternate,TransportPathSegment next,out long walk){
  walk=0;
  if(planned==null || planned==alternate || !Valid(planned.m_line,planned.m_stopIndex) ||
     !Valid(alternate.m_line,alternate.m_stopIndex) || !Valid(next.m_line,next.m_stopIndex))return false;
  var oldStop=planned.m_line.m_stops[planned.m_stopIndex];var alight=planned.m_line.m_stops[planned.m_stopIndex+1].m_stop;
  if(oldStop.m_segment!=planned || alternate.m_line.m_stops[alternate.m_stopIndex].m_segment!=alternate ||
     next.m_line.m_stops[next.m_stopIndex].m_segment!=next || alight!=alternate.m_line.m_stops[alternate.m_stopIndex+1].m_stop ||
     !alight.CanStopHere() || next.m_connectedFrom==null)return false;
  uint length;if(!SavedEdge(planned,next,out length))return false;
  bool found=false;
  for(int i=0;i<next.m_connectedFrom.Length;i++)if(next.m_connectedFrom[i]==planned){
   if(next.GetConnectionLengthFrom(i)!=length)return false;found=true;
  }
  if(found){var state=planned.m_line.m_gameState;if(StageTransferDistance(StageWalkHandle(state),state,planned,next,out walk)!=1)return false;}
  return found;
 }
 static bool SavedZones(S[] path,int count,LineData line,out int zones){
  zones=0;
  for(int i=0;i<count;i++){
   var node=path[i] as TransportPathSegment;if(node==null || node.m_line==null)return false;
   if(node.m_line.m_owner==line.m_owner && node.m_line.m_type==line.m_type &&
      (!TransferZone(node.m_line,node.m_stopIndex,ref zones) || !TransferZone(node.m_line,node.m_stopIndex+1,ref zones)))return false;
  }
  return true;
 }
 static bool BuildSavedRide(CitizenData citizen,SavedCycle record){
  var data=record.Data;var path=record.Path;var quotes=record.Quotes;int start=record.Start;
  var current=path[start] as TransportPathSegment;
  if(current==null || !Valid(current.m_line,current.m_stopIndex) || current.m_line.m_stops[current.m_stopIndex]!=citizen.m_currentStop ||
     data.m_length==uint.MaxValue)return false;
  var kept=new S[path.Length];var prices=new long[path.Length];
  Array.Copy(path,kept,start);Array.Copy(quotes,prices,start);
  var seen=new Hashtable();var changedLines=new Hashtable();int used=start;ulong removed=0;
  for(int i=start;i<path.Length;i++){
   var node=path[i] as TransportPathSegment;
   if(node==null || !Valid(node.m_line,node.m_stopIndex) || !node.m_line.m_active || !node.m_line.m_complete ||
      node.m_line.m_type==null || !(node.m_line.m_owner is CompanyData) || node.m_line.m_stops[node.m_stopIndex].m_segment!=node ||
      node.m_line.m_lineEditTime>=record.Found || node.m_line.m_gameState!=citizen.m_gameState || quotes[i]<0)return false;
   object prior=seen[node];
   if(prior==null){seen[node]=used;kept[used]=node;prices[used++]=quotes[i];continue;}
   int first=(int)prior;
   // Remove a closed same-line walk from X back to the identical X. Retain
   // the first boarding quote and each later line block's original ticket.
   for(int k=first+1;k<=used;k++){
    var next=k==used?node:(TransportPathSegment)kept[k];uint edge;
    if(next.m_line!=node.m_line || (k==used?quotes[i]:prices[k])!=0 || !SavedEdge(kept[k-1],next,out edge))return false;
    removed+=(ulong)edge+next.m_length;
    if(k<used)seen.Remove(next);
   }
   used=first+1;changedLines[node.m_line]=node.m_line;
  }
  if(used==path.Length || removed>data.m_length || used<=start)return false;
  foreach(LineData line in changedLines.Keys){
   int before,after;
   if(!SavedZones(path,path.Length,line,out before) || !SavedZones(kept,used,line,out after) || before!=after)return false;
  }
  // The kept neighbors at each splice are the exact original objects.
  // Verify the remaining native directed connections as well as their ETA.
  for(int i=Math.Max(1,start);i<used;i++){uint edge;if(!SavedEdge(kept[i-1],kept[i],out edge))return false;}
  var result=new S[used];Array.Copy(kept,result,used);
  var costs=new long[used];Array.Copy(prices,costs,used);
  record.Result=result;record.Costs=costs;record.OriginalLength=data.m_length;record.Length=data.m_length-(uint)removed;return true;
 }
 static long SavedETA(SavedCycle record,GameState state,long now,long departure,int options){
  long joined;
  return departure<0?StageTimeUnknown:StageTimingArrival(record.Result,record.Start,0,null,0,state,now,departure,
   (options&1)!=0,(options>>1)&2047,(options>>12)&2047,record.Result.Length,out joined);
 }
 static bool ApplySavedCycle(CitizenData citizen){
  var record=SavedCycles[citizen] as SavedCycle;if(record==null)return true;
  var data=citizen.m_transportPath;var vehicle=citizen.m_currentStop.m_stoppedVehicle;
  bool same=data==record.Data && data.m_path==record.Path && data.m_segmentCost==record.Quotes &&
            data.m_pathFindTime==record.Found && citizen.m_transportIndex==record.Start &&
            (record.Result==null || data.m_length==record.OriginalLength);
  if(!same){SavedCycles.Remove(citizen);return true;}
  var arrival=Entries[citizen.m_currentStop] as Arrival;
  if(arrival==null || arrival.Vehicle!=vehicle || !Boardable(arrival))return true;
  var state=citizen.m_gameState;long now=state.m_simulationTime.Ticks;
  if(record.CheckAfter>now)return false;
  long stamp=vehicle.m_nextDeparture!=0?vehicle.m_nextDeparture:vehicle.m_departure;
  if(record.CheckAfter==0 && vehicle==record.LastVehicle && stamp==record.LastStamp)return true;
  record.CheckAfter=0;record.LastVehicle=vehicle;record.LastStamp=stamp;
  if(!BuildSavedRide(citizen,record)){SavedCycleUnresolved++;return true;}
  int options=TimingOptions();var line=arrival.Stop.m_line;int slot=arrival.Index;
  long departure=VehicleDeparture(line,slot,vehicle,now),eta=SavedETA(record,state,now,departure,options);
  if(eta>=0){
   data.m_path=record.Result;data.m_segmentCost=record.Costs;data.m_length=record.Length;
   SavedCycles.Remove(citizen);SavedCyclesRepaired++;return true;
  }
  SavedCycleTimingRejected++;
  if(eta==StageWindowClosed){
   int buffer=(options>>12)&2047,gap=(options>>1)&2047;
   if(record.Until==0)record.Until=now+(long)buffer*TimingMinute;
   long cursor=Math.Max(now,departure);
   // Timetables are minute-granular in normal play. Bound even malformed or
   // ultra-dense schedules. Only a complete feasible future ride permits a hold.
   for(int i=0;i<128 && cursor<record.Until;i++){
    long next=TimingBoard(line,slot,cursor+1,false,gap,buffer);
    if(next<=cursor || next>record.Until)break;
    if(SavedETA(record,state,next,next,options)>=0){
     record.CheckAfter=next;SavedCycleWaits++;return false;
    }
    cursor=next;
   }
  }
  // No safe equivalent departure was proved. Retain the evidence for the
  // next distinct vehicle or until native advancement replaces this plan.
  SavedCycleUnresolved++;return true;
 }
 static bool TransferPassed(LineData line,int slot,long anchor){
  var v=line.m_stops[slot].m_stoppedVehicle;
  return v!=null && v.m_line==line && v.m_vehicle!=null && v.m_nextDeparture==0 && v.m_departure==anchor;
 }
 public static bool NormalizeTransfer(CitizenData citizen){
  // Graph updates can replace connection arrays. An inconclusive local read
  // must retain the already selected route, never escape into a simulation tick.
  try{return NormalizeTransferCore(citizen);}catch(NullReferenceException){return false;}catch(IndexOutOfRangeException){return false;}
 }
 static bool TransferFareContext(S[] path,LineData line,int start,long found,out int zones,out bool otherCross){
  zones=0;otherCross=false;
  if(line.m_type==null || !(line.m_owner is CompanyData))return false;
  LineData previous=null;bool currentBlock=false;
  for(int i=0;i<path.Length;i++){
   var node=path[i] as TransportPathSegment;
   if(node==null || node.m_line==null)return false;
   var owner=node.m_line;
   if(!(owner.m_owner is CompanyData))return false;
   // TickIdle projects the whole path onto one company before deciding
   // whether this is a new line block. Foreign companies do not reset it;
   // this company's other vehicle types do reset it.
   if(owner.m_owner!=line.m_owner)continue;
   int slot=node.m_stopIndex;
   if(owner.m_type==null || owner.m_lineEditTime>=found || !Valid(owner,slot) ||
      owner.m_stops[slot].m_segment!=node)return false;
   if(owner.m_type==line.m_type){
    int before,after;if(!TransferZoneValue(owner,slot,out before)||!TransferZoneValue(owner,slot+1,out after))return false;
    zones|=(1<<before)|(1<<after);
    if(owner!=previous){
     if(i==start)currentBlock=true;
     else otherCross|=before!=after;
    }
   }
   previous=owner;
  }
  return currentBlock;
 }
 static bool NormalizeTransferCore(CitizenData citizen){
  if(citizen==null || citizen.m_timer!=2 || citizen.m_gameState==null || citizen.m_currentTransport==null)return false;
  var data=citizen.m_transportPath;int start=citizen.m_transportIndex;
  if(data==null || data.m_path==null || data.m_segmentCost==null || data.m_path.Length!=data.m_segmentCost.Length ||
     start<=0 || start>=data.m_path.Length || data.m_path.Length>8192 || data.m_length==uint.MaxValue || data.m_segmentCost[start]<0)return false;
  var path=data.m_path;var quotes=data.m_segmentCost;uint oldLength=data.m_length;long found=data.m_pathFindTime;
  var from=path[start-1] as TransportPathSegment;var chosen=path[start] as TransportPathSegment;
  if(from==null || chosen==null || from.m_line==null || chosen.m_line==null || from.m_line==chosen.m_line ||
     citizen.m_currentTransport.m_line!=from.m_line)return false;
  var line=chosen.m_line;int selected=chosen.m_stopIndex;
  var stops=line.m_stops;var sourceStops=from.m_line.m_stops;long lineEdit=line.m_lineEditTime,sourceEdit=from.m_line.m_lineEditTime;
  if(!Valid(from.m_line,from.m_stopIndex) || from.m_line.m_stops[from.m_stopIndex].m_segment!=from || from.m_line.m_lineEditTime>=data.m_pathFindTime)return false;
  if(!line.m_active || !line.m_complete || line.m_gameState!=citizen.m_gameState || selected<=1 || !Valid(line,selected) || line.m_stops[selected].m_segment!=chosen)return false;
  GameState walkWorld=citizen.m_gameState;object walkHandle=StageWalkHandle(walkWorld);if(walkHandle==null)return false;
  var walkLayout=CIM2WalkTiming.PlanningLayoutKey(walkHandle);
  var edges=CIM2WalkTiming.PlanningLinks(walkHandle,from,false);if(edges==null)return false;
  uint original=uint.MaxValue;bool linked=false;
  for(int i=0;i<edges.Length;i++)if(edges[i]==chosen){
   uint length;if(!PhysicalStageWalk(walkHandle,walkWorld,walkLayout,from,chosen,i,out length) || linked && length!=original)return false;
   original=length;linked=true;
  }
  if(!linked || original==uint.MaxValue || original<=20480 || data.m_length<original)return false;
  bool possible=false;
  for(int i=0;i<edges.Length;i++){
   var near=edges[i] as TransportPathSegment;
   if(near==null || near.m_line!=line || near.m_stopIndex<1 || near.m_stopIndex>=selected)continue;
   uint length;if(!PhysicalStageWalk(walkHandle,walkWorld,walkLayout,from,near,i,out length)){
    if(walkLayout==null)return false;continue;
   }
   if((ulong)length+20480UL<original){possible=true;break;}
  }
  if(!possible || !Contiguous(path,start,data.m_pathFindTime))return false;
  TransferChecks++;int run=NativeRun(path,start);if(run<=0 || selected+run>=line.m_stops.Length || !TimingReady(line,selected+run))return false;
  int zones=0;
  for(int k=0;k<run;k++)if(!Valid(line,selected+k) || path[start+k]!=line.m_stops[selected+k].m_segment || !TransferZone(line,selected+k,ref zones))return false;
  if(!TransferZone(line,selected+run,ref zones))return false;
  bool crosses;if(!TransferCross(line,selected,out crosses))return false;int quality=line.m_stops[selected].m_stop.GetQuality();
  long now=citizen.m_gameState.m_simulationTime.Ticks,ready=now;int options=TimingOptions(),gap=(options>>1)&2047,buffer=(options>>12)&2047;bool service=(options&1)!=0;
  if(!TimingAdd(ref ready,TimingWalk(original/2,citizen.m_gameState)))return false;
  long board=TimingBoard(line,selected,ready,service,gap,buffer),offset=line.m_stops[selected].m_timeOffset;
  if(board<0 || offset<0 || board<offset)return false;long anchor=board-offset;
  int best=-1;uint bestWalk=original;ulong bestTie=ulong.MaxValue,bestLength=0;
  bool fareTried=false,fareReady=false,fareOtherCross=false;int fareZones=0;
  for(int edge=0;edge<edges.Length;edge++){
   var near=edges[edge] as TransportPathSegment;
   if(near==null || near.m_line!=line || near.m_stopIndex<1 || near.m_stopIndex>=selected)continue;
   int first=near.m_stopIndex;uint walk;
   if(!PhysicalStageWalk(walkHandle,walkWorld,walkLayout,from,near,edge,out walk)){
    if(walkLayout==null)return false;continue;
   }
   if((ulong)walk+20480UL>=original || walk>bestWalk || !Valid(line,first) || line.m_stops[first].m_segment!=near ||
      !line.m_stops[first].m_stop.CanStopHere() || line.m_stops[first].m_stop.GetQuality()<quality || path.Length+selected-first>8192)continue;
   bool nearCross;if(!TransferCross(line,first,out nearCross))continue;
   bool ambiguous=false;
   for(int j=0;walkLayout==null && j<edges.Length;j++)if(edges[j]==near){
    uint duplicateWalk;if(!PhysicalStageWalk(walkHandle,walkWorld,walkLayout,from,near,j,out duplicateWalk))return false;
    if(duplicateWalk!=walk){ambiguous=true;break;}
   }
   if(ambiguous)continue;
   long arrival=now;if(!TimingAdd(ref arrival,TimingWalk(walk/2,citizen.m_gameState)))continue;
   long nextBoard=TimingBoard(line,first,arrival,service,gap,buffer),firstOffset=line.m_stops[first].m_timeOffset;
   if(nextBoard<0 || firstOffset<0 || nextBoard<firstOffset || nextBoard-firstOffset!=anchor)continue;
   int allZones=zones;bool valid=true;ulong added=0;long time=nextBoard;
   for(int slot=first;slot<selected;slot++){
    var node=line.m_stops[slot].m_segment;var next=line.m_stops[slot+1].m_segment;
    if(!Valid(line,slot) || node==null || next==null || node.m_line!=line || node.m_stopIndex!=slot || node.m_quality>chosen.m_quality ||
       node.m_groupObject!=chosen.m_groupObject || (node.m_typeMask&chosen.m_typeMask)!=chosen.m_typeMask ||
       !TransferZone(line,slot,ref allZones) || !TimingNextReady(line,slot) ||
       !TimingAdd(ref time,line.m_stops[slot+1].m_timeOffset-line.m_stops[slot].m_timeOffset) ||
       (slot>first && TransferPassed(line,slot,anchor))){valid=false;break;}
    bool zero=false;if(node.m_connectedTo!=null)for(int j=0;j<node.m_connectedTo.Length;j++)if(node.m_connectedTo[j]==next && node.GetConnectionLengthTo(j)==0){zero=true;break;}
    if(!zero){valid=false;break;}added+=node.m_length;
   }
   if(!valid || time!=board || TransferPassed(line,selected,anchor) || RideRevisits(path,start,0,line,first,selected-first))continue;
   if(allZones!=zones || nearCross!=crosses){
    // The old local equality guard remains the common fast path. Only when
    // it fails, prove that the complete native ticket basis is identical:
    // no new company/type zone and no change to signed line-block counts.
    // This preserves every daily/monthly/zero-quote branch and its original
    // random draw; the existing boarding quote is moved, never recomputed.
    if(!fareTried){fareTried=true;fareReady=TransferFareContext(path,line,start,found,out fareZones,out fareOtherCross);}
    if(!fareReady || (allZones&~fareZones)!=0 || (nearCross!=crosses&&!fareOtherCross))continue;
   }
   ulong length=(ulong)oldLength-original+walk+added;if(length>uint.MaxValue)continue;
   ulong tie=TransferTie(citizen,first);
   if(best<0 || walk<bestWalk || (walk==bestWalk && tie<bestTie)){best=first;bestWalk=walk;bestTie=tie;bestLength=length;}
  }
  if(best<0)return false;
  if(data.m_path!=path || data.m_segmentCost!=quotes || data.m_length!=oldLength || data.m_pathFindTime!=found || line.m_stops!=stops || from.m_line.m_stops!=sourceStops ||
     !Object.ReferenceEquals(walkHandle,StageWalkHandle(walkWorld)) ||
     !Object.ReferenceEquals(walkLayout,CIM2WalkTiming.PlanningLayoutKey(walkHandle)) ||
     !Object.ReferenceEquals(edges,CIM2WalkTiming.PlanningLinks(walkHandle,from,false)) ||
     line.m_lineEditTime!=lineEdit || from.m_line.m_lineEditTime!=sourceEdit)return false;
  int count=selected-best;var result=new S[path.Length+count];var costs=new long[result.Length];
  Array.Copy(path,0,result,0,start);Array.Copy(quotes,0,costs,0,start);
  for(int i=0;i<count;i++)result[start+i]=line.m_stops[best+i].m_segment;
  Array.Copy(path,start,result,start+count,path.Length-start);Array.Copy(quotes,start,costs,start+count,path.Length-start);
  costs[start]=quotes[start];costs[start+count]=0;
  // This is strictly internal: preserve all endpoint refs/offsets/lanes,
  // find time, consumed prefix and index, even on a ring with repeated nodes.
  data.m_path=result;data.m_segmentCost=costs;data.m_length=(uint)bestLength;
  AllocatedNodes+=result.Length;Replacements++;TransferReplacements++;return true;
 }
}


public static partial class CIM2StageTransit {
 public static long NearbyChecks,NearbyCertificates,NearbyReplacements,NearbyCalls,NearbyOtherLine,NearbyFarePasses,NearbyUnknownGeometry;
 public static long NearbyWaitingMeasurements,NearbyRetired,NearbyNoPath,NearbyTooFar;
 const long NearbyExtraWalkLimit=100L*1024L;
 sealed class NearbyPlan {public int Count;public long ETA,Walk;public ulong Length;public object Handle;}
 sealed class NearbyOriginal {
  public object Handle;
  public TransportPathSegment Onward;
  public BuildingData Building;
  public int Run,Tail;
  public long Walk,ETA;
  public ulong ReplacedLength;
 }
 static bool NearbyTieTake(CitizenData citizen,Arrival candidate,long walk,Arrival best,long bestWalk){
  if(walk!=bestWalk)return walk<bestWalk;
  uint quality=candidate.Stop.m_line.m_stops[candidate.Index].m_segment.m_quality;
  uint otherQuality=best.Stop.m_line.m_stops[best.Index].m_segment.m_quality;
  if(quality!=otherQuality)return quality<otherQuality;
  return BoardingRace(citizen,candidate)<BoardingRace(citizen,best);
 }
 public static int StageNearbyAlightWalkVersion(){return 2;}
 static bool NearbyPublishedDistance(CitizenData citizen,NearbyOriginal trip,TransportPathSegment from,out long walk){
  int status;
  var state=citizen.m_gameState;
  if(trip.Onward!=null){
   status=CIM2WalkTiming.TryGetPublishedStageTransferWalk(trip.Handle,state,from,trip.Onward,out walk);
  }else{
   var stop=from.m_line.m_stops[from.m_stopIndex+1].m_stop;
   status=CIM2WalkTiming.TryGetPublishedStageBuildingWalk(trip.Handle,state,trip.Building,citizen.m_citizenID,stop,out walk);
  }
  if(status==1 && walk>=0 && walk<=uint.MaxValue/2)return true;
  if(status==0)NearbyWaitingMeasurements++;
  else if(status==2)NearbyRetired++;
  // A local transfer can be ineligible even with a physical walk. Only a
  // published building no-path result reports confirmed pedestrian failure.
  else if(status==4 && trip.Onward==null)NearbyNoPath++;
  else NearbyUnknownGeometry++;
  return false;
 }
 static NearbyOriginal ReadNearbyOriginal(CitizenData citizen,TransportPathSegment first){
  object handle=CIM2WalkTiming.PublishedStageWalkHandle(citizen.m_gameState);
  if(handle==null){NearbyWaitingMeasurements++;return null;}
  var data=citizen.m_transportPath;var path=data.m_path;int start=citizen.m_transportIndex;
  int run=NativeRun(path,start);int tail=start+run;
  if(run<=0 || data.m_segmentCost[start]<0 || data.m_length==uint.MaxValue)return null;
  var last=path[tail-1] as TransportPathSegment;
  var onward=tail<path.Length?path[tail] as TransportPathSegment:null;
  if(last==null || !Valid(last.m_line,last.m_stopIndex) ||
     (tail<path.Length && (onward==null || !Valid(onward.m_line,onward.m_stopIndex))) ||
     !PassengerTransitionAllowed(last,onward))return null;
  var trip=new NearbyOriginal{Handle=handle,Run=run,Tail=tail,Onward=onward,Building=citizen.m_targetLocation};
  if(!NearbyPublishedDistance(citizen,trip,last,out trip.Walk))return null;
  trip.ETA=OriginalForecast(citizen,first,handle);if(trip.ETA<0)return null;
  trip.ReplacedLength=(ulong)trip.Walk*2;
  for(int k=start;k<tail;k++){
   if(k>start && data.m_segmentCost[k]!=0)return null;
   trip.ReplacedLength+=path[k].m_length;
  }
  return trip.ReplacedLength<=data.m_length?trip:null;
 }
 static bool NearbyFare(CitizenData citizen,LineData line,int index,int count,int run){
  var data=citizen.m_transportPath;var path=data.m_path;int start=citizen.m_transportIndex;
  var first=path[start] as TransportPathSegment;var old=first.m_line;
  if(old.m_owner!=line.m_owner || old.m_type!=line.m_type || line.m_type==null || !(line.m_owner is CompanyData) ||
     line.m_stops[index].m_segment.m_quality>first.m_quality)return false;
  // Native pricing projects onto a company. Avoid joining an existing block
  // even if an intervening foreign company hides it in the full path.
  for(int i=0;i<path.Length;i++)if(i<start || i>=start+run){var node=path[i] as TransportPathSegment;if(node==null || node.m_line==line)return false;}
  // Foreign companies are skipped by native ticket grouping. Replacing A in
  // A -> foreign -> A can split one company-projected block into two, changing
  // the single-line discount even when the geographic zone union is equal.
  int oldBlocks=0,newBlocks=0;LineData oldPrevious=null,newPrevious=null;
  for(int i=0;i<path.Length;i++){
   var node=path[i] as TransportPathSegment;if(node==null || node.m_line==null)return false;var owner=node.m_line;
   if(owner.m_owner==line.m_owner){if(owner.m_type==line.m_type && owner!=oldPrevious)oldBlocks++;oldPrevious=owner;}
   if(i==start){if(newPrevious!=line)newBlocks++;newPrevious=line;}
   if(i>=start && i<start+run)continue;
   if(owner.m_owner==line.m_owner){if(owner.m_type==line.m_type && owner!=newPrevious)newBlocks++;newPrevious=owner;}
  }
  if(oldBlocks!=newBlocks)return false;
  int original;bool otherCross;if(!TransferFareContext(path,old,start,data.m_pathFindTime,out original,out otherCross))return false;
  bool crossOld,crossNew;if(!TransferCross(old,first.m_stopIndex,out crossOld) || !TransferCross(line,index,out crossNew) || (crossOld!=crossNew&&!otherCross))return false;
  int zones=0;
  for(int i=0;i<path.Length;i++){
   if(i>=start && i<start+run)continue;
   var node=path[i] as TransportPathSegment;if(node==null)return false;
   if(node.m_line.m_owner==line.m_owner && node.m_line.m_type==line.m_type &&
      (!TransferZone(node.m_line,node.m_stopIndex,ref zones)||!TransferZone(node.m_line,node.m_stopIndex+1,ref zones)))return false;
  }
  for(int i=index;i<=index+count;i++)if(!TransferZone(line,i,ref zones))return false;
  return zones==original;
 }
 static long NearbySuffix(CitizenData citizen,NearbyOriginal trip,long arrival,long walk){
  var state=citizen.m_gameState;
  if(!TimingAdd(ref arrival,TimingWalk(walk,state)))return -1;
  if(trip.Onward==null){
   // Exact matches rank by arrival at the original alighting stop. Subtract
   // its common egress time so both branches compare on that same scale.
   long oldWalkTicks=TimingWalk(trip.Walk,state);
   return oldWalkTicks>=0 && arrival>=oldWalkTicks?arrival-oldWalkTicks:-1;
  }
  int options=TimingOptions();long joined;
  return StageTimingArrival(citizen.m_transportPath.m_path,trip.Tail,0,null,0,state,arrival,-1,
                           (options&1)!=0,(options>>1)&2047,(options>>12)&2047,-1,out joined,trip.Handle);
 }
 static NearbyPlan NearbyEvaluate(CitizenData citizen,LineData line,int index,LineData.Vehicle vehicle,
                                  ref NearbyOriginal trip,ref bool originalChecked){
  NearbyCalls++;
  var data=citizen.m_transportPath;int start=citizen.m_transportIndex;
  if(data==null || data.m_path==null || data.m_segmentCost==null || data.m_path.Length!=data.m_segmentCost.Length || start<0 || start>=data.m_path.Length || data.m_path.Length>8192)return null;
  var first=data.m_path[start] as TransportPathSegment;
  if(first==null || first.m_line==line || !Valid(first.m_line,first.m_stopIndex) || !Valid(line,index) || line.m_lineEditTime>=data.m_pathFindTime ||
     line.m_gameState!=citizen.m_gameState || line.m_stops[index].m_stop!=citizen.m_currentStop.m_stop || first.m_line.m_stops[first.m_stopIndex].m_stop!=citizen.m_currentStop.m_stop || line.m_owner!=first.m_line.m_owner || line.m_type!=first.m_line.m_type ||
     !BusPassengerStopAllowed(line,index))return null;
  NearbyOtherLine++;
  long now=citizen.m_gameState.m_simulationTime.Ticks,board=VehicleDeparture(line,index,vehicle,now);
  if(board<0 || StoppedServiceClosed(line,index,now))return null;
  if(!originalChecked){trip=ReadNearbyOriginal(citizen,first);originalChecked=true;}
  if(trip==null)return null;
  NearbyPlan best=null;ulong added=0;
  for(int end=index+1;end<line.m_stops.Length;end++){
   if(!Valid(line,end-1) || !TimingNextReady(line,end-1))break;
   var node=line.m_stops[end-1].m_segment;if(!PassengerSegmentAllowed(node))break;
   added+=node.m_length;int count=end-index;
   NearbyChecks++;
   if(!line.m_stops[end].m_stop.CanStopHere() || !PassengerTransitionAllowed(node,trip.Onward))continue;
   long walk;
   if(!NearbyPublishedDistance(citizen,trip,node,out walk))continue;
   if(walk-trip.Walk>NearbyExtraWalkLimit){NearbyTooFar++;continue;}
   if(!NearbyFare(citizen,line,index,count,trip.Run))continue;
   NearbyCertificates++;NearbyFarePasses++;
   long arrival=board;
   if(!TimingAdd(ref arrival,line.m_stops[end].m_timeOffset-line.m_stops[index].m_timeOffset))continue;
   long eta=NearbySuffix(citizen,trip,arrival,walk);
   if(eta<0 || eta>trip.ETA || (best!=null && (eta>best.ETA || (eta==best.ETA && walk>=best.Walk))) ||
      RideRevisits(data.m_path,start,trip.Run,line,index,count))continue;
   // The saved total includes both riding and walking in doubled walk units.
   // Preserve all other components by applying only the changed components.
   ulong length=(ulong)data.m_length-trip.ReplacedLength+added+(ulong)walk*2;
   if(length>uint.MaxValue || data.m_path.Length-trip.Run+count>8192)continue;
   best=new NearbyPlan{Count=count,ETA=eta,Walk=walk,Length=length,Handle=trip.Handle};
  }
  return best;
 }
 static bool PrepareNearby(CitizenData citizen,LineData line,int index,NearbyPlan plan){
  if(citizen.m_currentTransport!=null || citizen.m_timer>0 || citizen.m_currentStop==null ||
     citizen.m_character==null || !citizen.m_character.m_atDestination ||
     !Object.ReferenceEquals(plan.Handle,CIM2WalkTiming.PublishedStageWalkHandle(citizen.m_gameState)))return false;
  int count=plan.Count;
  var data=citizen.m_transportPath;var original=data.m_path;var quotes=data.m_segmentCost;int start=citizen.m_transportIndex,run=NativeRun(original,start);
  var path=new S[original.Length-run+count];var costs=new long[path.Length];
  Array.Copy(original,0,path,0,start);Array.Copy(quotes,0,costs,0,start);
  for(int k=0;k<count;k++)path[start+k]=line.m_stops[index+k].m_segment;
  costs[start]=quotes[start];Array.Copy(original,start+run,path,start+count,original.Length-start-run);Array.Copy(quotes,start+run,costs,start+count,original.Length-start-run);
  S oldFirst=original[start],oldLast=original[start+run-1];
  if(data.m_startSegment1==oldFirst)data.m_startSegment1=path[start];if(data.m_startSegment2==oldFirst)data.m_startSegment2=path[start];
  if(data.m_endSegment1==oldLast)data.m_endSegment1=path[start+count-1];if(data.m_endSegment2==oldLast)data.m_endSegment2=path[start+count-1];
  data.m_path=path;data.m_segmentCost=costs;data.m_length=(uint)plan.Length;AllocatedNodes+=path.Length;Replacements++;NearbyReplacements++;return true;
 }
}
