"""Exercise the published-only Stage selector with controlled directed distances."""
import os
from pathlib import Path
import subprocess
import sys


root = Path(__file__).resolve().parents[1]
runtime = root / "src" / "runtime"
sys.path.insert(0, str(root / "tools"))
from build_provenance import begin, finish

output, provenance = begin(root, "stage-published-alight-clr")
compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"
executable = output / "stage-published-alight.exe"
sources = ("StageContracts.cs", "StageTransitRuntime.cs", "TransitTimingShared.cs", "BusRoutingBridge.cs")
subprocess.run(
    [str(compiler), "/nologo", "/define:STAGE_TIMING", "/platform:x86", "/optimize+",
     f"/out:{executable}", *(str(runtime / source) for source in sources),
     str(root / "src" / "stage_published_alight_harness.cs")],
    check=True,
)
subprocess.run([str(executable)], check=True, timeout=60)
finish(output, provenance, [executable])
