"""Run the production boarding selector against directed sidewalk fixtures."""
import os
from pathlib import Path
import subprocess
import tempfile


root = Path(__file__).resolve().parents[1]
runtime = root / 'src/runtime'
csc = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
contracts = (runtime / 'StageContracts.cs').read_text(encoding='utf-8')
# The stub makes the requested junction corner observable and contributes a
# two-metre crossing, including in the reverse direction.
native_curve = 'n=2;height=0;return new FixedVector3D();'
assert contracts.count(native_curve) == 1
contracts = contracts.replace(native_curve,
    'if(j.m_roads.Length==3)throw new System.IndexOutOfRangeException("invalid geometry");'
    'if((a!=0 || b!=7) && (a!=3 || b!=4))throw new System.IndexOutOfRangeException("invalid oriented corner");'
    'n=2;height=0;return new FixedVector3D(){x=pos*1024};')
with tempfile.TemporaryDirectory() as work:
    fixture = Path(work) / 'StageContracts.cs'
    fixture.write_text(contracts, encoding='utf-8')
    executable = Path(work) / 'nearby-alight.exe'
    runtime_source = runtime / 'StageTransitRuntime.cs'
    service_source = Path(work) / 'ServiceStageTransitRuntime.cs'
    runtime_text = runtime_source.read_text(encoding='utf-8')
    options = 'return (180<<1)|(45<<12);'
    assert runtime_text.count(options) == 1
    service_source.write_text(runtime_text.replace(options, 'return 1|(180<<1)|(45<<12);'), encoding='utf-8')
    for source in (runtime_source, service_source):
        subprocess.run([str(csc), '/nologo', '/define:STAGE_TIMING', '/platform:x86', '/optimize+',
                        f'/out:{executable}', str(fixture), str(source),
                        str(runtime / 'TransitTimingShared.cs'), str(runtime / 'BusRoutingBridge.cs'), str(root / 'src/stage_nearby_alight_harness.cs')],
                       check=True)
        subprocess.run([str(executable)], check=True, timeout=60)
