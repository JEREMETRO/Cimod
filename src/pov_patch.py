"""Create a standalone POV test DLL. Never edit a game or a Cimod session in place."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
from uuid import uuid4

from runtime_import import merge_helper
from simulation_optimization import method_digest

ROOT = Path(__file__).resolve().parents[1]
HELPER = "CIM2PovCameraV1"
SOURCE = ROOT / "src/runtime/PovCamera.cs"
SOURCES = (SOURCE, *(SOURCE.with_name(f"Pov{name}.cs") for name in ("Motion", "Visual", "Roof", "Journey", "Hud", "Font", "Settings", "Detail")))
CALLBACKS = {"OnGUI": "DrawHud", "OnDisable": "Leave", "OnApplicationFocus": "Leave"}
INPUT_HOOKS = ("HandleMouseEvents", "HandleScrollWheelEvent")
CECIL = ROOT / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"
SETTINGS = {
    "Refresh": "e3eac92afce62f56a82016733cbb1093e62615f2f9ab493ee79ffaf1d3fcc0fb",
    "OnOK": "4fc69f4f68fd074420c7c6afdacef750ff0350fa8871e42408b518f096013ec8",
    "OnApply": "f0c20fadb350e89c305da3374379c8e5e5ffcb4b89885f4b42fe8dfa7d3c7121",
}
HOOKS = {
    "HandleMouseEvents": "d7383cb703c4ea7c9bf83608c1d5e6d777f98415748e896decb735a0e2a78bc1",
    "HandleScrollWheelEvent": "e65d3d37bf819f088eb7ed424eff9aee45747c674eb20c4df10be7f30bf3cad7",
    "OnPreCull": "78e47a0ca30015db85ad4e9b30d6ce53870926d89a4e030dd4b40eb8e6d3f536",
    "OnPostRender": "74fa2c99910a0b08b99312da2377ec8dc7380460a295e2dc841d299648a29c1d",
    "UpdateGameObjects": "df53bfd74f81d10e53507138f2fcc9db484e54909c902aa4bd6c46694c1f7979",
}


def _sha(data):
    return hashlib.sha256(data).hexdigest()


def _sidecar(path):
    return Path(str(path) + ".pov.json")


def _check_destination(path):
    for candidate in (path, _sidecar(path), Path(str(path) + ".cim2mod.json")):
        if os.path.lexists(candidate):
            raise FileExistsError(candidate)


def _load(data):
    import clr
    clr.AddReference(str(CECIL))
    from Mono.Cecil import AssemblyDefinition, ReaderParameters, ReadingMode
    from System import Array, Byte
    from System.IO import MemoryStream

    options = ReaderParameters()
    options.ReadingMode = ReadingMode.Immediate
    try:
        return AssemblyDefinition.ReadAssembly(MemoryStream(Array[Byte](data)), options)
    except Exception as exc:
        raise RuntimeError("Invalid managed assembly") from exc


def _targets(module):
    camera = module.GetType("CameraController")
    manager = module.GetType("ObjectManager")
    if str(module.Assembly.Name.Name) != "Assembly-CSharp" or camera is None or manager is None:
        raise RuntimeError("Expected the CIM2 gameplay assembly")
    targets = [m for m in camera.Methods if str(m.Name) in ("OnPreCull", "OnPostRender", *INPUT_HOOKS)]
    targets.extend(m for m in manager.Methods if str(m.Name) == "UpdateGameObjects")
    if len(targets) != len(HOOKS) or {str(m.Name) for m in targets} != HOOKS.keys():
        raise RuntimeError("Unexpected CameraController callbacks")
    return {str(m.Name): m for m in targets}


def _settings(module):
    owner = module.GetType("SettingsDialog")
    methods = [] if owner is None else [m for m in owner.Methods if str(m.Name) in SETTINGS]
    if len(methods) != len(SETTINGS) or {str(m.Name) for m in methods} != SETTINGS.keys():
        raise RuntimeError("Unexpected SettingsDialog callbacks")
    return methods


DETAIL_METHODS = {
    "System.Void SelectionPanel::Refresh()": "1da79e830137b8a66b32ec839e1e3e5bc13a1ea0e602a0741eca33831f5af61c",
    "System.Void SelectionPanel::OnDestroy()": "a0d292072dfe4a03c4424a695faa1bf590eb98d31ffe1d2ee43825bcc5fdfbd9",
    "System.Boolean SettingsManager::GetKeyDown(UnityEngine.KeyCode)": "277c2084082c40deead81616d0f51e709ea0cca106d247ed84144b372a3d476d",
}


def _detail_methods(module):
    methods = [m for name in ("SelectionPanel", "SettingsManager") for m in module.GetType(name).Methods
               if str(m.FullName) in DETAIL_METHODS]
    if [str(m.FullName) for m in methods] != list(DETAIL_METHODS):
        raise RuntimeError("Unexpected selection or keyboard callback")
    return methods


def _check_original(module):
    if module.GetType(HELPER) is not None:
        raise RuntimeError("POV already installed")
    for method in _detail_methods(module):
        if method_digest(method) != DETAIL_METHODS[str(method.FullName)]:
            raise RuntimeError("Unsupported selection or keyboard callback")
    if any(str(m.Name) == "OnCimodPov" for m in module.GetType("SelectionPanel").Methods):
        raise RuntimeError("POV selection callback already in use")
    for method in _settings(module):
        if method_digest(method) != SETTINGS[str(method.Name)]:
            raise RuntimeError("Unsupported settings callback: " + str(method.Name))
    for name, method in _targets(module).items():
        if method_digest(method) != HOOKS[name]:
            raise RuntimeError("Unsupported camera callback: " + name)
    if any(str(m.Name) in CALLBACKS for m in module.GetType("CameraController").Methods):
        raise RuntimeError("Camera lifecycle callback already in use")


def _wrap_visibility(method, bridges):
    """Enclose native work, including both early returns and all six locks."""
    from Mono.Cecil.Cil import ExceptionHandler, ExceptionHandlerType, Instruction, OpCodes

    body = method.Body
    il = body.GetILProcessor()
    first = body.Instructions[0]
    entry = Instruction.Create(OpCodes.Ldarg_0)
    begin = Instruction.Create(OpCodes.Call, bridges[f"System.Void {HELPER}::BeginVisibility(ObjectManager)"])
    cleanup = Instruction.Create(OpCodes.Call, bridges[f"System.Void {HELPER}::EndVisibility()"])
    final_ret = Instruction.Create(OpCodes.Ret)
    il.InsertBefore(first, entry)
    il.InsertBefore(first, begin)
    # Keep existing branch targets and EH boundaries on the original instructions.
    for ins in body.Instructions:
        if ins.OpCode == OpCodes.Ret:
            ins.OpCode = OpCodes.Leave
            ins.Operand = final_ret
    il.Append(cleanup)
    il.Append(Instruction.Create(OpCodes.Endfinally))
    il.Append(final_ret)
    handler = ExceptionHandler(ExceptionHandlerType.Finally)
    handler.TryStart, handler.TryEnd = entry, cleanup
    handler.HandlerStart, handler.HandlerEnd = cleanup, final_ret
    body.ExceptionHandlers.Add(handler)


def _inject(module, template):
    from Mono.Cecil import MethodAttributes, MethodDefinition, ParameterDefinition
    from Mono.Cecil.Cil import Instruction, OpCodes

    helper = merge_helper(module, template, HELPER)
    if any(str(f.Name).startswith("CIM2_Access_") for f in helper.Fields):
        raise RuntimeError("POV must not widen access to game members")
    targets = _targets(module)
    owner = targets["OnPreCull"].DeclaringType
    fields = {str(f.FullName): f for f in owner.Fields if not f.IsStatic}
    bridges = {str(m.FullName): m for m in helper.Methods if m.IsStatic and m.IsPublic}
    _wrap_visibility(targets.pop("UpdateGameObjects"), bridges)
    create = Instruction.Create
    for method in _settings(module):
        il = method.Body.GetILProcessor()
        if str(method.Name) == "Refresh":
            anchor, = [i for i in method.Body.Instructions if i.OpCode == OpCodes.Ret]
            bridge = "HudAttach"
        else:
            apply, = [i for i in method.Body.Instructions if i.OpCode == OpCodes.Call and
                      str(i.Operand) == "System.Void SettingsDialog::ApplySettings()"]
            anchor, bridge = apply.Next, "HudCommit"
        il.InsertBefore(anchor, create(OpCodes.Ldarg_0))
        il.InsertBefore(anchor, create(OpCodes.Call, bridges[f"System.Void {HELPER}::{bridge}(SettingsDialog)"]))
    refresh, destroy, keyboard = _detail_methods(module)
    first = destroy.Body.Instructions[0]
    for ins in (create(OpCodes.Ldarg_0),
                create(OpCodes.Call, bridges[f"System.Void {HELPER}::DetailRelease(SelectionPanel)"])):
        destroy.Body.GetILProcessor().InsertBefore(first, ins)
    # The native toolbar uses the Center position minus one 30px cell as
    # the starting point for the remaining (conditional) action buttons.
    spacing, = [i for i in refresh.Body.Instructions if i.Offset == 0x087b and
                i.OpCode == OpCodes.Ldc_R4 and i.Operand == 30]
    spacing.OpCode, spacing.Operand = OpCodes.Ldarg_0, None
    refresh.Body.GetILProcessor().InsertAfter(spacing, create(OpCodes.Call,
        bridges[f"System.Single {HELPER}::DetailSpacing(SelectionPanel)"]))
    click = MethodDefinition("OnCimodPov", MethodAttributes.Private | MethodAttributes.HideBySig,
                             module.TypeSystem.Void)
    refresh.DeclaringType.Methods.Add(click)
    click.Parameters.Add(ParameterDefinition(module.TypeSystem.Boolean))
    for ins in (create(OpCodes.Ldarg_0), create(OpCodes.Ldarg_1),
                create(OpCodes.Call, bridges[f"System.Void {HELPER}::DetailClick(SelectionPanel,System.Boolean)"]),
                create(OpCodes.Ret)):
        click.Body.Instructions.Add(ins)
    first = keyboard.Body.Instructions[0]
    for ins in (create(OpCodes.Ldarg_0),
                create(OpCodes.Call, bridges[f"System.Boolean {HELPER}::ConsumeEscape(UnityEngine.KeyCode)"]),
                create(OpCodes.Brfalse, first), create(OpCodes.Ldc_I4_0), create(OpCodes.Ret)):
        keyboard.Body.GetILProcessor().InsertBefore(first, ins)
    # Add Unity messages only when the controller has no existing receiver.
    for name, bridge in CALLBACKS.items():
        method = MethodDefinition(name, MethodAttributes.Private | MethodAttributes.HideBySig,
                                  module.TypeSystem.Void)
        owner.Methods.Add(method)
        body = method.Body.Instructions
        end = create(OpCodes.Ret)
        if name == "OnApplicationFocus":
            method.Parameters.Add(ParameterDefinition(module.TypeSystem.Boolean))
            body.Add(create(OpCodes.Ldarg_1))
            body.Add(create(OpCodes.Brtrue, end))
        body.Add(create(OpCodes.Ldarg_0))
        body.Add(create(OpCodes.Call, bridges[f"System.Void {HELPER}::{bridge}(CameraController)"]))
        body.Add(end)
    prefixes = {
        "OnPreCull": (
            create(OpCodes.Ldarg_0),
            create(OpCodes.Ldarg_0),
            create(OpCodes.Ldfld, fields["GameState CameraController::m_gameState"]),
            create(OpCodes.Ldarg_0),
            create(OpCodes.Ldfld, fields["System.Object CameraController::m_centerObject"]),
            create(OpCodes.Call, bridges[f"System.Void {HELPER}::Before(CameraController,GameState,System.Object)"]),
        ),
        "OnPostRender": (
            create(OpCodes.Ldarg_0),
            create(OpCodes.Call, bridges[f"System.Void {HELPER}::After(CameraController)"]),
        ),
    }
    for name, method in targets.items():
        il = method.Body.GetILProcessor()
        first = method.Body.Instructions[0]
        if name in INPUT_HOOKS:
            prefixes[name] = (
                create(OpCodes.Ldarg_0),
                create(OpCodes.Call, bridges[f"System.Boolean {HELPER}::MotionConsumesInput(CameraController)"]),
                create(OpCodes.Brfalse, first),
                create(OpCodes.Ret),
            )
        for ins in prefixes[name]:
            il.InsertBefore(first, ins)


def _projection(module):
    methods = list(_targets(module).values()) + _settings(module)
    methods.extend(_detail_methods(module))
    methods.extend(m for m in module.GetType("SelectionPanel").Methods if str(m.Name) == "OnCimodPov")
    methods.extend(m for m in module.GetType("CameraController").Methods if str(m.Name) in CALLBACKS)
    for typ in module.GetTypes():
        if str(typ.FullName).split("/")[0] == HELPER:
            methods.extend(typ.Methods)
    return {str(m.FullName): method_digest(m) for m in methods}


def _provenance():
    # Developer builds only. The frozen editor never imports build tooling.
    from importlib import import_module
    sys.path.insert(0, str(ROOT))
    try:
        return import_module("tools.build_provenance")
    finally:
        sys.path.pop(0)


def _build(assembly, original, managed, *, make_blob=None):
    build_provenance = _provenance()
    # Use a private compiler reference even when the input filename is nonstandard.
    folder, record = build_provenance.begin(ROOT, "pov-" + uuid4().hex[:8])
    reference = folder / "Assembly-CSharp.dll"
    reference.write_bytes(original)
    runtime = folder / "PovCameraTemplate.dll"
    stage = folder / "PovCameraPatched.dll"
    deps = [managed / name for name in ("mscorlib.dll", "System.dll", "UnityEngine.dll",
                                       "Assembly-UnityScript-firstpass.dll", "Assembly-CSharp-firstpass.dll")]
    compiler = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"
    record.update(schema=1, original_sha256=_sha(original), source_sha256=_sha(SOURCE.read_bytes()),
                  sources={p.name: _sha(p.read_bytes()) for p in SOURCES},
                  dependencies={p.name: _sha(p.read_bytes()) for p in [*deps, CECIL, compiler]})
    subprocess.run([str(compiler), "/nologo", "/noconfig", "/nostdlib", "/target:library", "/codepage:65001",
                    "/optimize+", f"/out:{runtime}", *[f"/reference:{p}" for p in [*deps, reference]],
                    *map(str, SOURCES)], check=True)
    module = assembly.MainModule
    refs = [str(r) for r in module.AssemblyReferences]
    template = _load(runtime.read_bytes())
    try:
        _inject(module, template)
        expected = _projection(module)
        assembly.Write(str(stage))
    finally:
        template.Dispose()
    patched = stage.read_bytes()
    check = _load(patched)
    try:
        if refs != [str(r) for r in check.MainModule.AssemblyReferences]:
            raise RuntimeError("POV introduced a dependency")
        if _projection(check.MainModule) != expected:
            raise RuntimeError("POV roundtrip failed")
    finally:
        check.Dispose()
    record.update(runtime_sha256=_sha(runtime.read_bytes()), patched_sha256=_sha(patched))
    artifacts = [runtime, stage]
    if make_blob is not None:
        artifacts.append(make_blob(runtime, patched, record))
    build_provenance.finish(folder, record, artifacts)
    return patched, record


def install(source: Path, output: Path, managed: Path):
    """Compile the committed source, verify the merged DLL and emit a fresh pair."""
    _check_destination(output)
    original = source.read_bytes()
    assembly = _load(original)
    try:
        _check_original(assembly.MainModule)
        patched, record = _build(assembly, original, managed.resolve())
    finally:
        assembly.Dispose()
    output.parent.mkdir(parents=True, exist_ok=True)
    with _sidecar(output).open("x", encoding="utf-8") as meta:
        json.dump(record, meta, indent=2)
    try:
        with output.open("xb") as dst:
            dst.write(patched)
    except Exception:
        _sidecar(output).unlink()
        raise
    return record


def remove(source: Path, output: Path, original: Path):
    """Recover exactly the input bytes. Reject later edits to either DLL."""
    _check_destination(output)
    try:
        record = json.loads(_sidecar(source).read_text(encoding="utf-8"))
    except (OSError, ValueError) as exc:
        raise RuntimeError("Missing or invalid POV metadata") from exc
    pristine = original.read_bytes()
    if (not isinstance(record, dict) or record.get("schema") != 1 or
            record.get("patched_sha256") != _sha(source.read_bytes()) or
            record.get("original_sha256") != _sha(pristine)):
        raise RuntimeError("POV assembly or predecessor mismatch")
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open("xb") as dst:
        dst.write(pristine)
    return record


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    for name, option in (("install", "--managed"), ("remove", "--original")):
        command = commands.add_parser(name)
        command.add_argument("source", type=Path)
        command.add_argument("output", type=Path)
        command.add_argument(option, type=Path, required=True)
    args = parser.parse_args()
    if args.action == "install":
        install(args.source, args.output, args.managed)
    else:
        record = remove(args.source, args.output, args.original)
        print("Restored", record["original_sha256"])


if __name__ == "__main__":
    main()
