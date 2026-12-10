"""Bind package content and real EXE verification to a committed source tree."""
from pathlib import Path
import hashlib
import json
import subprocess
import sys
from validation_manifest import require_successful_validation

ROOT = Path(__file__).resolve().parents[1]
EXE_NAME = 'Cimod.exe'
FILES = {EXE_NAME, 'README.md', 'VERSION.json'}
LEGACY_FILES = {'CIM2_Modifier.exe', 'README.md', 'VERSION.json'}

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))

def source_state():
    state = subprocess.check_output(['git', 'status', '--porcelain'], cwd=ROOT).decode().strip()
    if state:
        raise ValueError('Commit all source changes before building or publishing')
    return subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=ROOT).decode().strip()

def package(path, allow_legacy=False):
    contents = {p.name for p in path.iterdir()}
    expected = LEGACY_FILES if allow_legacy and contents == LEGACY_FILES else FILES
    if contents != expected:
        raise ValueError('Package must contain exactly EXE, README.md and VERSION.json')
    record = read(path / 'VERSION.json')
    for name, value in record['sha256'].items():
        if name not in expected - {'VERSION.json'} or digest(path / name) != value:
            raise ValueError('Package hash mismatch')
    if set(record['sha256']) != expected - {'VERSION.json'}:
        raise ValueError('Incomplete package hashes')
    return record

def prepare(candidate):
    commit = source_state()
    version = (ROOT / 'VERSION').read_text().strip()
    results = read(ROOT / 'jobs/validation/results.json')
    require_successful_validation(results)
    smoke = read(ROOT / f'jobs/test_workspace/packaged-{version}/packaged_smoke_result.json')
    if smoke.get('ok') is not True or smoke.get('patch_version') != 12:
        raise ValueError('Packaged CLR verification failed')
    if Path(smoke['backup_root']).resolve() != (ROOT / 'jobs/backups').resolve():
        raise ValueError('Packaged backup path must be outside package')
    arrival = read(ROOT / f'jobs/test_workspace/packaged-{version}/arrival_runtime_result.json')
    if arrival.get('ok') is not True or arrival.get('dll_sha256', '').upper() != smoke.get('modified_sha256', '').upper():
        raise ValueError('Actual EXE-produced arrival runtime was not verified')
    if arrival.get('prefilter_verified') is not True or arrival.get('async_verified') is not True:
        raise ValueError('Missing actual EXE prefilter regression')
    midnight = arrival.get('midnight_cases', [])
    if len(midnight) != 10 or midnight[-1].get('checks') != 186:
        raise ValueError('Missing actual EXE midnight search regression')
    independent = read(ROOT / f'jobs/test_workspace/packaged-{version}/independent_transit_result.json')
    if independent.get('ok') is not True or independent.get('dll_sha256', '').upper() != smoke.get('independent_transit_sha256', '').upper():
        raise ValueError('Actual EXE-produced independent transit patch was not verified')
    p = candidate / 'package'
    record = {'version': version, 'patch_version': 12, 'source_commit': commit,
              'sha256': {n: digest(p / n) for n in FILES - {'VERSION.json'}}}
    (p / 'VERSION.json').write_text(json.dumps(record, indent=2) + '\n', encoding='utf-8')
    evidence = {'source_commit': commit, 'exe_sha256': record['sha256'][EXE_NAME],
                'results': results, 'packaged_smoke': smoke, 'arrival_runtime': arrival, 'independent_transit': independent,
                'limitations': 'In-game evidence required before publication; multiplayer not tested.'}
    (candidate / 'validation.json').write_text(json.dumps(evidence, indent=2) + '\n', encoding='utf-8')
    verify(candidate)

def verify(candidate, require_game=False):
    record = package(candidate / 'package')
    evidence = read(candidate / 'validation.json')
    if record['source_commit'] != source_state() or record['version'] != (ROOT / 'VERSION').read_text().strip():
        raise ValueError('Candidate source/version does not match current HEAD')
    if evidence['source_commit'] != record['source_commit'] or evidence['exe_sha256'] != record['sha256'][EXE_NAME]:
        raise ValueError('Validation does not describe this package')
    if (evidence.get('arrival_runtime', {}).get('ok') is not True or
            evidence['arrival_runtime'].get('dll_sha256', '').upper() != evidence['packaged_smoke'].get('modified_sha256', '').upper()):
        raise ValueError('Missing EXE-produced arrival runtime evidence')
    if (evidence.get('independent_transit', {}).get('ok') is not True or
            evidence['independent_transit'].get('dll_sha256', '').upper() != evidence['packaged_smoke'].get('independent_transit_sha256', '').upper()):
        raise ValueError('Missing EXE-produced independent transit evidence')
    require_successful_validation(evidence['results'])
    if evidence['packaged_smoke'].get('ok') is not True:
        raise ValueError('Incomplete validation')
    if require_game:
        nonblocking = evidence.get('nonblocking_runtime', {})
        parity = nonblocking.get('od_parity', {})
        packaged = nonblocking.get('packaged', {})
        acceptance = nonblocking.get('performance_acceptance', {})
        if (acceptance.get('user_accepted') is not True or acceptance.get('lifetime_minutes') != 10
                or acceptance.get('default_strength') != 256 or acceptance.get('maximum_strength') != 4096
                or acceptance.get('original_performance_gate_passed') is not False):
            raise ValueError('v12 requires explicit accepted performance limitations and fixed settings')
        if parity.get('ok') is not True or any(parity.get('scenarios', {}).get(t, {}).get('retained') != n
                                             for t, n in (('03:00', 172), ('23:30', 206), ('05:30', 185))):
            raise ValueError('Individual historical successful ODs were not preserved')
        if (packaged.get('ok') is not True or packaged.get('render_frames', 0) <= 0 or
                packaged.get('save_reload') is not True or packaged.get('cross_midnight') is not True or
                packaged.get('dll_sha256', '').upper() != evidence['packaged_smoke'].get('game_runtime_sha256', '').upper()):
            raise ValueError('Final EXE-generated DLL needs rendered midnight and save/reload verification')
        runs = packaged.get('runs', {})
        if parity.get('instrumentation', {}).get('source_sha256', '').upper() != packaged['dll_sha256'].upper():
            raise ValueError('OD comparison does not describe the final game DLL')
        for mode in ('midnight', 'load', 'save', 'reload'):
            run = runs.get(mode, {})
            if (run.get('ok') is not True or run.get('routing_il_unchanged') is not True
                    or run.get('source_sha256', '').upper() != packaged['dll_sha256'].upper()
                    or run.get('render_frames', 0) <= 0):
                raise ValueError('Missing final DLL rendered run: ' + mode)
        for mode, run in runs.items():
            if mode not in ('midnight', 'load', 'save', 'reload', 'sequential') or not run.get('files'):
                raise ValueError('Invalid game evidence bundle')
            for name, sha in run['files'].items():
                if Path(name).name != name or digest(candidate / 'evidence' / mode / name) != sha:
                    raise ValueError('Game evidence file hash mismatch')

if __name__ == '__main__':
    mode, path = sys.argv[1], Path(sys.argv[2]).resolve()
    if mode == 'verify': verify(path, require_game=True)
    elif mode == 'previous-package': package(path, allow_legacy=True)
    else: {'prepare': prepare, 'package': package}[mode](path)
    print(mode, 'verified:', path)
