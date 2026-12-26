using System;
using System.Collections.Generic;
using System.Diagnostics;

public static partial class CIM2WalkTiming {
 const int AnchorGridSide=128,AnchorGridCellCount=AnchorGridSide*AnchorGridSide;
 internal enum AnchorGridFailure { None,OwnerChanged,GridShape,CellShape,UnknownRoad,Capacity,IncompatibleSnapshots }

 internal sealed class WalkAnchorGridCell {
  internal readonly int MinY,MaxY;
  internal readonly int[] Roads; // In native MapDivision order; repeated ordinals are significant.
  internal WalkAnchorGridCell(int minY,int maxY,int[] roads){MinY=minY;MaxY=maxY;Roads=roads;}
 }
 internal sealed class WalkAnchorGridRoad {
  internal readonly uint Id;
  internal readonly int[] Words;
  readonly WeakReference life,placement,walkA,walkB;
  internal WalkAnchorGridRoad(uint id,object road,object bound,object a,object b,int[] words){
   Id=id;Words=words;
   life=Identity(road);placement=Identity(bound);walkA=Identity(a);walkB=Identity(b);
  }
  static WeakReference Identity(object value){return Object.ReferenceEquals(value,null)?null:new WeakReference(value);}
  static bool Same(WeakReference left,WeakReference right){
   if(left==null || right==null)return left==right;
   object a=left.Target,b=right.Target;
   return a!=null && Object.ReferenceEquals(a,b);
  }
  internal bool SameLiveRoad(object road){return life!=null && Object.ReferenceEquals(life.Target,road);}
  internal bool TrySameLife(WalkAnchorGridRoad other,out bool same){
   object a=life==null?null:life.Target,b=other.life==null?null:other.life.Target;
   same=a!=null && Object.ReferenceEquals(a,b);return a!=null && b!=null;
  }
  internal bool SameBindings(WalkAnchorGridRoad other){
   return Same(life,other.life) && Same(placement,other.placement) && Same(walkA,other.walkA) && Same(walkB,other.walkB);
  }
 }
 internal sealed class WalkAnchorGridSnapshot {
  internal readonly WeakReference Owner;
  internal readonly int Epoch;
  internal readonly WalkAnchorGridCell[] Cells;
  internal readonly WalkAnchorGridRoad[] Roads;
  readonly Dictionary<uint,int> ordinals;
  internal WalkAnchorGridSnapshot(object owner,int epoch,WalkAnchorGridCell[] cells,WalkAnchorGridRoad[] roads,
                                  Dictionary<uint,int> ids){
   Owner=new WeakReference(owner);Epoch=epoch;Cells=cells;Roads=roads;ordinals=ids;
  }
  internal int Find(uint road){int index;return ordinals.TryGetValue(road,out index)?index:-1;}
  internal bool SameOwner(object owner){return owner!=null && Object.ReferenceEquals(Owner.Target,owner);}
 }

 // A single owner reads the native objects. The result carries numerical arrays
 // and weak identity witnesses only; it does not hold a graph of native objects alive.
 internal sealed class WalkAnchorGridCapture {
  const int MaxSlotsPerCell=4096,MaxPropsPerCell=65536,MaxRoadWords=65536,MaxCurves=512,MaxLanes=64;
  static readonly int[] NoRoads=new int[0];
  readonly GameState owner;
  readonly ObjectManager manager;
  readonly MapDivision[,] divisions;
  readonly int epoch;
  readonly long limit;
  readonly WalkAnchorGridSnapshot previous;
  readonly WalkAnchorGridCell[] cells;
  readonly List<WalkAnchorGridRoad> roads=new List<WalkAnchorGridRoad>();
  readonly Dictionary<uint,int> ordinals=new Dictionary<uint,int>();
  readonly List<int> cellRoads=new List<int>();
  MapDivision cell;
  PropData prop;
  RoadWords takeRoad;
  bool dirtyY;
  int minY,maxY,slots,slot,propSlot,propCount,index;
  public AnchorGridFailure Failure{get;private set;}
  public WalkAnchorGridSnapshot Snapshot{get;private set;}
  public int CapturedCells{get{return index;}}
  public int CapturedRoads{get{return roads.Count;}}
  public int ReusedRoadWords{get;private set;}
  public int FailureCell{get{return Failure==AnchorGridFailure.None?-1:index;}}
  public uint LastRoadId{get;private set;}
  public long RetainedBytes{get;private set;}
  public long OwnerTicks{get;private set;}
  public int Slices{get;private set;}

  internal WalkAnchorGridCapture(GameState state,int expectedEpoch,long byteLimit):this(state,expectedEpoch,byteLimit,null){}
  internal WalkAnchorGridCapture(GameState state,int expectedEpoch,long byteLimit,WalkAnchorGridSnapshot old){
   owner=state;epoch=expectedEpoch;limit=byteLimit;
   manager=Object.ReferenceEquals(state,null)?null:state.m_objectManager;
   divisions=Object.ReferenceEquals(manager,null)?null:manager.m_divisions;
   previous=old!=null && old.SameOwner(state)?old:null;
   if(divisions==null || divisions.GetLength(0)!=AnchorGridSide || divisions.GetLength(1)!=AnchorGridSide){
    Failure=AnchorGridFailure.GridShape;return;
   }
   if(!Reserve(128L+(long)AnchorGridCellCount*IntPtr.Size))return;
   cells=new WalkAnchorGridCell[AnchorGridCellCount];
  }
  bool Reserve(long bytes){
   if(bytes<0 || bytes>limit-RetainedBytes){Failure=AnchorGridFailure.Capacity;return false;}
   RetainedBytes+=bytes;return true;
  }
  bool OwnerValid(){return !Object.ReferenceEquals(owner,null) && Epoch()==epoch &&
   Object.ReferenceEquals(owner.m_objectManager,manager) && Object.ReferenceEquals(manager.m_divisions,divisions);}
  public bool Advance(int budget,long deadline){
   if(Snapshot!=null || Failure!=AnchorGridFailure.None)return true;
   long began=Stopwatch.GetTimestamp();Slices++;
   try{
    if(!OwnerValid()){Failure=AnchorGridFailure.OwnerChanged;return true;}
    while(budget-->0 && Stopwatch.GetTimestamp()<deadline && Failure==AnchorGridFailure.None){
     if(index==AnchorGridCellCount){
      if(!OwnerValid()){Failure=AnchorGridFailure.OwnerChanged;return true;}
      Snapshot=new WalkAnchorGridSnapshot(owner,epoch,cells,roads.ToArray(),ordinals);return true;
     }
     ReadOne();
    }
    return Failure!=AnchorGridFailure.None;
   }catch(IndexOutOfRangeException){Failure=AnchorGridFailure.OwnerChanged;return true;}
   catch(NullReferenceException){Failure=AnchorGridFailure.OwnerChanged;return true;}
   finally{OwnerTicks+=Stopwatch.GetTimestamp()-began;}
  }
  void ReadOne(){
   if(takeRoad!=null){
    if(!takeRoad.Advance())return;
    WalkAnchorGridRoad saved;
    if(!takeRoad.TryFinish(out saved)){Failure=AnchorGridFailure.OwnerChanged;return;}
    if(takeRoad.Reused)ReusedRoadWords++;
    roads.Add(saved);takeRoad=null;return;
   }
   if(cell==null){
    cell=divisions[index/AnchorGridSide,index%AnchorGridSide];
    if(cell==null || cell.m_largeObjectNum<0 || cell.m_largeObjectNum>MaxSlotsPerCell ||
       cell.m_largeObjectNum>(cell.m_largeObjects==null?0:cell.m_largeObjects.Length)){
     Failure=AnchorGridFailure.CellShape;return;
    }
    slots=cell.m_largeObjectNum;slot=propSlot=propCount=0;prop=null;cellRoads.Clear();
    dirtyY=cell.m_yBoundsUpdated;
    minY=dirtyY?102400000:cell.m_minY;maxY=dirtyY?-102400000:cell.m_maxY;
    if(dirtyY && cell.m_propSlots!=null && cell.m_propSlots.Length!=64)Failure=AnchorGridFailure.CellShape;
    return;
   }
   if(slot<slots){
    var item=cell.m_largeObjects[slot++];
    if(item==null || item.m_tempNext!=null){Failure=AnchorGridFailure.CellShape;return;}
    if(dirtyY)IncludeY(item.m_bounds);
    var road=item as RoadData;
    if(road!=null)IncludeRoad(road);
    return;
   }
   if(dirtyY && cell.m_propSlots!=null){
    if(prop!=null){
     if(++propCount>MaxPropsPerCell){Failure=AnchorGridFailure.CellShape;return;}
     IncludeY(prop.m_bounds);prop=prop.m_nextInSlot;return;
    }
    if(propSlot<64){prop=cell.m_propSlots[propSlot++];return;}
   }
   if(!Reserve(40L+(long)cellRoads.Count*sizeof(int)))return;
   cells[index++]=new WalkAnchorGridCell(minY,maxY,cellRoads.Count==0?NoRoads:cellRoads.ToArray());cell=null;
  }
  void IncludeY(FixedBounds3D bounds){minY=Math.Min(minY,bounds.minY);maxY=Math.Max(maxY,bounds.maxY);}
  void IncludeRoad(RoadData road){
   int id;uint nativeId=road.m_objectID;LastRoadId=nativeId;
   if(nativeId==0 || road.GetType()!=typeof(RoadData)){Failure=AnchorGridFailure.UnknownRoad;return;}
   if(ordinals.TryGetValue(nativeId,out id)){
    if(!roads[id].SameLiveRoad(road)){Failure=AnchorGridFailure.UnknownRoad;return;}
    cellRoads.Add(id);return;
   }
   int count=RoadWords.Size(road);
   if(count<0){Failure=AnchorGridFailure.UnknownRoad;return;}
   if(!Reserve(160L+(long)count*sizeof(int)))return;
   int old=previous==null?-1:previous.Find(nativeId);
   takeRoad=new RoadWords(road,count,old<0?null:previous.Roads[old].Words);
   id=roads.Count;ordinals.Add(nativeId,id);cellRoads.Add(id);
  }

  // Compare while reading. An unchanged road shares its immutable numerical array
  // with the previous snapshot; no copy is made per spatial-grid membership.
  sealed class RoadWords {
   readonly RoadData road;
   readonly RoadSegmentData[] curves;
   readonly RoadLane[] lanes;
   readonly PlacementData bound;
   readonly RoadPathSegment walkA,walkB;
   readonly uint roadId;
   readonly int count;
   readonly int[] old;
   int[] values;
   int used,curve,lane,position,commonPrefix,copiedPrefix;
   internal bool Reused{get{return old!=null && values==null;}}
   internal static int Size(RoadData road){
    var c=road.m_segments;var l=road.m_lanes;
    var a=road.m_walkSegmentA;var b=road.m_walkSegmentB;
    if((a!=null && (a.GetType()!=typeof(RoadPathSegment) || !Object.ReferenceEquals(a.m_road,road))) ||
       (b!=null && (b.GetType()!=typeof(RoadPathSegment) || !Object.ReferenceEquals(b.m_road,road))))return -1;
    if((c!=null && c.Length>MaxCurves) || (l!=null && l.Length>MaxLanes))return -1;
    if((a!=null || b!=null) && (l==null || l.Length==0 || road.m_type==null))return -1;
    int size=12;
    if(c!=null)foreach(var part in c){if(part==null)return -1;size+=20;}
    if(l!=null)foreach(var part in l){
     if(part==null)return -1;
     int n=part.m_bezierPos==null?0:part.m_bezierPos.Length;
     if(n>MaxRoadWords-size-4)return -1;
     size+=4+n;
    }
    return size;
   }
   internal RoadWords(RoadData value,int size,int[] previous){
    road=value;curves=road.m_segments;lanes=road.m_lanes;count=size;
    roadId=road.m_objectID;bound=road.m_placementData;walkA=road.m_walkSegmentA;walkB=road.m_walkSegmentB;
    old=previous!=null && previous.Length==size?previous:null;
    if(old==null)values=new int[size];
    Bounds(road.m_bounds);Put(bound==null?0:unchecked((int)bound.m_objectID));
    var type=road.m_type;
    Put(type==null?int.MinValue:(int)type.m_type);Put(type==null?-1:type.m_laneCountA);Put(type==null?-1:type.m_laneCountB);
    Put(curves==null?-1:curves.Length);Put(lanes==null?-1:lanes.Length);
   }
   void Put(int value){
    if(values==null && old[used]!=value){values=new int[count];commonPrefix=used;}
    if(values!=null)values[used]=value;
    used++;
   }
   void Bounds(FixedBounds3D b){Put(b.minX);Put(b.minY);Put(b.minZ);Put(b.maxX);Put(b.maxY);Put(b.maxZ);}
   void Point(FixedVector3D v){Put(v.x);Put(v.y);Put(v.z);}
   internal bool Advance(){
    if(copiedPrefix<commonPrefix){
     int n=Math.Min(128,commonPrefix-copiedPrefix);
     Array.Copy(old,copiedPrefix,values,copiedPrefix,n);copiedPrefix+=n;return false;
    }
    if(curves!=null && curve<curves.Length){
     var c=curves[curve++];Bounds(c.m_bounds);Point(c.m_v1);Point(c.m_v2);Point(c.m_v3);Point(c.m_v4);
     Put(unchecked((int)c.m_bridgeMask));Put(unchecked((int)c.m_tunnelMask));return false;
    }
    if(lanes!=null && lane<lanes.Length){
     var l=lanes[lane];var poses=l.m_bezierPos;
     if(position==0){Put(l.m_length);Put(l.m_offset);Put(l.m_typeMask);Put(poses==null?-1:poses.Length);}
     int end=poses==null?0:Math.Min(poses.Length,position+128);
     for(;position<end;position++)Put(poses[position]);
     if(poses==null || position==poses.Length){lane++;position=0;}
     return false;
    }
    return true;
   }
   internal bool TryFinish(out WalkAnchorGridRoad result){
    result=null;
    if(used!=count || copiedPrefix!=commonPrefix || roadId!=road.m_objectID || !Object.ReferenceEquals(curves,road.m_segments) ||
       !Object.ReferenceEquals(lanes,road.m_lanes) || !Object.ReferenceEquals(bound,road.m_placementData) ||
       !Object.ReferenceEquals(walkA,road.m_walkSegmentA) || !Object.ReferenceEquals(walkB,road.m_walkSegmentB))return false;
    result=new WalkAnchorGridRoad(roadId,road,bound,walkA,walkB,values??old);return true;
   }
  }
 }

 internal sealed class WalkAnchorGridDifference {
  readonly WalkAnchorGridSnapshot older,newer;
  readonly List<int> changedCells=new List<int>();
  readonly List<uint> oldRoads=new List<uint>(),newRoads=new List<uint>();
  readonly bool[] oldChanged,newChanged;
  int phase,road,word,cell,slot;
  public AnchorGridFailure Failure{get;private set;}
  public long OwnerTicks{get;private set;}
  public int Slices{get;private set;}
  public int ComparedCells{get{return cell;}}
  public bool HasRemoval{get;private set;}
  public bool HasInsertion{get;private set;}
  internal WalkAnchorGridDifference(WalkAnchorGridSnapshot old,WalkAnchorGridSnapshot current){
   older=old;newer=current;
   if(old==null || current==null || !old.SameOwner(current.Owner.Target) || old.Epoch>=current.Epoch){
    Failure=AnchorGridFailure.IncompatibleSnapshots;return;
   }
   oldChanged=new bool[old.Roads.Length];newChanged=new bool[current.Roads.Length];
  }
  public bool Advance(int budget,long deadline){
   if(Failure!=AnchorGridFailure.None || phase==3)return true;
   long began=Stopwatch.GetTimestamp();Slices++;
   try{
    while(budget-->0 && phase!=3 && Failure==AnchorGridFailure.None && Stopwatch.GetTimestamp()<deadline){
     if(phase==0)ReadOldRoad();else if(phase==1)ReadNewRoad();else ReadCell();
    }
    return phase==3 || Failure!=AnchorGridFailure.None;
   }finally{OwnerTicks+=Stopwatch.GetTimestamp()-began;}
  }
  void ReadOldRoad(){
   if(road==older.Roads.Length){phase=1;road=0;return;}
   var old=older.Roads[road];int found=newer.Find(old.Id);
   if(found<0){oldChanged[road]=true;oldRoads.Add(old.Id);HasRemoval=true;}
   else{
    var next=newer.Roads[found];bool sameLife;
    if(!old.TrySameLife(next,out sameLife)){Failure=AnchorGridFailure.UnknownRoad;return;}
    if(!sameLife){HasRemoval=true;HasInsertion=true;}
    if(sameLife && old.SameBindings(next) && old.Words.Length==next.Words.Length){
     if(Object.ReferenceEquals(old.Words,next.Words)){road++;word=0;return;}
     int end=Math.Min(old.Words.Length,word+256);
     while(word<end && old.Words[word]==next.Words[word])word++;
     if(word==old.Words.Length){road++;word=0;return;}
     if(word==end)return;
    }
    oldChanged[road]=newChanged[found]=true;oldRoads.Add(old.Id);newRoads.Add(next.Id);
   }
   road++;word=0;
  }
  void ReadNewRoad(){
   if(road==newer.Roads.Length){phase=2;return;}
   var next=newer.Roads[road];
   if(older.Find(next.Id)<0){newChanged[road]=true;newRoads.Add(next.Id);HasInsertion=true;}
   road++;
  }
  void ReadCell(){
   if(cell==AnchorGridCellCount){phase=3;return;}
   var old=older.Cells[cell];var next=newer.Cells[cell];
   bool changed=old.MinY!=next.MinY || old.MaxY!=next.MaxY || old.Roads.Length!=next.Roads.Length;
   if(!changed && slot<old.Roads.Length){
    int a=old.Roads[slot],b=next.Roads[slot];
    changed=oldChanged[a] || newChanged[b] || older.Roads[a].Id!=newer.Roads[b].Id;
    if(!changed){slot++;return;}
   }
   if(changed)changedCells.Add(cell);
   cell++;slot=0;
  }
  public bool TryGetChanges(out int[] oldCells,out int[] newCells,out uint[] oldIds,out uint[] newIds){
   oldCells=newCells=null;oldIds=newIds=null;
   if(Failure!=AnchorGridFailure.None || phase!=3)return false;
   // The coordinate domain is the same for both generations. Use the changed
   // union on both sides, including cells with only new or only deleted roads.
   oldCells=newCells=changedCells.ToArray();oldIds=oldRoads.ToArray();newIds=newRoads.ToArray();return true;
  }
 }
}
