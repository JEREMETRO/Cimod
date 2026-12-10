"""Actual IL installation, roundtrip, independent repairs and tamper rejection."""
import base64
import hashlib
from pathlib import Path
import clr

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition, FieldAttributes, MethodDefinition, MethodAttributes
from Mono.Cecil.Cil import Instruction as I, OpCodes as O
from object_display_patch import (HELPER, MAP_STATE, _install_batch, _set_map_enabled,
                                  _template, inspect, needs_upgrade, set_enabled)
from object_display_blob import SOURCE_SHA256
from simulation_optimization_import import merge_helper
from simulation_optimization import method_digest
from ui_mesh_patch import install_ui_mesh_capacity, remove_ui_mesh_capacity, ui_mesh_capacity_enabled

for name, digest in SOURCE_SHA256.items():
    assert hashlib.sha256((ROOT / 'src/runtime' / name).read_bytes()).hexdigest() == digest

def fresh():
    return AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))

def methods(module):
    return {str(m.FullName): method_digest(m) for t in module.Types if str(t.FullName) != HELPER
            for m in t.Methods if m.HasBody}

def map_field(module):
    field, = [f for f in module.GetType('MapLinesWidget').Fields if str(f.Name) == MAP_STATE]
    return field

def reject(module):
    try:
        inspect(module)
    except RuntimeError:
        pass
    else:
        raise AssertionError('tampered runtime accepted')

out = ROOT / 'jobs/test_workspace/object-display-patch'
out.mkdir(parents=True, exist_ok=True)
checks = 0
for ui in (False, True):
    a = fresh()
    try:
        if ui:
            install_ui_mesh_capacity(a.MainModule)
        before = methods(a.MainModule)
        assert not inspect(a.MainModule)
        assert not set_enabled(a.MainModule, False)
        assert set_enabled(a.MainModule, True)
        assert inspect(a.MainModule)
        assert not set_enabled(a.MainModule, True)
        after = methods(a.MainModule)
        affected = lambda key: any(owner in key for owner in (
            ' UIPanel::Fill(', ' MapLinesWidget::OnFill(', ' MapLinesWidget::OnUpdate(',
            ' MapLinesWidget::set_lines('))
        assert {k: v for k, v in after.items() if not affected(k)} == {
            k: v for k, v in before.items() if not affected(k)}
        added = map_field(a.MainModule)
        assert added.IsPrivate and str(added.FieldType.FullName) == 'System.Object'
        target = out / ('with-ui.dll' if ui else 'alone.dll')
        a.Write(str(target))
        b = AssemblyDefinition.ReadAssembly(str(target))
        try:
            assert inspect(b.MainModule)
            assert ui_mesh_capacity_enabled(b.MainModule) is ui
            assert set_enabled(b.MainModule, False)
            assert methods(b.MainModule) == before
            assert not any(str(f.Name) == MAP_STATE for f in b.MainModule.GetType('MapLinesWidget').Fields)
            if ui:
                remove_ui_mesh_capacity(b.MainModule)
            assert not inspect(b.MainModule)
        finally:
            b.Dispose()
        checks += 10
    finally:
        a.Dispose()

for mutation in ('helper-body', 'extra-call', 'fill-body', 'orphan-hook',
                 'map-field-access', 'map-hook-branch', 'map-foreign-access'):
    a = fresh()
    try:
        set_enabled(a.MainModule, True)
        runtime = next(t for t in a.MainModule.Types if str(t.Name) == HELPER)
        if mutation == 'helper-body':
            submit = next(m for m in runtime.Methods if str(m.Name) == 'Submit')
            submit.Body.Instructions.Clear(); submit.Body.Instructions.Add(I.Create(O.Ret))
        elif mutation == 'extra-call':
            owner = next(t for t in a.MainModule.Types if str(t.Name) == 'UIPanel')
            foreign = MethodDefinition('Foreign', MethodAttributes.Public | MethodAttributes.Static, a.MainModule.TypeSystem.Void)
            owner.Methods.Add(foreign)
            foreign.Body.Instructions.Add(I.Create(O.Ldnull))
            foreign.Body.Instructions.Add(I.Create(O.Call, next(m for m in runtime.Methods if str(m.Name) == 'Register')))
            foreign.Body.Instructions.Add(I.Create(O.Ret))
        elif mutation == 'fill-body':
            fill = next(m for t in a.MainModule.Types if str(t.Name) == 'UIPanel' for m in t.Methods if str(m.Name) == 'Fill')
            fill.Body.Instructions.Insert(0, I.Create(O.Nop))
        elif mutation == 'orphan-hook':
            a.MainModule.Types.Remove(runtime)
        elif mutation == 'map-field-access':
            map_field(a.MainModule).Attributes = FieldAttributes.Public
        elif mutation == 'map-hook-branch':
            setter = next(m for m in a.MainModule.GetType('MapLinesWidget').Methods
                          if str(m.Name) == 'set_lines')
            bridge = next(i for i in setter.Body.Instructions
                          if str(getattr(i.Operand, 'Name', '')) == 'DeferMapLines')
            bridge.Next.OpCode = O.Brfalse
        else:
            owner = a.MainModule.GetType('UIPanel')
            foreign = MethodDefinition('ForeignMapState', MethodAttributes.Public | MethodAttributes.Static,
                                       a.MainModule.TypeSystem.Void)
            owner.Methods.Add(foreign)
            for op in (I.Create(O.Ldnull), I.Create(O.Ldfld, map_field(a.MainModule)),
                       I.Create(O.Pop), I.Create(O.Ret)):
                foreign.Body.Instructions.Add(op)
        reject(a.MainModule)
        checks += 1
    finally:
        a.Dispose()
print(f'Object display actual IL: {checks} install/restore/coexistence/tamper checks passed')

for version, enable in ((version, enable) for version in (1, 2, 3) for enable in (False, True)):
    a = fresh()
    try:
        before = methods(a.MainModule)
        # Construct a historical installation from an independently pinned
        # template and the then-current native cap and batch hooks.
        legacy, stream = _template(version)
        try:
            helper = merge_helper(a.MainModule, legacy, HELPER)
        finally:
            legacy.Dispose()
            stream.Dispose()
        _install_batch(a.MainModule, helper)
        _set_map_enabled(a.MainModule, version != 1)
        legacy_file = out / ('legacy-upgrade.dll' if enable else 'legacy-remove.dll')
        a.Write(str(legacy_file))
        a.Dispose()
        a = AssemblyDefinition.ReadAssembly(str(legacy_file))
        assert inspect(a.MainModule)
        assert needs_upgrade(a.MainModule)
        assert set_enabled(a.MainModule, enable)
        assert inspect(a.MainModule) is enable
        assert not needs_upgrade(a.MainModule)
        if enable:
            assert not set_enabled(a.MainModule, True)
            assert set_enabled(a.MainModule, False)
        assert methods(a.MainModule) == before
    finally:
        a.Dispose()
print('PASS pinned previous object-display helper removal and upgrade preserve native methods')
