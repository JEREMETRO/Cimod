"""Verify the installed UI disposal and locale format patches on Unity Mono."""
import ctypes
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from collections import Counter

ROOT = Path(__file__).resolve().parents[1]
BASE = ROOT / "data/test_Assembly-CSharp.dll"
MANAGED = Path(os.environ.get("CIM2_MANAGED_ROOT",
               "D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed"))
CSC = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"
TARGETS = (("UIPanel", "GetChangeFlag"), ("Locale", "FormatTimeHourMin"), ("Locale", "FormatPercentage"))
BRIDGES = {"LocaleSelectCulture", "LocaleFormatOne", "LocaleFormatTwo", "LocaleRestoreCulture"}
STOP_TARGET = ("InfoTool", "FormatObjectInfo")
STOP_BRIDGES = {"StopFormatOne", "StopFormatTwo", "StopOnePrefix", "StopTwoPrefix"}
STOP_SITES = ((0x007b, "StopFormatTwo"), (0x00bd, "StopFormatOne"), (0x01e0, "StopFormatOne"))


def worker(path, exact):
    """Count actual runtime allocations in the independent original Mono."""
    mono = ctypes.CDLL(str(ROOT / "data/runtime64/files/CIM2_Data/Mono/mono.dll"))
    p, s, i = ctypes.c_void_p, ctypes.c_char_p, ctypes.c_int

    def api(name, result, *arguments):
        fn = getattr(mono, name)
        fn.restype, fn.argtypes = result, arguments
        return fn

    records = None

    @ctypes.CFUNCTYPE(None, p, p, p)
    def record(cookie, obj, klass):
        if records is not None and len(records) < 10_000:
            records.append(klass)

    api("mono_profiler_install", None, p, p)(1, None)
    api("mono_profiler_install_allocation", None, p)(record)
    api("mono_profiler_set_events", None, i)(0x80)
    api("mono_set_assemblies_path", None, s)(os.fsencode(MANAGED))
    domain = api("mono_jit_init_version", p, s, s)(b"cim2 locale regression", b"v2.0.50727")
    assert domain
    assembly = api("mono_domain_assembly_open", p, p, s)(domain, os.fsencode(path))
    assert assembly
    image = api("mono_assembly_get_image", p, p)(assembly)
    klass = api("mono_class_from_name", p, p, s, s)(image, b"", b"LocaleProviderOracle")
    method = api("mono_class_get_method_from_name", p, p, s, i)
    invoke = api("mono_runtime_invoke", p, p, p, p, ctypes.POINTER(p))
    error = p()
    prepare = b"PrepareExactMeasurement" if exact else b"PrepareMeasurement"
    invoke(method(klass, prepare, 0), None, None, ctypes.byref(error))
    assert not error
    measured = method(klass, b"MeasureExact" if exact else b"Measure", 0)
    invoke(measured, None, None, ctypes.byref(error))
    assert not error
    records = []
    invoke(measured, None, None, ctypes.byref(error))
    assert not error and len(records) < 10_000
    classes, records = records, None
    class_name = api("mono_class_get_name", s, p)
    counts = Counter(class_name(klass).decode() for klass in classes)
    assert counts["String"] >= 20, "Allocation profiler failed its positive control"
    print(json.dumps(dict(counts)))


def target(module, key):
    owner, name = key
    method, = [m for m in module.GetType(owner).Methods if str(m.Name) == name]
    return method


def transplant(source, destination, bridges=()):
    from Mono.Cecil import MemberReference
    from Mono.Cecil.Cil import ExceptionHandler, Instruction, MethodBody, OpCodes, VariableDefinition
    from System import SByte

    module = destination.Module
    operands = {str(i.Operand): i.Operand for i in destination.Body.Instructions
                if isinstance(i.Operand, MemberReference)}
    operands.update((str(method), method) for method in bridges)
    types = {str(local.VariableType): local.VariableType for local in destination.Body.Variables}
    for known in (module.TypeSystem.Int32, module.GetType("UINode"), module.GetType("UnityEngine.Transform")):
        types[str(known)] = known

    destination.Body = MethodBody(destination)
    destination.Body.InitLocals = source.Body.InitLocals
    destination.Body.MaxStackSize = source.Body.MaxStackSize
    for local in source.Body.Variables:
        destination.Body.Variables.Add(VariableDefinition(types[str(local.VariableType)]))
    instructions = {}
    for old in source.Body.Instructions:
        new = Instruction.Create(OpCodes.Nop)
        new.OpCode = old.OpCode
        instructions[old] = new
        destination.Body.Instructions.Add(new)
    for old, new in instructions.items():
        value = old.Operand
        if isinstance(value, Instruction):
            value = instructions[value]
        elif isinstance(value, VariableDefinition):
            value = destination.Body.Variables[value.Index]
        elif isinstance(value, MemberReference):
            value = operands[str(value)]
        elif str(old.OpCode.OperandType) == "ShortInlineI":
            value = SByte(value)
        new.Operand = value
    for original in source.Body.ExceptionHandlers:
        handler = ExceptionHandler(original.HandlerType)
        assert original.CatchType is None
        for name in ("TryStart", "TryEnd", "HandlerStart", "HandlerEnd", "FilterStart"):
            setattr(handler, name, instructions.get(getattr(original, name)))
        destination.Body.ExceptionHandlers.Add(handler)


def make_oracle(path, stub, output):
    from Mono.Cecil import AssemblyDefinition
    from Mono.Cecil.Cil import OpCodes as O
    from hidpi_patch import HELPER
    from runtime_import import merge_helper
    from test_hidpi_camera_registry import snapshot

    source = AssemblyDefinition.ReadAssembly(str(path))
    fixture = AssemblyDefinition.ReadAssembly(str(stub))
    try:
        helper = source.MainModule.GetType(HELPER)
        methods = ()
        if helper is not None:
            helper.Fields.Clear()
            helper.NestedTypes.Clear()
            for method in list(helper.Methods):
                if str(method.Name) not in BRIDGES | STOP_BRIDGES:
                    helper.Methods.Remove(method)
            if helper.Methods.Count:
                assert helper.Methods.Count == len(BRIDGES | STOP_BRIDGES)
                methods = merge_helper(fixture.MainModule, source, HELPER).Methods
                stop = {str(m.Name): m for m in methods if str(m.Name) in STOP_BRIDGES}
                oracle = fixture.MainModule.GetType("LocaleProviderOracle")
                for suffix in ("One", "Two"):
                    entry, = [m for m in oracle.Methods if str(m.Name) == "CallStop" + suffix]
                    call, = [i for i in entry.Body.Instructions if i.OpCode == O.Call]
                    assert str(call.Operand.Name) == "Format"
                    call.Operand = stop["StopFormat" + suffix]
        for key in TARGETS:
            original = target(source.MainModule, key)
            transplanted = target(fixture.MainModule, key)
            transplant(original, transplanted, methods)
            assert snapshot(original) == snapshot(transplanted)
        fixture.Write(str(output))
    finally:
        source.Dispose()
        fixture.Dispose()
    return measure(output)


def measure(path, exact=False):
    mode = ["exact"] if exact else []
    return json.loads(subprocess.check_output(
        [sys.executable, __file__, "--worker", path, *mode], text=True, timeout=30))


def component_contract(path, stub, native_shapes):
    from Mono.Cecil import AssemblyDefinition
    from Mono.Cecil.Cil import Instruction, OpCodes as O
    import hidpi_patch as hp
    from test_hidpi_camera_registry import snapshot

    image=AssemblyDefinition.ReadAssembly(str(path))
    prior_fixture=AssemblyDefinition.ReadAssembly(str(stub))
    try:
        module=image.MainModule
        previous=hp._snapshot(module)
        hp.apply(module, {"enabled": True})
        assert hp._snapshot(module)==previous

        node=target(module,TARGETS[0])
        prefix=node.Body.ExceptionHandlers[0].HandlerStart.Next
        locale=target(module,TARGETS[1])
        hook=next(i for i in locale.Body.Instructions if
                  str(getattr(i.Operand,"Name",""))=="LocaleFormatTwo")
        stop = next(i for i in target(module,STOP_TARGET).Body.Instructions if i.Offset==STOP_SITES[0][0])
        for item, altered in ((prefix,O.Box),(hook,O.Callvirt),(stop,O.Callvirt)):
            original=item.OpCode
            item.OpCode=altered
            try:
                try:
                    hp.read_component_info(module)
                except RuntimeError:
                    pass
                else:
                    raise AssertionError("Changed native HiDPI hook accepted")
            finally:
                item.OpCode=original

        helper=module.GetType(hp.HELPER)
        format_two=next(m for m in helper.Methods if str(m.Name)=="LocaleFormatTwo")
        literal=next(i for i in format_two.Body.Instructions if
                     i.OpCode==O.Ldstr and str(i.Operand)=="{0}:{1:00}")
        altered=literal.Operand
        literal.Operand="{0}|{1:00}"
        try:
            try:
                hp.read_component_info(module)
            except RuntimeError:
                pass
            else:
                raise AssertionError("Changed exact-time format guard accepted")
        finally:
            literal.Operand=altered

        def restore_prior_hud(helper):
            prepare, = [m for m in helper.Methods if str(m.Name) == "HudPrepareLabel"]
            mark, = [m for m in module.GetType("UIWidget").Methods
                     if str(m.FullName) == "System.Void UIWidget::MarkAsChanged()"]
            stored_text, = [i for i in prepare.Body.Instructions
                            if i.OpCode == O.Stfld and
                            str(i.Operand) == "System.String CIM2HiDpiV1/HudLabelUse::text"]
            assert stored_text.Next.OpCode in (O.Leave, O.Leave_S)
            proc = prepare.Body.GetILProcessor()
            label = Instruction.Create(O.Ldarg_0)
            proc.InsertAfter(stored_text, label)
            proc.InsertAfter(label, Instruction.Create(O.Callvirt, mark))

        def strip_stop_fixture():
            helper=module.GetType(hp.HELPER)
            restore_prior_hud(helper)
            definitions={str(m.Name):m for m in helper.Methods}
            hp._stop_formats(target(module,STOP_TARGET),definitions,False)
            for name in STOP_BRIDGES:
                helper.Methods.Remove(definitions[name])

        old_format=prior_fixture.MainModule.GetType("PreExactTimeLocaleFixture").Methods[0]
        for prior in (hp.PRE_STOP_FORMAT_VERSION, hp.PRE_EXACT_TIME_PREVIEW_VERSION):
            for enabled in (True, False):
                strip_stop_fixture()
                if prior == hp.PRE_EXACT_TIME_PREVIEW_VERSION:
                    helper=module.GetType(hp.HELPER)
                    format_two=next(m for m in helper.Methods if str(m.Name)=="LocaleFormatTwo")
                    transplant(old_format,format_two)
                assert hp.read_component_info(module)=={"enabled":True,"requires_upgrade":True}
                assert hp._legacy_version(module)==prior
                hp.apply(module,{"enabled":enabled})
                if not enabled:
                    assert [snapshot(target(module,key)) for key in (*TARGETS,STOP_TARGET)]==native_shapes
                    hp.apply(module,{"enabled":True})
                assert hp._snapshot(module)==previous

        strip_stop_fixture()

        helper=module.GetType(hp.HELPER)
        methods={str(m.Name):m for m in helper.Methods}
        hp._node_dispose(target(module,TARGETS[0]),False)
        for key in TARGETS[1:]:
            hp._locale_formats(target(module,key),methods,False)
        for name in BRIDGES:
            helper.Methods.Remove(methods[name])
        assert hp.read_component_info(module)=={"enabled": True,"requires_upgrade": True}
        assert hp._legacy_version(module)==hp.PRE_ALLOCATION_PREVIEW_VERSION
        hp.apply(module,{"enabled": True})
        assert hp._snapshot(module)==previous
        hp.apply(module,{"enabled": False})
        assert hp._snapshot(module)==__import__("hidpi_hook_signatures").NATIVE
        assert [snapshot(target(module,key)) for key in (*TARGETS,STOP_TARGET)]==native_shapes
    finally:
        prior_fixture.Dispose()
        image.Dispose()


def behavior(path):
    return subprocess.check_output(
        [sys.executable, ROOT / "src/test_hidpi_label_identity.py", "--mono-host", path, path],
        text=True, timeout=30,
    )


def run():
    import clr
    clr.AddReference(str(ROOT / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
    from Mono.Cecil import AssemblyDefinition
    import hidpi_patch as hp
    from test_hidpi_camera_registry import snapshot

    with tempfile.TemporaryDirectory(prefix="cim2-node-locale-") as directory:
        temp = Path(directory)
        stub, installed = temp / "stub.exe", temp / "Assembly-CSharp.dll"
        subprocess.run([str(CSC), "/nologo", "/noconfig", "/nostdlib+", "/optimize+", "/codepage:65001",
                        "/main:LocaleProviderOracle", f"/out:{stub}", f"/reference:{MANAGED/'mscorlib.dll'}",
                        Path(__file__).with_name("hidpi_node_locale_harness.cs")], check=True, timeout=30)
        native = AssemblyDefinition.ReadAssembly(str(BASE))
        try:
            before = [snapshot(target(native.MainModule, key)) for key in (*TARGETS,STOP_TARGET)]
            stop_offsets = [i.Offset for i in target(native.MainModule, STOP_TARGET).Body.Instructions]
            hp.apply(native.MainModule, {"enabled": True})
            native.Write(str(installed))
        finally:
            native.Dispose()
        installed_module = AssemblyDefinition.ReadAssembly(str(installed))
        try:
            assert hp.read_component_info(installed_module.MainModule) == {"enabled": True, "requires_upgrade": False}
            after = [snapshot(target(installed_module.MainModule, key)) for key in (*TARGETS,STOP_TARGET)]
        finally:
            installed_module.Dispose()

        old_harness, new_harness = temp / "native.exe", temp / "installed.exe"
        old_allocs = make_oracle(BASE, stub, old_harness)
        new_allocs = make_oracle(installed, stub, new_harness)
        assert old_allocs.get("BinaryFormatter") == 40
        old_boxes = sum(op == "box" for op, _ in before[0]["instructions"])
        new_boxes = sum(op == "box" for op, _ in after[0]["instructions"])
        assert old_boxes == 1
        assert (new_boxes, new_allocs.get("BinaryFormatter", 0)) == (0, 0), (
            f"Installed UI still boxes {new_boxes} hierarchy enumerator(s) and creates "
            f"{new_allocs.get('BinaryFormatter', 0)} BinaryFormatters for 20 format calls")
        old_exact, new_exact = measure(old_harness, True), measure(new_harness, True)
        assert old_exact.get("StringBuilder") == 80 and old_exact.get("CustomInfo") == 20
        exact_allocs = {name: new_exact.get(name, 0)
                        for name in ("StringBuilder", "CustomInfo", "Object[]")}
        assert all(count == 0 for count in exact_allocs.values()), (
            f"Installed exact time entry still allocates {exact_allocs} over 20 calls")
        assert behavior(old_harness)==behavior(new_harness)
        assert {key: before[0][key] for key in ("locals","handlers","init_locals")} == {
            key: after[0][key] for key in ("locals","handlers","init_locals")
        }
        assert len(before[0]["instructions"])==len(after[0]["instructions"])
        expected_differences=[(("ldloc.s",4),("ldloca.s",4)),
                              (("box",before[0]["locals"][4]),("constrained.",before[0]["locals"][4]))]
        assert [(a,b) for a,b in zip(before[0]["instructions"],after[0]["instructions"]) if a!=b] == expected_differences
        before_stop, after_stop = before[-1], after[-1]
        assert all(before_stop[key] == after_stop[key] for key in before_stop if key != "instructions")
        assert len(before_stop["instructions"]) == len(after_stop["instructions"]) == len(stop_offsets)
        changes = [(offset, a, b) for offset, a, b in zip(
            stop_offsets, before_stop["instructions"], after_stop["instructions"]) if a != b]
        for (offset, bridge), (actual, a, b) in zip(STOP_SITES, changes, strict=True):
            overload = "System.Object,System.Object" if bridge.endswith("Two") else "System.Object"
            native = f"System.String System.String::Format(System.String,{overload})"
            assert (actual, a, b) == (offset, ("call", native),
                                     ("call", native.replace("System.String::Format", hp.HELPER+"::"+bridge)))
        component_contract(installed, stub, before)
        print("PASS installed hierarchy box 1 -> 0, BinaryFormatter 40 -> 0 on Unity Mono")
        print("PASS exact-time class allocations, full native entry output, locale lookup and ambient culture")
        print("PASS component tamper rejection, preview upgrades, idempotence and native uninstall")


if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] == "--worker":
        worker(Path(sys.argv[2]), len(sys.argv) > 3 and sys.argv[3] == "exact")
    else:
        run()
