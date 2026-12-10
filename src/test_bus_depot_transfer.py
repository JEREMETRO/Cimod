"""Exercise the transfer helper with the real depot methods, plus two fault seams."""
from pathlib import Path
import os
import shutil
import subprocess

root = Path(__file__).resolve().parents[1]
production = root / "src/runtime/BusDepotTransfer.cs"
assert production.is_file(), "Bus depot transfer transaction is missing"
managed = Path(os.environ.get(
    "CIM2_TEST_MANAGED",
    r"D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed",
))
original = root / "data/test_Assembly-CSharp.dll"
workspace = root / "jobs/test_workspace/bus-depot-transfer"
framework = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework"
framework2 = framework / "v2.0.50727"
exe = workspace / "DepotHarness.exe"
workspace.mkdir(parents=True, exist_ok=True)
subprocess.run([
    str(framework / "v4.0.30319/csc.exe"), "/nologo", "/noconfig", "/nostdlib+",
    "/target:exe", "/platform:x86", "/optimize+", "/out:" + str(exe),
    "/reference:" + str(framework2 / "mscorlib.dll"), "/reference:" + str(framework2 / "System.dll"),
    "/reference:" + str(managed / "UnityEngine.dll"), "/reference:" + str(original),
    str(production), str(root / "src/bus_depot_transfer_harness.cs"),
], check=True)
for name in ("UnityEngine", "Assembly-CSharp-firstpass", "SteamworksManaged", "Ionic.Zlib"):
    shutil.copyfile(managed / (name + ".dll"), workspace / (name + ".dll"))
image = workspace / "Assembly-CSharp.dll"
shutil.copyfile(original, image)
subprocess.run([str(exe)], cwd=workspace, check=True, timeout=60)

# Inject throws only into an isolated copy, after native array, counter and
# owner stores, inside the existing monitor's try/finally. No successful-path
# game method or test installed in the real Managed directory is modified.
import clr
clr.AddReference(str(root / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
from Mono.Cecil import (
    AssemblyDefinition, FieldAttributes, FieldDefinition, MethodReference, TypeReference,
)
from Mono.Cecil.Cil import Instruction, OpCodes

assembly = AssemblyDefinition.ReadAssembly(str(original))
try:
    module = assembly.MainModule
    depot = module.GetType("DepotData")
    exception_type = TypeReference("System", "InvalidOperationException", module, module.TypeSystem.CoreLibrary)
    ctor = MethodReference(".ctor", module.TypeSystem.Void, exception_type)
    ctor.HasThis = True
    for name in ("InsertVehicle", "RemoveVehicle"):
        flag = FieldDefinition("TestFail" + name, FieldAttributes.Public | FieldAttributes.Static, module.TypeSystem.Int32)
        depot.Fields.Add(flag)
        method = next(m for m in depot.Methods if str(m.Name) == name)
        leave = next(i for i in method.Body.Instructions if str(i.OpCode.Name) == "leave")
        il = method.Body.GetILProcessor()
        for item in (
            Instruction.Create(OpCodes.Ldsfld, flag), Instruction.Create(OpCodes.Brfalse, leave),
            Instruction.Create(OpCodes.Ldsfld, flag), Instruction.Create(OpCodes.Ldc_I4_1), Instruction.Create(OpCodes.Sub),
            Instruction.Create(OpCodes.Dup), Instruction.Create(OpCodes.Stsfld, flag), Instruction.Create(OpCodes.Brtrue, leave),
            Instruction.Create(OpCodes.Newobj, ctor), Instruction.Create(OpCodes.Throw),
        ):
            il.InsertBefore(leave, item)
    assembly.Write(str(image))
finally:
    assembly.Dispose()
subprocess.run([str(exe), "fault"], cwd=workspace, check=True, timeout=60)
