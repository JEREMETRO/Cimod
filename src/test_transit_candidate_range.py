"""Candidate window is an executable setting, with scoped draft persistence."""
from pathlib import Path
import json,shutil,tempfile,unittest
from unittest.mock import patch
from transit_budget import validate_candidate_percent
from assembly_editor import AssemblyEditor
from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import SaveScope,parse_value

ROOT=Path(__file__).resolve().parents[1]

class CandidateRangeTests(unittest.TestCase):
    def test_corrupted_runtime_setting_is_rejected(self):
        import clr
        clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from Mono.Cecil import AssemblyDefinition,FieldAttributes
        from Mono.Cecil.Cil import OpCodes
        from arrival_patch import routing_runtime_version,_validate_transit_taste
        from transit_budget import candidate_percent
        from transit_install import install_transit_guards
        a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
        try:
            install_transit_guards(a.MainModule,0,True,180,45)
            helper=a.MainModule.GetType('CIM2ArrivalMargin')
            getter=next(m for m in helper.Methods if str(m.Name)=='RoutingCandidatePercent')
            getter.Body.Instructions[0].OpCode=OpCodes.Ldc_I4_M1
            getter.Body.Instructions[0].Operand=None
            with self.assertRaises((ValueError,RuntimeError)):candidate_percent(a.MainModule)
            with self.assertRaises((ValueError,RuntimeError)):routing_runtime_version(a.MainModule)
            with tempfile.TemporaryDirectory() as folder:
                target=Path(folder)/'Assembly-CSharp.dll';a.Write(str(target))
                from file_storage import sha256
                from model_settings import EXPECTED_ASSEMBLY_SHA256
                target.with_suffix('.dll.cim2mod.json').write_text(json.dumps(dict(
                    base_sha256=EXPECTED_ASSEMBLY_SHA256,modified_sha256=sha256(target))),encoding='utf8')
                editor=AssemblyEditor(target)
                try:
                    with self.assertRaises((ValueError,RuntimeError)):editor.transit_candidate_percent()
                finally:editor.close()
            action=next(t for t in a.MainModule.GetType('PathManager').NestedTypes if str(t.Name)=='PathFindAction')
            field=next(f for f in action.Fields if str(f.Name)=='CIM2_TransitTaste')
            field.Attributes=FieldAttributes.Assembly|FieldAttributes.InitOnly
            with self.assertRaises(RuntimeError):_validate_transit_taste(a.MainModule)
        finally:a.Dispose()

    def test_input_percent_is_integer_zero_to_hundred(self):
        for value in (0,10,20,100):
            self.assertEqual(validate_candidate_percent(value),value)
            self.assertEqual(parse_value('transit.candidate_percent',str(value)),value)
        for value in (-1,101,True,1.5):
            with self.assertRaises((ValueError,TypeError)):validate_candidate_percent(value)

    def test_real_dll_roundtrip_and_service_save(self):
        with tempfile.TemporaryDirectory() as folder:
            target=Path(folder)/'Assembly-CSharp.dll';shutil.copy2(ROOT/'data/test_Assembly-CSharp.dll',target)
            editor=AssemblyEditor(target)
            self.assertEqual(editor.schedule_settings()['transit_candidate_percent'],10)
            editor.patch_transit_options(transit_service_enabled=True,transit_candidate_percent=37)
            editor.close()
            editor=AssemblyEditor(target);self.assertEqual(editor.schedule_settings()['transit_candidate_percent'],37)
            editor.patch_game_fixes(None,True);editor.close()
            service=EditorService(Path(folder)/'backups');snapshot=service.inspect(target)
            self.assertEqual(snapshot.values['transit.candidate_percent'],37)
            session=EditorSession(snapshot);session.set_value('transit.candidate_percent','0')
            result=service.save(snapshot,session.validate(SaveScope.ALL_CHANGES),SaveScope.ALL_CHANGES)
            self.assertEqual(result.snapshot.values['transit.candidate_percent'],0)
            editor=AssemblyEditor(target)
            editor.patch_transit_options(transit_service_enabled=True,transit_time_multiplier=9)
            editor.close()
            editor=AssemblyEditor(target)
            self.assertEqual(editor.schedule_settings()['transit_candidate_percent'],0)
            editor.close()
            meta=json.loads(target.with_suffix('.dll.cim2mod.json').read_text(encoding='utf8'))
            self.assertEqual(meta['plan_schedule']['transit_candidate_percent'],0)
            loaded = service.inspect(target).values
            self.assertIs(loaded['transit.actual_walk'], True)
            self.assertIs(loaded['simulation.enabled'], False)
            self.assertEqual(loaded['transit.time_multiplier'], 9)
            self.assertEqual(loaded['transit.candidate_percent'], 0)
            import dnfile
            parsed = dnfile.dnPE(str(target))
            try:
                self.assertIn('CIM2WalkPreparation', {str(t.TypeName) for t in parsed.net.mdtables.TypeDef})
            finally:
                parsed.close()

    def test_invalid_setting_does_not_write(self):
        with tempfile.TemporaryDirectory() as folder:
            target=Path(folder)/'Assembly-CSharp.dll';shutil.copy2(ROOT/'data/test_Assembly-CSharp.dll',target)
            before=target.read_bytes();editor=AssemblyEditor(target)
            with self.assertRaises(ValueError):editor.patch_transit_options(transit_candidate_percent=101)
            editor.close();self.assertEqual(target.read_bytes(),before)
            self.assertFalse(target.with_suffix('.dll.cim2mod.json').exists())

    def test_verified_028_upgrades_to_new_default(self):
        import clr
        clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from Mono.Cecil import AssemblyDefinition
        import arrival_patch
        from arrival_legacy_028 import release_blob
        from transit_install import install_transit_guards
        from transit_budget import configure_search_strength
        from model_settings import EXPECTED_ASSEMBLY_SHA256
        from file_storage import sha256
        with tempfile.TemporaryDirectory() as folder:
            target=Path(folder)/'Assembly-CSharp.dll'
            a=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
            try:
                with patch.object(arrival_patch,'BLOB',release_blob()):
                    install_transit_guards(a.MainModule,0,True,180,45)
                configure_search_strength(a.MainModule,97)
                a.Write(str(target))
            finally:a.Dispose()
            target.with_suffix('.dll.cim2mod.json').write_text(json.dumps(dict(
                base_sha256=EXPECTED_ASSEMBLY_SHA256,modified_sha256=sha256(target),
                plan_schedule=dict(enabled=False,transit_service_enabled=True))),encoding='utf8')
            editor=AssemblyEditor(target)
            self.assertEqual(editor.schedule_settings()['transit_candidate_percent'],20)
            editor.patch_game_fixes(None,True);editor.close()
            editor=AssemblyEditor(target)
            self.assertEqual(editor.schedule_settings()['transit_candidate_percent'],10)
            editor.close()
            a=AssemblyDefinition.ReadAssembly(str(target))
            try:
                self.assertEqual(arrival_patch.routing_runtime_version(a.MainModule),'current')
                arrival_patch._validate_transit_taste(a.MainModule)
            finally:a.Dispose()

if __name__=='__main__':unittest.main()
