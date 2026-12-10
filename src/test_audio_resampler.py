"""Native x86/x64 execution of the captured FMOD quotient failure."""
from pathlib import Path
import hashlib
import os
import subprocess
import sys
import unittest
from tempfile import TemporaryDirectory
from unittest.mock import patch as mock_patch

ROOT=Path(__file__).resolve().parents[1]
ORIGINAL='--original' in sys.argv
if ORIGINAL:sys.argv.remove('--original')
OUT=ROOT/'jobs/audio-resampler-tests'
CSC=Path(os.environ.get('WINDIR','C:/Windows'))/'Microsoft.NET/Framework/v4.0.30319/csc.exe'

def digest(data):return hashlib.sha256(data).hexdigest()

class AudioResamplerTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        OUT.mkdir(parents=True,exist_ok=True)
        cls.players={32:(ROOT/'data/fixtures/original-CIM2.exe').read_bytes(),64:(ROOT/'data/fixtures/unity64-player.exe').read_bytes()}
        cls.executables={}
        for bits in [32,64]:
            executable=OUT/f'compare{bits}.exe'
            result=subprocess.run([str(CSC),'/nologo','/platform:'+('x86' if bits==32 else 'x64'),'/out:'+str(executable),str(ROOT/'src/native_audio_harness.cs')],capture_output=True,text=True)
            assert result.returncode==0,result.stdout+result.stderr
            cls.executables[bits]=executable

    def observed(self,bits,data=None):
        supplied=data is not None
        if not supplied:data=self.players[bits]
        if not ORIGINAL and not supplied:
            from native.audio_resampler import patch
            data=patch(data)
        player=OUT/f'player{bits}.exe';player.write_bytes(data)
        result=subprocess.run([str(self.executables[bits]),str(player)],capture_output=True,text=True,timeout=20)
        self.assertEqual(result.returncode,0,result.stdout+result.stderr)
        return [tuple(map(int,row.split(','))) for row in result.stdout.splitlines()]

    def test_captured_high_quotient_consumes_output_on_both_native_architectures(self):
        for bits in [32,64]:
            with self.subTest(bits=bits):self.assertEqual(self.observed(bits)[7],(7,2048,0))

    def test_full_width_overflow_and_ordinary_boundary_results(self):
        expected=[(0,0,2),(1,1,2),(2,2048,2),(3,2048,0),(4,2048,0),(5,2048,0),(6,2048,0),(7,2048,0),(8,2048,0),(9,1,2),(10,1,3),
                  (11,0,2),(12,0,0),(13,1,2),(14,1,0),(15,4294967295,2),(16,4294967295,0),(17,2048,0),(18,2048,0)]
        for bits in [32,64]:
            with self.subTest(bits=bits):self.assertEqual(self.observed(bits),expected)

    @unittest.skipIf(ORIGINAL,'original native behavior characterization')
    def test_exact_inverse_idempotence_and_unknown_player_rejection(self):
        from native.audio_resampler import patch,unpatch,is_patched
        for bits,original in self.players.items():
            with self.subTest(bits=bits):
                fixed=patch(original);self.assertNotEqual(fixed,original)
                self.assertEqual(len(fixed),len(original));self.assertEqual(patch(fixed),fixed)
                self.assertTrue(is_patched(fixed));self.assertFalse(is_patched(original))
                self.assertEqual(unpatch(fixed),original);self.assertEqual(unpatch(original),original)
                tampered=bytearray(original);tampered[-16]^=1
                with self.assertRaises(ValueError):patch(bytes(tampered))
                with self.assertRaises(ValueError):unpatch(bytes(tampered))
                damaged=bytearray(fixed);damaged[-16]^=1
                with self.assertRaises(ValueError):patch(bytes(damaged))
                with self.assertRaises(ValueError):is_patched(bytes(damaged))

    @unittest.skipIf(ORIGINAL,'original native behavior characterization')
    def test_real_player_generator_outputs_repaired_native_comparison(self):
        sys.path.insert(0,str(ROOT/'tools'))
        import build_runtime64_payload as builder
        with TemporaryDirectory(dir=OUT) as folder:
            work=Path(folder);player=work/'player';output=work/'data/runtime64'
            (player/'Data/Mono').mkdir(parents=True);(player/'Managed').mkdir()
            (player/'player_win.exe').write_bytes(self.players[64])
            (player/'Data/Mono/mono.dll').write_bytes(b'separate mono recipe')
            (player/'Managed/UnityEngine.dll').write_bytes(b'separate engine payload')
            icon=work/'game32.exe';icon.write_bytes(self.players[32])
            bridge=work/'bridge.dll';bridge.write_bytes(b'separate native bridge')
            (work/'src/native').mkdir(parents=True)
            (work/'src/native/mono64_jit.py').write_bytes(b'mono provenance')
            (work/'src/native/audio_resampler.py').write_bytes((ROOT/'src/native/audio_resampler.py').read_bytes())
            # Mono/Steam recipes are outside this failure. Player/icon inputs
            # and the audio repair/build pipeline execute without replacements.
            args=['builder','--player',str(player),'--icon-source',str(icon),'--bridge',str(bridge),'--steam-api64',str(bridge),'--output',str(output)]
            with mock_patch.object(builder,'ROOT',work),mock_patch.object(builder,'patch',return_value=b'separate mono result'),mock_patch.object(sys,'argv',args):builder.main()
            built=(output/'files/CIM2.exe').read_bytes()
            self.assertEqual(self.observed(64,built)[7],(7,2048,0))

if __name__=='__main__':unittest.main()
