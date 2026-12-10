"""Check selection-title transitions and compile the runtime against the actual game's components."""
from pathlib import Path
import os
import subprocess

root = Path(__file__).resolve().parents[1]
out = root / "jobs/test_workspace/hidpi-line-title"
out.mkdir(parents=True, exist_ok=True)
flow = root / "src/runtime/HiDpiTextLayout.cs"
source = root / "src/runtime/HiDpiLineTitle.cs"
identity_source = root / "src/runtime/HiDpiFontLabelIdentity.cs"
compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"
exe = out / "line-title.exe"
subprocess.run([str(compiler), "/nologo", "/out:" + str(exe), str(source), str(flow), str(identity_source),
                str(root / "src/hidpi_line_title_harness.cs")], check=True)
subprocess.run([str(exe)], check=True)

managed = Path("D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed")
# Only substitute the other partial runtime entry points. All component, field,
# hierarchy and collider accesses are compiled against the original assemblies.
stubs = out / "dependencies.cs"
harness = (root / "src/hidpi_line_title_harness.cs").read_text(encoding="utf-8-sig")
stubs.write_text("using System;\n" + harness[harness.index("public static partial class CIM2HiDpiV1"):],
                 encoding="utf-8")
subprocess.run([str(compiler), "/nologo", "/target:library", "/out:" + str(out / "native-types.dll"),
                "/reference:" + str(managed / "UnityEngine.dll"),
                "/reference:" + str(root / "data/test_Assembly-CSharp.dll"), str(source), str(flow),
                str(identity_source), str(stubs)], check=True)
