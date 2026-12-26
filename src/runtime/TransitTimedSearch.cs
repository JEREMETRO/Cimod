using System;
using System.Collections;
using S=PathManager.Segment;
using A=PathManager.PathFindAction;

public static partial class CIM2ArrivalMargin {
 public const int MaxTimedLabels=16384,MaxTimedPops=8192,MaxTimedLabelsPerNode=8,TimedSlicePops=256,MaxTimedCandidates=256;
 const int MaxTimedRecoveryPops=MaxTimedPops*2, TimedBudgetIncompleteStatus=10;
 const int RecoveryProposals=64, RecoveryPrefixDepth=32, RecoverySuffixDepth=8;
 public const int TimedGuidanceThreshold=8;
 sealed class TimedSearchWork {
  public object WalkHandle;public A Action;public GameState State;public Exclusion Bans;public int Maximum,Gap,Buffer,Allocated,Pops,BestEgress;
  public long Origin,BestArrival=long.MaxValue;public ulong BestCost=ulong.MaxValue;
  public int CandidatePercent;public long FastestDuration;
  public Hashtable ChoiceFamilies;
  public int ProxyFrame,ProxyCitizenSpeed;public ulong ProxyScale,ProxyDivisor,ProxyLimit;
  public SearchLabelMap Labels;public Hashtable Timing,Ends,Origins;public SearchHeap Heap;public SearchLabel Best;
  public SearchLabelMap Potentials;public SearchHeap PotentialHeap;public int PotentialPops;public ulong PotentialFloor;public bool PotentialStarted,PotentialFinished,PotentialLimited,PotentialOmitted;
  public TransitTopology Topology,ParallelTopology;public IndexedReverse Reverse;public TopologyBuild TopologyBuild;public int PotentialBuildPops;
  public SearchLabel UnknownTerminal;public ulong UnknownCost=ulong.MaxValue;public int UnknownEgress;
  public ArrayList Candidates=new ArrayList();public bool Finished,Cancelled,ProxyMonotone,FastWalkProxy;
  public int QueuedObsolete;
  public bool RecoveringEmpty,LabelBudgetOmitted,NodeBudgetOmitted,BudgetIncomplete;
  public ArrayList LabelStorage=new ArrayList();public int UsedLabels;
  public SearchLabel[] Recovery;
  public int[] RecoverySuffixes;
  public SearchLabel RecoveryPeer,RecoveryTerminal;
  public ulong RecoveryTerminalCost;
  public long RecoveryTerminalArrival;
  public int RecoveryNode,RecoveryDepth,RecoveryCount,RecoveryAttempt;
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
   label.TimedBoardings=0;label.TimedRideTicks=label.TimedWalkTicks=0;
  }
  work.WalkHandle=null;work.Action=null;work.State=null;work.Bans=null;work.Best=work.UnknownTerminal=null;
  work.Topology=work.ParallelTopology=null;work.PotentialBuildPops=0;if(work.Reverse!=null)work.Reverse.Count=work.Reverse.Discovered=0;
  work.Maximum=work.Gap=work.Buffer=work.Allocated=work.Pops=work.BestEgress=work.UnknownEgress=work.PotentialPops=work.UsedLabels=0;
  work.QueuedObsolete=0;work.RecoveringEmpty=work.LabelBudgetOmitted=work.NodeBudgetOmitted=work.BudgetIncomplete=false;
  work.Recovery=null;work.RecoverySuffixes=null;work.RecoveryPeer=work.RecoveryTerminal=null;
  work.RecoveryTerminalCost=0;work.RecoveryTerminalArrival=0;work.RecoveryNode=work.RecoveryDepth=work.RecoveryCount=work.RecoveryAttempt=0;
  work.Origin=0;work.BestArrival=long.MaxValue;work.BestCost=work.UnknownCost=ulong.MaxValue;work.PotentialFloor=0;
  work.FastestDuration=0;if(work.ChoiceFamilies!=null)work.ChoiceFamilies.Clear();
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
 sealed class TimedCandidate {
  public SearchLabel Label;public int Egress;public ulong Cost,ChoicePreference;public long Arrival;
  public TimedSearchWork Work;
  public TimedCandidate Family,Collision;public bool Eligible;
  public double RideMinutes,WalkMinutes,WaitMinutes,RawMinutes,TransferMinutes;
  public double LogWeight,Weight,FamilyWeight,FamilyMax,ChoiceProbability;
 }
 static ulong TimedChoicePreference(SearchLabel label,uint groupPenalty){
  // Score still includes the configured transfer penalty. Pareto comparison
  // treats transfers separately, so it must compare fare/quality without
  // charging that same transfer a second time in the preference dimension.
  if(label.TimedBoardings<1 || label.Preference==ulong.MaxValue)return ulong.MaxValue;
  ulong transfers=(ulong)(label.TimedBoardings-1)*groupPenalty;
  return label.Preference<transfers?ulong.MaxValue:label.Preference-transfers;
 }
 public static int RoutingCandidatePercent(){return 10;}
 public static int RoutingChoiceVersion(){return 1;}
 // These private signatures are retained for verified in-place upgrades.
 static ulong CandidateBound(ulong basis){return CandidateBound(basis,RoutingCandidatePercent());}
 static ulong CandidateBound(ulong basis,int percent){
  if(percent==0)return basis;
  if(percent==10)return SearchAdd(basis,basis/10);
  if(percent==20)return SearchAdd(basis,basis/5);
  ulong p=(uint)percent;
  return SearchAdd(basis,(basis/100)*p+(basis%100)*p/100);
 }
 static bool InTimeBand(long duration,long fastest,int percent){
  return duration==fastest || (duration>=0 && fastest>=0 && (ulong)duration<CandidateBound((ulong)fastest,percent));
 }
 static bool SameTimedPath(SearchLabel a,SearchLabel b){while(a!=null && b!=null){if(a.Node!=b.Node)return false;a=a.Next;b=b.Next;}return a==null && b==null;}
 static bool ChoiceDominates(TimedCandidate better,TimedCandidate worse){
  if(better.Arrival>worse.Arrival || better.Label.TimedBoardings>worse.Label.TimedBoardings ||
     better.ChoicePreference>worse.ChoicePreference || better.ChoicePreference==ulong.MaxValue)return false;
  ulong a=SearchAdd(better.Label.Walking,(ulong)better.Egress),b=SearchAdd(worse.Label.Walking,(ulong)worse.Egress);
  // Compare the actual floating-point utility in each stable taste class.
  return a<=b && (better.Label.TimedBoardings<worse.Label.TimedBoardings || b-a>20480) &&
    ChoiceLogWeight(better,1)>=ChoiceLogWeight(worse,1) && ChoiceLogWeight(better,3)>=ChoiceLogWeight(worse,3) &&
    ChoiceLogWeight(better,2)>=ChoiceLogWeight(worse,2);
 }
 static SearchLabel PreviousRide(SearchLabel current){
  var segment=(TransportPathSegment)current.Node;
  while(current.Next!=null){
   var earlier=(TransportPathSegment)current.Next.Node;
   if(earlier.m_line!=segment.m_line || earlier.m_stopIndex+1!=segment.m_stopIndex)break;
   current=current.Next;segment=earlier;
  }
  return current.Next;
 }
 static ulong FamilyHash(SearchLabel label){
  ulong hash=14695981039346656037UL;
  unchecked{for(;label!=null;label=PreviousRide(label))hash=(hash^((TransportPathSegment)label.Node).m_line.m_objectID)*1099511628211UL;}
  return hash;
 }
 static bool SameFamily(SearchLabel a,SearchLabel b){
  while(a!=null && b!=null){
   if(((TransportPathSegment)a.Node).m_line!=((TransportPathSegment)b.Node).m_line)return false;
   a=PreviousRide(a);b=PreviousRide(b);
  }
  return a==b;
 }
 static void BindChoiceFamily(Hashtable families,TimedCandidate c){
  ulong key=FamilyHash(c.Label);var head=(TimedCandidate)families[key];var family=head;
  while(family!=null && !SameFamily(family.Label,c.Label))family=family.Collision;
  if(family==null){family=c;family.Collision=head;families[key]=family;}
  c.Family=family;
 }
 // Conditional logit on minutes. Fare/quality use the original social-group weights.
 // Each stable taste values walking, waiting and a new boarding separately.
 static double ChoiceLogWeight(TimedCandidate c,int taste){
  int shift=taste-2;
  return -(c.RideMinutes+(2.0+.3*shift)*c.WalkMinutes+(1.7+.3*shift)*c.WaitMinutes+
           c.RawMinutes+(1.0+.15*shift)*c.TransferMinutes)/2.5;
 }
 static void AccumulateChoiceClass(ArrayList candidates,int taste,double share){
  double maximum=double.NegativeInfinity;
  foreach(TimedCandidate c in candidates)if(c.Eligible){
   c.LogWeight=ChoiceLogWeight(c,taste);maximum=Math.Max(maximum,c.LogWeight);
   c.Family.FamilyWeight=c.Family.FamilyMax=0;
  }
  foreach(TimedCandidate c in candidates)if(c.Eligible){
   c.Weight=Math.Exp(c.LogWeight-maximum);var f=c.Family;
   f.FamilyWeight+=c.Weight;f.FamilyMax=Math.Max(f.FamilyMax,c.Weight);
  }
  double total=0;
  foreach(TimedCandidate c in candidates)if(c.Eligible && c.Family==c)total+=c.FamilyMax;
  foreach(TimedCandidate c in candidates)if(c.Eligible && c.Family.FamilyWeight>0)
   c.ChoiceProbability+=share*(c.Family.FamilyMax/total)*(c.Weight/c.Family.FamilyWeight);
 }
 static void PrepareTimedChoices(TimedSearchWork work){
  var candidates=work.Candidates;ulong bound=CandidateBound(work.BestCost,work.CandidatePercent);long fastest=long.MaxValue;
  foreach(TimedCandidate c in candidates)if(c.Cost<=bound)fastest=Math.Min(fastest,c.Arrival-work.Origin);
  work.FastestDuration=fastest;
  Hashtable families=null;
  if(candidates.Count>1){families=work.ChoiceFamilies??(work.ChoiceFamilies=new Hashtable());families.Clear();}
  double units=Math.Max(1.0,TimedProxy(Minute,work.State));int count=0;TimedCandidate only=null;
  foreach(TimedCandidate c in candidates){
   c.Eligible=false;c.ChoiceProbability=0;c.Family=c.Collision=null;
   if(c.Cost>bound || !InTimeBand(c.Arrival-work.Origin,fastest,work.CandidatePercent))continue;
   c.Eligible=true;
   c.RideMinutes=c.Label.TimedRideTicks/(double)Minute;
   c.WalkMinutes=(c.Label.TimedWalkTicks+TimingWalk(c.Egress/2,work.State))/(double)Minute;
   c.WaitMinutes=Math.Max(0,(c.Arrival-work.Origin)/(double)Minute-c.RideMinutes-c.WalkMinutes);
   c.RawMinutes=c.ChoicePreference/units;
   c.TransferMinutes=Math.Max(0,c.Label.TimedBoardings-1)*(double)work.Action.m_groupPenalty/units;
  }
  foreach(TimedCandidate c in candidates)if(c.Eligible){
   foreach(TimedCandidate d in candidates)if(d!=c && d.Eligible && ChoiceDominates(d,c)){c.Eligible=false;break;}
   if(!c.Eligible)continue;
   only=c;count++;
   if(families!=null)BindChoiceFamily(families,c);else c.Family=c;
  }
  if(count<=1){if(only!=null)only.ChoiceProbability=1;return;}
  int taste=work.Action.CIM2_TransitTaste;
  if(taste>=1 && taste<=3)AccumulateChoiceClass(candidates,taste,1);
  else for(int k=1;k<=3;k++)AccumulateChoiceClass(candidates,k,1.0/3);
 }
 static SearchLabel SelectTimed(ArrayList candidates,long origin,ulong score,out int egress){
  egress=0;if(candidates==null || candidates.Count==0)return null;
  return SelectTimedChoice(((TimedCandidate)candidates[0]).Work,out egress);
 }
 static SearchLabel SelectTimedChoice(TimedSearchWork work,out int egress){
  PrepareTimedChoices(work);egress=0;double bestRace=double.MaxValue;SearchLabel best=null;
  foreach(TimedCandidate c in work.Candidates)if(c.ChoiceProbability>0){
   ulong lottery=SearchTie(c.Label.Tie^0xd1b54a32d192ed03UL,null);
   double uniform=((double)(uint)(lottery>>32)+.5)/4294967296.0;
   double race=-Math.Log(uniform)/c.ChoiceProbability;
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
  return ScoreTimedPathDetails(CIM2WalkTiming.GameWalkHandle(state),action,path,state,origin,gap,buffer,out arrival,out preference,null);
 }
 static ulong ScoreTimedPathDetails(object walkHandle,A action,S[] path,GameState state,long origin,int gap,int buffer,out long arrival,out ulong preference,long[][] events){
  return MeasureTimedPath(walkHandle,action,path,state,origin,gap,buffer,out arrival,out preference,events,true);
 }
 static ulong MeasureTimedPath(object walkHandle,A action,S[] path,GameState state,long origin,int gap,int buffer,out long arrival,out ulong preference,long[][] events,bool useJobMemo){
  arrival=-1;preference=0;if(path==null || path.Length==0 || state==null)return ulong.MaxValue;
  long time=origin;ulong boardingCharges=0,fareGroupCharges=0;
  int offset=RequestStartOffset(action,path[0]);
  long access=offset<0?(-(long)offset-1)/2:0;
  TransportPathSegment previous=null;
  for(int i=0;i<path.Length;i++){
   var node=path[i] as TransportPathSegment;if(node==null || !PassengerSegmentAllowed(node) || !PassengerTransitionAllowed(previous,node) || !TimingReady(node.m_line,node.m_stopIndex))return ulong.MaxValue;
   bool continuing=previous!=null && previous.m_line==node.m_line && previous.m_stopIndex+1==node.m_stopIndex;
   long walked=previous==null?access:0,walkStart=time;
   if(previous!=null){
    bool linked=false;
    var arrivals=CIM2WalkTiming.PlanningLinks(walkHandle,node,true);
    if(arrivals!=null)for(int j=0;j<arrivals.Length;j++)if(arrivals[j]==previous){uint length=PlanningStationEdge(action,walkHandle,PlanningStationRow(action,walkHandle,node),j,true);linked=length!=uint.MaxValue;walked=length/2;break;}
    if(!linked)return ulong.MaxValue;
    if(previous.m_groupObject!=node.m_groupObject)fareGroupCharges+=action.m_groupPenalty;
    if(!continuing)boardingCharges+=action.m_groupPenalty;
   }
   if(!TimingAdd(ref time,TimingWalk(walked,state)))return ulong.MaxValue;long ready=time;
   if(!continuing){long board=useJobMemo?BoardFor(action,node.m_line,node.m_stopIndex,time,gap,buffer):NextBoard(node.m_line,node.m_stopIndex,time,gap,buffer);if(board<0)return ulong.MaxValue;time=board;}
   int next=node.m_stopIndex+1;if(!TimingNextReady(node.m_line,node.m_stopIndex))return ulong.MaxValue;
   long duration=node.m_line.m_stops[next].m_timeOffset-node.m_line.m_stops[node.m_stopIndex].m_timeOffset;
   long boardTime=time;
   if(!TimingAdd(ref time,duration))return ulong.MaxValue;
   if(events!=null)events[i]=new long[]{continuing?0:1,walked,walkStart,ready,boardTime,time};
   preference=SearchAdd(preference,TimedPreference(action,node,duration,state));previous=node;
  }
  long egress=long.MaxValue;
  if(action.m_endSegments!=null)foreach(var item in action.m_endSegments)
   if(item.m_segment==path[path.Length-1] && item.m_offset>=0)egress=Math.Min(egress,item.m_offset/2);
  long exitStart=time;
  if(egress==long.MaxValue || !PassengerTransitionAllowed(previous,null) || !TimingAdd(ref time,TimingWalk(egress,state)))return ulong.MaxValue;
  if(events!=null)events[path.Length]=new long[]{-1,egress,exitStart,time,time,time};
  arrival=time;ulong result=SearchAdd(TimedProxy(time-origin,state),SearchAdd(preference,boardingCharges));
  // Preserve the existing public fare/quality decomposition used by CimStats.
  preference=SearchAdd(preference,fareGroupCharges);return result;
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
  ulong bound=CandidateBound(work.BestCost,work.CandidatePercent);
  for(int i=work.Candidates.Count-1;i>=0;i--)if(((TimedCandidate)work.Candidates[i]).Cost>bound)work.Candidates.RemoveAt(i);
  if(score>bound)return;
  var value=new TimedCandidate();value.Work=work;value.Label=label;value.Egress=egress;value.Arrival=arrival;value.Cost=score;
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
  int worst=-1;for(int i=0;i<work.Candidates.Count;i++){
   var c=(TimedCandidate)work.Candidates[i];if(c.Label==work.Best)continue;
   if(worst<0 || c.Label.Tie>((TimedCandidate)work.Candidates[worst]).Label.Tie)worst=i;
  }
  if(worst>=0 && (value.Label==work.Best || value.Label.Tie<((TimedCandidate)work.Candidates[worst]).Label.Tie))work.Candidates[worst]=value;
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
  int groups=1,boardings=0;long rides=0,walks=time-work.Origin;SearchLabel previous=null;var visited=new Hashtable();
  foreach(S segment in path){
   var node=segment as TransportPathSegment;
   if(node==null || node.m_line==null || !node.m_line.m_active || !node.m_line.m_complete || !SegmentAllowed(action,node) ||
      !Allowed(work.Bans,previous==null?null:previous.Node,node) || (node.m_typeMask&action.m_requiredMask)!=action.m_requiredMask)return false;
   if(visited.ContainsKey(node))return false;visited.Add(node,true);
   bool continuing=false;
   if(previous!=null){
    var from=(TransportPathSegment)previous.Node;bool linked=false;uint connection=0;
    var departures=CIM2WalkTiming.PlanningLinks(work.WalkHandle,from,false);
    if(departures!=null)for(int i=0;i<departures.Length;i++)if(departures[i]==node){connection=PlanningStationEdge(work.Action,work.WalkHandle,PlanningStationRow(work.Action,work.WalkHandle,from),i,false);linked=connection!=uint.MaxValue;break;}
    long walk=TimingWalk(connection/2,work.State);if(!linked || !TimingAdd(ref time,walk))return false;walks+=walk;length=SearchAdd(length,connection);walking=SearchAdd(walking,connection);
    continuing=from.m_line==node.m_line && from.m_stopIndex+1==node.m_stopIndex;
    if(from.m_groupObject!=node.m_groupObject)groups++;
    if(!continuing)preference=SearchAdd(preference,action.m_groupPenalty);
   }
   if(!continuing)boardings++;if(work.Maximum>0 && boardings>work.Maximum)return false;
   var view=TimedLine(work.Timing,node.m_line);int next=node.m_stopIndex+1;
   if(!continuing){long board=TimedBoard(view,node.m_stopIndex,time,work.Gap,work.Buffer);if(board<0)return false;time=board;}
   if(!TimedRideReady(view,node.m_stopIndex))return false;
   long duration=view.Offsets[next]-view.Offsets[node.m_stopIndex];if(!TimingAdd(ref time,duration))return false;
   preference=SearchAdd(preference,TimedWorkPreference(work,node,duration));
   length=SearchAdd(length,node.m_length);var label=NewTimedLabel(work);label.Node=node;label.Next=previous;label.Groups=groups;label.Length=length;label.Walking=walking;label.Time=time;
   rides+=duration;label.TimedBoardings=boardings;label.TimedRideTicks=rides;label.TimedWalkTicks=walks;
   label.Tie=SearchTie(action.m_randomSeed,node);SetTimedMembership(label,previous,label.Tie);
   unchecked{if(previous!=null)label.Tie^=previous.Tie*6364136223846793005UL+1442695040888963407UL;}previous=label;
  }
  if(!work.Ends.ContainsKey(path[path.Length-1]))return false;
  int egress=(int)work.Ends[path[path.Length-1]];long arrival=time;if(!TimingAdd(ref arrival,TimingWalk(egress/2,work.State)))return false;
  ulong score=SearchAdd(TimedWorkProxy(work,arrival-work.Origin),preference);
  previous.Preference=preference;previous.Cost=score;previous.Time=time;
  AddTimedCandidate(work,previous,egress,arrival,score);
  return score<=CandidateBound(work.BestCost,work.CandidatePercent);
 }
 static int NextBoardings(SearchLabel previous,S node){
  if(previous==null)return 1;
  var from=(TransportPathSegment)previous.Node;var to=(TransportPathSegment)node;
  return previous.TimedBoardings+(from.m_line==to.m_line && from.m_stopIndex+1==to.m_stopIndex?0:1);
 }
 static bool PrefixNoWorse(ulong preference,int groups,ulong walking,int boardings,long rideTicks,long walkTicks,
   ulong otherPreference,int otherGroups,ulong otherWalking,int otherBoardings,long otherRideTicks,long otherWalkTicks,uint groupPenalty){
  // Equal event time: less walking and no more waiting are enough for all three
  // tastes. Remove actual reboarding charges before comparing raw fare and quality.
  if(boardings>otherBoardings || groups>otherGroups || walking>otherWalking || walkTicks>otherWalkTicks ||
     rideTicks+walkTicks<otherRideTicks+otherWalkTicks || preference>otherPreference)return false;
  return boardings==otherBoardings || SearchAdd(preference,(ulong)(otherBoardings-boardings)*groupPenalty)<=otherPreference;
 }
 static void TimedRelax(TimedSearchWork work,S node,SearchLabel previous,
                        long time,ulong preference,ulong length,int groups,ulong estimate,ref int allocated){
  RelaxTimedLeg(work,node,previous,time,preference,length,groups,estimate,ref allocated,0,0);
 }
 static void ObsoleteTimedLabel(TimedSearchWork work,SearchLabel label){
  if(label.Obsolete)return;
  label.Obsolete=true;if(label.Position>=0)work.QueuedObsolete++;
 }
 static void RelaxTimedLeg(TimedSearchWork work,S node,SearchLabel previous,
                        long time,ulong preference,ulong length,int groups,ulong estimate,ref int allocated,long rideTicks,long walkTicks){
  var action=work.Action;var labels=work.Labels;var heap=work.Heap;
  int boardings=NextBoardings(previous,node);
  bool atLabelLimit=allocated>=MaxTimedLabels;
  if((work.Maximum>0 && boardings>work.Maximum) || (atLabelLimit && (work.Best!=null || work.LabelBudgetOmitted)))return;
  ulong cost=SearchAdd(TimedWorkProxy(work,time-work.Origin),preference);
  if(work.Best!=null && SearchAdd(cost,estimate)>CandidateBound(work.BestCost,work.CandidatePercent))return;
  int existingIndex=labels.Find(node);var head=existingIndex<0?null:labels.Entries[existingIndex];int count=0;SearchLabel worst=null;
  ulong tie=SearchTie(action.m_randomSeed,node);
  if(head!=null && TimedPathContains(work,previous,node,tie,head.TimedMinimumDepth))return;
  ulong membershipHash=tie;
  unchecked{if(previous!=null)tie^=previous.Tie*6364136223846793005UL+1442695040888963407UL;}
  ulong walking=previous==null?length-node.m_length:previous.Walking+(length-previous.Length-node.m_length);
  for(var p=head;p!=null;p=p.Peer){
   if(p.Obsolete)continue;
   // A cheaper history may already have used a segment needed by the suffix.
   // Require the dominating prefix to exclude no additional continuations.
   if(p.Time==time && PrefixNoWorse(p.Preference,p.Groups,p.Walking,p.TimedBoardings,p.TimedRideTicks,p.TimedWalkTicks,
       preference,groups,walking,boardings,rideTicks,walkTicks,action.m_groupPenalty)){
    bool strictlyBetter=p.Preference<preference || p.Groups<groups || p.Walking<walking || p.TimedBoardings<boardings ||
      p.TimedRideTicks!=rideTicks || p.TimedWalkTicks!=walkTicks;
    if(strictlyBetter?TimedPrefixSubset(work,p.Next,previous):SameTimedPath(p.Next,previous))return;
   }
   count++;if(p.TimedBoardings>1 && (worst==null || p.Cost>worst.Cost || (p.Cost==worst.Cost && p.Tie>worst.Tie)))worst=p;
  }
  for(var p=head;p!=null;p=p.Peer)if(!p.Obsolete && time==p.Time &&
      PrefixNoWorse(preference,groups,walking,boardings,rideTicks,walkTicks,p.Preference,p.Groups,p.Walking,
       p.TimedBoardings,p.TimedRideTicks,p.TimedWalkTicks,action.m_groupPenalty) &&
      (preference<p.Preference || groups<p.Groups || walking<p.Walking || boardings<p.TimedBoardings ||
       rideTicks!=p.TimedRideTicks || walkTicks!=p.TimedWalkTicks) && TimedPrefixSubset(work,previous,p.Next)){
   if(!atLabelLimit)ObsoleteTimedLabel(work,p);
   count--;
  }
  if(count>=MaxTimedLabelsPerNode && boardings>1){
   // Neither of these histories was strictly dominated above. A full
   // per-node quota proves nothing about whether an omitted prefix could finish.
   if(work.Best==null)work.NodeBudgetOmitted=true;
   if(worst==null)return;
   if(cost>worst.Cost || (cost==worst.Cost && tie>=worst.Tie))return;
   if(!atLabelLimit)ObsoleteTimedLabel(work,worst);
  }
  if(atLabelLimit){work.LabelBudgetOmitted=true;return;}
  var value=NewTimedLabel(work);value.Node=node;value.Next=previous;value.Time=time;value.Preference=preference;value.Length=length;
  SetTimedMembership(value,previous,membershipHash);
  value.TimedMinimumDepth=head==null?value.TimedDepth:Math.Min(head.TimedMinimumDepth,value.TimedDepth);
  value.Groups=groups;value.Cost=cost;value.Estimate=estimate;value.Tie=tie;value.Peer=head;value.Walking=walking;
  value.TimedBoardings=boardings;value.TimedRideTicks=rideTicks;value.TimedWalkTicks=walkTicks;
  if(existingIndex<0)labels[node]=value;else labels.Entries[existingIndex]=value;heap.Update(value);allocated++;
 }
 // An unlearned final alighting offset must not erase terminal reachability.
 // Keep it outside the heap and ETA lottery: it can never prune or beat a
 // fully timed route, and an unknown intermediate ride cannot be traversed.
 static void KeepUnknownTerminal(TimedSearchWork work,TimedLineView view,TransportPathSegment node,SearchLabel previous,long board,ulong preference,ulong length,int groups){
  int boardings=NextBoardings(previous,node);
  if(!work.Ends.ContainsKey(node) || (work.Maximum>0 && boardings>work.Maximum))return;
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
  var label=NewTimedLabel(work);label.Node=node;label.Next=previous;label.Length=length;label.Groups=groups;label.TimedBoardings=boardings;label.Tie=tie;
  SetTimedMembership(label,previous,membershipHash);
  work.UnknownTerminal=label;work.UnknownCost=cost;work.UnknownEgress=egress;
 }
 // One bounded time-aware candidate search, including terminal fallback.
 static TimedSearchWork StartTimedSearch(A action,Exclusion bans,int maximum,int gap,int buffer){
  return StartTimedSearchWithWalk(CIM2WalkTiming.GameWalkHandle(RequestState(action)),action,bans,maximum,gap,buffer);
 }
 static TimedSearchWork StartTimedSearchWithWalk(object walkHandle,A action,Exclusion bans,int maximum,int gap,int buffer){
  return StartTimedSearchWithWalkAt(walkHandle,action,bans,maximum,gap,buffer,-1);
 }
 static TimedSearchWork StartTimedSearchWithWalkAt(object walkHandle,A action,Exclusion bans,int maximum,int gap,int buffer,long retryOrigin){
  action.m_result=null;action.m_length=0;var state=RequestState(action);
  if(state==null || PlanningStationStatus(action.CIM2_TransitJob as TransitJob,walkHandle,state)!=1 || action.m_startSegments==null || action.m_endSegments==null)return null;
  var work=RentTimedWork();try{long origin=retryOrigin<0?state.m_simulationTime.Ticks:retryOrigin;
  var labels=work.Labels??new SearchLabelMap();var heap=work.Heap??new SearchHeap();var timing=work.Timing??new TimedLineMemo();int allocated=0;
  var ends=work.Ends??new Hashtable();
  foreach(var item in action.m_endSegments)if(item.m_segment!=null && item.m_offset>=0 && Allowed(bans,item.m_segment,null))
   if(!ends.ContainsKey(item.m_segment) || item.m_offset<(int)ends[item.m_segment])ends[item.m_segment]=item.m_offset;
  work.WalkHandle=walkHandle;work.CandidatePercent=RoutingCandidatePercent();work.Action=action;work.State=state;work.Bans=bans;work.Maximum=maximum;work.Gap=gap;work.Buffer=buffer;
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
   long walk=TimingWalk(access/2,state);if(!TimingAdd(ref time,walk))continue;
   var view=TimedLine(timing,node.m_line);long board=TimedBoard(view,node.m_stopIndex,time,gap,buffer);int next=node.m_stopIndex+1;
   if(board<0)continue;
   if(!TimedRideReady(view,node.m_stopIndex)){KeepUnknownTerminal(work,view,node,null,board,0,SearchAdd((ulong)access,node.m_length),1);continue;}time=board;
   long duration=view.Offsets[next]-view.Offsets[node.m_stopIndex];
   if(!TimingAdd(ref time,duration))continue;
   RelaxTimedLeg(work,node,null,time,TimedWorkPreference(work,node,duration),SearchAdd((ulong)access,node.m_length),1,0UL,ref allocated,duration,walk);
  }
  work.Allocated=allocated;if(heap.Count==0){work.PotentialFinished=true;work.Finished=true;}return work;
  }catch{ReturnTimedWork(work);throw;}
 }
 // Reverse estimates are not timetable proofs. After an empty budget cutoff,
 // join an already timed prefix to a short physical suffix, then verify the
 // complete proposal with the same timetable and physical walk model.
 static S RecoveryNext(TimedSearchWork work,S node){
  if(work.Topology!=null){
   int index=work.Topology.Index(node);var reverse=work.Reverse;
   if(reverse==null || !reverse.Has(index) || !reverse.Settled[index])return null;
   int next=reverse.Next[index];return next<0?null:work.Topology.Nodes[next];
  }
  var label=work.Potentials==null?null:work.Potentials[node];
  return label==null || !label.Settled || label.Next==null?null:label.Next.Node;
 }
 static void AddRecoveryProposal(TimedSearchWork work,SearchLabel prefix,int depth){
  var ranked=work.Recovery;int lo=0,hi=work.RecoveryCount;
  while(lo<hi){
   int mid=(lo+hi)/2;var other=ranked[mid];int otherDepth=work.RecoverySuffixes[mid];
   bool before=depth<otherDepth || (depth==otherDepth &&
    (prefix.Time>other.Time || (prefix.Time==other.Time && prefix.Tie<other.Tie)));
   if(before)hi=mid;else lo=mid+1;
  }
  if(lo==ranked.Length)return;
  int count=Math.Min(work.RecoveryCount+1,ranked.Length);
  if(lo+1<count){Array.Copy(ranked,lo,ranked,lo+1,count-lo-1);Array.Copy(work.RecoverySuffixes,lo,work.RecoverySuffixes,lo+1,count-lo-1);}
  ranked[lo]=prefix;work.RecoverySuffixes[lo]=depth;work.RecoveryCount=count;
 }
 static bool StepTimedRecovery(TimedSearchWork work,int budget){
  if(work.Recovery==null){work.Recovery=new SearchLabel[RecoveryProposals];work.RecoverySuffixes=new int[RecoveryProposals];}
  // Charge each scan including its bounded suffix lookups. A slice yields
  // before the next scan or full chain validation would exceed its allowance.
  while(work.RecoveryPeer!=null || work.RecoveryNode<work.Labels.Count){
   if(budget<=0)return false;
   if(CheckCancelled(work.Action)){work.Cancelled=true;return true;}
   if(work.RecoveryPeer==null){
    if(budget<1+RecoverySuffixDepth)return false;
    work.RecoveryPeer=work.Labels.Entries[work.RecoveryNode++];
    S tail=work.RecoveryPeer.Node;work.RecoveryDepth=work.Ends.ContainsKey(tail)?0:-1;
    // The reverse suffix depends only on this node, not the history of
    // any forward label reaching it. Reuse its depth for all sibling labels.
    if(work.RecoveryDepth<0 && work.PotentialStarted)for(int depth=1;depth<=RecoverySuffixDepth;depth++){
     budget--;tail=RecoveryNext(work,tail);if(tail==null)break;
     if(work.Ends.ContainsKey(tail)){work.RecoveryDepth=depth;break;}
    }
   }
   var prefix=work.RecoveryPeer;work.RecoveryPeer=prefix.Peer;budget--;
   if(prefix.Obsolete)continue;
   if(work.RecoveryDepth==0){
    // The forward search already validated every edge and boarding. Apply
    // the normal terminal comparison without reconstructing a long chain.
    int egress=(int)work.Ends[prefix.Node];long arrival=prefix.Time;
    if(!TimingAdd(ref arrival,TimingWalk(egress/2,work.State)))continue;
    ulong score=SearchAdd(TimedWorkProxy(work,arrival-work.Origin),prefix.Preference);
    if(work.RecoveryTerminal==null || score<work.RecoveryTerminalCost || (score==work.RecoveryTerminalCost &&
       (arrival<work.RecoveryTerminalArrival || (arrival==work.RecoveryTerminalArrival && prefix.Tie<work.RecoveryTerminal.Tie)))){
     work.RecoveryTerminal=prefix;work.RecoveryTerminalCost=score;work.RecoveryTerminalArrival=arrival;
    }
   }else if(work.RecoveryDepth>0 && prefix.TimedDepth<=RecoveryPrefixDepth)
    AddRecoveryProposal(work,prefix,work.RecoveryDepth);
  }
  if(work.RecoveryTerminal!=null){
   AddTimedCandidate(work,work.RecoveryTerminal,(int)work.Ends[work.RecoveryTerminal.Node],work.RecoveryTerminalArrival,work.RecoveryTerminalCost);
   work.BudgetIncomplete=false;return true;
  }
  while(work.RecoveryAttempt<work.RecoveryCount){
   var proposal=work.Recovery[work.RecoveryAttempt];int count=proposal.TimedDepth+work.RecoverySuffixes[work.RecoveryAttempt];
   int cost=count*3;if(budget<cost)return false;budget-=cost;work.RecoveryAttempt++;
   if(CheckCancelled(work.Action)){work.Cancelled=true;return true;}
   var path=new S[count];int i=proposal.TimedDepth;
   for(var prefix=proposal;prefix!=null;prefix=prefix.Next)path[--i]=prefix.Node;
   for(i=proposal.TimedDepth;i<count;i++)path[i]=RecoveryNext(work,path[i-1]);
   long arrival;ulong preference;
   if(ScoreTimedPathDetails(work.WalkHandle,work.Action,path,work.State,work.Origin,work.Gap,work.Buffer,out arrival,out preference,null)==ulong.MaxValue)continue;
   if(SeedTimedPath(work,path)){work.BudgetIncomplete=false;return true;}
  }
  return true;
 }
 static bool StepTimedSearch(TimedSearchWork work,int budget){
  if(work.Finished && work.BudgetIncomplete)return StepTimedRecovery(work,budget);
  var action=work.Action;var state=work.State;var bans=work.Bans;int maximum=work.Maximum,gap=work.Gap,buffer=work.Buffer;
  long origin=work.Origin;var labels=work.Labels;var heap=work.Heap;var timing=work.Timing;var ends=work.Ends;
  int reverseBefore=work.PotentialPops+work.PotentialBuildPops;
  if(!work.PotentialFinished && (work.PotentialStarted || work.Pops>=TimedGuidanceThreshold)){
   if(!work.PotentialStarted)BeginTimedPotential(work);
   StepTimedPotential(work,budget);
   if(work.PotentialFinished && !work.Cancelled){
    heap.Clear();work.QueuedObsolete=0;
    for(int i=0;i<labels.Count;i++)for(var value=labels.Entries[i];value!=null;value=value.Peer){
     bool queued=value.Position>=0;
     if(!TimedGuide(work,value.Node,out value.Estimate))value.Obsolete=true;
     value.Position=-1;if(queued&&!value.Obsolete)heap.Update(value);
    }
   }
  }
  int reverseUsed=work.PotentialPops+work.PotentialBuildPops-reverseBefore;
  int limit=work.RecoveringEmpty?MaxTimedRecoveryPops:MaxTimedPops;
  int allocated=work.Allocated,pops=work.Pops,stop=!work.PotentialStarted||work.PotentialFinished?Math.Min(limit,pops+budget-reverseUsed):pops;
  var best=work.Best;ulong bestCost=work.BestCost;int bestEgress=work.BestEgress;long bestArrival=work.BestArrival;var candidates=work.Candidates;
  while(!work.Cancelled && heap.Count>0 && pops<stop){
   var current=heap.Pop();pops++;
   if(CheckCancelled(action)){work.Cancelled=true;work.Finished=true;break;}
   if(current.Obsolete){work.QueuedObsolete--;continue;}
   if(best!=null && SearchAdd(current.Cost,current.Estimate)>CandidateBound(bestCost,work.CandidatePercent)){work.Finished=true;break;}
   if(ends.ContainsKey(current.Node)){
    int egress=(int)ends[current.Node];long arrival=current.Time;
    if(TimingAdd(ref arrival,TimingWalk(egress/2,state))){
     ulong score=SearchAdd(TimedWorkProxy(work,arrival-origin),current.Preference);
     AddTimedCandidate(work,current,egress,arrival,score);best=work.Best;bestCost=work.BestCost;bestEgress=work.BestEgress;bestArrival=work.BestArrival;
    }
   }
   var previous=current.Node as TransportPathSegment;var connected=CIM2WalkTiming.PlanningLinks(work.WalkHandle,previous,false);if(connected==null)continue;
   int walkRow=PlanningStationRow(action,work.WalkHandle,previous);
   for(int edgeIndex=0;edgeIndex<connected.Length;edgeIndex++){
    S segment=connected[edgeIndex];
    var node=segment as TransportPathSegment;
    if(node==null || node.m_line==null || !node.m_line.m_active || !node.m_line.m_complete || !SegmentAllowed(action,node) || !Allowed(bans,previous,node) || (node.m_typeMask&action.m_requiredMask)!=action.m_requiredMask)continue;
    ulong estimate;if(!TimedGuide(work,node,out estimate))continue;
    uint connection=PlanningStationEdge(action,work.WalkHandle,walkRow,edgeIndex,false);if(connection==uint.MaxValue)continue;long time=current.Time;
    bool continuing=previous.m_line==node.m_line && previous.m_stopIndex+1==node.m_stopIndex;
    bool change=previous.m_groupObject!=node.m_groupObject;
    int groups=current.Groups+(change?1:0);
    ulong prefixPreference=SearchAdd(current.Preference,continuing?0:action.m_groupPenalty);
    // Waiting and riding can only raise this lower bound. Reject impossible
    // contenders before reading the timetable; equality remains eligible.
    if(best!=null && work.ProxyMonotone && SearchAdd(SearchAdd(current.Cost,SearchAdd(TimedWalkCost(work,(uint)connection),continuing?0:action.m_groupPenalty)),estimate)>CandidateBound(bestCost,work.CandidatePercent))continue;
    long walk=TimingWalk((long)(connection/2),state);if(!TimingAdd(ref time,walk))continue;
    var view=TimedLine(timing,node.m_line);
    if(!continuing){long board=TimedBoard(view,node.m_stopIndex,time,gap,buffer);if(board<0)continue;time=board;}
    ulong length=SearchAdd(current.Length,SearchAdd(node.m_length,connection));
    int next=node.m_stopIndex+1;
    if(!TimedRideReady(view,node.m_stopIndex)){if(view!=null && node.m_stopIndex>=0 && node.m_stopIndex<view.Ready.Length && view.Ready[node.m_stopIndex])KeepUnknownTerminal(work,view,node,current,time,prefixPreference,length,groups);continue;}
    long duration=view.Offsets[next]-view.Offsets[node.m_stopIndex];
    if(!TimingAdd(ref time,duration))continue;
    ulong preference=SearchAdd(prefixPreference,TimedWorkPreference(work,node,duration));
    RelaxTimedLeg(work,node,current,time,preference,length,groups,estimate,ref allocated,current.TimedRideTicks+duration,current.TimedWalkTicks+walk);
   }
   if(!work.PotentialStarted && pops>=TimedGuidanceThreshold){
    var first=heap.First;
    if(first==null || (best!=null && SearchAdd(first.Cost,first.Estimate)>CandidateBound(bestCost,work.CandidatePercent)))work.Finished=true;
    break;
   }
  }
  var job=action.CIM2_TransitJob as TransitJob;if(job!=null){job.TimedSlices++;job.TimedSlicePops=pops-work.Pops+reverseUsed;job.TimedPops=pops;job.TimedHeuristicPops=work.PotentialPops;job.TimedTopologyPops=work.PotentialBuildPops;job.TimedLabels=allocated;job.TimedLimited=pops>=MaxTimedPops || allocated>=MaxTimedLabels;job.TimedIndexed=work.Topology!=null;}
  int sliceUsed=pops-work.Pops+reverseUsed;
  work.Allocated=allocated;work.Pops=pops;work.Best=best;work.BestCost=bestCost;work.BestEgress=bestEgress;work.BestArrival=bestArrival;
  bool liveFrontier=heap.Count>work.QueuedObsolete;
  if(!work.Finished && !work.RecoveringEmpty && pops>=limit && liveFrontier && best==null && work.UnknownTerminal==null){
   work.RecoveringEmpty=true;limit=MaxTimedRecoveryPops;
  }
  work.Finished=work.Finished || heap.Count==0 || pops>=limit;
  work.BudgetIncomplete=work.Finished && !work.Cancelled && best==null && work.UnknownTerminal==null &&
   (work.LabelBudgetOmitted || work.NodeBudgetOmitted || (pops>=limit && liveFrontier));
  if(work.BudgetIncomplete)return StepTimedRecovery(work,budget-sliceUsed);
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
  if(originalConnection<=20480 || from==null || line==null || from.m_line==line || start<=1 || lastSlot<start || line.m_stops==null || lastSlot+1>=line.m_stops.Length || chosen!=line.m_stops[start].m_segment)return -1;
  try{
  TimedLineView view=null;long anchor=0;int zones=0,quality=0,selected=-1;bool crosses=false;ulong selectedTie=ulong.MaxValue;
  var transfers=CIM2WalkTiming.PlanningLinks(work.WalkHandle,from,false);if(transfers==null)return -1;
  for(int edge=0;edge<transfers.Length;edge++){
   var near=transfers[edge] as TransportPathSegment;
   if(near==null || near.m_line!=line || near.m_stopIndex<1 || near.m_stopIndex>=start || !SegmentAllowed(work.Action,near) || !Allowed(work.Bans,from,near) || (near.m_typeMask&work.Action.m_requiredMask)!=work.Action.m_requiredMask)continue;
   int first=near.m_stopIndex;uint walk=PlanningStationEdge(work.Action,work.WalkHandle,PlanningStationRow(work.Action,work.WalkHandle,from),edge,false);if(walk==uint.MaxValue)continue;
   if((ulong)walk+20480UL>=originalConnection || walk>connection || near!=line.m_stops[first].m_segment || line.m_stops[first].m_stop==null || !line.m_stops[first].m_stop.CanStopHere())continue;
   if(view==null){
    view=TimedLine(work.Timing,line);if(view==null || start>=view.Offsets.Length || !view.Ready[start] || board<view.Offsets[start] || line.m_stops[start].m_stop==null)return -1;
    anchor=board-view.Offsets[start];for(int slot=start;slot<=lastSlot+1;slot++)zones|=1<<(line.GetZone(slot)&31);
    crosses=line.GetZone(start)!=line.GetZone(start+1);quality=ReadPlatformQuality(work.Action,line.m_stops[start].m_stop);
   }
   // The depot quality term is identical on this line. Comparing platforms
   // is sufficient and avoids enumerating the depot's whole vehicle stock.
   if(ReadPlatformQuality(work.Action,line.m_stops[first].m_stop)<quality || (line.GetZone(first)!=line.GetZone(first+1))!=crosses)continue;
   int extraZones=zones;bool valid=true;
   for(int slot=first;slot<start;slot++){
    var node=line.m_stops[slot].m_segment;var next=line.m_stops[slot+1].m_segment;
    // Quality is a per-segment disutility rate, not a flag saying this
    // concrete vehicle becomes worse when boarded earlier. Equal positive
    // rates must work in cities whose common service quality is below 100.
    if(node==null || next==null || ReadQuality(work.Action,node)>ReadQuality(work.Action,chosen) || node.m_groupObject!=chosen.m_groupObject || !SegmentAllowed(work.Action,node) || (node.m_typeMask&work.Action.m_requiredMask)!=work.Action.m_requiredMask || !Allowed(work.Bans,node,next) || slot+1>=view.Ready.Length || !view.Ready[slot] || !view.Ready[slot+1] || view.Offsets[slot+1]<view.Offsets[slot]){valid=false;break;}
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
  var revised=(S[])reverse.ToArray(typeof(S));Array.Reverse(revised);
  long arrival;ulong preference;
  ulong score=ScoreTimedPathDetails(work.WalkHandle,work.Action,revised,work.State,work.Origin,work.Gap,work.Buffer,out arrival,out preference,null);
  if(score!=ulong.MaxValue && score<=CandidateBound(work.BestCost,work.CandidatePercent) &&
     InTimeBand(arrival-work.Origin,work.FastestDuration,work.CandidatePercent))return revised;
  length=best.Length;return path;
 }
 static void FinishTimedSearch(TimedSearchWork work){
  var action=work.Action;var best=work.Best;int bestEgress=work.BestEgress;
  if(work.Cancelled)return;
  if(best==null){best=work.UnknownTerminal;bestEgress=work.UnknownEgress;if(best==null)return;}
  else {int selectedEgress;var sampled=SelectTimedChoice(work,out selectedEgress);if(sampled!=null){best=sampled;bestEgress=selectedEgress;}}
  ulong length;var path=TimedResultPath(work,best,out length);
  length=SearchAdd(length,(ulong)bestEgress);action.m_result=path;action.m_length=length>uint.MaxValue?uint.MaxValue:(uint)length;
 }
 // Read-only planning query. Share the game's actual candidate scoring, and
 // distinguish the sampled geometry from the same-service boarding adjustment.
 // See the public column order in the routing choice API documentation.
 public static int InspectTimedChoices(A action,int maximum,int gap,int buffer,int limit,out S[][] sampledPaths,out S[][] deliveredPaths,out double[][] metrics){
  var state=RequestState(action);object handle=CIM2WalkTiming.GameWalkHandle(state);
  if(state!=null && CIM2WalkTiming.InspectStatus(handle,state)!=1)
   throw new InvalidOperationException("Prepare walking times and use InspectTimedChoicesV2 for this world.");
  return InspectChoicesWithWalk(handle,action,maximum,gap,buffer,limit,out sampledPaths,out deliveredPaths,out metrics);
 }
 static int InspectChoicesWithWalk(object walkHandle,A action,int maximum,int gap,int buffer,int limit,out S[][] sampledPaths,out S[][] deliveredPaths,out double[][] metrics){
  int status;
  int count=InspectChoicesWithStatus(walkHandle,action,maximum,gap,buffer,limit,out sampledPaths,out deliveredPaths,out metrics,out status);
  if(status==TimedBudgetIncompleteStatus)throw new InvalidOperationException("Timed routing search budget exhausted before finding a candidate.");
  if(status==2)throw new OperationCanceledException("Timed routing search was cancelled.");
  return count;
 }
 static int InspectChoicesWithStatus(object walkHandle,A action,int maximum,int gap,int buffer,int limit,out S[][] sampledPaths,out S[][] deliveredPaths,out double[][] metrics,out int status){
  sampledPaths=new S[0][];deliveredPaths=sampledPaths;metrics=new double[0][];
  status=1;
  if(action==null || limit<=0)return 0;
  var savedPath=action.m_result;uint savedLength=action.m_length;TimedSearchWork work=null;
  try{
   work=StartTimedSearchWithWalk(walkHandle,action,null,maximum,gap,buffer);if(work==null)return 0;
   while(!StepTimedSearch(work,MaxTimedPops)){}
   if(work.Cancelled){status=2;return 0;}
   if(work.Best==null){if(work.BudgetIncomplete)status=TimedBudgetIncompleteStatus;return 0;}
   PrepareTimedChoices(work);int n=0;
   var top=new TimedCandidate[Math.Min(limit,work.Candidates.Count)];
   foreach(TimedCandidate c in work.Candidates)if(c.ChoiceProbability>0){
    int k=n;while(k>0 && (c.ChoiceProbability>top[k-1].ChoiceProbability ||
        (c.ChoiceProbability==top[k-1].ChoiceProbability && BetterTimedCandidate(c,top[k-1])))){
     if(k<top.Length)top[k]=top[k-1];k--;
    }
    if(k<top.Length){top[k]=c;if(n<top.Length)n++;}
   }
   sampledPaths=new S[n][];deliveredPaths=new S[n][];metrics=new double[n][];
   for(int i=0;i<n;i++){
    var c=top[i];int length=c.Label.TimedDepth;var sampled=new S[length];int j=length;
    for(var p=c.Label;p!=null;p=p.Next)sampled[--j]=p.Node;
    sampledPaths[i]=sampled;ulong distance;deliveredPaths[i]=TimedResultPath(work,c.Label,out distance);
    metrics[i]=new double[]{c.ChoiceProbability,c.RideMinutes,c.WalkMinutes,c.WaitMinutes,c.RawMinutes,c.TransferMinutes,
     c.Label.TimedBoardings,c.Label.Groups,(c.Arrival-work.Origin)/(double)Minute,c.Cost,action.CIM2_TransitTaste};
   }
   return n;
  }finally{if(work!=null)ReturnTimedWork(work);action.m_result=savedPath;action.m_length=savedLength;}
 }
 // Explicit result status. A ready query with zero choices returns zero-length arrays.
 public static int RoutingWalkTimingVersion(){return 2;}
 public static int InspectTimedChoicesV2(object walkHandle,A action,int maximum,int gap,int buffer,int limit,
    out S[][] sampled,out S[][] delivered,out double[][] sampledMetrics,out long[][][] deliveredEvents,out ulong[][] deliveredScores){
  sampled=delivered=new S[0][];sampledMetrics=new double[0][];deliveredEvents=new long[0][][];deliveredScores=new ulong[0][];
  if(action==null || limit<=0)return 4;
  GameState state=RequestState(action);int status=CIM2WalkTiming.InspectStatus(walkHandle,state);
  if(status!=1)return status;
  int revision=System.Threading.Interlocked.CompareExchange(ref DataGeneration,0,0);
  long origin=state.m_simulationTime.Ticks;S[][] input,output;double[][] metrics;
  int searchStatus;
  int n=InspectChoicesWithStatus(walkHandle,action,maximum,gap,buffer,limit,out input,out output,out metrics,out searchStatus);
  var events=new long[n][][];var scores=new ulong[n][];
  for(int i=0;i<n;i++){
   events[i]=new long[output[i].Length+1][];long arrival;ulong publicPreference;
   ulong cost=MeasureTimedPath(walkHandle,action,output[i],state,origin,gap,buffer,out arrival,out publicPreference,events[i],false);
   if(cost==ulong.MaxValue)return 4;
   scores[i]=new ulong[]{cost,publicPreference};
  }
  if(revision!=System.Threading.Interlocked.CompareExchange(ref DataGeneration,0,0) || state.m_simulationTime.Ticks!=origin)return 5;
  if(CIM2WalkTiming.InspectStatus(walkHandle,state)!=1)return 2;
  if(searchStatus!=1)return searchStatus;
  sampled=input;delivered=output;sampledMetrics=metrics;deliveredEvents=events;deliveredScores=scores;
  return 1;
 }
 // Score a supplied itinerary at its departure time using the same delivery model.
 public static int ScoreTimedPathV2(object walkHandle,A action,S[] path,long departureTicks,int gap,int buffer,
   out long[][] events,out ulong[] scores){
  events=new long[0][];scores=new ulong[0];
  if(action==null || path==null || path.Length==0 || action.m_startSegments==null ||
     action.m_endSegments==null || departureTicks<0 || departureTicks>DateTime.MaxValue.Ticks)return 4;
  var state=RequestState(action);int status=CIM2WalkTiming.InspectStatus(walkHandle,state);
  if(status!=1)return status;
  int revision=System.Threading.Interlocked.CompareExchange(ref DataGeneration,0,0);
  long clock=state.m_simulationTime.Ticks;
  bool originFound=false;
  foreach(var item in action.m_startSegments)if(item.m_segment==path[0]){originFound=true;break;}
  if(!originFound)return 4;
  foreach(var segment in path){
   var node=segment as TransportPathSegment;
   if(node==null || node.m_line==null || !Object.ReferenceEquals(node.m_line.m_gameState,state))return 4;
  }
  long arrival;ulong preference;var measured=new long[path.Length+1][];
  ulong cost=MeasureTimedPath(walkHandle,action,path,state,departureTicks,gap,buffer,out arrival,out preference,measured,false);
  if(CIM2WalkTiming.InspectStatus(walkHandle,state)!=1)return 2;
  if(revision!=System.Threading.Interlocked.CompareExchange(ref DataGeneration,0,0) || state.m_simulationTime.Ticks!=clock)return 5;
  if(cost==ulong.MaxValue)return 4;
  events=measured;scores=new ulong[]{cost,preference};return 1;
 }
 // Access timing is request-scoped. The caller must exclusively own the offline action, as for V2.
 const int UnsupportedAccessEvent=8;
 public static int RoutingAccessTimingVersion(){return 4;}
 public static int RoutingDirectionalTimetableVersion(){return BusRoutingAvailable()?1:0;}
 public static int InspectTimedChoicesV3(object walk,object access,A action,int maximum,int gap,int buffer,int limit,
    out S[][] sampled,out S[][] delivered,out double[][] sampledMetrics,out long[][][] deliveredEvents,out ulong[][] deliveredScores){
  return InspectAccessChoices(walk,access,action,maximum,gap,buffer,limit,false,out sampled,out delivered,out sampledMetrics,out deliveredEvents,out deliveredScores);
 }
 public static int InspectTimedChoicesV4(object walk,object access,A action,int maximum,int gap,int buffer,int limit,
    out S[][] sampled,out S[][] delivered,out double[][] sampledMetrics,out long[][][] deliveredEvents,out ulong[][] deliveredScores){
  return InspectAccessChoices(walk,access,action,maximum,gap,buffer,limit,true,out sampled,out delivered,out sampledMetrics,out deliveredEvents,out deliveredScores);
 }
 static int InspectAccessChoices(object walk,object access,A action,int maximum,int gap,int buffer,int limit,bool terminalEvents,
    out S[][] sampled,out S[][] delivered,out double[][] sampledMetrics,out long[][][] deliveredEvents,out ulong[][] deliveredScores){
  sampled=delivered=new S[0][];sampledMetrics=new double[0][];deliveredEvents=new long[0][][];deliveredScores=new ulong[0][];
  A.SegmentItem[] starts,ends;int status=CIM2WalkTiming.AccessView(walk,access,action,out starts,out ends);
  if(status!=1)return status;
  if(limit<=0)return 4;
  if(!terminalEvents && CIM2WalkTiming.AccessHasCompletion(access,null))return UnsupportedAccessEvent;
  if(starts.Length==0 || ends.Length==0)return 1;
  var oldStarts=action.m_startSegments;var oldEnds=action.m_endSegments;
  try{
   action.m_startSegments=starts;action.m_endSegments=ends;
   status=InspectTimedChoicesV2(walk,action,maximum,gap,buffer,limit,out sampled,out delivered,out sampledMetrics,out deliveredEvents,out deliveredScores);
   if(status==1 && terminalEvents)
    for(int i=0;i<delivered.Length;i++)MarkTerminalCompletion(access,delivered[i],deliveredEvents[i]);
   return status;
  }finally{action.m_startSegments=oldStarts;action.m_endSegments=oldEnds;}
 }
 public static int ScoreTimedPathV3(object walk,object access,A action,S[] path,long departureTicks,int gap,int buffer,out long[][] events,out ulong[] scores){
  return ScoreAccessPath(walk,access,action,path,departureTicks,gap,buffer,false,out events,out scores);
 }
 public static int ScoreTimedPathV4(object walk,object access,A action,S[] path,long departureTicks,int gap,int buffer,out long[][] events,out ulong[] scores){
  return ScoreAccessPath(walk,access,action,path,departureTicks,gap,buffer,true,out events,out scores);
 }
 static int ScoreAccessPath(object walk,object access,A action,S[] path,long departureTicks,int gap,int buffer,bool terminalEvents,out long[][] events,out ulong[] scores){
  events=new long[0][];scores=new ulong[0];A.SegmentItem[] starts,ends;
  int status=CIM2WalkTiming.AccessView(walk,access,action,out starts,out ends);if(status!=1)return status;
  if(starts.Length==0 || ends.Length==0 || path==null || path.Length==0)return 4;
  if(!terminalEvents && path[path.Length-1]!=null && CIM2WalkTiming.AccessHasCompletion(access,path[path.Length-1]))return UnsupportedAccessEvent;
  var oldStarts=action.m_startSegments;var oldEnds=action.m_endSegments;
  try{
   action.m_startSegments=starts;action.m_endSegments=ends;
   status=ScoreTimedPathV2(walk,action,path,departureTicks,gap,buffer,out events,out scores);
   if(status==1 && terminalEvents)MarkTerminalCompletion(access,path,events);
   return status;
  }finally{action.m_startSegments=oldStarts;action.m_endSegments=oldEnds;}
 }
 static void MarkTerminalCompletion(object access,S[] path,long[][] events){
  if(!CIM2WalkTiming.AccessHasCompletion(access,path[path.Length-1]))return;
  var terminal=events[path.Length];
  terminal[0]=-2;terminal[1]=-1; // No walking distance. All four ticks already equal alighting.
 }
 // Direct diagnostics run the identical state machine to completion.
 public static void SearchTimed(A action,Exclusion bans,int maximum,int gap,int buffer){
  var work=StartTimedSearch(action,bans,maximum,gap,buffer);if(work==null)return;
  try{while(!StepTimedSearch(work,MaxTimedPops)){}FinishTimedSearch(work);}finally{ReturnTimedWork(work);}
 }
 // Production batches retain their private frontier, without repeating a
 // graph traversal or spending another user search-budget slot.
 public static bool PinTimedSlice(TransitJob job){
  var work=job.TimedWork as TimedSearchWork;
  if(work==null || job.PartialWalk || work.TopologyBuild!=null || Stale(job) || IsCancelled(job) ||
     CIM2WalkTiming.InspectStatus(work.WalkHandle,job.State)!=1)return false;
  if(work.PotentialStarted || work.Finished)return true;
  // A worker may traverse a published index but never build or publish one.
  var topology=CachedTopology;var manager=work.State.m_transportManager;
  if(topology==null || topology.State!=work.State || manager==null || topology.First!=manager.m_firstLine || !SameWalkLayout(work,topology))return false;
  work.ParallelTopology=topology;return true;
 }
 // The simulation patch changes only the cap. Both executors retain the same
 // 256-pop cancellation points, save barriers and walk-handle checks.
 static int TimedBatchLimit(){return 1;}
 public static bool ComputeTimedSlice(TransitJob job){
  var work=(TimedSearchWork)job.TimedWork;
  int remaining=TimedBatchLimit();
  long start=0;
  while(!StepTimedSearch(work,TimedSlicePops)){
   if(--remaining<=0 || work.Cancelled || IsCancelled(job) || ActiveTransitSaves!=0 ||
      Draining!=0 || CandidateChanged(job) || Stale(job) || job.PartialWalk ||
      work.ProxyFrame!=job.State.m_frameTimeSpan || work.ProxyCitizenSpeed!=job.State.m_citizenSpeed ||
      CIM2WalkTiming.InspectStatus(work.WalkHandle,job.State)!=1)return false;
   long now=System.Diagnostics.Stopwatch.GetTimestamp();
   if(start==0)start=now;
   else if(now-start>=System.Diagnostics.Stopwatch.Frequency/250)return false;
  }
  return true;
 }
 static TimedSearchWork PrepareTimedSlice(TransitJob job){
  var work=job.TimedWork as TimedSearchWork;
  if(work!=null)return work;
  // Begin only on the first timed attempt. A retry cannot re-enable a
  // filter discarded by a non-station quality read earlier in this search.
  if(job.Searches==0 && job.QualityReads==null)job.QualityReads=new int[QualityWords];
  job.Searches++;
  long retryOrigin=job.TimedRetryOrigin;job.TimedRetryOrigin=-1;
  work=StartTimedSearchWithWalkAt(job.WalkHandle,job.Action,job.Current,CorrectedMaxLines(),job.Gap,job.Buffer,retryOrigin);
  if(work!=null)job.AttemptOrigin=work.Origin;
  job.TimedWork=work;return work;
 }
 static int DispatchTimedSlice(TransitJob job){
  if(PrepareTimedSlice(job)==null)return 1;
  if(QueueTimedSlice(job,job.Layer))return 2;
  return TimedSlice(job)?1:0;
 }
 static bool TimedSlice(TransitJob job){
  var work=PrepareTimedSlice(job);
  if(work==null)return true;
  if(!ComputeTimedSlice(job))return false;
  FinishTimedSlice(job,work);return true;
 }
 static void FinishTimedSlice(TransitJob job,TimedSearchWork work){
  job.TimedBudgetIncomplete|=work.BudgetIncomplete;
  FinishTimedSearch(work);job.TimedWork=null;ReturnTimedWork(work);
 }
}
