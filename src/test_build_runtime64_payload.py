"""Future payload builds retain game icons without modifying Player code."""
from pathlib import Path
import json
import sys
import tempfile
import unittest
from unittest.mock import patch

from test_restore_cim2_icons import fixture

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'tools'))
import build_runtime64_payload as builder


class PlayerIconBuildTests(unittest.TestCase):
    def setUp(self):
        self.assertTrue(hasattr(builder, 'build_player_executable'), 'builder has no game-icon restoration step')
        self.source = fixture(b'cim-icon', b'cim-group')
        self.template = fixture(b'unityico', b'old-group', machine=0x8664)
        # Replace reviewed hashes with synthetic fixture identities. Validation,
        # PE parsing and byte replacement all use the real implementation.
        self.player_hash = patch.object(builder, 'PLAYER_SOURCE_SHA256', builder.sha(self.template))
        self.icon_hash = patch.object(builder, 'GAME_ICON_SHA256', builder.icon_fingerprint(self.source))
        self.player_hash.start();self.addCleanup(self.player_hash.stop)
        self.icon_hash.start();self.addCleanup(self.icon_hash.stop)

    def test_generated_x64_retains_game_icons_and_every_other_template_byte(self):
        result, record = builder.build_player_executable(self.template, self.source)
        self.assertEqual(result, fixture(b'cim-icon', b'cim-group', machine=0x8664))
        self.assertEqual(result[0x200:0x400], self.template[0x200:0x400])
        self.assertTrue(record['only_icon_resource_bytes_changed'])
        self.assertEqual(record['source_sha256'], builder.sha(self.source))
        self.assertEqual(record['before_sha256'], builder.sha(self.template))
        self.assertEqual(record['after_sha256'], builder.sha(result))

    def test_rejects_unity_template_as_icon_source(self):
        with self.assertRaisesRegex(ValueError, '32-bit'):
            builder.build_player_executable(self.template, self.template)

    def test_rejects_32bit_unity_icons_and_unknown_game_icons(self):
        with self.assertRaisesRegex(ValueError, 'trusted game icon'):
            builder.build_player_executable(self.template, fixture(b'unityico'))

    def test_rejects_modified_unity_player_input(self):
        changed = bytearray(self.template);changed[0x205] ^= 1
        with self.assertRaisesRegex(ValueError, 'Player.*hash'):
            builder.build_player_executable(bytes(changed), self.source)

    def test_builder_emits_restored_exe_then_binds_manifest_contract_and_provenance(self):
        temporary_root = ROOT / 'jobs/icon-build-tests'
        temporary_root.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=temporary_root) as directory:
            workspace = Path(directory)
            player, output = workspace / 'player', workspace / 'data/runtime64'
            (player / 'Data/Mono').mkdir(parents=True)
            (player / 'Managed').mkdir()
            (player / 'player_win.exe').write_bytes(self.template)
            (player / 'Data/Mono/mono.dll').write_bytes(b'original-mono')
            (player / 'Managed/UnityEngine.dll').write_bytes(b'engine')
            source, bridge, steam = [workspace / name for name in ('game32.exe', 'bridge.dll', 'steam.dll')]
            source.write_bytes(self.source);bridge.write_bytes(b'bridge');steam.write_bytes(b'steam')
            (workspace / 'src/native').mkdir(parents=True)
            (workspace / 'src/native/mono64_jit.py').write_bytes(b'mono patch source')
            (workspace / 'src/native/audio_resampler.py').write_bytes(b'audio patch source')
            args = ['build_runtime64_payload.py', '--player', str(player), '--icon-source', str(source),
                    '--bridge', str(bridge), '--steam-api64', str(steam), '--output', str(output)]
            # Mono patching has its own fixed-hash checks. Isolate that unrelated
            # component while exercising the real player/build/manifest pipeline.
            with patch.object(builder, 'ROOT', workspace), patch.object(sys, 'argv', args), \
                    patch.object(builder, 'patch', return_value=b'patched-mono'), \
                    patch.object(builder, 'patch_audio', side_effect=lambda data:data):
                builder.main()
            expected = fixture(b'cim-icon', b'cim-group', machine=0x8664)
            executable = (output / 'files/CIM2.exe').read_bytes()
            self.assertEqual(executable, expected)
            encoded = (output / 'manifest.json').read_bytes()
            row = next(row for row in json.loads(encoded)['files'] if row['path'] == 'CIM2.exe')
            self.assertEqual(row['sha256'], builder.sha(expected))
            self.assertEqual(row['size'], len(expected))
            contract = {}
            exec((workspace / 'src/runtime64_contract.py').read_text(), contract)
            self.assertEqual(contract['MANIFEST_SHA256'], builder.sha(encoded))
            provenance = json.loads((workspace / 'jobs/runtime64-build/runtime64-build.json').read_text())
            self.assertEqual(provenance['inputs']['CIM2.exe']['sha256'], builder.sha(self.template))
            self.assertEqual(provenance['icon_restoration']['after_sha256'], row['sha256'])
            self.assertTrue(provenance['icon_restoration']['pe_headers_code_and_other_resources_unchanged'])
            self.assertEqual((player / 'player_win.exe').read_bytes(), self.template)
            self.assertEqual(source.read_bytes(), self.source)


if __name__ == '__main__':
    unittest.main()
