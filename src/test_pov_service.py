"""Standalone and paired POV installs must agree on the executable state."""
from copy import deepcopy
import hashlib
import json
import os
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / 'jobs/pov-local/tmp'
WORK.mkdir(parents=True, exist_ok=True)
os.environ['TEMP'] = os.environ['TMP'] = str(WORK)
os.environ['PYTHONDONTWRITEBYTECODE'] = '1'

from application.editor_service import EditorService, OperationError
from application.editor_session import EditorSession
from application.settings_schema import SaveScope, ValidatedChanges, parse_value
from assembly_editor import AssemblyEditor
from file_storage import sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256
import pov_blob
import pov_component as component
import pov_patch as pov

KEY = 'fixes.pov_camera'
BASE = ROOT / 'data/test_Assembly-CSharp.dll'
ALL = SaveScope.ALL_CHANGES


def method(module, owner, name):
    result, = [m for m in module.GetType(owner).Methods if str(m.Name) == name]
    return result


class ComponentTests(unittest.TestCase):
    def test_template_inputs(self):
        self.assertEqual(pov_blob.REFERENCE_SHA256.upper(), EXPECTED_ASSEMBLY_SHA256)
        self.assertEqual(pov_blob.SOURCE_SHA256,
                         {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in pov.SOURCES})
        self.assertEqual(pov_blob.DEPENDENCIES[pov.CECIL.name], sha256(pov.CECIL).lower())
        managed = os.environ.get('CIM2_MANAGED_ROOT')
        if managed:
            for name in ('mscorlib.dll', 'System.dll', 'UnityEngine.dll',
                         'Assembly-UnityScript-firstpass.dll', 'Assembly-CSharp-firstpass.dll'):
                self.assertEqual(pov_blob.DEPENDENCIES[name], sha256(Path(managed) / name).lower())

    def test_exact_inverse_rejects_unrecognized_component(self):
        assembly = pov._load(BASE.read_bytes())
        self.addCleanup(assembly.Dispose)
        module = assembly.MainModule
        self.assertFalse(component.inspect(module))
        self.assertTrue(component.set_enabled(module, True))
        self.assertFalse(component.set_enabled(module, True))
        from Mono.Cecil.Cil import Instruction, OpCodes
        for owner, name in ((pov.HELPER, 'HudUpdate'), ('CameraController', 'OnGUI'),
                            ('SettingsDialog', 'OnApply'), ('SelectionPanel', 'OnCimodPov'),
                            ('ObjectManager', 'UpdateGameObjects')):
            code = method(module, owner, name).Body.Instructions
            code.Insert(0, Instruction.Create(OpCodes.Nop))
            try:
                with self.subTest(owner=owner, name=name), self.assertRaises(RuntimeError):
                    component.set_enabled(module, False)
            finally:
                code.RemoveAt(0)
        other = method(module, 'CameraController', 'Update').Body.Instructions
        other.Insert(0, Instruction.Create(OpCodes.Call, method(module, pov.HELPER, 'EndVisibility')))
        with self.assertRaises(RuntimeError):
            component.set_enabled(module, False)
        other.RemoveAt(0)
        helper = module.GetType(pov.HELPER)
        field = helper.Fields[0]
        name = str(field.Name)
        field.Name = name + '_changed'
        with self.assertRaises(RuntimeError):
            component.set_enabled(module, True)
        field.Name = name
        self.assertTrue(component.set_enabled(module, False))
        self.assertFalse(component.set_enabled(module, False))
        pov._check_original(module)

    def test_unknown_generation(self):
        assembly = pov._load(BASE.read_bytes())
        self.addCleanup(assembly.Dispose)
        module = assembly.MainModule
        from Mono.Cecil import TypeDefinition, TypeAttributes
        module.Types.Add(TypeDefinition('', 'CIM2PovCameraV0', TypeAttributes.Public, module.TypeSystem.Object))
        with self.assertRaises(RuntimeError):
            component.set_enabled(module, True)


class ServiceTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory(dir=WORK)
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)
        self.target = self.folder / 'Assembly-CSharp.dll'
        self.meta = self.target.with_suffix('.dll.cim2mod.json')
        shutil.copy2(BASE, self.target)
        self.future = {'notes': ['future', 91]}
        self.meta.write_text(json.dumps({
            'base_sha256': EXPECTED_ASSEMBLY_SHA256, 'modified_sha256': sha256(self.target),
            'game_fixes': {'pov_camera': True, 'unknown': self.future}, 'plan_schedule': {'enabled': False},
            'future': self.future,
        }), encoding='utf-8')
        self.service = EditorService(self.folder / 'backups')
        guard = patch.object(pov, '_build', side_effect=AssertionError('Runtime compilation'))
        guard.start()
        self.addCleanup(guard.stop)

    def save(self, snapshot, changes):
        session = EditorSession(snapshot)
        for key, value in changes.items():
            session.set_value(key, value)
        plan = session.validate(ALL)
        self.assertIsInstance(plan, ValidatedChanges)
        return self.service.save(snapshot, plan, ALL)

    def test_paired_changes_and_coexistence(self):
        before = self.service.inspect(self.target)
        self.assertIs(before.values[KEY], False)
        for bad in (1, None, 'true'):
            with self.assertRaises(ValueError):
                parse_value(KEY, bad)
        session = EditorSession(before)
        session.set_value(KEY, True)
        for scope in SaveScope:
            if scope != ALL:
                self.assertFalse(session.validate(scope).dirty_keys)
        with patch.object(pov, 'SOURCES', (self.folder / 'missing.cs',)):
            enabled = self.save(before, {KEY: True, 'fixes.object_display': True, 'hidpi.enabled': True,
                                         'autosave.quicksave_enabled': True, 'simulation.enabled': True,
                                         'fixes.bus_timetable': True})
        self.assertTrue(enabled.changed)
        self.assertEqual(enabled.backup.dll_sha256, EXPECTED_ASSEMBLY_SHA256)
        active = enabled.snapshot
        self.assertIs(active.values[KEY], True)
        self.assertIs(active.metadata['editor_settings'][KEY], True)
        clean = self.save(active, {})
        self.assertFalse(clean.changed)
        self.assertEqual(clean.snapshot.identity, active.identity)
        with patch.object(AssemblyEditor, 'patch_pov_camera', side_effect=AssertionError('POV was clean')):
            updated = self.save(active, {'transit.group_penalty': '204800', 'hidpi.enabled': False})
        self.assertIs(updated.snapshot.values[KEY], True)
        self.assertEqual(updated.snapshot.values['transit.group_penalty'], 204800)
        disabled = self.save(updated.snapshot, {KEY: False})
        expected = deepcopy(updated.snapshot.values)
        expected[KEY] = False
        self.assertEqual(disabled.snapshot.values, expected)
        self.assertEqual(disabled.snapshot.metadata['future'], self.future)
        self.assertEqual(disabled.snapshot.metadata['game_fixes']['unknown'], self.future)
        self.assertFalse(disabled.snapshot.metadata['game_fixes']['pov_camera'])
        self.assertFalse(self.save(disabled.snapshot, {}).changed)
        assembly = pov._load(self.target.read_bytes())
        try:
            pov._check_original(assembly.MainModule)
        finally:
            assembly.Dispose()

    def test_pair_rollback_restore_and_corrupt_input(self):
        before = self.service.inspect(self.target)
        original = self.target.read_bytes(), self.meta.read_bytes()
        inspect = self.service.inspect
        def fail_final(path):
            if Path(path).resolve() == self.target.resolve():
                raise RuntimeError('Controlled readback failure')
            return inspect(path)
        with patch.object(self.service, 'inspect', side_effect=fail_final), self.assertRaises(OperationError) as failure:
            self.save(before, {KEY: True})
        self.assertEqual(failure.exception.file_state, 'rolled_back')
        self.assertEqual((self.target.read_bytes(), self.meta.read_bytes()), original)
        enabled = self.save(before, {KEY: True})
        restored = self.service.restore(enabled.snapshot, enabled.backup)
        self.assertIs(restored.snapshot.values[KEY], False)
        self.assertEqual((self.target.read_bytes(), self.meta.read_bytes()), original)
        self.save(restored.snapshot, {KEY: True})
        assembly = pov._load(self.target.read_bytes())
        try:
            from Mono.Cecil.Cil import Instruction, OpCodes
            method(assembly.MainModule, pov.HELPER, 'Before').Body.Instructions.Insert(0, Instruction.Create(OpCodes.Nop))
            assembly.Write(str(self.target))
        finally:
            assembly.Dispose()
        meta = json.loads(self.meta.read_text(encoding='utf-8'))
        meta['modified_sha256'] = sha256(self.target)
        meta['game_fixes']['pov_camera'] = False
        self.meta.write_text(json.dumps(meta), encoding='utf-8')
        damaged = self.target.read_bytes(), self.meta.read_bytes()
        with self.assertRaises(OperationError):
            self.service.inspect(self.target)
        self.assertEqual((self.target.read_bytes(), self.meta.read_bytes()), damaged)


if __name__ == '__main__':
    unittest.main(verbosity=2)
