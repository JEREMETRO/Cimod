"""Compile and exercise the production boarding selector with directed distance receipts."""
import argparse
import os
from pathlib import Path
import subprocess
import sys


root = Path(__file__).resolve().parents[1]
runtime = root / 'src/runtime'
sys.path.insert(0, str(root / 'tools'))
from build_provenance import begin, finish

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--verify-old-transfer-timing", action="store_true")
args = parser.parse_args()
stage = "nearby-alight-clock-regression" if args.verify_old_transfer_timing else "nearby-alight-clr"
output, provenance = begin(root, stage)
csc = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
runtime_source = runtime / 'StageTransitRuntime.cs'
service_source = output / 'ServiceStageTransitRuntime.cs'
runtime_text = runtime_source.read_text(encoding='utf-8-sig')
options = 'return (180<<1)|(45<<12);'
if runtime_text.count(options) != 1:
    raise RuntimeError('Could not select the isolated service-aware variant')
service_source.write_text(runtime_text.replace(options, 'return 1|(180<<1)|(45<<12);'), encoding='utf-8')

executables = []
sources = (("default", runtime_source), ("service", service_source))
if args.verify_old_transfer_timing:
    previous_commit = "41bfa1a6abc91f67807cf64ee6fe33d14619c4c8"
    previous = output / "previous-StageTransitRuntime.cs"
    previous.write_bytes(subprocess.check_output(
        ["git","show",previous_commit + ":src/runtime/StageTransitRuntime.cs"], cwd=root))
    sources = (("previous", previous), ("current", runtime_source))
for label, source in sources:
    executable = output / ('nearby-alight-' + label + '.exe')
    subprocess.run([str(csc), '/nologo', '/define:STAGE_TIMING', '/platform:x86', '/optimize+',
                    f'/out:{executable}', str(runtime / 'StageContracts.cs'), str(source),
                    str(runtime / 'TransitTimingShared.cs'), str(runtime / 'BusRoutingBridge.cs'),
                    str(root / 'src/stage_nearby_alight_harness.cs')], check=True)
    if args.verify_old_transfer_timing:
        run = subprocess.run([str(executable), "same-alight-transfer-once"], capture_output=True,
                             text=True, timeout=60)
        (output / (label + ".log")).write_text(run.stdout + run.stderr, encoding="utf-8")
        if label == "previous":
            if not run.returncode or "transfer/fare decision differs" not in run.stdout:
                raise RuntimeError("The pre-change Stage did not reproduce the missed connection")
        else:
            run.check_returncode()
    else:
        subprocess.run([str(executable)], check=True, timeout=60)
    executables.append(executable)
logs = sorted(output.glob("*.log")) if args.verify_old_transfer_timing else []
finish(output, provenance, executables + logs)
