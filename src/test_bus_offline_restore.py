"""Run the offline restore contract against the built, merged candidate."""
from pathlib import Path
import os
import shutil
import subprocess
import tempfile
import sys

ROOT = Path(__file__).resolve().parents[1]


def main():
    sys.path.insert(0, str(ROOT / 'tools'))
    from build_provenance import begin, finish
    archive, provenance = begin(ROOT, 'offline-restore-test')
    merged = Path(os.environ.get("CIM2_OFFLINE_RUNTIME_DLL",
                                 ROOT / "jobs/runtime-build/bus/Assembly-CSharp.dll"))
    managed = Path(os.environ.get("CIM2_TEST_MANAGED", merged.parent))
    framework = Path(os.environ.get("WINDIR", "C:/Windows")) / "Microsoft.NET/Framework"
    with tempfile.TemporaryDirectory(prefix="cim2-offline-") as temporary:
        work = Path(temporary)
        target = work / "Assembly-CSharp.dll"
        shutil.copyfile(merged, target)
        for name in ("UnityEngine", "Assembly-CSharp-firstpass", "SteamworksManaged", "Ionic.Zlib"):
            shutil.copyfile(managed / (name + ".dll"), work / (name + ".dll"))
        executable = work / "OfflineRestoreHarness.exe"
        references = [framework / "v2.0.50727/mscorlib.dll", framework / "v2.0.50727/System.dll",
                      work / "UnityEngine.dll", target]
        subprocess.run([str(framework / "v4.0.30319/csc.exe"), "/noconfig", "/nostdlib+", "/nologo",
                        "/langversion:3", "/out:" + str(executable),
                        *["/reference:" + str(ref) for ref in references],
                        str(ROOT / "src/bus_offline_restore_harness.cs")], check=True)
        finish(archive, provenance, [executable, target])
        subprocess.run([str(executable)], cwd=work, check=True, timeout=60)


if __name__ == "__main__":
    main()
