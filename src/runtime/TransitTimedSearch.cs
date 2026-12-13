using System;
using System.Collections;
using S=PathManager.Segment;
using A=PathManager.PathFindAction;

public static partial class CIM2ArrivalMargin {
 public const int MaxTimedLabels=16384,MaxTimedPops=8192,MaxTimedLabelsPerNode=8,TimedSlicePops=256,MaxTimedCandidates=256;
 public const int TimedGuidanceThreshold=8;
 sealed class TimedSearchWork {
  public A Action;public GameState State;public Exclusion Bans;public int Maximum,Gap,Buffer,Allocated,Pops,BestEgress;
  public long Origin,BestArrival=long.MaxValue;public ulong BestCost=ulong.MaxValue;
  public int ProxyFrame,ProxyCitizenSpeed;public ulong ProxyScale,ProxyDivisor,ProxyLimit;
  public SearchLabelMap Labels;public Hashtable Timing,Ends,Origins;public SearchHeap Heap;public SearchLabel Best;
  public SearchLabelMap Potentials;public SearchHeap PotentialHeap;public int PotentialPops;public ulong PotentialFloor;public bool PotentialStarted,PotentialFinished,PotentialLimited,PotentialOmitted;
  public TransitTopology Topology;public IndexedReverse Reverse;public TopologyBuild TopologyBuild;public int PotentialBuildPops;
  public SearchLabel UnknownTerminal;public ulong UnknownCost=ulong.MaxValue;public int UnknownEgress;
  public ArrayList Candidates=new ArrayList();public bool Finished,Cancelled,ProxyMonotone,FastWalkProxy;
  public ArrayList LabelStorage=new ArrayList();public int UsedLabels;
  public Hashtable PathAncestors;public SearchLabel PathAncestorTip;
 }
 static readonly object TimedPoolGate=new object();static readonly Queue TimedWorkPool=new Queue();
 static TimedSearchWork RentTimedWork(){lock(TimedPoolGate){return TimedWorkPool.Count==0?new TimedSearchWork():(TimedSearchWork)TimedWorkPool.Dequeue();}}
 static SearchLabel NewTimedLabel(TimedSearchWork work){
  SearchLabel label;if(work.UsedLabels<work.LabelStorage.Count)label=(SearchLabel)work.LabelStorage[work.UsedLabels];
  else {label=new SearchLabel();work.LabelStorage.Add(label);}work.UsedLabels++;return label;
 }
 // An already discovered segment can be on an unrelated branch. Two bit
 // masks decide when an exact reference walk is needed, never membership.
 static ulong TimedLowBit(ulong hash){return 1UL<<(int)(hash&63UL);}
 static ulong TimedHighBit(ulong hash){return 1UL<<(int)((hash>>6)&63UL);}
 static void SetTimedMembership(SearchLabel label,SearchLabel previous,ulong hash){
  label.TimedVisitedLow=TimedLowBit(hash)|(previous==null?0:previous.TimedVisitedLow);
  label.TimedVisitedHigh=TimedHighBit(hash)|(previous==null?0:previous.TimedVisitedHigh);
  label.TimedDepth=previous==null?1:previous.TimedDepth+1;
 }
 static Hashtable IndexTimedPath(TimedSearchWork work,SearchLabel previous){
  // Retain the common ancestor suffix and replace only the divergent labels.
  var members=work.PathAncestors??(work.PathAncestors=new Hashtable());
  var old=work.PathAncestorTip;var next=previous;
  while(old!=null && old.TimedDepth>next.TimedDepth)old=old.Next;
  int depth=old==null?0:old.TimedDepth;
  while(next!=null && next.TimedDepth>depth)next=next.Next;
  while(old!=next){old=old.Next;next=next.Next;}
  for(var p=work.PathAncestorTip;p!=old;p=p.Next)members.Remove(p.Node);
  for(var p=previous;p!=old;p=p.Next)members.Add(p.Node,p.Node);
  work.PathAncestorTip=previous;
  return members;
 }
 static bool TimedPathContains(TimedSearchWork work,SearchLabel previous,S node,ulong hash,int minimumDepth){
  if(previous==null || previous.TimedDepth<minimumDepth || (previous.TimedVisitedLow&TimedLowBit(hash))==0 || (previous.TimedVisitedHigh&TimedHighBit(hash))==0)return false;
  if(previous.TimedDepth-minimumDepth>=32)return IndexTimedPath(work,previous).ContainsKey(node);
  for(;previous!=null && previous.TimedDepth>=minimumDepth;previous=previous.Next)if(Object.ReferenceEquals(previous.Node,node))return true;
  return false;
 }
 static bool TimedPrefixSubset(TimedSearchWork work,SearchLabel left,SearchLabel right){
  if(left==right || left==null)return true;
  if(right==null || left.TimedDepth>right.TimedDepth || (left.TimedVisitedLow&~right.TimedVisitedLow)!=0 ||
     (left.TimedVisitedHigh&~right.TimedVisitedHigh)!=0)return false;
  var aligned=right;
  while(aligned.TimedDepth>left.TimedDepth)aligned=aligned.Next;
  if(left==aligned)return true;
  var members=IndexTimedPath(work,right);
  for(;left!=aligned;left=left.Next,aligned=aligned.Next)if(!members.ContainsKey(left.Node))return false;
  return true;
 }
 static void ReturnTimedWork(TimedSearchWork work){
  if(work==null)return;
  ReleaseTopologyBuild(work);
  if(work.Heap!=null)work.Heap.Clear();if(work.PotentialHeap!=null)work.PotentialHeap.Clear();
  if(work.Labels!=null)work.Labels.Clear();if(work.Potentials!=null)work.Potentials.Clear();if(work.Timing!=null)work.Timing.Clear();
  if(work.Ends!=null)work.Ends.Clear();if(work.Origins!=null)work.Origins.Clear();work.Candidates.Clear();
  if(work.PathAncestors!=null)work.PathAncestors.Clear();work.PathAncestorTip=null;
  for(int i=0;i<work.UsedLabels;i++){
   var label=(SearchLabel)work.LabelStorage[i];label.Node=null;label.Next=null;label.Peer=null;label.FirstGroup=null;
   label.Cost=label.Estimate=label.Length=label.Tie=label.Preference=label.Walking=0;label.Time=0;label.Groups=0;label.Position=-1;label.Settled=label.Obsolete=false;
   label.TimedVisitedLow=label.TimedVisitedHigh=0;
   label.TimedDepth=label.TimedMinimumDepth=0;
  }
  work.Action=null;work.State=null;work.Bans=null;work.Best=work.UnknownTerminal=null;
  work.Topology=null;work.PotentialBuildPops=0;if(work.Reverse!=null)work.Reverse.Count=work.Reverse.Discovered=0;
  work.Maximum=work.Gap=work.Buffer=work.Allocated=work.Pops=work.BestEgress=work.UnknownEgress=work.PotentialPops=work.UsedLabels=0;
  work.Origin=0;work.BestArrival=long.MaxValue;work.BestCost=work.UnknownCost=ulong.MaxValue;work.PotentialFloor=0;
  work.Finished=work.Cancelled=work.PotentialStarted=work.PotentialFinished=work.PotentialLimited=work.PotentialOmitted=false;
  if(work.LabelStorage.Count<=32768)lock(TimedPoolGate){if(TimedWorkPool.Count<4)TimedWorkPool.Enqueue(work);}
 }
 static void DropTimedWork(TransitJob job){var work=job.TimedWork as TimedSearchWork;job.TimedWork=null;ReturnTimedWork(work);}
 public static bool TimedRequest(A action){
  if(action.m_startSegments==null || action.m_endSegments==null || action.m_startSegments.Length==0 || action.m_endSegments.Length==0)return false;
  foreach(var item in action.m_startSegments){var t=item.m_segment as TransportPathSegment;if(t==null || item.m_offset>=0 || t.m_line==null || t.m_line.m_stops==null)return false;}
  foreach(var item in action.m_endSegments)if(!(item.m_segment is TransportPathSegment) || item.m_offset<0)return false;
  return true;
 }
 sealed class TimedCandidate {public SearchLabel Label;public int Egress;public ulong Cost,ChoicePreference;public long Arrival;}
 static ulong TimedChoicePreference(SearchLabel label,uint groupPenalty){
  // Score still includes the configured transfer penalty. Pareto comparison
  // treats transfers separately, so it must compare fare/quality without
  // charging that same transfer a second time in the preference dimension.
  if(label.Groups<1 || label.Preference==ulong.MaxValue)return ulong.MaxValue;
  ulong transfers=(ulong)(label.Groups-1)*groupPenalty;
  return label.Preference<transfers?ulong.MaxValue:label.Preference-transfers;
 }
 static ulong CandidateBound(ulong score){return SearchAdd(score,score/5);}
 static bool SameTimedPath(SearchLabel a,SearchLabel b){while(a!=null && b!=null){if(a.Node!=b.Node)return false;a=a.Next;b=b.Next;}return a==null && b==null;}
 static SearchLabel SelectTimed(ArrayList candidates,long origin,ulong score,out int egress){
  egress=0;long fastest=long.MaxValue;ulong bound=CandidateBound(score);
  for(int i=0;i<candidates.Count;i++){var c=(TimedCandidate)candidates[i];if(c.Cost<=bound)fastest=Math.Min(fastest,c.Arrival-origin);}
  double sigma=Math.Max(1.0,fastest*.10),scoreDivisor=Math.Max(1.0,score);
  SearchLabel best=null;double bestRace=double.MaxValue;
  for(int i=0;i<candidates.Count;i++){
   var c=(TimedCandidate)candidates[i];
   long duration=c.Arrival-origin;
   if(c.Cost>bound || (fastest>0 && duration>=fastest+fastest/5 && duration!=fastest))continue;
   bool dominated=false;ulong walking=SearchAdd(c.Label.Walking,(ulong)c.Egress);
   for(int j=0;j<candidates.Count;j++){
    var p=(TimedCandidate)candidates[j];if(p==c || p.Cost>bound || p.Arrival>c.Arrival || p.Label.Groups>c.Label.Groups ||
       p.ChoicePreference==ulong.MaxValue || c.ChoicePreference==ulong.MaxValue || p.ChoicePreference>c.ChoicePreference)continue;
    ulong otherWalking=SearchAdd(p.Label.Walking,(ulong)p.Egress);
    if(otherWalking<=walking && (p.Label.Groups<c.Label.Groups || otherWalking+20480<walking)){dominated=true;break;}
   }
   if(dominated)continue;
   double z=(duration-fastest)/sigma;
   double weight=Math.Exp(-.5*z*z)/(1.0+5.0*((double)(c.Cost-score)/scoreDivisor));
   ulong lottery=SearchTie(c.Label.Tie^0xd1b54a32d192ed03UL,null);
   double uniform=((double)(uint)(lottery>>32)+.5)/4294967296.0;
   double race=-Math.Log(uniform)/weight;
   if(best==null || race<bestRace){best=c.Label;egress=c.Egress;bestRace=race;}
  }
  return best;
 }
 // Convert elapsed game ticks to the same twice-walking-distance units as
 // access/transfer costs. Preferences apply to riding, never to waiting/walking.
 static ulong TimedProxy(long ticks,GameState state){
  if(ticks<=0)return 0;
  if(state==null || state.m_frameTimeSpan<=0 || state.m_citizenSpeed<=0)return ulong.MaxValue;
  ulong speed=(ulong)(512L*state.m_citizenSpeed/100),divisor=8UL*(uint)state.m_frameTimeSpan,value=(ulong)ticks;
  ulong whole=SearchMultiply(value/divisor,speed),rest=value%divisor;
  // Normal frame/speed values fit exactly. Preserve a conservative saturation
  // for deliberately extreme frame/speed combinations rather than wrap.
  ulong fraction=rest!=0 && speed>ulong.MaxValue/rest?ulong.MaxValue:(rest*speed)/divisor;
  return SearchAdd(whole,fraction);
 }
 static ulong TimedPreference(A action,S node,long duration,GameState state){
  ulong length=TimedProxy(duration,state);return length==ulong.MaxValue?ulong.MaxValue:SearchWeight(action,node,length)-length;
 }
 static ulong TimedWorkProxy(TimedSearchWork work,long ticks){
  if(ticks<=0)return 0;
  if(work.ProxyMonotone && work.State.m_frameTimeSpan==work.ProxyFrame && work.State.m_citizenSpeed==work.ProxyCitizenSpeed && (ulong)ticks<=work.ProxyLimit)
   return (ulong)ticks*work.ProxyScale/work.ProxyDivisor;
  return TimedProxy(ticks,work.State);
 }
 static ulong TimedWorkPreference(TimedSearchWork work,S node,long ticks){ulong value=TimedWorkProxy(work,ticks);return value==ulong.MaxValue?ulong.MaxValue:SearchWeight(work.Action,node,value)-value;}
 static ulong TimedWalkCost(TimedSearchWork work,uint connection){
  // Under normal frame/speed values, converting a walk to ticks and back
  // exactly returns twice its integer half-distance, including odd lengths.
  return work.FastWalkProxy && work.State.m_frameTimeSpan==work.ProxyFrame && work.State.m_citizenSpeed==work.ProxyCitizenSpeed?(connection&0xfffffffeU):TimedWorkProxy(work,TimingWalk(connection/2,work.State));
 }
 public static ulong TimedPathScore(A action,int gap,int buffer,out long arrival){
  var state=RequestState(action);ulong preference;
  return ScoreTimedPath(action,action.m_result,state,state==null?0:state.m_simulationTime.Ticks,gap,buffer,out arrival,out preference);
 }
 static ulong ScoreTimedPath(A action,S[] path,GameState state,long origin,int gap,int buffer,out long arrival,out ulong preference){
  arrival=-1;preference=0;if(path==null || path.Length==0 || state==null)return ulong.MaxValue;
  long time=origin;
  int offset=RequestStartOffset(action,path[0]);
  if(offset<0 && !TimingAdd(ref time,TimingWalk((-(long)offset-1)/2,state)))return ulong.MaxValue;
  TransportPathSegment previous=null;
  for(int i=0;i<path.Length;i++){
   var node=path[i] as TransportPathSegment;if(node==null || !TimingReady(node.m_line,node.m_stopIndex))return ulong.MaxValue;
   bool continuing=previous!=null && previous.m_line==node.m_line && previous.m_stopIndex+1==node.m_stopIndex;
   if(previous!=null){
    bool linked=false;long walk=0;
    if(node.m_connectedFrom!=null)for(int j=0;j<node.m_connectedFrom.Length;j++)if(node.m_connectedFrom[j]==previous){linked=true;walk=node.GetConnectionLengthFrom(j)/2;break;}
    if(!linked || !TimingAdd(ref time,TimingWalk(walk,state)))return ulong.MaxValue;
    if(previous.m_groupObject!=node.m_groupObject)preference=SearchAdd(preference,action.m_groupPenalty);
   }
   if(!continuing){long board=BoardFor(action,node.m_line,node.m_stopIndex,time,gap,buffer);if(board<0)return ulong.MaxValue;time=board;}
   int next=node.m_stopIndex+1;if(!TimingReady(node.m_line,next))return ulong.MaxValue;
   long duration=node.m_line.m_stops[next].m_timeOffset-node.m_line.m_stops[node.m_stopIndex].m_timeOffset;
   if(!TimingAdd(ref time,duration))return ulong.MaxValue;
   preference=SearchAdd(preference,TimedPreference(action,node,duration,state));previous=node;
  }
  long egress=long.MaxValue;
  if(action.m_endSegments!=null)foreach(var item in action.m_endSegments)
   if(item.m_segment==path[path.Length-1] && item.m_offset>=0)egress=Math.Min(egress,item.m_offset/2);
  if(egress==long.MaxValue || !TimingAdd(ref time,TimingWalk(egress,state)))return ulong.MaxValue;
  arrival=time;return SearchAdd(TimedProxy(time-origin,state),preference);
 }
 static bool BetterTimedCandidate(TimedCandidate a,TimedCandidate b){
  return a.Cost<b.Cost || (a.Cost==b.Cost && (a.Arrival<b.Arrival || (a.Arrival==b.Arrival && a.Label.Tie<b.Label.Tie)));
 }
 static void AddTimedCandidate(TimedSearchWork work,SearchLabel label,int egress,long arrival,ulong score){
  bool betterGeometry=work.Best!=null && SameTimedPath(work.Best,label) &&
   (SearchAdd(label.Walking,(ulong)egress)<SearchAdd(work.Best.Walking,(ulong)work.BestEgress) ||
    (SearchAdd(label.Walking,(ulong)egress)==SearchAdd(work.Best.Walking,(ulong)work.BestEgress) && SearchAdd(label.Length,(ulong)egress)<SearchAdd(work.Best.Length,(ulong)work.BestEgress)));
  if(work.Best==null || score<work.BestCost || (score==work.BestCost && (arrival<work.BestArrival || (arrival==work.BestArrival && (label.Tie<work.Best.Tie || betterGeometry))))){
   work.Best=label;work.BestCost=score;work.BestEgress=egress;work.BestArrival=arrival;
  }
  ulong bound=CandidateBound(work.BestCost);
  for(int i=work.Candidates.Count-1;i>=0;i--)if(((TimedCandidate)work.Candidates[i]).Cost>bound)work.Candidates.RemoveAt(i);
  if(score>bound)return;
  var value=new TimedCandidate();value.Label=label;value.Egress=egress;value.Arrival=arrival;value.Cost=score;
  value.ChoicePreference=TimedChoicePreference(label,work.Action==null?0:work.Action.m_groupPenalty);
  for(int i=0;i<work.Candidates.Count;i++){
   var existing=(TimedCandidate)work.Candidates[i];if(!SameTimedPath(existing.Label,label))continue;
   if(BetterTimedCandidate(value,existing) || (value.Cost==existing.Cost && value.Arrival==existing.Arrival &&
      (SearchAdd(label.Walking,(ulong)egress)<SearchAdd(existing.Label.Walking,(ulong)existing.Egress) ||
       (SearchAdd(label.Walking,(ulong)egress)==SearchAdd(existing.Label.Walking,(ulong)existing.Egress) && SearchAdd(label.Length,(ulong)egress)<SearchAdd(existing.Label.Length,(ulong)existing.Egress)))))work.Candidates[i]=value;
   return;
  }
  if(work.Candidates.Count<MaxTimedCandidates){work.Candidates.Add(value);return;}
  // Independent hash reservoir at the hard bound: a large group of slightly
  // slower eligible options must not be displaced solely by route count.
  int worst=0;for(int i=1;i<work.Candidates.Count;i++)if(((TimedCandidate)work.Candidates[i]).Label.Tie>((TimedCandidate)work.Candidates[worst]).Label.Tie)worst=i;
  if(value.Label.Tie<((TimedCandidate)work.Candidates[worst]).Label.Tie)work.Candidates[worst]=value;
 }
 // The relaxed reverse tree can supply a real incumbent before a full-city
 // scan. Validate every directed edge and full timetable suffix first.
 static bool SeedTimedIncumbent(TimedSearchWork work,SearchLabel reverse){
  int count=0;for(var p=reverse;p!=null;p=p.Next){if(++count>MaxTimedPops)return false;}
  var path=new S[count];int position=0;for(var p=reverse;p!=null;p=p.Next)path[position++]=p.Node;
  return SeedTimedPath(work,path);
 }
 static bool SeedTimedPath(TimedSearchWork work,S[] path){
  var action=work.Action;int offset=(int)work.Origins[path[0]];
  ulong access=offset<0?(ulong)(-(long)offset-1):0,length=access,walking=access,preference=0;
  long time=work.Origin;if(!TimingAdd(ref time,TimingWalk((long)(access/2),work.State)))return false;
  int groups=1;SearchLabel previous=null;var visited=new Hashtable();
  foreach(S segment in path){
   var node=segment as TransportPathSegment;
   if(node==null || node.m_line==null || !node.m_line.m_active || !node.m_line.m_complete || !SegmentAllowed(action,node) ||
      !Allowed(work.Bans,previous==null?null:previous.Node,node) || (node.m_typeMask&action.m_requiredMask)!=action.m_requiredMask)return false;
   if(visited.ContainsKey(node))return false;visited.Add(node,true);
   bool continuing=false;
   if(previous!=null){
    var from=(TransportPathSegment)previous.Node;bool linked=false;uint connection=0;
    if(from.m_connectedTo!=null)for(int i=0;i<from.m_connectedTo.Length;i++)if(from.m_connectedTo[i]==node){connection=from.GetConnectionLengthTo(i);linked=true;break;}
    if(!linked || !TimingAdd(ref time,TimingWalk(connection/2,work.State)))return false;length=SearchAdd(length,connection);walking=SearchAdd(walking,connection);
    continuing=from.m_line==node.m_line && from.m_stopIndex+1==node.m_stopIndex;
    if(from.m_groupObject!=node.m_groupObject){groups++;preference=SearchAdd(preference,action.m_groupPenalty);}
   }
   if(work.Maximum>0 && groups>work.Maximum)return false;
   var view=TimedLine(work.Timing,node.m_line);int next=node.m_stopIndex+1;
   if(!continuing){long board=TimedBoard(view,node.m_stopIndex,time,work.Gap,work.Buffer);if(board<0)return false;time=board;}
   if(view==null || node.m_stopIndex<0 || next>=view.Ready.Length || !view.Ready[node.m_stopIndex] || !view.Ready[next])return false;
   long duration=view.Offsets[next]-view.Offsets[node.m_stopIndex];if(!TimingAdd(ref time,duration))return false;
   preference=SearchAdd(preference,TimedWorkPreference(work,node,duration));
   length=SearchAdd(length,node.m_length);var label=NewTimedLabel(work);label.Node=node;label.Next=previous;label.Groups=groups;label.Length=length;label.Walking=walking;label.Time=time;
   label.Tie=SearchTie(action.m_randomSeed,node);SetTimedMembership(label,previous,label.Tie);
   unchecked{if(previous!=null)label.Tie^=previous.Tie*6364136223846793005UL+1442695040888963407UL;}previous=label;
  }
  if(!work.Ends.ContainsKey(path[path.Length-1]))return false;
  int egress=(int)work.Ends[path[path.Length-1]];long arrival=time;if(!TimingAdd(ref arrival,TimingWalk(egress/2,work.State)))return false;
  ulong score=SearchAdd(TimedWorkProxy(work,arrival-work.Origin),preference);
  previous.Preference=preference;previous.Cost=score;previous.Time=time;
  AddTimedCandidate(work,previous,egress,arrival,score);
  return score<=CandidateBound(work.BestCost);
 }
 static void TimedRelax(TimedSearchWork work,S node,SearchLabel previous,
                        long time,ulong preference,ulong length,int groups,ulong estimate,ref int allocated){
  var action=work.Action;var labels=work.Labels;var heap=work.Heap;
  if((work.Maximum>0 && groups>work.Maximum) || allocated>=MaxTimedLabels)return;
  ulong cost=SearchAdd(TimedWorkProxy(work,time-work.Origin),preference);
  if(work.Best!=null && SearchAdd(cost,estimate)>CandidateBound(work.BestCost))return;
  int existingIndex=labels.Find(node);var head=existingIndex<0?null:labels.Entries[existingIndex];int count=0;SearchLabel worst=null;
  ulong tie=SearchTie(action.m_randomSeed,node);
  if(head!=null && TimedPathContains(work,previous,node,tie,head.TimedMinimumDepth))return;
  ulong membershipHash=tie;
  unchecked{if(previous!=null)tie^=previous.Tie*6364136223846793005UL+1442695040888963407UL;}
  for(var p=head;p!=null;p=p.Peer){
   if(p.Obsolete)continue;
   // A cheaper history may already have used a segment needed by the suffix.
   // Require the dominating prefix to exclude no additional continuations.
   if(p.Time==time && p.Preference<=preference && p.Groups<=groups){
    bool strictlyBetter=p.Preference<preference || p.Groups<groups;
    if(strictlyBetter?TimedPrefixSubset(work,p.Next,previous):SameTimedPath(p.Next,previous))return;
   }
   count++;if(worst==null || p.Cost>worst.Cost || (p.Cost==worst.Cost && p.Tie>worst.Tie))worst=p;
  }
  for(var p=head;p!=null;p=p.Peer)if(!p.Obsolete && time==p.Time && preference<=p.Preference && groups<=p.Groups &&
      (preference<p.Preference || groups<p.Groups) && TimedPrefixSubset(work,previous,p.Next)){p.Obsolete=true;count--;}
  if(count>=MaxTimedLabelsPerNode){
   if(cost>worst.Cost || (cost==worst.Cost && tie>=worst.Tie))return;
   worst.Obsolete=true;
  }
  var value=NewTimedLabel(work);value.Node=node;value.Next=previous;value.Time=time;value.Preference=preference;value.Length=length;
  SetTimedMembership(value,previous,membershipHash);
  value.TimedMinimumDepth=head==null?value.TimedDepth:Math.Min(head.TimedMinimumDepth,value.TimedDepth);
  value.Groups=groups;value.Cost=cost;value.Estimate=estimate;value.Tie=tie;value.Peer=head;value.Walking=previous==null?length-node.m_length:previous.Walking+(length-previous.Length-node.m_length);if(existingIndex<0)labels[node]=value;else labels.Entries[existingIndex]=value;heap.Update(value);allocated++;
 }
 // An unlearned final alighting offset must not erase terminal reachability.
 // Keep it outside the heap and ETA lottery: it can never prune or beat a
 // fully timed route, and an unknown intermediate ride cannot be traversed.
 static void KeepUnknownTerminal(TimedSearchWork work,TimedLineView view,TransportPathSegment node,SearchLabel previous,long board,ulong preference,ulong length,int groups){
  if(!work.Ends.ContainsKey(node) || (work.Maximum>0 && groups>work.Maximum))return;
  int next=node.m_stopIndex+1;
  if(node.m_stopIndex<0 || next>=view.Stops.Length)return;
  var current=view.Stops[node.m_stopIndex];var destination=view.Stops[next];
  if(current==null || current.m_segment!=node || current.m_pathDirty || destination==null ||
     destination.m_stop==null || !destination.m_stop.CanStopHere() || view.Offsets[next]>0)return;
  int egress=(int)work.Ends[node];
  ulong cost=SearchAdd(SearchAdd(TimedWorkProxy(work,board-work.Origin),preference),SearchAdd(SearchWeight(work.Action,node,node.m_length),(ulong)egress));
  ulong tie=SearchTie(work.Action.m_randomSeed,node);
  var head=previous==null?null:work.Labels[node];
  if(head!=null && TimedPathContains(work,previous,node,tie,head.TimedMinimumDepth))return;
  ulong membershipHash=tie;
  unchecked{if(previous!=null)tie^=previous.Tie*6364136223846793005UL+1442695040888963407UL;}
  if(work.UnknownTerminal!=null && (cost>work.UnknownCost || (cost==work.UnknownCost && tie>=work.UnknownTerminal.Tie)))return;
  var label=NewTimedLabel(work);label.Node=node;label.Next=previous;label.Length=length;label.Groups=groups;label.Tie=tie;
  SetTimedMembership(label,previous,membershipHash);
  work.UnknownTerminal=label;work.UnknownCost=cost;work.UnknownEgress=egress;
 }
 // One bounded time-aware candidate search, including terminal fallback.
 static TimedSearchWork StartTimedSearch(A action,Exclusion bans,int maximum,int gap,int buffer){
  action.m_result=null;action.m_length=0;var state=RequestState(action);
  if(state==null || action.m_startSegments==null || action.m_endSegments==null)return null;
  var work=RentTimedWork();try{long origin=state.m_simulationTime.Ticks;
  var labels=work.Labels??new SearchLabelMap();var heap=work.Heap??new SearchHeap();var timing=work.Timing??new TimedLineMemo();int allocated=0;
  var ends=work.Ends??new Hashtable();
  foreach(var item in action.m_endSegments)if(item.m_segment!=null && item.m_offset>=0)
   if(!ends.ContainsKey(item.m_segment) || item.m_offset<(int)ends[item.m_segment])ends[item.m_segment]=item.m_offset;
  work.Action=action;work.State=state;work.Bans=bans;work.Maximum=maximum;work.Gap=gap;work.Buffer=buffer;
  work.Origin=origin;work.Labels=labels;work.Heap=heap;work.Timing=timing;work.Ends=ends;if(work.Origins==null)work.Origins=new Hashtable();
  work.ProxyFrame=state.m_frameTimeSpan;work.ProxyCitizenSpeed=state.m_citizenSpeed;
  ulong proxySpeed=work.ProxyCitizenSpeed>0?(ulong)(512L*work.ProxyCitizenSpeed/100):0,proxyDivisor=work.ProxyFrame>0?8UL*(uint)work.ProxyFrame:0;
  work.ProxyMonotone=proxySpeed>0 && proxyDivisor>0 && proxyDivisor-1<=ulong.MaxValue/proxySpeed;
  work.ProxyScale=proxySpeed;work.ProxyDivisor=proxyDivisor;
  if(proxySpeed>0 && proxyDivisor>0){ulong a=proxySpeed,b=proxyDivisor;while(b!=0){ulong remainder=a%b;a=b;b=remainder;}work.ProxyScale/=a;work.ProxyDivisor/=a;}
  work.ProxyLimit=work.ProxyScale>0?ulong.MaxValue/work.ProxyScale:0;
  work.FastWalkProxy=proxySpeed>0 && proxySpeed<=proxyDivisor &&
   (long.MaxValue-(long)proxySpeed+1)/(16L*work.ProxyFrame)>=uint.MaxValue/2;
  foreach(var item in action.m_startSegments)if(item.m_segment!=null){
   long access=item.m_offset<0?-(long)item.m_offset-1:0;
   if(!work.Origins.ContainsKey(item.m_segment)){work.Origins[item.m_segment]=item.m_offset;continue;}
   int old=(int)work.Origins[item.m_segment];long oldAccess=old<0?-(long)old-1:0;
   if(access<oldAccess)work.Origins[item.m_segment]=item.m_offset;
  }
  foreach(DictionaryEntry entry in work.Origins){
   var node=entry.Key as TransportPathSegment;int offset=(int)entry.Value;
   if(node==null || node.m_line==null || !node.m_line.m_active || !node.m_line.m_complete || !SegmentAllowed(action,node) || !Allowed(bans,null,node) || (node.m_typeMask&action.m_requiredMask)!=action.m_requiredMask)continue;
   long access=offset<0?-(long)offset-1:0,time=origin;
   if(!TimingAdd(ref time,TimingWalk(access/2,state)))continue;
   var view=TimedLine(timing,node.m_line);long board=TimedBoard(view,node.m_stopIndex,time,gap,buffer);int next=node.m_stopIndex+1;
   if(board<0)continue;
   if(next>=view.Ready.Length || !view.Ready[next]){KeepUnknownTerminal(work,view,node,null,board,0,SearchAdd((ulong)access,node.m_length),1);continue;}time=board;
   long duration=view.Offsets[next]-view.Offsets[node.m_stopIndex];
   if(!TimingAdd(ref time,duration))continue;
   TimedRelax(work,node,null,time,TimedWorkPreference(work,node,duration),SearchAdd((ulong)access,node.m_length),1,0UL,ref allocated);
  }
  work.Allocated=allocated;if(heap.Count==0){work.PotentialFinished=true;work.Finished=true;}return work;
  }catch{ReturnTimedWork(work);throw;}
 }
 static bool StepTimedSearch(TimedSearchWork work,int budget){
  var action=work.Action;var state=work.State;var bans=work.Bans;int maximum=work.Maximum,gap=work.Gap,buffer=work.Buffer;
  long origin=work.Origin;var labels=work.Labels;var heap=work.Heap;var timing=work.Timing;var ends=work.Ends;
  int reverseBefore=work.PotentialPops+work.PotentialBuildPops;
  if(!work.PotentialFinished && (work.PotentialStarted || work.Pops>=TimedGuidanceThreshold)){
   if(!work.PotentialStarted)BeginTimedPotential(work);
   StepTimedPotential(work,budget);
   if(work.PotentialFinished && !work.Cancelled){
    heap.Clear();
    for(int i=0;i<labels.Count;i++)for(var value=labels.Entries[i];value!=null;value=value.Peer){
     bool queued=value.Position>=0;
     if(!TimedGuide(work,value.Node,out value.Estimate))value.Obsolete=true;
     value.Position=-1;if(queued&&!value.Obsolete)heap.Update(value);
    }
   }
  }
  int reverseUsed=work.PotentialPops+work.PotentialBuildPops-reverseBefore;
  int allocated=work.Allocated,pops=work.Pops,stop=!work.PotentialStarted||work.PotentialFinished?Math.Min(MaxTimedPops,pops+budget-reverseUsed):pops;
  var best=work.Best;ulong bestCost=work.BestCost;int bestEgress=work.BestEgress;long bestArrival=work.BestArrival;var candidates=work.Candidates;
  while(!work.Cancelled && heap.Count>0 && pops<stop){
   var current=heap.Pop();pops++;
   if(CheckCancelled(action)){work.Cancelled=true;work.Finished=true;break;}
   if(current.Obsolete)continue;
   if(best!=null && SearchAdd(current.Cost,current.Estimate)>CandidateBound(bestCost)){work.Finished=true;break;}
   if(ends.ContainsKey(current.Node)){
    int egress=(int)ends[current.Node];long arrival=current.Time;
    if(TimingAdd(ref arrival,TimingWalk(egress/2,state))){
     ulong score=SearchAdd(TimedWorkProxy(work,arrival-origin),current.Preference);
     AddTimedCandidate(work,current,egress,arrival,score);best=work.Best;bestCost=work.BestCost;bestEgress=work.BestEgress;bestArrival=work.BestArrival;
    }
   }
   var previous=current.Node as TransportPathSegment;if(previous.m_connectedTo==null)continue;
   for(int edgeIndex=0;edgeIndex<previous.m_connectedTo.Length;edgeIndex++){
    S segment=previous.m_connectedTo[edgeIndex];
    var node=segment as TransportPathSegment;
    if(node==null || node.m_line==null || !node.m_line.m_active || !node.m_line.m_complete || !SegmentAllowed(action,node) || !Allowed(bans,previous,node) || (node.m_typeMask&action.m_requiredMask)!=action.m_requiredMask)continue;
    ulong estimate;if(!TimedGuide(work,node,out estimate))continue;
    ulong connection=previous.GetConnectionLengthTo(edgeIndex);long time=current.Time;
    bool change=previous.m_groupObject!=node.m_groupObject;
    int groups=current.Groups+(change?1:0);
    ulong prefixPreference=SearchAdd(current.Preference,change?action.m_groupPenalty:0);
    // Waiting and riding can only raise this lower bound. Reject impossible
    // contenders before reading the timetable; equality remains eligible.
    if(best!=null && work.ProxyMonotone && SearchAdd(SearchAdd(current.Cost,SearchAdd(TimedWalkCost(work,(uint)connection),change?action.m_groupPenalty:0)),estimate)>CandidateBound(bestCost))continue;
    if(!TimingAdd(ref time,TimingWalk((long)(connection/2),state)))continue;
    bool continuing=previous.m_line==node.m_line && previous.m_stopIndex+1==node.m_stopIndex;
    var view=TimedLine(timing,node.m_line);
    if(!continuing){long board=TimedBoard(view,node.m_stopIndex,time,gap,buffer);if(board<0)continue;time=board;}
    ulong length=SearchAdd(current.Length,SearchAdd(node.m_length,connection));
    int next=node.m_stopIndex+1;
    if(view==null || next>=view.Ready.Length || !view.Ready[next]){if(view!=null && node.m_stopIndex>=0 && node.m_stopIndex<view.Ready.Length && view.Ready[node.m_stopIndex])KeepUnknownTerminal(work,view,node,current,time,prefixPreference,length,groups);continue;}
    long duration=view.Offsets[next]-view.Offsets[node.m_stopIndex];
    if(!TimingAdd(ref time,duration))continue;
    ulong preference=SearchAdd(prefixPreference,TimedWorkPreference(work,node,duration));
    TimedRelax(work,node,current,time,preference,length,groups,estimate,ref allocated);
   }
   if(!work.PotentialStarted && pops>=TimedGuidanceThreshold){
    var first=heap.First;
    if(first==null || (best!=null && SearchAdd(first.Cost,first.Estimate)>CandidateBound(bestCost)))work.Finished=true;
    break;
   }
  }
  var job=action.CIM2_TransitJob as TransitJob;if(job!=null){job.TimedSlices++;job.TimedSlicePops=pops-work.Pops+reverseUsed;job.TimedPops=pops;job.TimedHeuristicPops=work.PotentialPops;job.TimedTopologyPops=work.PotentialBuildPops;job.TimedLabels=allocated;job.TimedLimited=pops>=MaxTimedPops || allocated>=MaxTimedLabels;job.TimedIndexed=work.Topology!=null;}
  int sliceUsed=pops-work.Pops+reverseUsed;
  work.Allocated=allocated;work.Pops=pops;work.Best=best;work.BestCost=bestCost;work.BestEgress=bestEgress;work.BestArrival=bestArrival;
  work.Finished=work.Finished || heap.Count==0 || pops>=MaxTimedPops;
  if(!work.Finished && !work.PotentialStarted && pops>=TimedGuidanceThreshold && sliceUsed<budget){
   bool finished=StepTimedSearch(work,budget-sliceUsed);
   if(job!=null){job.TimedSlices--;job.TimedSlicePops+=sliceUsed;}return finished;
  }
  return work.Finished;
 }
 // A native ticket is unchanged by riding extra stops on the same line in
 // the same fare zones. Remove a longer walk only when its planned service,
 // single-line-ticket eligibility, boarding quality and suffix stay intact.
 static int EarlierTimedTransfer(TimedSearchWork work,TransportPathSegment from,TransportPathSegment chosen,long alight,long board,int lastSlot,uint originalConnection,out uint connection){
  connection=originalConnection;var line=chosen.m_line;int start=chosen.m_stopIndex;
  if(originalConnection<=20480 || from==null || line==null || from.m_line==line || start<=1 || lastSlot<start || line.m_stops==null || lastSlot+1>=line.m_stops.Length || from.m_connectedTo==null || chosen!=line.m_stops[start].m_segment)return -1;
  try{
  TimedLineView view=null;long anchor=0;int zones=0,quality=0,selected=-1;bool crosses=false;ulong selectedTie=ulong.MaxValue;
  for(int edge=0;edge<from.m_connectedTo.Length;edge++){
   var near=from.m_connectedTo[edge] as TransportPathSegment;
   if(near==null || near.m_line!=line || near.m_stopIndex<1 || near.m_stopIndex>=start || !SegmentAllowed(work.Action,near) || !Allowed(work.Bans,from,near) || (near.m_typeMask&work.Action.m_requiredMask)!=work.Action.m_requiredMask)continue;
   int first=near.m_stopIndex;uint walk=from.GetConnectionLengthTo(edge);
   if((ulong)walk+20480UL>=originalConnection || walk>connection || near!=line.m_stops[first].m_segment || line.m_stops[first].m_stop==null || !line.m_stops[first].m_stop.CanStopHere())continue;
   if(view==null){
    view=TimedLine(work.Timing,line);if(view==null || start>=view.Offsets.Length || !view.Ready[start] || board<view.Offsets[start] || line.m_stops[start].m_stop==null)return -1;
    anchor=board-view.Offsets[start];for(int slot=start;slot<=lastSlot+1;slot++)zones|=1<<(line.GetZone(slot)&31);
    crosses=line.GetZone(start)!=line.GetZone(start+1);quality=line.m_stops[start].m_stop.GetQuality();
   }
   // The depot quality term is identical on this line. Comparing platforms
   // is sufficient and avoids enumerating the depot's whole vehicle stock.
   if(line.m_stops[first].m_stop.GetQuality()<quality || (line.GetZone(first)!=line.GetZone(first+1))!=crosses)continue;
   int extraZones=zones;bool valid=true;
   for(int slot=first;slot<start;slot++){
    var node=line.m_stops[slot].m_segment;var next=line.m_stops[slot+1].m_segment;
    // Quality is a per-segment disutility rate, not a flag saying this
    // concrete vehicle becomes worse when boarded earlier. Equal positive
    // rates must work in cities whose common service quality is below 100.
    if(node==null || next==null || node.m_quality>chosen.m_quality || node.m_groupObject!=chosen.m_groupObject || !SegmentAllowed(work.Action,node) || (node.m_typeMask&work.Action.m_requiredMask)!=work.Action.m_requiredMask || !Allowed(work.Bans,node,next) || slot+1>=view.Ready.Length || !view.Ready[slot] || !view.Ready[slot+1] || view.Offsets[slot+1]<view.Offsets[slot]){valid=false;break;}
    bool linked=false;if(node.m_connectedTo!=null)for(int j=0;j<node.m_connectedTo.Length;j++)if(node.m_connectedTo[j]==next && node.GetConnectionLengthTo(j)==0){linked=true;break;}
    if(!linked){valid=false;break;}extraZones|=1<<(line.GetZone(slot)&31);
   }
   if(!valid || extraZones!=zones)continue;
   long ready=alight;if(!TimingAdd(ref ready,TimingWalk(walk/2,work.State)))continue;
   long nextBoard=TimedBoard(view,first,ready,work.Gap,work.Buffer);
   if(nextBoard<view.Offsets[first] || nextBoard-view.Offsets[first]!=anchor)continue;
   ulong tie=SearchTie(work.Action.m_randomSeed,near);
   if(selected<0 || walk<connection || tie<selectedTie){selected=first;connection=walk;selectedTie=tie;}
  }
  return selected;
  }catch(NullReferenceException){connection=originalConnection;return -1;}
 }
 static S[] TimedResultPath(TimedSearchWork work,SearchLabel best,out ulong length){
  int count=0;for(var p=best;p!=null;p=p.Next)count++;
  var path=new S[count];int position=count,lastSlot=0,inserted=0;TransportPathSegment later=null;ArrayList reverse=null;Hashtable used=null;length=best.Length;
  for(var p=best;p!=null;p=p.Next){
   var node=(TransportPathSegment)p.Node;path[--position]=node;if(reverse!=null)reverse.Add(node);
   if(later==null || later.m_line!=node.m_line || later.m_stopIndex!=node.m_stopIndex+1)lastSlot=node.m_stopIndex;
   if(p.Next!=null && node.m_line!=((TransportPathSegment)p.Next.Node).m_line && best.Time>0 && p.Time>0 && p.Next.Time>0 && length!=ulong.MaxValue && p.Length>=p.Next.Length && p.Length-p.Next.Length>=node.m_length+20480UL){
    var view=TimedLine(work.Timing,node.m_line);int slot=node.m_stopIndex;
    if(view!=null && slot>=0 && slot+1<view.Ready.Length && view.Ready[slot] && view.Ready[slot+1] && view.Offsets[slot+1]>=view.Offsets[slot] && p.Length>=p.Next.Length && p.Length-p.Next.Length>=node.m_length){
     ulong original=p.Length-p.Next.Length-node.m_length;
     if(original<=uint.MaxValue){uint walk;int first=EarlierTimedTransfer(work,(TransportPathSegment)p.Next.Node,node,p.Next.Time,p.Time-(view.Offsets[slot+1]-view.Offsets[slot]),lastSlot,(uint)original,out walk);
      if(first>=0 && count+inserted+slot-first<=MaxTimedPops){
       if(used==null){used=new Hashtable(count);for(var existing=best;existing!=null;existing=existing.Next)used.Add(existing.Node,true);}
       int addedSlot=first;
       for(;addedSlot<slot;addedSlot++){
        S extra=node.m_line.m_stops[addedSlot].m_segment;if(used.ContainsKey(extra))break;used.Add(extra,true);
       }
       if(addedSlot<slot){for(int i=first;i<addedSlot;i++)used.Remove(node.m_line.m_stops[i].m_segment);}
       else {
        if(reverse==null){reverse=new ArrayList(count+slot-first);for(int i=count-1;i>=position;i--)reverse.Add(path[i]);}
        for(int i=slot-1;i>=first;i--){var added=node.m_line.m_stops[i].m_segment;reverse.Add(added);length=SearchAdd(length,added.m_length);}
        length-=original-walk;
        inserted+=slot-first;
       }
      }
     }
    }
   }
   later=node;
  }
  if(reverse==null)return path;
  path=(S[])reverse.ToArray(typeof(S));Array.Reverse(path);return path;
 }
 static void FinishTimedSearch(TimedSearchWork work){
  var action=work.Action;var best=work.Best;int bestEgress=work.BestEgress;
  if(work.Cancelled)return;
  if(best==null){best=work.UnknownTerminal;bestEgress=work.UnknownEgress;if(best==null)return;}
  else {int selectedEgress;var sampled=SelectTimed(work.Candidates,work.Origin,work.BestCost,out selectedEgress);if(sampled!=null){best=sampled;bestEgress=selectedEgress;}}
  ulong length;var path=TimedResultPath(work,best,out length);
  length=SearchAdd(length,(ulong)bestEgress);action.m_result=path;action.m_length=length>uint.MaxValue?uint.MaxValue:(uint)length;
 }
 // Direct diagnostics run the identical state machine to completion.
 public static void SearchTimed(A action,Exclusion bans,int maximum,int gap,int buffer){
  var work=StartTimedSearch(action,bans,maximum,gap,buffer);if(work==null)return;
  try{while(!StepTimedSearch(work,MaxTimedPops)){}FinishTimedSearch(work);}finally{ReturnTimedWork(work);}
 }
 // Production batches retain their private frontier, without repeating a
 // graph traversal or spending another user search-budget slot.
 static bool TimedSlice(TransitJob job){
  var work=job.TimedWork as TimedSearchWork;
  if(work==null){job.Searches++;work=StartTimedSearch(job.Action,job.Current,CorrectedMaxLines(),job.Gap,job.Buffer);job.TimedWork=work;if(work==null)return true;}
  if(!StepTimedSearch(work,TimedSlicePops))return false;
  FinishTimedSearch(work);job.TimedWork=null;ReturnTimedWork(work);return true;
 }
}
