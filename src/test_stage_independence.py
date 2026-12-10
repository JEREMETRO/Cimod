"""Actual DLL independence from operating-time code, including legacy upgrades."""
from copy import deepcopy
import json
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch
import clr
from assembly_editor import AssemblyEditor
from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import SaveScope
from file_storage import sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256
import stage_transit_patch as stage
import stage_legacy_reader as legacy

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition

class StageIndependenceTests(unittest.TestCase):
    def setUp(self):
        folder = ROOT/'jobs/test_workspace/stage-independence';folder.mkdir(parents=True,exist_ok=True)
        self.temp = tempfile.TemporaryDirectory(dir=folder);self.addCleanup(self.temp.cleanup)
        self.target = Path(self.temp.name)/'Assembly-CSharp.dll'
        shutil.copy2(ROOT/'data/test_Assembly-CSharp.dll',self.target)
        self.service = EditorService(Path(self.temp.name)/'backups')
        self.saved_snapshot = None

    def state(self):
        assembly = AssemblyDefinition.ReadAssembly(str(self.target))
        try:
            helper = next((t for t in assembly.MainModule.Types if str(t.Name)=='CIM2ArrivalMargin'),None)
            arrival = {str(m.FullName):(stage.fingerprint(m),stage.method_shape(m))
                       for t in stage.walk([helper]) for m in t.Methods
                       if m.HasBody and str(m.Name) != 'RoutingOptimizationEnabled'} if helper else {}
            stage_type = next((t for t in assembly.MainModule.Types if str(t.Name)==stage.HELPER),None)
            refs = [str(i.Operand.DeclaringType.FullName) for t in stage.walk([stage_type]) for m in t.Methods if m.HasBody
                    for i in m.Body.Instructions if getattr(i.Operand,'DeclaringType',None) is not None] if stage_type else []
            strength = next((m for m in helper.Methods if str(m.Name)=='SearchLimit'),None) if helper else None
            return arrival, refs, int(strength.Body.Instructions[0].Operand) if strength else None
        finally:assembly.Dispose()

    def routing_enabled(self):
        from arrival_patch import routing_optimization_method
        from Mono.Cecil.Cil import OpCodes

        assembly = AssemblyDefinition.ReadAssembly(str(self.target))
        try:
            mode = routing_optimization_method(assembly.MainModule)
            if mode is None:
                return False
            return mode.Body.Instructions[0].OpCode == OpCodes.Ldc_I4_1
        finally:
            assembly.Dispose()

    def transit(self, enabled, strength=17):
        # save() already rereads the committed DLL; continue with that real
        # snapshot, as the application does, rather than inspecting it twice.
        snapshot=self.saved_snapshot or self.service.inspect(self.target);session=EditorSession(snapshot)
        for key,value in {'transit.service_enabled':enabled,'transit.search_strength':str(strength),
                          'transit.service_gap_minutes':'87','transit.first_buffer_minutes':'23',
                          'transit.max_lines_enabled':True,'transit.max_lines':'3',
                          'transit.time_multiplier':'9'}.items():session.set_value(key,value)
        self.saved_snapshot=self.service.save(snapshot,session.validate(SaveScope.ALL_CHANGES),SaveScope.ALL_CHANGES).snapshot
        return self.saved_snapshot

    def switch(self, enabled):
        snapshot=self.saved_snapshot or self.service.inspect(self.target);session=EditorSession(snapshot)
        session.set_value('fixes.stage_transit',enabled)
        self.saved_snapshot=self.service.save(snapshot,session.validate(SaveScope.STAGE_FIX),SaveScope.STAGE_FIX).snapshot
        self.assertEqual(self.routing_enabled(), enabled)
        return self.saved_snapshot

    def test_operating_time_first_stage_preserves_actual_runtime_and_all_parameters(self):
        snapshot=self.transit(True)
        before,_,strength=self.state();self.assertEqual(strength,17)
        for enabled in (True,False,True):
            result=self.switch(enabled)
            expected=deepcopy(snapshot.values);expected['fixes.stage_transit']=enabled
            self.assertEqual(result.values,expected)
            actual,refs,strength=self.state()
            self.assertEqual(actual,before)
            self.assertEqual(strength,17)
            self.assertNotIn('CIM2ArrivalMargin',refs)
            if enabled:self.assertNotIn('System.Boolean CIM2StageTransit::ServiceAllowed', '\n'.join(refs))

    def test_stage_first_operating_switches_and_parameter_saves_preserve_stage(self):
        self.switch(True)
        self.assertFalse(self.saved_snapshot.values['transit.service_enabled'])
        self.switch(False)
        self.assertFalse(self.saved_snapshot.values['transit.service_enabled'])
        self.switch(True)
        for enabled,strength in ((True,17),(False,4096),(True,4096)):
            snapshot=self.transit(enabled,strength)
            self.assertTrue(snapshot.values['fixes.stage_transit'])
            self.assertTrue(self.routing_enabled())
            self.assertEqual(snapshot.values['transit.service_enabled'],enabled)
            self.assertEqual(self.state()[2],strength)
            self.assertNotIn('CIM2ArrivalMargin',self.state()[1])
        before=self.state()[0]
        self.switch(False)
        self.assertEqual(self.state()[0],before)

    def test_combined_save_records_both_switches_and_metadata(self):
        snapshot=self.service.inspect(self.target);session=EditorSession(snapshot)
        session.set_value('fixes.stage_transit',True)
        session.set_value('transit.service_enabled',True)
        session.set_value('transit.search_strength','17')
        result=self.service.save(snapshot,session.validate(SaveScope.ALL_CHANGES),SaveScope.ALL_CHANGES).snapshot
        self.assertTrue(result.values['fixes.stage_transit'])
        self.assertTrue(result.values['transit.service_enabled'])
        self.assertTrue(result.metadata['game_fixes']['stage_transit'])
        self.assertTrue(self.routing_enabled())
        self.assertEqual(self.state()[2],17)
        self.assertNotIn('CIM2ArrivalMargin',self.state()[1])

    def test_known_legacy_stage_upgrades_before_operating_time_save(self):
        assembly=AssemblyDefinition.ReadAssembly(str(self.target))
        temp=self.target.with_suffix('.legacy.tmp')
        try:
            # Build the exact former helper and its validated native hooks.
            # Use the former template with its former hook set; the current
            # helper also owns SetTimeTables, which v1 never installed.
            with patch.object(stage,'_template',legacy._template),patch.object(stage,'_targets',legacy._targets),patch.object(stage,'inspect_stage_transit',legacy.inspect_stage_transit):
                self.assertTrue(stage.install_stage_transit(assembly.MainModule))
            assembly.Write(str(temp))
        finally:assembly.Dispose()
        temp.replace(self.target)
        sidecar=self.target.with_suffix('.dll.cim2mod.json')
        sidecar.write_text(json.dumps({'base_sha256':EXPECTED_ASSEMBLY_SHA256,'modified_sha256':sha256(self.target),
                                      'plan_schedule':{'enabled':False},'future':{'keep':[1,2]}}),encoding='utf-8')
        self.saved_snapshot = self.service.inspect(self.target)
        self.assertTrue(self.saved_snapshot.values['fixes.stage_transit'])
        self.assertTrue(self.saved_snapshot.values['fixes.stage_transit_requires_upgrade'])
        self.assertFalse(self.routing_enabled())
        session = EditorSession(self.saved_snapshot)
        self.assertFalse(session.active_dirty_keys)
        session.set_value('transit.group_penalty', '204800')
        changes = session.validate(SaveScope.STAGE_FIX)
        self.assertEqual(changes.dirty_keys, frozenset({'fixes.stage_transit'}))
        upgraded = self.service.save(self.saved_snapshot, changes, SaveScope.STAGE_FIX).snapshot
        expected = dict(self.saved_snapshot.values, **{'fixes.stage_transit_requires_upgrade': False})
        self.assertEqual(upgraded.values, expected)
        self.assertTrue(self.routing_enabled())
        self.saved_snapshot = upgraded
        snapshot=self.transit(True,17)
        self.assertTrue(snapshot.values['fixes.stage_transit'])
        self.assertTrue(self.routing_enabled())
        self.assertNotIn('CIM2ArrivalMargin',self.state()[1])
        self.assertEqual(self.state()[2],17)
        self.assertEqual(snapshot.metadata['future'],{'keep':[1,2]})
        self.switch(False)
        self.assertFalse(self.service.inspect(self.target).values['fixes.stage_transit'])

    def test_independent_v2_template_upgrades_and_removes_exactly(self):
        import stage_v2_reader as v2
        assembly=AssemblyDefinition.ReadAssembly(str(self.target))
        try:
            module=assembly.MainModule
            from multiplayer_sync_patch import set_enabled
            set_enabled(module,True)
            before={str(m.FullName):stage.fingerprint(m) for t in stage.walk(module.Types) for m in t.Methods if m.HasBody}
            self.assertTrue(v2.install_stage_transit(module))
            self.assertTrue(stage.inspect_stage_transit(module))
            self.assertTrue(stage.install_stage_transit(module))
            helper=next(t for t in module.Types if str(t.Name)==stage.HELPER)
            self.assertTrue(any(str(m.Name)=='TimingOptions' for m in helper.Methods))
            self.assertTrue(stage.remove_stage_transit(module))
            after={str(m.FullName):stage.fingerprint(m) for t in stage.walk(module.Types) for m in t.Methods if m.HasBody}
            self.assertEqual(before,after)
        finally:assembly.Dispose()

    def test_c14_stage_upgrades_and_removes_exactly(self):
        assembly = AssemblyDefinition.ReadAssembly(str(self.target))
        try:
            module = assembly.MainModule
            before = {str(m.FullName): stage.fingerprint(m)
                      for t in stage.walk(module.Types) for m in t.Methods if m.HasBody}
            current_template = stage._template
            with patch.object(stage, '_template', lambda **kwargs: current_template(v3=True)):
                self.assertTrue(stage.install_stage_transit(module))
            self.assertTrue(stage.inspect_stage_transit(module))
            self.assertTrue(stage.install_stage_transit(module))
            helper = next(t for t in module.Types if str(t.Name) == stage.HELPER)
            self.assertTrue(any(str(m.Name) == 'NearbyWalk' for m in helper.Methods))
            self.assertFalse(stage.install_stage_transit(module))
            self.assertTrue(stage.remove_stage_transit(module))
            after = {str(m.FullName): stage.fingerprint(m)
                     for t in stage.walk(module.Types) for m in t.Methods if m.HasBody}
            self.assertEqual(after, before)
        finally:
            assembly.Dispose()


    def test_published_v027_stage_validates_upgrades_and_removes_exactly(self):
        from arrival_patch import routing_optimization_state
        from multiplayer_sync_patch import inspect as inspect_multiplayer, set_enabled
        from transit_install import install_transit_guards
        from Mono.Cecil.Cil import Instruction, OpCodes

        assembly = AssemblyDefinition.ReadAssembly(str(self.target))
        try:
            module = assembly.MainModule
            install_transit_guards(module, 3, True, 87, 23)
            set_enabled(module, True)

            def methods():
                return {str(m.FullName): (stage.fingerprint(m), stage.method_shape(m))
                        for t in stage.walk(module.Types) for m in t.Methods if m.HasBody
                        and str(m.Name) != 'RoutingOptimizationEnabled'}

            before = methods()
            from stage_v4_blob import BLOB
            with patch('stage_runtime_blob.BLOB', BLOB):
                self.assertTrue(stage.install_stage_transit(module))
            self.assertTrue(stage.inspect_stage_transit(module))
            self.assertTrue(stage.stage_has_optimization(module))
            self.assertTrue(routing_optimization_state(module))
            self.assertTrue(stage.needs_upgrade(module))

            old_helper = next(t for t in module.Types if str(t.FullName) == stage.HELPER)
            forecast = next(m for m in old_helper.Methods if str(m.Name) == 'Forecast')
            nop = Instruction.Create(OpCodes.Nop)
            forecast.Body.Instructions.Insert(0, nop)
            try:
                with self.assertRaises(RuntimeError):
                    stage.install_stage_transit(module)
                with self.assertRaises(RuntimeError):
                    stage.remove_stage_transit(module)
            finally:
                forecast.Body.Instructions.Remove(nop)

            self.assertTrue(stage.install_stage_transit(module))
            helper = next(t for t in module.Types if str(t.FullName) == stage.HELPER)
            self.assertTrue(any(str(m.Name) == 'OriginalForecast' for m in helper.Methods))
            settings = next(m for m in helper.Methods if str(m.Name) == 'TimingOptions')
            self.assertEqual(int(settings.Body.Instructions[0].Operand), 1 | (87 << 1) | (23 << 12))
            self.assertTrue(inspect_multiplayer(module)['enabled'])
            self.assertTrue(routing_optimization_state(module))
            self.assertFalse(stage.needs_upgrade(module))
            self.assertFalse(stage.install_stage_transit(module))
            self.assertTrue(stage.remove_stage_transit(module))
            self.assertFalse(routing_optimization_state(module))
            self.assertEqual(methods(), before)
        finally:
            assembly.Dispose()


if __name__=='__main__':
    unittest.main(defaultTest='StageIndependenceTests.test_operating_time_first_stage_preserves_actual_runtime_and_all_parameters', verbosity=2)
