"""Run the recovery policy and atomic adoption checks in both Windows CLRs."""
from pathlib import Path
import hashlib
import json
import os
import subprocess

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'jobs/vehicle-junction-stall-20261104/strategy-runtime-validation'
MANAGED = Path(os.environ.get('CIM2_TEST_MANAGED',
    'D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed'))


def main():
    from simulation_vehicle_recovery_blob import SOURCE_SHA256
    OUT.mkdir(parents=True, exist_ok=True)
    sources = [ROOT/'src/runtime/VehicleRecoveryContracts.cs',
               ROOT/'src/runtime/SimulationVehicleRecovery.cs',
               ROOT/'src/simulation_vehicle_recovery_harness.cs']
    hashes = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in sources}
    assert all(SOURCE_SHA256[name] == hashes[name] for name in SOURCE_SHA256), 'Rebuild the recovery blob after editing its source'
    runs = []
    for platform in ('x86', 'x64'):
        exe = OUT / ('Recovery-' + platform + '.exe')
        args = ['C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe',
                '/nologo', '/noconfig', '/nostdlib', '/optimize+', '/target:exe',
                '/platform:' + platform, '/out:' + str(exe),
                '/reference:' + str(MANAGED/'mscorlib.dll'), *map(str, sources)]
        built = subprocess.run(args, capture_output=True, timeout=30)
        (OUT/(platform+'-compile.log')).write_bytes(built.stdout+built.stderr)
        assert built.returncode == 0, built.stdout.decode('mbcs', errors='replace')
        exe.with_suffix('.exe.config').write_text(
            '<configuration><startup useLegacyV2RuntimeActivationPolicy="true">'
            '<supportedRuntime version="v4.0"/></startup></configuration>', encoding='utf-8')
        result = subprocess.run([str(exe)], capture_output=True, timeout=20)
        (OUT/(platform+'-run.log')).write_bytes(result.stdout+result.stderr)
        assert result.returncode == 0 and b'PASS recovery CLR checks=40' in result.stdout, result.stdout.decode('utf-8', errors='replace')
        runs.append({'platform': platform, 'exit_code': result.returncode, 'checks': 40,
                     'exe_sha256': hashlib.sha256(exe.read_bytes()).hexdigest()})
    (OUT/'result.json').write_text(json.dumps({'ok': True,
        'scope': 'Policy/adoption CLR checks with explicit queue completion double; native PFA and gameplay verified separately',
        'sources': hashes, 'runs': runs}, indent=2), encoding='utf-8')
    print('PASS vehicle recovery: 40 strategy/adoption checks each in x86 and x64 CLR')


if __name__ == '__main__':
    main()
