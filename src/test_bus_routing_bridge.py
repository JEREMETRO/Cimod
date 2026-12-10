"""Exercise the optional bus routing provider in both game timing templates."""

import itertools
import os
from pathlib import Path
import subprocess
import tempfile
import unittest


SRC = Path(__file__).resolve().parent
WINDOWS = Path(os.environ.get("WINDIR", "C:/Windows"))


class BusRoutingBridgeTests(unittest.TestCase):
    def test_optional_provider_modes(self):
        framework = WINDOWS / "Microsoft.NET/Framework"
        compiler = framework / "v4.0.30319/csc.exe"
        clr2 = framework / "v2.0.50727/mscorlib.dll"
        variants = itertools.product(("", "STAGE_TIMING"), ("", "GOOD_CORE", "BROKEN_CORE"))
        with tempfile.TemporaryDirectory(prefix="bus-routing-bridge-") as work:
            for timing, provider in variants:
                with self.subTest(timing=timing or "Arrival", provider=provider or "absent"):
                    harness = Path(work) / f"Bridge_{timing}_{provider}.exe"
                    defines = [f"/define:{symbol}" for symbol in (timing, provider) if symbol]
                    subprocess.run(
                        [
                            str(compiler),
                            "/nologo",
                            "/noconfig",
                            "/nostdlib",
                            "/langversion:3",
                            "/warnaserror",
                            *defines,
                            f"/r:{clr2}",
                            f"/out:{harness}",
                            str(SRC / "runtime/BusRoutingBridge.cs"),
                            str(SRC / "bus_routing_bridge_harness.cs"),
                        ],
                        check=True,
                    )
                    result = subprocess.run(
                        [str(harness)],
                        capture_output=True,
                        text=True,
                        encoding="utf-8",
                        errors="replace",
                        timeout=30,
                    )
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    self.assertIn("Bus routing bridge fixtures passed.", result.stdout)


if __name__ == "__main__":
    unittest.main()
