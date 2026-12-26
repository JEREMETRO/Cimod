"""Require committed inputs and retain immutable, commit-labelled build artifacts."""
from pathlib import Path
import hashlib
import json
import subprocess
import time


def begin(root, stage, output=None):
    root = Path(root)
    status = subprocess.check_output(
        ['git', 'status', '--porcelain', '--untracked-files=normal'], cwd=root, text=True)
    if status.strip():
        raise RuntimeError('Commit source, documentation and tests before building:\n' + status)
    commit = subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=root, text=True).strip()
    version = (root / 'VERSION').read_text(encoding='utf-8-sig').strip()
    if output is None:
        import os
        output = os.environ.get('CIMOD_COMMITTED_BUILDS')
    folder = (Path(output) if output else root / 'jobs' / 'committed-builds') / commit / (stage + '-' + time.strftime('%Y%m%d-%H%M%S'))
    folder.mkdir(parents=True, exist_ok=False)
    record = {'commit': commit, 'application_version': version, 'stage': stage,
              'status': 'started', 'artifacts': []}
    (folder / 'build.json').write_text(json.dumps(record, indent=2), encoding='utf-8')
    return folder, record


def finish(folder, record, artifacts):
    import shutil
    for artifact in artifacts:
        path = Path(artifact)
        destination = folder / path.name
        if path.resolve() != destination.resolve():
            shutil.copyfile(path, destination)
        record['artifacts'].append({'file': destination.name,
                                   'sha256': hashlib.sha256(destination.read_bytes()).hexdigest()})
    record['status'] = 'built'
    (folder / 'build.json').write_text(json.dumps(record, indent=2), encoding='utf-8')
    print(json.dumps(record, indent=2))
