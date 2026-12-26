"""Exercise game adapters against the original managed game types without launching Unity."""

import os
from pathlib import Path
import shutil
import subprocess
import sys


ROOT = Path(__file__).resolve().parents[1]
MANAGED = Path(os.environ.get(
    "CIM2_ORIGINAL_MANAGED",
    r"D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed",
))
COMPILER = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"



def main() -> None:
    sources = [
        "BusServiceCalendar", "BusTimetableConversion", "BusDualDispatch", "BusDepotTransfer", "BusVehicleNeeds",
        "BusTimetableWindow", "BusTimetablePreview", "BusTimetableSnapshot", "BusSaveCarrier",
        "BusGameAdapter", "BusSnapshotAdapter", "BusTimetableSync", "BusTimetableTemplates",
        "BusTimetableText", "BusVehicleCondition", "BusNativeRouting",
    ]
    original = ROOT / "data/test_Assembly-CSharp.dll"
    sys.path.insert(0, str(ROOT / "tools"))
    from build_provenance import begin, finish

    output, provenance = begin(ROOT, "bus-game-adapter")
    harness = output / "BusGameAdapterHarness.exe"
    refs = [original, *(MANAGED / (name + ".dll") for name in ("mscorlib", "System", "UnityEngine"))]
    subprocess.run([
        str(COMPILER), "/nologo", "/noconfig", "/nostdlib", "/target:exe", "/langversion:3", "/codepage:65001",
        f"/out:{harness}", *(f"/reference:{path}" for path in refs),
        *(str(ROOT / "src/runtime" / (name + ".cs")) for name in sources),
        str(ROOT / "src/bus_game_adapter_harness.cs"),
    ], check=True)
    shutil.copy2(original, output / "Assembly-CSharp.dll")
    for name in ("UnityEngine", "Assembly-CSharp-firstpass", "SteamworksManaged", "Ionic.Zlib"):
        shutil.copy2(MANAGED / (name + ".dll"), output / (name + ".dll"))
    finish(output, provenance, [harness])
    subprocess.run([str(harness)], check=True, cwd=output, timeout=60)


if __name__ == "__main__":
    main()
