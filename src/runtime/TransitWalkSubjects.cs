using System;
using System.Collections.Generic;

public static partial class CIM2WalkTiming {
 // Road edits change how to travel. Changes to an endpoint or a service
 // change which journeys exist, even if every road and distance is unchanged.
 struct SubjectBuildingPose {
  public FixedVector3D Position;
  public int Angle;
  public BuildingObject Prefab;
  public SubjectBuildingPose(BuildingData b){Position=b.m_position;Angle=b.m_angle;Prefab=b.m_prefabObject;}
  public bool Matches(BuildingData b){
   return Object.ReferenceEquals(Prefab,b.m_prefabObject) && Angle==b.m_angle && SamePoint(Position,b.m_position);
  }
 }
 static GameState subjectWorld;
 static readonly Dictionary<BuildingData,SubjectBuildingPose> subjectBuildings=new Dictionary<BuildingData,SubjectBuildingPose>();
 static void ClearSubjectPoses(GameState state){
  if(!Object.ReferenceEquals(subjectWorld,state))return;
  subjectBuildings.Clear();subjectWorld=null;
 }
 static void RememberBuildingPose(GameState state,BuildingData building){
  if(building==null || state==null || !Object.ReferenceEquals(state,building.m_gameState))return;
  // Both this scan and the native edit callbacks run on the world owner.
  if(!Object.ReferenceEquals(subjectWorld,state)){subjectBuildings.Clear();subjectWorld=state;}
  subjectBuildings[building]=new SubjectBuildingPose(building);
 }

 // The low bits identify station, building or service. Removal happens
 // after OnRemoveFromSimulation, which clears m_objectID. Never retain
 // an old building identity, even if a different building reuses its ID.
 public static void WalkSubjectChanged(ObjectData subject,int operation){
  var p=current;
  if(subject==null || p==null || p.Offline || p.LoadingOwner ||
     !Object.ReferenceEquals(p.State,subject.m_gameState))return;
  int category=operation&7;
  if(category==2){
   var building=subject as BuildingData;
   if(building==null)return;
   if((operation&16)!=0){
    subjectBuildings.Remove(building);
   }else{
    if(building.m_objectID==0)return;
    SubjectBuildingPose previous;
    if((operation&32)!=0 && Object.ReferenceEquals(subjectWorld,p.State) &&
       subjectBuildings.TryGetValue(building,out previous) && previous.Matches(building))return;
    RememberBuildingPose(p.State,building);
   }
   if(QueueLocalBuildingEdit(p,building,(operation&16)!=0))return;
  }
  InvalidateWalkSubject(category);
 }
}
