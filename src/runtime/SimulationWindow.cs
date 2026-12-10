using System;
using System.Collections;


// Value view of precisely the same two-week departure sequence. No clock rounding.
public static class CIM2SimulationWindow {
 const long Week=6048000000000L;
 public struct View {public CIM2ArrivalMargin.DeparturePattern Pattern;public ArrayList Raw;public long Basis;public int Split,Length;}
 public static View Open(LineData line,long arrival,long offset){
  var view=new View();var pattern=CIM2ArrivalMargin.GetPattern(line);long limit=DateTime.MaxValue.Ticks;
  // All representability edge cases use the untouched list builder, including raw >24h rows.
  if(pattern==null){return view;}
  if(offset<0||offset>limit-pattern.Maximum||arrival<offset+pattern.Maximum||arrival>limit-2*Week||pattern.Phases.Count>int.MaxValue/3){
   view.Raw=CIM2ArrivalMargin.Departures(line,arrival,offset);view.Length=view.Raw.Count;return view;
  }
  long relative=arrival-offset,phase=relative%Week;view.Basis=relative-phase+offset;
  view.Pattern=pattern;view.Split=CIM2ArrivalMargin.LowerBound(pattern.Phases,phase+1);view.Length=2*pattern.Phases.Count;return view;
 }
 public static int Count(ref View view){return view.Length;}
 public static long At(ref View view,int index){return view.Raw==null?CIM2ArrivalMargin.DepartureAt(view.Pattern,view.Split,view.Basis,index):(long)view.Raw[index];}
 public static bool Evaluate(LineData line,long time,int gap,int buffer){return CIM2ArrivalMargin.CIM2_SimWindowStream(line,time,gap,buffer);}
}
