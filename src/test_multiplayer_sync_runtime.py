"""Behavioral tests for the synchronization gate; native wire tests are separate."""
from pathlib import Path
import subprocess,os

root = Path(__file__).resolve().parents[1]
source = root / 'src/runtime/MultiplayerSyncRuntime.cs'
assert source.is_file(), 'Deferred multiplayer execution and fail-stop runtime is missing'
out = Path(os.environ.get('CIM2_MULTIPLAYER_TEST_OUTPUT',root / 'jobs/multiplayer-runtime'))
out.mkdir(parents=True, exist_ok=True)
text = source.read_text(encoding='utf-8')
clock = 'static long Now() { return Stopwatch.GetTimestamp() / Math.Max(1, Stopwatch.Frequency / 1000); }'
assert text.count(clock) == 1, 'Clock seam differs from reviewed production method'
text = text.replace(clock, 'static long Now() { return SyncRuntimeHarness.Clock(); }')
text = text.replace('throw new NotSupportedException("CIM2 Uncompress bridge");', 'return data;')
text = text.replace('throw new NotSupportedException("CIM2 Deserialize bridge");', 'return SyncRuntimeHarness.Decode(stream, player);')
(out / 'Runtime.cs').write_text(text, encoding='utf-8')
csc = 'C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe'
subprocess.run([csc, '/nologo', '/target:exe', '/platform:x86', '/out:' + str(out / 'Harness.exe'),
                str(out / 'Runtime.cs'), str(root / 'src/multiplayer_sync_runtime_harness.cs')], check=True)
subprocess.run([str(out / 'Harness.exe')], cwd=out, check=True, timeout=45)
