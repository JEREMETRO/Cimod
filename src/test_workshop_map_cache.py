"""Execute persistent subscription/cache production code across fresh processes."""
from pathlib import Path
import os, subprocess, uuid

ROOT = Path(__file__).resolve().parents[1]
assert (ROOT / 'src/runtime/WorkshopMapCache.cs').exists(), 'missing persistent offline subscription cache'
out = ROOT / 'jobs/test_workspace/workshop-cache'; out.mkdir(parents=True, exist_ok=True)
exe = out / ('WorkshopCacheTests-' + uuid.uuid4().hex + '.exe')
csc = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
subprocess.run([str(csc), '/nologo', '/target:exe', '/optimize+', '/main:WorkshopCacheTests', f'/out:{exe}',
                str(ROOT / 'src/runtime/MapRecovery.cs'), str(ROOT / 'src/runtime/WorkshopMapCache.cs'),
                str(ROOT / 'src/test_map_recovery_runtime.cs'), str(ROOT / 'src/test_workshop_map_cache_runtime.cs')], check=True)
profile = out / uuid.uuid4().hex
for mode in ('nocache', 'seed', 'restart', 'early', 'failures', 'readonly', 'update', 'shared', 'unsubscribe', 'diagnostics', 'native-first', 'callback-first', 'retry-limit', 'late-shared', 'preview'):
    subprocess.run([str(exe), str(profile / mode if mode in ('native-first', 'callback-first', 'retry-limit', 'late-shared', 'preview') else profile), mode], check=True, timeout=120)
print('persistent workshop cache: fifteen independent processes passed')
