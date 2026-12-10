"""Execute real native waits, finally cleanup and contended autosave teardown."""
import subprocess
import json
from multiplayer_combined_harness import root,installed,diagnostic,hashes
out=root/'jobs/multiplayer-combined-native';out.mkdir(parents=True,exist_ok=True)
before=hashes();a=installed()
try:diagnostic(a,out/'combined.diagnostic.dll')
finally:a.Dispose()
exe=out/'CombinedNative.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe','/nologo','/platform:x86','/main:MultiplayerCombinedLifecycle','/out:'+str(exe),str(root/'src/multiplayer_sync_native_harness.cs'),str(root/'src/multiplayer_combined_native_harness.cs')],check=True)
unity='D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed/UnityEngine.dll'
r=subprocess.run([str(exe),unity,str(out/'combined.diagnostic.dll'),'patched'],cwd=out,capture_output=True,timeout=45)
log=(r.stdout+r.stderr).decode('utf-8',errors='replace');(out/'native-results.txt').write_text(log,encoding='utf-8');print(log,flush=True)
assert r.returncode==0,'combined native lifecycle execution failed'
assert hashes()==before,'combined source changed during native validation'
(out/'source-hashes.json').write_text(json.dumps(before,indent=2),encoding='utf-8')
