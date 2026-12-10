"""Compile production independent Stage timing and execute meaningful counterexamples."""
from pathlib import Path
import subprocess
ROOT=Path(__file__).resolve().parents[1]
out=ROOT/'jobs/test_workspace/stage-timing';out.mkdir(parents=True,exist_ok=True)
exe=out/'stage-timing.exe'
sources=[ROOT/'src/runtime/StageContracts.cs',ROOT/'src/runtime/StageTransitRuntime.cs']
sources.append(ROOT/'src/runtime/BusRoutingBridge.cs')
shared=ROOT/'src/runtime/TransitTimingShared.cs'
if shared.exists():sources.append(shared)
subprocess.run(['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe','/nologo','/define:STAGE_TIMING','/platform:x86','/optimize+','/out:'+str(exe),*map(str,sources),str(ROOT/'src/stage_timing_harness.cs')],check=True)
subprocess.run([str(exe)],check=True,timeout=45)
