"""POV prototype. Verify both the real managed game and the actual runtime with stubs."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

import pov_patch as pov
from simulation_optimization import method_digest, inspect_simulation_optimization, walk

ROOT = pov.ROOT
MANAGED = Path(os.environ.get(
    "CIM2_MANAGED_ROOT",
    r"D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed",
))


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def component_state(module):
    import autosave_patch
    import hidpi_patch
    import multiplayer_sync_patch
    import object_display_patch
    import stage_transit_patch

    return (
        inspect_simulation_optimization(module),
        autosave_patch.read_autosave(module),
        hidpi_patch.read_settings(module),
        multiplayer_sync_patch.inspect(module),
        object_display_patch.inspect(module),
        stage_transit_patch.inspect_stage_transit(module),
    )


def method(module, owner, name):
    match, = [m for m in module.GetType(owner).Methods if str(m.Name) == name]
    return match


class CameraTests(unittest.TestCase):
    def test_runtime(self):
        folder, record = pov._provenance().begin(ROOT, "pov-harness")
        compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"
        harness = ROOT / "src/pov_harness.cs"
        exe = folder / "pov_harness.exe"
        sources = [p for p in pov.SOURCES if p.name != "PovRoof.cs"]
        sources.append(ROOT / "src/pov_hud_harness.cs")
        record["dependencies"] = {p.name: digest(p) for p in (compiler, harness, *sources)}
        subprocess.run([str(compiler), "/nologo", "/optimize+", "/target:exe", "/codepage:65001",
                        f"/out:{exe}", str(harness), *map(str, sources)], check=True)
        pov._provenance().finish(folder, record, [exe])
        subprocess.run([str(exe)], check=True, timeout=20)

    def test_vanilla(self):
        self.verify_pair(ROOT / "data/test_Assembly-CSharp.dll", False)

    def test_components(self):
        stack = Path(os.environ.get("CIM2_POV_STACK", MANAGED / "Assembly-CSharp.dll"))
        self.verify_pair(stack, True)

    def verify_pair(self, source, stack):
        with tempfile.TemporaryDirectory(dir=ROOT / "jobs") as directory:
            folder = Path(directory)
            original = folder / "original.dll"
            patched = folder / "patched.dll"
            restored = folder / "restored.dll"
            original.write_bytes(source.read_bytes())
            record = pov.install(original, patched, MANAGED)
            self.assertEqual(record["patched_sha256"], digest(patched))
            self.assertEqual(record["original_sha256"], digest(source))
            self.assertEqual(record["source_sha256"], digest(pov.SOURCE))
            self.assertEqual(record["sources"], {p.name: digest(p) for p in pov.SOURCES})
            self.assertEqual(record, json.loads(Path(str(patched) + ".pov.json").read_text()))
            before = pov._load(original.read_bytes())
            after = pov._load(patched.read_bytes())
            try:
                self.verify_module(before.MainModule, after.MainModule, stack)
                from Mono.Cecil.Cil import Instruction, OpCodes
                for name in pov.SETTINGS:
                    code = method(before.MainModule, "SettingsDialog", name).Body.Instructions
                    code.Insert(0, Instruction.Create(OpCodes.Nop))
                    with self.assertRaisesRegex(RuntimeError, "settings callback"):
                        pov._check_original(before.MainModule)
                    code.RemoveAt(0)
                callback = method(before.MainModule, "CameraController", "OnPreCull")
                callback.Body.Instructions.Insert(0, Instruction.Create(OpCodes.Nop))
                with self.assertRaises(RuntimeError):
                    pov._check_original(before.MainModule)
            finally:
                before.Dispose()
                after.Dispose()
            pov.remove(patched, restored, original)
            self.assertEqual(restored.read_bytes(), source.read_bytes())
            with self.assertRaises(FileExistsError):
                pov.install(original, patched, MANAGED)
            with self.assertRaises(FileExistsError):
                pov.remove(patched, original, original)
            rejected = folder / "rejected.dll"
            with self.assertRaises(RuntimeError):
                pov.install(patched, rejected, MANAGED)
            with self.assertRaises(RuntimeError):
                pov.remove(patched, rejected, patched)
            patched.write_bytes(patched.read_bytes() + b"x")
            with self.assertRaises(RuntimeError):
                pov.remove(patched, rejected, original)
            Path(str(rejected) + ".cim2mod.json").write_text("{}")
            with self.assertRaises(FileExistsError):
                pov.install(original, rejected, MANAGED)
            self.assertFalse(rejected.exists())
            self.assertEqual(digest(original), digest(source))

    def verify_optional_dpi(self, module):
        import hidpi_patch as dpi
        from Mono.Cecil.Cil import Instruction, OpCodes
        self.assertTrue(dpi.read_settings(module)["enabled"])
        probe = method(module, pov.HELPER, "HudTypography")
        literal, = [i for i in probe.Body.Instructions if i.OpCode == OpCodes.Ldstr
                    and str(i.Operand) == dpi.HELPER]
        literal.Operand = dpi.HELPER + ".Other"
        try:
            with self.assertRaisesRegex(RuntimeError, "Unexpected HiDPI helper caller"):
                dpi.read_settings(module)
        finally:
            literal.Operand = dpi.HELPER
        for owner, ins in (
            (probe, Instruction.Create(OpCodes.Call, method(module, dpi.HELPER, "HiDpiActive"))),
            (probe, Instruction.Create(OpCodes.Ldstr, dpi.HELPER)),
            (method(module, pov.HELPER, "HudExit"), Instruction.Create(OpCodes.Ldstr, dpi.HELPER)),
        ):
            code = owner.Body.Instructions
            code.Insert(0, ins)
            code.Insert(1, Instruction.Create(OpCodes.Pop))
            try:
                with self.assertRaisesRegex(RuntimeError, "Unexpected HiDPI helper caller"):
                    dpi.read_settings(module)
            finally:
                code.RemoveAt(1)
                code.RemoveAt(0)

    def verify_module(self, before, after, stack):
        self.assertEqual([str(r) for r in before.AssemblyReferences],
                         [str(r) for r in after.AssemblyReferences])
        self.assertEqual({str(t.FullName) for t in after.Types} -
                         {str(t.FullName) for t in before.Types}, {pov.HELPER})
        for owner, names in (
            ("CameraController", ("Update", "LateUpdate", "OnPreRender", "HandleKeyEvents")),
            ("GameState", ("Update", "SimulationStep")),
            ("SettingsDialog", ("Start", "ApplySettings", "Update", "OnDestroy", "OnCancel")),
        ):
            for name in names:
                self.assertEqual(method_digest(method(before, owner, name)),
                                 method_digest(method(after, owner, name)))
        for owner, name, calls in (
            *(("CameraController", name, [bridge]) for name, bridge in pov.CALLBACKS.items()),
            *(("CameraController", name, ["MotionConsumesInput"]) for name in pov.INPUT_HOOKS),
            ("CameraController", "OnPreCull", ["Before"]),
            ("CameraController", "OnPostRender", ["After"]),
            ("ObjectManager", "UpdateGameObjects", ["BeginVisibility", "EndVisibility"]),
        ):
            body = method(after, owner, name).Body
            self.assertEqual([str(i.Operand.Name) for i in body.Instructions
                              if str(i.OpCode) == "call" and
                              str(i.Operand.DeclaringType) == pov.HELPER], calls)
            if owner == "ObjectManager":
                previous = method(before, owner, name).Body
                self.assertEqual(len(body.ExceptionHandlers), len(previous.ExceptionHandlers) + 1)
                self.assertTrue(any(str(h.HandlerType) == "Finally" and
                                    "EndVisibility" in str(h.HandlerStart.Operand)
                                    for h in body.ExceptionHandlers))
        if stack:
            result = component_state(before)
            self.assertTrue(result[0], "CIM2_POV_STACK must point to an optimized fixture")
            self.assertEqual(result, component_state(after))
            if result[2]["enabled"]:
                self.verify_optional_dpi(after)
        else:
            self.assertFalse(inspect_simulation_optimization(after))
            import hidpi_patch as dpi
            self.assertFalse(dpi.read_settings(after)["enabled"])
            # The timetable service must still import its src implementation
            # when the POV installer has been loaded in this Python process.
            import bus_timetable_patch as bus
            bus.apply(after, True)
            self.assertEqual(bus.inspect_version(after), "current")
            bus.apply(after, False)
            self.assertFalse(bus.inspect(after))
            self.assertIsNotNone(after.GetType(pov.HELPER))
        for t in walk(before.Types):
            if str(t.FullName).startswith("CIM2"):
                peer = after.GetType(str(t.FullName))
                self.assertEqual({str(m.FullName): method_digest(m) for m in t.Methods},
                                 {str(m.FullName): method_digest(m) for m in peer.Methods})

        from Mono.Cecil.Cil import OpCodes
        from System import Single
        refresh, destroy, keyboard = pov._detail_methods(after)
        cleanup = destroy.Body.Instructions
        self.assertEqual(str(cleanup[1].Operand.Name), "DetailRelease")
        cleanup.RemoveAt(0)
        cleanup.RemoveAt(0)
        click = method(after, "SelectionPanel", "OnCimodPov")
        self.assertEqual(str(click.Body.Instructions[2].Operand.Name), "DetailClick")
        key = keyboard.Body.Instructions
        self.assertEqual(str(key[1].Operand.Name), "ConsumeEscape")
        self.assertEqual(key[2].Operand, key[5])
        for _ in range(5):
            key.RemoveAt(0)
        instructions = refresh.Body.Instructions
        index, = [j for j, i in enumerate(instructions) if "CIM2PovCameraV1::DetailSpacing" in str(i.Operand)]
        self.assertEqual(instructions[index-1].OpCode, OpCodes.Ldarg_0)
        instructions.RemoveAt(index)
        instructions[index-1].OpCode = OpCodes.Ldc_R4
        instructions[index-1].Operand = Single(30)
        for edited in (refresh, destroy, keyboard):
            self.assertEqual(method_digest(edited), pov.DETAIL_METHODS[str(edited.FullName)])

        for name, digest in pov.SETTINGS.items():
            modified = method(after, "SettingsDialog", name)
            code = modified.Body.Instructions
            index, = [j for j, i in enumerate(code) if str(i.OpCode) == "call"
                      and str(i.Operand.DeclaringType) == pov.HELPER]
            self.assertEqual(str(code[index - 1].OpCode), "ldarg.0")
            if name == "Refresh":
                self.assertEqual(str(code[index].Operand.Name), "HudAttach")
                self.assertEqual(str(code[index + 1].OpCode), "ret")
            else:
                self.assertEqual(str(code[index].Operand.Name), "HudCommit")
                self.assertEqual(str(code[index - 2].Operand), "System.Void SettingsDialog::ApplySettings()")
            code.RemoveAt(index)
            code.RemoveAt(index - 1)
            self.assertEqual(method_digest(modified), digest)
        # Undo the insertions on the in-memory copy. A digest comparison
        # includes every branch target and boundary of the original handlers.
        from Mono.Cecil.Cil import OpCodes
        for owner, name, prefix in (
            *(("CameraController", name, 4) for name in pov.INPUT_HOOKS),
            ("CameraController", "OnPreCull", 6),
            ("CameraController", "OnPostRender", 2),
            ("ObjectManager", "UpdateGameObjects", 2),
        ):
            modified = method(after, owner, name)
            body = modified.Body
            code = body.Instructions
            if owner == "ObjectManager":
                body.ExceptionHandlers.RemoveAt(body.ExceptionHandlers.Count - 1)
                exit_op = code[code.Count - 1]
                for ins in code:
                    if ins.OpCode == OpCodes.Leave and ins.Operand == exit_op:
                        ins.OpCode = OpCodes.Ret
                        ins.Operand = None
                for _ in range(3):
                    code.RemoveAt(code.Count - 1)
            for _ in range(prefix):
                code.RemoveAt(0)
            self.assertEqual(method_digest(modified), method_digest(method(before, owner, name)))


if __name__ == "__main__":
    unittest.main(verbosity=2)
