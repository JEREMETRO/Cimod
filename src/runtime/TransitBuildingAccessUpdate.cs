using System;
using System.Collections.Generic;
using System.Threading;

public static partial class CIM2WalkTiming {
 const int NativeAccessDefault=0,NativeAccessStrategyB=1,NativeAccessDiagnosticTtl=2,NativeAccessForceFull=3;
 const long NativeAccessTenMinutes=10L*TimeSpan.TicksPerMinute;
 static readonly int nativeAccessUpdateMode=ReadNativeAccessUpdateMode();
 static readonly long nativeAccessReviewDuration=ReadNativeAccessReviewMinutes()*TimeSpan.TicksPerMinute;
 static GameState nativeAccessEditedWorld;
 static int nativeAccessEditedEpoch;
 static long nativeAccessEditedAt=-1;
 static long nativeAccessEditEpochs,nativeAccessLookups,nativeAccessCold,nativeAccessDirtyCold,nativeAccessAgeRejected;
 static long nativeAccessCacheHits,nativeAccessDenseHits,nativeAccessFirstNative,nativeAccessJoined,nativeAccessValidated;
 static long nativeAccessNoRoad,nativeAccessUnvalidated,nativeAccessForceQueries;

 static int ReadNativeAccessUpdateMode(){
  if(String.Equals(Environment.GetEnvironmentVariable("CIM2_WALK_FORCE_FULL"),"1",StringComparison.Ordinal))
   return NativeAccessForceFull;
  var mode=Environment.GetEnvironmentVariable("CIM2_WALK_ACCESS_UPDATE");
  if(String.Equals(mode,"B",StringComparison.Ordinal))return NativeAccessStrategyB;
  return String.Equals(mode,"TTL",StringComparison.Ordinal)?NativeAccessDiagnosticTtl:NativeAccessDefault;
 }
 static int ReadNativeAccessReviewMinutes(){
  return String.Equals(Environment.GetEnvironmentVariable("CIM2_WALK_ACCESS_B_REVIEW_MINUTES"),"30",StringComparison.Ordinal)?30:10;
 }
 static bool UseNativeAccessUpdate(Preparation p){
  return !p.Offline && CanOptimizeWalkOnline() && nativeAccessUpdateMode!=NativeAccessDefault &&
      nativeAccessUpdateMode!=NativeAccessForceFull;
 }
 static bool ForceNativeAccessFull(Preparation p){
  return !p.Offline && nativeAccessUpdateMode==NativeAccessForceFull;
 }
 static bool DisableActiveBuildingRebuild(){
  return nativeAccessUpdateMode==NativeAccessStrategyB || nativeAccessUpdateMode==NativeAccessDiagnosticTtl;
 }
 static void RememberNativeAccessVersionChange(Preparation p){
  if(p.Offline || nativeAccessUpdateMode!=NativeAccessStrategyB || p.Epoch==Epoch() || !CanOptimizeWalkOnline())return;
  int epoch=Epoch();
  if(Object.ReferenceEquals(nativeAccessEditedWorld,p.State) && nativeAccessEditedEpoch==epoch)return;
  nativeAccessEditedWorld=p.State;nativeAccessEditedEpoch=epoch;nativeAccessEditedAt=p.State.m_simulationTime.Ticks;
  Interlocked.Increment(ref nativeAccessEditEpochs);
 }
 static void ClearNativeAccessUpdate(GameState state){
  if(!Object.ReferenceEquals(nativeAccessEditedWorld,state))return;
  nativeAccessEditedWorld=null;nativeAccessEditedEpoch=0;nativeAccessEditedAt=-1;
 }
 static bool NativeAccessValidationIsFresh(int mode,long changedAt,long validation,long now,long reviewDuration){
  if(validation<0 || now<validation)return false;
  if(mode==NativeAccessStrategyB && changedAt>=0 && validation<changedAt)return false;
  if(mode==NativeAccessDiagnosticTtl ||
     mode==NativeAccessStrategyB && changedAt>=0 && now>=changedAt && now-changedAt<reviewDuration)
   return now-validation<NativeAccessTenMinutes;
  return true;
 }

 sealed class NativeAccessVersionCache {
  const int MaxMeasuredKeys=524288;
  struct Entry {
   public long Validated;
   public uint Length;
  }
  readonly Preparation world;
  readonly Dictionary<EndpointKey,int> anchors=new Dictionary<EndpointKey,int>();
  readonly Dictionary<BuildingRoadKey,Entry> values=new Dictionary<BuildingRoadKey,Entry>();
  readonly Dictionary<BuildingRoadKey,bool> invalidDense=new Dictionary<BuildingRoadKey,bool>();
  public bool AgeRejected;
  public NativeAccessVersionCache(Preparation p){world=p;}
  long ChangedAt(){
   return Object.ReferenceEquals(nativeAccessEditedWorld,world.State) && nativeAccessEditedEpoch==world.Epoch?
       nativeAccessEditedAt:-1;
  }
  int Intern(EndpointKey endpoint){
   int id;if(anchors.TryGetValue(endpoint,out id))return id;
   id=anchors.Count;anchors.Add(endpoint,id);return id;
  }
  bool TryKey(AccessKey source,out BuildingRoadKey key){
   int from,to;key=default(BuildingRoadKey);
   if(!anchors.TryGetValue(source.From,out from) || !anchors.TryGetValue(source.To,out to))return false;
   key=new BuildingRoadKey(from,to,source.Seed);return true;
  }
  BuildingRoadKey Key(AccessKey source){return new BuildingRoadKey(Intern(source.From),Intern(source.To),source.Seed);}
  static void Decode(uint encoded,out int status,out uint length){
   status=encoded==uint.MaxValue?DisconnectedAccess:Ready;length=encoded==uint.MaxValue?0:encoded;
  }
  public bool TryRead(AccessKey source,out int status,out uint length){
   status=Pending;length=0;AgeRejected=false;
   if(!CanOptimizeWalkOnline() || InspectStatus(world,world.State)!=Ready)return false;
   long now=world.State.m_simulationTime.Ticks,changedAt=ChangedAt();
   BuildingRoadKey key;Entry entry;
   bool interned=TryKey(source,out key);
   if(interned && values.TryGetValue(key,out entry)){
    if(NativeAccessValidationIsFresh(nativeAccessUpdateMode,changedAt,entry.Validated,now,nativeAccessReviewDuration)){
     if(InspectStatus(world,world.State)!=Ready)return false;
     Interlocked.Increment(ref nativeAccessCacheHits);Decode(entry.Length,out status,out length);return true;
    }
    values.Remove(key);
    if(GetBuildingWalkPublishedTicks(world)>=0)invalidDense[key]=true;
    AgeRejected=true;Interlocked.Increment(ref nativeAccessAgeRejected);return false;
   }
   long published=GetBuildingWalkPublishedTicks(world);
   if(published>=0 && (!interned || !invalidDense.ContainsKey(key)) &&
      PeekBuildingWalk(world,source,out status,out length)){
    if(NativeAccessValidationIsFresh(nativeAccessUpdateMode,changedAt,published,now,nativeAccessReviewDuration)){
     if(InspectStatus(world,world.State)!=Ready)return false;
     Interlocked.Increment(ref nativeAccessDenseHits);return true;
    }
    invalidDense[interned?key:Key(source)]=true;
    AgeRejected=true;Interlocked.Increment(ref nativeAccessAgeRejected);
    return false;
   }
   Interlocked.Increment(ref nativeAccessCold);
   if(changedAt>=0)Interlocked.Increment(ref nativeAccessDirtyCold);
   return false;
  }
  public void Save(Measurement measurement,bool publish){
   if(!publish || !CanOptimizeWalkOnline() || measurement.Status!=Ready && measurement.Status!=DisconnectedAccess ||
      InspectStatus(world,world.State)!=Ready){
    Interlocked.Increment(ref nativeAccessUnvalidated);return;
   }
   Interlocked.Increment(ref nativeAccessValidated);
   if(measurement.Status==DisconnectedAccess)Interlocked.Increment(ref nativeAccessNoRoad);
   BuildingRoadKey key;
   if(values.Count>=MaxMeasuredKeys && (!TryKey(measurement.Key,out key) || !values.ContainsKey(key)))return;
   key=Key(measurement.Key);
   values[key]=new Entry{Length=measurement.Status==DisconnectedAccess?uint.MaxValue:measurement.Length,
       Validated=world.State.m_simulationTime.Ticks};
  }
 }

 public static long[] GetBuildingAccessUpdateDiagnostics(){
  return new long[]{nativeAccessUpdateMode,nativeAccessReviewDuration,Interlocked.Read(ref nativeAccessEditEpochs),
   Interlocked.Read(ref nativeAccessLookups),Interlocked.Read(ref nativeAccessCold),Interlocked.Read(ref nativeAccessDirtyCold),
   Interlocked.Read(ref nativeAccessAgeRejected),Interlocked.Read(ref nativeAccessCacheHits),Interlocked.Read(ref nativeAccessDenseHits),
   Interlocked.Read(ref nativeAccessFirstNative),Interlocked.Read(ref nativeAccessJoined),Interlocked.Read(ref nativeAccessValidated),
   Interlocked.Read(ref nativeAccessNoRoad),Interlocked.Read(ref nativeAccessUnvalidated),Interlocked.Read(ref nativeAccessForceQueries)};
 }
}
