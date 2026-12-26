using System;
using System.Collections.Generic;

public static partial class CIM2WalkTiming {
 internal delegate int LocalTransferDistance(IStopData from,IStopData to,out uint fixedLength);
 delegate bool LocalTransferContinuation(LineData line,int previous,int next);
 static readonly LocalTransferContinuation localTransferContinuation=GetLocalTransferContinuation();

 static LocalTransferContinuation GetLocalTransferContinuation(){
  var type=typeof(GameState).Assembly.GetType("CIM2.Bus.BusDualDispatch",false);
  return type==null?null:(LocalTransferContinuation)Delegate.CreateDelegate(typeof(LocalTransferContinuation),
   type,"IsContinuationAllowed",false,false);
 }

 internal sealed class LocalTransferStop {
  internal LineData Line;
  internal int Slot,Radius;
  internal IStopData Point;
  internal LocalTransferBounds Bounds;
  internal TransportPathSegment ArriveSegment,DepartSegment;
  internal LocalTransferStop PreviousAlight,NextAlight,PreviousBoard,NextBoard;
 }

 internal struct LocalTransferDependency {
  internal IStopData From,To;
  internal bool Preceding;
 }

 internal struct LocalTransferCandidate {
  internal LocalTransferStop From,To;

  internal LocalTransferDependency Dependency(int cell){
   int radius=Math.Max(From.Radius,To.Radius);
   switch(cell){
    case 0:return Relate(From.PreviousAlight,To,true,radius);
    case 1:return Relate(From.NextAlight,To,false,radius);
    case 2:return Relate(From,To.PreviousBoard,true,radius);
    case 3:return Relate(From,To.NextBoard,false,radius);
    default:throw new ArgumentOutOfRangeException("cell");
   }
  }

  static LocalTransferDependency Relate(LocalTransferStop from,LocalTransferStop to,bool preceding,int radius){
   // A rival can only beat a main path shorter than the main radius.
   if(from==null || to==null || from.Bounds.Outside(to.Bounds,radius))return new LocalTransferDependency();
   return new LocalTransferDependency{From=from.Point,To=to.Point,Preceding=preceding};
  }
 }

 // Reader uses the native fixed distance, without the station table's x2 encoding.
 internal static int EvaluateLocalTransfer(LocalTransferCandidate candidate,LocalTransferDistance reader,out uint fixedLength){
  fixedLength=0;
  var from=candidate.From;var to=candidate.To;
  if(from==null || to==null || from.ArriveSegment==null || to.DepartSegment==null || reader==null)return Failed;
  int radius=Math.Max(from.Radius,to.Radius);
  if(radius<=0)return Failed;
  uint length;int status=reader(from.Point,to.Point,out length);
  if(status!=Ready)return status;
  if(length>=(uint)radius)return ConfirmedStationNoPath;
  int incomplete=Ready;
  for(int cell=0;cell<4;cell++){
   var dependency=candidate.Dependency(cell);
   if(dependency.From==null)continue;
   uint rival;
   if(Object.ReferenceEquals(dependency.From,from.Point) && Object.ReferenceEquals(dependency.To,to.Point)){
    rival=length;status=Ready;
   }else status=reader(dependency.From,dependency.To,out rival);
   if(status==Ready){
    if(rival<length || rival==length && dependency.Preceding)return ConfirmedStationNoPath;
   }else if(status!=ConfirmedStationNoPath){
    // The missing comparison is not a vote for this pair. A later known
    // rival can still prove rejection without waiting for this distance.
    if(status==Retired || status==Failed)return status;
    incomplete=status;
   }
  }
  if(incomplete!=Ready)return incomplete;
  fixedLength=length;return Ready;
 }

 internal static int EvaluateLocalTransfer(LocalTransferCandidate candidate,uint measured,uint leavingPrev,uint leavingNext,
                                           uint arrivingPrev,uint arrivingNext,out uint fixedLength){
  fixedLength=0;
  var from=candidate.From;var to=candidate.To;
  if(from==null || to==null || from.ArriveSegment==null || to.DepartSegment==null || Math.Max(from.Radius,to.Radius)<=0)return Failed;
  if(measured>=(uint)Math.Max(from.Radius,to.Radius) || leavingPrev<=measured || arrivingPrev<=measured ||
     leavingNext<measured || arrivingNext<measured)return ConfirmedStationNoPath;
  fixedLength=measured;return Ready;
 }
 internal sealed class LocalTransferPoint {
  const int CellShift=17,MaxCells=64;
  internal readonly IStopData Stop;
  internal readonly int Radius;
  readonly FixedVector3D position;
  internal readonly LocalTransferBounds Bounds;
  internal readonly List<LocalTransferStop> Alight=new List<LocalTransferStop>();
  internal readonly List<LocalTransferStop> Board=new List<LocalTransferStop>();
  internal LocalTransferPoint(StopData stop,int radius,LocalTransferBounds bounds){
   Stop=stop;Radius=radius;position=stop.m_position;Bounds=bounds;
  }
  internal bool CellRange(out int left,out int right,out int near,out int far){
   left=(int)(((long)position.x-Radius)>>CellShift);right=(int)(((long)position.x+Radius)>>CellShift);
   near=(int)(((long)position.z-Radius)>>CellShift);far=(int)(((long)position.z+Radius)>>CellShift);
   return (long)(right-left+1)*(far-near+1)<=MaxCells;
  }
  internal bool Covers(LocalTransferPoint target,int maxCatchment){
   int radius=Math.Max(Radius,target.Radius);
   // An offline or incomplete world may not yet have the global rule.
   if(maxCatchment>0)radius=Math.Min(radius,maxCatchment);
   return WithinCoverage(position,target.position,radius);
  }
  internal static bool WithinCoverage(FixedVector3D from,FixedVector3D to,int radius){
   // TransportManager.GetStops uses XYZ squared distance, strictly within
   // the larger radius. Subtract one square at a time to avoid overflow.
   long dx=Math.Abs((long)from.x-to.x),dy=Math.Abs((long)from.y-to.y),dz=Math.Abs((long)from.z-to.z);
   if(dx>=radius || dy>=radius || dz>=radius)return false;
   long remaining=(long)radius*radius-dx*dx-dy*dy;
   return remaining>dz*dz;
  }
 }

 internal sealed class LocalTransferPair {
  readonly LocalTransferPoint source,target;
  internal LocalTransferPair(LocalTransferPoint source,LocalTransferPoint target){this.source=source;this.target=target;}
  internal IStopData Source{get{return source.Stop;}}
  internal IStopData Target{get{return target.Stop;}}
  internal int SourceCount{get{return source.Alight.Count;}}
  internal int TargetCount{get{return target.Board.Count;}}
  internal bool TryGetCandidate(int sourceOccurrence,int targetOccurrence,out LocalTransferCandidate candidate){
   candidate=new LocalTransferCandidate();
   if((uint)sourceOccurrence>=(uint)SourceCount || (uint)targetOccurrence>=(uint)TargetCount)return false;
   var from=source.Alight[sourceOccurrence];var to=target.Board[targetOccurrence];
   // The native graph already connects these two ride segments continuously.
   if(Object.ReferenceEquals(from.Line,to.Line) && from.Slot==to.Slot)return false;
   candidate.From=from;candidate.To=to;return true;
  }
 }

 internal sealed class LocalTransferLayout {
  readonly GameState world;
  readonly Dictionary<WalkPhysicalKey,LocalTransferPoint> physical=new Dictionary<WalkPhysicalKey,LocalTransferPoint>();
  readonly Dictionary<RoadData,LocalTransferBounds> roadBounds=new Dictionary<RoadData,LocalTransferBounds>();
  readonly List<LocalTransferPoint> points=new List<LocalTransferPoint>();
  LineData previousLine;
  LocalTransferStop previousAlight,previousBoard,pendingBoard;
  LocalTransferPoint pendingPoint;
  bool sealedLayout;

  internal LocalTransferLayout(GameState state){world=state;}

  // Called in native line and slot order by the topology owner.
  internal void AddSlot(LineData line,int index){
   if(sealedLayout)throw new InvalidOperationException();
   if(line==null || !Object.ReferenceEquals(line.m_gameState,world) || !line.m_active || !line.m_complete ||
      Object.ReferenceEquals(line.m_type,null) || line.m_stops==null || (uint)index>=(uint)line.m_stops.Length)return;
   var incoming=index>0 && CanContinue(line,index-1,index)?SegmentAt(line,index-1):null;
   if(!Object.ReferenceEquals(line,previousLine) || incoming==null || DepotAt(line,index)){
    previousLine=line;previousAlight=previousBoard=pendingBoard=null;pendingPoint=null;
   }
   var item=line.m_stops[index];var stop=item==null?null:item.m_stop as StopData;
   if(stop==null || Object.ReferenceEquals(stop.m_prefabObject,null) || !stop.CanStopHere())return;
   var arrive=pendingBoard!=null?incoming:null;
   var depart=index+1<line.m_stops.Length && CanContinue(line,index,index+1)?SegmentAt(line,index):null;
   if(arrive==null && depart==null)return;
   var key=new WalkPhysicalKey(stop,stop);LocalTransferPoint point;
   if(!physical.TryGetValue(key,out point)){
    int radius=stop.m_prefabObject.GetCatchmentArea();
    if(radius<=0)return;
    var road=stop.GetRoad();LocalTransferBounds bounds=new LocalTransferBounds();
    if(road!=null && !roadBounds.TryGetValue(road,out bounds)){
     bounds=LocalTransferBounds.FromRoad(road);roadBounds.Add(road,bounds);
    }
    point=new LocalTransferPoint(stop,radius,bounds);physical.Add(key,point);points.Add(point);
   }
   var slot=new LocalTransferStop{Line=line,Slot=index,Point=stop,Radius=point.Radius,Bounds=point.Bounds,
     ArriveSegment=arrive,DepartSegment=depart};
   if(arrive!=null){
    slot.PreviousAlight=previousAlight;if(previousAlight!=null)previousAlight.NextAlight=slot;
    previousAlight=slot;point.Alight.Add(slot);
   }
   // A boarding slot becomes usable only once its unchanged native
   // segment chain reaches another passenger stop in this direction.
   if(pendingBoard!=null){
    pendingBoard.PreviousBoard=previousBoard;
    if(previousBoard!=null)previousBoard.NextBoard=pendingBoard;
    previousBoard=pendingBoard;pendingPoint.Board.Add(pendingBoard);
   }
   pendingBoard=depart==null?null:slot;pendingPoint=depart==null?null:point;
  }

  static bool DepotAt(LineData line,int index){
   var stop=line.m_stops[index];return stop!=null && stop.m_stop is DepotData;
  }
  static bool CanContinue(LineData line,int previous,int next){
   return (localTransferContinuation==null || localTransferContinuation(line,previous,next)) &&
     !DepotAt(line,previous) && !DepotAt(line,next);
  }
  static TransportPathSegment SegmentAt(LineData line,int index){
   var stop=line.m_stops[index];var segment=stop==null?null:stop.m_segment;
   return segment!=null && Object.ReferenceEquals(segment.m_line,line) && segment.m_stopIndex==index?segment:null;
  }

  internal LocalTransferCursor CreateCursor(){
   if(!sealedLayout){sealedLayout=true;physical.Clear();roadBounds.Clear();previousLine=null;previousAlight=previousBoard=pendingBoard=null;pendingPoint=null;}
   return new LocalTransferCursor(points,world.m_maxCatchmentArea);
  }
 }

 internal struct LocalTransferBounds {
  const int Padding=32776,MaxRoadCurves=32;
  internal bool Known;
  internal int MinX,MaxX,MinZ,MaxZ;

  internal static LocalTransferBounds FromRoad(RoadData road){
   // This is the dedicated NativeAnchor branch for both boarding and
   // alighting. A general spatial-anchor query can choose a different road.
   if(road.m_type==null || (int)road.m_type.m_type!=0 || road.m_walkSegmentA==null || road.m_walkSegmentB==null ||
      !Object.ReferenceEquals(road.m_walkSegmentA.m_road,road) || !Object.ReferenceEquals(road.m_walkSegmentB.m_road,road) ||
      road.m_segments==null || road.m_segments.Length==0 || road.m_segments.Length>MaxRoadCurves)
    return new LocalTransferBounds();
   var result=new LocalTransferBounds{MinX=int.MaxValue,MinZ=int.MaxValue,MaxX=int.MinValue,MaxZ=int.MinValue};
   foreach(var curve in road.m_segments){
    if(curve==null)return new LocalTransferBounds();
    result.Include(curve.m_v1);result.Include(curve.m_v2);result.Include(curve.m_v3);result.Include(curve.m_v4);
   }
   if(result.MinX<int.MinValue+Padding || result.MinZ<int.MinValue+Padding ||
      result.MaxX>int.MaxValue-Padding || result.MaxZ>int.MaxValue-Padding)return new LocalTransferBounds();
   // The four stock 30-bit Bézier weights are nonnegative and lose less
   // than four units together. Eight coordinate units cover their maximum
   // rounding error. A signed Int32 lane product >> 16 adds at most 32768.
   result.MinX-=Padding;result.MinZ-=Padding;result.MaxX+=Padding;result.MaxZ+=Padding;result.Known=true;
   return result;
  }

  void Include(FixedVector3D point){
   MinX=Math.Min(MinX,point.x);MaxX=Math.Max(MaxX,point.x);
   MinZ=Math.Min(MinZ,point.z);MaxZ=Math.Max(MaxZ,point.z);
  }

  internal bool Outside(LocalTransferBounds to,int radius){
   if(!Known || !to.Known || radius<0)return false;
   long dx=Math.Max(0L,Math.Max((long)MinX-to.MaxX,(long)to.MinX-MaxX));
   long dz=Math.Max(0L,Math.Max((long)MinZ-to.MaxZ,(long)to.MinZ-MaxZ));
   // Each difference may exceed Int32.MaxValue. Once both axes are
   // bounded by radius, twice radius squared still fits in signed Int64.
   if(dx>radius || dz>radius)return true;
   long margin=(long)radius+1;
   return dx*dx+dz*dz>=margin*margin;
  }
 }

 internal sealed class LocalTransferCursor {
  readonly List<LocalTransferPoint> points;
  readonly int maxCatchment;
  readonly Dictionary<long,List<int>> grid=new Dictionary<long,List<int>>();
  readonly List<int> unindexed=new List<int>();
  readonly int[] seen;
  int indexed,source=-1,left,right,near,far,x,z,entry,fallback;
  bool useGrid,sourceStarted;
  internal float LoadingFraction{get{return (float)Math.Max(0,source)/Math.Max(1,points.Count);}}
  internal int BoundedPairs{get;private set;}
  internal int UnboundedPairs{get;private set;}

  internal LocalTransferCursor(List<LocalTransferPoint> points,int maxCatchment){
   this.points=points;this.maxCatchment=maxCatchment;seen=new int[points.Count];
  }

  static long Cell(int x,int z){return ((long)x<<32)|(uint)z;}

  void IndexTarget(int id){
   var point=points[id];if(point.Board.Count==0)return;
   int l,r,n,f;
   if(!point.CellRange(out l,out r,out n,out f)){unindexed.Add(id);return;}
   for(int xi=l;xi<=r;xi++)for(int zi=n;zi<=f;zi++){
    long key=Cell(xi,zi);List<int> list;
    if(!grid.TryGetValue(key,out list)){list=new List<int>();grid.Add(key,list);}
    list.Add(id);
   }
  }

  // True means a bounded unit of layout work advanced. A non-null pair is
  // physical and directed; its occurrence cross-product can span frames.
  internal bool Step(out LocalTransferPair pair){
   pair=null;
   if(indexed<points.Count){IndexTarget(indexed++);return true;}
   if(!sourceStarted){
    if(++source>=points.Count)return false;
    var origin=points[source];if(origin.Alight.Count==0)return true;
    sourceStarted=true;entry=fallback=0;
    useGrid=origin.CellRange(out left,out right,out near,out far);
    x=left;z=near;
    return true;
   }
   int next=-1;
   if(useGrid && x<=right){
    List<int> cell;if(grid.TryGetValue(Cell(x,z),out cell) && entry<cell.Count)next=cell[entry++];
    else{entry=0;if(z<far)z++;else{z=near;x++;}}
   }else if(useGrid && fallback<unindexed.Count)next=unindexed[fallback++];
   else if(!useGrid && fallback<points.Count)next=fallback++;
   else{sourceStarted=false;return true;}
   if(next<0 || seen[next]==source+1)return true;
   seen[next]=source+1;
   var from=points[source];var to=points[next];
   if(to.Board.Count==0 || !from.Covers(to,maxCatchment))return true;
   if(next==source && from.Alight.Count==1 && to.Board.Count==1 &&
      Object.ReferenceEquals(from.Alight[0],to.Board[0]))return true;
   if(from.Bounds.Known && to.Bounds.Known)BoundedPairs++;else UnboundedPairs++;
   pair=new LocalTransferPair(from,to);return true;
  }
 }
}
