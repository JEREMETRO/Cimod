"""Round-trip a frame action with the native game serializer on two world fixtures."""
from pathlib import Path
import os, shutil, subprocess, sys
root = Path(__file__).resolve().parents[1]
source = root / "src/runtime/BusTimetableSync.cs"
assert source.exists(), "lockstep timetable action missing"
sys.path.insert(0,str(root / 'tools'))
from build_provenance import begin, finish
out, record = begin(root, 'bus-sync-test')
managed = Path(os.environ.get("CIM2_TEST_MANAGED", r"D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed"))
fixture = root / "data/test_Assembly-CSharp.dll"
framework = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework"
compiler = [str(framework/"v4.0.30319/csc.exe"),"/nologo","/noconfig","/nostdlib+","/optimize+","/codepage:65001",
            *["/r:"+str(managed/(name+".dll")) for name in ("mscorlib","System","UnityEngine")]]
sources=sorted(str(p) for p in (root/"src/runtime").glob("Bus*.cs") if p.name!="BusRoutingBridge.cs")
subprocess.run([*compiler,"/r:"+str(fixture),"/target:library","/out:"+str(out/"Template.dll"),*sources],check=True)
import clr
clr.AddReference(str(root/"data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
from Mono.Cecil import AssemblyDefinition, FieldDefinition, FieldAttributes
from Mono.Cecil.Cil import MethodBody, OpCodes as O, Instruction as I
from bus_runtime_import import merge_helpers
target=AssemblyDefinition.ReadAssembly(str(fixture))
template=AssemblyDefinition.ReadAssembly(str(out/"Template.dll"))
try:
    module=target.MainModule
    merge_helpers(module,template)
    adapter=module.GetType("CIM2.Bus.BusGameAdapter")
    mp=next(x for x in adapter.Methods if str(x.Name)=="IsMultiplayer")
    mp.Body=MethodBody(mp)
    mp.Body.Instructions.Add(I.Create(O.Ldc_I4_1));mp.Body.Instructions.Add(I.Create(O.Ret))
    stream_field=next(f for f in module.GetType("CloudStream").Fields if str(f.Name)=="m_stream")
    stream_field.IsAssembly=True
    base_stream=next(m for m in adapter.Methods if str(m.Name)=="BaseStream")
    base_stream.Body=MethodBody(base_stream)
    for item in (I.Create(O.Ldarg_0),I.Create(O.Ldfld,stream_field),I.Create(O.Ret)):
        base_stream.Body.Instructions.Add(item)
    sync=module.GetType("CIM2.Bus.BusTimetableSync")
    observe=next(x for x in sync.Methods if str(x.Name)=="Observe")
    group=next(t for t in module.GetType("ActionManager").NestedTypes if str(t.Name)=="PlayerActionGroup")
    apply=next(x for x in group.Methods if str(x.Name)=="ApplyAction")
    il=apply.Body.GetILProcessor()
    start=apply.Body.Instructions[0]
    for item in (I.Create(O.Ldarg_0),I.Create(O.Ldarg_1),I.Create(O.Call,observe)):
        il.InsertBefore(start,item)
    # The standalone CLR cannot call the Unity player's native console.
    # Keep the complete action-manager loop and count its conflict warning.
    logger=module.GetType("CODebug")
    count=FieldDefinition("BusTestWarnings",FieldAttributes.Public|FieldAttributes.Static,module.TypeSystem.Int32)
    logger.Fields.Add(count)
    warn=next(m for m in logger.Methods if str(m.Name)=="Warn" and m.Parameters.Count==2)
    warn.Body=MethodBody(warn)
    for item in (I.Create(O.Ldsfld,count),I.Create(O.Ldc_I4_1),I.Create(O.Add),I.Create(O.Stsfld,count),I.Create(O.Ret)):
        warn.Body.Instructions.Add(item)
    target.Write(str(out/"Assembly-CSharp.dll"))
finally:
    target.Dispose()
    template.Dispose()
for name in ("UnityEngine","Assembly-CSharp-firstpass","SteamworksManaged","Ionic.Zlib"):
    shutil.copyfile(managed/(name+".dll"),out/(name+".dll"))
exe=out/"Harness.exe"
subprocess.run([*compiler,"/r:"+str(out/"Assembly-CSharp.dll"),"/target:exe","/platform:x86","/out:"+str(exe),
                str(root/"src/bus_timetable_sync_harness.cs")],check=True)
finish(out,record,[out/"Template.dll",out/"Assembly-CSharp.dll",exe])
subprocess.run([str(exe)],cwd=out,check=True,timeout=60)
old=out/"original"
old.mkdir(exist_ok=True)
for name in ("UnityEngine","Assembly-CSharp-firstpass","SteamworksManaged","Ionic.Zlib"):
    shutil.copyfile(managed/(name+".dll"),old/(name+".dll"))
shutil.copyfile(fixture,old/"Assembly-CSharp.dll")
reader=old/"Receiver.exe"
subprocess.run([*compiler,"/r:"+str(fixture),"/define:ORIGINAL_RECEIVER","/target:exe","/platform:x86",
                "/out:"+str(reader),str(root/"src/bus_timetable_sync_harness.cs")],check=True)
finish(out,record,[reader])
subprocess.run([str(reader),str(out/"old-hello.bin")],cwd=old,check=True,timeout=60)
