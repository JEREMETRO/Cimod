"""Splitting native flows must neither omit nor repeat original test methods."""
import ast
from collections import Counter
from pathlib import Path
from validation_manifest import TESTS

root = Path(__file__).resolve().parent
groups = {
    'test_editor_transactions.py': ('TransactionTests',),
    'test_stage_ui_integration.py': ('StageWidgetTests', 'StageFileTests'),
    'test_stage_independence.py': ('StageIndependenceTests',),
    'test_ui_autosave_file.py': ('AutosaveFileTests',),
}
expected = {}
classes = {}
for filename, names in groups.items():
    tree = ast.parse((root / filename).read_text(encoding='utf-8'))
    for node in tree.body:
        if isinstance(node, ast.ClassDef) and node.name in names:
            methods = [node.name + '.' + method.name for method in node.body
                       if isinstance(method, ast.FunctionDef) and method.name.startswith('test_')]
            classes[node.name] = methods
            expected.update({name: 1 for name in methods})

actual = Counter()
for filename in TESTS:
    tree = ast.parse((root / filename).read_text(encoding='utf-8'))
    for node in ast.walk(tree):
        if not isinstance(node, ast.Call):
            continue
        for keyword in node.keywords:
            if keyword.arg != 'defaultTest':
                continue
            selection = ast.literal_eval(keyword.value)
            for name in (selection,) if isinstance(selection, str) else selection:
                if name in classes:
                    actual.update(classes[name])
                elif name in expected:
                    actual[name] += 1
assert actual == Counter(expected), (
    'Native test methods must each appear in exactly one registered process',
    Counter(expected) - actual, actual - Counter(expected))
print('PASS split native case registration:', len(expected), 'original methods, each exactly once')
