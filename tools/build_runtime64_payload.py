"""Build a local64-bit payload from explicit original/runtime bridge inputs."""
from pathlib import Path
import argparse,hashlib,json,shutil,sys
import pefile
from restore_cim2_icons import ICON_TYPES,resource_spans,restore_icon_bytes

ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'src'))
from native.mono64_jit import patch
from native.audio_resampler import patch as patch_audio

PLAYER_SOURCE_SHA256='7236d5923b9be6fd4ee460971ce63ad04a6697d4c36e3fd79d9726ab4b1bd4a7'
# Reviewed x86 CIM2 icons, independent of executable-code patches. Game binary
# bytes remain local; only resource identities, sizes and hashes are committed.
GAME_ICON_SHA256='b1d97380e278a08264e6161bb0b5c69fa96ce1582cc896d9072af9ed4c93ab99'

def sha(data):return hashlib.sha256(data).hexdigest()

def icon_fingerprint(data):
    spans={key:value for key,value in resource_spans(data).items() if key[0] in ICON_TYPES}
    if not spans or any(not all(isinstance(part,int) for part in key) for key in spans):
        raise ValueError('Unsupported game icon resource identities')
    rows=[dict(key=list(key),size=size,sha256=sha(data[offset:offset+size]))
          for key,(offset,size) in sorted(spans.items())]
    return sha(json.dumps(rows,sort_keys=True).encode('utf-8'))

def build_player_executable(template,icon_source):
    if sha(template)!=PLAYER_SOURCE_SHA256:
        raise ValueError('Unity Player source hash mismatch')
    player=pefile.PE(data=template,fast_load=True)
    source=pefile.PE(data=icon_source,fast_load=True)
    try:
        if player.FILE_HEADER.Machine!=0x8664 or player.OPTIONAL_HEADER.Magic!=0x20b:
            raise ValueError('Unity Player must be a 64-bit executable')
        if source.FILE_HEADER.Machine!=0x14c or source.OPTIONAL_HEADER.Magic!=0x10b:
            raise ValueError('Icon source must be a trusted 32-bit CIM2 executable')
    finally:player.close();source.close()
    if icon_fingerprint(icon_source)!=GAME_ICON_SHA256:
        raise ValueError('Icon source does not contain the trusted game icon resources')
    result,record=restore_icon_bytes(icon_source,template)
    record['game_icon_fingerprint']=GAME_ICON_SHA256
    return result,record

def main():
    p=argparse.ArgumentParser()
    p.add_argument('--player',type=Path,required=True)
    p.add_argument('--icon-source',type=Path,required=True,help='Trusted 32-bit CIM2.exe supplying the original game icons')
    p.add_argument('--bridge',type=Path,required=True)
    p.add_argument('--steam-api64',type=Path,required=True)
    p.add_argument('--ticket64',type=Path)
    p.add_argument('--output',type=Path,default=ROOT/'data/runtime64')
    a=p.parse_args();source=a.player.resolve();output=a.output.resolve()
    if not output.is_relative_to(ROOT):raise ValueError('Payload output must remain in this workspace')
    template=(source/'player_win.exe').read_bytes()
    player_data,icon_record=build_player_executable(template,a.icon_source.read_bytes())
    icon_record['source_path']=str(a.icon_source.resolve())
    audio_before=sha(player_data)
    player_data=patch_audio(player_data)
    audio_record=dict(before_sha256=audio_before,after_sha256=sha(player_data),
                      recipe_sha256=sha((ROOT/'src/native/audio_resampler.py').read_bytes()))
    files={}
    for folder in ['Mono','Resources']:
        for f in sorted((source/'Data'/folder).rglob('*')):
            if f.is_file():files['CIM2_Data/'+folder+'/'+f.relative_to(source/'Data'/folder).as_posix()]=f
    files.update({'CIM2.exe':source/'player_win.exe','CIM2_Data/Managed/UnityEngine.dll':source/'Managed/UnityEngine.dll',
                  'CIM2_Data/Plugins/SteamworksNative.dll':a.bridge.resolve(),'steam_api64.dll':a.steam_api64.resolve()})
    if a.ticket64:files['CIM2_Data/Plugins/sdkencryptedappticket.dll']=a.ticket64.resolve()
    rows=[];inputs={}
    for relative,f in sorted(files.items()):
        original=template if relative=='CIM2.exe' else f.read_bytes();inputs[relative]=dict(path=str(f),sha256=sha(original))
        data=patch(original) if relative=='CIM2_Data/Mono/mono.dll' else original
        if relative=='CIM2.exe':data=player_data
        target=output/'files'/relative;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(data)
        rows.append(dict(path=relative,action='write',sha256=sha(data),size=len(data)))
    rows.append(dict(path='CIM2_Data/Plugins/steam_api.dll',action='remove'))
    manifest=dict(schema=1,files=rows)
    encoded=(json.dumps(manifest,ensure_ascii=False,indent=2,sort_keys=True)+'\n').encode('utf-8')
    (output/'manifest.json').write_bytes(encoded)
    identity=sha(encoded)
    (ROOT/'src/runtime64_contract.py').write_text('"""Generated64-bit payload identity; see local build provenance."""\nMANIFEST_SHA256 = '+repr(identity)+'\n',encoding='utf-8',newline='\n')
    record=dict(manifest_sha256=identity,inputs=inputs,mono_patch_source_sha256=sha((ROOT/'src/native/mono64_jit.py').read_bytes()))
    record['icon_restoration']=icon_record
    record['audio_resampler']=audio_record
    evidence=ROOT/'jobs/runtime64-build/runtime64-build.json';evidence.parent.mkdir(parents=True,exist_ok=True)
    evidence.write_text(json.dumps(record,indent=2),encoding='utf-8');print(json.dumps(dict(manifest_sha256=identity,files=len(rows),output=str(output)),indent=2))

if __name__=='__main__':main()
