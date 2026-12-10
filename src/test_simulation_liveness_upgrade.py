"""Unchanged enabled legacy optimization remains saveable for liveness upgrade."""
from copy import deepcopy
import hashlib
import json
import os
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch

os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')

from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope, ValidatedChanges, validate_draft
from file_storage import sha256 as file_sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'jobs/vehicle-stall-20261102/regression'
FLAG = 'simulation.requires_upgrade'
KEY = 'simulation.enabled'


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


class UpgradeDraftTests(unittest.TestCase):
    def snapshot(self, flag=True):
        values = {KEY: True, 'simulation.x64_enabled': False}
        if flag is not None:
            values[FLAG] = flag
        return EditorSnapshot(FileIdentity(Path('legacy.dll'), 'a' * 64, None), values, {}, 'fixture')

    def test_unchanged_old_enabled_option_is_dirty_in_upgrade_scopes(self):
        for scope in (SaveScope.ALL_CHANGES, SaveScope.SIMULATION_FIX):
            with self.subTest(scope=scope):
                changes = validate_draft(self.snapshot(), {}, False, scope)
                self.assertIsInstance(changes, ValidatedChanges)
                self.assertEqual(changes.dirty_keys, frozenset({KEY}))
                self.assertIs(changes.values[KEY], True)

    def test_unrelated_scopes_do_not_force_upgrade_or_take_its_draft(self):
        for scope in SaveScope:
            if scope in (SaveScope.ALL_CHANGES, SaveScope.SIMULATION_FIX):
                continue
            with self.subTest(scope=scope):
                changes = validate_draft(self.snapshot(), {KEY: False}, False, scope)
                self.assertIsInstance(changes, ValidatedChanges)
                self.assertFalse(changes.dirty_keys)
                self.assertIs(changes.values[KEY], True)

    def test_upgrade_flag_does_not_prevent_disabling_optimization(self):
        for scope in (SaveScope.ALL_CHANGES, SaveScope.SIMULATION_FIX):
            with self.subTest(scope=scope):
                changes = validate_draft(self.snapshot(), {KEY: False}, False, scope)
                self.assertIsInstance(changes, ValidatedChanges)
                self.assertEqual(changes.dirty_keys, frozenset({KEY}))
                self.assertIs(changes.values[KEY], False)

    def test_current_or_unmarked_snapshot_does_not_force_save(self):
        for flag in (None, False):
            for scope in (SaveScope.ALL_CHANGES, SaveScope.SIMULATION_FIX):
                with self.subTest(flag=flag, scope=scope):
                    changes = validate_draft(self.snapshot(flag), {}, False, scope)
                    self.assertIsInstance(changes, ValidatedChanges)
                    self.assertFalse(changes.dirty_keys)


class UpgradeUiTests(unittest.TestCase):
    def test_unchanged_legacy_flag_enables_actual_save_button(self):
        from qt_test_support import synthetic_session
        from ui.app import create_application
        from ui.window import ModifierWindow
        application = create_application(['simulation-liveness-upgrade-test'])
        initial = synthetic_session().snapshot
        values = dict(initial.values, **{KEY: True, 'simulation.x64_enabled': False, FLAG: True})
        snapshot = EditorSnapshot(initial.identity, values, initial.metadata, initial.compatibility)
        session = EditorSession(snapshot)
        self.assertFalse(session.active_dirty_keys)
        window = ModifierWindow(None)
        try:
            window.set_session(session)
            self.assertTrue(window.save_button.isEnabled(), 'A required upgrade must be saveable without toggling another option')
            values[FLAG] = False
            window.set_session(EditorSession(EditorSnapshot(initial.identity, values, initial.metadata, initial.compatibility)))
            self.assertFalse(window.save_button.isEnabled(), 'An unchanged current optimization must stay clean')
        finally:
            window.close()
            window.deleteLater()
            application.processEvents()


class UpgradeServiceTests(unittest.TestCase):
    def test_real_unchanged_legacy_install_upgrades_and_preserves_options_metadata_and_blob(self):
        import clr
        clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from Mono.Cecil import AssemblyDefinition
        from transit_install import install_transit_guards
        import simulation_optimization as component
        from simulation_path_liveness import has_liveness_fix

        OUT.mkdir(parents=True, exist_ok=True)
        blob = ROOT / 'src/simulation_optimization_blob.py'
        original_blob_hash = digest(blob)
        frozen = OUT / 'old-optimized.dll'
        frozen_hash = digest(frozen) if frozen.exists() else None
        with tempfile.TemporaryDirectory(prefix='upgrade-', dir=OUT) as temporary:
            folder = Path(temporary)
            target = folder / 'Assembly-CSharp.dll'
            recipe = 'frozen original generated old-optimized.dll'
            if frozen.is_file():
                shutil.copy2(frozen, target)
            else:
                # Generate the actual historical component recipe without its
                # later safety injection; the complete proof and blob remain
                # real, and the resulting DLL must pass ordinary inspection.
                recipe = 'current baseline install with historical no-safety transformation'
                assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
                try:
                    install_transit_guards(assembly.MainModule, 2, True, 180, 45)
                    with patch('simulation_path_liveness.repair_max_lines', return_value=None):
                        self.assertTrue(component.install(assembly.MainModule))
                    assembly.Write(str(target))
                finally:
                    assembly.Dispose()
            legacy = AssemblyDefinition.ReadAssembly(str(target))
            try:
                self.assertTrue(component.inspect(legacy.MainModule))
                self.assertFalse(has_liveness_fix(legacy.MainModule))
            finally:
                legacy.Dispose()
            original_dll_hash = digest(target)
            future = {'nested': {'keep': [23, 'unknown'], 'enabled': False}}
            sidecar = target.with_suffix('.dll.cim2mod.json')
            sidecar.write_text(json.dumps({
                'base_sha256': EXPECTED_ASSEMBLY_SHA256,
                'modified_sha256': file_sha256(target),
                'plan_schedule': {'enabled': False},
                'simulation_optimization': {'enabled': True},
                'future_liveness_test': future,
            }), encoding='utf-8')
            service = EditorService(folder / 'backups')
            before = service.inspect(target)
            self.assertIs(before.values[KEY], True)
            self.assertIs(before.values[FLAG], True)
            session = EditorSession(before)
            self.assertFalse(session.active_dirty_keys)
            changes = session.validate(SaveScope.ALL_CHANGES)
            self.assertIsInstance(changes, ValidatedChanges)
            self.assertEqual(changes.dirty_keys, frozenset({KEY}))
            result = service.save(before, changes, SaveScope.ALL_CHANGES)
            self.assertTrue(result.changed)
            self.assertIs(result.snapshot.values[FLAG], False)
            expected = deepcopy(before.values)
            expected[FLAG] = False
            self.assertEqual(result.snapshot.values, expected, 'The safety upgrade must preserve all existing option values')
            self.assertEqual(result.snapshot.metadata['future_liveness_test'], future)
            self.assertIsNotNone(result.backup)
            self.assertEqual(digest(result.backup.backup_path), original_dll_hash)
            self.assertFalse(EditorSession(result.snapshot).validate(SaveScope.ALL_CHANGES).dirty_keys)
            upgraded = AssemblyDefinition.ReadAssembly(str(target))
            try:
                self.assertTrue(component.inspect(upgraded.MainModule))
                self.assertTrue(has_liveness_fix(upgraded.MainModule))
            finally:
                upgraded.Dispose()
            self.assertEqual(digest(blob), original_blob_hash, 'The accepted legacy runtime blob must not be rebuilt or rewritten')
            if frozen_hash is not None:
                self.assertEqual(digest(frozen), frozen_hash, 'Historical input evidence must remain untouched')
            (OUT / 'upgrade-result.json').write_text(json.dumps(dict(
                ok=True, fixture_recipe=recipe, legacy_dll_sha256=original_dll_hash,
                upgraded_dll_sha256=digest(target), legacy_blob_sha256=original_blob_hash,
                changed_value_keys=[key for key in before.values if before.values[key] != result.snapshot.values.get(key)],
                unknown_metadata_preserved=True,
                scope='One actual unchanged-option save-all upgrade; no native game launch'), indent=2), encoding='utf-8')


if __name__ == '__main__':
    unittest.main()
