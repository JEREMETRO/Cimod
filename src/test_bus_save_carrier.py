"""Test the byte carrier against .NET 2 reference assemblies without Unity."""
import os
from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
source = root / "src/runtime/BusSaveCarrier.cs"
assert source.is_file(), "Bus save footer carrier is missing"
output = root / "jobs/test_workspace/bus-save-carrier"
output.mkdir(parents=True, exist_ok=True)
framework = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework"
framework2 = framework / "v2.0.50727"
exe = output / "BusSaveCarrierHarness.exe"
subprocess.run([
    str(framework / "v4.0.30319/csc.exe"), "/nologo", "/noconfig", "/nostdlib+",
    "/optimize+", "/target:exe", "/platform:x86", "/out:" + str(exe),
    "/reference:" + str(framework2 / "mscorlib.dll"),
    "/reference:" + str(framework2 / "System.dll"),
    str(source), str(root / "src/bus_save_carrier_harness.cs"),
], check=True)
subprocess.run([str(exe)], cwd=output, check=True, timeout=90)
