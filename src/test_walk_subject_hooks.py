"""Check actual native endpoint exits including upgrades and branch targets."""
import unittest
from pathlib import Path

from walk_timing_patch import _SUBJECT_WRITERS, _walk_subject_hooks

ROOT = Path(__file__).resolve().parents[1]


class SubjectWriters(unittest.TestCase):
    def test_native_exits(self):
        import clr
        clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from Mono.Cecil import (AssemblyDefinition, TypeDefinition, TypeAttributes,
                                MethodDefinition, MethodAttributes, ParameterDefinition)
        from Mono.Cecil.Cil import OpCodes
        assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
        self.addCleanup(assembly.Dispose)
        mod = assembly.MainModule
        helper = TypeDefinition('', 'CIM2WalkTiming', TypeAttributes.Public, mod.TypeSystem.Object)
        mod.Types.Add(helper)
        fn = MethodDefinition('WalkSubjectChanged', MethodAttributes.Public | MethodAttributes.Static,
                              mod.TypeSystem.Void)
        fn.Parameters.Add(ParameterDefinition(mod.GetType('ObjectData')))
        fn.Parameters.Add(ParameterDefinition(mod.TypeSystem.Int32))
        helper.Methods.Add(fn)
        with self.assertRaises(RuntimeError):
            _walk_subject_hooks(mod, helper)
        for _ in range(2):
            _walk_subject_hooks(mod, helper, install=True)
            _walk_subject_hooks(mod, helper)
        self.assertEqual({v[3] & 7 for v in _SUBJECT_WRITERS}, {1, 2, 4})
        methods = mod.GetType('BuildingData').Methods
        update = next(m for m in methods if m.Name == 'UpdatePosition')
        ret = next(i for i in update.Body.Instructions if i.OpCode == OpCodes.Ret)
        ret.Previous.Previous.OpCode = OpCodes.Ldc_I4_1
        with self.assertRaises(RuntimeError):
            _walk_subject_hooks(mod, helper)


if __name__ == '__main__':
    unittest.main()
