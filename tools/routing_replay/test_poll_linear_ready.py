"""Compare full failure indices with the untouched worker validation oracle."""
from pathlib import Path
import argparse,os,subprocess
ROOT=Path(__file__).resolve().parents[2]
p=argparse.ArgumentParser();p.add_argument('--out',type=Path,required=True);p.add_argument('--transform',action='store_true');a=p.parse_args();out=a.out.resolve()
if out.exists() or not out.is_relative_to((ROOT/'jobs').resolve()):raise ValueError('Fresh owned output required')
out.mkdir(parents=True)
from runpy import run_path
names=tuple(run_path(str(ROOT/'src/arrival_runtime_blob.py'))['SOURCE_SHA256'])
for n in names:
    s=(ROOT/'src/runtime'/n).read_text('utf-8-sig')
    if a.transform:
        from poll_linear_ready import transform
        s=transform(n,s)
    if n=='ArrivalMargin.cs':
        if 'FailureOnSimulationThread(' not in s:raise ValueError('Simulation-owned linear validation absent from runtime')
        s=s.replace('public static partial class CIM2ArrivalMargin {','public static partial class CIM2ArrivalMargin { public static int ReadyVisits;',1)
        needle='for (int i=index==0 ? 0 : 1; i<=index; i++) {';assert s.count(needle)==1;s=s.replace(needle,needle+'ReadyVisits++;')
    (out/n).write_text(s,'utf-8')
test=r'''
using System;using S=PathManager.Segment;
class Stop:IStopData {public bool Allowed;public bool CanStopHere(){return Allowed;}public int GetQuality(){return 100;}}
public static partial class CIM2ArrivalMargin {
 static void Check(bool v,string message){if(!v)throw new Exception(message);}
 static LineData Make(GameState state,int size){var l=new LineData(){m_gameState=state,m_active=true,m_complete=true,m_stops=new LineData.Stop[size]};
  for(int i=0;i<size;i++)l.m_stops[i]=new LineData.Stop(){m_stop=new Stop(),m_timeOffset=i*600000000L,m_segment=new TransportPathSegment(){m_line=l,m_stopIndex=i}};
  l.m_timeTables=new LineData.TimeTable[]{new LineData.TimeTable(){m_activeDays=127,m_rows=new LineData.TimeTableRow[]{new LineData.TimeTableRow(){m_departure=8*60*600000000L},new LineData.TimeTableRow(){m_departure=(8*60+15)*600000000L}}}};return l;
 }
 public static void Main(){
  var state=new GameState(){m_simulationTime=new DateTime(2013,6,4,7,50,0),m_frameTimeSpan=300000,m_citizenSpeed=80};
  var line=Make(state,65);var path=new S[63];for(int i=0;i<path.Length;i++)path[i]=line.m_stops[i+1].m_segment;
  var action=new PathManager.PathFindAction(){m_result=path};ReadyVisits=0;int expected=Failure(action,180,45),oldVisits=ReadyVisits;
  ReadyVisits=0;int actual=FailureOnSimulationThread(action,180,45),newVisits=ReadyVisits;
  Check(expected==-1 && actual==expected,"long complete ride changed");Check(oldVisits>1000 && newVisits<10,"repeated prefix scan retained");
  action.CIM2_TransitJob=new TransitJob();
  Check(Failure(action,180,45)==-1,"could not warm the real boarding memo");
  line.m_stops[1].m_pathDirty=true;
  Check(Failure(action,180,45)==0 && FailureOnSimulationThread(action,180,45)==0,"cached boarding must not replace the initial Ready(next) proof after an edit");
  line.m_stops[1].m_pathDirty=false;
  Check(FailureOnSimulationThread(action,180,45)==-1,"per-call prefix proof leaked across edits");
  var rng=new Random(381441);int checks=0;
  for(int c=0;c<20000;c++){
   var a=Make(state,rng.Next(3,14));var b=Make(state,rng.Next(3,14));
   foreach(var l in new LineData[]{a,b})for(int i=0;i<l.m_stops.Length;i++){
    var stop=l.m_stops[i];stop.m_timeOffset=(rng.Next(10)-1)*600000000L;stop.m_pathDirty=rng.Next(9)==0;
    stop.m_stop=rng.Next(6)==0?null:new Stop(){Allowed=rng.Next(2)==0};if(rng.Next(24)==0)l.m_stops[i]=null;
   }
   path=new S[rng.Next(1,25)];TransportPathSegment prev=null;
   for(int i=0;i<path.Length;i++){
    var l=i>0 && rng.Next(4)!=0?prev.m_line:(rng.Next(2)==0?a:b);
    int slot=i>0 && l==prev.m_line && prev.m_stopIndex+2<l.m_stops.Length?prev.m_stopIndex+1:rng.Next(l.m_stops.Length-1);
    var node=new TransportPathSegment(){m_line=l,m_stopIndex=slot};path[i]=node;prev=node;
   }
   action=new PathManager.PathFindAction(){m_result=path};int gap=c%11==0?-1:180,buffer=c%17==0?-1:45;
   // Both calls see precisely the same current state; edits occur between calls.
   expected=Failure(action,gap,buffer);actual=FailureOnSimulationThread(action,gap,buffer);
   Check(expected==actual,"failure index differs at case "+c);checks++;
  }
  Console.WriteLine("PASS full validation indices="+checks+" long-line Ready prefix visits="+oldVisits+" -> "+newVisits);
 }
}
'''
(out/'Test.cs').write_text(test,'utf-8');managed=Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
exe=out/'Test.exe'
subprocess.run([str(Path(os.environ['WINDIR'])/'Microsoft.NET/Framework/v4.0.30319/csc.exe'),'/nologo','/noconfig','/nostdlib','/optimize+','/out:'+str(exe),*['/reference:'+str(managed/(n+'.dll')) for n in ('mscorlib','System')],*[str(out/n) for n in names],str(out/'Test.cs')],check=True)
subprocess.run([str(exe)],check=True)
