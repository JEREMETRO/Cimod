using System;
using System.Reflection;
using System.Runtime.Serialization;
using CIM2.Bus;

class BusVehicleNeedHooksHarness {
 const BindingFlags Fields=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
 static T Blank<T>() where T:class {return (T)FormatterServices.GetUninitializedObject(typeof(T));}
 static void Need(bool ok,string message){if(!ok)throw new Exception(message);}
 static LineData.Stop At(IStopData stop,int minutes){var slot=Blank<LineData.Stop>();slot.m_stop=stop;slot.m_timeOffset=minutes*TimeSpan.TicksPerMinute;var road=Blank<RoadData>();road.m_type=Blank<RoadType>();road.m_length=2;var path=Blank<RoadPathSegment>();path.m_road=road;slot.m_path=new[]{path,Blank<RoadPathSegment>()};return slot;}
 static StopData Passenger(){var stop=Blank<StopData>();stop.m_prefabObject=Blank<StopObject>();return stop;}
 static DepotData Depot(GameState world,CompanyData owner,VehicleTypeObject type,uint id){var depot=Blank<DepotData>();depot.m_gameState=world;depot.m_owner=owner;depot.m_objectID=id;var prefab=Blank<DepotObject>();prefab.m_type=type;depot.m_prefabObject=prefab;return depot;}
 static void Main(){try{Run();}catch(Exception error){System.Console.Error.WriteLine(error);Environment.ExitCode=1;}}
 static void Run(){
  var world=Blank<GameState>();world.m_simulationTime=new DateTime(2026,11,30);world.m_frameTimeSpan=(int)(TimeSpan.TicksPerMinute/32);
  var owner=Blank<CompanyData>();var type=Blank<VehicleTypeObject>();type.m_id="bus";type.m_averageSpeed=1;
  var a=Depot(world,owner,type,1);var b=Depot(world,owner,type,2);
  var line=Blank<LineData>();line.m_objectID=3;line.m_gameState=world;line.m_owner=owner;line.m_type=type;line.m_depot=a;line.m_active=true;line.m_complete=true;
  line.m_stops=new[]{At(a,0),At(Passenger(),0),At(b,10),At(Passenger(),15)};
  line.m_vehicles=new LineData.Vehicle[0];line.m_estimatedDuration=30*TimeSpan.TicksPerMinute;
  line.m_timeTables=new LineData.TimeTable[0]; // Intentionally stale native data.
  var down=new DaySchedule[7];var up=new DaySchedule[7];
  for(int d=0;d<7;d++){down[d]=new DaySchedule(Direction.Down,d,new[]{ServicePeriod.Single(360*TimeSpan.TicksPerMinute)});up[d]=new DaySchedule(Direction.Up,d,new[]{ServicePeriod.Single(360*TimeSpan.TicksPerMinute)});}
  string error;Need(BusDualDispatch.TryRegister(line,down,up,out error),error);
  int peak,average;Need(BusVehicleNeeds.TryCalculate(line,line.m_estimatedDuration,out peak,out average),"dual plan estimate available");Need(peak>0 && average>0,"active plan differs from stale empty native table");
  var selected=Blank<SelectionPanel>();selected.m_object=line;typeof(SelectionPanel).GetField("m_tempLine",Fields).SetValue(selected,line);
  line.m_vehiclesNeededTop=-123;line.m_vehiclesNeededAvg=-123;
  typeof(SelectionPanel).GetMethod("CalculateNeededVehicles",Fields).Invoke(selected,null);
  Need(line.m_vehiclesNeededTop==peak && line.m_vehiclesNeededAvg==average,"selection writes active dual peak and fixed-point average");
  var editor=Blank<LinePanel>();editor.m_object=line;typeof(SelectionPanel).GetField("m_tempLine",Fields).SetValue(editor,line);
  typeof(LinePanel).GetField("m_estimatedDuration",Fields).SetValue(editor,line.m_estimatedDuration);
  typeof(LinePanel).GetField("m_vehiclesNeededTop",Fields).SetValue(editor,-123);
  typeof(LinePanel).GetField("m_vehiclesNeededAvg",Fields).SetValue(editor,-123f);
  typeof(LinePanel).GetMethod("CalculateNeededVehicles",Fields).Invoke(editor,null);
  Need((int)typeof(LinePanel).GetField("m_vehiclesNeededTop",Fields).GetValue(editor)==peak,"line editor peak receives dual result");
  Need(Math.Abs((float)typeof(LinePanel).GetField("m_vehiclesNeededAvg",Fields).GetValue(editor)-average/1024f)<0.00001,"line editor converts fixed-point average to float");
  line.m_name="812-E";line.m_vehiclesNeededTop=99;
  var va=Blank<DepotData.Vehicle>();va.m_depot=a;var vb=Blank<DepotData.Vehicle>();vb.m_depot=b;
  var ta=Blank<LineData.Vehicle>();ta.m_depotVehicle=va;var tb=Blank<LineData.Vehicle>();tb.m_depotVehicle=vb;
  line.m_vehicles=new[]{ta,tb,tb};
  var manager=Blank<TransportManager>();manager.m_firstLine=line;world.m_transportManager=manager;
  typeof(TransportManager).GetField("m_linesLock",Fields).SetValue(manager,new object());
  var info=Blank<InfoTool>();typeof(InfoTool).BaseType.GetField("m_gameState",Fields).SetValue(info,world);
  var formatter=typeof(InfoTool).GetMethod("GetVehiclesByLine",Fields);
  object[] mainArgs={a,null,-1,null,0};object[] secondaryArgs={b,null,-1,null,0};
  string main=(string)formatter.Invoke(info,mainArgs),secondary=(string)formatter.Invoke(info,secondaryArgs);
  Need(main.Contains("812-E\u4e0b\u884c") && main.Contains("1/1"),"native main row uses its own direction name, running count and demand");
  Need(secondary.Contains("812-E\u4e0a\u884c") && secondary.Contains("2/1"),"native secondary row is visible and uses its own direction");
  line.m_stops[1].m_pathDirty=true;
  string unavailable=(string)formatter.Invoke(info,secondaryArgs);
  Need(unavailable.Contains("\u5f85\u4f30\u7b97") && !unavailable.Contains("/99") && !unavailable.Contains("/-1"),"native formatter distinguishes unknown direction need from whole-line peak");
  line.m_stops[1].m_pathDirty=false;
  Need(((string)formatter.Invoke(info,secondaryArgs)).Contains("2/1"),"native directional count recovers after road recalculation");
  object[] foreignArgs={Depot(world,owner,type,4),null,-1,null,0};
  Need((string)formatter.Invoke(info,foreignArgs)==String.Empty,"native list excludes unrelated garage");
  Need(line.m_name=="812-E" && line.m_vehiclesNeededTop==99,"depot formatter never rewrites route name or whole-line cached peak");
  BusDualDispatch.Unregister(line);line.m_vehiclesNeededTop=-123;line.m_vehiclesNeededAvg=-123;
  typeof(SelectionPanel).GetMethod("CalculateNeededVehicles",Fields).Invoke(selected,null);
  Need(line.m_vehiclesNeededTop==0 && line.m_vehiclesNeededAvg==0,"unregistered native estimate fallback still executes");
  System.Console.WriteLine("PASS both native vehicle estimate hooks, distinct mean units and native fallback");
 }
}
