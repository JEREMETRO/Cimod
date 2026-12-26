"""Reproduce the private, signed 0.2.9.3 patch installers from the reviewed source release.

Only package-local imports are rewritten. The UI, settings, transactions, manifests,
service fields, managed assembly editor and recovery code stay shared.
"""
import argparse
import hashlib
from pathlib import Path
import re
import zipfile

PIN = '447a7b1581825a0d0e906ec2a813cec4f2caf6cca4fd1615c5a34d2e4f0d54d4'
PARTS = """
application/simulation_context
arrival_async_patch
arrival_patch
arrival_runtime_blob
bus_hook_signatures
bus_native_routing
bus_native_spawning
bus_runtime_blob
bus_timetable_patch
classic_bridge
classic_bus
classic_quality
classic_quantum
classic_range
multiplayer_sync_patch
runtime_import
simulation_optimization
simulation_optimization_blob
simulation_optimization_editor
simulation_optimization_core
simulation_path_liveness
simulation_vehicle_recovery
simulation_vehicle_recovery_blob
stage_runtime_blob
stage_transit_patch
stage_legacy_reader
stage_v2_reader
transit_install
autosave_editor
autosave_patch
""".split()
NAMES = {path.split('/')[-1] for path in PARTS}


def source(archive, path):
    body = archive.read('src/' + path + '.py').decode('utf-8-sig')

    def qualify(match):
        head, name = match.groups()
        if name == 'assembly_editor' and path == 'application/simulation_context':
            name = 'classic293.editor'
        elif name == 'cim2_modifier' and path == 'transit_install':
            name = 'model_settings'
        elif name in NAMES:
            name = 'classic293.' + name
        return head + name

    body = re.sub(r'(?m)^([ \t]*(?:from|import) )([a-zA-Z_]\w*)\b', qualify, body)
    return '\n'.join(line.rstrip() for line in body.splitlines()).strip() + '\n'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('archive', type=Path)
    parser.add_argument('--verify', action='store_true')
    options = parser.parse_args()
    target = Path(__file__).resolve().parents[1] / 'src/classic293'
    if hashlib.sha256(options.archive.read_bytes()).hexdigest() != PIN:
        raise ValueError('Require the exact signed-off Cimod 0.2.9.3 release sources')
    with zipfile.ZipFile(options.archive) as archive:
        for path in PARTS:
            dest = target / (path.split('/')[-1] + '.py')
            data = source(archive, path).encode('utf-8')
            if options.verify:
                if dest.read_bytes() != data:
                    raise ValueError('Different from pinned routing installer: ' + str(dest))
            else:
                with dest.open('xb') as handle:
                    handle.write(data)


if __name__ == '__main__':
    main()
