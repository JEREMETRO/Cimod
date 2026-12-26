"""A complete walking table is a routing prerequisite even without simulation optimizations."""
from pathlib import Path
import unittest
import clr

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import OpCodes
from System.IO import MemoryStream
from arrival_patch import bind_routing_optimization, routing_optimization_state
from transit_install import install_transit_guards
from loading_walk_native import loading_calls, CONTRACT_METHOD
import simulation_optimization as component


class RoutingWalkPreparation(unittest.TestCase):
    def setUp(self):
        assembly = AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
        self.addCleanup(assembly.Dispose)
        self.m = assembly.MainModule
        install_transit_guards(self.m, 0, True, 180, 30)
        bind_routing_optimization(self.m, True)

    def test_preparation_is_scoped_to_active_routing(self):
        bind_routing_optimization(self.m, False)
        self.assertFalse(component.install_walk_preparation(self.m))
        self.assertEqual(loading_calls(self.m), ([], [], []))
        self.assertIsNone(component._proof(self.m))

    def test_off_reopens_without_timed_workers_or_recovery_and_reverses(self):
        def observed(m):
            return {name:component._helper_shape(m.GetType(name)) for name in
                    ('PathManager','GameState','LoadingBar','ThreadHelper','LineData','RoadData',
                     'StopData','TransportManager','SessionData','CIM2ArrivalMargin')}
        from simulation_path_liveness import migrate_shared_guard
        migrate_shared_guard(self.m)
        before = observed(self.m)
        self.assertTrue(component.install_walk_preparation(self.m))
        self.assertFalse(component.install_walk_preparation(self.m))
        stream = MemoryStream()
        self.addCleanup(stream.Dispose)
        self.m.Write(stream)
        stream.Position = 0
        copy = AssemblyDefinition.ReadAssembly(stream)
        self.addCleanup(copy.Dispose)
        m = copy.MainModule
        self.assertTrue(routing_optimization_state(m))
        self.assertFalse(component.inspect(m))
        self.assertFalse(component.requires_upgrade(m))
        for name in (*component.HELPERS, component.RECOVERY):
            self.assertIsNone(m.GetType(name))
        self.assertEqual(loading_calls(m), (['ObserveWalkLoading','AdvanceBeforeGameStart'],
                                           ['KeepWalkLoadingScreen','ShowWalkLoadingProgress'], []))
        self.assertTrue(component._method(m.GetType('PathManager'), CONTRACT_METHOD).IsStatic)
        gate = component._method(component._types(m)['PathManager/Layer'],'CIM2_ParallelMultiplayer')
        self.assertEqual([str(i.OpCode) for i in gate.Body.Instructions], ['volatile.', 'ldsfld', 'ret'])
        self.assertEqual(observed(m)['CIM2ArrivalMargin'], before['CIM2ArrivalMargin'])
        self.assertTrue(component.remove(m))
        self.assertEqual(before, observed(m))
        self.assertFalse(component.remove(m))

    def test_walk_contract_tampering_is_rejected_even_if_switch_is_off(self):
        component.install_walk_preparation(self.m)
        contract = component._method(self.m.GetType('PathManager'), CONTRACT_METHOD)
        contract.Body.Instructions[0].OpCode = OpCodes.Ldc_I4_0
        with self.assertRaises(RuntimeError):
            component.inspect(self.m)
        with self.assertRaises(RuntimeError):
            component.remove(self.m)

    def test_switch_on_upgrades_existing_preparation_once(self):
        component.install_walk_preparation(self.m)
        self.assertTrue(component.install(self.m))
        self.assertTrue(component.inspect(self.m))
        self.assertEqual(loading_calls(self.m)[0], ['ObserveWalkLoading','AdvanceBeforeGameStart'])
        self.assertTrue(component.remove(self.m))
        self.assertEqual(loading_calls(self.m), ([], [], []))


class TimetableLayerOrder(unittest.TestCase):
    def test_activated_layers_roundtrip_timetable_on_both_switches(self):
        import os
        from bus_timetable_patch import apply, inspect_version
        for enabled, variable in ((False,'CIM2_MATCH_OFF'), (True,'CIM2_MATCH_ON')):
            if not os.environ.get(variable):
                self.skipTest('Requires committed walk preparation pair')
            with self.subTest(enabled=enabled):
                assembly=AssemblyDefinition.ReadAssembly(str(Path(os.environ[variable]).resolve()))
                try:
                    m=assembly.MainModule
                    self.assertIs(component.inspect(m),enabled)
                    self.assertEqual(loading_calls(m),component.get_loading_sites())
                    self.assertEqual(inspect_version(m),'current')
                    self.assertFalse(apply(m,True))
                    self.assertTrue(apply(m,False))
                    self.assertIsNone(inspect_version(m))
                    self.assertIs(component.inspect(m),enabled)
                    self.assertTrue(apply(m,True))
                    self.assertEqual(inspect_version(m),'current')
                    self.assertIs(component.inspect(m),enabled)
                    self.assertEqual(loading_calls(m),component.get_loading_sites())
                finally:
                    assembly.Dispose()
