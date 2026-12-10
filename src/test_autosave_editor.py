"""Autosave input validation and actual isolated DLL editor persistence."""
import unittest
import json
import shutil
import uuid
from pathlib import Path
from unittest.mock import patch
from autosave_editor import normalize_settings

DEFAULTS = dict(quicksave_enabled=False, interval_minutes=10, daily_enabled=False,
                city_name='', daily_directory='')

class SettingsTests(unittest.TestCase):
    def test_defaults_and_partial_update(self):
        self.assertEqual(normalize_settings(DEFAULTS, interval_minutes=25), dict(DEFAULTS, interval_minutes=25))
        self.assertEqual(normalize_settings(DEFAULTS, city_name=' 秋山市 '), dict(DEFAULTS, city_name='秋山市'))
        self.assertEqual(normalize_settings(DEFAULTS, daily_directory=r'D:\城市 存档'), dict(DEFAULTS, daily_directory=r'D:\城市 存档'))

    def test_strict_switch_and_interval_types(self):
        for value in (True, False, 0, 1441, 1.5, '10'):
            with self.subTest(value=value), self.assertRaises((ValueError, TypeError)):
                normalize_settings(DEFAULTS, interval_minutes=value)
        for name in ('quicksave_enabled', 'daily_enabled'):
            for value in (1, 0, 'true'):
                with self.subTest(name=name, value=value), self.assertRaises((ValueError, TypeError)):
                    normalize_settings(DEFAULTS, **{name: value})
        for value in (1, 1440):
            self.assertEqual(normalize_settings(DEFAULTS, interval_minutes=value)['interval_minutes'], value)

    def test_daily_city_requirements(self):
        for value in ('NUL', 'con.txt', 'COM1', 'LPT9.foo', 'bad:name', 'bad/name', 'bad\\name', 'bad?', 'bad\x01name', 'city.'):
            with self.subTest(value=value), self.assertRaises((ValueError, TypeError)):
                normalize_settings(DEFAULTS, daily_enabled=True, city_name=value)
        self.assertTrue(normalize_settings(DEFAULTS, daily_enabled=True, city_name='秋山市')['daily_enabled'])

    def test_empty_city_enables_runtime_derived_name(self):
        self.assertEqual(normalize_settings(DEFAULTS, daily_enabled=True, city_name=' ')['city_name'], '')

    def test_utf16_filename_limits_and_surrogates(self):
        for city in ('城' * 239, '😀' * 119 + '城'):
            self.assertEqual(normalize_settings(DEFAULTS, city_name=city)['city_name'], city)
        for city in ('城' * 240, '😀' * 120, '\ud800', '\udfff'):
            with self.subTest(city=ascii(city)), self.assertRaises(ValueError):
                normalize_settings(DEFAULTS, city_name=city)
        self.assertEqual(normalize_settings(DEFAULTS, daily_directory='C:\\' + '城' * 255)['daily_directory'], 'C:\\' + '城' * 255)
        for directory in ('C:\\' + '城' * 256, 'C:\\' + '😀' * 128, 'C:\\\ud800'):
            with self.subTest(directory=ascii(directory)), self.assertRaises(ValueError):
                normalize_settings(DEFAULTS, daily_directory=directory)

    def test_city_preview_uses_actual_save_name_and_strips_repeated_suffixes(self):
        from autosave_editor import derive_city_name
        cases = [
            (r'D:\保存\秋山市.save', '', '秋山市'),
            (r'D:\保存\秋山市_130529_Wed.save', '', '秋山市'),
            ('秋山市_130529_Wed_500101_Fri.save', '', '秋山市'),
            ('城市, 新区_000229_Tue.SAVE', '', '城市'),
            ('城市_130230_Wed.save', '', '城市'),
            ('城市_130529_XXX.save', '', '城市'),
            ('quicksave.save', '秋山市_130529_Wed', '秋山市'),
            ('QUICKSAVE.save', '', None),
            ('', '秋山市', '秋山市'),
            ('', '', None), ('NUL.save', '', None),
            ('quicksave.save', '*原图城.map', '原图城'),
            ('!云端城_130529_wed.save', '', '云端城'),
            (r'D:\中文 空格,\😀城_130529_Wed.save', '', '😀城'),
        ]
        for save_path, fallback, expected in cases:
            with self.subTest(save_path=save_path, fallback=fallback):
                self.assertEqual(derive_city_name(save_path, fallback), expected)

    def test_automatic_chinese_city_prefixes_and_manual_names_are_independent(self):
        from autosave_editor import derive_city_name
        cases = {
            '广通市1': '广通市', '和政市2': '和政市', '和政市5': '和政市',
            '和政市8K': '和政市', '和政市8K2': '和政市', '和政市8K2New': '和政市',
            '和政市8K2New1': '和政市', '和政市8K2OLD': '和政市',
            '秋山市n': '秋山市', '秋山市n2': '秋山市', '秋山市n5n': '秋山市', '秋山市n6': '秋山市',
            '石胜市（环城快速公交）': '石胜市', '石胜市（环城快速公交）R': '石胜市',
            '望春市_Friday': '望春市', '望春市_Friday2': '望春市', '望春市_Saturday': '望春市',
            '望春市_test_Fri': '望春市', '望春市_test_ruleset_modified': '望春市',
            '望春市4': '望春市', '望春市_New_Mon': '望春市', '望春市_New1': '望春市',
            '市原市n6': '市原市', '市场n6': '市场n6', '秋山市新区n6': '秋山市新区n6',
            'Western City 2': 'Western', '未命名城市之外n6': '未命名城市之外n6',
            '𠀀市n6': '𠀀市n6',
        }
        for base, expected in cases.items():
            with self.subTest(base=base):
                self.assertEqual(derive_city_name(base + '.save'), expected)
                self.assertEqual(derive_city_name(base + '_261018_Sun.save'), expected)
        self.assertEqual(normalize_settings(DEFAULTS, city_name='秋山市n6')['city_name'], '秋山市n6')

    def test_automatic_clear_separators_precede_city_suffix_and_leave_manual_literal(self):
        from autosave_editor import derive_city_name
        cases = {
            '新城_测试2': '新城', '港湾-2': '港湾', 'Riverside_02': 'Riverside',
            'City Name_2': 'City', '秋山市-备份3': '秋山市', '港湾–2': '港湾', '港湾—2': '港湾',
            '港湾(旧)': '港湾', '港湾（旧）': '港湾', 'Riverside[02]': 'Riverside',
            'Riverside【02】': 'Riverside', '港湾)旧': '港湾', '港湾）旧': '港湾',
            '港湾]旧': '港湾', '港湾】旧': '港湾', '港湾\u30002': '港湾',
            '港湾\u00a0old': '港湾', '港湾\u2003old': '港湾', 'Town\u202fold': 'Town',
            '_Town-02': '_Town-02', '-港湾_02': '-港湾_02', '（港湾）_02': '（港湾）_02',
            '【港湾】_02': '【港湾】_02', 'City.Name_02': 'City.Name', '纯中文新城': '纯中文新城',
        }
        for base, expected in cases.items():
            with self.subTest(base=base):
                self.assertEqual(derive_city_name(base + '.save'), expected)
                self.assertEqual(derive_city_name(base + '_261018_Sun.save'), expected)
        literal = 'Riverside_02 (Manual)'
        self.assertEqual(normalize_settings(DEFAULTS, city_name=literal)['city_name'], literal)

    def test_automatic_reserved_prefix_waits_or_uses_original_map_identity(self):
        from autosave_editor import derive_city_name
        reserved = ('CON_backup', 'con.txt_backup', 'PRN-02', 'aux_old', 'NUL(backup)',
                    'COM1_02', 'COM9_02', 'LPT1_02', 'LPT9_02',
                    'COM¹_backup', 'COM²_backup', 'COM³_backup',
                    'LPT¹_backup', 'LPT²_backup', 'LPT³_backup')
        for name in reserved:
            with self.subTest(name=name):
                self.assertIsNone(derive_city_name(name + '.save'))
                self.assertEqual(derive_city_name(name + '.save', '港湾-2.map'), '港湾')
        self.assertEqual(derive_city_name('COM10_backup.save'), 'COM10')

    def test_absolute_directory_requirements(self):
        for value in ('relative', r'C:relative', r'\relative', r'C:\bad*', r'C:\bad?', r'C:\NUL', r'C:\bad.', r'C:\bad ', r'C:\bad|name', 'C:\\bad\x01'):
            with self.subTest(value=value), self.assertRaises((ValueError, TypeError)):
                normalize_settings(DEFAULTS, daily_directory=value)
        for value in ('', 'C:\\', r'\\server\share\城市 存档'):
            self.assertEqual(normalize_settings(DEFAULTS, daily_directory=value)['daily_directory'], value)

    def test_control_characters_cannot_be_trimmed_into_a_valid_city(self):
        for value in ('\nCity', 'City\t', '\x1fCity'):
            with self.subTest(value=value), self.assertRaises(ValueError):
                normalize_settings(DEFAULTS, city_name=value)

class EditorPersistenceTests(unittest.TestCase):
    def setUp(self):
        import cim2_modifier as mod
        self.mod = mod
        root = Path(__file__).resolve().parents[1]
        self.directory = root / 'jobs/test_workspace/autosave-editor' / uuid.uuid4().hex
        self.directory.mkdir(parents=True)
        self.target = self.directory / 'Assembly-CSharp.dll'
        shutil.copy2(root / 'data/test_Assembly-CSharp.dll', self.target)
        self.sidecar = self.target.with_suffix('.dll.cim2mod.json')

    def test_roundtrip_preserves_hidden_metadata_and_disabled_parameters(self):
        editor = self.mod.AssemblyEditor(self.target)
        self.assertEqual(editor.autosave_settings(), DEFAULTS)
        editor.sidecar_meta = {'unknown': {'keep': [1, 2]},
                               'autosave': {'future': {'keep': True}},
                               'plan_schedule': {'enabled': False, 'private': 23}}
        editor.patch_autosave(quicksave_enabled=True, interval_minutes=17,
                              daily_enabled=True, city_name=' 秋山市 ', daily_directory=r'D:\中文 存档')
        wanted = dict(quicksave_enabled=True, interval_minutes=17, daily_enabled=True,
                      city_name='秋山市', daily_directory=r'D:\中文 存档')
        self.assertEqual(editor.autosave_settings(), wanted)
        self.assertTrue(editor._method_tokens)
        editor.pe.close()
        reopened = self.mod.AssemblyEditor(self.target)
        self.assertEqual(reopened.autosave_settings(), wanted)
        reopened.patch_autosave(quicksave_enabled=False, daily_enabled=False)
        wanted.update(quicksave_enabled=False, daily_enabled=False)
        self.assertEqual(reopened.autosave_settings(), wanted)
        meta = json.loads(self.sidecar.read_text(encoding='utf-8'))
        self.assertEqual(meta['unknown'], {'keep': [1, 2]})
        self.assertEqual(meta['autosave']['future'], {'keep': True})
        self.assertEqual(meta['autosave']['schema_version'], 1)
        self.assertEqual(meta['plan_schedule'], {'enabled': False, 'private': 23})
        # A matching sidecar with a stale selection cannot override executable settings.
        meta['autosave']['quicksave_enabled'] = True
        self.sidecar.write_text(json.dumps(meta), encoding='utf-8')
        reopened.pe.close()
        final = self.mod.AssemblyEditor(self.target)
        self.assertEqual(final.autosave_settings(), wanted)
        before = self.target.read_bytes(), self.sidecar.read_bytes()
        final.patch_autosave()
        self.assertEqual((self.target.read_bytes(), self.sidecar.read_bytes()), before)
        final.pe.close()

    def test_failed_sidecar_commit_restores_pair_and_editor(self):
        editor = self.mod.AssemblyEditor(self.target)
        editor.patch_autosave(interval_minutes=22)
        before = self.target.read_bytes(), self.sidecar.read_bytes()
        real_replace = self.mod.os.replace
        def fail_metadata(source, destination):
            if str(source).endswith('.cim2mod.autosave.tmp.cim2mod.json'):
                raise OSError('injected metadata commit failure')
            return real_replace(source, destination)
        with patch.object(self.mod.os, 'replace', side_effect=fail_metadata):
            with self.assertRaises(OSError):
                editor.patch_autosave(interval_minutes=33)
        self.assertEqual((self.target.read_bytes(), self.sidecar.read_bytes()), before)
        self.assertEqual(editor.autosave_settings()['interval_minutes'], 22)
        self.assertIsNotNone(editor.pe)
        self.assertFalse(list(self.directory.glob('*.tmp*')))
        editor.pe.close()

if __name__ == '__main__':
    unittest.main()
