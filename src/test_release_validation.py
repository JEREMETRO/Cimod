"""Synthetic release-gate fixtures; never EXE/game acceptance evidence."""
import ast
from copy import deepcopy
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import release_checks
from validation_manifest import TESTS, require_successful_validation

ROOT = Path(__file__).resolve().parents[1]


def runner_manifest_from_source():
    """Inspect registration expressions without importing/executing the runner."""
    tree = ast.parse((ROOT / 'tools/run_validation.py').read_text(encoding='utf-8-sig'))
    names = None
    imported = False
    for node in tree.body:
        if isinstance(node, ast.ImportFrom) and node.module == 'validation_manifest':
            imported = any(alias.name == 'TESTS' and alias.asname in (None, 'TESTS') for alias in node.names)
        if isinstance(node, ast.Assign) and any(isinstance(target, ast.Name) and target.id == 'parser' for target in node.targets):
            break  # Do not evaluate argparse or the later selected-test override.
        if isinstance(node, ast.Assign) and any(isinstance(target, ast.Name) and target.id == 'tests' for target in node.targets):
            if isinstance(node.value, (ast.List, ast.Tuple)):
                names = list(ast.literal_eval(node.value))
            elif imported and isinstance(node.value, ast.Call) and isinstance(node.value.func, ast.Name) and node.value.func.id == 'list' and len(node.value.args) == 1 and isinstance(node.value.args[0], ast.Name) and node.value.args[0].id == 'TESTS':
                names = list(TESTS)
            elif imported and isinstance(node.value, ast.Name) and node.value.id == 'TESTS':
                names = list(TESTS)
            else:
                raise AssertionError('Runner manifest must be an explicit list or consume shared TESTS')
        if isinstance(node, ast.AugAssign) and isinstance(node.target, ast.Name) and node.target.id == 'tests':
            if names is None or not isinstance(node.op, ast.Add):
                raise AssertionError('Unsupported registration expression')
            names.extend(ast.literal_eval(node.value))
    if names is None:
        raise AssertionError('No explicit runner manifest was found')
    return tuple(names), imported


class ReleaseValidationTests(unittest.TestCase):
    def setUp(self):
        base = ROOT / 'jobs/test_workspace/release-validation'
        base.mkdir(parents=True, exist_ok=True)
        self.temporary = tempfile.TemporaryDirectory(dir=base)
        self.addCleanup(self.temporary.cleanup)
        self.candidate = Path(self.temporary.name)
        package = self.candidate / 'package'
        package.mkdir()
        (package / 'Cimod.exe').write_bytes(b'synthetic fixture, never an executable')
        (package / 'README.md').write_text('synthetic release-gate test fixture', encoding='utf-8')
        version = (ROOT / 'VERSION').read_text().strip()
        self.results = {name: 0 for name in TESTS}
        record = {'source_commit': 'test-fixture-commit', 'version': version, 'patch_version': 12,
                  'sha256': {name: release_checks.digest(package / name) for name in ('Cimod.exe', 'README.md')}}
        (package / 'VERSION.json').write_text(json.dumps(record), encoding='utf-8')
        self.smoke = {'ok': True, 'patch_version': 12, 'modified_sha256': 'daily-fixture',
                      'independent_transit_sha256': 'transit-fixture', 'game_runtime_sha256': 'game-fixture',
                      'backup_root': str(ROOT / 'jobs/backups')}
        self.arrival = {'ok': True, 'dll_sha256': 'daily-fixture', 'prefilter_verified': True,
                        'async_verified': True, 'midnight_cases': [{'checks': 186} for _ in range(10)]}
        self.independent = {'ok': True, 'dll_sha256': 'transit-fixture'}
        self.evidence = {'source_commit': record['source_commit'], 'exe_sha256': record['sha256']['Cimod.exe'],
                         'results': self.results, 'packaged_smoke': self.smoke, 'arrival_runtime': self.arrival,
                         'independent_transit': self.independent}
        source_patch = patch.object(release_checks, 'source_state', return_value=record['source_commit'])
        source_patch.start()
        self.addCleanup(source_patch.stop)

    def verify(self, results, require_game=False, evidence=None):
        fixture = deepcopy(self.evidence if evidence is None else evidence)
        fixture['results'] = results
        (self.candidate / 'validation.json').write_text(json.dumps(fixture), encoding='utf-8')
        release_checks.verify(self.candidate, require_game=require_game)

    def prepare(self, results, smoke=None, arrival=None, independent=None):
        original_read = release_checks.read
        fixtures = {'results.json': results, 'packaged_smoke_result.json': self.smoke if smoke is None else smoke,
                    'arrival_runtime_result.json': self.arrival if arrival is None else arrival,
                    'independent_transit_result.json': self.independent if independent is None else independent}
        def read_fixture(path):
            return deepcopy(fixtures[path.name]) if path.name in fixtures else original_read(path)
        with patch.object(release_checks, 'read', side_effect=read_fixture):
            release_checks.prepare(self.candidate)

    def invalid_results(self):
        first = TESTS[0]
        wrong = dict(self.results)
        wrong.pop(first)
        wrong['test_wrong_same_count.py'] = 0
        missing = dict(self.results)
        missing.pop(first)
        extra = {**self.results, 'test_unregistered_extra.py': 0}
        yield 'same_count_wrong_name', wrong
        yield 'missing', missing
        yield 'extra', extra
        for value in ('timeout', 1, -9, '0', False, None):
            yield repr(value), {**self.results, first: value}

    def test_complete_exact_success_accepts_helper_prepare_and_verify(self):
        require_successful_validation(self.results)
        self.prepare(self.results)
        self.verify(self.results)

    def test_inexact_or_failed_results_reject_helper(self):
        for label, results in self.invalid_results():
            with self.subTest(label=label), self.assertRaises(ValueError):
                require_successful_validation(results)

    def test_malformed_result_report_is_rejected(self):
        for results in (None, [], list(TESTS), 'not-a-results-object'):
            with self.subTest(results=type(results).__name__), self.assertRaises(ValueError):
                require_successful_validation(results)

    def test_prepare_rejects_inexact_or_failed_results(self):
        for label, results in self.invalid_results():
            with self.subTest(label=label), self.assertRaises(ValueError):
                self.prepare(results)

    def test_verify_rejects_inexact_or_failed_results(self):
        for label, results in self.invalid_results():
            with self.subTest(label=label), self.assertRaises(ValueError):
                self.verify(results)

    def test_manifest_contains_self_once_and_keeps_runner_names(self):
        self.assertIsInstance(TESTS, tuple)
        self.assertEqual(len(TESTS), len(set(TESTS)))
        self.assertEqual(TESTS.count(Path(__file__).name), 1)
        names, shared = runner_manifest_from_source()
        if shared:
            self.assertEqual(names, TESTS)
        else:
            self.assertEqual(TESTS, (*names, Path(__file__).name))
        for name in TESTS:
            self.assertEqual(Path(name).name, name)
            self.assertTrue(name.startswith('test_') and name.endswith('.py'))
            self.assertTrue((ROOT / 'src' / name).is_file(), name)

    def test_correct_results_cannot_bypass_existing_packaged_exe_gates(self):
        with self.assertRaisesRegex(ValueError, 'Packaged CLR verification failed'):
            self.prepare(self.results, smoke={**self.smoke, 'ok': False})
        with self.assertRaisesRegex(ValueError, 'Actual EXE-produced arrival runtime'):
            self.prepare(self.results, arrival={**self.arrival, 'dll_sha256': 'other-file'})
        with self.assertRaisesRegex(ValueError, 'midnight search regression'):
            self.prepare(self.results, arrival={**self.arrival, 'midnight_cases': []})
        with self.assertRaisesRegex(ValueError, 'Actual EXE-produced independent transit'):
            self.prepare(self.results, independent={**self.independent, 'ok': False})
        incomplete = {**self.evidence, 'arrival_runtime': {**self.arrival, 'dll_sha256': 'other-file'}}
        with self.assertRaisesRegex(ValueError, 'EXE-produced arrival runtime'):
            self.verify(self.results, evidence=incomplete)

    def test_complete_results_still_reject_legacy_midnight_game_evidence(self):
        legacy = deepcopy(self.evidence)
        legacy['game_runtime'] = {'ok': True, 'mode': 'clean', 'routing_il_unchanged': True,
                                  'source_sha256': 'game-fixture', 'end': 'PASSED_MIDNIGHT 2013-05-09T00:10:00'}
        legacy['od_experiment'] = {'ok': True, 'unique_station_od': 500, 'closed_lines': 31,
                                   'clock_assertion': True, 'additional_search_cap': 255, 'exclusion_cap': 4096}
        with self.assertRaisesRegex(ValueError, 'accepted performance limitations'):
            self.verify(self.results, require_game=True, evidence=legacy)

    def test_correct_results_do_not_accept_replaced_exe(self):
        (self.candidate / 'package/Cimod.exe').write_bytes(b'replaced synthetic bytes')
        with self.assertRaisesRegex(ValueError, 'Package hash mismatch'):
            self.verify(self.results)


if __name__ == '__main__':
    unittest.main()
