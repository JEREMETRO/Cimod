"""Verify standalone native bus path filters and original-IL injection anchors."""
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

SRC = Path(__file__).resolve().parent
FRAMEWORK = Path(os.environ.get("WINDIR", "C:/Windows")) / "Microsoft.NET/Framework"


class NativeBusRoutingTests(unittest.TestCase):
    def test_standalone_filters_preserve_ride_through_other_garages(self):
        with tempfile.TemporaryDirectory(prefix="native-bus-routing-") as work:
            harness = Path(work) / "BusNativeRoutingHarness.exe"
            subprocess.run(
                [str(FRAMEWORK / "v4.0.30319/csc.exe"), "/nologo", "/noconfig", "/nostdlib", "/langversion:3",
                 f"/r:{FRAMEWORK / 'v2.0.50727/mscorlib.dll'}", f"/out:{harness}",
                 str(SRC / "runtime/BusNativeRouting.cs"), str(SRC / "bus_native_routing_harness.cs")],
                check=True,
            )
            result = subprocess.run([str(harness)], capture_output=True, text=True, encoding="utf-8", errors="replace", timeout=30)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn("Native bus routing fixtures passed.", result.stdout)

    def test_native_insertion_targets_original_loop_arms(self):
        import clr

        clr.AddReference(str(SRC.parent / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
        from Mono.Cecil import AssemblyDefinition, MethodDefinition, MethodAttributes, ParameterDefinition, TypeAttributes, TypeDefinition
        from Mono.Cecil.Cil import Instruction, OpCodes
        from bus_native_routing import (
            PATH_SIGNATURE, ONBOARD_SIGNATURE, path_filter_anchors, onboard_filter_anchor,
            install_path_filters, install_onboard_filter,
        )

        assembly = AssemblyDefinition.ReadAssembly(str(SRC.parent / "data/test_Assembly-CSharp.dll"))
        try:
            module = assembly.MainModule
            helper = TypeDefinition("CIM2.Bus", "BusNativeRouting", TypeAttributes.Public, module.TypeSystem.Object)
            module.Types.Add(helper)
            segment = module.GetType("PathManager/Segment")
            transport = module.GetType("TransportPathSegment")
            for name, parameters in (("CanBoard", (segment,)), ("CanAlight", (segment,)),
                                     ("CanTraverse", (segment, segment)),
                                     ("CanContinue", (module.GetType("CitizenData"), transport, transport))):
                method = MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static, module.TypeSystem.Boolean)
                for parameter in parameters:
                    method.Parameters.Add(ParameterDefinition(parameter))
                helper.Methods.Add(method)
                method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1))
                method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))

            path = next(m for m in module.GetType("PathManager/PathFindAction").Methods if str(m.FullName) == PATH_SIGNATURE)
            anchors = path_filter_anchors(path)
            self.assertEqual(tuple(int(v.Index) for v in anchors[2][1]), (12, 10), "reverse loop loads predecessor then successor")
            calls = install_path_filters(path, helper)
            for call, ((fallthrough, skip), _, name) in zip(calls, anchors):
                self.assertEqual(str(call.Operand.Name), name)
                self.assertEqual(call.Next.OpCode, OpCodes.Brfalse)
                self.assertEqual(call.Next.Operand, skip)
                self.assertEqual(call.Next.Next, fallthrough)

            onboard = next(m for m in module.GetType("CitizenData").Methods if str(m.FullName) == ONBOARD_SIGNATURE)
            (branch, leave), _ = onboard_filter_anchor(onboard)
            original_continuation = branch.Operand
            branch.OpCode = OpCodes.Bne_Un
            with self.assertRaisesRegex(RuntimeError, "continuation anchor"):
                install_onboard_filter(onboard, helper)
            branch.OpCode = OpCodes.Beq
            call = install_onboard_filter(onboard, helper)
            self.assertEqual(branch.Operand, call.Previous.Previous.Previous)
            self.assertEqual(branch.Operand.OpCode, OpCodes.Ldarg_0, "reads the actual onboard citizen")
            self.assertEqual(call.Next.Operand, leave, "uses native non-continuation branch")
            self.assertEqual(call.Next.Next, original_continuation)
        finally:
            assembly.Dispose()


if __name__ == "__main__":
    unittest.main()
