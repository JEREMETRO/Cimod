"""Verify the actual merged scalar-key font caches on the original Unity Mono."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile

import clr

ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "src"
MANAGED = Path(os.environ.get(
    "CIM2_MANAGED_ROOT",
    r"D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed",
))
CSC = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"

clr.AddReference(str(ROOT / "data/Mono.Cecil/lib/net40/Mono.Cecil.dll"))
from Mono.Cecil import AssemblyDefinition
from Mono.Cecil.Cil import OpCodes

from hidpi_patch import apply, read_component_info


def check_scalar_caches(module):
    helper = module.GetType("CIM2HiDpiV1")
    for owner, cache_type, key_type, value_type in (
        ("FontNaturalCache", "FontNaturalMetric", "System.Char", "FontLayoutMetric"),
        ("HudAtlasUse", "HudEntry", "System.Int32", "HudGlyphUse"),
    ):
        cache, = [item for item in helper.NestedTypes if str(item.Name) == owner]
        glyphs, = [field for field in cache.Fields if str(field.Name) == "glyphs"]
        assert str(glyphs.FieldType.FullName) == (
            f"System.Collections.Generic.Dictionary`2<{key_type},CIM2HiDpiV1/{value_type}>"
        ), f"{owner} must retain its strongly typed cache"

        lookup, = [method for method in helper.Methods if str(method.Name) == cache_type]
        instructions = list(lookup.Body.Instructions)
        hits = [instruction for instruction in instructions
                if instruction.OpCode == OpCodes.Callvirt and str(instruction.Operand.Name) == "TryGetValue"]
        assert len(hits) == 1 and hits[0].Operand.DeclaringType.FullName == glyphs.FieldType.FullName
        assert not any(instruction.OpCode in (OpCodes.Box, OpCodes.Unbox, OpCodes.Unbox_Any)
                       for instruction in instructions), f"{cache_type} uses boxed cache keys or values"


def main():
    with tempfile.TemporaryDirectory(prefix="cim2-glyph-cache-") as directory:
        workspace = Path(directory)
        installed = workspace / "Assembly-CSharp.dll"
        harness = workspace / "GlyphCache.exe"
        assembly = AssemblyDefinition.ReadAssembly(str(ROOT / "data/test_Assembly-CSharp.dll"))
        try:
            apply(assembly.MainModule, {"enabled": True})
            assembly.Write(str(installed))
        finally:
            assembly.Dispose()

        reread = AssemblyDefinition.ReadAssembly(str(installed))
        try:
            assert read_component_info(reread.MainModule) == {"enabled": True, "requires_upgrade": False}
            check_scalar_caches(reread.MainModule)
        finally:
            reread.Dispose()

        subprocess.run([
            str(CSC), "/nologo", "/noconfig", "/nostdlib+",
            f"/out:{harness}", f"/reference:{MANAGED / 'mscorlib.dll'}",
            str(SRC / "hidpi_glyph_cache_harness.cs"),
        ], check=True, timeout=30)
        subprocess.run([
            sys.executable, str(SRC / "test_hidpi_label_identity.py"), "--mono-host",
            str(installed), str(harness),
        ], check=True, timeout=30)
    print("PASS merged metric and HUD glyph caches use typed lookups without boxing")


if __name__ == "__main__":
    main()
