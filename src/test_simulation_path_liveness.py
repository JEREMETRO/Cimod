"""Real generated max-line helpers must return without hanging a CLR worker."""
from pathlib import Path
import hashlib
import json
import os
import subprocess
import sys
import time

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'jobs/vehicle-stall-20261102/regression'
OUT.mkdir(parents=True, exist_ok=True)
MANAGED = Path(os.environ.get('CIM2_TEST_MANAGED', 'D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed'))
CSC = 'C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe'


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def compile_harness(platform):
    exe = OUT / ('PathLiveness-' + platform + '.exe')
    subprocess.run([CSC, '/nologo', '/target:exe', '/platform:' + platform,
                    '/out:' + str(exe), str(ROOT / 'src/simulation_path_liveness_harness.cs')], check=True)
    return exe


def execute(exe, assembly, helper, case):
    started = time.monotonic()
    result = subprocess.run([str(exe), str(assembly), str(MANAGED), helper, case],
                            capture_output=True, text=True, timeout=20, encoding='utf-8', errors='replace')
    record = dict(executable=exe.name, assembly=assembly.name, dll_sha256=digest(assembly),
                  helper=helper, case=case, exit_code=result.returncode,
                  elapsed_seconds=time.monotonic() - started, stdout=result.stdout, stderr=result.stderr)
    print(result.stdout, end='', flush=True)
    return record


def legacy_red():
    # These immutable DLLs were generated before the fix from the actual
    # transit installer and simulation component; never synthesize a fake loop.
    optimized, shared = OUT / 'old-optimized.dll', OUT / 'old-shared.dll'
    assert optimized.is_file() and shared.is_file(), 'Capture original generated DLLs before running --legacy-red'
    exe = compile_harness('x64')
    records = []
    for helper in ('CIM2_PathWithinMaxLines', 'CIM2_PathWithinMaxLinesP0', 'CIM2_PathWithinMaxLinesP1'):
        for case in ('cycle2', 'cycle3'):
            records.append(execute(exe, optimized, helper, case))
    records.append(execute(exe, optimized, 'CIM2_PathWithinMaxLines', 'native-terminal-cycle3'))
    records.append(execute(exe, shared, 'CIM2_PathWithinMaxLines', 'cycle3'))
    valid = all(r['exit_code'] == 1 and 'WATCHDOG_TIMEOUT' in r['stdout'] for r in records)
    (OUT / 'legacy-red.json').write_text(json.dumps(dict(expected_failure_observed=valid, results=records), indent=2), encoding='utf-8')
    assert valid, 'A legacy child failed for something other than the bounded liveness assertion'
    print('EXPECTED RED: all eight actual legacy CLR helpers exceeded the bounded Join', flush=True)


def current():
    import clr
    clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from Mono.Cecil import AssemblyDefinition
    from transit_install import install_transit_guards
    import simulation_optimization as component

    assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
    target = OUT / 'current-optimized.dll'
    try:
        install_transit_guards(assembly.MainModule, 2, True, 180, 45)
        helper = component._method(component._types(assembly.MainModule)['PathManager/PathFindAction'], 'CIM2_PathWithinMaxLines')
        original_digest = component.method_digest(helper)
        assert component.install(assembly.MainModule)
        assembly.Write(str(target))
    finally:
        assembly.Dispose()
    serialized = AssemblyDefinition.ReadAssembly(str(target))
    try:
        assert component.inspect(serialized.MainModule)
        assert component.remove(serialized.MainModule)
        helper = component._method(component._types(serialized.MainModule)['PathManager/PathFindAction'], 'CIM2_PathWithinMaxLines')
        restored_digest = component.method_digest(helper)
        assert restored_digest == original_digest, 'Removing optimization must restore exact original shared helper'
    finally:
        serialized.Dispose()
    records = []
    for platform in ('x86', 'x64'):
        records.append(execute(compile_harness(platform), target, 'CIM2_PathWithinMaxLines', 'all'))
    ok = all(record['exit_code'] == 0 for record in records)
    report = dict(ok=ok, scope='Generated shared line-limit helper CLR liveness and line-count semantics; no native game launch',
                  dll_sha256=digest(target), original_shared_digest=original_digest,
                  removed_shared_digest=restored_digest, results=records,
                  source_sha256={name: digest(ROOT / 'src' / name) for name in
                                 ('simulation_optimization.py', 'simulation_path_liveness.py', 'simulation_path_liveness_harness.cs')})
    (OUT / 'current-result.json').write_text(json.dumps(report, indent=2), encoding='utf-8')
    assert ok, 'Generated helper liveness regression failed; see current-result.json'
    print('PASS generated shared path liveness, exact uninstall digest and x86/x64 CLR', flush=True)


if __name__ == '__main__':
    legacy_red() if '--legacy-red' in sys.argv else current()
