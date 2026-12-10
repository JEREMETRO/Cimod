"""Proof reuse is confined to one immutable, disposable inspection."""
import unittest
from managed_inspection import proof_scope, read_proof


class ProofScopeTests(unittest.TestCase):
    def test_service_inspects_in_one_read_scope_and_releases_it_on_error(self):
        from contextlib import contextmanager
        from pathlib import Path
        from unittest.mock import Mock, patch
        from application.editor_service import EditorService, OperationError
        from autosave_editor import _read_runtime

        editor = Mock()
        editor._runtime_inspection_module = None
        module = object()
        readers = []

        @contextmanager
        def session(opened_editor):
            self.assertIs(opened_editor, editor)
            editor._runtime_inspection_module = module
            try:
                yield
            finally:
                editor._runtime_inspection_module = None

        def read():
            self.assertIs(editor._runtime_inspection_module, module)
            readers.append(_read_runtime(editor, lambda current: current))

        def fail():
            read()
            raise ValueError('controlled')

        editor.game_fix_settings.side_effect = read
        editor.autosave_settings.side_effect = fail
        path = Path('Assembly-CSharp.dll')
        with (
            patch('application.editor_service._identity'),
            patch('application.editor_service.AssemblyEditor', return_value=editor),
            patch('application.simulation_context.prepare_inspection'),
            patch('managed_inspection.runtime_inspection', side_effect=session) as scoped,
            self.assertLogs('application.editor_service', level='ERROR'),
            self.assertRaises(OperationError),
        ):
            EditorService(path.parent).inspect(path)

        scoped.assert_called_once_with(editor)
        self.assertEqual(readers, [module, module])
        self.assertIsNone(editor._runtime_inspection_module)
        editor.close.assert_called_once_with()

    def test_reuses_success_only_for_same_reader_and_module(self):
        calls=[]
        @read_proof
        def first(module):
            calls.append(module)
            return {'count':len(calls)}
        @read_proof
        def second(module): return {'other':True}
        a,b=object(),object()
        with proof_scope():
            result=first(a)
            result['count']=999
            self.assertEqual(first(a),{'count':1})
            self.assertEqual(first(b),{'count':2})
            self.assertEqual(second(a),{'other':True})
        self.assertEqual(len(calls),2)
        first(a)
        with proof_scope(): first(a)
        self.assertEqual(len(calls),4)

    def test_error_and_later_mutation_are_revalidated(self):
        state={'valid':False}
        @read_proof
        def validate(module):
            if not state['valid']: raise ValueError('modified IL')
            return True
        with proof_scope():
            with self.assertRaises(ValueError):validate(None)
            state['valid']=True
            self.assertTrue(validate(None))
        state['valid']=False
        with self.assertRaises(ValueError):validate(None)
        with proof_scope():
            with self.assertRaises(ValueError):validate(None)

    def test_nested_scope_does_not_share_proofs(self):
        calls=[]
        @read_proof
        def validate(module): calls.append(module);return True
        a=object()
        with proof_scope():
            validate(a)
            with proof_scope():validate(a)
            validate(a)
        self.assertEqual(len(calls),2)

    def test_method_candidates_preserve_markers_and_metadata_references(self):
        from pathlib import Path
        import clr
        root=Path(__file__).resolve().parents[1]
        clr.AddReference(str(root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
        from Mono.Cecil import AssemblyDefinition, MethodDefinition, MethodAttributes
        from Mono.Cecil.Cil import Instruction, OpCodes
        from managed_inspection import candidate_methods
        assembly=AssemblyDefinition.ReadAssembly(str(root/'data/test_Assembly-CSharp.dll'))
        try:
            module=assembly.MainModule
            owner=next(t for t in module.Types if str(t.Name)=='GameState')
            method=MethodDefinition('UnexpectedMarker',MethodAttributes.Public,module.TypeSystem.Void)
            method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldstr,'CIM2_AUTOSAVE_BEGIN'))
            method.Body.Instructions.Add(Instruction.Create(OpCodes.Pop))
            method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))
            owner.Methods.Add(method)
            self.assertIn(method,candidate_methods(module,'CIM2_AUTOSAVE_BEGIN'))
            method.Body.Instructions[0].Operand='ordinary text'
            self.assertNotIn(method,candidate_methods(module,'CIM2_AUTOSAVE_BEGIN'))
            method.ReturnType=owner
            self.assertIn(method,candidate_methods(module,'GameState'))
        finally:assembly.Dispose()

    def test_editor_shares_one_module_then_releases_it_on_error(self):
        from pathlib import Path
        import shutil, tempfile
        from assembly_editor import AssemblyEditor
        from autosave_editor import _read_runtime
        from managed_inspection import runtime_inspection
        root=Path(__file__).resolve().parents[1]
        folder=root/'jobs/test_workspace/managed-inspection'
        folder.mkdir(parents=True,exist_ok=True)
        temporary=tempfile.TemporaryDirectory(dir=folder)
        self.addCleanup(temporary.cleanup)
        target=Path(temporary.name)/'Assembly-CSharp.dll'
        shutil.copy2(root/'data/test_Assembly-CSharp.dll',target)
        editor=AssemblyEditor(target)
        try:
            with self.assertRaisesRegex(ValueError,'controlled'):
                with runtime_inspection(editor):
                    first=_read_runtime(editor,lambda m:m)
                    second=_read_runtime(editor,lambda m:m)
                    self.assertEqual(first,second)
                    raise ValueError('controlled')
            self.assertIsNone(editor._runtime_inspection_module)
            with runtime_inspection(editor):
                self.assertNotEqual(first,_read_runtime(editor,lambda m:m))
        finally:editor.close()


if __name__=='__main__':unittest.main(verbosity=2)
