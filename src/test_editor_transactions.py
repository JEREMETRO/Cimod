"""Real isolated assembly pairs exercise scopes and failure recovery."""
from copy import deepcopy
import json
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch

from application.editor_service import EditorService, OperationError
from application.editor_session import EditorSession
from application.settings_schema import SaveScope
import file_storage
from file_storage import sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256

ROOT = Path(__file__).resolve().parents[1]


class TransactionTests(unittest.TestCase):
    def setUp(self):
        folder = ROOT / 'jobs/test_workspace/ui-transactions'
        folder.mkdir(parents=True, exist_ok=True)
        self.temp = tempfile.TemporaryDirectory(prefix='中文 空格 ', dir=folder)
        self.addCleanup(self.temp.cleanup)
        self.folder = Path(self.temp.name)
        self.target = self.folder / 'Assembly-CSharp.dll'
        shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', self.target)
        self.sidecar = self.target.with_suffix('.dll.cim2mod.json')
        self.service = EditorService(self.folder / 'backups')
        self.snapshot = self.service.inspect(self.target)

    def pair(self):
        return self.target.read_bytes(), self.sidecar.read_bytes() if self.sidecar.exists() else None

    def draft(self, key, value):
        session = EditorSession(self.snapshot)
        session.set_value(key, value)
        return session

    def fingerprints(self, scope):
        import clr
        clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from Mono.Cecil import AssemblyDefinition
        from map_recovery_patch import _targets
        from ui_mesh_patch import _fingerprint, HELPER
        assembly = AssemblyDefinition.ReadAssembly(str(self.target))
        try:
            excluded = {str(m.FullName) for m in _targets(assembly.MainModule)} if scope == SaveScope.MAP_FIX else set()
            return {str(m.FullName): _fingerprint(m) for t in assembly.MainModule.Types
                    if str(t.Name) != 'CIM2MapRecoveryV1' for m in t.Methods
                    if m.HasBody and str(m.FullName) not in excluded
                    and not (scope == SaveScope.UI_FIX and str(t.Name) == 'UIDrawCall' and str(m.Name) in ('Set', HELPER))}
        finally:
            assembly.Dispose()

    def test_no_change_does_not_backup(self):
        changes = EditorSession(self.snapshot).validate(SaveScope.ALL_CHANGES)
        result = self.service.save(self.snapshot, changes, SaveScope.ALL_CHANGES)
        self.assertFalse(result.changed)
        self.assertFalse((self.folder / 'backups').exists())

    def test_repair_rebuilds_an_unreadable_dll_from_the_last_saved_settings(self):
        from assembly_editor import AssemblyEditor
        file_storage.backup(self.target, self.folder / 'backups')
        editor = AssemblyEditor(self.target)
        try:
            editor.patch_daily_plan_schedule(morning_minutes=480)
        finally:
            editor.close()
        self.snapshot = self.service.inspect(self.target)
        desired = self.snapshot.values['transit.group_penalty'] + 1
        session = self.draft('transit.group_penalty', str(desired))
        result = self.service.save(self.snapshot, session.validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES)
        saved = json.loads(self.sidecar.read_text(encoding='utf-8'))
        self.assertEqual(saved['editor_settings']['transit.group_penalty'], desired)
        saved['editor_settings']['daily.evening_supplement_percent'] = 35
        saved['plan_schedule']['evening_supplement_percent'] = 35
        self.sidecar.write_text(json.dumps(saved), encoding='utf-8')
        self.target.write_bytes(b'damaged file')
        damaged_pair = self.pair()
        with self.assertRaises(OperationError) as caught:
            self.service.inspect(self.target)
        self.assertEqual(caught.exception.code, 'inspect_failed')
        repaired = self.service.repair(self.target)
        self.assertEqual(repaired.snapshot.values['transit.group_penalty'], result.snapshot.values['transit.group_penalty'])
        self.assertTrue(repaired.snapshot.values['daily.enabled'])
        self.assertEqual(repaired.snapshot.values['daily.morning_minutes'], 480)
        self.assertNotIn('evening_supplement_percent', self.sidecar.read_text(encoding='utf-8'))
        self.assertEqual(repaired.backup.backup_path.read_bytes(), damaged_pair[0])
        self.assertEqual(repaired.backup.sidecar_backup_path.read_bytes(), damaged_pair[1])

    def test_repair_keeps_a_transit_only_configuration(self):
        session = self.draft('transit.time_multiplier', '8')
        result = self.service.save(self.snapshot, session.validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES)
        self.assertFalse(result.snapshot.values['daily.enabled'])
        self.target.write_bytes(b'damaged file')
        repaired = self.service.repair(self.target)
        self.assertFalse(repaired.snapshot.values['daily.enabled'])
        self.assertEqual(repaired.snapshot.values['transit.time_multiplier'], 8)

    def test_external_sidecar_change_is_rejected(self):
        session = self.draft('fixes.map_recovery', True)
        self.sidecar.write_text('{}', encoding='utf-8')
        before = self.pair()
        with self.assertRaises(OperationError) as caught:
            self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertEqual(caught.exception.code, 'external_change')
        self.assertEqual(caught.exception.file_state, 'unchanged')
        self.assertEqual(self.pair(), before)
        self.assertIn('fixes.map_recovery', session.active_dirty_keys)

    def test_scoped_map_save_and_restore_early_backup(self):
        methods = self.fingerprints(SaveScope.MAP_FIX)
        session = self.draft('fixes.map_recovery', True)
        session.set_value('transit.group_penalty', '204800')
        result = self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertTrue(result.snapshot.values['fixes.map_recovery'])
        self.assertEqual(self.fingerprints(SaveScope.MAP_FIX), methods)
        self.assertEqual(result.snapshot.values['transit.group_penalty'], self.snapshot.values['transit.group_penalty'])
        self.assertEqual(result.snapshot.values['weights.TimeImportance.BlueCollar'], self.snapshot.values['weights.TimeImportance.BlueCollar'])
        session.accept_saved(result.snapshot, SaveScope.MAP_FIX)
        self.assertIn('transit.group_penalty', session.active_dirty_keys)
        ref = self.service.find_backup(result.snapshot.identity)
        self.assertIsNone(ref.sidecar_backup_path)
        restored = self.service.restore(result.snapshot, ref)
        self.assertEqual(restored.snapshot.identity.dll_sha256, EXPECTED_ASSEMBLY_SHA256)
        self.assertIsNone(restored.snapshot.identity.sidecar_sha256)

    def test_ui_scope_ignores_unrelated_drafts(self):
        methods = self.fingerprints(SaveScope.UI_FIX)
        session = self.draft('fixes.ui_mesh_capacity', True)
        session.set_value('fixes.map_recovery', True)
        result = self.service.save(self.snapshot, session.validate(SaveScope.UI_FIX), SaveScope.UI_FIX)
        self.assertTrue(result.snapshot.values['fixes.ui_mesh_capacity'])
        self.assertFalse(result.snapshot.values['fixes.map_recovery'])
        self.assertEqual(self.fingerprints(SaveScope.UI_FIX), methods)

    def test_trusted_sidecar_backup_failure_prevents_write(self):
        self.sidecar.write_text(json.dumps({'base_sha256': EXPECTED_ASSEMBLY_SHA256,
                                           'modified_sha256': sha256(self.target),
                                           'plan_schedule': {'enabled': False}, 'unknown': 42}), encoding='utf-8')
        self.snapshot = self.service.inspect(self.target)
        session = self.draft('fixes.map_recovery', True)
        before = self.pair()
        copy = file_storage.shutil.copy2
        def fault(source, target, *args, **kwargs):
            if Path(source) == self.sidecar and Path(target).parent == self.service.backup_root:
                raise PermissionError('controlled sidecar backup failure')
            return copy(source, target, *args, **kwargs)
        with patch.object(file_storage.shutil, 'copy2', side_effect=fault):
            with self.assertRaises(OperationError) as caught:
                self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertEqual(caught.exception.file_state, 'unchanged')
        self.assertEqual(self.pair(), before)

    def test_same_dll_name_and_hash_keep_distinct_backup_sidecars(self):
        meta = {'base_sha256': EXPECTED_ASSEMBLY_SHA256, 'modified_sha256': sha256(self.target),
                'plan_schedule': {'enabled': False}, 'unknown': 'first'}
        self.sidecar.write_text(json.dumps(meta), encoding='utf-8')
        first = self.service.inspect(self.target)
        self.service._backup(first.identity)
        first_ref = self.service.find_backup(first.identity)
        other = self.folder / 'other' / self.target.name
        other.parent.mkdir()
        shutil.copy2(self.target, other)
        meta['unknown'] = 'second'
        other.with_suffix('.dll.cim2mod.json').write_text(json.dumps(meta), encoding='utf-8')
        second = self.service.inspect(other)
        self.service._backup(second.identity)
        self.assertEqual(json.loads(first_ref.sidecar_backup_path.read_text(encoding='utf-8'))['unknown'], 'first')

    def test_new_backups_have_real_time_old_manifests_keep_unknown(self):
        ref = self.service._backup(self.snapshot.identity)
        self.assertIsNotNone(ref.created_at)
        manifest = self.service.backup_root / 'manifest.json'
        records = json.loads(manifest.read_text(encoding='utf-8'))
        records[str(self.target)].pop('created_at')
        manifest.write_text(json.dumps(records), encoding='utf-8')
        self.assertIsNone(self.service.find_backup(self.snapshot.identity).created_at)

    def test_postcommit_readback_failure_restores_selected_pair(self):
        session = self.draft('fixes.map_recovery', True)
        before = self.pair()
        inspect = self.service.inspect
        def fault(path):
            if Path(path) == self.target:
                raise RuntimeError('controlled postcommit readback failure')
            return inspect(path)
        with patch.object(self.service, 'inspect', side_effect=fault):
            with self.assertRaises(OperationError) as caught:
                self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertEqual(caught.exception.code, 'readback_failed')
        self.assertEqual(caught.exception.file_state, 'rolled_back')
        self.assertEqual(self.pair(), before)

    def test_failed_readback_and_restore_second_replace_keep_exact_original_pair(self):
        self.sidecar.write_text(json.dumps({'base_sha256': EXPECTED_ASSEMBLY_SHA256,
                                           'modified_sha256': sha256(self.target),
                                           'plan_schedule': {'enabled': False}, 'original_marker': ['keep', 42]}), encoding='utf-8')
        self.snapshot = self.service.inspect(self.target)
        session = self.draft('fixes.map_recovery', True)
        before = self.pair()
        inspect, replace = self.service.inspect, file_storage.os.replace
        sidecar_attempts = 0
        def fail_readback(path):
            if Path(path) == self.target:
                raise RuntimeError('controlled postcommit readback failure')
            return inspect(path)
        def fail_restore_sidecar(source, target):
            nonlocal sidecar_attempts
            if Path(target) == self.sidecar:
                sidecar_attempts += 1
                if sidecar_attempts == 2:
                    raise PermissionError('controlled restore second replacement failure')
            return replace(source, target)
        with patch.object(self.service, 'inspect', side_effect=fail_readback), patch.object(file_storage.os, 'replace', side_effect=fail_restore_sidecar):
            with self.assertRaises(OperationError) as caught:
                self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertEqual(caught.exception.code, 'readback_rollback_failed')
        self.assertEqual(caught.exception.file_state, 'unknown')
        self.assertEqual(sidecar_attempts, 2)
        recovery = list(self.folder.glob('*.cim2mod.readback.*'))
        self.assertEqual(len(recovery), 1)
        self.assertEqual((recovery[0] / 'original.dll').read_bytes(), before[0])
        self.assertEqual((recovery[0] / 'original.json').read_bytes(), before[1])

    def test_unknown_commit_cleanup_keeps_complete_outer_recovery_pair(self):
        self.sidecar.write_text(json.dumps({'base_sha256': EXPECTED_ASSEMBLY_SHA256,
                                           'modified_sha256': sha256(self.target),
                                           'plan_schedule': {'enabled': False}, 'original_marker': ['keep', 42]}), encoding='utf-8')
        self.snapshot = self.service.inspect(self.target)
        session = self.draft('fixes.map_recovery', True)
        before = self.pair()
        unlink = Path.unlink
        def fail_second_cleanup(path, *args, **kwargs):
            if path.name == 'original.json' and '.cim2mod.rollback.' in path.parent.name and path.parent.parent == self.folder:
                raise PermissionError('controlled second recovery file cleanup failure')
            return unlink(path, *args, **kwargs)
        with patch.object(Path, 'unlink', fail_second_cleanup):
            with self.assertRaises(OperationError) as caught:
                self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertEqual(caught.exception.file_state, 'unknown')
        partial = list(self.folder.glob('*.cim2mod.rollback.*'))
        self.assertEqual(len(partial), 1)
        self.assertFalse((partial[0] / 'original.dll').exists())
        self.assertTrue((partial[0] / 'original.json').exists())
        recovery = list(self.folder.glob('*.cim2mod.readback.*'))
        self.assertEqual(len(recovery), 1)
        self.assertEqual((recovery[0] / 'original.dll').read_bytes(), before[0])
        self.assertEqual((recovery[0] / 'original.json').read_bytes(), before[1])

    def test_commit_cleanup_failure_cannot_report_unchanged(self):
        session = self.draft('fixes.map_recovery', True)
        unlink = Path.unlink
        def fault(path, *args, **kwargs):
            if path.name == 'original.dll' and '.cim2mod.rollback.' in path.parent.name and path.parent.parent == self.folder:
                raise PermissionError('controlled postcommit cleanup failure')
            return unlink(path, *args, **kwargs)
        with patch.object(Path, 'unlink', fault):
            with self.assertRaises(OperationError) as caught:
                self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertEqual(caught.exception.file_state, 'unknown')
        self.assertNotEqual(sha256(self.target), EXPECTED_ASSEMBLY_SHA256)
        self.assertTrue(list(self.folder.glob('*.cim2mod.rollback.*')))

    def test_verified_commit_survives_readback_directory_cleanup_failure(self):
        session = self.draft('fixes.map_recovery', True)
        remove = file_storage.shutil.rmtree
        def fault(path, *args, **kwargs):
            if '.cim2mod.readback.' in Path(path).name:
                raise PermissionError('controlled verified-readback cleanup failure')
            return remove(path, *args, **kwargs)
        with patch.object(file_storage.shutil, 'rmtree', side_effect=fault):
            result = self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertTrue(result.changed)
        self.assertTrue(result.snapshot.values['fixes.map_recovery'])
        self.assertTrue(list(self.folder.glob('*.cim2mod.readback.*')))

    def test_verified_commit_survives_staging_directory_cleanup_failure(self):
        session = self.draft('fixes.map_recovery', True)
        remove = file_storage.shutil.rmtree
        def fault(path, *args, **kwargs):
            if Path(path).name.startswith('.cim2mod.transaction.'):
                raise PermissionError('controlled verified-staging cleanup failure')
            return remove(path, *args, **kwargs)
        with patch.object(file_storage.shutil, 'rmtree', side_effect=fault):
            result = self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertTrue(result.changed)
        self.assertTrue(result.snapshot.values['fixes.map_recovery'])

    def test_all_changes_commits_selected_daily_transit_weights_and_fixes(self):
        session = self.draft('transit.group_penalty', '204800')
        session.set_value('weights.TimeImportance.BlueCollar', '17')
        session.set_value('transit.max_lines_enabled', True)
        session.set_value('transit.max_lines', '3')
        session.set_value('daily.morning_minutes', '08:00')
        session.set_daily_included(True)
        session.set_value('fixes.ui_mesh_capacity', True)
        session.set_value('fixes.map_recovery', True)
        changes = session.validate(SaveScope.ALL_CHANGES)
        result = self.service.save(self.snapshot, changes, SaveScope.ALL_CHANGES)
        for key in changes.dirty_keys:
            self.assertEqual(result.snapshot.values[key], changes.values[key], key)
        self.assertTrue(result.snapshot.values['daily.enabled'])
        self.assertEqual(result.snapshot.identity.sidecar_sha256, sha256(self.sidecar))

    def test_backup_failure_leaves_pair_unchanged(self):
        session = self.draft('fixes.map_recovery', True)
        before = self.pair()
        with patch.object(file_storage, 'backup', side_effect=PermissionError('controlled backup failure')):
            with self.assertRaises(OperationError) as caught:
                self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertEqual(caught.exception.file_state, 'unchanged')
        self.assertEqual(self.pair(), before)

    def test_second_replace_failure_rolls_back(self):
        session = self.draft('fixes.map_recovery', True)
        before = self.pair()
        replace = file_storage.os.replace
        def fault(source, target):
            if Path(target) == self.sidecar:
                raise PermissionError('controlled target sidecar replace failure')
            return replace(source, target)
        with patch.object(file_storage.os, 'replace', side_effect=fault):
            with self.assertRaises(OperationError) as caught:
                self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertEqual(caught.exception.file_state, 'rolled_back')
        self.assertEqual(self.pair(), before)

    def test_rollback_failure_reports_unknown_and_keeps_material(self):
        session = self.draft('fixes.map_recovery', True)
        replace, copy = file_storage.os.replace, file_storage.shutil.copy2
        def fail_replace(source, target):
            if Path(target) == self.sidecar:
                raise PermissionError('controlled sidecar failure')
            return replace(source, target)
        def fail_copy(source, target, *args, **kwargs):
            if Path(target) == self.target and Path(source).name == 'original.dll':
                raise PermissionError('controlled rollback failure')
            return copy(source, target, *args, **kwargs)
        with patch.object(file_storage.os, 'replace', side_effect=fail_replace), patch.object(file_storage.shutil, 'copy2', side_effect=fail_copy):
            with self.assertRaises(OperationError) as caught:
                self.service.save(self.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX)
        self.assertEqual(caught.exception.file_state, 'unknown')
        self.assertTrue(list(self.folder.glob('*.cim2mod.rollback.*')))
        self.assertIsNotNone(caught.exception.backup)
        self.assertTrue(caught.exception.diagnostic_id)

    def test_forged_fix_metadata_cannot_override_actual_state(self):
        self.sidecar.write_text(json.dumps({'base_sha256': EXPECTED_ASSEMBLY_SHA256,
                                           'modified_sha256': sha256(self.target),
                                           'game_fixes': {'ui_mesh_capacity': True, 'map_recovery': True}}), encoding='utf-8')
        snapshot = self.service.inspect(self.target)
        self.assertFalse(snapshot.values['fixes.map_recovery'])
        self.assertFalse(snapshot.values['fixes.ui_mesh_capacity'])

    def test_full_save_removes_retired_schedule_setting_and_preserves_unknown_metadata(self):
        # A real daily patch with held drafts and legacy compatibility values.
        from assembly_editor import AssemblyEditor
        editor = AssemblyEditor(self.target)
        try:
            editor.patch_daily_plan_schedule(activity_probabilities={'weekday_work': 9, 'weekend_work': 2, 'leisure_branch_1': 9,
                                                                    'leisure_branch_2': 7, 'leisure_branch_3': 5, 'second_leisure_roll': 1})
        finally:
            editor.close()
        meta = json.loads(self.sidecar.read_text(encoding='utf-8'))
        meta['unknown'] = {'nested': ['preserve', 3]}
        meta['plan_schedule']['future_setting'] = 42
        meta['plan_schedule']['evening_supplement_percent'] = 35
        meta['editor_settings'] = {'daily.evening_supplement_percent': 35}
        self.sidecar.write_text(json.dumps(meta), encoding='utf-8')
        self.snapshot = self.service.inspect(self.target)
        session = self.draft('transit.group_penalty', '204800')
        session.set_value('daily.morning_minutes', '08:00')
        result = self.service.save(self.snapshot, session.validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES)
        self.assertEqual(result.snapshot.values['transit.group_penalty'], 204800)
        self.assertTrue(result.snapshot.values['daily.enabled'])
        self.assertEqual(result.snapshot.values['daily.second_leisure_roll'], 1)
        self.assertNotIn('daily.evening_supplement_percent', result.snapshot.values)
        self.assertNotIn('evening_supplement_percent', self.sidecar.read_text(encoding='utf-8'))
        self.assertEqual(result.snapshot.metadata['unknown'], meta['unknown'])
        self.assertEqual(result.snapshot.metadata['plan_schedule']['future_setting'], 42)
        self.assertEqual(result.snapshot.values['daily.morning_minutes'], self.snapshot.values['daily.morning_minutes'])


if __name__ == '__main__':
    unittest.main(defaultTest='TransactionTests.test_no_change_does_not_backup')
