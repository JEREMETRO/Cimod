using System;
using System.Collections;
using S = PathManager.Segment;
using A = PathManager.PathFindAction;

public static partial class CIM2ArrivalMargin {
 // Each invocation owns every label and heap entry. Graph fields are read only.
 sealed class SearchLabel {
  public S Node; public SearchLabel Next,Peer; public object FirstGroup;
  public ulong Cost,Estimate,Length,Tie,Preference,Walking; public long Time; public int Groups,Position=-1; public bool Settled,Obsolete;
  public ulong TimedVisitedLow,TimedVisitedHigh;
  public int TimedDepth,TimedMinimumDepth;
  public int TimedBoardings;
  public long TimedRideTicks,TimedWalkTicks;
 }
 // Request-private reference keys with compact integer buckets. Unlike a
 // general Hashtable, this table needs neither boxing nor deletion markers.
 sealed class SearchLabelMap {
  int[] Slots=new int[512],UsedSlots=new int[256];
  public SearchLabel[] Entries=new SearchLabel[256];public int Count;
  int Slot(S node){
   // The game's Mono can return aligned identity hashes. Mix their high bits
   // before the power-of-two bucket mask; key equality and entry order stay
   // reference-based and independent of the bucket layout.
   uint hash=unchecked((uint)node.GetHashCode());
   unchecked{hash^=hash>>16;hash*=0x7feb352dU;hash^=hash>>15;hash*=0x846ca68bU;hash^=hash>>16;}
   int mask=Slots.Length-1,slot=(int)(hash&(uint)mask);
   while(Slots[slot]!=0 && !Object.ReferenceEquals(Entries[Slots[slot]-1].Node,node))slot=(slot+1)&mask;return slot;}
  public int Find(S node){return Slots[Slot(node)]-1;}
  public SearchLabel this[S node]{
   get{int index=Slots[Slot(node)];return index==0?null:Entries[index-1];}
   set{
    int slot=Slot(node),index=Slots[slot];if(index!=0){Entries[index-1]=value;return;}
    if(Count*2>=Slots.Length){Slots=new int[Slots.Length*2];for(int i=0;i<Count;i++){int target=Slot(Entries[i].Node);Slots[target]=i+1;UsedSlots[i]=target;}slot=Slot(node);}
    if(Count==Entries.Length){var more=new SearchLabel[Entries.Length*2];Array.Copy(Entries,more,Count);Entries=more;var used=new int[Entries.Length];Array.Copy(UsedSlots,used,Count);UsedSlots=used;}
    Entries[Count]=value;UsedSlots[Count]=slot;Slots[slot]=++Count;
   }
  }
  public void Clear(){for(int i=0;i<Count;i++){Slots[UsedSlots[i]]=0;Entries[i]=null;}Count=0;}
 }
 sealed class SearchHeap {
  SearchLabel[] Items=new SearchLabel[256]; public int Count;
  public SearchLabel First {get{return Count==0?null:Items[0];}}
  public void Clear(){Array.Clear(Items,0,Count);Count=0;}
  static bool Before(SearchLabel a,SearchLabel b) {
   ulong ak=SearchAdd(a.Cost,a.Estimate),bk=SearchAdd(b.Cost,b.Estimate);
   return ak<bk || (ak==bk && (a.Time<b.Time || (a.Time==b.Time && (a.Tie<b.Tie || (a.Tie==b.Tie && a.Groups<b.Groups)))));
  }
  void Put(int i,SearchLabel v){Items[i]=v;v.Position=i;}
  public void Update(SearchLabel value) {
   int i=value.Position;
   if(i<0){if(Count==Items.Length){var more=new SearchLabel[Items.Length*2];Array.Copy(Items,more,Count);Items=more;}i=Count++;}
   while(i>0){int p=(i-1)/2;if(!Before(value,Items[p]))break;Put(i,Items[p]);i=p;}
   Put(i,value);
  }
  public SearchLabel Pop() {
   var result=Items[0];var last=Items[--Count];Items[Count]=null;result.Position=-1;
   if(Count>0){int i=0;while(i*2+1<Count){int c=i*2+1;if(c+1<Count && Before(Items[c+1],Items[c]))c++;if(!Before(Items[c],last))break;Put(i,Items[c]);i=c;}Put(i,last);}
   return result;
  }
 }
 static ulong SearchAdd(ulong a,ulong b){return a>ulong.MaxValue-b?ulong.MaxValue:a+b;}
 static ulong SearchMultiply(ulong a,ulong b){
  if(a<=uint.MaxValue && b<=uint.MaxValue)return a*b;
  return a!=0 && b>ulong.MaxValue/a?ulong.MaxValue:a*b;
 }
 static ulong SearchWeight(A action,S node,ulong length) {
  ulong quality=(ulong)ReadQuality(action,node)*action.m_qualityPenalty,cost=(ulong)node.m_cost*action.m_costPenalty;
  // Ordinary fares/quality and segment times fit two 32-bit factors. Their
  // product fits ulong exactly, avoiding divisions used only to guard overflow.
  if(length<=uint.MaxValue && quality<=uint.MaxValue-1024UL && cost<=uint.MaxValue-1024UL-quality)
   return (length*(1024UL+quality+cost))>>10;
  ulong remainder=(quality&1023)+(cost&1023),whole=1+(quality>>10)+(cost>>10)+(remainder>>10);
  remainder&=1023;
  // Divide the weight first, retaining the exact remainder. Intermediate
  // 65-bit sums/products must not wrap or saturate before the final >>10.
  ulong fraction=SearchAdd(SearchMultiply(length>>10,remainder),((length&1023)*remainder)>>10);
  return SearchAdd(SearchMultiply(length,whole),fraction);
 }
 public static int RequestStartOffset(A action,S node) {
  bool found=false;int selected=0;ulong best=ulong.MaxValue;
  if(action.m_startSegments!=null)foreach(var item in action.m_startSegments)if(item.m_segment==node){
   ulong walk=item.m_offset<0?(ulong)(-(long)item.m_offset-1):0;
   if(!found || walk<best){found=true;best=walk;selected=item.m_offset;}
  }
  return selected;
 }
 static ulong SearchIdentity(S node) {
  var t=node as TransportPathSegment;
  return t==null || t.m_line==null?0:((ulong)t.m_line.m_objectID<<32)|(uint)t.m_stopIndex;
 }
 static ulong SearchTie(ulong seed,S node) {
  unchecked {ulong x=seed^SearchIdentity(node);x^=x>>30;x*=0xbf58476d1ce4e5b9UL;x^=x>>27;x*=0x94d049bb133111ebUL;return x^(x>>31);}
 }
 // The installer mirrors the independently verified Stage component in this literal.
 public static bool RoutingOptimizationEnabled(){return false;}
 public static A MixPassengerSeed(A action,CitizenData owner){
  if(!RoutingOptimizationEnabled() || action==null || owner==null)return action;
  CIM2WalkTiming.BindAccessEndpoints(action,owner.m_sourceLocation,owner.m_targetLocation,owner.m_citizenID,1337UL);
  action.CIM2_TransitTaste=owner.m_citizenID==0?0:1+(int)(SearchTie((uint)owner.m_citizenID,null)%3);
  unchecked {
   ulong identity=(ulong)(uint)owner.m_citizenID<<32;
   if(owner.m_sourceLocation!=null)identity^=(ulong)owner.m_sourceLocation.m_objectID*6364136223846793005UL;
   if(owner.m_targetLocation!=null)identity^=(ulong)owner.m_targetLocation.m_objectID*1442695040888963407UL;
   if(owner.m_gameState!=null)identity^=(ulong)owner.m_gameState.m_simulationTime.Ticks;
   action.m_randomSeed=SearchTie(action.m_randomSeed^identity,null);
  }
  BindCandidateCapture(action,owner);
  return action;
 }
 static void SearchRelax(Hashtable labels,SearchHeap heap,A action,S node,SearchLabel next,
                         ulong cost,ulong length,int groups,object first,int maximum) {
  if(maximum>0 && groups>maximum)return;
  var head=labels[node] as SearchLabel;var value=head;
  if(maximum>0)for(var p=head;p!=null;p=p.Peer)
   if(p.FirstGroup==first && p.Groups<=groups && p.Cost<=cost && (p.Groups<groups || p.Cost<cost))return;
  while(value!=null && (value.Groups!=groups || (maximum>0 && value.FirstGroup!=first)))value=value.Peer;
  if(value==null){value=new SearchLabel();value.Node=node;value.Groups=groups;value.FirstGroup=first;value.Peer=head;value.Tie=SearchTie(action.m_randomSeed,node);labels[node]=value;}
  else if(value.Settled || cost>value.Cost || (cost==value.Cost && (next==null || value.Next==null || next.Tie>=value.Next.Tie)))return;
  value.Cost=cost;value.Length=length;value.Next=next;heap.Update(value);
 }
 // Patched with the user's actual max_lines literal; not a second configuration.
 public static int CorrectedMaxLines(){return 0;}
 public static void SearchCorrected(A action,Exclusion bans,int maximum) {
  action.m_result=null;action.m_length=0;
  if(action.m_startSegments==null || action.m_endSegments==null)return;
  bool physical=TimedRequest(action);object walkHandle=null;
  if(physical){
   var state=RequestState(action);var job=action.CIM2_TransitJob as TransitJob;
   walkHandle=job==null?CIM2WalkTiming.GameWalkHandle(state):job.WalkHandle;
   if(PlanningStationStatus(job,walkHandle,state)!=1)return;
  }
  var origins=new Hashtable();var labels=new Hashtable();var heap=new SearchHeap();
  foreach(var item in action.m_startSegments) {
   if(item.m_segment==null || !Allowed(bans,null,item.m_segment) || !SegmentAllowed(action,item.m_segment))continue;
   // Passenger entrance encoding: -1 - twice the walk. Never read node scratch.
   ulong walk=item.m_offset<0?(ulong)(-(long)item.m_offset-1):0;
   if(!origins.ContainsKey(item.m_segment) || walk<(ulong)origins[item.m_segment])origins[item.m_segment]=walk;
  }
  foreach(var item in action.m_endSegments) {
   S node=item.m_segment;
   if(node==null || item.m_offset<0 || !Allowed(bans,node,null) || !SegmentAllowed(action,node) || (node.m_typeMask & action.m_requiredMask)!=action.m_requiredMask)continue;
   ulong ride=node.m_length,walk=(ulong)item.m_offset;
   ulong cost=SearchAdd(SearchWeight(action,node,ride+32768),walk);
   object group=node.m_groupObject;
   SearchRelax(labels,heap,action,node,null,cost,ride+walk,maximum==0?0:(group==null?0:1),group,maximum);
  }
  SearchLabel best=null;ulong bestCost=ulong.MaxValue,bestWalk=0;
  while(heap.Count!=0) {
   var current=heap.Pop();current.Settled=true;
   if(current.Cost>bestCost)break;
   if(CheckCancelled(action))return;
   S node=current.Node;
   if(origins.ContainsKey(node)) {
    ulong walk=(ulong)origins[node],cost=SearchAdd(current.Cost,walk);
    if(best==null || cost<bestCost || (cost==bestCost && current.Tie<best.Tie)){best=current;bestCost=cost;bestWalk=walk;}
   }
   var predecessors=physical?CIM2WalkTiming.PlanningLinks(walkHandle,node,true):node.m_connectedFrom;
   if(predecessors==null)continue;
   int walkRow=physical?PlanningStationRow(action,walkHandle,node):-1;
   for(int i=0;i<predecessors.Length;i++) {
    S from=predecessors[i];
    if(from==null || (from.m_typeMask & action.m_requiredMask)!=action.m_requiredMask || !SegmentAllowed(action,from) || !Allowed(bans,from,node))continue;
    // Connection walk has its own unweighted cost; fare/quality concern riding.
    uint walk=physical?PlanningStationEdge(action,walkHandle,walkRow,i,true):node.GetConnectionLengthFrom(i);if(walk==uint.MaxValue)continue;ulong ride=from.m_length;
    ulong increment=SearchAdd(SearchWeight(action,from,ride+32768),walk);
    if(from.m_groupObject!=node.m_groupObject)increment=SearchAdd(increment,action.m_groupPenalty);
    object first=from.m_groupObject==null?current.FirstGroup:from.m_groupObject;
    int groups=maximum==0?0:current.Groups+(from.m_groupObject!=null && from.m_groupObject!=current.FirstGroup?1:0);
    SearchRelax(labels,heap,action,from,current,SearchAdd(current.Cost,increment),SearchAdd(current.Length,ride+walk),groups,first,maximum);
   }
  }
  if(best==null)return;
  int count=0;for(var p=best;p!=null;p=p.Next)count++;
  var path=new S[count];int index=0;for(var p=best;p!=null;p=p.Next)path[index++]=p.Node;
  ulong length=SearchAdd(best.Length,bestWalk);
  action.m_length=length>uint.MaxValue?uint.MaxValue:(uint)length;action.m_result=path;
 }
}
