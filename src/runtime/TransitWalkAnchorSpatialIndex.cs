using System;
using System.Collections.Generic;

public static partial class CIM2WalkTiming {
 public delegate bool WalkAnchorCopyActive();
 // Numeric input only. The snapshot owner supplies the same bounds passed
 // to the native spatial query, even if that query found no anchor.
 internal sealed class WalkAnchorSpatialIndex {
  const int Side=128, CellCount=Side*Side, Origin=4194304, NativePadding=2048;
  const int MaxChangedRoads=65536;
  internal enum QueryKind:byte { Entrance, StationBoard, StationAlight }
  internal enum IndexFailure:byte { None, InvalidQuery, ConflictingQuery, Capacity, Closed, NotCaptured }
  internal enum FailureDetail:byte { None, UnknownObservation, InvalidBounds, DoorDispatch, StationPrefab, RoadIdentity, ObservationError }
  internal struct QueryKey:IEquatable<QueryKey> {
   public uint Subject;
   public int X,Y,Z;
   public QueryKind Kind;
   public bool Equals(QueryKey other){
    return Subject==other.Subject && Kind==other.Kind && X==other.X && Y==other.Y && Z==other.Z;
   }
   public override bool Equals(object other){return other is QueryKey && Equals((QueryKey)other);}
   public override int GetHashCode(){
    unchecked{return ((((int)Subject*397^(int)Kind)*397^X)*397^Y)*397^Z;}
   }
  }
  struct CellRange {
   public int Left,Right,Near,Far;
   public bool Equals(CellRange other){
    return Left==other.Left && Right==other.Right && Near==other.Near && Far==other.Far;
   }
  }
  struct Query {
   public QueryKey Key;
   public CellRange Cells;
   public bool Spatial;
   public uint Road;
  }
  readonly List<int>[] cells;
  readonly IDictionary<uint,List<int>> roads=new Dictionary<uint,List<int>>();
  readonly Dictionary<QueryKey,int> queryIds=new Dictionary<QueryKey,int>();
  readonly List<Query> queries=new List<Query>();
  readonly long byteLimit;
  bool sealedIndex;
  public long Bytes{get;private set;}
  public IndexFailure Failure{get;private set;}
  public FailureDetail Detail{get;private set;}
  public uint FailureSubject{get;private set;}
  public QueryKind FailureKind{get;private set;}
  public int QueryCount{get{return queries.Count;}}
  public bool Complete{get{return sealedIndex && Failure==IndexFailure.None;}}

  public WalkAnchorSpatialIndex(long byteLimit){
   this.byteLimit=byteLimit;
   long fixedBytes=256L+(long)CellCount*IntPtr.Size;
   if(byteLimit<fixedBytes){Failure=IndexFailure.Capacity;return;}
   cells=new List<int>[CellCount];Bytes=fixedBytes;
  }
  bool Reject(IndexFailure reason,QueryKey key,FailureDetail detail=FailureDetail.None){
   if(Failure==IndexFailure.None){Failure=reason;Detail=detail;FailureSubject=key.Subject;FailureKind=key.Kind;}
   return false;
  }

  static bool ConvertRange(int minX,int maxX,int minZ,int maxZ,out CellRange range){
   range=new CellRange();
   if(minX>maxX || minZ>maxZ)return false;
   long left=(long)minX+Origin-NativePadding,right=(long)maxX+Origin+NativePadding;
   long near=(long)minZ+Origin-NativePadding,far=(long)maxZ+Origin+NativePadding;
   // Treat any bounds that would overflow native Int32 arithmetic as unknown.
   if(left<int.MinValue || near<int.MinValue || right>int.MaxValue || far>int.MaxValue)return false;
   range.Left=(int)Math.Max(0,left>>16);range.Right=(int)Math.Min(Side-1,right>>16);
   range.Near=(int)Math.Max(0,near>>16);range.Far=(int)Math.Min(Side-1,far>>16);
   return true;
  }

  public bool Add(QueryKey key,bool spatial,int minX,int maxX,int minZ,int maxZ,uint directRoad){
   if(Failure!=IndexFailure.None)return false;
   if(sealedIndex)return Reject(IndexFailure.Closed,key);
   var range=new CellRange();
   if(key.Subject==0 || (byte)key.Kind>(byte)QueryKind.StationAlight || (!spatial && directRoad==0))
    return Reject(IndexFailure.InvalidQuery,key,FailureDetail.RoadIdentity);
   if(spatial && !ConvertRange(minX,maxX,minZ,maxZ,out range))
    return Reject(IndexFailure.InvalidQuery,key,FailureDetail.InvalidBounds);
   return AddPrepared(new Query{Key=key,Cells=range,Spatial=spatial,Road=directRoad});
  }
  bool AddPrepared(Query query){
   var key=query.Key;var range=query.Cells;bool spatial=query.Spatial;uint directRoad=query.Road;
   int existing;
   if(queryIds.TryGetValue(key,out existing)){
    var previous=queries[existing];
    return (previous.Spatial==spatial && previous.Road==directRoad && previous.Cells.Equals(range)) ||
     Reject(IndexFailure.ConflictingQuery,key);
   }
   long extra=144;
   if(spatial)for(int x=range.Left;x<=range.Right;x++)for(int z=range.Near;z<=range.Far;z++)
    extra+=cells[x*Side+z]==null?80:16;
   List<int> binding=null;
   if(directRoad!=0)extra+=roads.TryGetValue(directRoad,out binding)?16:144;
   if(extra>byteLimit-Bytes)return Reject(IndexFailure.Capacity,key);

   int id=queries.Count;
   queryIds.Add(key,id);queries.Add(query);
   if(spatial)for(int x=range.Left;x<=range.Right;x++)for(int z=range.Near;z<=range.Far;z++){
    int cell=x*Side+z;
    var posting=cells[cell];if(posting==null)posting=cells[cell]=new List<int>();
    posting.Add(id);
   }
   if(directRoad!=0){
    if(binding==null){binding=new List<int>();roads.Add(directRoad,binding);}
    binding.Add(id);
   }
   Bytes+=extra;return true;
  }

  public void Invalidate(){Invalidate(0,QueryKind.Entrance,FailureDetail.UnknownObservation);}
  public void Invalidate(uint subject,QueryKind kind,FailureDetail detail){
   Reject(IndexFailure.InvalidQuery,new QueryKey{Subject=subject,Kind=kind},detail);
  }
  public WalkAnchorSpatialIndex CopyRetained(Dictionary<uint,byte> dirtyBuildings,
    Dictionary<uint,byte> dirtyStations,WalkAnchorCopyActive active){
   if(!Complete || dirtyBuildings==null || dirtyStations==null || active==null || !active())return null;
   var copy=new WalkAnchorSpatialIndex(byteLimit);
   foreach(var query in queries){
    if(!active())return null;
    var omit=query.Key.Kind==QueryKind.Entrance?dirtyBuildings:dirtyStations;
    if(!omit.ContainsKey(query.Key.Subject) && !copy.AddPrepared(query))return null;
   }
   return active()?copy:null;
  }
  public bool Seal(){sealedIndex=true;return Complete;}

  public bool MatchesBinding(QueryKey key,bool spatial,uint directRoad){
   int id;
   if(!Complete || !queryIds.TryGetValue(key,out id))return false;
   var query=queries[id];
   return query.Spatial==spatial && query.Road==directRoad;
  }

  static bool Valid(int[] indices,uint[] bindings){
   if(indices==null || bindings==null || indices.Length>CellCount || bindings.Length>MaxChangedRoads)return false;
   foreach(int cell in indices)if((uint)cell>=CellCount)return false;
   foreach(uint road in bindings)if(road==0)return false;
   return true;
  }
  static void Mark(Dictionary<int,byte> selected,List<int> posting){
   if(posting!=null)foreach(int id in posting)selected[id]=0;
  }
  void MarkChanges(Dictionary<int,byte> selected,int[] indices,uint[] bindings){
   foreach(int cell in indices)Mark(selected,cells[cell]);
   foreach(uint road in bindings){List<int> posting;if(roads.TryGetValue(road,out posting))Mark(selected,posting);}
  }
  // The numeric format is x*128+z. The owner translates native division
  // coordinates to this format before supplying changed cells.
  // A false result leaves the output untouched. The caller must request a
  // full validation rather than interpreting failure as an empty change.
  public bool CopyAffected(int[] oldCells,int[] newCells,uint[] oldRoads,uint[] newRoads,List<QueryKey> output){
   if(!Complete || output==null || !Valid(oldCells,oldRoads) || !Valid(newCells,newRoads))return false;
   var selected=new Dictionary<int,byte>();
   MarkChanges(selected,oldCells,oldRoads);MarkChanges(selected,newCells,newRoads);
   foreach(int id in selected.Keys)output.Add(queries[id].Key);
   return true;
  }
 }
}
