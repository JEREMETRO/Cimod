"""Verify lifecycle-safe lookup of the actual merged HiDPI label tables on Unity Mono."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
MANAGED = Path(os.environ.get(
    "CIM2_MANAGED_ROOT",
    r"D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed",
))
MONO = ROOT / "data/runtime64/files/CIM2_Data/Mono/mono.dll"
CSC = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"
INTERFACE = "System.Collections.IEqualityComparer"


def identity_comparer(module):
    helper = module.GetType("CIM2HiDpiV1")
    comparers = [nested for nested in helper.NestedTypes if str(nested.Name) == "FontLabelIdentityComparer"]
    if len(comparers) != 1:
        raise AssertionError("Missing or ambiguous label reference comparer in merged helper")
    return comparers[0]


def mono_host(assembly, harness):
    """Run in a separate process so a Mono assertion cannot take down the runner."""
    import ctypes

    mono = ctypes.CDLL(str(MONO))
    mono.mono_set_assemblies_path.argtypes = [ctypes.c_char_p]
    mono.mono_set_assemblies_path.restype = None
    mono.mono_set_assemblies_path(os.fsencode(MANAGED))
    mono.mono_jit_init_version.argtypes = [ctypes.c_char_p, ctypes.c_char_p]
    mono.mono_jit_init_version.restype = ctypes.c_void_p
    domain = mono.mono_jit_init_version(b"CIM2 label identity", b"v2.0.50727")
    assert domain, "Unity Mono could not initialize the test domain"
    mono.mono_domain_assembly_open.argtypes = [ctypes.c_void_p, ctypes.c_char_p]
    mono.mono_domain_assembly_open.restype = ctypes.c_void_p
    managed_harness = mono.mono_domain_assembly_open(domain, os.fsencode(harness))
    assert managed_harness, "Unity Mono could not load the label fixture"
    argv = (ctypes.c_char_p * 2)(os.fsencode(harness), os.fsencode(assembly))
    mono.mono_jit_exec.argtypes = [
        ctypes.c_void_p, ctypes.c_void_p, ctypes.c_int, ctypes.POINTER(ctypes.c_char_p)
    ]
    mono.mono_jit_exec.restype = ctypes.c_int
    return mono.mono_jit_exec(domain, managed_harness, len(argv), argv)


def metadata_error(module):
    try:
        comparer = identity_comparer(module)
    except AssertionError as error:
        return str(error)
    interfaces = [str(entry.InterfaceType.FullName) for entry in comparer.Interfaces]
    if interfaces != [INTERFACE]:
        return f"Merged label comparer implements {interfaces}, expected {[INTERFACE]}"
    overrides = sorted(str(override.FullName) for method in comparer.Methods for override in method.Overrides)
    expected = [
        f"System.Boolean {INTERFACE}::Equals(System.Object,System.Object)",
        f"System.Int32 {INTERFACE}::GetHashCode(System.Object)",
    ]
    if overrides != expected:
        return f"Merged label comparer method mappings differ: {overrides}"
    return None


def check_invalid_contracts(assembly):
    from Mono.Cecil import AssemblyDefinition, TypeReference
    from hidpi_patch import read_component_info

    accepted = []
    for attack in ("wrong interface", "wrong explicit override"):
        reread = AssemblyDefinition.ReadAssembly(str(assembly))
        try:
            module = reread.MainModule
            comparer = identity_comparer(module)
            if attack == "wrong interface":
                interface, = list(comparer.Interfaces)
                original = interface.InterfaceType
                interface.InterfaceType = TypeReference(
                    "System.Collections", "IComparer", module, original.Scope
                )
                assert comparer.Interfaces.Count == 1 and comparer.HasInterfaces
            else:
                equals, = [method for method in comparer.Methods if str(method.Name).endswith(".Equals")]
                hash_code, = [method for method in comparer.Methods if str(method.Name).endswith(".GetHashCode")]
                equals.Overrides[0] = hash_code.Overrides[0]
                assert equals.Overrides.Count == 1 and equals.HasOverrides
            assert metadata_error(module), f"Test did not alter the comparer contract: {attack}"
            try:
                read_component_info(module)
            except RuntimeError:
                print(f"PASS rejects {attack}")
            else:
                accepted.append(attack)
        finally:
            reread.Dispose()
    if accepted:
        raise AssertionError("HiDPI accepted modified comparer metadata: " + ", ".join(accepted))


def run():
    import clr

    clr.AddReference(str(ROOT / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
    from Mono.Cecil import AssemblyDefinition
    from hidpi_patch import apply, read_component_info

    # Use the host's temporary directory to avoid a second game artifact in the workspace.
    with tempfile.TemporaryDirectory(prefix="cim2-label-identity-") as directory:
        scratch = Path(directory)
        assembly = scratch / "Assembly-CSharp.dll"
        harness = scratch / "LabelIdentity.exe"
        native = AssemblyDefinition.ReadAssembly(str(ROOT / "data/test_Assembly-CSharp.dll"))
        try:
            apply(native.MainModule, {"enabled": True})
            native.Write(str(assembly))
        finally:
            native.Dispose()
        reread = AssemblyDefinition.ReadAssembly(str(assembly))
        try:
            assert read_component_info(reread.MainModule) == {"enabled": True, "requires_upgrade": False}
            structural_problem = metadata_error(reread.MainModule)
        finally:
            reread.Dispose()
        subprocess.run([
            str(CSC), "/nologo", "/noconfig", "/nostdlib+",
            f"/out:{harness}", f"/reference:{MANAGED / 'mscorlib.dll'}",
            str(ROOT / "src/hidpi_label_identity_harness.cs"),
        ], check=True, timeout=30)
        behavioral = subprocess.run(
            [sys.executable, __file__, "--mono-host", str(assembly), str(harness)],
            timeout=30,
        )
        failures = [structural_problem] if structural_problem else []
        if behavioral.returncode != 0:
            failures.append(f"Unity Mono label cache lifecycle failed with exit code {behavioral.returncode}")
        if failures:
            raise AssertionError("\n".join(failures))
        check_invalid_contracts(assembly)
    print("PASS merged label cache comparer metadata and lifecycle on Unity Mono")


if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] == "--mono-host":
        raise SystemExit(mono_host(Path(sys.argv[2]), Path(sys.argv[3])))
    run()
