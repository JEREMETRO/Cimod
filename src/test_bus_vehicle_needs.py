"""Exercise exact weekly vehicle occupancy against original game geometry."""
import os
from pathlib import Path
import shutil
import subprocess
import sys
import unittest

SRC = Path(__file__).resolve().parent
ROOT = SRC.parent
FRAMEWORK = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework"
MANAGED = Path(os.environ.get(
    "CIM2_TEST_MANAGED",
    r"D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed",
))


class BusVehicleNeedsTests(unittest.TestCase):
    def test_live_directional_timetable_and_native_road_durations(self):
        import clr

        clr.AddReference(str(ROOT / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
        from Mono.Cecil import AssemblyDefinition, FieldAttributes, FieldDefinition, MethodAttributes
        from Mono.Cecil.Cil import Instruction, OpCodes as O
        from bus_native_spawning import _bind, install_native_spawner
        from bus_runtime_import import merge_helpers

        sys.path.insert(0, str(ROOT / "tools"))
        from build_provenance import begin, finish
        output, provenance = begin(ROOT, "bus-vehicle-needs")
        game = ROOT / "data/test_Assembly-CSharp.dll"
        template = output / "Runtime.dll"
        native_game = output / "Assembly-CSharp.dll"
        compiler = [
            str(FRAMEWORK / "v4.0.30319/csc.exe"), "/nologo", "/noconfig", "/nostdlib+", "/langversion:3",
            f"/r:{FRAMEWORK / 'v2.0.50727/mscorlib.dll'}", f"/r:{FRAMEWORK / 'v2.0.50727/System.dll'}",
            f"/r:{MANAGED / 'UnityEngine.dll'}",
        ]
        inputs = [SRC / "runtime" / name for name in (
            "BusDualDispatch.cs", "BusServiceCalendar.cs", "BusDepotTransfer.cs", "BusVehicleNeeds.cs", "BusTimetableText.cs",
        )]
        subprocess.run(
            [*compiler, f"/r:{game}", "/target:library", f"/out:{template}", *map(str, inputs)],
            check=True,
        )
        target = AssemblyDefinition.ReadAssembly(str(game))
        compiled = AssemblyDefinition.ReadAssembly(str(template))
        try:
            module = target.MainModule
            merge_helpers(module, compiled)
            runtime = module.GetType("CIM2.Bus.BusDualDispatch")
            install_native_spawner(module, runtime)
            stub = next(m for m in runtime.Methods if str(m.Name) == "NativeSegmentLength")
            line = module.GetType("LineData")
            native = next(m for m in line.Methods if str(m.Name) == "CalculateSegmentLength")
            native.Attributes = ((native.Attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Assembly)
            _bind(module, stub, native)

            # Observe calls without altering the native leg lengths.
            calls = FieldDefinition("TestSegmentCalls", FieldAttributes.Public | FieldAttributes.Static,
                                    module.TypeSystem.Int32)
            line.Fields.Add(calls)
            original = native.Body.Instructions[0]
            il = native.Body.GetILProcessor()
            for instruction in (Instruction.Create(O.Ldsfld, calls), Instruction.Create(O.Ldc_I4_1),
                                Instruction.Create(O.Add), Instruction.Create(O.Stsfld, calls)):
                il.InsertBefore(original, instruction)
            target.Write(str(native_game))
        finally:
            target.Dispose()
            compiled.Dispose()
        for name in ("UnityEngine", "Assembly-CSharp-firstpass", "SteamworksManaged", "Ionic.Zlib"):
            shutil.copyfile(MANAGED / (name + ".dll"), output / (name + ".dll"))

        harness = output / "Harness.exe"
        subprocess.run(
            [*compiler, f"/r:{native_game}", "/target:exe", "/platform:x86", f"/out:{harness}",
             str(SRC / "bus_vehicle_needs_harness.cs")],
            check=True,
        )
        finish(output, provenance, [template, native_game, harness])
        result = subprocess.run(
            [str(harness)], cwd=output, capture_output=True, timeout=30, text=True, encoding="utf-8", errors="replace",
        )
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("Directional bus vehicle-needs fixtures passed.", result.stdout)


if __name__ == "__main__":
    unittest.main()
