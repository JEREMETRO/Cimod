"""Read-only native profile context, using isolated files rather than game assets."""
from dataclasses import FrozenInstanceError
import ctypes
import importlib.util
import os
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import Mock, patch

from app_paths import JOBS_ROOT

if importlib.util.find_spec('application.autosave_context') is not None:
    from application import autosave_context
else:
    autosave_context = None


class AutosaveContextTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(autosave_context, 'Native profile context service is missing')
        fixture_root = JOBS_ROOT / 'test_workspace' / 'autosave_context'
        fixture_root.mkdir(parents=True, exist_ok=True)
        self.temp = tempfile.TemporaryDirectory(dir=fixture_root)
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name) / 'Cities in Motion 2'
        self.saves = self.root / 'Saves'
        self.saves.mkdir(parents=True)
        self.profile = self.root / 'DefaultPlayer.ini'

    def save(self, filename):
        path = self.saves / filename
        path.write_bytes(b'fixture save; no game data')
        return path

    def last_map(self, value):
        self.profile.write_text(
            'm_unrelated = "not a save"\n'
            f'm_lastMapName = "{value}"\n', encoding='utf-8-sig')

    def context(self):
        return autosave_context.read_profile_context(self.root)

    def test_existing_absolute_unicode_save_supplies_city_and_native_directory(self):
        saved = self.save('秋山市n6.save')
        self.last_map(saved.as_posix())
        context = self.context()
        self.assertEqual(context.directory, self.saves.as_posix())
        self.assertEqual(context.city_name, '秋山市')
        with self.assertRaises(FrozenInstanceError):
            context.city_name = 'changed'

    def test_dated_autosave_suffix_is_removed_by_backend(self):
        self.last_map(self.save('新城_261018_Sun.save').as_posix())
        self.assertEqual(self.context().city_name, '新城')

    def test_relative_save_name_is_resolved_inside_native_saves(self):
        self.save('港湾.save')
        self.last_map('港湾.save')
        self.assertEqual(self.context().city_name, '港湾')

    def test_missing_referenced_save_does_not_choose_an_arbitrary_existing_save(self):
        self.save('Other City.save')
        self.last_map((self.saves / 'Deleted City.save').as_posix())
        self.assertEqual(self.context().city_name, '')

    def test_missing_profile_does_not_choose_newest_save(self):
        self.save('Most Recent City.save')
        self.assertEqual(self.context().city_name, '')

    def test_quicksave_cannot_infer_a_city(self):
        self.last_map(self.save('quicksave.save').as_posix())
        self.assertEqual(self.context().city_name, '')

    def test_non_save_and_directory_targets_cannot_infer_city(self):
        for filename in ('City.map', 'City.save'):
            with self.subTest(filename=filename):
                target = self.saves / filename
                if filename.endswith('.map'):
                    target.write_bytes(b'map')
                else:
                    target.mkdir()
                self.last_map(target.as_posix())
                self.assertEqual(self.context().city_name, '')

    def test_corrupt_or_ambiguous_profile_preserves_directory_and_empty_city(self):
        saved = self.save('Real City.save')
        cases = (
            b'\xff\xfe\x00invalid',
            b'm_lastMapName = "unterminated\n',
            b'm_lastMapName = "City.save" trailing junk\n',
            f'm_lastMapName = "{saved.as_posix()}"\nm_lastMapName = "missing.save"\n'.encode(),
            b'm_lastMapName = "nul\x00.save"\n',
        )
        for content in cases:
            with self.subTest(content=content[:30]):
                self.profile.write_bytes(content)
                context = self.context()
                self.assertEqual(context.directory, self.saves.as_posix())
                self.assertEqual(context.city_name, '')

    def test_only_exact_native_last_map_key_is_used(self):
        saved = self.save('Wrong City.save')
        self.profile.write_text(
            f'm_lastMapNameBackup = "{saved.as_posix()}"\n'
            f'm_lastSave = "{saved.as_posix()}"\n', encoding='utf-8')
        self.assertEqual(self.context().city_name, '')

    def test_absent_saves_directory_is_returned_without_being_created(self):
        self.saves.rmdir()
        context = self.context()
        self.assertEqual(context.directory, self.saves.as_posix())
        self.assertEqual(context.city_name, '')
        self.assertFalse(self.saves.exists())

    def test_native_context_uses_resolved_local_low_instead_of_guessing_user_home(self):
        local_low = Path(self.temp.name) / 'Redirected LocalLow'
        with patch.object(autosave_context, '_local_low_directory', return_value=local_low):
            context = autosave_context.read_autosave_context()
        self.assertEqual(context.directory,
                         (local_low / 'Colossal Order/Cities in Motion 2/Saves').as_posix())
        self.assertEqual(context.city_name, '')
        self.assertFalse(local_low.exists())

    def test_unresolved_native_profile_does_not_supply_a_guessed_path(self):
        with patch.object(autosave_context, '_local_low_directory', return_value=None):
            context = autosave_context.read_autosave_context()
        self.assertEqual(context.directory, '')
        self.assertEqual(context.city_name, '')

    @unittest.skipUnless(os.name == 'nt', 'Windows native known-folder API')
    def test_packaged_host_uses_the_game_profile_instead_of_private_package_data(self):
        real_root = Path(self.temp.name) / 'Real LocalLow'
        package_root = Path(self.temp.name) / 'Private Package Data'
        buffers = []

        def known_folder(_folder_id, flags, _token, output):
            directory = real_root if flags & 0x10000 else package_root
            buffer = ctypes.create_unicode_buffer(str(directory))
            buffers.append(buffer)
            ctypes.cast(output, ctypes.POINTER(ctypes.c_wchar_p))[0] = ctypes.cast(
                buffer, ctypes.c_wchar_p)
            return 0

        shell32 = SimpleNamespace(SHGetKnownFolderPath=Mock(side_effect=known_folder))
        ole32 = SimpleNamespace(CoTaskMemFree=Mock())
        with patch.object(ctypes, 'WinDLL', side_effect=(shell32, ole32)):
            context = autosave_context.read_autosave_context()
        self.assertEqual(context.directory,
                         (real_root / 'Colossal Order/Cities in Motion 2/Saves').as_posix())

    def test_read_only_profile_and_save_are_not_modified(self):
        saved = self.save('只读城市.save')
        self.last_map(saved.as_posix())
        paths = (saved, self.profile)
        before = {path: (path.read_bytes(), path.stat().st_mtime_ns) for path in paths}
        for path in paths:
            path.chmod(0o444)
        try:
            self.assertEqual(self.context().city_name, '只读城市')
            self.assertEqual({path: (path.read_bytes(), path.stat().st_mtime_ns)
                              for path in paths}, before)
            self.assertEqual(set(self.root.rglob('*')), {self.saves, saved, self.profile})
        finally:
            for path in paths:
                path.chmod(0o666)

    @unittest.skipUnless(os.name == 'nt', 'Windows native known-folder API')
    def test_native_context_resolves_an_absolute_unexpanded_directory(self):
        context = autosave_context.read_autosave_context()
        self.assertTrue(Path(context.directory).is_absolute())
        self.assertTrue(context.directory.endswith('/Colossal Order/Cities in Motion 2/Saves'))
        self.assertNotIn('%', context.directory)


if __name__ == '__main__':
    unittest.main()
