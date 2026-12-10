"""Exercise native-formula projection and candidate eligibility with bounded model fixtures."""
import os
from pathlib import Path
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
def main():
    framework=Path(os.environ.get("WINDIR","C:/Windows"))/"Microsoft.NET/Framework"
    with tempfile.TemporaryDirectory(prefix="bus-condition-") as work:
        target=Path(work)/"ConditionHarness.exe"
        subprocess.run([str(framework/"v4.0.30319/csc.exe"),"/nologo","/noconfig","/nostdlib",
            "/langversion:3","/warnaserror","/r:"+str(framework/"v2.0.50727/mscorlib.dll"),
            "/r:"+str(framework/"v2.0.50727/System.dll"),"/out:"+str(target),
            str(ROOT/"src/runtime/BusVehicleCondition.cs"),
            str(ROOT/"src/bus_vehicle_condition_harness.cs")],check=True)
        result=subprocess.run([str(target)],capture_output=True,text=True,timeout=30,check=True)
        assert "Condition and continuation checks passed." in result.stdout
        print(result.stdout.strip())
if __name__=="__main__":main()
