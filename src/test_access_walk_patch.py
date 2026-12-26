"""Endpoint preparation must have one validated native action attachment."""
from pathlib import Path
import unittest
import clr

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition, FieldDefinition, FieldAttributes


class AccessWalkPatchTests(unittest.TestCase):
    def setUp(self):
        self.assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
        self.addCleanup(self.assembly.Dispose)
        self.module = self.assembly.MainModule

    def test_action_attachment_is_idempotent(self):
        from walk_timing_patch import ensure_access_contract
        ensure_access_contract(self.module)
        ensure_access_contract(self.module)
        fields = [f for f in self.module.GetType('PathManager/PathFindAction').Fields
                  if f.Name == 'CIM2_AccessWalk']
        self.assertEqual(len(fields), 1)
        self.assertEqual(str(fields[0].FieldType.FullName), 'System.Object')
        self.assertEqual(fields[0].Attributes, FieldAttributes.Public)

    def test_conflicting_attachment_is_rejected(self):
        from walk_timing_patch import ensure_access_contract
        action = self.module.GetType('PathManager/PathFindAction')
        action.Fields.Add(FieldDefinition('CIM2_AccessWalk', FieldAttributes.Public, self.module.TypeSystem.Int32))
        with self.assertRaisesRegex(RuntimeError, '接驳'):
            ensure_access_contract(self.module)

    def test_released_walk_upgrade_rebinds_native_hooks(self):
        from unittest.mock import patch
        import walk_timing_blob
        import walk_timing_legacy_v2 as legacy
        from walk_timing_patch import install_walk_timing, refresh_walk_timing, walk_contract
        with patch.object(walk_timing_blob, 'BLOB', legacy.BLOB):
            old = install_walk_timing(self.module)
        previous = next(m for m in old.Methods if m.Name == 'Frame')
        self.assertTrue(refresh_walk_timing(self.module))
        new = self.module.GetType('CIM2WalkTiming')
        self.assertEqual(walk_contract(new), walk_timing_blob.HELPER_SHA256)
        frame = next(m for m in new.Methods if m.Name == 'Frame')
        step = next(m for m in self.module.GetType('GameState').Methods if m.Name == 'SimulationStep')
        calls = [i.Operand for i in step.Body.Instructions if str(i.Operand) == str(frame.FullName)]
        self.assertEqual(len(calls), 1)
        self.assertEqual(calls[0], frame)
        self.assertNotEqual(calls[0], previous)
        self.assertFalse(refresh_walk_timing(self.module))

    def test_modified_released_walk_is_not_upgraded(self):
        from unittest.mock import patch
        from Mono.Cecil.Cil import OpCodes
        import walk_timing_blob
        import walk_timing_legacy_v2 as legacy
        from walk_timing_patch import install_walk_timing, refresh_walk_timing
        with patch.object(walk_timing_blob, 'BLOB', legacy.BLOB):
            helper = install_walk_timing(self.module)
        method = next(m for m in helper.Methods if m.Name == 'InspectStatus')
        method.Body.Instructions[0].OpCode = OpCodes.Nop
        method.Body.Instructions[0].Operand = None
        with self.assertRaisesRegex(RuntimeError, '契约'):
            refresh_walk_timing(self.module)

    def test_released_routing_upgrade_uses_same_new_walk(self):
        from unittest.mock import patch
        import arrival_patch
        import arrival_legacy_032
        import walk_timing_blob
        import walk_timing_legacy_v2
        from transit_install import install_transit_guards, ensure_routing_runtime
        from transit_budget import configure_search_strength, configure_candidate_percent, candidate_percent
        from walk_timing_patch import walk_contract
        with patch.object(arrival_patch, 'BLOB', arrival_legacy_032.BLOB), patch.object(walk_timing_blob, 'BLOB', walk_timing_legacy_v2.BLOB):
            install_transit_guards(self.module, 4, True, 213, 32)
        configure_search_strength(self.module, 389)
        configure_candidate_percent(self.module, 37)
        self.assertEqual(arrival_patch.routing_runtime_version(self.module), '0.3.2')
        ensure_routing_runtime(self.module, True)
        self.assertEqual(arrival_patch.routing_runtime_version(self.module), 'current')
        self.assertEqual(walk_contract(self.module.GetType('CIM2WalkTiming')), walk_timing_blob.HELPER_SHA256)
        self.assertTrue(any(m.Name == 'InspectTimedChoicesV3' for m in self.module.GetType('CIM2ArrivalMargin').Methods))
        owner = self.module.GetType('CIM2ArrivalMargin')
        for name, value in [('CorrectedMaxLines', 4), ('SearchLimit', 389)]:
            self.assertEqual(int(next(m for m in owner.Methods if m.Name == name).Body.Instructions[0].Operand), value)
        self.assertEqual(candidate_percent(self.module), 37)
        from stage_legacy_reader import _service
        self.assertEqual(_service(self.module), (True, 213, 32))
        attachment = next(f for f in self.module.GetType('PathManager/PathFindAction').Fields if f.Name == 'CIM2_AccessWalk')
        attachment.Attributes = FieldAttributes.Private
        with self.assertRaisesRegex(RuntimeError, '接驳'):
            arrival_patch.routing_runtime_version(self.module)

    def test_access_v3_upgrade_preserves_settings(self):
        from unittest.mock import patch
        import arrival_patch
        import arrival_legacy_access_v3
        import walk_timing_blob
        import walk_timing_legacy_access_v3
        from transit_install import install_transit_guards, ensure_routing_runtime
        from transit_budget import configure_candidate_percent, candidate_percent
        from walk_timing_patch import refresh_walk_timing
        legacy = walk_timing_legacy_access_v3
        with patch.object(arrival_patch, 'BLOB', arrival_legacy_access_v3.BLOB), patch.object(walk_timing_blob, 'BLOB', legacy.BLOB), patch.object(walk_timing_blob, 'HELPER_SHA256', legacy.HELPER_SHA256):
            install_transit_guards(self.module, 4, True, 213, 32)
        self.assertEqual(arrival_patch.routing_runtime_version(self.module), 'access-v3')
        configure_candidate_percent(self.module, 37)
        self.assertTrue(ensure_routing_runtime(self.module, True))
        self.assertEqual(arrival_patch.routing_runtime_version(self.module), 'current')
        self.assertEqual(candidate_percent(self.module), 37)
        owner = self.module.GetType('CIM2ArrivalMargin')
        self.assertTrue(any(m.Name == 'InspectTimedChoicesV4' for m in owner.Methods))
        self.assertFalse(refresh_walk_timing(self.module))

    def _install_released_access_v4(self):
        from unittest.mock import patch
        import arrival_patch
        import walk_timing_blob
        import walk_timing_legacy_access_128 as legacy
        import arrival_legacy_access_v4
        from transit_install import install_transit_guards
        from transit_budget import configure_candidate_percent,configure_search_strength
        with patch.object(walk_timing_blob, 'BLOB', legacy.BLOB), patch.object(walk_timing_blob, 'HELPER_SHA256', legacy.HELPER_SHA256), patch.object(arrival_patch, 'BLOB', arrival_legacy_access_v4.BLOB):
            install_transit_guards(self.module, 4, True, 213, 32)
        configure_candidate_percent(self.module, 37)
        configure_search_strength(self.module, 389)
        self.assertEqual(arrival_patch.routing_runtime_version(self.module), 'access-v4')

    def test_access_v4_visit_upgrade_keeps_routing_settings(self):
        import arrival_patch
        from arrival_legacy_access_v4 import UPGRADE_MEMBERS as released_members
        from arrival_runtime_blob import UPGRADE_MEMBERS as current_members
        from transit_install import ensure_routing_runtime,installed_transit_settings
        from transit_budget import candidate_percent
        self._install_released_access_v4()
        settings=installed_transit_settings(self.module)
        old_arrival = arrival_patch._routing_members(self.module)
        self.assertTrue(ensure_routing_runtime(self.module, True))
        self.assertEqual(arrival_patch.routing_runtime_version(self.module), 'current')
        new_arrival = arrival_patch._routing_members(self.module)
        # Compare full hashes from the two frozen templates for every changed
        # pre-existing member. The separate version checks cover new members.
        expected={}
        for key,(base,target) in current_members.items():
            released=released_members.get(key,(base,base))[1]
            if key in old_arrival and released!=target:
                expected[key]=(released,target)
        changed={key:(digest,new_arrival.get(key)) for key,digest in old_arrival.items()
                 if digest!=new_arrival.get(key)}
        self.assertEqual(changed,expected)
        self.assertEqual(installed_transit_settings(self.module),settings)
        self.assertEqual(candidate_percent(self.module), 37)
        self.assertFalse(ensure_routing_runtime(self.module, True))

    def test_simulation_switch_refreshes_verified_access_v4(self):
        from arrival_patch import routing_runtime_version
        from simulation_optimization import install,inspect,remove
        from transit_budget import candidate_percent
        from transit_install import installed_transit_settings
        self._install_released_access_v4()
        settings=installed_transit_settings(self.module)
        self.assertTrue(install(self.module))
        self.assertTrue(inspect(self.module))
        self.assertEqual(routing_runtime_version(self.module),'current')
        self.assertFalse(install(self.module))
        self.assertTrue(remove(self.module))
        self.assertFalse(inspect(self.module))
        self.assertEqual(routing_runtime_version(self.module),'current')
        self.assertEqual(installed_transit_settings(self.module),settings)
        self.assertEqual(candidate_percent(self.module),37)

    def test_simulation_switch_rejects_modified_access_v4(self):
        from simulation_optimization import install
        self._install_released_access_v4()
        owner=self.module.GetType('CIM2ArrivalMargin')
        method=next(m for m in owner.Methods if m.Name=='TimedSlice')
        method.Body.InitLocals=not method.Body.InitLocals
        with self.assertRaisesRegex(RuntimeError,'未知的 Arrival'):
            install(self.module)
        self.assertIsNone(self.module.GetType('CIM2SimulationParallel'))

    def test_access_v4_cohort_upgrade_installs_readonly_segment_index(self):
        from unittest.mock import patch
        import arrival_patch
        from test_arrival_036_fixture import arrival_blob
        import walk_timing_blob
        import walk_timing_legacy_access_cohort as legacy
        from Mono.Cecil.Cil import OpCodes
        from transit_install import install_transit_guards, ensure_routing_runtime
        from walk_timing_patch import movement_contract, validate_walk_timing
        # The old walker predates PlanningLinks. Pair it with its compatible
        # pre-upgrade search, then exercise the real joint migration.
        with patch.object(arrival_patch, 'BLOB', arrival_blob()), \
                patch.object(walk_timing_blob, 'BLOB', legacy.BLOB), \
                patch.object(walk_timing_blob, 'HELPER_SHA256', legacy.HELPER_SHA256):
            install_transit_guards(self.module, 4, True, 213, 32)
        character = self.module.GetType('CharacterData')
        for method in list(character.Methods):
            if method.Name == 'CIM2_GetWalkSegmentIndex':
                character.Methods.Remove(method)
        segment = next(f for f in character.Fields if f.Name == 'm_segmentIndex')
        initial_attributes = segment.Attributes
        from walk_timing_patch import walk_contract
        self.assertEqual(walk_contract(self.module.GetType('CIM2WalkTiming')), legacy.HELPER_SHA256)
        self.assertEqual(arrival_patch.routing_runtime_version(self.module), '0.3.6')
        self.assertTrue(ensure_routing_runtime(self.module, True))
        self.assertEqual(arrival_patch.routing_runtime_version(self.module), 'current')
        self.assertEqual(walk_contract(self.module.GetType('CIM2WalkTiming')), walk_timing_blob.HELPER_SHA256)
        self.assertIsNone(self.module.GetType('CIM2WalkTiming/GeometryWork'))
        getter, = [m for m in character.Methods if m.Name == 'CIM2_GetWalkSegmentIndex']
        self.assertEqual([str(ins.OpCode) for ins in getter.Body.Instructions], ['ldarg.0', 'ldfld', 'ret'])
        self.assertEqual(getter.Body.Instructions[1].Operand.Resolve(), segment)
        self.assertEqual(segment.Attributes, initial_attributes)
        self.assertEqual(movement_contract(self.module), legacy.MOVEMENT_SHA256)
        self.assertFalse(ensure_routing_runtime(self.module, True))
        character.Methods.Remove(getter)
        with self.assertRaises(RuntimeError):
            validate_walk_timing(self.module)
        character.Methods.Add(getter)
        getter.Body.Instructions[1].OpCode = OpCodes.Ldflda
        with self.assertRaises(RuntimeError):
            validate_walk_timing(self.module)


if __name__ == '__main__':
    unittest.main()
