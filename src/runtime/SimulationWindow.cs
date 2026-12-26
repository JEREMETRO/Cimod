using System;
using System.Collections;
using System.Collections.Generic;


// Value view of precisely the same two-week departure sequence. No clock rounding.
public static class CIM2SimulationWindow {
 struct BoardKey:IEquatable<BoardKey>{
  public int Index;public long Arrival;
  public BoardKey(int index,long arrival){Index=index;Arrival=arrival;}
  public bool Equals(BoardKey other){return Index==other.Index&&Arrival==other.Arrival;}
  public override bool Equals(object other){return other is BoardKey&&Equals((BoardKey)other);}
  public override int GetHashCode(){unchecked{return Index*397^(int)Arrival^(int)(Arrival>>32);}}
 }
 sealed class LineMemo {
  public bool HasFirst;public BoardKey First;public long FirstValue;public Dictionary<BoardKey,long> More;
  public bool TryGet(BoardKey key,out long value){if(More!=null)return More.TryGetValue(key,out value);if(HasFirst&&First.Equals(key)){value=FirstValue;return true;}value=0;return false;}
  public void Store(BoardKey key,long value){
   if(More!=null){if(More.Count>=512)More.Clear();More[key]=value;return;}
   if(!HasFirst){First=key;FirstValue=value;HasFirst=true;return;}
   More=new Dictionary<BoardKey,long>();More[First]=FirstValue;More[key]=value;
  }
 }
 // Keep the native per-job and per-line lifetimes, including cached misses.
 public static long BoardCached(PathManager.PathFindAction action,LineData line,int index,long arrival,int gap,int buffer){
  var job=action.CIM2_TransitJob as CIM2ArrivalMargin.TransitJob;
  if(job==null)return CIM2ArrivalMargin.NextBoard(line,index,arrival,gap,buffer);
  var cache=job.BoardMemo[line] as LineMemo;
  if(cache==null){if(job.BoardMemo.Count>=256)job.BoardMemo.Clear();cache=new LineMemo();job.BoardMemo[line]=cache;}
  var key=new BoardKey(index,arrival);long value;
  if(cache.TryGet(key,out value))return value;
  value=CIM2ArrivalMargin.NextBoard(line,index,arrival,gap,buffer);
  cache.Store(key,value);return value;
 }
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
