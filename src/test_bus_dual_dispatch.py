"""Compile the registry/timing harness, then exercise the injected native spawner."""
from pathlib import Path
import os
import shutil
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
core = root / "src/runtime/BusDualDispatch.cs"
assert core.exists(), "Directional bus dispatch is missing"
sys.path.append(str(root / "tools"))
from build_provenance import begin, finish
output, provenance = begin(root, "bus-dual-dispatch")
managed = Path(os.environ.get("CIM2_TEST_MANAGED", r"D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed"))
game = root / "data/test_Assembly-CSharp.dll"
framework = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework"
refs = [framework/"v2.0.50727/mscorlib.dll",framework/"v2.0.50727/System.dll", managed/"UnityEngine.dll",game]
compiler = [str(framework/"v4.0.30319/csc.exe"),"/nologo","/noconfig","/nostdlib+","/optimize+",
            *["/reference:"+str(ref) for ref in refs]]
template = output / "Runtime.dll"
subprocess.run([*compiler,"/target:library","/out:"+str(template),str(core),
                str(root/"src/runtime/BusServiceCalendar.cs"),str(root/"src/runtime/BusDepotTransfer.cs"),
                str(root/"src/runtime/BusVehicleNeeds.cs"),str(root/"src/runtime/BusTimetableText.cs")],check=True)
import clr
clr.AddReference(str(root/"data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
from Mono.Cecil import AssemblyDefinition
from bus_runtime_import import merge_helpers
from bus_native_spawning import install_native_spawner, terminal_anchors

target=AssemblyDefinition.ReadAssembly(str(game))
compiled=AssemblyDefinition.ReadAssembly(str(template))
try:
    merge_helpers(target.MainModule,compiled)
    module=target.MainModule
    runtime=module.GetType("CIM2.Bus.BusDualDispatch")
    native,lead=install_native_spawner(module,runtime)
    line=module.GetType("LineData")
    original=next(m for m in line.Methods if str(m.Name)=="TickRunningVehicles")
    branch,arrival,tail=terminal_anchors(original)
    assert branch.Operand==arrival and tail.Offset==0x0d5d
    # Only scene path submission is replaced with an index recorder. The game
    # creates/attaches the actual VehicleData, chooses stock and updates rosters.
    from Mono.Cecil import FieldDefinition, FieldAttributes
    from Mono.Cecil.Cil import OpCodes as O, Instruction as I, MethodBody
    completion=next(m for m in runtime.Methods if str(m.Name)=="TryCompleteAtDepot")
    il=original.Body.GetILProcessor()
    anchor=I.Create(O.Ldarg_0)
    for instruction in (anchor,I.Create(O.Ldloc,original.Body.Variables[0]),I.Create(O.Call,completion),
                        I.Create(O.Brtrue,tail),I.Create(O.Br,arrival)):
        il.InsertBefore(tail,instruction)
    branch.Operand=anchor
    recorder=FieldDefinition("TestStartPath",FieldAttributes.Public|FieldAttributes.Static,module.TypeSystem.Int32)
    line.Fields.Add(recorder)
    path=next(m for m in line.Methods if str(m.Name)=="StartPathFind")
    path.Body=MethodBody(path)
    for i in (I.Create(O.Ldarg_1),I.Create(O.Stsfld,recorder),I.Create(O.Ret)):
        path.Body.Instructions.Add(i)
    target.Write(str(output/"Assembly-CSharp.dll"))
finally:
    target.Dispose()
    compiled.Dispose()
for name in ("UnityEngine","Assembly-CSharp-firstpass","SteamworksManaged","Ionic.Zlib"):
    shutil.copyfile(managed/(name+".dll"),output/(name+".dll"))
exe=output/"Harness.exe"
subprocess.run([*compiler[:-1],"/reference:"+str(output/"Assembly-CSharp.dll"),"/target:exe","/platform:x86",
                "/out:"+str(exe),str(root/"src/bus_dual_dispatch_harness.cs")],check=True)
finish(output, provenance, [template, output/"Assembly-CSharp.dll", exe])
subprocess.run([str(exe)],cwd=output,check=True,timeout=60)
