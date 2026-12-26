"""Stress reference-key lookup with aligned hashes, collisions, resize and reuse."""
from pathlib import Path
import argparse,os,subprocess
ROOT=Path(__file__).resolve().parents[2]
p=argparse.ArgumentParser();p.add_argument('--out',type=Path,required=True);p.add_argument('--expect-mixed',action='store_true');a=p.parse_args()
out=a.out.resolve()
if not out.is_relative_to((ROOT/'jobs').resolve()):raise ValueError('Owned output required')
out.mkdir(parents=True,exist_ok=True)
search=(ROOT/'src/runtime/TransitSearch.cs').read_text('utf-8-sig')
before='while(Slots[slot]!=0 && !Object.ReferenceEquals(Entries[Slots[slot]-1].Node,node))slot=(slot+1)&mask;return slot;'
after='while(Slots[slot]!=0 && !Object.ReferenceEquals(Entries[Slots[slot]-1].Node,node)){TestLabelProbes++;slot=(slot+1)&mask;}TestLabelProbes++;return slot;'
assert search.count(before)==1
(out/'Search.cs').write_text(search.replace(before,after),'utf-8')
test=r'''
using System;
class AlignedNode:TransportPathSegment {public int Hash;public override int GetHashCode(){return Hash;}}
public static partial class CIM2ArrivalMargin {
 static long TestLabelProbes;
 static void Check(bool v,string s){if(!v){Console.Error.WriteLine("FAIL "+s);throw new Exception(s);}}
 public static void Main(){const int N=6400;var nodes=new AlignedNode[N];var table=new SearchLabelMap();
  for(int i=0;i<N;i++){nodes[i]=new AlignedNode(){Hash=i%3==0?int.MinValue+(i<<8):i<<8};table[nodes[i]]=new SearchLabel(){Node=nodes[i],Cost=(ulong)i};Check(table.Count==i+1,"aligned hashes merged distinct references");}
  for(int i=0;i<N;i++){Check(table[nodes[i]].Cost==(ulong)i,"resize lost aligned key");Check(table.Entries[i].Node==nodes[i],"hash changed entry discovery order");}
  for(int i=0;i<N;i++)table[nodes[i]]=new SearchLabel(){Node=nodes[i],Cost=(ulong)(i*2)};
  Check(table.Count==N,"replacement inserted a new key");for(int i=0;i<N;i++)Check(table[nodes[i]].Cost==(ulong)(i*2),"replacement changed another key");
  long alignedProbes=TestLabelProbes;
  table.Clear();Check(table.Count==0,"clear retained count");for(int i=0;i<N;i++)Check(table[nodes[i]]==null,"clear retained occupied bucket");
  for(int i=N-1;i>=0;i--)table[nodes[i]]=new SearchLabel(){Node=nodes[i],Cost=(ulong)i};
  for(int i=0;i<N;i++)Check(table.Entries[i].Node==nodes[N-1-i] && table[nodes[i]].Cost==(ulong)i,"reused map changed reference identity or entry order");
  var collision=new SearchLabelMap();var same=new AlignedNode[128];
  for(int i=0;i<same.Length;i++){same[i]=new AlignedNode(){Hash=7};collision[same[i]]=new SearchLabel(){Node=same[i],Cost=(ulong)i};}
  for(int i=0;i<same.Length;i++)Check(collision[same[i]].Cost==(ulong)i,"identical hash codes collapsed references");
  Check(collision[new AlignedNode(){Hash=7}]==null,"unknown colliding reference falsely found");
  Console.WriteLine("Aligned-hash total probes="+alignedProbes+" nodes="+N);
  __CHECK_MIXED__
  Console.WriteLine("PASS aligned/negative hashes, deliberate collisions, growth, replacement, clear and stable insertion order");
 }
}
'''.replace('__CHECK_MIXED__','Check(alignedProbes<N*32L,"aligned node hashes caused excessive probing");' if a.expect_mixed else '')
(out/'Test.cs').write_text(test,'utf-8');exe=out/'Test.exe'
from runpy import run_path
names=tuple(run_path(str(ROOT/'src/arrival_runtime_blob.py'))['SOURCE_SHA256'])
names=tuple(n for n in names if n != 'TransitSearch.cs')  # Replaced by the instrumented Search.cs.
managed=Path('D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed')
subprocess.run([str(Path(os.environ['WINDIR'])/'Microsoft.NET/Framework/v4.0.30319/csc.exe'),'/nologo','/noconfig','/nostdlib','/optimize+','/out:'+str(exe),
    *['/reference:'+str(managed/(n+'.dll')) for n in ('mscorlib','System')],*[str(ROOT/'src/runtime'/n) for n in names],str(out/'Search.cs'),str(out/'Test.cs')],check=True)
subprocess.run([str(exe)],check=True,timeout=60)
