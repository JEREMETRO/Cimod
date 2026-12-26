"""Real selector: preserve fare/quality versus transfer tradeoffs inside 20%."""
from pathlib import Path
import argparse,os,subprocess
ROOT=Path(__file__).resolve().parents[2]
p=argparse.ArgumentParser();p.add_argument('--runtime-root',type=Path,default=ROOT/'src/runtime');p.add_argument('--out',type=Path,required=True);a=p.parse_args();out=a.out.resolve();runtime=a.runtime_root.resolve()
if out.exists() or not out.is_relative_to((ROOT/'jobs').resolve()):raise ValueError('Fresh owned output required')
out.mkdir(parents=True)
test=r'''
using System;
public static partial class CIM2ArrivalMargin {
 static void Check(bool x,string s){if(!x){Console.Error.WriteLine("FAIL "+s);Environment.Exit(1);}}
 static int Draw(int minutes,ulong directRaw,ulong transferRaw,ulong directWalk,ulong transferWalk){
  const long M=600000000L;const uint penalty=819200;
  var state=new GameState(){m_frameTimeSpan=300000,m_citizenSpeed=80};long origin=new DateTime(2013,6,4).Ticks;
  var a=new TransportPathSegment(){m_line=new LineData(){m_objectID=41},m_stopIndex=1};
  var b=new TransportPathSegment(){m_line=new LineData(){m_objectID=42},m_stopIndex=1};
  int slower=0;
  for(int seed=0;seed<1200;seed++){
   var action=new PathManager.PathFindAction(){m_groupPenalty=penalty};var work=new TimedSearchWork(){Action=action,Origin=origin,State=state,CandidatePercent=20};
   var direct=new SearchLabel(){Node=a,Groups=1,TimedBoardings=1,TimedRideTicks=30*M,Preference=directRaw,Walking=directWalk,Time=origin+30*M,Tie=SearchTie((ulong)seed,a)};
   var transfer=new SearchLabel(){Node=b,Groups=2,TimedBoardings=2,TimedRideTicks=minutes*M,Preference=SearchAdd(transferRaw,penalty),Walking=transferWalk,Time=origin+minutes*M,Tie=SearchTie((ulong)seed,b)};
   direct.Cost=SearchAdd(TimedProxy(30*M,state),direct.Preference);transfer.Cost=SearchAdd(TimedProxy(minutes*M,state),transfer.Preference);
   Check(transfer.Cost<=CandidateBound(direct.Cost,20),"fixture must exercise dominance inside the unchanged score band");
   AddTimedCandidate(work,direct,0,direct.Time,direct.Cost);AddTimedCandidate(work,transfer,0,transfer.Time,transfer.Cost);
   int egress;var chosen=SelectTimedChoice(work,out egress);Check(chosen==direct||chosen==transfer,"eligible choice lost");
   if(chosen==transfer)slower++;
  }
  return slower;
 }
 static void CheckFullNodeReplacement(bool atWorst){
  var a=new PathManager.PathFindAction();
  var work=new TimedSearchWork(){Action=a,State=new GameState(){m_frameTimeSpan=300000,m_citizenSpeed=80},Labels=new SearchLabelMap(),Heap=new SearchHeap()};
  var node=new TransportPathSegment(){m_line=new LineData(){m_objectID=44},m_stopIndex=1};int allocated=0;
  for(int i=1;i<=MaxTimedLabelsPerNode;i++)TimedRelax(work,node,null,i*600000000L,20,0,2,0,ref allocated);
  var previousWorst=work.Labels[node];long time=atWorst?previousWorst.Time:600000000L;
  TimedRelax(work,node,null,time,atWorst?20UL:10UL,0,1,0,ref allocated);
  int live=0;bool better=false;
  for(var label=work.Labels[node];label!=null;label=label.Peer)if(!label.Obsolete){live++;if(label.Time==time&&label.Groups==1)better=true;}
  Check(live==MaxTimedLabelsPerNode&&better&&(atWorst||!previousWorst.Obsolete),"full node must use the dominated slot without evicting an unrelated arrival or rejecting an equal-cost improvement");
 }
 public static void Main(){
  CheckFullNodeReplacement(false);CheckFullNodeReplacement(true);
  var state=new GameState(){m_frameTimeSpan=300000,m_citizenSpeed=80};ulong unit=TimedProxy(600000000L,state);
  int mixed=Draw(35,7*unit,0,10000,10000);
  Check(mixed>40 && mixed<600,"35-minute one-transfer affordable/quality-favored route must retain a meaningful probability against 30-minute direct");
  Check(Draw(35,40*unit,40*unit,10000,10000)==0,"useless slower extra transfer must remain dominated");
  int walking=Draw(35,40*unit,40*unit,60000,10000);Check(walking>0 && walking<600,"less walking is a real tradeoff");
  Check(Draw(36,7*unit,0,10000,10000)==0,"exact 20-percent slower route must remain outside the strict time band");
  Console.WriteLine("PASS 30-minute direct versus affordable 35-minute one-transfer: "+(1200-mixed)+"/"+mixed+"; useless transfer excluded; walking tradeoff="+walking+"; strict 20-percent boundary");
 }
}
'''
(out/'Test.cs').write_text(test,'utf-8');managed=Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed');exe=out/'Test.exe'
from runpy import run_path
names=tuple(run_path(str(ROOT/'src/arrival_runtime_blob.py'))['SOURCE_SHA256'])
compiler = [str(Path(os.environ['WINDIR'])/'Microsoft.NET/Framework/v4.0.30319/csc.exe'),'/nologo','/noconfig','/nostdlib','/optimize+',
            *['/reference:'+str(managed/(n+'.dll')) for n in ('mscorlib','System')]]
for source, binary in [(out/'Test.cs',exe), (Path(__file__).with_name('TimedFrontierCases.cs'),out/'Frontier.exe')]:
    subprocess.run([*compiler,'/out:'+str(binary),*[str(runtime/n) for n in names],str(source)],check=True)
    subprocess.run([str(binary)],check=True)
