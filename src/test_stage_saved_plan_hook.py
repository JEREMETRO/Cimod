"""The load-time check runs after native deserialization and is reversible."""
from pathlib import Path
import unittest
from unittest.mock import patch
import clr

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
import stage_transit_patch as stage


class SavedPlanHookTests(unittest.TestCase):
    def setUp(self):
        self.assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
        self.addCleanup(self.assembly.Dispose)
        self.module = self.assembly.MainModule
        owner = next(t for t in self.module.Types if str(t.FullName) == 'CitizenData')
        self.method = next(m for m in owner.Methods if str(m.Name) == 'AfterDeserialize')

    def test_load_completion_is_a_verified_target(self):
        self.assertIn((self.method, 'InspectSavedPlan'), stage._targets(self.module))

    def test_load_completion_rejects_unowned_async_blocks(self):
        from Mono.Cecil.Cil import Instruction as I, OpCodes as O
        il = self.method.Body.GetILProcessor()
        anchor = self.method.Body.Instructions[0]
        for instruction in [I.Create(O.Ldstr, 'CIM2_ASYNC_BEGIN'), I.Create(O.Pop),
                            I.Create(O.Nop), I.Create(O.Ldstr, 'CIM2_ASYNC_END'), I.Create(O.Pop)]:
            il.InsertBefore(anchor, instruction)
        with self.assertRaises(RuntimeError):
            stage.inspect_stage_transit(self.module)

    def test_released_helper_keeps_its_own_native_access_contract(self):
        from stage_v4_blob import BLOB
        from Mono.Cecil.Cil import Instruction as I, OpCodes as O
        with patch('stage_runtime_blob.BLOB', BLOB):
            stage.install_stage_transit(self.module)
        # A future runtime can use a different set of private native members.
        # That must neither invalidate the released helper nor weaken its pins.
        with patch('stage_hook_signatures.ACCESS', ()), patch('stage_hook_signatures.ACCESS_NATIVE', {}):
            self.assertTrue(stage.inspect_stage_transit(self.module))
            stop = next(m for m in self.method.DeclaringType.Methods if str(m.Name) == 'SetCurrentStop')
            changed = I.Create(O.Nop)
            stop.Body.Instructions.Insert(0, changed)
            try:
                with self.assertRaises(RuntimeError):
                    stage.inspect_stage_transit(self.module)
            finally:
                stop.Body.Instructions.Remove(changed)
            self.assertTrue(stage.remove_stage_transit(self.module))

    def test_install_after_base_and_remove_preserves_native_method(self):
        original = stage.fingerprint(self.method), stage.method_shape(self.method)
        stage.install_stage_transit(self.module)
        blocks = stage._blocks(self.method)
        self.assertEqual(len(blocks), 1)
        block = blocks[0]
        self.assertEqual(str(block[0].Previous.Operand), 'System.Void OwnerBase::AfterDeserialize(DataSerializer)')
        self.assertEqual(str(block[-1].Next.OpCode), 'ret')
        self.assertEqual([str(i.OpCode) for i in block[2:-2]], ['ldarg.0', 'call'])
        self.assertEqual(str(block[3].Operand), 'System.Void CIM2StageTransit::InspectSavedPlan(CitizenData)')
        self.assertTrue(stage.inspect_stage_transit(self.module))
        stage.remove_stage_transit(self.module)
        self.assertEqual((stage.fingerprint(self.method), stage.method_shape(self.method)), original)

    def test_load_hook_moved_before_base_is_rejected(self):
        stage.install_stage_transit(self.module)
        block = stage._blocks(self.method)[0]
        il = self.method.Body.GetILProcessor()
        for instruction in block:
            il.Remove(instruction)
        first = self.method.Body.Instructions[0]
        for instruction in block:
            il.InsertBefore(first, instruction)
        with self.assertRaises(RuntimeError):
            stage.inspect_stage_transit(self.module)


if __name__ == '__main__':
    unittest.main(verbosity=2)
