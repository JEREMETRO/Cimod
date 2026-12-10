"""Actual spacing-preview DLL upgrades through one unified save transaction."""
import json
from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import SaveScope
from model_settings import EXPECTED_ASSEMBLY_SHA256
import file_storage
from test_hidpi_editor import HiDpiEditorTests, ROOT
import unittest


class HiDpiUpgradeTests(HiDpiEditorTests):
    def test_spacing_preview_unified_save_upgrades_without_toggle(self):
        import base64
        import clr
        from unittest.mock import patch as mocked
        from System import Array, Byte
        from System.IO import MemoryStream
        clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from Mono.Cecil import AssemblyDefinition
        import hidpi_patch as hp
        from hidpi_legacy_v1 import SPACING_BLOB
        from test_hidpi_patch import legacy_specs
        def old_template():
            stream=MemoryStream(Array[Byte](base64.b64decode(SPACING_BLOB)))
            return AssemblyDefinition.ReadAssembly(stream),stream
        original_stream=MemoryStream(Array[Byte](self.target.read_bytes()))
        a=AssemblyDefinition.ReadAssembly(original_stream)
        try:
            with mocked.object(hp,'SPECS',{k:tuple(v for v in vs if v not in ('@FontRelativeSize','FontTextEffect','@FontPreparePanel','^WindowFlash','@EndSettingsWindow','^FocusCallbacks','@EndFontDrawLabel')) for k,vs in hp.SPECS.items() if k[0]!='SettingsDialog' and k not in hp.OPTIMIZATION_METHODS and k not in hp.PANEL_SOURCE_METHODS and k not in hp.DISPLAY_SOURCE_METHODS}),mocked.object(hp,'_template',old_template):
                hp._install(a.MainModule)
            a.Write(str(self.target))
        finally:
            a.Dispose()
            original_stream.Dispose()
        self.sidecar.write_text(json.dumps({'base_sha256':EXPECTED_ASSEMBLY_SHA256,
            'modified_sha256':file_storage.sha256(self.target),'plan_schedule':{'enabled':False},
            'hidpi':{'enabled':True,'schema_version':1}}),encoding='utf-8')
        service=EditorService(backup_root=self.folder/'backups')
        snapshot=service.inspect(self.target)
        self.assertTrue(snapshot.values['hidpi.enabled'])
        self.assertTrue(snapshot.values['hidpi.requires_upgrade'])
        session=EditorSession(snapshot)
        changes=session.validate(SaveScope.ALL_CHANGES)
        self.assertIn('hidpi.enabled',changes.dirty_keys)
        result=service.save(snapshot,changes,SaveScope.ALL_CHANGES)
        self.assertTrue(result.snapshot.values['hidpi.enabled'])
        self.assertFalse(result.snapshot.values['hidpi.requires_upgrade'])


if __name__ == '__main__':
    result=unittest.TextTestRunner(verbosity=2).run(unittest.TestSuite([
        HiDpiUpgradeTests('test_spacing_preview_unified_save_upgrades_without_toggle')]))
    raise SystemExit(not result.wasSuccessful())
