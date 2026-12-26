"""Run the recovery policy and atomic adoption checks in both Windows CLRs."""
from pathlib import Path
import hashlib
import json
import os
import subprocess
import sys

ROOT = Path(__file__).resolve().parents[1]
CHECKS = 69
sys.path.insert(0, str(ROOT / 'tools'))
from build_provenance import begin, finish
MANAGED = Path(os.environ.get('CIM2_TEST_MANAGED',
    'D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed'))


def main():
    from simulation_vehicle_recovery_blob import SOURCE_SHA256
    sources = [ROOT/'src/runtime/VehicleRecoveryContracts.cs',
               ROOT/'src/runtime/SimulationVehicleRecovery.cs',
               ROOT/'src/simulation_vehicle_recovery_harness.cs']
    hashes = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in sources}
    assert all(SOURCE_SHA256[name] == hashes[name] for name in SOURCE_SHA256), 'Rebuild the recovery blob after editing its source'
    out, record = begin(ROOT, "vehicle-recovery-clr")
    runs = []
    artifacts = []
    for platform in ('x86', 'x64'):
        exe = out / ('Recovery-' + platform + '.exe')
        args = ['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe',
                '/nologo', '/noconfig', '/nostdlib', '/optimize+', '/target:exe',
                '/platform:' + platform, '/out:' + str(exe),
                '/reference:' + str(MANAGED/'mscorlib.dll'), *map(str, sources)]
        built = subprocess.run(args, capture_output=True, timeout=30)
        compile_log = out / (platform + '-compile.log')
        compile_log.write_bytes(built.stdout + built.stderr)
        assert built.returncode == 0, built.stdout.decode('mbcs', errors='replace')
        config = exe.with_suffix('.exe.config')
        config.write_text(
            '<configuration><startup useLegacyV2RuntimeActivationPolicy="true">'
            '<supportedRuntime version="v4.0"/></startup></configuration>', encoding='utf-8')
        result = subprocess.run([str(exe)], capture_output=True, timeout=20)
        run_log = out / (platform + '-run.log')
        run_log.write_bytes(result.stdout + result.stderr)
        artifacts.extend((exe, config, compile_log, run_log))
        assert result.returncode == 0 and f'PASS recovery CLR checks={CHECKS}'.encode('ascii') in result.stdout, result.stdout.decode('utf-8', errors='replace')
        runs.append({'platform': platform, 'exit_code': result.returncode, 'checks': CHECKS,
                     'exe_sha256': hashlib.sha256(exe.read_bytes()).hexdigest()})
    report = out / 'result.json'
    report.write_text(json.dumps({'ok': True,
        'scope': 'Policy and owner-adoption CLR checks using controllable queue completion; no gameplay measurement',
        'sources': hashes, 'runs': runs}, indent=2), encoding='utf-8')
    finish(out, record, [*artifacts, report])
    print(f'PASS vehicle recovery: {CHECKS} policy and adoption checks each in x86 and x64 CLR')


if __name__ == '__main__':
    main()
