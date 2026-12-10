"""Public backend imports and CLI must remain independent of GUI frameworks."""
import ast
import importlib
import hashlib
import inspect
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import shutil
import unittest

ROOT = Path(__file__).resolve().parents[1]
EXPECTED = {'signatures': {'AssemblyEditor': "(path: 'Path')",
                'RulesetEditor': "(path: 'Path')",
                'packaged_smoke_test': "(path: 'Path') -> 'dict'",
                'patch_i32': "(data: 'bytearray', offset: 'int', value: 'int') -> 'None'",
                'sha256': "(path: 'Path') -> 'str'",
                'validate_chain_probabilities': "(probabilities: 'dict') -> 'dict[str, dict[str, "
                                                "dict[str, int]]]'",
                'is_service_window': "(departures_minutes: 'list[int]', current_minutes: 'int', "
                                     "gap_minutes: 'int' = 180, first_departure_buffer_minutes: "
                                     "'int' = 60) -> 'bool'",
                'select_chain_template_id': "(row: 'dict[str, int]', roll: 'int', has_work: 'bool' "
                                            "= True) -> 'int'",
                'pack_daily_plan': "(template_id: 'int', next_day: 'int') -> 'int'",
                'chain_row_metrics': "(row: 'dict[str, int]') -> 'tuple[Decimal, Decimal, "
                                     "Decimal]'"},
 'bodies': {'AssemblyEditor': {'__init__': 'e018767d34488b55e682115f0c92c9d2a8bd5e3eaab57429a5669c34271ff35c',
                               '_trusted_schedule_sidecar': '23d383865c40ed5c054d9a95e879967052d015218728d46e899f7521c5214545',
                               '_build_maps': '3c63fa648a4b1fd47d024627ec6428235826b669fe47ed4d8222a531faa3fa9f',
                               '_method': 'd3294c7822b734088650293fafd73b1981df1653da44584f94b0ad8689792b14',
                               'citizen_defaults': '5ce76c2a640087733d262e693f2cbb03364693b43db9f12abb442930eb540818',
                               'citizen_values': 'd694b8077805158fbc87ca8182d39bb658133c09f3a9268c5f6d208444d8ca11',
                               'schedule_settings': '28f6d575d18c62d6cf1237e4bc3e248eb5798e572b415d1317dfa4b7600f37c6',
                               '_weight_blob_offsets': '31304a6a3e5d92385e61e7fa0d6dfaefa3e2d06f74c7814dbe289cdc655bc4c7',
                               'patch_citizen_weights': '795d5eb7b3e9d8ad7d569901e785c92a2b03c64c1af961aef9982af21653220f',
                               '_native_tick_idle_instructions': '7a31f82413296afbbc692a0d8ae39040070d195429ef8d04263f36b35348afd9',
                               'patch_group_penalty': '2d01be0586d9f9d30c8f8abc9e6d14c0a80efd73c891f4b76ce68431e50d4141',
                               'transit_time_multiplier': '824845c34af5128fc335fb51866f9076570b3e8030c233860c2c22a6394afe7f',
                               '_patch_tickidle_transit_multiplier': 'ed6f90e0b741e05f6e88abdf7ca43c6ed85393e6f79def04ba8987e3d6f6e407',
                               'patch_transit_time_multiplier': '2b7d1f12abda86b5e297c271dbcb0ebd2f793ed305d75b102cc001b43698802e',
                               # Mainline metadata preservation also retains independent autosave settings.
                               'patch_transit_options': '1cc67e32b119343472c2ec36e50e51feedf4d429820a3cbef7caf931884c97a7',
                               'patch_daily_plan_schedule': '2301dd918dc6ff839f2eaaf47016321b1f5a2f91a0c108f94c8abbe5a30797a3',
                               # Restore shared read-only inspection and check Arrival/Stage routing state.
                               'game_fix_settings': '2b4e895981f5f99686ad49c4b4aef81ddb37683c999dd36af776ebca783071b9',
                               # Explicit saves also upgrade Arrival and verify the chosen routing state.
                               'patch_game_fixes': 'e1a02bd61fadaf7b653673797e5e5c3153e68c74d977720741dcd1217d5be475',
                               'map_recovery_settings': '944ef390cce41e5c466d21543648d313efe3943fb8686815a7319abda64fbab0',
                               'patch_map_recovery': 'afabc0c94039f179a2fb5218e11a2e55d4df4b37445fea153453fafd3d697451',
                               'group_penalty': '67cb686d45618ef817702105acc846c0e9399de6a4e4ea85bd66c987d904fef2',
                               'write': '12037f85ec13579255c14f82d5d9a7202a2d2ceed0bd98377d4cfdeaaccfa109'},
            'RulesetEditor': {'__init__': '0b990b62488afeb69c38141e434adb655c474a4646e26cf1c6883189a2d40804',
                              'read_values': '05a75cb269eab5679266e31fbd1f00a49639f734f0c711dd9ad0b32edf667f85',
                              '_records': '070410f2318273df52e3d61710a7b23d8b018fa8d82a9549d438a36a43011778',
                              'write_values': 'd30f5628097b1340169cd1b51de11402c3d87cef50cf2dc0afeca9b5acb2a991',
                              '_count_pos': '3a3a1d7bf4fc6fd5affc714f912cb6681bd2ff8f98425db5c0589e76562c1a1b'}}}


# 0.2.7 routing adds guarded destination/seed hooks and graph invalidation.
ROUTING_NATIVE_METHODS = {
    'System.Boolean CitizenData::TickIdle(System.UInt32,System.UInt64&)':
        '37c3531e99594d18420a6faf74a938b1b6780653b44c38193305739673374bd6',
    'System.Void LineData::PreReplaceStop(IStopData,IStopData)':
        '3e7e81e063cbdcd037cb2d3b6764c21b4e4577ddccdc97020339fe63a621e729',
    'System.Void PathManager/AddSegmentAction::Execute(PathManager/Layer)':
        'b799a81fae3e706145235557db9f7d709ccdeab3c8e7eda6d1c2f89f44bde361',
    'System.Void PathManager/RemoveSegmentAction::Execute(PathManager/Layer)':
        'c9b1bface6ab1071cfb177ed8f3f7976de23c5dcf33642bf9317a51c588a2339',
    'System.Void TransportManager::set_serializableData(TransportManager/SerializableData)':
        'ed50df03674ab594707eb7ab68db316f1b68e6fd5b7fdb0cc2670868bdd2b985',
}
TICK_IDLE = 'System.Boolean CitizenData::TickIdle(System.UInt32,System.UInt64&)'
# The approved 0.2.6 daily/transit scenario already changes the original TickIdle.
BASELINE_TICK_IDLE_WITHOUT_ARRIVAL = 'bd8ae4020424e4c85df4e1528c2fa9e2c1b833b7dcdd1209c97c652b9f8be656'


class BackendBoundaryTests(unittest.TestCase):
    def test_pure_imports_and_public_signatures(self):
        before = EXPECTED
        import cim2_modifier as compatibility
        for name in ('model_settings', 'assembly_editor', 'ruleset_editor', 'file_storage', 'cli_smoke'):
            importlib.import_module(name)
        for name, signature in before['signatures'].items():
            self.assertEqual(str(inspect.signature(getattr(compatibility, name))), signature, name)
        probabilities = compatibility.validate_chain_probabilities(compatibility.CHAIN_RECOMMENDED_BP)
        self.assertTrue(all(sum(row.values()) == 10000 for groups in probabilities.values() for row in groups.values()))
        self.assertEqual(compatibility.select_chain_template_id({'0': 10000}, 9999), 0)
        self.assertEqual(compatibility.pack_daily_plan(0, 1), 15)
        self.assertFalse(any(name == 'tkinter' or name.startswith(('PySide6', 'clr', 'System'))
                             for name in sys.modules))

    def test_extracted_algorithm_bodies_are_identical(self):
        before = EXPECTED
        for module, class_name in [('assembly_editor', 'AssemblyEditor'), ('ruleset_editor', 'RulesetEditor')]:
            tree = ast.parse((ROOT / 'src' / (module + '.py')).read_text(encoding='utf-8'))
            cls = next(n for n in tree.body if isinstance(n, ast.ClassDef) and n.name == class_name)
            self.assertTrue(set(before['bodies'][class_name]).issubset(
                {method.name for method in cls.body if isinstance(method, ast.FunctionDef)}))
            for method in cls.body:
                if isinstance(method, ast.FunctionDef) and method.name in before['bodies'][class_name]:
                    # Documentation can be corrected without modifying executable statements.
                    body = method.body[1:] if isinstance(method.body[0], ast.Expr) and isinstance(method.body[0].value, ast.Constant) and isinstance(method.body[0].value.value, str) else method.body
                    actual = ast.dump(ast.Module(body=body, type_ignores=[]), include_attributes=False)
                    self.assertEqual(hashlib.sha256(actual.encode()).hexdigest(), before['bodies'][class_name][method.name], method.name)

    def test_invalid_cli_reports_failure_without_gui_imports(self):
        with tempfile.TemporaryDirectory(dir=ROOT / 'jobs') as folder:
            target = Path(folder) / 'invalid.dll'
            code = "import sys,cim2_modifier; sys.argv=['modifier','--packaged-smoke-test',sys.argv[1]]\ntry: cim2_modifier.main()\nexcept SystemExit as e:\n assert not any(n=='tkinter' or n.startswith('PySide6') for n in sys.modules); raise"
            result = subprocess.run([sys.executable, '-c', code, str(target)], env={**os.environ, 'PYTHONPATH': str(ROOT / 'src')}, capture_output=True, text=True)
            self.assertEqual(result.returncode, 1, result.stderr)
            self.assertNotIn('AssertionError', result.stderr)
            report = json.loads((target.parent / 'packaged_smoke_result.json').read_text(encoding='utf-8'))
            self.assertFalse(report['ok'])
            self.assertIn('ValueError', report['error'])

    def test_z_real_patch_methods_and_metadata_match_original_snapshot(self):
        import cim2_modifier as mod
        source = ROOT / 'data/test_Assembly-CSharp.dll'
        self.assertTrue(source.exists(), 'Real isolated baseline fixture is required')
        self.assertEqual(mod.sha256(source), mod.EXPECTED_ASSEMBLY_SHA256)
        import clr
        clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from Mono.Cecil import AssemblyDefinition
        from ui_mesh_patch import _fingerprint
        folder = ROOT / 'jobs/test_workspace/ui-task2-after'
        folder.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=folder) as temporary:
            target = Path(temporary) / 'Assembly-CSharp.dll'
            shutil.copy2(source, target)
            editor = mod.AssemblyEditor(target)
            try:
                values = editor.citizen_values()
                values['TimeImportance'][0] = 17
                editor.patch_citizen_weights(values)
                editor.patch_group_penalty(204800)
                editor.patch_daily_plan_schedule(chain_mode='template', chain_probabilities=mod.CHAIN_RECOMMENDED_BP,
                                                 max_lines=2, activity_probabilities={**mod.ACTIVITY_PROBABILITY_DEFAULTS, 'second_leisure_roll': 1},
                                                 evening_supplement_percent=35)
            finally:
                editor.close()
            for method in ('patch_game_fixes', 'patch_map_recovery'):
                editor = mod.AssemblyEditor(target)
                try:
                    getattr(editor, method)(True)
                finally:
                    editor.close()
            assembly = AssemblyDefinition.ReadAssembly(str(target))
            try:
                def walk(types):
                    for owner in types:
                        yield owner
                        yield from walk(owner.NestedTypes)

                def fingerprints(module, names=None):
                    return {str(method.FullName): _fingerprint(method)
                            for owner in walk(module.Types)
                            for method in owner.Methods
                            if method.HasBody and (names is None or str(method.FullName) in names)}

                def digest(values):
                    return hashlib.sha256(json.dumps(values, sort_keys=True).encode()).hexdigest()

                def is_arrival_method(name):
                    owner = name.split(' ', 1)[1].split('::', 1)[0]
                    return owner == 'CIM2ArrivalMargin' or owner.startswith('CIM2ArrivalMargin/')

                def unrelated(methods):
                    return {name: value for name, value in methods.items()
                            if name not in ROUTING_NATIVE_METHODS and not is_arrival_method(name)}

                methods = fingerprints(assembly.MainModule)
                # Rebuild only the map helper from its immutable mainline template.
                # Compare both map states with the published 0.2.6 scenario below.
                import map_recovery_patch as mapping
                from map_recovery_blob import LEGACY_BLOBS
                from unittest.mock import patch
                self.assertTrue(mapping.map_recovery_enabled(assembly.MainModule))
                self.assertTrue(mapping.configure_map_recovery(assembly.MainModule, False))
                with patch.object(mapping, 'BLOB', LEGACY_BLOBS['f68472d']):
                    self.assertTrue(mapping.configure_map_recovery(assembly.MainModule, True))
                legacy_methods = fingerprints(assembly.MainModule)
                self.assertEqual(
                    {k: v for k, v in methods.items() if ' CIM2MapRecoveryV1::' not in k},
                    {k: v for k, v in legacy_methods.items() if ' CIM2MapRecoveryV1::' not in k},
                    'Map repair changed an unrelated method or native hook')
                # These projections of the published 0.2.6 snapshot exclude only
                # the Arrival owner subtree and the five named native hooks.
                untouched = unrelated(methods)
                # Preview cache recovery adds CachedPreview, OpenPreview and VerifyPreviews.
                # ReadCachedWorkshop and the map helper initializer also change.
                self.assertEqual(len(untouched), 4891)
                self.assertEqual(digest(untouched),
                                 '5db445d9445c22b21e104f4728d463edd9d28875d572d7820ac0bb6e44a2fdcd')
                untouched_legacy = unrelated(legacy_methods)
                self.assertEqual(len(untouched_legacy), 4883)
                self.assertEqual(digest(untouched_legacy),
                                 '068732c7d21756c1e2c0e3458f42a9bedab2f69c117507f7f550db967cd0afa8')
                arrival_methods = {name: value for name, value in methods.items() if is_arrival_method(name)}
                self.assertEqual(len(arrival_methods), 176)
                self.assertEqual(digest(arrival_methods),
                                 '8cac0d52387e70cc880a39b6c9c7c4de5f363e96c52cf05e3bf502b20a1b1a69')
                for name, expected in ROUTING_NATIVE_METHODS.items():
                    self.assertEqual(methods[name], expected, name)

                from arrival_async_patch import remove_hooks
                remove_hooks(assembly.MainModule)
                native = AssemblyDefinition.ReadAssembly(str(source))
                try:
                    restored = fingerprints(assembly.MainModule, ROUTING_NATIVE_METHODS)
                    expected = fingerprints(native.MainModule, ROUTING_NATIVE_METHODS)
                    expected[TICK_IDLE] = BASELINE_TICK_IDLE_WITHOUT_ARRIVAL
                    self.assertEqual(restored, expected)
                finally:
                    native.Dispose()
            finally:
                assembly.Dispose()
            metadata = json.loads(target.with_suffix('.dll.cim2mod.json').read_text(encoding='utf-8'))
            metadata.pop('modified_sha256')
            self.assertIs(metadata['game_fixes'].pop('stage_transit'), False)
            self.assertIs(metadata['game_fixes'].pop('multiplayer_sync'), False)
            self.assertEqual(hashlib.sha256(json.dumps(metadata, sort_keys=True).encode()).hexdigest(),
                             '97204fffd07f793a91d459417dcc0e4f89e82c106be1565e5b35c24f4ac6bcfa')


if __name__ == '__main__':
    unittest.main()
