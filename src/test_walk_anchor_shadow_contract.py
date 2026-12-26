"""Prove native anchor capture authorization without changing or building a game DLL."""
import hashlib
import json
import os
import subprocess
import tempfile
from pathlib import Path
import unittest

import clr

from autosave_patch import fingerprint
from walk_timing_patch import (
    _NATIVE_ANCHOR_SHADOW_INPUTS,
    _configure_native_anchor_shadow,
    _native_anchor_shadow_marker,
)

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition, MethodAttributes, MethodDefinition, TypeAttributes, TypeDefinition
from Mono.Cecil.Cil import Instruction, OpCodes


def known_method(module, owner, name, argument):
    return next(method for method in module.GetType(owner).Methods if str(method.Name) == name
                and method.HasBody and any(str(p.ParameterType.FullName) == argument for p in method.Parameters))


def digest(method):
    return hashlib.sha256(json.dumps(fingerprint(method), sort_keys=True).encode()).hexdigest()


class NativeAnchorShadowContract(unittest.TestCase):
    def test_private_overlay_keeps_independent_sweep_off_all_shadow_paths(self):
        path = Path('src/runtime/TransitBuildingWalk.cs')
        overlay = ROOT/'tools/probes/zero_walk/building-audit-native.patch'
        with tempfile.TemporaryDirectory() as folder:
            original = Path(folder)/path
            original.parent.mkdir(parents=True)
            original.write_bytes((ROOT/path).read_bytes())
            subprocess.run(['git','apply',str(overlay)],cwd=folder,
                           env=dict(os.environ,GIT_CEILING_DIRECTORIES=folder),check=True)
            text = original.read_text(encoding='utf-8')
        self.assertIn('if(!standaloneNative && !loading && !local && World.RuntimeRoadEdited && !AdvanceRemovalCopy',text)
        self.assertIn('if(!standaloneNative && anchorSpatial!=null && !AdvanceRemovalGrid',text)
        self.assertIn('if(!standaloneNative && !local && (loading || World.RuntimeRoadEdited) && anchorSpatial==null',text)
        self.assertEqual(text.count('if(!standaloneNative)RememberBuildingAccessUser'),2)
        terminal = text.index('if(standaloneNative){')
        publish = text.index('PublishAnchorSpatial(World,anchorSpatial)')
        self.assertIn('Published=true;return Ready;',text[terminal:publish])

    def test_stock_bounds_are_authorized_without_touching_native_il(self):
        assembly = AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
        self.addCleanup(assembly.Dispose)
        module = assembly.MainModule
        helper = TypeDefinition('', 'CIM2WalkTiming', TypeAttributes.Public, module.TypeSystem.Object)
        module.Types.Add(helper)
        self.assertFalse(_configure_native_anchor_shadow(module, helper))
        helper.Methods.Add(MethodDefinition('ObserveNativeAnchorRange', MethodAttributes.Static, module.TypeSystem.Void))

        original = []
        for owner, name, argument, hash_expected in _NATIVE_ANCHOR_SHADOW_INPUTS:
            method = known_method(module, owner, name, argument)
            self.assertEqual(len(hash_expected), 64)
            self.assertEqual(digest(method), hash_expected)
            original.append((method, hash_expected))
        self.assertTrue(_configure_native_anchor_shadow(module, helper))
        self.assertTrue(_configure_native_anchor_shadow(module, helper))
        markers = [field for field in helper.Fields if _native_anchor_shadow_marker(field)]
        self.assertEqual(len(markers), 1)
        self.assertTrue(bool(markers[0].Constant))
        self.assertTrue(all(digest(method) == expected for method, expected in original))

        method = original[1][0]
        method.Body.GetILProcessor().InsertBefore(method.Body.Instructions[0], Instruction.Create(OpCodes.Nop))
        changed = digest(method)
        self.assertFalse(_configure_native_anchor_shadow(module, helper))
        self.assertFalse(any(_native_anchor_shadow_marker(field) for field in helper.Fields))
        self.assertEqual(digest(method), changed)


if __name__ == '__main__':
    unittest.main()
