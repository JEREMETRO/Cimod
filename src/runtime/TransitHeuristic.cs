using System;
using System.Collections;
using S=PathManager.Segment;
public static partial class CIM2ArrivalMargin {
 // Relaxed reverse costs guide the real timetable search. No timetable,
 // exclusion or ride-count constraint is imposed on this lower-bound graph.
 // Unknown durations contribute zero, never an invented nominal duration.
 static void BeginTimedPotential(TimedSearchWork work){
  work.PotentialStarted=true;
  work.Topology=GetTopology(work);if(work.TopologyBuild!=null)return;InitializeTimedPotential(work);
 }
 static void InitializeTimedPotential(TimedSearchWork work){
  if(work.Topology!=null){BeginIndexedPotential(work);return;}
  if(work.Potentials==null)work.Potentials=new SearchLabelMap();if(work.PotentialHeap==null)work.PotentialHeap=new SearchHeap();
  foreach(DictionaryEntry entry in work.Ends){
   var node=(S)entry.Key;var label=NewTimedLabel(work);label.Node=node;label.Tie=SearchTie(0UL,node);
   label.Cost=TimedWorkProxy(work,TimingWalk(((int)entry.Value)/2,work.State));
   work.Potentials[node]=label;work.PotentialHeap.Update(label);
  }
 }
 // Guidance does not change during a forward slice. Read each edge's node
 // once and pass its bound through boarding and relaxation.
 static bool TimedGuide(TimedSearchWork work,S node,out ulong estimate){
  estimate=0;if(!work.PotentialStarted)return true;
  if(work.Topology!=null){
   int index=work.Topology.Index(node);bool exists=work.Reverse.Has(index);
   estimate=exists && work.Reverse.Settled[index]?work.Reverse.Costs[index]:work.PotentialFinished?work.PotentialFloor:0;
   return !work.PotentialFinished || work.PotentialLimited || exists;
  }
  var label=work.Potentials[node];estimate=label!=null && label.Settled?label.Cost:work.PotentialFinished?work.PotentialFloor:0;
  return !work.PotentialFinished || work.PotentialLimited || label!=null;
 }
 static void StepTimedPotential(TimedSearchWork work,int budget){
  if(work.TopologyBuild!=null){int used=StepTopologyBuild(work,budget);if(work.TopologyBuild!=null || work.Cancelled)return;InitializeTimedPotential(work);budget-=used;if(budget<=0)return;}
  if(work.Topology!=null){StepIndexedPotential(work,budget);return;}
  var heap=work.PotentialHeap;int stop=Math.Min(MaxTimedPops,work.PotentialPops+budget);
  while(!work.PotentialLimited && heap.Count>0 && work.PotentialPops<stop){
   var label=heap.Pop();label.Settled=true;work.PotentialPops++;work.PotentialFloor=label.Cost;
   if(CheckCancelled(work.Action)){work.Cancelled=true;work.Finished=true;break;}
   var node=label.Node as TransportPathSegment;
   if(node==null)continue;
   ulong ride=0;var view=TimedLine(work.Timing,node.m_line);int next=node.m_stopIndex+1;
   if(view!=null && node.m_stopIndex>=0 && next<view.Ready.Length && view.Ready[node.m_stopIndex] && view.Ready[next]){
    long duration=view.Offsets[next]-view.Offsets[node.m_stopIndex];
    if(duration>=0)ride=SearchWeight(work.Action,node,TimedWorkProxy(work,duration));
   }
   ulong basis=SearchAdd(label.Cost,ride),changedBasis=SearchAdd(basis,work.Action.m_groupPenalty);
   int walkRow=PlanningStationRow(work.Action,work.WalkHandle,node);
   var predecessors=CIM2WalkTiming.PlanningLinks(work.WalkHandle,node,true);
   for(int i=0;predecessors!=null && i<predecessors.Length;i++){
    var from=predecessors[i] as TransportPathSegment;if(from==null)continue;
    var previous=work.Potentials[from];if(previous!=null && previous.Settled)continue;
    ulong prefix=from.m_line==node.m_line && from.m_stopIndex+1==node.m_stopIndex?basis:changedBasis;
    if(previous!=null && previous.Cost<=prefix)continue;
    uint length=PlanningStationEdge(work.Action,work.WalkHandle,walkRow,i,true);if(length==uint.MaxValue)continue;
    ulong walk=TimedWalkCost(work,length);
    ulong cost=SearchAdd(prefix,walk);
    if(previous==null){
     if(work.Potentials.Count>=MaxTimedLabels){work.PotentialLimited=true;work.PotentialOmitted=true;break;}
     previous=NewTimedLabel(work);previous.Node=from;previous.Cost=cost;previous.Next=label;previous.Tie=SearchTie(0UL,from);work.Potentials[from]=previous;heap.Update(previous);
    }else if(!previous.Settled && cost<previous.Cost){previous.Cost=cost;previous.Next=label;heap.Update(previous);}
   }
   if(!work.PotentialLimited && work.Origins.ContainsKey(node) && SeedTimedIncumbent(work,label)){work.PotentialLimited=heap.Count>0;break;}
  }
  if(!work.PotentialOmitted && heap.First!=null)work.PotentialFloor=heap.First.Cost;
  if(work.PotentialPops>=MaxTimedPops)work.PotentialLimited=true;
  work.PotentialFinished=work.Cancelled || heap.Count==0 || work.PotentialLimited;
 }
}
