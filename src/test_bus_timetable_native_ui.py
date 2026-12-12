"""Compile the timetable window and exercise its edit/preview formats against the original game assemblies."""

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
OUTPUT = ROOT / "jobs/test_workspace/bus-timetable-native-ui"


def main() -> None:
    sys.path.insert(0,str(ROOT / 'tools'))
    from build_provenance import begin,finish
    output,provenance=begin(ROOT,'native-ui-test')
    original = ROOT / "data/test_Assembly-CSharp.dll"
    names = ("BusServiceCalendar.cs", "BusTimetableText.cs", "BusTimetableWindow.cs", "BusTimetablePreview.cs")
    sources = [ROOT / "src/runtime" / name for name in names]
    for source in sources:
        assert source.is_file(), f"Missing timetable UI implementation: {source.name}"

    harness = output / "BusTimetableNativeUiHarness.exe"
    refs = [MANAGED / (name + ".dll") for name in ("mscorlib", "System", "UnityEngine")]
    subprocess.run([
        str(COMPILER), "/nologo", "/noconfig", "/nostdlib", "/target:exe", "/codepage:65001",
        f"/out:{harness}", *(f"/reference:{path}" for path in [original, *refs]),
        *map(str, sources), str(ROOT / "src/bus_timetable_native_ui_harness.cs"),
    ], check=True)
    shutil.copy2(original, output / "Assembly-CSharp.dll")
    shutil.copy2(MANAGED / "UnityEngine.dll", output / "UnityEngine.dll")
    finish(output,provenance,[harness])
    subprocess.run([str(harness)], check=True, cwd=output, timeout=45)


if __name__ == "__main__":
    main()
