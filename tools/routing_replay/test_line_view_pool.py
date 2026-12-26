"""Verify reusable timetable buffers never retain a request snapshot or its cache."""
from pathlib import Path
import argparse,os,subprocess
root=Path(__file__).resolve().parents[2]
p=argparse.ArgumentParser();p.add_argument('--runtime-root',type=Path,default=root/'src/runtime');p.add_argument('--out',type=Path,required=True);a=p.parse_args();out=a.out.resolve()
if not out.is_relative_to((root/'jobs').resolve()):raise ValueError('Owned output required')
out.mkdir(parents=True,exist_ok=True)
test=r'''
using System;using System.Collections;using System.Reflection;
class PoolStop:IStopData {public bool CanStopHere(){return true;}public int GetQuality(){return 100;}}
public static partial class CIM2ArrivalMargin {
 static void Check(bool x,string n){if(!x){Console.Error.WriteLine("FAIL "+n);throw new Exception(n);}}
 static LineData MakeLine(int n,int shift){var line=new LineData();line.m_stops=new LineData.Stop[n];for(int i=0;i<n;i++)line.m_stops[i]=new LineData.Stop(){m_stop=new PoolStop(),m_timeOffset=(i+shift)*Minute};line.m_timeTables=new LineData.TimeTable[]{new LineData.TimeTable(){m_activeDays=127,m_rows=new LineData.TimeTableRow[]{new LineData.TimeTableRow(){m_departure=8*60*Minute},new LineData.TimeTableRow(){m_departure=(8*60+20)*Minute}}}};return line;}
 static int Value(object p,string n){return (int)p.GetType().GetField(n,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).GetValue(p);}
 public static void Main(){var type=typeof(CIM2ArrivalMargin).GetNestedType("TimedLineMemo",BindingFlags.NonPublic);Check(type!=null,"request-private timetable capacity pool absent");var memo=(Hashtable)Activator.CreateInstance(type,true);
  var a=MakeLine(4,0);var b=MakeLine(4,7);var first=TimedLine(memo,a);var second=TimedLine(memo,b);
  Check(!Object.ReferenceEquals(first,second),"concurrent line snapshots aliased");Check(Object.ReferenceEquals(first,TimedLine(memo,a)),"same-request memo was rebuilt");
  first.BoardMask=65535;first.BoardClosedValid=true;first.BoardClosedStart=0;first.BoardClosedEnd=long.MaxValue;first.BoardGap=180;first.BoardBuffer=45;
  memo.Clear();Check(first.Line==null&&first.Stops==null&&first.Pattern==null&&second.Line==null&&second.Stops==null&&second.Pattern==null,"returned view retained graph/state references");Check(first.BoardMask==0&&!first.BoardClosedValid,"query answers survived the request");Check(Value(memo,"FreeCount")==2,"returned buffers were not retained");
  var c=MakeLine(4,3);c.m_stops[1].m_pathDirty=true;var third=TimedLine(memo,c);Check(Object.ReferenceEquals(third,first)||Object.ReferenceEquals(third,second),"equal-sized arrays were not reused");
  for(int i=0;i<4;i++)Check(third.Offsets[i]==c.m_stops[i].m_timeOffset,"reused offset was stale");Check(!third.Ready[2],"old ready bit survived new dirty prefix");
  memo.Clear();c.m_stops[1].m_pathDirty=false;var clean=TimedLine(memo,c);Check(clean.Ready[2],"dirty bit survived clearing");
  long at=new DateTime(2013,6,5,7,40,0).Ticks;for(int i=0;i<80;i++){long query=at+i*Minute;Check(TimedBoard(clean,2,query,180,45)==ExpandedNextBoard(c,2,query,180,45),"previous request boarding cache affected the new line");}
  var shortLine=MakeLine(2,0);var shortView=TimedLine(memo,shortLine);Check(shortView.Offsets.Length==2&&shortView.Ready.Length==2,"larger buffer changed index bounds");
  memo.Clear();memo.Clear();Check(Value(memo,"FreeCount")==3,"double clear duplicated retained views");
  var large=(Hashtable)Activator.CreateInstance(type,true);for(int i=1;i<=400;i++)TimedLine(large,MakeLine(i,0));large.Clear();Check(Value(large,"FreeCount")<=256&&Value(large,"FreeSlots")<=65536,"retention exceeded its hard bounds");
  var slots=(Hashtable)Activator.CreateInstance(type,true);for(int i=0;i<100;i++)TimedLine(slots,MakeLine(1000,0));slots.Clear();Check(Value(slots,"FreeCount")==65&&Value(slots,"FreeSlots")==65000,"primitive-slot memory cap not enforced");
  Console.WriteLine("PASS distinct active snapshots, fresh offsets/readiness, closed/query-cache reset, exact array lengths, graph release, double clear and bounded retention");
 }
}'''
(out/'Test.cs').write_text(test,'utf-8');managed=Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed');exe=out/'Test.exe'
from runpy import run_path
names=tuple(run_path(str(root/'src/arrival_runtime_blob.py'))['SOURCE_SHA256'])
subprocess.run([str(Path(os.environ['WINDIR'])/'Microsoft.NET/Framework/v4.0.30319/csc.exe'),'/nologo','/noconfig','/nostdlib','/optimize+','/out:'+str(exe),*['/reference:'+str(managed/(n+'.dll')) for n in ('mscorlib','System')],*[str(a.runtime_root/n) for n in names],str(out/'Test.cs')],check=True)
subprocess.run([str(exe)],check=True,timeout=60)
