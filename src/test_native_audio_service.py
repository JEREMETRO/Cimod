"""Real trusted32 EXE and isolated native transactions; never launches a game."""
from pathlib import Path
from tempfile import TemporaryDirectory
import hashlib
import json
import shutil
import struct
import unittest

from application.native_runtime import NativeRuntimeManager, NativeRuntimeError
from test_native_runtime import Fixture, digest

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'jobs/audio-resampler-20261101/native-audio';OUT.mkdir(parents=True,exist_ok=True)


def replace_rva(data,rva,replacement):
    result=bytearray(data);pe=struct.unpack_from('<I',result,60)[0]
    sections=pe+24+struct.unpack_from('<H',result,pe+20)[0]
    for offset in range(sections,sections+40*struct.unpack_from('<H',result,pe+6)[0],40):
        size,start,rawsize,raw=struct.unpack_from('<IIII',result,offset+8)
        if start<=rva<start+max(size,rawsize):
            location=raw+rva-start;result[location:location+len(replacement)]=replacement;return bytes(result)
    raise AssertionError('RVA not in fixture')


class NativeAudioTransactions(unittest.TestCase):
    def setUp(self):
        self.temp=TemporaryDirectory(dir=OUT);self.fixture=Fixture(self.temp.name)
        self.original=(ROOT/'data/fixtures/original-CIM2.exe').read_bytes()
        self.assertEqual(digest(self.original),'bbcea336bc52977d7e5938df133bd26cf128161debeae527661395c0fa414e99')
        self.fixed=replace_rva(self.original,0x565857,bytes.fromhex('85d2 7526 3b45f8 7721 807dff00 c645e002 8bf8 7415 8b963c010000 83baa000000000 7406 c645e003 9090'))
        (self.fixture.game/'CIM2.exe').write_bytes(self.original);self.fixture.original=self.fixture.state()

    def tearDown(self):self.temp.cleanup()

    def manager(self):
        f=self.fixture
        return NativeRuntimeManager(f.dll,f.payload,f.backups,f.manifest_hash,running_check=lambda _:f.running)

    def test_enable32_repeat_capture_and_disable_preserve_original_baseline(self):
        f=self.fixture;m=self.manager();plan=m.prepare(False,audio_enabled=True)
        self.assertTrue(plan.changed);self.assertFalse(f.backups.exists())
        with plan.commit_context():self.assertEqual((f.game/'CIM2.exe').read_bytes(),self.fixed)
        self.assertFalse(m.inspect());self.assertFalse(self.manager().prepare(False,audio_enabled=True).changed)
        baseline=m._load_record(m.baseline_path)
        self.assertEqual(Path(next(r['source'] for r in baseline['files'] if r['path']=='CIM2.exe')).read_bytes(),self.original)
        snapshot=m.capture_state();self.assertNotEqual(snapshot,m.baseline_path)
        with self.manager().prepare(False,audio_enabled=False).commit_context():pass
        self.assertEqual(f.state(),f.original)
        with self.manager().prepare_restore(snapshot).commit_context():pass
        self.assertEqual((f.game/'CIM2.exe').read_bytes(),self.fixed)
        with self.manager().prepare(False).commit_context():pass
        self.assertEqual(f.state(),f.original)

    def test_failed32_audio_commit_and_failed_disable_restore_actual_previous_state(self):
        f=self.fixture;m=self.manager()
        with self.assertRaises(NativeRuntimeError):
            with m.prepare(False,audio_enabled=True).commit_context():raise RuntimeError('managed pair failed')
        self.assertEqual(f.state(),f.original)
        with m.prepare(False,audio_enabled=True).commit_context():pass
        before=f.state()
        with self.assertRaises(NativeRuntimeError):
            with m.prepare(False).commit_context():raise RuntimeError('disable readback failed')
        self.assertEqual(f.state(),before)

    def test_initial_already_fixed32_capture_keeps_actual_state_and_canonical_original(self):
        f=self.fixture;(f.game/'CIM2.exe').write_bytes(self.fixed);m=self.manager()
        snapshot=m.capture_state();self.assertNotEqual(snapshot,m.baseline_path)
        with m.prepare(False).commit_context():pass
        self.assertEqual((f.game/'CIM2.exe').read_bytes(),self.original)
        with self.manager().prepare_restore(snapshot).commit_context():pass
        self.assertEqual((f.game/'CIM2.exe').read_bytes(),self.fixed)

    def test_unknown32_is_rejected_before_any_audio_write(self):
        f=self.fixture;(f.game/'CIM2.exe').write_bytes(self.original+b'unknown');before=f.state()
        with self.assertRaises(NativeRuntimeError):self.manager().prepare(False,audio_enabled=True)
        self.assertEqual(f.state(),before);self.assertFalse(f.backups.exists())

    def test_known_legacy64_upgrades_and_reuses_old_original32_baseline(self):
        f=self.fixture
        for label,pinned in [('experiment-scale-20261026','37f2a76ac339a7ebc977deb1a54e625193389e9ffd9d90c07b4a9b88298d4f9a'),('fix-runtime64-icons-20261101','4aab2ac2f5af78fd349aef342d81546d5c22cd5d9077b2a984d45651ce9400fd')]:
            with self.subTest(legacy=label):
                legacy=ROOT/'data/fixtures/legacy-runtime64'/label
                self.assertEqual(digest((legacy/'manifest.json').read_bytes()),pinned)
                old=NativeRuntimeManager(f.dll,legacy,f.backups,pinned,running_check=lambda _:False)
                with old.prepare(True).commit_context():pass
                legacy_state=f.state();baseline=old.baseline_path
                shutil.copytree(legacy,f.root/'upgraded-payload',dirs_exist_ok=True)
                payload=f.root/'upgraded-payload';exe=payload/'files/CIM2.exe'
                current=replace_rva(exe.read_bytes(),0x797a0c,bytes.fromhex('488b45cf 493bc2 7724 41b402 9090'));exe.write_bytes(current)
                manifest=json.loads((payload/'manifest.json').read_text(encoding='utf-8'))
                next(r for r in manifest['files'] if r['path']=='CIM2.exe').update(sha256=digest(current),size=len(current))
                encoded=json.dumps(manifest,sort_keys=True).encode();(payload/'manifest.json').write_bytes(encoded)
                upgraded=NativeRuntimeManager(f.dll,payload,f.backups,digest(encoded),running_check=lambda _:False)
                self.assertTrue(upgraded.inspect());plan=upgraded.prepare(True,audio_enabled=True);self.assertTrue(plan.changed)
                self.assertEqual(upgraded.baseline_path,baseline)
                with plan.commit_context():pass
                self.assertEqual((f.game/'CIM2.exe').read_bytes(),current)
                self.assertFalse(upgraded.prepare(True,audio_enabled=True).changed)
                with upgraded.prepare(False,audio_enabled=True).commit_context():pass
                self.assertEqual((f.game/'CIM2.exe').read_bytes(),self.fixed)
                with upgraded.prepare(False).commit_context():pass
                self.assertEqual(f.state(),f.original)
                # A recovery record cannot authorize another arbitrary recipe.
                record=json.loads((baseline/'record.json').read_text());record['manifest_sha256']='f'*64
                (baseline/'record.json').write_text(json.dumps(record))
                with self.assertRaises(NativeRuntimeError):upgraded._load_record(baseline)
                record['manifest_sha256']=pinned;(baseline/'record.json').write_text(json.dumps(record))


class NativeAudioEditorService(unittest.TestCase):
    def test_simulation32_enable_parameter_save_disable_and_restore_native_companion(self):
        from application.editor_service import EditorService
        from test_native_runtime_service import save,pair
        class RealService(EditorService):
            def _runtime_manager(self,path):
                return NativeRuntimeManager(path,f.payload,f.backups,f.manifest_hash,running_check=lambda _:False)
        with TemporaryDirectory(dir=OUT) as directory:
            f=Fixture(directory);original=(ROOT/'data/fixtures/original-CIM2.exe').read_bytes()
            (f.game/'CIM2.exe').write_bytes(original)
            shutil.copy2(ROOT/'data/test_Assembly-CSharp.dll',f.dll)
            service=RealService(f.backups);initial=service.inspect(f.dll);original_pair=pair(f.dll)
            installed=save(service,initial,**{'simulation.enabled':True})
            fixed=replace_rva(original,0x565857,bytes.fromhex('85d2 7526 3b45f8 7721 807dff00 c645e002 8bf8 7415 8b963c010000 83baa000000000 7406 c645e003 9090'))
            self.assertEqual((f.game/'CIM2.exe').read_bytes(),fixed)
            self.assertTrue(installed.snapshot.values['simulation.enabled'])
            self.assertFalse(installed.snapshot.values['simulation.x64_enabled'])
            from application.settings_schema import SaveScope
            penalty=int(installed.snapshot.values['transit.group_penalty'])+1
            changed=save(service,installed.snapshot,scope=SaveScope.ALL_CHANGES,**{'transit.group_penalty':str(penalty)})
            self.assertEqual((f.game/'CIM2.exe').read_bytes(),fixed)
            disabled=save(service,changed.snapshot,**{'simulation.enabled':False})
            self.assertEqual((f.game/'CIM2.exe').read_bytes(),original)
            self.assertFalse(disabled.snapshot.values['simulation.enabled'])
            enabled=save(service,disabled.snapshot,**{'simulation.enabled':True})
            restored=service.restore(enabled.snapshot,enabled.backup)
            self.assertEqual(pair(f.dll),original_pair)
            self.assertEqual((f.game/'CIM2.exe').read_bytes(),original)
            self.assertFalse(restored.snapshot.values['simulation.enabled'])


if __name__=='__main__':unittest.main()
