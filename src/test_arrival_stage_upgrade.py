"""Release Arrival migration through Stage save, with optional actual co-installed binary."""
from pathlib import Path
import json
import subprocess
import shutil
import sys
import types
import tempfile
import unittest
from unittest.mock import patch

import clr
from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import SaveScope
from file_storage import sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import OpCodes
import arrival_patch as arrival
from arrival_legacy_027 import release_blob
import stage_transit_patch as stage
from stage_legacy_reader import _service
from transit_budget import configure_search_strength
from transit_install import ensure_routing_runtime, install_transit_guards
from ui_mesh_patch import _fingerprint


def outside_owner(module):
    owner = module.GetType("CIM2ArrivalMargin")
    excluded = set(stage.walk([owner]))
    snapshot={}
    for t in stage.walk(module.Types):
        if t in excluded:continue
        snapshot["type "+str(t.FullName)]=int(t.Attributes)
        for f in t.Fields:
            if str(t.FullName)=='PathManager/PathFindAction' and str(f.Name)=='CIM2_TransitTaste':
                # This exact extra request resource is intentionally introduced
                # by the new preference model; native fields remain unchanged.
                if str(f.FieldType.FullName)!='System.Int32' or f.IsStatic or not f.IsAssembly:
                    raise AssertionError('invalid preference request field')
                continue
            snapshot["field "+str(f.FullName)]=int(f.Attributes)
        for m in t.Methods:
            if str(m.FullName)=='System.Void GameState::SimulationStep(System.Boolean)':
                il=m.Body.GetILProcessor()
                hook=next((i for i in m.Body.Instructions if str(i.Operand)=='System.Void CIM2ArrivalMargin::WakeWalkRequests(GameState)'),None)
                if hook is not None:
                    dup,read=hook.Previous,hook.Next
                    assert str(dup.OpCode)=='dup' and str(dup.Previous.Operand)=='System.Void CIM2WalkTiming::Frame(GameState)' and str(read.Operand)=='System.Int32 GameState::m_simulationSpeed'
                    first=dup.Previous.Previous
                    branch=first.Previous;enabled=branch.Previous
                    assert str(branch.OpCode)=='brfalse' and branch.Operand==read and str(enabled.Operand)=='System.Boolean CIM2ArrivalMargin::RoutingOptimizationEnabled()'
                    il.Remove(enabled);il.Remove(branch);il.Remove(dup);il.Remove(hook)
                    try:shape=_fingerprint(m)
                    finally:il.InsertBefore(first,enabled);il.InsertBefore(first,branch);il.InsertBefore(read,dup);il.InsertBefore(read,hook)
                    snapshot['method '+str(m.FullName)]=(int(m.Attributes),int(m.ImplAttributes),shape)
                    continue
            snapshot["method "+str(m.FullName)]=(int(m.Attributes),int(m.ImplAttributes),
                                                  _fingerprint(m) if m.HasBody else None)
    return snapshot


def options(module):
    owner = module.GetType("CIM2ArrivalMargin")
    literals = {str(m.Name): int(m.Body.Instructions[0].Operand) for m in owner.Methods
                if str(m.Name) in ("CorrectedMaxLines", "SearchLimit")}
    return literals, _service(module), arrival.routing_optimization_state(module)


class ArrivalUpgradeTests(unittest.TestCase):
    def test_verified_029_updates_walk_members_and_preserves_custom_settings(self):
        from arrival_legacy_029 import release_blob as released_029
        from arrival_runtime_blob import UPGRADE_FROM_029
        from transit_budget import candidate_percent, configure_candidate_percent
        assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
        try:
            module = assembly.MainModule
            with patch.object(arrival, 'BLOB', released_029()):
                install_transit_guards(module, 4, True, 213, 32)
            configure_search_strength(module, 389)
            configure_candidate_percent(module, 37)
            stage.install_stage_transit(module)
            self.assertEqual(arrival.routing_runtime_version(module), '0.2.9')
            before = arrival._routing_members(module)
            settings = options(module)
            outside = outside_owner(module)
            self.assertTrue(ensure_routing_runtime(module, True))
            self.assertEqual(arrival.routing_runtime_version(module), 'current')
            after = arrival._routing_members(module)
            self.assertFalse(before.keys()-after.keys())
            self.assertEqual({k for k in after if before.get(k) != after[k]}, set(UPGRADE_FROM_029))
            self.assertIn("method System.Int32 CIM2ArrivalMargin::RoutingWalkTimingVersion()", UPGRADE_FROM_029)
            self.assertEqual(candidate_percent(module), 37)
            self.assertEqual(options(module), settings)
            self.assertEqual(outside_owner(module), outside)
            self.assertFalse(ensure_routing_runtime(module, True))
        finally:
            assembly.Dispose()

    def test_mixed_stage_saves_only_arrival(self):
        folder = ROOT / "jobs/test_workspace/arrival-upgrade"
        folder.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=folder) as temp:
            target = Path(temp) / "Assembly-CSharp.dll"
            # Use the immutable release template with the current Stage helper.
            a = AssemblyDefinition.ReadAssembly(str(ROOT / "data/test_Assembly-CSharp.dll"))
            try:
                with patch.object(arrival,"BLOB",release_blob()):
                    install_transit_guards(a.MainModule, 7, True, 214, 71)
                configure_search_strength(a.MainModule, 389)
                stage.install_stage_transit(a.MainModule)
                a.Write(str(target))
            finally:a.Dispose()
            target.with_suffix(".dll.cim2mod.json").write_text(json.dumps({
                "base_sha256": EXPECTED_ASSEMBLY_SHA256,"modified_sha256": sha256(target),
                "plan_schedule":{"enabled":False},"game_fixes":{"stage_transit":True}}), encoding="utf-8")
            a = AssemblyDefinition.ReadAssembly(str(target))
            try:
                self.assertTrue(stage.needs_upgrade(a.MainModule))
                expected = outside_owner(a.MainModule)
                settings = options(a.MainModule)
                self.assertEqual(settings,({"CorrectedMaxLines":7,"SearchLimit":389},(True,214,71),True))
                method = next(m for m in a.MainModule.GetType("CIM2ArrivalMargin").Methods if str(m.Name)=="TimedRelax")
                method.Body.Instructions[0].OpCode = OpCodes.Nop
                with self.assertRaisesRegex(RuntimeError,"Arrival"):ensure_routing_runtime(a.MainModule,True)
                self.assertEqual(settings, options(a.MainModule))
            finally:a.Dispose()
            service = EditorService(Path(temp)/"backups")
            snapshot = service.inspect(target)
            self.assertTrue(snapshot.values["fixes.stage_transit_requires_upgrade"])
            changes = EditorSession(snapshot).validate(SaveScope.ALL_CHANGES)
            self.assertEqual(changes.dirty_keys,{"fixes.stage_transit"})
            upgraded = service.save(snapshot, changes, SaveScope.ALL_CHANGES).snapshot
            self.assertFalse(upgraded.values["fixes.stage_transit_requires_upgrade"])
            a = AssemblyDefinition.ReadAssembly(str(target))
            try:
                self.assertEqual(expected,outside_owner(a.MainModule))
                self.assertEqual(settings,options(a.MainModule))
                self.assertFalse(ensure_routing_runtime(a.MainModule,True))
            finally:a.Dispose()
            before = sha256(target)
            again = EditorSession(upgraded).validate(SaveScope.ALL_CHANGES)
            self.assertFalse(again.dirty_keys)
            service.save(upgraded,again,SaveScope.ALL_CHANGES)
            self.assertEqual(before,sha256(target))

    def test_disabled_stage_upgrades_when_enabled(self):
        a=AssemblyDefinition.ReadAssembly(str(ROOT / "data/test_Assembly-CSharp.dll"))
        try:
            with patch.object(arrival,"BLOB",release_blob()):
                install_transit_guards(a.MainModule,100,False,180,0)
            configure_search_strength(a.MainModule,4096)
            self.assertFalse(stage.needs_upgrade(a.MainModule))
            self.assertEqual(options(a.MainModule),({"CorrectedMaxLines":100,"SearchLimit":4096},(False,180,0),False))
            self.assertTrue(ensure_routing_runtime(a.MainModule,True))
            self.assertEqual(options(a.MainModule),({"CorrectedMaxLines":100,"SearchLimit":4096},(False,180,0),False))
            self.assertTrue(stage.install_stage_transit(a.MainModule))
            self.assertEqual(options(a.MainModule),({"CorrectedMaxLines":100,"SearchLimit":4096},(False,180,0),True))
            self.assertFalse(stage.needs_upgrade(a.MainModule))
        finally:a.Dispose()

    def test_verified_026_can_upgrade_after_markers_are_absent(self):
        a=AssemblyDefinition.ReadAssembly(str(ROOT/"data/test_Assembly-CSharp.dll"))
        try:
            # Build a real historical owner using its own release installer.
            # Source exports can use the locally archived historical fixture.
            fixture=ROOT/"jobs/bugs-0.2.7-20261123/boarding/old-arrival-fixtures/v0.2.6.dll"
            if fixture.exists():
                a.Dispose();a=AssemblyDefinition.ReadAssembly(str(fixture))
            else:
                if not shutil.which("git"):self.skipTest("0.2.6 release checkout/fixture unavailable")
                result=subprocess.run(["git","rev-parse","--verify","v0.2.6^{commit}"],cwd=ROOT,
                                      capture_output=True)
                if result.returncode:self.skipTest("0.2.6 release checkout/fixture unavailable")
                with patch.dict(sys.modules):
                    for name in ("arrival_runtime_blob","arrival_async_patch","arrival_patch","transit_patch","transit_install"):
                        code=subprocess.check_output(["git","show","v0.2.6:src/"+name+".py"],cwd=ROOT)
                        old_module=types.ModuleType(name);sys.modules[name]=old_module
                        exec(compile(code,name+".py","exec"),old_module.__dict__)
                    sys.modules["transit_install"].install_transit_guards(a.MainModule,4,True,223,34)
                configure_search_strength(a.MainModule,377)
            self.assertEqual(arrival.routing_runtime_version(a.MainModule),"legacy")
            self.assertFalse(ensure_routing_runtime(a.MainModule,False))
            self.assertTrue(ensure_routing_runtime(a.MainModule,True))
            self.assertEqual(arrival.routing_runtime_version(a.MainModule),"current")
            self.assertEqual(options(a.MainModule),({"CorrectedMaxLines":4,"SearchLimit":377},(True,223,34),False))
        finally:a.Dispose()

    def test_removed_markers_cannot_enter_a_legacy_installer(self):
        a=AssemblyDefinition.ReadAssembly(str(ROOT/"data/test_Assembly-CSharp.dll"))
        try:
            with patch.object(arrival,"BLOB",release_blob()):
                install_transit_guards(a.MainModule,2,True,180,45)
            stage.install_stage_transit(a.MainModule)
            owner=a.MainModule.GetType("CIM2ArrivalMargin")
            owner.NestedTypes.Remove(next(t for t in owner.NestedTypes if str(t.Name)=="TimedSearchWork"))
            owner.Methods.Remove(next(m for m in owner.Methods if str(m.Name)=="RoutingOptimizationEnabled"))
            before=outside_owner(a.MainModule)
            with patch("transit_install.install_transit_guards",side_effect=AssertionError("unverified reinstall")):
                with self.assertRaisesRegex(RuntimeError,"Arrival"):ensure_routing_runtime(a.MainModule,True)
                with self.assertRaisesRegex(RuntimeError,"Arrival"):ensure_routing_runtime(a.MainModule,False)
                with self.assertRaisesRegex(RuntimeError,"Arrival"):stage.needs_upgrade(a.MainModule)
            with self.assertRaisesRegex(RuntimeError,"Arrival"):
                install_transit_guards(a.MainModule,2,True,180,45)
            with self.assertRaisesRegex(RuntimeError,"Arrival"):
                arrival.install_arrival_margin(a.MainModule,True,180,45,2)
            self.assertEqual(before,outside_owner(a.MainModule))
            self.assertEqual(owner,a.MainModule.GetType("CIM2ArrivalMargin"))
            a.MainModule.Types.Remove(owner)
            with self.assertRaisesRegex(RuntimeError,"Arrival"):
                ensure_routing_runtime(a.MainModule,True)
        finally:a.Dispose()

    def test_getter_uses_the_exact_owner(self):
        from Mono.Cecil import TypeDefinition,TypeAttributes,MethodDefinition,MethodAttributes
        from Mono.Cecil.Cil import Instruction
        a=AssemblyDefinition.ReadAssembly(str(ROOT/"data/test_Assembly-CSharp.dll"))
        try:
            with patch.object(arrival,"BLOB",release_blob()):
                install_transit_guards(a.MainModule,2,True,180,45)
            m=a.MainModule
            foreign=TypeDefinition("Other","CIM2ArrivalMargin",TypeAttributes.Public,m.TypeSystem.Object)
            m.Types.Insert(1,foreign)
            decoy=MethodDefinition("RoutingOptimizationEnabled",MethodAttributes.Public|MethodAttributes.Static,m.TypeSystem.Boolean)
            foreign.Methods.Add(decoy)
            decoy.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1))
            decoy.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
            self.assertFalse(arrival.routing_optimization_state(m))
            self.assertTrue(arrival.bind_routing_optimization(m,True))
            self.assertTrue(arrival.bind_routing_optimization(m,False))
            self.assertEqual(decoy.Body.Instructions[0].OpCode,OpCodes.Ldc_I4_1)
            real=next(x for x in m.GetType("CIM2ArrivalMargin").Methods if str(x.Name)=="RoutingOptimizationEnabled")
            real.Body.Instructions[0].OpCode=OpCodes.Ldnull
            with self.assertRaises(RuntimeError):ensure_routing_runtime(m,True)
            self.assertEqual(real.Body.Instructions[0].OpCode,OpCodes.Ldnull)
            self.assertEqual(decoy.Body.Instructions[0].OpCode,OpCodes.Ldc_I4_1)
        finally:a.Dispose()

    def test_actual_027_simulation_bridges(self):
        fixture = ROOT / "jobs/bugs-0.2.7-20261123/sandbox/source.dll"
        if not fixture.is_file():self.skipTest("Local released co-installed fixture unavailable")
        self.assertEqual(sha256(fixture).lower(),"73c4f5ee1293105d00d4a534a81d15dab29dcd9c4bc7cd6dc4e5d5a7f1446ffc")
        a=AssemblyDefinition.ReadAssembly(str(fixture))
        try:
            from simulation_optimization import remove_simulation_optimization, inspect_simulation_optimization
            from walk_timing_patch import install_walk_timing
            witness=AssemblyDefinition.ReadAssembly(str(fixture))
            try:
                remove_simulation_optimization(witness.MainModule)
                install_walk_timing(witness.MainModule)
                expected=outside_owner(witness.MainModule)
            finally:witness.Dispose()
            settings=options(a.MainModule)
            self.assertTrue(ensure_routing_runtime(a.MainModule,True))
            self.assertTrue(inspect_simulation_optimization(a.MainModule))
            self.assertEqual(settings,options(a.MainModule))
            self.assertFalse(ensure_routing_runtime(a.MainModule,True))
            self.assertTrue(remove_simulation_optimization(a.MainModule))
            self.assertEqual(expected,outside_owner(a.MainModule))
            self.assertEqual(arrival.routing_runtime_version(a.MainModule),'current')
        finally:a.Dispose()

if __name__=="__main__":unittest.main()
