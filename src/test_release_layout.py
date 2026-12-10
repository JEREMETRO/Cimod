"""Verify source isolation and writable paths without importing game data."""
from pathlib import Path
import runpy
import tempfile
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
assert sorted(p.name for p in ROOT.glob('*.py')) == ['CIM2_Modifier.py', 'Cimod.py']
paths = runpy.run_path(str(ROOT / 'src/app_paths.py'))
assert paths['RESOURCE_ROOT'] == ROOT
assert paths['BACKUP_ROOT'] == ROOT / 'jobs/backups'
with tempfile.TemporaryDirectory(dir=ROOT / "jobs") as temp:
    base = Path(temp).resolve()
    repo = base / 'repo'
    (repo / 'build/staging/v0.1.1/package').mkdir(parents=True)
    (repo / '.cim2-modifier-workspace').touch()
    with patch('sys.frozen', True, create=True), patch('sys.executable', str(repo / 'build/staging/v0.1.1/package/Cimod.exe')):
        paths = runpy.run_path(str(ROOT / 'src/app_paths.py'))
        assert paths['BACKUP_ROOT'] == repo / 'jobs/backups'
    with patch('sys.frozen', True, create=True), patch('sys.executable', str(base / 'portable/Cimod.exe')), patch.dict('os.environ', {'LOCALAPPDATA': str(base / 'local')}), patch('pathlib.Path.is_file', return_value=False):
        paths = runpy.run_path(str(ROOT / 'src/app_paths.py'))
        assert paths['BACKUP_ROOT'] == base / 'local/CIM2_Modifier/jobs/backups'
print('Source layout, repository candidate and portable backup paths passed')

# The former "ran through midnight" evidence must no longer publish v12.
import release_checks
from validation_manifest import TESTS
record={'source_commit':'fixture','version':(ROOT/'VERSION').read_text().strip(),
        'sha256':{'Cimod.exe':'exe'}}
legacy={'source_commit':'fixture','exe_sha256':'exe','results':{name:0 for name in TESTS},
        'packaged_smoke':{'ok':True,'modified_sha256':'dll','independent_transit_sha256':'independent'},
        'arrival_runtime':{'ok':True,'dll_sha256':'dll'},
        'independent_transit':{'ok':True,'dll_sha256':'independent'},
        'game_runtime':{'ok':True,'mode':'clean','routing_il_unchanged':True,'source_sha256':'dll',
                        'end':'PASSED_MIDNIGHT 2013-05-09T00:10:00'},
        'od_experiment':{'ok':True,'unique_station_od':500,'closed_lines':31,'clock_assertion':True,
                         'additional_search_cap':255,'exclusion_cap':4096}}
with patch.object(release_checks,'source_state',return_value='fixture'), \
     patch.object(release_checks,'package',return_value=record), \
     patch.object(release_checks,'read',return_value=legacy):
    try:release_checks.verify(ROOT/'jobs/fake-candidate',require_game=True)
    except ValueError as error:assert 'accepted performance limitations' in str(error),str(error)
    else:raise AssertionError('Legacy game evidence must not satisfy the v12 release gate')
print('Legacy midnight evidence cannot publish a nonblocking v12 release')
