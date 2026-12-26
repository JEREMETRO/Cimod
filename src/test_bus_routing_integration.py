"""Exercise the bus topology and board clock through the shared timing templates."""
import os
import hashlib
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
from arrival_runtime_blob import SOURCE_SHA256

SRC = Path(__file__).resolve().parent
FRAMEWORK = Path(os.environ.get("WINDIR", "C:/Windows")) / "Microsoft.NET/Framework"
ARRIVAL = tuple(SOURCE_SHA256)
STAGE = ("StageContracts.cs", "StageTransitRuntime.cs", "TransitTimingShared.cs", "BusRoutingBridge.cs")


class BusRoutingIntegrationTests(unittest.TestCase):
    def test_arrival_and_stage_use_real_timing_and_topology_paths(self):
        sys.path.insert(0, str(SRC.parent / 'tools'))
        from build_provenance import begin, finish

        for name, digest in SOURCE_SHA256.items():
            self.assertEqual(hashlib.sha256((SRC / "runtime" / name).read_bytes()).hexdigest(), digest, name)
        archive, provenance = begin(SRC.parent, 'bus-routing-integration')
        artifacts = []
        with tempfile.TemporaryDirectory(prefix="bus-routing-integration-") as work:
            for stage in (False, True):
                with self.subTest(stage=stage):
                    harness = Path(work) / f"RoutingIntegration{stage}.exe"
                    defines = ["/define:STAGE_TIMING"] if stage else []
                    assembly = STAGE if stage else ARRIVAL
                    subprocess.run(
                        [str(FRAMEWORK / "v4.0.30319/csc.exe"), "/nologo", "/noconfig", "/nostdlib", *defines,
                         f"/r:{FRAMEWORK / 'v2.0.50727/mscorlib.dll'}", f"/r:{FRAMEWORK / 'v2.0.50727/System.dll'}",
                         f"/out:{harness}", *(str(SRC / "runtime" / name) for name in assembly),
                         str(SRC / "bus_routing_integration_harness.cs")],
                        check=True,
                    )
                    artifacts.append(harness)
                    result = subprocess.run([str(harness)], capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=30)
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    self.assertIn("Bus routing integration fixtures passed.", result.stdout)
            finish(archive, provenance, artifacts)

    def test_released_routing_migrates_and_verifies_new_native_delegates(self):
        import clr

        root = SRC.parent
        clr.AddReference(str(root / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
        from Mono.Cecil import AssemblyDefinition, MethodImplAttributes
        import arrival_patch as arrival
        from arrival_legacy_029 import release_blob
        from bus_native_routing import verify_arrival_path_filters
        import stage_transit_patch as stage
        from transit_budget import candidate_percent, configure_candidate_percent, configure_search_strength
        from transit_install import ensure_routing_runtime, install_transit_guards

        assembly = AssemblyDefinition.ReadAssembly(str(root / "data/test_Assembly-CSharp.dll"))
        try:
            module = assembly.MainModule
            with patch.object(arrival, "BLOB", release_blob()):
                install_transit_guards(module, 7, True, 201, 67)
            configure_candidate_percent(module, 31)
            configure_search_strength(module, 389)
            native_template = stage._template
            with patch.object(stage, "_template", side_effect=lambda **kwargs: native_template(v5=True)):
                self.assertTrue(stage.install_stage_transit(module))
            self.assertEqual(arrival.routing_runtime_version(module), "0.2.9")
            self.assertTrue(stage.needs_upgrade(module))

            arrival_owner = module.GetType("CIM2ArrivalMargin")
            self.assertTrue(ensure_routing_runtime(module, False))
            self.assertEqual(module.GetType("CIM2ArrivalMargin"), arrival_owner)
            self.assertEqual(arrival.routing_runtime_version(module), "current")
            self.assertTrue(verify_arrival_path_filters(module))
            self.assertTrue(stage.needs_upgrade(module), "Stage v5 is still independently upgradeable")
            self.assertTrue(stage.install_stage_transit(module))
            self.assertFalse(stage.needs_upgrade(module))
            self.assertFalse(ensure_routing_runtime(module, True))
            self.assertEqual(candidate_percent(module), 31)
            for name, expected in (("CorrectedMaxLines", 7), ("SearchLimit", 389)):
                method = next(m for m in arrival_owner.Methods if str(m.Name) == name)
                self.assertEqual(int(method.Body.Instructions[0].Operand), expected)
            stage_owner = module.GetType(stage.HELPER)
            options = next(m for m in stage_owner.Methods if str(m.Name) == "TimingOptions")
            self.assertEqual(stage._timing_options(options), {"enabled": True, "gap": 201, "buffer": 67})

            # A CLR delegate method has an exact runtime signature and no IL body.
            # Changing that implementation metadata must invalidate each owner.
            for owner, inspect_runtime in ((arrival_owner, arrival.routing_runtime_version), (stage_owner, stage.inspect_stage_transit)):
                delegate = next(t for t in owner.NestedTypes if str(t.Name) == "BusBoardQuery")
                invoke = next(m for m in delegate.Methods if str(m.Name) == "Invoke")
                self.assertFalse(invoke.HasBody)
                original = invoke.ImplAttributes
                invoke.ImplAttributes = MethodImplAttributes.Native
                try:
                    with self.assertRaisesRegex(RuntimeError, "Missing Arrival runtime method body|修复组件校验失败"):
                        inspect_runtime(module)
                finally:
                    invoke.ImplAttributes = original
        finally:
            assembly.Dispose()

    def test_released_simulation_wrappers_are_rebased_after_arrival_upgrade(self):
        import clr

        root = SRC.parent
        clr.AddReference(str(root / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
        from Mono.Cecil import AssemblyDefinition
        import arrival_patch as arrival
        from arrival_legacy_029 import release_blob
        from bus_native_routing import verify_arrival_path_filters
        import simulation_optimization as simulation
        from transit_install import ensure_routing_runtime, install_transit_guards

        assembly = AssemblyDefinition.ReadAssembly(str(root / "data/test_Assembly-CSharp.dll"))
        try:
            module = assembly.MainModule
            with patch.object(arrival, "BLOB", release_blob()):
                install_transit_guards(module, 2, False, 180, 45)
            self.assertEqual(arrival.routing_runtime_version(module), "0.2.9")
            # Installing the simulation layer now migrates Arrival before
            # capturing the methods it will wrap and later restore.
            with patch.object(arrival, "refresh_routing_runtime", wraps=arrival.refresh_routing_runtime) as refresh:
                self.assertTrue(simulation.install(module))
                refresh.assert_called_once_with(module)
            self.assertTrue(simulation.inspect(module))
            self.assertEqual(arrival.routing_runtime_version(module), "current")
            self.assertTrue(verify_arrival_path_filters(module))
            self.assertFalse(ensure_routing_runtime(module, True))
            owner = module.GetType("CIM2ArrivalMargin")
            for native, wrapper in (("BoardFor", "BoardCached"), ("WindowActive", "Evaluate")):
                method = next(m for m in owner.Methods if str(m.Name) == native)
                self.assertTrue(any(str(getattr(i.Operand, "Name", "")) == wrapper for i in method.Body.Instructions))
            self.assertTrue(simulation.remove(module))
            self.assertFalse(simulation.inspect(module))
            self.assertEqual(arrival.routing_runtime_version(module), "current")
            self.assertTrue(verify_arrival_path_filters(module))
        finally:
            assembly.Dispose()


if __name__ == "__main__":
    unittest.main()
