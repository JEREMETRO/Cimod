"""Run production stage code in an x86 CLR, without a rendered-game claim."""
from pathlib import Path
import subprocess
import hashlib
root=Path(__file__).resolve().parents[1]
from stage_runtime_blob import SOURCE_SHA256
for name,digest in SOURCE_SHA256.items():
    assert hashlib.sha256((root/'src/runtime'/name).read_bytes()).hexdigest()==digest
runtime=root/'src/runtime/StageTransitRuntime.cs'
assert runtime.is_file(), 'missing independent production stage runtime'
out=root/'jobs/test_workspace/stage';out.mkdir(parents=True,exist_ok=True)
exe=out/'stage-tests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe','/nologo',
    '/define:STAGE_TIMING','/platform:x86','/optimize+','/out:'+str(exe),str(root/'src/runtime/StageContracts.cs'),
    str(runtime),str(root/'src/runtime/TransitTimingShared.cs'),str(root/'src/runtime/BusRoutingBridge.cs'),str(root/'src/stage_transit_harness.cs')],check=True)
subprocess.run([str(exe)],check=True,timeout=60)
