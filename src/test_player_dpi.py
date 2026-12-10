import tempfile
import unittest
from pathlib import Path

from application.player_dpi import (
    LayerValue, PlayerDpiConflict, apply, plan, reconcile, rollback,
)


class FakeLayers:
    def __init__(self):
        self.values = {}
        self.machine = {}
        self.writes = []

    def read(self, executable, *, machine=False):
        return (self.machine if machine else self.values).get(executable)

    def compare_exchange(self, executable, expected, replacement):
        if self.read(executable) != expected:
            return False
        self.writes.append((executable, expected, replacement))
        if replacement is None:
            self.values.pop(executable, None)
        else:
            self.values[executable] = replacement
        return True


class PlayerDpiTests(unittest.TestCase):
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory()
        self.addCleanup(self.folder.cleanup)
        self.a = Path(self.folder.name, 'A', 'CIM2.exe')
        self.b = Path(self.folder.name, 'B', 'CIM2.exe')
        for file in (self.a, self.b):
            file.parent.mkdir()
            file.touch()
        self.a = self.a.resolve()
        self.b = self.b.resolve()
        self.layers = FakeLayers()

    def test_round_trip_prior_text_and_separate_paths(self):
        original = LayerValue('~ RUNASADMIN  WIN7RTM ')
        self.layers.values[self.a] = original
        enable = plan(self.layers, self.a, True)
        self.assertEqual(self.layers.writes, [])
        ownership = apply(self.layers, enable)
        self.assertEqual(self.layers.read(self.a).text, original.text + 'HIGHDPIAWARE')
        self.assertIsNone(self.layers.read(self.b))
        second = plan(self.layers, self.b, True)
        apply(self.layers, second)
        self.assertIsNone(apply(self.layers, plan(self.layers, self.a, False, ownership)))
        self.assertEqual(self.layers.read(self.a), original)
        self.assertIsNone(rollback(self.layers, second))
        self.assertIsNone(self.layers.read(self.b))

    def test_preexisting_token_not_owned_machine_or_user(self):
        for dst in (self.layers.values, self.layers.machine):
            dst[self.a] = LayerValue('~ highdpiaware\0')
            self.assertIsNone(apply(self.layers, plan(self.layers, self.a, True)))
            self.assertIsNone(apply(self.layers, plan(self.layers, self.a, False)))
            dst.clear()
        self.assertFalse(self.layers.writes)

    def test_conflicting_or_opaque_layer(self):
        for value in (LayerValue('DPIUNAWARE HIGHDPIAWARE'), LayerValue('RUNASADMIN', 2)):
            self.layers.values[self.a] = value
            with self.assertRaises(PlayerDpiConflict):
                plan(self.layers, self.a, True)
        self.assertFalse(self.layers.writes)

    def test_external_edit_blocks_apply_and_uninstall(self):
        pending = plan(self.layers, self.a, True)
        self.layers.values[self.a] = LayerValue('RUNASADMIN')
        with self.assertRaises(PlayerDpiConflict):
            apply(self.layers, pending)
        enable = plan(self.layers, self.a, True)
        ownership = apply(self.layers, enable)
        self.layers.values[self.a] = LayerValue('RUNASADMIN WIN7RTM HIGHDPIAWARE')
        for attempt in (lambda: plan(self.layers, self.a, False, ownership),
                        lambda: rollback(self.layers, enable)):
            with self.assertRaises(PlayerDpiConflict):
                attempt()
        self.assertEqual(len(self.layers.writes), 1)

    def test_reconcile_interrupted_enable_with_empty_original(self):
        self.layers.values[self.a] = LayerValue('')
        intent = plan(self.layers, self.a, True)
        self.assertIsNone(reconcile(self.layers, intent, committed=False))
        owner = reconcile(self.layers, intent, committed=True)
        self.assertEqual(reconcile(self.layers, intent, committed=True), owner)
        self.assertEqual(len(self.layers.writes), 1)
        self.assertIsNone(reconcile(self.layers, intent, committed=False))
        self.assertEqual(self.layers.read(self.a), LayerValue(''))


    def test_partial_write_is_recovered_but_failed_file_commit_never_writes(self):
        from application.player_dpi import DpiSession

        journal = self.a.parent / 'player-dpi.json'
        session = DpiSession(self.layers, self.a, journal)
        session.prepare(True, ('old', None), ('new', None), False)
        session.abort(files_restored=True)
        self.assertFalse(self.layers.writes)
        self.assertFalse(DpiSession(self.layers, self.a, journal).pending)

        session.prepare(True, ('old', None), ('new', None), False)
        def failed_after_write(executable, expected, replacement):
            if original(executable, expected, replacement):
                raise OSError('simulated failure after write')
            return False
        original = self.layers.compare_exchange
        self.layers.compare_exchange = failed_after_write
        with self.assertRaises(OSError):
            session.finish()
        self.layers.compare_exchange = original
        session.abort(files_restored=True)
        self.assertIsNone(self.layers.read(self.a))
        self.assertFalse(DpiSession(self.layers, self.a, journal).pending)

    def test_recovery_does_not_overwrite_mixed_file_state(self):
        from application.player_dpi import DpiSession

        journal = self.a.parent / 'player-dpi.json'
        session = DpiSession(self.layers, self.a, journal)
        session.prepare(True, ('old', None), ('new', None), False)
        reopen = DpiSession(self.layers, self.a, journal)
        with self.assertRaises(PlayerDpiConflict):
            reopen.recover(('other', None), True)
        self.assertTrue(reopen.pending)
        self.assertFalse(self.layers.writes)


    def test_path_lock_serializes_same_exe_only(self):
        from application.player_dpi import locked_session

        directory = self.a.parent / 'locks'
        with locked_session(self.layers, self.a, directory):
            with self.assertRaises(PlayerDpiConflict):
                with locked_session(self.layers, self.a, directory):
                    self.fail('same executable already held the path lock')
            with locked_session(self.layers, self.b, directory):
                pass
        with locked_session(self.layers, self.a, directory):
            pass

    def test_native_final_verification_precedes_dpi_callback(self):
        from application.native_runtime import NativeRuntimeError, NativeRuntimePlan

        class Manager:
            game_root = None
            recovery_root = self.a.parent
            current = 'original'
            _matches = staticmethod(lambda current, desired: current == desired)

            def _check_running(self):
                pass

            def _observe(self, paths):
                return ('original' if self.current == 'original' else desired)

            def inspect(self):
                return self.current == 'original'

            def _store_snapshot(self, observed, directory):
                return observed

            def _apply_file(self, row):
                self.current = 'new'

            def _restore_snapshot(self, previous):
                self.current = previous

        desired = [dict(path='CIM2.exe', exists=True, sha256='fixture', size=0)]
        manager = Manager()
        native = NativeRuntimePlan(manager, True, True, desired, 'original')

        def unexpected_dpi_write():
            self.fail('DPI called before final native check passed')

        with self.assertRaises(NativeRuntimeError):
            with native.commit_context(after_verified=unexpected_dpi_write):
                self.assertEqual(manager.current, 'new')
        self.assertEqual(manager.current, 'original')

    def test_service_preserves_prior_token_and_rolls_back_file_pair(self):
        from application.editor_service import EditorService, OperationError
        from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope, ValidatedChanges
        import file_storage

        target = self.a.parent / 'Assembly-CSharp.dll'
        staged = self.a.parent / 'staged.dll'
        target.write_bytes(b'old')
        staged.write_bytes(b'new')
        snapshot = EditorSnapshot(FileIdentity(target, file_storage.sha256(target), None),
                                  {'hidpi.enabled': False}, {}, 'fixture')
        store = self.layers
        executable = self.a

        class Service(EditorService):
            fail_readback = False

            def _dpi_executable(self, path):
                return executable

            def _check_identity(self, identity):
                self.assert_identity(identity)

            @staticmethod
            def assert_identity(identity):
                assert file_storage.sha256(identity.path) == identity.dll_sha256

            def find_backup(self, identity):
                return None

            def inspect(self, path):
                if self.fail_readback:
                    raise OSError('simulated live file readback failure')
                return EditorSnapshot(FileIdentity(path, file_storage.sha256(path), None),
                                      {'hidpi.enabled': True}, {}, 'fixture')

        service = Service(self.a.parent / 'backup', dpi_store=store, dpi_directory=self.a.parent / 'journal')
        service.fail_readback = True
        with self.assertRaises(OperationError):
            service._commit_player_dpi(snapshot, staged, None, None, None, True)
        self.assertEqual(target.read_bytes(), b'old')
        self.assertFalse(store.writes)

        staged.write_bytes(b'new')
        service.fail_readback = False
        compare_exchange = store.compare_exchange
        def fail_first_write(path, expected, replacement):
            if replacement is not None and compare_exchange(path, expected, replacement):
                raise OSError('simulated registry error after mutation')
            return compare_exchange(path, expected, replacement)
        store.compare_exchange = fail_first_write
        with self.assertRaises(OperationError):
            service._commit_player_dpi(snapshot, staged, None, None, None, True)
        self.assertEqual(target.read_bytes(), b'old')
        self.assertIsNone(store.read(executable))

        staged.write_bytes(b'new')
        store.compare_exchange = compare_exchange
        store.values[executable] = LayerValue('~ WIN7RTM highdpiaware')
        num_writes = len(store.writes)
        service._commit_player_dpi(snapshot, staged, None, None, None, True)
        self.assertEqual(target.read_bytes(), b'new')
        self.assertEqual(len(store.writes), num_writes)

        del store.values[executable]
        current = service.inspect(target)
        repaired = service.save(current, ValidatedChanges({}, frozenset(), False), SaveScope.ALL_CHANGES)
        self.assertTrue(repaired.changed)
        self.assertEqual(target.read_bytes(), b'new')
        self.assertEqual(store.read(executable), LayerValue('~ HIGHDPIAWARE'))
        self.assertFalse(repaired.snapshot.values['hidpi.requires_upgrade'])

    def _recovery_service(self, enabled, managed_upgrade=False):
        from application.editor_service import EditorService
        from application.settings_schema import EditorSnapshot, FileIdentity
        import file_storage

        executable = self.a
        target = executable.with_name('Assembly-CSharp.dll')
        target.write_bytes(b'dll')
        case = self

        class Service(EditorService):
            def _dpi_executable(self, path):
                return executable

            def _check_identity(self, identity):
                case.assertEqual(file_storage.sha256(identity.path), identity.dll_sha256)

            def find_backup(self, identity):
                return None

            def inspect(self, path):
                values = {'hidpi.enabled': enabled, 'hidpi.managed_requires_upgrade': managed_upgrade}
                snapshot = EditorSnapshot(FileIdentity(path, file_storage.sha256(path), None), values, {}, 'fixture')
                self._refresh_dpi_readiness(snapshot)
                return snapshot

        return Service(executable.parent, dpi_store=self.layers, dpi_directory=executable.parent / 'journal'), target

    def test_disabled_interrupted_uninstall_stays_actionable(self):
        from application.player_dpi import locked_session
        from application.settings_schema import SaveScope, ValidatedChanges

        service, target = self._recovery_service(False)
        files = service._dpi_file_pair(target, None)
        with locked_session(self.layers, self.a, service._dpi_directory) as dpi:
            dpi.prepare(True, files, files, False)
            dpi.finish()
            dpi.prepare(False, ('different-old-dll', None), files, False)
        snapshot = service.inspect(target)
        self.assertTrue(snapshot.values['hidpi.requires_upgrade'])
        result = service.save(snapshot, ValidatedChanges({}, frozenset(), False), SaveScope.ALL_CHANGES)
        self.assertTrue(result.changed)
        self.assertIsNone(self.layers.read(self.a))
        self.assertFalse(result.snapshot.values['hidpi.requires_upgrade'])

    def test_no_dirty_dpi_repair_preserves_live_managed_upgrade(self):
        from application.settings_schema import SaveScope, ValidatedChanges

        service, target = self._recovery_service(True, managed_upgrade=True)
        result = service.save(service.inspect(target), ValidatedChanges({}, frozenset(), False), SaveScope.ALL_CHANGES)
        self.assertTrue(result.changed)
        self.assertTrue(result.snapshot.values['hidpi.requires_upgrade'])

    def test_file_commit_return_preserves_external_token_removal(self):
        service, target = self._recovery_service(True)
        self.layers.values[self.a] = LayerValue('HIGHDPIAWARE')
        snapshot = service.inspect(target)
        staged = target.with_name('staged.dll')
        staged.write_bytes(b'new')
        originally_inspect = service.inspect

        def inspect_after_external_edit(path):
            self.layers.values.pop(self.a, None)
            return originally_inspect(path)

        service.inspect = inspect_after_external_edit
        result, _ = service._commit_player_dpi(snapshot, staged, None, None, None, True)
        self.assertTrue(result.values['hidpi.requires_upgrade'])
        self.assertFalse(self.layers.writes)


if __name__ == '__main__':
    unittest.main()
