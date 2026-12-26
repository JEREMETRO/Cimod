"""Exercise the real PowerShell publisher in disposable synthetic repositories."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from zipfile import ZipFile

from app_paths import JOBS_ROOT
from validation_manifest import TESTS

ROOT = Path(__file__).resolve().parents[1]


@unittest.skipUnless(os.name == 'nt', 'Windows PowerShell release workflow')
class PublishReleaseTests(unittest.TestCase):
    def setUp(self):
        base = JOBS_ROOT / 'test_workspace/publish-release'
        base.mkdir(parents=True, exist_ok=True)
        self.temp = tempfile.TemporaryDirectory(dir=base)
        self.addCleanup(self.temp.cleanup)
        self.repo = Path(self.temp.name) / '发布 repo'
        (self.repo / 'src').mkdir(parents=True)
        for name in ('release_checks.py', 'validation_manifest.py'):
            shutil.copy2(ROOT / 'src' / name, self.repo / 'src' / name)
        shutil.copy2(ROOT / 'publish_release.ps1', self.repo / 'publish_release.ps1')
        (self.repo / 'tools').mkdir()
        shutil.copy2(ROOT / 'tools/export_public_source.py', self.repo / 'tools/export_public_source.py')
        (self.repo / 'data').mkdir()
        (self.repo / 'data/Assembly-CSharp.dll').write_bytes(b'synthetic excluded private data')
        (self.repo / 'src/UnityEngine.dll').write_bytes(b'synthetic excluded binary')
        (self.repo / 'src/classic293').mkdir()
        (self.repo / 'src/classic293/editor.py').write_text('# classic backend\n')
        (self.repo / 'src/classic293/private.dll').write_bytes(b'not source')
        (self.repo / 'src/pov_blob.py').write_text('# camera template\n')
        (self.repo / 'tools/private_research.py').write_text('# synthetic excluded research tool\n')
        (self.repo / '.gitignore').write_text('build/\ndist/\narchive/\n__pycache__/\n')
        (self.repo / 'VERSION').write_text('0.2.4\n')
        self.git('init', '-q')
        self.git('add', '.')
        self.git('-c', 'user.name=Fixture', '-c', 'user.email=fixture@example.invalid',
                 'commit', '-qm', 'synthetic publisher fixture')
        commit = self.git('rev-parse', 'HEAD').strip()
        self.candidate = self.repo / 'build/staging/v0.2.4'
        self.record = self.package(self.candidate / 'package', '0.2.4', commit)
        runs = {}
        for mode in ('midnight', 'load', 'save', 'reload'):
            folder = self.candidate / 'evidence' / mode
            folder.mkdir(parents=True)
            output = folder / 'synthetic.log'
            output.write_text('synthetic publisher fixture; never game evidence')
            runs[mode] = dict(ok=True, routing_il_unchanged=True, source_sha256='fixture-dll',
                              render_frames=1, files={output.name: self.sha(output)})
        evidence = dict(source_commit=commit, exe_sha256=self.record['sha256']['Cimod.exe'],
            results={name: 0 for name in TESTS},
            packaged_smoke=dict(ok=True, modified_sha256='daily', independent_transit_sha256='transit',
                                game_runtime_sha256='fixture-dll'),
            arrival_runtime=dict(ok=True, dll_sha256='daily'),
            independent_transit=dict(ok=True, dll_sha256='transit'),
            nonblocking_runtime=dict(
                performance_acceptance=dict(user_accepted=True, lifetime_minutes=10, default_strength=256,
                                            maximum_strength=4096, original_performance_gate_passed=False),
                od_parity=dict(ok=True, scenarios={time: dict(retained=count) for time, count in
                    (('03:00', 172), ('23:30', 206), ('05:30', 185))},
                    instrumentation=dict(source_sha256='fixture-dll')),
                packaged=dict(ok=True, render_frames=1, save_reload=True, cross_midnight=True,
                              dll_sha256='fixture-dll', runs=runs)))
        (self.candidate / 'validation.json').write_text(json.dumps(evidence))

    def git(self, *args):
        return subprocess.check_output(['git', *args], cwd=self.repo, text=True, stderr=subprocess.STDOUT)

    @staticmethod
    def sha(path):
        return hashlib.sha256(path.read_bytes()).hexdigest()

    def package(self, directory, version, commit='fixture-old'):
        directory.mkdir(parents=True)
        exe = 'CIM2_Modifier.exe' if version == '0.2.3' else 'Cimod.exe'
        (directory / exe).write_bytes(('synthetic non-executable ' + version).encode())
        (directory / 'README.md').write_text('synthetic fixture ' + version)
        record = dict(version=version, patch_version=12, source_commit=commit,
                      sha256={name: self.sha(directory / name) for name in (exe, 'README.md')})
        (directory / 'VERSION.json').write_text(json.dumps(record))
        return record

    def publish(self):
        return subprocess.run(['powershell.exe', '-NoProfile', '-ExecutionPolicy', 'Bypass',
            '-File', str(self.repo / 'publish_release.ps1'), '-PythonExe', sys.executable],
            cwd=self.repo, text=True, encoding='utf-8', errors='replace',
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=60)

    def test_publish_without_existing_dist_uses_selected_interpreter_and_archives_source(self):
        result = self.publish()
        self.assertEqual(result.returncode, 0, result.stdout)
        dist = self.repo / 'dist'
        archive = self.repo / 'archive/versions/v0.2.4'
        self.assertEqual({path.name for path in dist.iterdir()}, {'Cimod.exe', 'README.md', 'VERSION.json'})
        with ZipFile(archive / 'source.zip') as source:
            self.assertIn('src/release_checks.py', source.namelist())
            self.assertIn('tools/export_public_source.py', source.namelist())
            self.assertIn('src/classic293/editor.py', source.namelist())
            self.assertIn('src/pov_blob.py', source.namelist())
            self.assertNotIn('src/classic293/private.dll', source.namelist())
            self.assertNotIn('data/Assembly-CSharp.dll', source.namelist())
            self.assertNotIn('src/UnityEngine.dll', source.namelist())
            self.assertNotIn('tools/private_research.py', source.namelist())
        self.assertEqual(json.loads((dist / 'VERSION.json').read_text()), self.record)
        for path in dist.iterdir():
            self.assertEqual(self.sha(path), self.sha(archive / 'package' / path.name))
        repeated = self.publish()
        self.assertNotEqual(repeated.returncode, 0)
        self.assertIn('never overwrite', repeated.stdout)

    def test_existing_release_is_preserved_and_unknown_dist_refuses_before_mutation(self):
        old = self.repo / 'archive/versions/v0.2.3/package'
        self.package(old, '0.2.3')
        shutil.copytree(old, self.repo / 'dist')
        unknown = self.repo / 'dist/unknown.txt'
        unknown.write_text('preserve me')
        rejected = self.publish()
        self.assertNotEqual(rejected.returncode, 0)
        self.assertTrue(unknown.is_file())
        self.assertFalse((self.repo / 'archive/versions/v0.2.4').exists())
        unknown.unlink()
        result = self.publish()
        self.assertEqual(result.returncode, 0, result.stdout)
        previous = self.repo / 'build/publish/previous-0.2.3'
        for path in old.iterdir():
            self.assertEqual(self.sha(path), self.sha(previous / path.name))

    def test_final_verification_failure_restores_previous_dist_and_retains_failure(self):
        # Fault injection is confined to this disposable verifier. The production
        # PowerShell transaction runs unchanged, including its real archive move.
        verifier = self.repo / 'src/release_checks.py'
        code = verifier.read_text()
        marker = "    mode, path = sys.argv[1], Path(sys.argv[2]).resolve()\n"
        self.assertIn(marker, code)
        code = code.replace(marker, marker +
            "    if mode == 'package' and path.name == 'dist' and (ROOT / 'archive/versions/v0.2.4').exists():\n"
            "        raise ValueError('controlled post-copy validation failure')\n")
        verifier.write_text(code)
        self.git('add', 'src/release_checks.py')
        self.git('-c', 'user.name=Fixture', '-c', 'user.email=fixture@example.invalid',
                 'commit', '-qm', 'inject final validation failure')
        commit = self.git('rev-parse', 'HEAD').strip()
        self.record['source_commit'] = commit
        (self.candidate / 'package/VERSION.json').write_text(json.dumps(self.record))
        evidence = json.loads((self.candidate / 'validation.json').read_text())
        evidence['source_commit'] = commit
        (self.candidate / 'validation.json').write_text(json.dumps(evidence))
        old = self.repo / 'archive/versions/v0.2.3/package'
        self.package(old, '0.2.3')
        shutil.copytree(old, self.repo / 'dist')
        result = self.publish()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('controlled post-copy validation failure', result.stdout)
        for path in old.iterdir():
            self.assertEqual(self.sha(path), self.sha(self.repo / 'dist' / path.name))
        failed = self.repo / 'build/publish/failed-0.2.4'
        self.assertTrue(failed.is_dir())
        self.assertEqual(json.loads((failed / 'VERSION.json').read_text()), self.record)


if __name__ == '__main__':
    unittest.main(verbosity=2)
