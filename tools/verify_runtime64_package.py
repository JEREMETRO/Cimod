"""Check the actual frozen payload and Windows manifest, without starting it."""
from pathlib import Path
import argparse
import ast
import hashlib
import json
import xml.etree.ElementTree as ET

from PyInstaller.archive.readers import CArchiveReader
import pefile

ROOT = Path(__file__).resolve().parents[1]


def verify(executable):
    executable = Path(executable).resolve()
    archive = CArchiveReader(str(executable))
    names = {name.replace('\\', '/'): name for name in archive.toc}
    def extract(relative):
        if relative not in names:
            raise ValueError('Missing frozen runtime file: ' + relative)
        return archive.extract(names[relative])
    contract = ast.parse((ROOT / 'src/runtime64_contract.py').read_text(encoding='utf-8'))
    pinned = ast.literal_eval(next(node.value for node in contract.body
        if isinstance(node, ast.Assign) and node.targets[0].id == 'MANIFEST_SHA256'))
    manifest_data = extract('data/runtime64/manifest.json')
    if hashlib.sha256(manifest_data).hexdigest() != pinned:
        raise ValueError('Frozen runtime manifest differs from product contract')
    files = []
    for row in json.loads(manifest_data)['files']:
        if row['action'] != 'write':
            continue
        data = extract('data/runtime64/files/' + row['path'])
        if len(data) != row['size'] or hashlib.sha256(data).hexdigest() != row['sha256']:
            raise ValueError('Frozen runtime bytes differ: ' + row['path'])
        files.append(row['path'])
    pe = pefile.PE(str(executable))
    try:
        resource = next(item for item in pe.DIRECTORY_ENTRY_RESOURCE.entries if item.id == 24)
        entry = resource.directory.entries[0].directory.entries[0].data.struct
        manifest = ET.fromstring(pe.get_data(entry.OffsetToData, entry.Size))
        ns = '{http://schemas.microsoft.com/SMI/2016/WindowsSettings}'
        if manifest.find('.//' + ns + 'longPathAware').text != 'true':
            raise ValueError('Frozen executable lacks long path support')
        if manifest.find('.//' + ns + 'dpiAwareness').text != 'PerMonitorV2':
            raise ValueError('Frozen executable lost DPI awareness')
    finally:
        pe.close()
    return dict(ok=True, executable=str(executable),
        executable_sha256=hashlib.sha256(executable.read_bytes()).hexdigest(),
        manifest_sha256=pinned, verified_files=files,
        long_path_aware=True, dpi_awareness='PerMonitorV2')


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('executable', type=Path)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    destination = args.output.resolve()
    if not destination.is_relative_to(ROOT / 'jobs'):
        parser.error('Evidence output must stay under workspace jobs')
    result = verify(args.executable)
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text(json.dumps(result, indent=2), encoding='utf-8')
    print('Verified frozen runtime files:', len(result['verified_files']))
    print('Executable SHA256:', result['executable_sha256'])
