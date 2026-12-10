"""Execute the unchanged production scheduler in x86 CLR with isolated native contracts."""
from pathlib import Path
import subprocess,os
root=Path(__file__).resolve().parents[1]
runtime=root/'src/runtime/AutosaveRuntime.cs'
assert runtime.exists(), 'missing production autosave runtime'
out=Path(os.environ.get('CIM2_AUTOSAVE_TEST_OUTPUT',root/'jobs/test_workspace/autosave-runtime'));out.mkdir(parents=True,exist_ok=True)
exe=out/'autosave-tests.exe'
subprocess.run(['C:/Windows/Microsoft.NET/Framework/v4.0.30319/csc.exe','/nologo','/platform:x86',
    '/optimize+','/out:'+str(exe),str(runtime),str(root/'src/autosave_harness.cs')],check=True)
subprocess.run([str(exe),str(out)],check=True,timeout=90)
