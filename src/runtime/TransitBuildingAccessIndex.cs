using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

public static partial class CIM2WalkTiming {
 static readonly string buildingAccessOption=Environment.GetEnvironmentVariable("CIM2_WALK_ACCESS_UPDATE");
 static readonly bool buildingAccessARequested=String.IsNullOrEmpty(buildingAccessOption) || buildingAccessOption=="A";
 static bool BuildingAccessAEnabled(){return buildingAccessARequested && LoadingRoadContract.Available && CanOptimizeWalkOnline();}

 // These containers exist only in mode A. B neither allocates them nor
 // inherits retained entries from an earlier building table.
 static BuildingAccessAIndex publishedBuildingAccessA;
 static BuildingAccessABuild pendingBuildingAccessA;
 static long buildingAccessAReused,buildingAccessAIndexLimit,buildingAccessARejected;
 sealed class BuildingAccessAIndex {
  public struct Key:IEquatable<Key> {
   public int From,To;
   public ulong Seed;
   public bool Equals(Key other){return From==other.From && To==other.To && Seed==other.Seed;}
   public override bool Equals(object value){return value is Key && Equals((Key)value);}
   public override int GetHashCode(){unchecked{return (From*397^To)*397^Seed.GetHashCode();}}
  }
  public struct Entry {
   public int Footprint;
   public long VerifiedAt;
   public uint Length;
   public bool Unreachable;
  }
  public sealed class SharedFootprint {
   public readonly WalkRoadFootprint Dependency;
   public int Users;
   public SharedFootprint(WalkRoadFootprint dependency){Dependency=dependency;}
  }
  public struct DirtyUser {
   public uint Building,Station;
   public int X,Y,Z,From,To;
   public ulong Seed;
   public bool Leaving;
   // 0 proved, 1 valid anchors without proof, 2 missing door, 3 missing station.
   public byte Kind;
  }
  public sealed class NumericUserIndex {
   struct Od {
    public int From,To,Footprint,First,Next,ResultFrom,ResultTo;
    public BuildingRoadKey WalkKey;
    public ulong Seed;
   }
   struct Use {
    public DirtyUser User;
    public int Od,Next;
   }
   readonly List<Od> ods=new List<Od>();
   readonly List<Use> users=new List<Use>();
   readonly Dictionary<uint,List<int>> byBuilding=new Dictionary<uint,List<int>>();
   readonly Dictionary<int,int> footprintHeads=new Dictionary<int,int>();
   readonly Dictionary<int,byte> unproved=new Dictionary<int,byte>();
   readonly List<int> noAnchor=new List<int>();
   readonly long limit=(IntPtr.Size==4?24L:96L)*1024*1024;
   public int Count{get{return users.Count;}}
   public long Bytes{get;private set;}
   public bool Incomplete{get;private set;}
   public void MarkIncomplete(){Incomplete=true;}
   public bool Reserve(long bytes){
    if(Incomplete || bytes>limit-Bytes){Incomplete=true;return false;}
    Bytes+=bytes;return true;
   }
   public int AddOd(int from,int to,ulong seed,BuildingRoadKey walkKey){
    int id=ods.Count;
    ods.Add(new Od{From=from,To=to,Seed=seed,Footprint=-1,First=-1,Next=-1,WalkKey=walkKey});
    unproved.Add(id,0);return id;
   }
   public void AddUser(int id,DirtyUser user,bool unique=false){
    List<int> list;
    bool known=byBuilding.TryGetValue(user.Building,out list);
    if(known && !unique)foreach(int item in list){
     var existing=users[item];
     if(existing.Od==id && existing.User.Station==user.Station && existing.User.Leaving==user.Leaving &&
        existing.User.X==user.X && existing.User.Y==user.Y && existing.User.Z==user.Z &&
        (id>=0 || existing.User.Seed==user.Seed))return;
    }
    if(!Reserve(112+(known?0:112)))return;
    if(!known){list=new List<int>();byBuilding.Add(user.Building,list);}
    list.Add(users.Count);
    if(id<0){noAnchor.Add(users.Count);users.Add(new Use{User=user,Od=-1,Next=-1});return;}
    var od=ods[id];
    users.Add(new Use{User=user,Od=id,Next=od.First});
    od.First=users.Count-1;ods[id]=od;
   }
   public void Prove(int id,int footprint,int resultFrom,int resultTo){
    var od=ods[id];
    if(od.Footprint>=0 || !Reserve(52))return;
    int first;
    od.Next=footprintHeads.TryGetValue(footprint,out first)?first:-1;
    od.Footprint=footprint;od.ResultFrom=resultFrom;od.ResultTo=resultTo;ods[id]=od;footprintHeads[footprint]=id;unproved.Remove(id);
   }
   DirtyUser Read(int index){
    var entry=users[index];var user=entry.User;
    if(entry.Od<0)return user;
    var od=ods[entry.Od];
    user.From=od.From;user.To=od.To;user.Seed=od.Seed;user.Kind=od.Footprint<0?(byte)1:(byte)0;
    return user;
   }
   void CopyOd(int id,List<DirtyUser> target){
    for(int user=ods[id].First;user>=0;user=users[user].Next)target.Add(Read(user));
   }
   public bool AddStationBuildings(Dictionary<uint,byte> stations,Dictionary<uint,byte> buildings,WalkAnchorCopyActive active){
    if(Incomplete)return false;
    if(stations.Count==0)return true;
    foreach(var entry in users){
     if(!active())return false;
     if(stations.ContainsKey(entry.User.Station))buildings[entry.User.Building]=0;
    }
    return true;
   }
   public bool CopyRetained(BuildingAccessAIndex destination,Dictionary<Key,Entry> results,WalkRoadFootprint[] rebased,
      Dictionary<BuildingRoadKey,uint> previousDistances,Dictionary<uint,byte> dirty,Dictionary<BuildingRoadKey,uint> distances,RetainedNumericIds ids,long[] totals,WalkAnchorCopyActive active){
    if(Incomplete)return false;
    var mapped=new int[ods.Count]; // Stored destination IDs are one-based.
    foreach(var entry in users){
     if(!active())return false;
     var user=entry.User;
     if(dirty.ContainsKey(user.Building))continue;
     totals[user.Leaving?1:0]++;
     int oldId=entry.Od;
     if(oldId<0){
      totals[user.Kind==MissingDoorAnchor?2:3]++;
      destination.users.AddUser(-1,user,true);
      continue;
     }
     var od=ods[oldId];
     int id=mapped[oldId]-1;
     if(id<0){
      if(od.Footprint<0 || rebased[od.Footprint]==null)return false;
      var oldProofKey=new Key{From=od.ResultFrom,To=od.ResultTo,Seed=od.Seed};
      Entry value;
      if(!results.TryGetValue(oldProofKey,out value) || value.Footprint!=od.Footprint)return false;
      int proofCount=ids.Proof.Count,userCount=ids.User.Count;
      var proofKey=new Key{From=ids.Proof.Include(od.ResultFrom),To=ids.Proof.Include(od.ResultTo),Seed=od.Seed};
      var userKey=new Key{From=ids.User.Include(od.From),To=ids.User.Include(od.To),Seed=od.Seed};
      long proofBytes=104L*(ids.Proof.Count-proofCount);
      if(!destination.users.Reserve(100+112L*(ids.User.Count-userCount)) ||
         !destination.AddNumeric(proofKey,rebased[od.Footprint],value.Length,value.Unreachable,
          value.VerifiedAt,proofBytes))return false;
      destination.IndexBytes+=proofBytes;
      var walkKey=new BuildingRoadKey(ids.Walk.Include(od.WalkKey.From),ids.Walk.Include(od.WalkKey.To),od.WalkKey.Seed);
      id=destination.users.AddOd(userKey.From,userKey.To,userKey.Seed,walkKey);
      destination.userKeys.Add(userKey,id);
      mapped[oldId]=id+1;
      uint doubled=value.Unreachable?uint.MaxValue:checked(value.Length*2);
      uint previousValue;
      if(!previousDistances.TryGetValue(od.WalkKey,out previousValue) || previousValue!=doubled ||
         distances.ContainsKey(walkKey))return false;
      distances.Add(walkKey,doubled);
      totals[value.Unreachable?4:5]++;
      destination.users.Prove(id,destination.results[proofKey].Footprint,proofKey.From,proofKey.To);
     }
     destination.users.AddUser(id,user,true);
     if(destination.users.Incomplete)return false;
    }
    return !destination.users.Incomplete;
   }
   public bool CopyBuilding(uint building,List<DirtyUser> target){
    if(Incomplete)return false;
    List<int> list;
    if(byBuilding.TryGetValue(building,out list))foreach(int user in list)target.Add(Read(user));
    return true;
   }
   public bool CopyDirty(List<int> footprints,bool includeUnproved,bool includeMissingAnchor,List<DirtyUser> target){
    if(Incomplete)return false;
    if(includeMissingAnchor)foreach(int user in noAnchor)target.Add(Read(user));
    if(includeUnproved)foreach(int id in unproved.Keys)CopyOd(id,target);
    foreach(int footprint in footprints){
     int id;
     if(!footprintHeads.TryGetValue(footprint,out id))continue;
     while(id>=0){CopyOd(id,target);id=ods[id].Next;}
    }
    return true;
   }
  }
  readonly NumericUserIndex users=new NumericUserIndex();
  readonly Dictionary<EndpointKey,int> userEndpoints=new Dictionary<EndpointKey,int>();
  readonly Dictionary<Key,int> userKeys=new Dictionary<Key,int>();
  readonly Dictionary<EndpointKey,int> endpoints=new Dictionary<EndpointKey,int>();
  readonly Dictionary<Key,Entry> results=new Dictionary<Key,Entry>();
  readonly List<int>[] bySearch,byGeometry;
  readonly int[] plannedSearch,plannedGeometry;
  readonly List<SharedFootprint> footprints=new List<SharedFootprint>();
  readonly Dictionary<int,List<int>> byFootprintHash=new Dictionary<int,List<int>>();
  readonly long limit=(IntPtr.Size==4?32L:320L)*1024*1024;
  public readonly GameState World;
  public readonly int Subjects;
  public readonly WalkProofGraph Graph;
  public long FootprintBytes,IndexBytes,InverseLinks;
  public long UserIndexBytes{get{return users.Bytes;}}
  public int UserCount{get{return users.Count;}}
  public bool UserIndexComplete{get{return !users.Incomplete;}}
  public int Count{get{return results.Count;}}
  int UserEndpoint(EndpointKey endpoint){
   int id;
   if(!userEndpoints.TryGetValue(endpoint,out id)){id=userEndpoints.Count;userEndpoints.Add(endpoint,id);}
   return id;
  }
  void MarkUserProof(AccessKey exact,int footprint){
   int a,b,id;
   if(userEndpoints.TryGetValue(exact.From,out a) && userEndpoints.TryGetValue(exact.To,out b) &&
      userKeys.TryGetValue(new Key{From=a,To=b,Seed=exact.Seed},out id))
    users.Prove(id,footprint,endpoints[exact.From],endpoints[exact.To]);
  }
  public void RememberUser(AccessKey value,DirtyUser user,BuildingRoadKey walkKey){
   if(users.Incomplete)return;
   if(user.Building==0 || user.Station==0){users.MarkIncomplete();return;}
   if(user.Kind!=0){users.AddUser(-1,user);return;}
   long endpointBytes=0;
   if(!userEndpoints.ContainsKey(value.From))endpointBytes+=112;
   if(!value.From.Equals(value.To) && !userEndpoints.ContainsKey(value.To))endpointBytes+=112;
   if(endpointBytes!=0 && !users.Reserve(endpointBytes))return;
   var key=new Key{From=UserEndpoint(value.From),To=UserEndpoint(value.To),Seed=value.Seed};
   int id;
   if(!userKeys.TryGetValue(key,out id)){
    if(!users.Reserve(100))return;
    id=users.AddOd(key.From,key.To,key.Seed,walkKey);userKeys.Add(key,id);
   }
   users.AddUser(id,user);
   Entry existing;
   if(Find(value,out existing))users.Prove(id,existing.Footprint,endpoints[value.From],endpoints[value.To]);
  }
  public int EndpointCount{get{return endpoints.Count;}}
  public int UniqueFootprints{get{return footprints.Count;}}
  public BuildingAccessAIndex(Preparation p,WalkProofGraph graph){
   Subjects=p.TopologyRevision;World=p.State;Graph=graph;bySearch=new List<int>[graph.NodeCount];byGeometry=new List<int>[graph.RoadCount];
   IndexBytes=(long)(bySearch.Length+byGeometry.Length)*IntPtr.Size;
   if(p.RuntimeRoadFencePassed){
    plannedSearch=new int[bySearch.Length];plannedGeometry=new int[byGeometry.Length];
    IndexBytes+=4L*(plannedSearch.Length+plannedGeometry.Length);
   }
  }
  // Each table keeps its own ID space. Only retained numeric IDs receive a
  // destination slot, so deleted native references never move forward.
  public sealed class RetainedIdMap {
   readonly Dictionary<int,int> remap=new Dictionary<int,int>();
   public int Count{get{return remap.Count;}}
   public int Include(int previousId){
    if(previousId<0)throw new ArgumentOutOfRangeException("previousId");
    int id;
    if(!remap.TryGetValue(previousId,out id)){
     id=remap.Count;
     remap.Add(previousId,id);
    }
    return id;
   }
   public bool Find(int previousId,out int id){return remap.TryGetValue(previousId,out id);}
  }
  public sealed class RetainedNumericIds {
   public readonly RetainedIdMap Walk=new RetainedIdMap(),User=new RetainedIdMap(),Proof=new RetainedIdMap();
  }
  public sealed class RetainedEndpointBinding {
   readonly BuildingAccessAIndex destination;
   readonly RetainedNumericIds ids;
   readonly IEnumerator<KeyValuePair<EndpointKey,int>> userKeys,resultKeys;
   bool userDone;
   public RetainedEndpointBinding(BuildingAccessAIndex destination,BuildingAccessAIndex previous,RetainedNumericIds ids){
    this.destination=destination;this.ids=ids;
    userKeys=((IEnumerable<KeyValuePair<EndpointKey,int>>)previous.userEndpoints).GetEnumerator();
    resultKeys=((IEnumerable<KeyValuePair<EndpointKey,int>>)previous.endpoints).GetEnumerator();
   }
   public bool Complete{get{return destination.userEndpoints.Count==ids.User.Count && destination.endpoints.Count==ids.Proof.Count;}}
   public bool Advance(long deadline){
    while(Stopwatch.GetTimestamp()<deadline){
     int id;
     if(!userDone){
      if(!userKeys.MoveNext()){userDone=true;continue;}
      var item=userKeys.Current;
      if(ids.User.Find(item.Value,out id))destination.userEndpoints.Add(item.Key,id);
     }else{
      if(!resultKeys.MoveNext())return true;
      var item=resultKeys.Current;
      if(ids.Proof.Find(item.Value,out id))destination.endpoints.Add(item.Key,id);
     }
    }
    return false;
   }
  }
  bool Find(AccessKey original,out Entry value){
   int from,to;
   value=new Entry();
   return endpoints.TryGetValue(original.From,out from) && endpoints.TryGetValue(original.To,out to) &&
    results.TryGetValue(new Key{From=from,To=to,Seed=original.Seed},out value);
  }
  int AddEndpoint(EndpointKey endpoint){
   int id;
   if(endpoints.TryGetValue(endpoint,out id))return id;
   id=endpoints.Count;endpoints.Add(endpoint,id);IndexBytes+=104;
   return id;
  }
  public bool Add(AccessKey key,WalkRoadProof proof,long verifiedAt){
   if(proof==null || !Object.ReferenceEquals(proof.Graph,Graph))return false;
   Entry existing;
   if(Find(key,out existing))return true;
   long endpointsCost=0;
   if(!endpoints.ContainsKey(key.From))endpointsCost+=104;
   if(!key.From.Equals(key.To) && !endpoints.ContainsKey(key.To))endpointsCost+=104;
   return AddNumeric(default(Key),proof.Footprint,proof.FixedLength,proof.Unreachable,verifiedAt,endpointsCost,key);
  }
  bool AddNumeric(Key key,WalkRoadFootprint footprint,uint length,bool unreachable,long verifiedAt,
      long endpointsCost=0,AccessKey? exact=null){
   if(!exact.HasValue && results.ContainsKey(key))return true;
   List<int> same;
   bool bucketExists=byFootprintHash.TryGetValue(footprint.Hash,out same);int id=-1;
   if(bucketExists)foreach(int item in same)if(footprints[item].Dependency.Matches(footprint)){
    id=item;break;
   }
   long extra=80L+endpointsCost;
   if(id<0)extra+=72+footprint.EstimatedBytes+PostingBytes(footprint);
   if(IndexBytes+FootprintBytes+extra>limit){Interlocked.Increment(ref buildingAccessAIndexLimit);return false;}
   if(id<0){
    id=footprints.Count;footprints.Add(new SharedFootprint(footprint));
    if(!bucketExists){same=new List<int>();byFootprintHash.Add(footprint.Hash,same);}
    same.Add(id);FootprintBytes+=footprint.EstimatedBytes;IndexBytes+=72;
    if(plannedSearch==null){AddOwners(bySearch,footprint.Search,id);AddOwners(byGeometry,footprint.Geometry,id);}
    else{PlanOwners(plannedSearch,footprint.Search);PlanOwners(plannedGeometry,footprint.Geometry);}
   }
   footprints[id].Users++;
   if(exact.HasValue){
    var value=exact.Value;
    key=new Key{From=AddEndpoint(value.From),To=AddEndpoint(value.To),Seed=value.Seed};
   }
   results.Add(key,new Entry{Footprint=id,Length=length,Unreachable=unreachable,VerifiedAt=verifiedAt});
   IndexBytes+=80;
   if(exact.HasValue)MarkUserProof(exact.Value,id);
   return true;
  }
  static long Extra(List<int>[] dimension,int[] reads){
   long bytes=0;
   foreach(int id in reads){
    var list=dimension[id];
    if(list==null)bytes+=56;
    else if(list.Capacity==list.Count)bytes+=4L*Math.Max(4,list.Count);
   }
   return bytes;
  }
  long PostingBytes(WalkRoadFootprint footprint){
   if(plannedSearch==null)return Extra(bySearch,footprint.Search)+Extra(byGeometry,footprint.Geometry);
   long bytes=0;
   foreach(int id in footprint.Search)bytes+=plannedSearch[id]==0?44:4;
   foreach(int id in footprint.Geometry)bytes+=plannedGeometry[id]==0?44:4;
   return bytes;
  }
  void PlanOwners(int[] dimension,int[] reads){
   foreach(int id in reads){IndexBytes+=dimension[id]++==0?44:4;InverseLinks++;}
  }
  void AddOwners(List<int>[] dimension,int[] reads,int entry){
   foreach(int id in reads){
    var list=dimension[id];
    if(list==null){list=dimension[id]=new List<int>();IndexBytes+=40;}
    int capacity=list.Capacity;list.Add(entry);IndexBytes+=4L*(list.Capacity-capacity);
    InverseLinks++;
   }
  }
  public BuildingAPatch Compare(WalkProofGraph.Delta delta){return new BuildingAPatch(this,delta);}
  public sealed class NumericDependencies {
   public readonly List<int>[] Search,Geometry;
   public readonly List<SharedFootprint> Footprints;
   public readonly NumericUserIndex Users;
   public NumericDependencies(List<int>[] search,List<int>[] geometry,List<SharedFootprint> footprints,NumericUserIndex users){
    Search=search;Geometry=geometry;Footprints=footprints;Users=users;
   }
  }
  public NumericDependencies FreezeNumericDependencies(){return new NumericDependencies(bySearch,byGeometry,footprints,users);}
  public PostingAssembly BeginPostings(int epoch){
   return plannedSearch==null?null:new PostingAssembly(epoch,FreezeNumericDependencies(),plannedSearch,plannedGeometry);
  }
  public sealed class PostingAssembly {
   readonly int epoch;
   readonly NumericDependencies source;
   readonly int[] searchSizes,geometrySizes;
   public volatile bool Started;
   public volatile int Result;
   public PostingAssembly(int epoch,NumericDependencies source,int[] searchSizes,int[] geometrySizes){
    this.epoch=epoch;this.source=source;this.searchSizes=searchSizes;this.geometrySizes=geometrySizes;
   }
   public void Cancel(){Result=2;}
   static void Add(List<int>[] destination,int[] sizes,int[] reads,int footprint){
    foreach(int id in reads){
     var list=destination[id];if(list==null)list=destination[id]=new List<int>(sizes[id]);
     list.Add(footprint);
    }
   }
   public void Run(){
    try{
     Started=true;
     for(int i=0;i<source.Footprints.Count && Epoch()==epoch && Result==0;i++){
      var footprint=source.Footprints[i].Dependency;
      Add(source.Search,searchSizes,footprint.Search,i);Add(source.Geometry,geometrySizes,footprint.Geometry,i);
     }
     if(Result==0 && Epoch()==epoch)Result=1;
    }catch(Exception){Cancel();}
    finally{if(Result==0)Result=2;}
   }
  }
  public sealed class BuildingAPatch {
   BuildingAccessAIndex old;
   readonly NumericDependencies dependencies;
   readonly WalkProofGraph.Delta delta;
   readonly byte[] dirty;
   readonly List<int> dirtyUserFootprints=new List<int>();
   int dimension,node,cursor,rebase;
   WalkRoadFootprint[] rebased;
   public long Progress{get;private set;}
   public int Dirty{get;private set;}
   public BuildingAPatch(BuildingAccessAIndex old,WalkProofGraph.Delta delta):this(old.FreezeNumericDependencies(),delta){this.old=old;}
   public BuildingAPatch(NumericDependencies dependencies,WalkProofGraph.Delta delta){
    this.dependencies=dependencies;this.delta=delta;dirty=new byte[dependencies.Footprints.Count];
   }
   public void AttachOwnerIndex(BuildingAccessAIndex old){this.old=old;}
   public bool Advance(int units,long deadline){
    while(units--!=0 && dimension<2 && Stopwatch.GetTimestamp()<deadline){
     Progress++;
     var index=dimension==0?dependencies.Search:dependencies.Geometry;
     if(node==index.Length){node=cursor=0;dimension++;continue;}
     var links=index[node];
     if(links==null || cursor==0 && !(dimension==0?delta.NodeChanged(node):delta.RoadChanged(node))){
      node++;cursor=0;continue;
     }
     int slot=links[cursor++];
     if(dirty[slot]==0){dirty[slot]=1;dirtyUserFootprints.Add(slot);Dirty+=dependencies.Footprints[slot].Users;}
     if(cursor==links.Count){node++;cursor=0;}
    }
    return dimension==2;
   }
   public bool PrepareRebased(int budget){
    if(rebased==null)rebased=new WalkRoadFootprint[dependencies.Footprints.Count];
    while(rebase<rebased.Length && budget-->0){
     if(dirty[rebase]==0){
      rebased[rebase]=delta.RebaseFootprint(dependencies.Footprints[rebase].Dependency);
      if(rebased[rebase]==null)dirtyUserFootprints.Add(rebase);
     }
     rebase++;
    }
    return rebase==rebased.Length;
   }
   public long DirtyUserPostingBytes{get{return 4L*dirtyUserFootprints.Capacity;}}
   public bool CopyDirtyUsers(bool includeUnproved,bool includeMissingAnchor,List<DirtyUser> target){
    return dimension==2 && rebased!=null && rebase==rebased.Length &&
     dependencies.Users.CopyDirty(dirtyUserFootprints,includeUnproved,includeMissingAnchor,target);
   }
   public bool AddStationBuildings(Dictionary<uint,byte> stations,Dictionary<uint,byte> buildings,WalkAnchorCopyActive active){
    return dependencies.Users.AddStationBuildings(stations,buildings,active);
   }
   public bool CopyRetained(BuildingAccessAIndex source,BuildingAccessAIndex destination,Dictionary<BuildingRoadKey,uint> previousDistances,Dictionary<uint,byte> dirty,
      Dictionary<BuildingRoadKey,uint> distances,RetainedNumericIds ids,long[] totals,WalkAnchorCopyActive active){
    return dimension==2 && rebased!=null && rebase==rebased.Length &&
     dependencies.Users.CopyRetained(destination,source.results,rebased,previousDistances,dirty,distances,ids,totals,active);
   }
   public bool CopyBuildingUsers(uint building,List<DirtyUser> target){
    return dependencies.Users.CopyBuilding(building,target);
   }
   public long LastProof(AccessKey key){
    Entry e;
    return old.Find(key,out e) && dirty[e.Footprint]==0?e.VerifiedAt:-1;
   }
   // A changed search frontier can improve an OD (including an old no-path).
   // Expose a temporary answer only to this reader, never to the new exact index.
   public bool ReadGrace(AccessKey key,int subjects,long now,out int status,out uint length){
    status=Pending;length=0;Entry e;
    if(dimension!=2 || old.Subjects!=subjects || !delta.PureAddition ||
       !old.Find(key,out e) || dirty[e.Footprint]==0 || !BuildingGraceOpen(e.VerifiedAt,now))return false;
    status=e.Unreachable?DisconnectedAccess:Ready;length=e.Unreachable?0:e.Length;
    return true;
   }
   public WalkRoadProof Reuse(AccessKey key,NativeLayerWalkDriver.End a,NativeLayerWalkDriver.End b){
    if(dimension!=2)return null;
    Entry value;
    if(!old.Find(key,out value) || dirty[value.Footprint]!=0)return null;
    if(rebased!=null){
     var proof=rebased[value.Footprint];
     return proof==null?null:delta.ApplyRebased(proof,a,b,key.Seed,value.Length,value.Unreachable);
    }
    int reason;return delta.ReuseFootprint(old.footprints[value.Footprint].Dependency,a,b,
     key.Seed,value.Length,value.Unreachable,out reason);
   }
  }
 }
 sealed class BuildingAccessABuild {
  public Preparation Owner;
  public BuildingAccessAIndex Index,Previous;
  public WalkProofGraph.Delta Delta;
  public WalkProofGraph.OwnerDeltaCapture Capture;
  public BuildingAccessAIndex.BuildingAPatch Patch;
  public BuildingAccessProofWork Work;
  public BuildingAccessAIndex.PostingAssembly Postings;
  public bool Sealing,PostingsQueued,PostingsFinished;
  public long PostingsQueueSince;
  public bool Queued;
  public long QueueSince;
  public bool Disabled,Prepared,ProofProcessed;
 }
 sealed class BuildingAccessProofWork {
  readonly int epoch;
  readonly WalkProofGraph.NumericDeltaInput deltaInput;
  readonly BuildingAccessAIndex.NumericDependencies dependencies;
  public WalkProofGraph.Delta Delta;
  public BuildingAccessAIndex.BuildingAPatch Patch;
  public volatile int Result;
  public volatile bool Started;
  public BuildingAccessProofWork(int epoch,WalkProofGraph.Delta shared,WalkProofGraph.NumericDeltaInput deltaInput,
    BuildingAccessAIndex.NumericDependencies dependencies){
   this.epoch=epoch;Delta=shared;this.deltaInput=deltaInput;this.dependencies=dependencies;
  }
  public void Cancel(){Result=2;}
  bool Active(){return Result==0 && Epoch()==epoch;}
  public void Run(){
   try{
    if(!Active())return;
    Started=true;
    if(Delta==null)Delta=new WalkProofGraph.Delta(deltaInput);
    while(Active() && !Delta.Advance(1024,long.MaxValue)){}
    if(!Active())return;
    Patch=new BuildingAccessAIndex.BuildingAPatch(dependencies,Delta);
    while(Active() && !Patch.Advance(1024,long.MaxValue)){}
    while(Active() && !Patch.PrepareRebased(32)){}
    if(Active())Result=1;
   }catch(Exception){Cancel();}
   finally{if(Result==0)Result=2;}
  }
 }
 static bool PrepareBuildingAccessProof(Preparation p,BuildingAccessABuild pending,int units,long deadline){
  if(pending.Work==null){
   var previous=pending.Previous.Graph;
   var shared=p.ProofDelta==null?null:p.ProofDelta.FreezeNumericMap(previous,p.ProofGraph);
   WalkProofGraph.NumericDeltaInput input=null;
   if(shared==null){
    if(pending.Capture==null)pending.Capture=p.ProofGraph.CaptureOwnerDelta(previous);
    if(pending.Capture==null)return true;
    if(!pending.Capture.Advance(units,deadline))return false;
    input=pending.Capture.Input;
   }
   pending.Work=new BuildingAccessProofWork(p.Epoch,shared,input,pending.Previous.FreezeNumericDependencies());
   pending.Capture=null;pending.QueueSince=Stopwatch.GetTimestamp();
  }
  var work=pending.Work;
  long waited=Stopwatch.GetTimestamp()-pending.QueueSince;
  if(!pending.Queued && work.Result==0){
   pending.Queued=TrySubmitRuntimeWork(p.Epoch,2,work.Run,work.Cancel);
   if(!pending.Queued && waited>=Stopwatch.Frequency/2)work.Cancel();
  }
  if(pending.Queued && !work.Started && waited>=2*Stopwatch.Frequency)work.Cancel();
  if(work.Result==0)return false;
  if(work.Result==1){
   work.Delta.AttachOwnerGraphs(pending.Previous.Graph,p.ProofGraph);work.Patch.AttachOwnerIndex(pending.Previous);
   pending.Delta=work.Delta;pending.Patch=work.Patch;
  }
  pending.Work=null;return true;
 }
 static bool PrepareBuildingAccessA(Preparation p,int units,long deadline){
  if(!BuildingAccessAEnabled() || p.Offline)return true;
  var pending=pendingBuildingAccessA;
  if(pending==null || !Object.ReferenceEquals(pending.Owner,p)){
   var previous=publishedBuildingAccessA;
   pending=pendingBuildingAccessA=new BuildingAccessABuild{Owner=p,
    Previous=previous!=null && Object.ReferenceEquals(previous.World,p.State)?previous:null};
  }
  if(pending.Disabled || pending.Prepared)return true;
  try{
   if(p.ProofGraph==null)p.ProofGraph=new WalkProofGraph(p.State,p.Epoch);
   if(!p.ProofGraph.Advance(units,deadline))return false;
   if(!p.ProofGraph.Ready){pending.Disabled=true;return true;}
   if(!forceFullWalk && pending.Previous!=null && !pending.ProofProcessed){
    if(p.RuntimeRoadFencePassed){if(!PrepareBuildingAccessProof(p,pending,units,deadline))return false;}
    else{
     if(pending.Delta==null)pending.Delta=p.ProofGraph.Compare(pending.Previous.Graph);
     if(pending.Delta!=null){
      if(pending.Patch==null){
       if(!pending.Delta.Advance(units,deadline))return false;
       pending.Patch=pending.Previous.Compare(pending.Delta);
      }
      if(!pending.Patch.Advance(units,deadline))return false;
     }
    }
    pending.ProofProcessed=true;
   }
   lock(gate){
    if(!CanCommitBuildingProof(p)){Interlocked.Increment(ref buildingAccessARejected);return false;}
    p.Queue.ProofGraph=p.ProofGraph;
    pending.Index=new BuildingAccessAIndex(p,p.ProofGraph);pending.Prepared=true;
   }
   return true;
  }catch(Exception){pending.Disabled=true;pending.Index=null;return true;}
 }
 static bool IsBuildingAccessAProofPending(Preparation p){
  if(p==null || !p.RuntimeRoadFencePassed || !BuildingAccessAEnabled())return false;
  var previous=publishedBuildingAccessA;
  if(previous==null || !Object.ReferenceEquals(previous.World,p.State) || previous.Graph.EpochAtCapture==p.Epoch)return false;
  var pending=pendingBuildingAccessA;
  return pending==null || !Object.ReferenceEquals(pending.Owner,p) || !pending.Disabled && !pending.Prepared;
 }
 static long GetBuildingAccessAPrepareProgress(Preparation p){
  var pending=pendingBuildingAccessA;
  if(pending==null || !Object.ReferenceEquals(pending.Owner,p))return 0;
  return (p.ProofGraph==null?0:p.ProofGraph.Progress)+(pending.Delta==null?0:pending.Delta.Progress)+
   (pending.Patch==null?0:pending.Patch.Progress);
 }
 static bool TryReuseBuildingAccessA(Preparation p,AccessKey key,NativeLayerWalkDriver.End from,
     NativeLayerWalkDriver.End to,out WalkRoadProof proof){
  proof=null;if(forceFullWalk)return false;
  var pending=pendingBuildingAccessA;
  if(pending==null || !Object.ReferenceEquals(pending.Owner,p) || pending.Patch==null || !pending.Prepared)return false;
  lock(gate){
   if(!CanCommitBuildingProof(p)){Interlocked.Increment(ref buildingAccessARejected);return false;}
   proof=pending.Patch.Reuse(key,from,to);
  }
  if(proof==null)return false;
  Interlocked.Increment(ref buildingAccessAReused);return true;
 }
 static bool BuildingGraceOpen(long verifiedAt,long now){
  return verifiedAt>=0 && now>=verifiedAt && now-verifiedAt<NativeAccessTenMinutes;
 }
 static bool ReadRecentBuildingAccess(Preparation p,BuildingData building,AccessKey key,out int status,out uint length){
  status=Pending;length=0;
  if(!p.RuntimeRoadDemandOnly || p.RuntimeSubjectEdited!=0 || p.InheritedActiveRoadEdit ||
     !p.RuntimeRoadFencePassed || building==null || building.m_objectID==0 || forceFullWalk)return false;
  lock(gate){
   var pending=pendingBuildingAccessA;
   if(!CanCommitBuildingProof(p) || pending==null || !Object.ReferenceEquals(pending.Owner,p) ||
      !pending.Prepared || pending.Disabled || pending.Patch==null || pending.Index==null ||
      !Object.ReferenceEquals(p.State,building.m_gameState))return false;
   if(Object.ReferenceEquals(localBuildingOwner,p) && (localBuildingPending.ContainsKey(building) ||
      localBuildings.ContainsKey(building) || localBuildingActive!=null &&
      Object.ReferenceEquals(localBuildingActive.Building,building)))return false;
   return pending.Patch.ReadGrace(key,p.TopologyRevision,p.State.m_simulationTime.Ticks,out status,out length);
  }
 }
 static void RememberBuildingAccessUser(Preparation p,AccessKey key,int missing,BuildingData building,
    ObjectData station,FixedVector3D door,bool leaving,ulong seed,BuildingRoadKey walkKey=default(BuildingRoadKey)){
  var pending=pendingBuildingAccessA;
  if(pending==null || !Object.ReferenceEquals(pending.Owner,p) || pending.Index==null || pending.Sealing)return;
  lock(gate){
   if(!CanCommitBuildingProof(p))return;
   pending.Index.RememberUser(key,new BuildingAccessAIndex.DirtyUser{Building=building.m_objectID,
    Station=station==null?0U:station.m_objectID,X=door.x,Y=door.y,Z=door.z,
    From=-1,To=-1,Leaving=leaving,Seed=seed,Kind=(byte)missing},walkKey);
  }
 }
 static void RememberBuildingAccessA(Preparation p,AccessKey key,WalkRoadProof proof,bool reused=false){
  var pending=pendingBuildingAccessA;
  if(pending==null || !Object.ReferenceEquals(pending.Owner,p) || pending.Index==null || pending.Sealing)return;
  lock(gate){
   if(!CanCommitBuildingProof(p) || proof==null)return;
   long verified=reused?(pending.Patch==null?-1:pending.Patch.LastProof(key)):p.State.m_simulationTime.Ticks;
   pending.Index.Add(key,proof,verified);
  }
 }
 static void CompleteBuildingAccessA(Preparation p){
  var pending=pendingBuildingAccessA;
  if(pending==null || !Object.ReferenceEquals(pending.Owner,p))return;
  if(CanCommitBuildingProof(p)){publishedBuildingAccessA=pending.Index;pendingBuildingAccessA=null;}
 }
 static bool FinishBuildingAccessADependencies(Preparation p){
  var pending=pendingBuildingAccessA;
  if(pending==null || !Object.ReferenceEquals(pending.Owner,p) || pending.Index==null || pending.PostingsFinished)return true;
  pending.Sealing=true;
  if(pending.Postings==null){
   pending.Postings=pending.Index.BeginPostings(p.Epoch);pending.PostingsQueueSince=Stopwatch.GetTimestamp();
   if(pending.Postings==null){pending.PostingsFinished=true;return true;}
  }
  var work=pending.Postings;
  long waited=Stopwatch.GetTimestamp()-pending.PostingsQueueSince;
  if(!pending.PostingsQueued && work.Result==0){
   pending.PostingsQueued=TrySubmitRuntimeWork(p.Epoch,2,work.Run,work.Cancel);
   if(!pending.PostingsQueued && waited>=Stopwatch.Frequency/2)work.Cancel();
  }
  if(pending.PostingsQueued && !work.Started && waited>=2*Stopwatch.Frequency)work.Cancel();
  if(work.Result==0)return false;
  if(work.Result!=1){pending.Index=null;Interlocked.Increment(ref buildingAccessARejected);}
  pending.Postings=null;pending.PostingsFinished=true;
  return true;
 }
 static void RetireBuildingAccessA(Preparation p){
  var pending=pendingBuildingAccessA;
  if(pending!=null && Object.ReferenceEquals(pending.Owner,p)){
   if(pending.Work!=null)pending.Work.Cancel();
   if(pending.Postings!=null)pending.Postings.Cancel();
   pendingBuildingAccessA=null;
  }
 }
 static void ClearBuildingAccessA(GameState state){
  var published=publishedBuildingAccessA;
  if(published!=null && Object.ReferenceEquals(published.World,state))publishedBuildingAccessA=null;
 }
 public static long[] GetBuildingAccessADependencyDiagnostics(){
  lock(gate){
   var published=publishedBuildingAccessA;var pending=pendingBuildingAccessA;
   var index=pending==null?published:pending.Index;
   return new long[]{Epoch(),buildingAccessARequested?1:0,index==null?0:index.Count,
    index==null?0:index.Graph.LogicalBytes,index==null?0:index.IndexBytes,index==null?0:index.FootprintBytes,
    pending==null || pending.Patch==null?0:pending.Patch.Dirty,
    Interlocked.Read(ref buildingAccessAReused),Interlocked.Read(ref buildingAccessAIndexLimit),
    Interlocked.Read(ref buildingAccessARejected),index==null?0:index.EndpointCount,
    index==null?0:index.UniqueFootprints,index==null?0:index.InverseLinks};
  }
 }
 // Epoch, index bytes, dirty posting bytes and completeness.
 public static long[] GetBuildingAccessAUserIndexDiagnostics(){
  lock(gate){
   var pending=pendingBuildingAccessA;
   var index=pending==null?publishedBuildingAccessA:pending.Index;
   return new long[]{Epoch(),index==null?0:index.UserIndexBytes,
    pending==null || pending.Patch==null?0:pending.Patch.DirtyUserPostingBytes,
    index!=null && index.UserIndexComplete?1:0};
  }
 }
}
