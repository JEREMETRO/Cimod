"""Compile production timing sources; distinguish down, up, and precise ring tables."""
from pathlib import Path
import hashlib,json,subprocess
ROOT=Path(__file__).resolve().parents[1]
def git(*args):
 return subprocess.check_output(['git','-c','safe.directory='+ROOT.as_posix(),'-C',str(ROOT),*args],text=True).strip()
assert not git('status','--porcelain','--untracked-files=normal'), 'Commit source, docs and tests before building'
commit=git('rev-parse','HEAD'); version=(ROOT/'VERSION').read_text().strip()
out=ROOT/'jobs/directional-routing'/commit
out.mkdir(parents=True,exist_ok=True)
exe=out/'directional-harness.exe'
assert not exe.exists(), 'Never overwrite a build; preserve its commit and hash'
names=['Contracts.cs','ArrivalMargin.cs','AsyncTransit.cs','TransitSearch.cs','TransitTiming.cs','TransitTimingShared.cs','TransitTimedSearch.cs','TransitTimetableView.cs','TransitHeuristic.cs','TransitTopology.cs']
sources=[ROOT/'src/runtime'/name for name in names]
bridge=ROOT/'src/runtime/BusRoutingBridge.cs'
if bridge.exists():sources.append(bridge)
sources.append(ROOT/'src/directional_timetable_harness.cs')
command=['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe','/nologo','/platform:x86','/optimize+','/out:'+str(exe)]+list(map(str,sources))
subprocess.run(command,check=True)
result=subprocess.run([str(exe)],capture_output=True,text=True)
record={'commit':commit,'version':version,'artifact':str(exe),'sha256':hashlib.sha256(exe.read_bytes()).hexdigest(),'exit_code':result.returncode,'stdout':result.stdout,'stderr':result.stderr}
(out/'build.json').write_text(json.dumps(record,indent=2),encoding='utf-8')
print(result.stdout,flush=True);print(result.stderr,flush=True)
assert result.returncode==0, record
