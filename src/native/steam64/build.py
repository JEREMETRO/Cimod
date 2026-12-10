"""Build the original CIM2 managed Steam ABI for Windows x64 using pinned SDK 1.25.

Requires an external, lawfully obtained SDK; never downloads or initializes Steam.
The output directory must be new/empty so stale objects cannot enter the release.
"""
from pathlib import Path
import argparse
import hashlib
import json
import os
import shutil
import struct
import subprocess


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def inspect_pe(path):
    data = path.read_bytes()
    def unpack(fmt, at):
        return struct.unpack_from(fmt, data, at)
    if data[:2] != b'MZ':
        raise ValueError('Not a PE image')
    pe = unpack('<I', 0x3c)[0]
    if data[pe:pe + 4] != b'PE\0\0':
        raise ValueError('Invalid PE signature')
    machine, count = unpack('<HH', pe + 4)
    optsize = unpack('<H', pe + 20)[0]
    opt = pe + 24
    if unpack('<H', opt)[0] != 0x20b:
        raise ValueError('Expected PE32+ image')
    sections = []
    for i in range(count):
        at = opt + optsize + 40 * i
        size, rva, rawsize, raw = unpack('<IIII', at + 8)
        sections.append((rva, max(size, rawsize), raw, rawsize))
    def offset(rva):
        for start, size, raw, rawsize in sections:
            if start <= rva < start + size and rva - start < rawsize:
                return raw + rva - start
        raise ValueError('RVA outside file sections')
    def string(rva):
        at = offset(rva)
        return data[at:data.index(b'\0', at)].decode('ascii')
    export_rva = unpack('<I', opt + 112)[0]
    exports = []
    if export_rva:
        at = offset(export_rva)
        names_count = unpack('<I', at + 24)[0]
        names_at = offset(unpack('<I', at + 32)[0])
        exports = [string(unpack('<I', names_at + i * 4)[0]) for i in range(names_count)]
    import_rva = unpack('<I', opt + 120)[0]
    imports = []
    if import_rva:
        at = offset(import_rva)
        while any(unpack('<IIIII', at)):
            imports.append(string(unpack('<I', at + 12)[0]))
            at += 20
    return {'machine': hex(machine), 'exports': sorted(exports), 'imports': sorted(imports)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--sdk-root', required=True, type=Path)
    parser.add_argument('--zig', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path)
    args = parser.parse_args()
    source = Path(__file__).resolve().parent
    sdk, zig, output = args.sdk_root.resolve(), args.zig.resolve(), args.output.resolve()
    if output.exists() and any(output.iterdir()):
        parser.error('Output directory must be empty; stale builds are not reused')
    manifest = json.loads((source / 'sdk-manifest.json').read_text())
    for entry in manifest['files']:
        path = sdk / entry['path']
        if not path.is_file() or sha256(path) != entry['sha256']:
            raise RuntimeError('Missing or unverified SDK input: ' + entry['path'])
    output.mkdir(parents=True, exist_ok=True)
    work = output / 'build'
    for name in ['obj', 'logs', 'tmp', 'zig-global', 'zig-local']:
        (work / name).mkdir(parents=True)
    env = dict(os.environ, TEMP=str(work / 'tmp'), TMP=str(work / 'tmp'),
               ZIG_GLOBAL_CACHE_DIR=str(work / 'zig-global'),
               ZIG_LOCAL_CACHE_DIR=str(work / 'zig-local'))
    commands = []
    def run(name, command):
        command = [str(x) for x in command]
        commands.append(command)
        result = subprocess.run(command, capture_output=True, text=True, env=env, timeout=180)
        (work / 'logs' / (name + '.log')).write_text(result.stdout + result.stderr)
        if result.returncode:
            raise RuntimeError(name + ' failed; see ' + str(work / 'logs' / (name + '.log')))
        print(name + ': passed', flush=True)
        return result.stdout
    version = run('compiler-version', [zig, 'version']).strip()
    if version != '0.15.2':
        raise RuntimeError('This build recipe is validated with Zig 0.15.2 only')
    crt = work / 'msvcrt.lib'
    run('crt-imports', [zig, 'dlltool', '-m', 'i386:x86-64', '-d', source / 'crt/msvcrt.def', '-l', crt])
    flags = [zig, 'cc', '-target', 'x86_64-windows-msvc', '-nostdlib', '-nostdinc', '-x', 'c++',
             '-fno-exceptions', '-fno-rtti', '-fno-threadsafe-statics', '-fno-stack-protector',
             '-DWIN32', '-D_WIN64', '-DVERSION_SAFE_STEAM_API_INTERFACES', '-DSTEAMAPIWRAP_FULL',
             '-DNDEBUG', '-O2', '-I' + str(source / 'crt'), '-I' + str(sdk / 'public/steam'),
             '-I' + str(source / 'bridge')]
    objects = []
    for path in sorted((source / 'bridge').glob('*.cpp')):
        obj = work / 'obj' / (path.stem + '.obj')
        run(path.stem, flags + ['-c', path, '-o', obj])
        objects.append(obj)
    dll = output / 'SteamworksNative.dll'
    run('link-release', [zig, 'cc', '-target', 'x86_64-windows-msvc', '-nostdlib', '-shared',
                        '-Wl,--entry,DllMain', *objects,
                        sdk / 'redistributable_bin/win64/steam_api64.lib', crt, '-o', dll])
    pe = inspect_pe(dll)
    contract = json.loads((source / 'contract.json').read_text())
    if pe['machine'] != '0x8664' or pe['exports'] != sorted(contract['exports']):
        raise RuntimeError('Release architecture/exports do not exactly match the original contract')
    if {x.lower() for x in pe['imports']} != {'msvcrt.dll', 'steam_api64.dll'}:
        raise RuntimeError('Unexpected release imports: ' + repr(pe['imports']))
    # Exercise exactly the same converters compiled into the release. This process
    # links only Windows CRT, never Steam, and compares every output payload byte.
    obj = work / 'payload-probe.obj'
    exe = work / 'payload-probe.exe'
    run('compile-payload-fixtures', flags + ['-c', source / 'tests/payload-probe.cpp', '-o', obj])
    run('link-payload-fixtures', [zig, 'cc', '-target', 'x86_64-windows-msvc', '-nostdlib',
                               '-Wl,--entry,mainCRTStartup', '-Wl,--subsystem,console', obj, crt, '-o', exe])
    if {x.lower() for x in inspect_pe(exe)['imports']} != {'msvcrt.dll'}:
        raise RuntimeError('Offline fixtures must import only msvcrt.dll')
    actual = dict(line.split('\t') for line in run('payload-fixtures', [exe]).splitlines())
    expected = json.loads((source / 'tests/payload-probe-expected.json').read_text())
    if actual != expected:
        raise RuntimeError('Legacy callback payload fixture mismatch')
    shutil.copyfile(sdk / 'redistributable_bin/win64/steam_api64.dll', output / 'steam_api64.dll')
    sources = {str(p.relative_to(source)).replace('\\', '/'): sha256(p)
               for p in sorted(source.rglob('*')) if p.is_file() and '__pycache__' not in p.parts}
    artifacts = {name: {'path': str(output / name), 'sha256': sha256(output / name)}
                 for name in ['SteamworksNative.dll', 'steam_api64.dll']}
    result = {'compiler': {'path': str(zig), 'version': version, 'sha256': sha256(zig)},
              'sdk_root': str(sdk), 'sdk_commit': manifest['source_commit'],
              'sdk_manifest_sha256': sha256(source / 'sdk-manifest.json'),
              'source_sha256': sources, 'commands': commands, 'artifacts': artifacts,
              'release_pe': pe, 'payload_fixture_count': len(expected),
              'payload_fixtures_passed': True, 'steam_initialized_by_build': False,
              'real_game_verified': False, 'two_account_multiplayer_verified': False}
    (output / 'build-manifest.json').write_text(json.dumps(result, indent=2) + '\n')
    print(json.dumps({'artifacts': artifacts, 'exports': len(pe['exports']), 'fixtures': len(expected)}, indent=2))


if __name__ == '__main__':
    main()
