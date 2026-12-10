"""Run the bus calendar fixtures with the CLR 2.0 class library."""

import os
from pathlib import Path
import subprocess
import sys
import unittest


SRC = Path(__file__).resolve().parent
WINDOWS = Path(os.environ.get("WINDIR", "C:/Windows"))


class BusServiceCalendarTests(unittest.TestCase):
    def test_calendar_and_legacy_conversion(self):
        framework = WINDOWS / "Microsoft.NET/Framework"
        compiler = framework / "v4.0.30319/csc.exe"
        runtime = framework / "v2.0.50727/mscorlib.dll"
        sys.path.insert(0, str(SRC.parent / "tools"))
        from build_provenance import begin, finish

        output, provenance = begin(SRC.parent, "bus-calendar-test")
        harness = output / "BusCalendarHarness.exe"
        subprocess.run(
            [
                str(compiler),
                "/nologo",
                "/noconfig",
                "/nostdlib",
                "/langversion:3",
                "/warnaserror",
                f"/r:{runtime}",
                f"/out:{harness}",
                str(SRC / "runtime/BusServiceCalendar.cs"),
                str(SRC / "runtime/BusTimetableConversion.cs"),
                str(SRC / "bus_calendar_harness.cs"),
            ],
            check=True,
        )
        finish(output, provenance, [harness])
        result = subprocess.run(
            [str(harness)], capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=30
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Bus service calendar fixtures passed.", result.stdout)


if __name__ == "__main__":
    unittest.main()
