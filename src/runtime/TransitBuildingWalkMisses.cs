using System;
using System.Diagnostics;
using System.Threading;

public static partial class CIM2WalkTiming {
 const int BuildingMissStride=31,BuildingMissMaximum=512;
 static readonly long[] buildingMissCounts=new long[8];
 static readonly object buildingMissGate=new object();
 static volatile long[][] buildingMissSamples;
 static int buildingMissSampleCount;

 public static void EnableBuildingWalkMissSamples(){
  lock(buildingMissGate){if(buildingMissSamples==null)buildingMissSamples=new long[BuildingMissMaximum][];}
 }
 public static long[] GetBuildingWalkMissDiagnostics(){
  var report=new long[buildingMissCounts.Length];
  for(int i=0;i<report.Length;i++)report[i]=Interlocked.Read(ref buildingMissCounts[i]);
  return report;
 }
 public static long[] CopyBuildingWalkMissSamples(int first,int count){
  lock(buildingMissGate){
   if(first<0 || first>buildingMissSampleCount || count<1 || count>BuildingMissMaximum)return null;
   int take=Math.Min(count,buildingMissSampleCount-first);
   var values=new long[take*BuildingMissStride];
   for(int i=0;i<take;i++)Array.Copy(buildingMissSamples[first+i],0,values,i*BuildingMissStride,BuildingMissStride);
   return values;
  }
 }
 static void RecordBuildingAnchor(long[] row,int offset,EndpointKey anchor){
  var left=anchor.A as RoadPathSegment;
  var right=anchor.B as RoadPathSegment;
  row[offset]=RoadIdentity(left);row[offset+1]=RoadIdentity(right);
  row[offset+2]=RoadSide(left);row[offset+3]=RoadSide(right);
  row[offset+4]=anchor.OffsetA;row[offset+5]=anchor.OffsetB;row[offset+6]=anchor.LaneA;row[offset+7]=anchor.LaneB;
 }
 static uint RoadIdentity(RoadPathSegment segment){return segment==null || segment.m_road==null?0:segment.m_road.m_objectID;}
 static int RoadSide(RoadPathSegment segment){
  if(segment==null || segment.m_road==null)return -1;
  if(Object.ReferenceEquals(segment,segment.m_road.m_walkSegmentA))return 0;
  return Object.ReferenceEquals(segment,segment.m_road.m_walkSegmentB)?1:-1;
 }
 static int NoteBuildingWalkMiss(Preparation world,AccessKey key,BuildingData building,IStopData stop,bool leaving,int reason){
  if(reason<0 || reason>=buildingMissCounts.Length-1)reason=0;
  Interlocked.Increment(ref buildingMissCounts[reason]);
  Interlocked.Increment(ref buildingMissCounts[7]);
  if(buildingMissSamples==null)return -1;
  lock(buildingMissGate){
   if(buildingMissSampleCount>=BuildingMissMaximum)return -1;
   var row=new long[BuildingMissStride];
   var station=stop as ObjectData;
   var door=leaving?key.To:key.From;
   row[0]=reason;row[1]=world.Epoch;row[2]=building==null?0:building.m_objectID;
   row[3]=door.X;row[4]=door.Y;row[5]=door.Z;row[6]=station==null?0:station.m_objectID;
   row[7]=leaving?1:0;row[8]=unchecked((long)key.Seed);
   row[9]=world.State.m_simulationTime.Ticks;row[10]=Stopwatch.GetTimestamp();
   row[11]=row[12]=row[13]=-1;
   RecordBuildingAnchor(row,14,key.From);RecordBuildingAnchor(row,22,key.To);
   row[30]=door.HasDoor?1:0;
   int index=buildingMissSampleCount++;buildingMissSamples[index]=row;return index;
  }
 }
 static void FinishBuildingWalkMiss(Preparation world,int index,int status){
  if(index<0)return;
  lock(buildingMissGate){
   var row=buildingMissSamples[index];
   row[11]=world.State.m_simulationTime.Ticks;row[12]=Stopwatch.GetTimestamp();row[13]=status;
  }
 }
}
