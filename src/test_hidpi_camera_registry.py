"""Run the actual UICamera search and its reversible disposal patch on Unity Mono."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile

ROOT = next(parent for parent in Path(__file__).resolve().parents if (parent / "src/hidpi_patch.py").is_file())
SRC = ROOT / "src"
BASELINE = ROOT / "data/test_Assembly-CSharp.dll"
MANAGED = Path(os.environ.get(
    "CIM2_MANAGED_ROOT",
    r"D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed",
))
CSC = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"
sys.path.insert(0, str(SRC))

import clr

clr.AddReference(str(ROOT / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
from Mono.Cecil import AssemblyDefinition, MemberReference
from Mono.Cecil.Cil import ExceptionHandler, Instruction, MethodBody, OpCodes, VariableDefinition
from System import SByte

def search(module):
    owner = module.GetType("UICamera")
    method, = [method for method in owner.Methods if str(method.Name) == "FindCameraForLayer"]
    assert str(method.FullName) == "UICamera UICamera::FindCameraForLayer(System.Int32)"
    return method


def transplant(original, destination):
    # The fixture supplies concrete references to the same signatures, so the
    # original IL still calls the shared Mono List<T> enumerator.
    operands = {str(i.Operand): i.Operand for i in destination.Body.Instructions
                if isinstance(i.Operand, MemberReference)}
    module = destination.Module
    types = {str(v.VariableType): v.VariableType for v in destination.Body.Variables}
    for known in (module.TypeSystem.Int32, module.GetType("UICamera"), module.GetType("UnityEngine.Camera")):
        types[str(known)] = known

    destination.Body = MethodBody(destination)
    destination.Body.InitLocals = original.Body.InitLocals
    destination.Body.MaxStackSize = original.Body.MaxStackSize
    for local in original.Body.Variables:
        destination.Body.Variables.Add(VariableDefinition(types[str(local.VariableType)]))

    refs = {}
    for old in original.Body.Instructions:
        new = Instruction.Create(OpCodes.Nop)
        new.OpCode = old.OpCode
        refs[old] = new
        destination.Body.Instructions.Add(new)
    for old, new in refs.items():
        value = old.Operand
        if isinstance(value, Instruction):
            value = refs[value]
        elif isinstance(value, VariableDefinition):
            value = destination.Body.Variables[value.Index]
        elif isinstance(value, MemberReference):
            value = operands[str(value)]
        elif str(old.OpCode.OperandType) == "ShortInlineI":
            value = SByte(value)
        new.Operand = value
    for handler in original.Body.ExceptionHandlers:
        copy = ExceptionHandler(handler.HandlerType)
        assert handler.CatchType is None
        for name in ("TryStart", "TryEnd", "HandlerStart", "HandlerEnd", "FilterStart"):
            setattr(copy, name, refs.get(getattr(handler, name)))
        destination.Body.ExceptionHandlers.Add(copy)


def snapshot(method):
    body = method.Body
    instructions = list(body.Instructions)

    def position(instruction):
        return instructions.index(instruction) if instruction is not None else None

    def describe(instruction):
        operand = instruction.Operand
        if isinstance(operand, Instruction):
            operand = position(operand)
        elif isinstance(operand, VariableDefinition):
            operand = operand.Index
        elif operand is not None:
            operand = str(operand)
        return str(instruction.OpCode), operand

    return {
        "signature": str(method.FullName),
        "locals": [str(v.VariableType) for v in body.Variables],
        "init_locals": body.InitLocals,
        "instructions": [describe(i) for i in instructions],
        "handlers": [
            (str(h.HandlerType), *(position(getattr(h, name)) for name in
                                   ("TryStart", "TryEnd", "HandlerStart", "HandlerEnd", "FilterStart")))
            for h in body.ExceptionHandlers
        ],
    }


def check_disposal_contract(before, after):
    old = before["instructions"]
    new = after["instructions"]
    assert len(old) == len(new)
    assert sum(op == "box" for op, _ in old) == 1, "baseline allocation regression did not reproduce"
    assert not any(op == "box" for op, _ in new), "patched registry still boxes"
    differences = [(a, b) for a, b in zip(old, new) if a != b]
    assert len(differences) == 2
    load, dispose = differences
    assert load == (("ldloc.2", None), ("ldloca.s", 2))
    enum_type = before["locals"][2]
    assert dispose == (("box", enum_type), ("constrained.", enum_type))
    assert {k: v for k, v in before.items() if k != "instructions"} == {
        k: v for k, v in after.items() if k != "instructions"
    }


def run_oracle(stub, original, path):
    fixture = AssemblyDefinition.ReadAssembly(str(stub))
    try:
        transplant(original, search(fixture.MainModule))
        fixture.Write(str(path))
    finally:
        fixture.Dispose()
    check = AssemblyDefinition.ReadAssembly(str(path))
    try:
        assert snapshot(search(check.MainModule)) == snapshot(original)
    finally:
        check.Dispose()
    subprocess.run([
        sys.executable, SRC / "test_hidpi_label_identity.py", "--mono-host", str(path), str(path)
    ], check=True, timeout=30)


def main():
    with tempfile.TemporaryDirectory(prefix="cim2-camera-registry-") as directory:
        work = Path(directory)
        stub = work / "camera-fixture.exe"
        subprocess.run([
            str(CSC), "/nologo", "/noconfig", "/nostdlib+", "/optimize+",
            f"/out:{stub}", f"/reference:{MANAGED / 'mscorlib.dll'}",
            Path(__file__).with_name("hidpi_camera_registry_harness.cs"),
        ], check=True, timeout=30)
        native = AssemblyDefinition.ReadAssembly(str(BASELINE))
        try:
            method = search(native.MainModule)
            before = snapshot(method)
            run_oracle(stub, method, work / "native.exe")
            assert sum(op == "box" for op, _ in before["instructions"]) == 1
            print("Baseline reproduces one camera enumerator box per lookup")
            from hidpi_patch import _camera_registry_dispose

            _camera_registry_dispose(method, True)
            after = snapshot(method)
            check_disposal_contract(before, after)
            _camera_registry_dispose(method, True)
            assert snapshot(method) == after
            run_oracle(stub, method, work / "without-box.exe")

            _camera_registry_dispose(method, False)
            assert snapshot(method) == before
            _camera_registry_dispose(method, False)
            assert snapshot(method) == before
            run_oracle(stub, method, work / "restored.exe")
        finally:
            native.Dispose()
    # Exercise the normal component transaction too, so the new native target
    # is covered by installed signatures and exact uninstall restoration.
    from test_hidpi_patch import test_roundtrip
    test_roundtrip()
    print("PASS reversible UICamera disposal patch, no enumerator box, Mono behavior unchanged")


if __name__ == "__main__":
    main()
