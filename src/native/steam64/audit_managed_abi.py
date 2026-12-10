"""Compare ManagedSteam ABI metadata without loading or executing either DLL.

This is a rejection/audit tool, not a proof of native or Steam compatibility.
Requires pythonnet and a separately supplied Mono.Cecil assembly.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path


def _walk(types):
    for item in types:
        yield item
        yield from _walk(item.NestedTypes)


def _marshal(item):
    if not item.HasMarshalInfo:
        return None
    info = item.MarshalInfo
    return {key: str(getattr(info, key)) for key in
            ("NativeType", "ElementType", "Size", "SizeParameterIndex", "SizeParameterMultiplier")
            if hasattr(info, key)}


def _signature(method):
    return {
        "return_type": str(method.ReturnType.FullName),
        "return_marshal": _marshal(method.MethodReturnType),
        "parameters": [{"type": str(p.ParameterType.FullName),
                        "attributes": str(p.Attributes), "marshal": _marshal(p)}
                       for p in method.Parameters],
    }


def snapshot(path: Path, cecil: Path) -> dict:
    # Cecil parses ECMA-335 metadata; Assembly.Load/LoadFrom are deliberately absent.
    import clr
    clr.AddReference(str(cecil.resolve(strict=True)))
    from Mono.Cecil import AssemblyDefinition

    resolved = path.resolve(strict=True)
    assembly = AssemblyDefinition.ReadAssembly(str(resolved))
    try:
        result = {
            "sha256": hashlib.sha256(resolved.read_bytes()).hexdigest(),
            "identity": str(assembly.Name.FullName),
            "module_attributes": str(assembly.MainModule.Attributes),
            "interface_id": None, "pinvokes": {}, "layouts": {},
            "delegates": {}, "callback_ids": {},
        }
        for item in _walk(assembly.MainModule.Types):
            name = str(item.FullName)
            if name == "ManagedSteam.Constants/VersionInfo":
                for field in item.Fields:
                    if str(field.Name) == "InterfaceID" and field.HasConstant:
                        result["interface_id"] = int(field.Constant)
            if item.IsEnum and str(item.Name) in {
                "CallbackID", "ResultID", "GameServerCallbackID", "GameServerResultID"
            }:
                result["callback_ids"][name] = {
                    str(field.Name): int(field.Constant)
                    for field in item.Fields if field.HasConstant
                }
            if item.IsValueType and not item.IsEnum:
                result["layouts"][name] = {
                    "sequential": bool(item.IsSequentialLayout),
                    "explicit": bool(item.IsExplicitLayout),
                    "packing": int(item.PackingSize), "size": int(item.ClassSize),
                    "fields": [{"type": str(field.FieldType.FullName),
                                "offset": int(field.Offset), "marshal": _marshal(field)}
                               for field in item.Fields if not field.IsStatic],
                }
            if item.BaseType and str(item.BaseType.FullName) == "System.MulticastDelegate":
                result["delegates"][name] = {
                    "attributes": [{"type": str(a.AttributeType.FullName),
                                    "arguments": [str(v.Value) for v in a.ConstructorArguments]}
                                   for a in item.CustomAttributes],
                    "invoke": [_signature(m) for m in item.Methods if str(m.Name) == "Invoke"],
                }
            for method in item.Methods:
                if method.IsPInvokeImpl:
                    key = str(method.PInvokeInfo.Module.Name) + "!" + str(method.PInvokeInfo.EntryPoint)
                    if key in result["pinvokes"]:
                        raise ValueError("Duplicate P/Invoke contract key: " + key)
                    result["pinvokes"][key] = {
                        "calling_attributes": str(method.PInvokeInfo.Attributes),
                        **_signature(method),
                    }
        return result
    finally:
        assembly.Dispose()


def compare(baseline: dict, candidate: dict) -> dict:
    differences = {}
    for category in ("pinvokes", "layouts", "delegates", "callback_ids"):
        old, new = baseline[category], candidate[category]
        differences[category] = {
            "missing": sorted(old.keys() - new.keys()),
            "added": sorted(new.keys() - old.keys()),
            "changed": [{"name": name, "baseline": old[name], "candidate": new[name]}
                        for name in sorted(old.keys() & new.keys()) if old[name] != new[name]],
        }
    rejected = baseline["interface_id"] != candidate["interface_id"] or any(
        data["missing"] or data["changed"] for data in differences.values()
    )
    return {
        "scope": "Static managed ABI metadata only; neither target DLL was executed.",
        "status": "managed_contract_mismatch" if rejected else "managed_metadata_matches",
        "steam_64bit_supported": False,
        "runtime_validation_required": True,
        "baseline_sha256": baseline["sha256"], "candidate_sha256": candidate["sha256"],
        "baseline_interface_id": baseline["interface_id"],
        "candidate_interface_id": candidate["interface_id"],
        "differences": differences,
        "limits": [
            "Metadata equality does not verify a native implementation or x64 layout sizes.",
            "Game-facing managed API compatibility, SDK interfaces and native exports remain separate gates.",
            "Steam entitlement, callback dispatch, workshop and multiplayer need real runtime evidence.",
        ],
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("--cecil", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    output = args.output.resolve()
    if output in {args.baseline.resolve(), args.candidate.resolve(), args.cecil.resolve()}:
        parser.error("output must not overwrite an input")
    if output.exists():
        parser.error("output already exists; choose a fresh evidence path")
    result = compare(snapshot(args.baseline, args.cecil), snapshot(args.candidate, args.cecil))
    with output.open("x", encoding="utf-8") as stream:
        json.dump(result, stream, ensure_ascii=False, indent=2)
        stream.write("\n")
    print(json.dumps({"status": result["status"], "steam_64bit_supported": False,
                      "difference_counts": {key: {kind: len(value) for kind, value in row.items()}
                                            for key, row in result["differences"].items()}}, indent=2))
    return 2 if result["status"] == "managed_contract_mismatch" else 0


if __name__ == "__main__":
    raise SystemExit(main())
