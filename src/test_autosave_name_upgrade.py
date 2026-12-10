"""Strict upgrade of the exact reviewed preview runtime on isolated native DLLs."""
import base64
import hashlib
import json
from pathlib import Path
from types import SimpleNamespace
import unittest
from unittest.mock import patch
import clr

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from System import Array, Byte, Int32
from System.IO import MemoryStream
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import Instruction as I, OpCodes as O
import autosave_patch as autosave
from autosave_legacy_v1 import BLOB as LEGACY_BLOB
from autosave_editor import DEFAULT_SETTINGS

SETTINGS = dict(quicksave_enabled=False, interval_minutes=19, daily_enabled=True,
                city_name='秋山市n6', daily_directory=r'D:\中文 存档')

def legacy_template():
    stream = MemoryStream(Array[Byte](base64.b64decode(LEGACY_BLOB)))
    return AssemblyDefinition.ReadAssembly(stream), stream

def install_legacy(module):
    with patch.object(autosave, '_template', side_effect=legacy_template):
        helper = autosave._install(module)
    for method in helper.Methods:
        key = autosave.GETTERS.get(str(method.Name))
        if key is None:
            continue
        value = SETTINGS[key]
        method.Body.Instructions.Clear()
        instruction = (I.Create(O.Ldc_I4_1 if value else O.Ldc_I4_0) if type(value) is bool
                       else I.Create(O.Ldc_I4, Int32(value)) if type(value) is int
                       else I.Create(O.Ldstr, value))
        method.Body.Instructions.Add(instruction)
        method.Body.Instructions.Add(I.Create(O.Ret))
    return helper

class NameUpgradeTests(unittest.TestCase):
    def test_legacy_settings_upgrade_without_changes_and_other_patches_survive(self):
        self.assertTrue(callable(getattr(autosave, 'needs_upgrade', None)), 'Missing strict runtime upgrade detection')
        from stage_transit_patch import install_stage_transit, inspect_stage_transit
        from map_recovery_patch import configure_map_recovery, map_recovery_enabled
        assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
        out = ROOT / 'jobs/test_workspace/autosave-name-upgrade'
        out.mkdir(parents=True, exist_ok=True)
        try:
            module = assembly.MainModule
            install_stage_transit(module)
            configure_map_recovery(module, True)
            install_legacy(module)
            self.assertEqual(autosave.read_autosave(module), SETTINGS)
            self.assertTrue(autosave.needs_upgrade(module))
            assembly.Write(str(out / 'legacy.dll'))
            legacy_file = out / 'legacy.dll'
            legacy_file.with_suffix('.dll.cim2mod.json').write_text(json.dumps(dict(
                base_sha256=hashlib.sha256((ROOT / 'data/test_Assembly-CSharp.dll').read_bytes()).hexdigest(),
                modified_sha256=hashlib.sha256(legacy_file.read_bytes()).hexdigest(),
                plan_schedule={'enabled': False}, autosave=dict(SETTINGS, schema_version=1),
                private_probe={'keep': [1, 2]}), ensure_ascii=False), encoding='utf-8')
            from autosave_editor import needs_upgrade as editor_needs_upgrade
            self.assertTrue(editor_needs_upgrade(SimpleNamespace(data=legacy_file.read_bytes())))
            before = {str(m.FullName): autosave.fingerprint(m, native=True)
                      for t in autosave.walk(module.Types) if not str(t.FullName).startswith(autosave.HELPER)
                      for m in t.Methods if m.HasBody and (str(t.FullName), str(m.Name)) in autosave.TARGETS}
            self.assertTrue(autosave.configure_autosave(module, SETTINGS))
            self.assertFalse(autosave.needs_upgrade(module))
            self.assertEqual(autosave.read_autosave(module), SETTINGS)
            self.assertTrue(inspect_stage_transit(module))
            self.assertTrue(map_recovery_enabled(module))
            after = {str(m.FullName): autosave.fingerprint(m, native=True)
                     for t in autosave.walk(module.Types) for m in t.Methods
                     if m.HasBody and (str(t.FullName), str(m.Name)) in autosave.TARGETS}
            self.assertEqual(before, after)
            assembly.Write(str(out / 'upgraded.dll'))
            self.assertFalse(editor_needs_upgrade(SimpleNamespace(data=(out / 'upgraded.dll').read_bytes())))
            self.assertFalse(autosave.configure_autosave(module, SETTINGS))
            self.assertTrue(autosave.remove_autosave(module))
            self.assertTrue(inspect_stage_transit(module))
            self.assertTrue(map_recovery_enabled(module))
            self.assertEqual(autosave.read_autosave(module), DEFAULT_SETTINGS)
            self.assertFalse(autosave.needs_upgrade(module))
        finally:
            assembly.Dispose()
        for filename, upgrade in (('legacy.dll', True), ('upgraded.dll', False)):
            assembly = AssemblyDefinition.ReadAssembly(str(out / filename))
            try:
                self.assertEqual(autosave.read_autosave(assembly.MainModule), SETTINGS)
                self.assertEqual(autosave.needs_upgrade(assembly.MainModule), upgrade)
                self.assertTrue(autosave.remove_autosave(assembly.MainModule))
            finally:
                assembly.Dispose()

    def test_unknown_legacy_mutation_cannot_be_read_upgraded_or_removed(self):
        assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
        try:
            module = assembly.MainModule
            helper = install_legacy(module)
            method = next(m for m in helper.Methods if str(m.Name) == 'NameFromPath')
            literal = next(i for i in method.Body.Instructions if str(i.OpCode) == 'ldstr' and str(i.Operand) == 'quicksave')
            literal.Operand = 'tampered-quicksave'
            for operation in (autosave.read_autosave,
                              autosave.needs_upgrade,
                              lambda m: autosave.configure_autosave(m, SETTINGS),
                              autosave.remove_autosave):
                with self.assertRaises(RuntimeError):
                    operation(module)
        finally:
            assembly.Dispose()

def midnight_template():
    from autosave_legacy_midnight import BLOB
    stream = MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    return AssemblyDefinition.ReadAssembly(stream), stream


class MidnightUpgradeTests(NameUpgradeTests):
    """The distributed f68472d runtime must upgrade even with unchanged settings."""
    def setUp(self):
        replacement = patch(__name__ + '.legacy_template', side_effect=midnight_template)
        replacement.start()
        self.addCleanup(replacement.stop)

    def test_midnight_runtime_coexists_with_multiplayer_before_and_after_upgrade(self):
        from multiplayer_sync_patch import set_enabled, inspect as inspect_multiplayer
        assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
        try:
            module = assembly.MainModule
            set_enabled(module, True)
            install_legacy(module)
            self.assertTrue(inspect_multiplayer(module)['enabled'])
            self.assertEqual(autosave.read_autosave(module), SETTINGS)
            self.assertTrue(autosave.needs_upgrade(module))
            self.assertTrue(autosave.configure_autosave(module, SETTINGS))
            self.assertFalse(autosave.needs_upgrade(module))
            self.assertEqual(autosave.read_autosave(module), SETTINGS)
            self.assertTrue(inspect_multiplayer(module)['enabled'])
        finally:
            assembly.Dispose()


if __name__ == '__main__':
    unittest.main()
