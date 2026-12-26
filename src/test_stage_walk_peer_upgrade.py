"""Validate the known co-installed Stage upgrade and independent tamper refusals."""

from hashlib import sha256
import os
from pathlib import Path
import unittest


@unittest.skipUnless(os.environ.get('CIM2_STAGE_WALK_UPGRADE_SOURCE'), 'requires frozen Bus+MP+Stage fixture')
class StageWalkPeerUpgrade(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        import clr
        clr.AddReference(str(Path(__file__).resolve().parents[1]/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from Mono.Cecil import AssemblyDefinition

        cls.path = Path(os.environ['CIM2_STAGE_WALK_UPGRADE_SOURCE']).resolve()
        cls.read = staticmethod(AssemblyDefinition.ReadAssembly)

    def setUp(self):
        from arrival_patch import refresh_routing_runtime
        from simulation_optimization import remove_simulation_optimization

        self.original_sha = sha256(self.path.read_bytes()).digest()
        self.assembly = self.read(str(self.path))
        self.addCleanup(self.assembly.Dispose)
        self.addCleanup(lambda: self.assertEqual(sha256(self.path.read_bytes()).digest(), self.original_sha))
        self.module = self.assembly.MainModule
        self.assertTrue(remove_simulation_optimization(self.module))
        self.assertTrue(refresh_routing_runtime(self.module))

    def timing(self):
        from arrival_patch import routing_optimization_state
        from transit_budget import candidate_percent
        from transit_install import installed_transit_settings

        return installed_transit_settings(self.module), candidate_percent(self.module), routing_optimization_state(self.module)

    def bus_frame(self):
        from simulation_optimization import _method

        return _method(self.module.GetType('ActionManager'), 'ApplyFrame')

    def test_known_stage_upgrade_keeps_bus_wrapper_and_routing_settings(self):
        from bus_timetable_patch import inspect as inspect_bus
        from stage_transit_patch import inspect_stage_transit, install_stage_transit, needs_upgrade

        config = self.timing()
        frame = self.bus_frame()
        body = frame.Body
        first = frame.Body.Instructions[0]
        self.assertEqual(frame.Body, body)
        self.assertEqual(frame.Body.Instructions[0], first)
        if needs_upgrade(self.module):
            self.assertTrue(install_stage_transit(self.module))
        stage=self.module.GetType('CIM2StageTransit')
        version=next(m for m in stage.Methods if str(m.Name)=='StageNearbyAlightWalkVersion')
        self.assertEqual([str(op.OpCode) for op in version.Body.Instructions],['ldc.i4.2','ret'])
        self.assertTrue(inspect_stage_transit(self.module))
        self.assertTrue(inspect_bus(self.module))
        self.assertFalse(needs_upgrade(self.module))
        self.assertEqual(self.timing(), config)
        self.assertEqual(frame.Body, body)
        self.assertEqual(frame.Body.Instructions[0], first)

    def test_independent_native_multiplayer_tamper_fails(self):
        from Mono.Cecil.Cil import Instruction, OpCodes
        from stage_transit_patch import inspect_stage_transit

        receive = next(method for method in self.module.GetType('RemotePlayer').Methods
                       if str(method.Name) == 'DataAvailable' and method.Parameters.Count == 3)
        receive.Body.GetILProcessor().InsertBefore(receive.Body.Instructions[0], Instruction.Create(OpCodes.Nop))
        config, frame = self.timing(), self.bus_frame()
        body, first = frame.Body, frame.Body.Instructions[0]
        with self.assertRaisesRegex(RuntimeError, 'Unknown native multiplayer shape'):
            inspect_stage_transit(self.module)
        self.assertEqual(self.timing(), config)
        self.assertEqual(frame.Body, body)
        self.assertEqual(frame.Body.Instructions[0], first)

    def test_bus_hook_tamper_fails_before_native_view(self):
        from Mono.Cecil.Cil import OpCodes
        from stage_transit_patch import inspect_stage_transit

        frame = self.bus_frame()
        bad = next(instruction for instruction in frame.Body.Instructions
                   if str(getattr(instruction.Operand,'Name','')) == 'BeginFrame')
        bad.OpCode, bad.Operand = OpCodes.Nop, None
        config, body = self.timing(), frame.Body
        with self.assertRaisesRegex(RuntimeError, 'Bus timetable native/runtime contract changed'):
            inspect_stage_transit(self.module)
        self.assertEqual(self.timing(), config)
        self.assertEqual(frame.Body, body)
        self.assertEqual(bad.OpCode, OpCodes.Nop)


if __name__ == '__main__':
    unittest.main()
