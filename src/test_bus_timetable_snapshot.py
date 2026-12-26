"""Verify line schedule snapshot round trips and bounded decoding on CLR 2.0."""

import os
from pathlib import Path
import subprocess
import sys
import unittest


SRC = Path(__file__).resolve().parent
WINDOWS = Path(os.environ.get("WINDIR", "C:/Windows"))


class BusTimetableSnapshotTests(unittest.TestCase):
    def test_snapshot_round_trip_and_corrupt_inputs(self):
        framework = WINDOWS / "Microsoft.NET/Framework"
        compiler = framework / "v4.0.30319/csc.exe"
        clr2 = framework / "v2.0.50727"
        sys.path.insert(0,str(SRC.parent / "tools"))
        from build_provenance import begin,finish
        archive,record = begin(SRC.parent,"bus-timetable-snapshot")
        harness = archive / "BusTimetableSnapshotHarness.exe"
        subprocess.run(
            [
                str(compiler),
                "/nologo",
                "/noconfig",
                "/nostdlib",
                "/langversion:3",
                "/warnaserror",
                f"/r:{clr2 / 'mscorlib.dll'}",
                f"/r:{clr2 / 'System.dll'}",
                f"/out:{harness}",
                str(SRC / "runtime/BusServiceCalendar.cs"),
                str(SRC / "runtime/BusTimetableConversion.cs"),
                str(SRC / "runtime/BusTimetableSnapshot.cs"),
                str(SRC / "bus_timetable_snapshot_harness.cs"),
            ],
            check=True,
        )
        finish(archive,record,[harness])
        result = subprocess.run(
            [str(harness)],
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=30,
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Bus timetable snapshot fixtures passed.", result.stdout)


if __name__ == "__main__":
    unittest.main()
