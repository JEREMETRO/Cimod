"""Bind the actual packaged runtime files to the reviewed native contracts."""
from pathlib import Path
import hashlib,json,sys,unittest
import pefile
from runtime64_contract import MANIFEST_SHA256
from native.audio_resampler import is_patched,unpatch

ROOT=Path(__file__).resolve().parents[1]
PAYLOAD=ROOT/'data/runtime64'
sys.path.insert(0,str(ROOT/'tools'))
from build_runtime64_payload import GAME_ICON_SHA256,icon_fingerprint
from restore_cim2_icons import ICON_TYPES,resource_spans

class RuntimePayloadTests(unittest.TestCase):
 def test_payload_retains_cim2_icons_and_template_bytes_outside_audio_repair(self):
  data=(PAYLOAD/'files/CIM2.exe').read_bytes()
  self.assertEqual(icon_fingerprint(data),GAME_ICON_SHA256)
  masked=bytearray(unpatch(data))
  for key,(offset,size) in resource_spans(data).items():
   if key[0] in ICON_TYPES:masked[offset:offset+size]=bytes(size)
  self.assertEqual(hashlib.sha256(masked).hexdigest(),
                   'f3eb094bff7c7d71c22e2c4448522104643febe361743899c04846f51ef6a2aa')

 def test_exact_payload_hashes_architecture_and_original_bridge_exports(self):
  manifest=PAYLOAD/'manifest.json'
  self.assertEqual(hashlib.sha256(manifest.read_bytes()).hexdigest(),MANIFEST_SHA256)
  rows=json.loads(manifest.read_text(encoding='utf-8'))['files']
  self.assertTrue(is_patched((PAYLOAD/'files/CIM2.exe').read_bytes()))
  for row in rows:
   self.assertNotIn('Assembly-CSharp.dll',row['path'])
   self.assertNotIn('SteamworksManaged.dll',row['path'])
   if row['action']=='write':
    data=(PAYLOAD/'files'/row['path']).read_bytes()
    self.assertEqual(len(data),row['size'])
    self.assertEqual(hashlib.sha256(data).hexdigest(),row['sha256'])
  for name in ['CIM2.exe','CIM2_Data/Mono/mono.dll','CIM2_Data/Plugins/SteamworksNative.dll','steam_api64.dll','CIM2_Data/Plugins/sdkencryptedappticket.dll']:
   binary=pefile.PE(str(PAYLOAD/'files'/name));self.assertEqual(binary.FILE_HEADER.Machine,0x8664);binary.close()
  contract=json.loads((ROOT/'src/native/steam64/contract.json').read_text(encoding='utf-8'))
  bridge=pefile.PE(str(PAYLOAD/'files/CIM2_Data/Plugins/SteamworksNative.dll'))
  try:
   exports={e.name.decode('ascii') for e in bridge.DIRECTORY_ENTRY_EXPORT.symbols if e.name}
   self.assertEqual(exports,set(contract['exports']))
   self.assertEqual(len(exports),407)
  finally:bridge.close()
  mono=PAYLOAD/'files/CIM2_Data/Mono/mono.dll'
  self.assertEqual(hashlib.sha256(mono.read_bytes()).hexdigest(),contract['mono_sha256'])

if __name__=='__main__':unittest.main()
