using System;
using System.Collections.Generic;
using A=PathManager.PathFindAction;

public static partial class CIM2WalkTiming {
 sealed class AccessWake {
  public readonly GameState World;
  public LinkedListNode<A> Node;
  public AccessWake(GameState world){World=world;}
 }
 static readonly LinkedList<A> accessWakeOrder=new LinkedList<A>();
 static readonly Dictionary<A,AccessWake> accessWakeNodes=new Dictionary<A,AccessWake>();
 static int nextWalkWakeClass;
 static uint walkOwnerCallbacks;
 sealed class PairWake {
  public readonly object Handle;public readonly GameState World;public readonly int Pair;
  public LinkedListNode<A> Node;
  public PairWake(object handle,GameState world,int pair){Handle=handle;World=world;Pair=pair;}
 }
 static readonly LinkedList<A> stationPairWakeOrder=new LinkedList<A>();
 static readonly Dictionary<A,PairWake> stationPairWakeNodes=new Dictionary<A,PairWake>();

 static int RoadAccessStatus(Preparation p){
  if(p==null)return Pending;
  return RoadAccessReadStatus(p,p.State);
 }
 static bool TakeBuildingOwnerTurn(bool needsBuildingRepair){
  uint turn=unchecked(++walkOwnerCallbacks);
  return needsBuildingRepair && (turn&3)==0;
 }
 static void QueueAccessWake(GameState state,A action,bool first){
  if(accessWakeNodes.ContainsKey(action) || awaiting.ContainsKey(action))return;
  var wake=new AccessWake(state);
  wake.Node=first?accessWakeOrder.AddFirst(action):accessWakeOrder.AddLast(action);
  accessWakeNodes.Add(action,wake);
 }
 public static bool HoldForGameAccess(GameState state,A action,out object handle){
  lock(gate){
   handle=GameWalkRoadAccessHandle(state);
   if(handle!=null)return false;
   QueueAccessWake(state,action,false);return true;
  }
 }
 public static bool HoldForStationPair(object handle,GameState state,A action,int pair){
  lock(gate){
   if(!IsStationPairPending(handle,state,pair))return false;
   if(!stationPairWakeNodes.ContainsKey(action)){
    var wake=new PairWake(handle,state,pair);
    wake.Node=stationPairWakeOrder.AddLast(action);stationPairWakeNodes.Add(action,wake);
   }
   PrioritizeStationPair(handle,state,pair);
   return true;
  }
 }
 static A TakeStationPairWake(GameState state,out bool valid){
  // Rotate incomplete pairs. A long-running pair cannot block a later ready
  // pair, and each owner callback scans only a fixed number of entries.
  int remaining=Math.Min(stationPairWakeOrder.Count,8);
  while(remaining-->0){
   var node=stationPairWakeOrder.First;A action=node.Value;var wake=stationPairWakeNodes[action];
   bool sameWorld=Object.ReferenceEquals(wake.World,state);
   if(!sameWorld || !IsStationPairPending(wake.Handle,state,wake.Pair)){
    stationPairWakeOrder.RemoveFirst();stationPairWakeNodes.Remove(action);valid=sameWorld;return action;
   }
   stationPairWakeOrder.RemoveFirst();stationPairWakeOrder.AddLast(node);
  }
  valid=false;return null;
 }
 static A TakeAccessWake(GameState state,int status,out bool valid){
  A action=accessWakeOrder.First.Value;
  valid=status==Ready && Object.ReferenceEquals(state,accessWakeNodes[action].World);
  accessWakeOrder.RemoveFirst();accessWakeNodes.Remove(action);
  return action;
 }
 static void RemoveAccessWake(A action){
  AccessWake wake;
  if(accessWakeNodes.TryGetValue(action,out wake)){accessWakeOrder.Remove(wake.Node);accessWakeNodes.Remove(action);}
  PairWake pair;
  if(stationPairWakeNodes.TryGetValue(action,out pair)){stationPairWakeOrder.Remove(pair.Node);stationPairWakeNodes.Remove(action);}
 }
 static void ClearAccessWakes(){
  accessWakeOrder.Clear();accessWakeNodes.Clear();nextWalkWakeClass=0;
  stationPairWakeOrder.Clear();stationPairWakeNodes.Clear();
  walkOwnerCallbacks=0;
 }
}
