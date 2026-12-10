"""Exercise current font preparation and the original native widget-fill branch."""

import os
from pathlib import Path
import subprocess

import clr


ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "src"
WORK = ROOT / "jobs/test_workspace/hidpi-scale-dirty"
CSC = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"
clr.AddReference(str(ROOT / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))

from Mono.Cecil import AssemblyDefinition, FieldReference, MethodReference, TypeReference
from Mono.Cecil.Cil import Instruction, MethodBody, OpCodes, VariableDefinition


def runtime_method(source, signature):
    marker = "    internal static " + signature + "("
    if source.count(marker) != 1:
        raise ValueError(f"Expected one runtime method matching {signature}")
    start = source.index(marker)
    return source[start:source.index("\n    }", start) + len("\n    }")]


def draw_observation_code(source):
    # Include the live watch and its camera/matrix guards as a unit. The
    # physical draw path itself is covered by the affine-mask fixture.
    watch_start = source.index("    internal sealed class FontDrawWatch")
    watch_end = source.index("    internal sealed class FontDrawRasterUse", watch_start)
    projection_start = source.index("    internal struct FontDrawCameraProjection", watch_end)
    projection_end = source.index("    internal static void FontDrawBegin(UILabel", projection_start)
    return source[watch_start:watch_end] + source[projection_start:projection_end]


def add_original_update_geometry(executable, native_executable):
    source = AssemblyDefinition.ReadAssembly(str(ROOT / "data/test_Assembly-CSharp.dll"))
    target = AssemblyDefinition.ReadAssembly(str(executable))
    try:
        native_widget = source.MainModule.GetType("UIWidget")
        native = next(m for m in native_widget.Methods if m.Name == "UpdateGeometry")
        if native.Body.HasExceptionHandlers:
            raise ValueError("The original UpdateGeometry now requires exception handler translation")
        types = {str(t.FullName): t for t in target.MainModule.Types}
        update = next(m for m in types["UIWidget"].Methods if m.Name == "UpdateGeometry")

        # Keep every instruction and branch. Only remap the Unity/NGUI
        # boundaries onto the fixture types so they can execute without a player.
        update.Body = MethodBody(update)
        update.Body.InitLocals = native.Body.InitLocals
        update.Body.MaxStackSize = native.Body.MaxStackSize
        for local in native.Body.Variables:
            update.Body.Variables.Add(VariableDefinition(types[str(local.VariableType.FullName)]))
        cloned = {}
        for instruction in native.Body.Instructions:
            clone = Instruction.Create(OpCodes.Nop)
            clone.OpCode = instruction.OpCode
            cloned[instruction] = clone
            update.Body.Instructions.Add(clone)
        for instruction, clone in cloned.items():
            operand = instruction.Operand
            if isinstance(operand, Instruction):
                operand = cloned[operand]
            elif isinstance(operand, MethodReference):
                parameter_types = tuple(str(p.ParameterType.FullName) for p in operand.Parameters)
                operand, = (
                    m for m in types[str(operand.DeclaringType.FullName)].Methods
                    if m.Name == operand.Name and m.ReturnType.FullName == operand.ReturnType.FullName
                    and tuple(str(p.ParameterType.FullName) for p in m.Parameters) == parameter_types
                )
            elif isinstance(operand, FieldReference):
                operand, = (
                    f for f in types[str(operand.DeclaringType.FullName)].Fields
                    if f.Name == operand.Name and f.FieldType.FullName == operand.FieldType.FullName
                )
            elif isinstance(operand, VariableDefinition):
                operand = update.Body.Variables[operand.Index]
            elif isinstance(operand, TypeReference):
                operand = types[str(operand.FullName)]
            clone.Operand = operand
        target.Write(str(native_executable))
    finally:
        target.Dispose()
        source.Dispose()


def main():
    draw = (SRC / "runtime/HiDpiDraw.cs").read_text(encoding="utf-8-sig")
    font = (SRC / "runtime/HiDpiFont.cs").read_text(encoding="utf-8-sig")
    methods = [draw_observation_code(draw)]
    methods.extend(runtime_method(font, name) for name in (
        "int FontRasterSize", "int FontLabelPixelsMenu",
        "bool FontLabelGlyphsReady", "void FontPrepareLabelGlyphs",
    ))
    template = (SRC / "hidpi_scale_dirty_harness.cs").read_text(encoding="utf-8-sig")
    WORK.mkdir(parents=True, exist_ok=True)
    harness = WORK / "scale-dirty.generated.cs"
    harness.write_text(template.replace("    // RUNTIME METHODS", "\n\n".join(methods)), encoding="utf-8")
    executable = WORK / "scale-dirty.exe"
    subprocess.run([str(CSC), "/nologo", "/out:" + str(executable), str(harness)], check=True, timeout=30)
    native_executable = WORK / "scale-dirty-native.exe"
    add_original_update_geometry(executable, native_executable)
    subprocess.run([str(native_executable)], check=True, timeout=30)


if __name__ == "__main__":
    main()
