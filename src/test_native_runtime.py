"""Synthetic PE headers exercise file transactions only; no native-game claim."""
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch
import hashlib
import json
import struct
import unittest

from application.native_runtime import NativeRuntimeManager,NativeRuntimeError

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'jobs/scale-integration-20261028/native-transactions';OUT.mkdir(parents=True,exist_ok=True)

def digest(data):return hashlib.sha256(data).hexdigest()

def pe(bits,tail=b''):
    result=bytearray(128);result[:2]=b'MZ';struct.pack_into('<I',result,60,80);result[80:84]=b'PE\0\0';struct.pack_into('<H',result,84,0x8664 if bits==64 else 0x14c)
    return bytes(result)+tail

class SyntheticRuntimeManager(NativeRuntimeManager):
    @staticmethod
    def _audio_transform(data,enabled):return data


class Fixture:
    def __init__(self,root):
        self.root=Path(root);self.game=self.root/'copied-game';self.payload=self.root/'payload';self.backups=self.root/'backups'
        self.dll=self.game/'CIM2_Data/Managed/Assembly-CSharp.dll'
        originals={'CIM2.exe':pe(32,b'original32'),'CIM2_Data/Mono/mono.dll':pe(32,b'mono32'),'CIM2_Data/Resources/unity default resources':b'resources32',
                   'CIM2_Data/Managed/UnityEngine.dll':b'unity32','CIM2_Data/Plugins/SteamworksNative.dll':pe(32,b'steam-native32'),'Plugins/steam_api.dll':b'steam-api32',
                   'CIM2_Data/Managed/Assembly-CSharp.dll':b'managed-gameplay-unchanged','CIM2_Data/Managed/SteamworksManaged.dll':b'managed-steam-unchanged','user.save':b'untouched-save'}
        for name,data in originals.items():self.write(self.game/name,data)
        payload={'CIM2.exe':pe(64,b'payload64'),'CIM2_Data/Mono/mono.dll':pe(64,b'mono64'),'CIM2_Data/Resources/unity default resources':b'resources64',
                 'CIM2_Data/Managed/UnityEngine.dll':b'unity64','CIM2_Data/Plugins/SteamworksNative.dll':pe(64,b'steam-native64'),'steam_api64.dll':pe(64,b'steam-api64'),
                 'sdkencryptedappticket64.dll':b'optional-encrypted64'}
        self.entries=[]
        for name,data in payload.items():
            self.write(self.payload/'files'/name,data);self.entries.append(dict(path=name,action='write',sha256=digest(data),size=len(data)))
        self.entries.append(dict(path='Plugins/steam_api.dll',action='remove',sha256=None,size=0));self.publish()
        self.original=self.state();self.running=False

    @staticmethod
    def write(path,data):path.parent.mkdir(parents=True,exist_ok=True);path.write_bytes(data)

    def publish(self):
        self.write(self.payload/'manifest.json',json.dumps(dict(schema_version=1,files=self.entries),sort_keys=True).encode());self.manifest_hash=digest((self.payload/'manifest.json').read_bytes())

    def manager(self,**kwargs):return SyntheticRuntimeManager(self.dll,self.payload,self.backups,self.manifest_hash,running_check=lambda _:self.running,**kwargs)

    def state(self):return {p.relative_to(self.game).as_posix():p.read_bytes() for p in self.game.rglob('*') if p.is_file()}

class NativeRuntimeTransactions(unittest.TestCase):
    def setUp(self):self.temp=TemporaryDirectory(dir=OUT);self.fixture=Fixture(self.temp.name)
    def tearDown(self):self.temp.cleanup()

    def test_switch_restart_and_return32_restore_exact_original_absences(self):
        f=self.fixture;m=f.manager();assert not m.inspect();identity=m.identity_digest();assert identity and not f.backups.exists()
        plan=m.prepare(True);assert plan.changed and plan.expected_enabled and not f.backups.exists()
        with plan.commit_context():assert m.inspect()
        assert m.identity_digest()!=identity;assert m.inspect();assert (f.game/'steam_api64.dll').is_file();assert not (f.game/'Plugins/steam_api.dll').exists()
        snapshot=m.capture_state();assert snapshot.is_dir();before64=f.state()
        restarted=f.manager();plan32=restarted.prepare(False)
        with plan32.commit_context():assert not restarted.inspect()
        assert f.state()==f.original
        with f.manager().prepare_restore(snapshot).commit_context():assert f.manager().inspect()
        assert f.state()==before64
        with f.manager().prepare(False).commit_context():pass
        assert f.state()==f.original

    def test_body_commit_failure_restores_native_and_preserves_recovery(self):
        f=self.fixture;m=f.manager();plan=m.prepare(True)
        with self.assertRaises(NativeRuntimeError) as raised:
            with plan.commit_context():raise RuntimeError('managed pair commit failed')
        assert raised.exception.file_state=='rolled_back';assert f.state()==f.original;assert Path(raised.exception.recovery_path).is_dir();assert not m.inspect()

    def test_internal_partial_write_failure_rolls_back_all_paths(self):
        f=self.fixture;m=f.manager();apply=m._apply_file;count=0
        def failing(row):
            nonlocal count
            count+=1
            if count==3:raise OSError('injected third-file failure')
            return apply(row)
        with patch.object(m,'_apply_file',side_effect=failing):
            with self.assertRaises(NativeRuntimeError) as raised:
                with m.prepare(True).commit_context():self.fail('partial apply must not yield')
        assert raised.exception.file_state=='rolled_back';assert f.state()==f.original

    def test_rollback_failure_is_unknown_and_retains_exact_recovery(self):
        f=self.fixture;m=f.manager();plan=m.prepare(True)
        with patch.object(m,'_restore_snapshot',side_effect=OSError('injected restore failure')):
            with self.assertRaises(NativeRuntimeError) as raised:
                with plan.commit_context():raise RuntimeError('managed commit failed')
        assert raised.exception.file_state=='unknown';assert Path(raised.exception.recovery_path,'record.json').is_file()
        m._restore_snapshot(raised.exception.recovery_path);assert f.state()==f.original

    def test_failed_return32_restores_previous64_state(self):
        f=self.fixture;m=f.manager()
        with m.prepare(True).commit_context():pass
        original64=f.state();plan=m.prepare(False)
        with self.assertRaises(NativeRuntimeError):
            with plan.commit_context():raise RuntimeError('readback failure')
        assert f.state()==original64 and f.manager().inspect()

    def test_missing_payload_and_non_game_fixture_never_report64(self):
        f=self.fixture;(f.payload/'manifest.json').unlink();m=f.manager();assert not m.inspect();assert not f.backups.exists()
        with self.assertRaises(NativeRuntimeError):m.prepare(True)
        assert f.state()==f.original
        arbitrary=f.root/'arbitrary.dll';arbitrary.write_bytes(b'fixture');m=NativeRuntimeManager(arbitrary,f.payload,f.backups,f.manifest_hash,running_check=lambda _:False)
        assert not m.inspect() and m.identity_digest() is None
        with self.assertRaises(NativeRuntimeError):m.prepare(True)

    def test_running_game_and_prepared_state_change_block_before_mutation(self):
        f=self.fixture;m=f.manager();f.running=True
        with self.assertRaises(NativeRuntimeError):m.prepare(True)
        f.running=False;plan=m.prepare(True);f.running=True
        with self.assertRaises(NativeRuntimeError):
            with plan.commit_context():self.fail('running game yielded')
        assert f.state()==f.original
        f.running=False;plan=m.prepare(True);(f.game/'CIM2_Data/Mono/mono.dll').write_bytes(b'external change');before=f.state()
        with self.assertRaises(NativeRuntimeError):
            with plan.commit_context():self.fail('external file change yielded')
        assert f.state()==before

    def test_manifest_hash_payload_hash_protected_and_traversal_paths_rejected(self):
        f=self.fixture
        for forbidden in ('CIM2_Data/Managed/Assembly-CSharp.dll','CIM2_Data/Managed/SteamworksManaged.dll','../CIM2.exe','CIM2_Data/Mono/../Managed/Assembly-CSharp.dll','CIM2_Data\\Mono\\mono.dll','CIM2_Data/Mono/x.dll:stream'):
            original=list(f.entries);f.entries.append(dict(path=forbidden,action='remove',sha256=None,size=0));f.publish()
            with self.assertRaises(NativeRuntimeError):f.manager().prepare(True)
            assert f.state()==f.original;f.entries=original;f.publish()
        (f.payload/'files/CIM2.exe').write_bytes(pe(64,b'tampered'))
        with self.assertRaises(NativeRuntimeError):f.manager().prepare(True)
        assert f.state()==f.original
        m=SyntheticRuntimeManager(f.dll,f.payload,f.backups,'0'*64,running_check=lambda _:False)
        with self.assertRaises(NativeRuntimeError):m.inspect()

    def test_actual_file_corruption_and_identity_changes_rejected(self):
        f=self.fixture;m=f.manager();before=m.identity_digest();(f.game/'CIM2_Data/Mono/mono.dll').write_bytes(b'other32');assert m.identity_digest()!=before
        with m.prepare(True).commit_context():pass
        (f.game/'CIM2_Data/Managed/UnityEngine.dll').write_bytes(b'broken64')
        with self.assertRaises(NativeRuntimeError):f.manager().inspect()

    def test_missing_original_backup_prevents_destructive_return32(self):
        f=self.fixture;m=f.manager()
        with m.prepare(True).commit_context():pass
        (m.baseline_path/'record.json').unlink();before=f.state()
        with self.assertRaises(NativeRuntimeError):m.prepare(False)
        assert f.state()==before

    def test_initial_capture_is_stable_and_noop_does_not_create_backups(self):
        f=self.fixture;m=f.manager();f.running=True
        with m.prepare(False).commit_context():pass
        assert not f.backups.exists()
        f.running=False;snapshot=m.capture_state();assert snapshot==m.capture_state();assert f.state()==f.original
        with m.prepare(True).commit_context():pass
        with m.prepare_restore(snapshot).commit_context():pass
        assert f.state()==f.original

    def test_builder_schema_remove_rows_and_plugin_ticket_location(self):
        f=self.fixture;name='CIM2_Data/Plugins/sdkencryptedappticket.dll';data=pe(64,b'ticket64');f.write(f.payload/'files'/name,data)
        f.entries.append(dict(path=name,action='write',sha256=digest(data),size=len(data)));f.entries.append(dict(path='CIM2_Data/Plugins/steam_api.dll',action='remove'))
        encoded=json.dumps(dict(schema=1,files=f.entries)).encode();(f.payload/'manifest.json').write_bytes(encoded);f.manifest_hash=digest(encoded);m=f.manager()
        with m.prepare(True).commit_context():assert m.inspect()
        with m.prepare(False).commit_context():pass
        assert f.state()==f.original

    def test_native64_architecture_required_without_restricting_unityengine_anycpu(self):
        f=self.fixture;name='CIM2_Data/Plugins/SteamworksNative.dll';data=pe(32,b'incorrect32bridge');(f.payload/'files'/name).write_bytes(data)
        row=next(e for e in f.entries if e['path']==name);row.update(sha256=digest(data),size=len(data));f.publish()
        with self.assertRaises(NativeRuntimeError):f.manager().prepare(True)
        assert f.state()==f.original and not f.backups.exists()

    def test_corrupted_backup_object_blocks_return_before_any_native_mutation(self):
        f=self.fixture;m=f.manager()
        with m.prepare(True).commit_context():pass
        record=json.loads((m.baseline_path/'record.json').read_text(encoding='utf-8'));row=next(e for e in record['files'] if e['path']=='CIM2.exe')
        (m.recovery_root/'objects'/row['sha256']).write_bytes(b'corrupted original exe');before=f.state()
        with self.assertRaises(NativeRuntimeError):m.prepare(False)
        assert f.state()==before

    def test_unknown_managed_commit_state_survives_native_rollback(self):
        f=self.fixture;m=f.manager()
        with self.assertRaises(NativeRuntimeError) as raised:
            with m.prepare(True).commit_context():raise NativeRuntimeError('managed rollback uncertain',file_state='unknown')
        assert raised.exception.file_state=='unknown' and f.state()==f.original

    def test_return32_remains_available_after_payload_source_folder_disappears(self):
        f=self.fixture;m=f.manager()
        with m.prepare(True).commit_context():pass
        f.payload.rename(f.root/'temporarily-hidden-payload');restarted=f.manager();assert restarted.inspect()
        with restarted.prepare(False).commit_context():pass
        assert f.state()==f.original
        with self.assertRaises(NativeRuntimeError):restarted.prepare(True)

    def test_internally_consistent_unknown64_recovery_record_rejected_before_write(self):
        f=self.fixture;m=f.manager()
        with m.prepare(True).commit_context():pass
        snapshot=m.capture_state();record=json.loads((snapshot/'record.json').read_text(encoding='utf-8'))
        row=next(r for r in record['files'] if r['path']=='CIM2.exe')
        unknown=pe(64,b'unknown but internally consistent recovery executable')
        row.update(sha256=digest(unknown),size=len(unknown))
        (m.recovery_root/'objects'/row['sha256']).write_bytes(unknown)
        (snapshot/'record.json').write_text(json.dumps(record),encoding='utf-8');before=f.state()
        with self.assertRaises(NativeRuntimeError):m.prepare_restore(snapshot)
        self.assertEqual(f.state(),before)


if __name__=='__main__':unittest.main()
