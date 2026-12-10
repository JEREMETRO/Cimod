"""Exercise original-value transit saves from trusted older sidecars."""
import json
from pathlib import Path
import shutil
import tempfile
import unittest

from application.editor_service import EditorService, OperationError
from application.editor_session import EditorSession
from application.settings_schema import SaveScope
from assembly_editor import AssemblyEditor
from autosave_editor import _read_runtime
from transit_install import installed_transit_settings


ROOT = Path(__file__).resolve().parents[1]


class TransitSettingsUpgradeTests(unittest.TestCase):
    def test_partial_sidecar_preserves_installed_transit_options(self):
        workspace = ROOT / 'jobs/test_workspace'
        workspace.mkdir(parents=True, exist_ok=True)
        for buffer in (45, 30, 60):
            with self.subTest(buffer=buffer), tempfile.TemporaryDirectory(dir=workspace) as working:
                folder = Path(working)
                assembly = folder / 'Assembly-CSharp.dll'
                metadata = assembly.with_suffix('.dll.cim2mod.json')
                shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', assembly)
                editor = AssemblyEditor(assembly)
                try:
                    editor.patch_transit_options(9, 3, True, 170, buffer, 203, 37)
                finally:
                    editor.close()
                complete = json.loads(metadata.read_text(encoding='utf-8'))
                complete['unknown'] = {'keep': ['value']}
                schedule = complete['plan_schedule']
                for key in ('transit_first_departure_buffer_minutes', 'transit_service_enabled',
                            'max_lines', 'transit_search_strength', 'transit_time_multiplier'):
                    del schedule[key]
                metadata.write_text(json.dumps(complete), encoding='utf-8')
                app = EditorService(folder / 'backup')
                original = app.inspect(assembly)
                self.assertEqual(original.values['transit.first_buffer_minutes'], buffer)
                self.assertEqual(original.values['transit.time_multiplier'], 9)
                self.assertEqual(original.values['transit.max_lines'], 3)
                self.assertEqual(original.values['transit.search_strength'], 203)
                self.assertEqual(original.values['transit.candidate_percent'], 37)
                self.assertTrue(original.values['transit.service_enabled'])
                draft = EditorSession(original)
                draft.set_value('transit.service_gap_minutes', '171')
                result = app.save(original, draft.validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES)
                self.assertEqual(result.snapshot.metadata['unknown'], {'keep': ['value']})
                expected = dict(transit_service_enabled=True, transit_service_gap_minutes=171,
                                transit_first_departure_buffer_minutes=buffer, max_lines=3,
                                transit_search_strength=203)
                editor = AssemblyEditor(assembly)
                try:
                    self.assertEqual(_read_runtime(editor, installed_transit_settings), expected)
                    self.assertEqual(editor.transit_time_multiplier(), 9)
                    self.assertEqual(editor.transit_candidate_percent(), 37)
                finally:
                    editor.close()
                for key, val in expected.items():
                    self.assertEqual(result.snapshot.metadata['plan_schedule'][key], val)

                # A missing or mismatched whole sidecar still does not vouch for a DLL.
                current = assembly.read_bytes()
                metadata.unlink()
                with self.assertRaises(OperationError):
                    app.inspect(assembly)
                metadata.write_text(json.dumps(complete), encoding='utf-8')
                with self.assertRaises(OperationError):
                    app.inspect(assembly)
                self.assertEqual(assembly.read_bytes(), current)


if __name__ == '__main__':
    unittest.main()
