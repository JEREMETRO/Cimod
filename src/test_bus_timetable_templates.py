"""Compile and exercise owned timetable-template CSV files against the game runtime references."""

import os
from pathlib import Path
import shutil
import subprocess
import tempfile


ROOT = Path(__file__).resolve().parents[1]
MANAGED = Path(os.environ.get(
    "CIM2_ORIGINAL_MANAGED",
    r"D:\Program Files (x86)\Steam\steamapps\common\Cities in Motion 2\CIM2_Data\Managed",
))
COMPILER = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"
OUTPUT = ROOT / "jobs/test_workspace/bus-timetable-templates"


def main() -> None:
    original = ROOT / "data/test_Assembly-CSharp.dll"
    names = ("BusServiceCalendar.cs", "BusTimetableText.cs", "BusTimetableWindow.cs", "BusTimetablePreview.cs", "BusTimetableTemplates.cs")
    sources = [ROOT / "src/runtime" / name for name in names]
    refs = [MANAGED / (name + ".dll") for name in ("mscorlib", "System", "UnityEngine")]
    OUTPUT.mkdir(parents=True, exist_ok=True)
    harness = OUTPUT / "BusTimetableTemplatesHarness.exe"
    subprocess.run([
        str(COMPILER), "/nologo", "/noconfig", "/nostdlib", "/target:exe", "/codepage:65001",
        f"/out:{harness}", *(f"/reference:{path}" for path in [original, *refs]),
        *map(str, sources), str(ROOT / "src/bus_timetable_templates_harness.cs"),
    ], check=True)
    shutil.copy2(original, OUTPUT / "Assembly-CSharp.dll")
    shutil.copy2(MANAGED / "UnityEngine.dll", OUTPUT / "UnityEngine.dll")
    with tempfile.TemporaryDirectory(dir=OUTPUT) as staging:
        subprocess.run([str(harness), str(Path(staging) / "Schedule")], check=True, cwd=OUTPUT, timeout=45)


if __name__ == "__main__":
    main()
