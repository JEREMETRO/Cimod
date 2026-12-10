"""Actual IL roundtrip, legacy upgrade, precise scope and map tamper rejection."""
from pathlib import Path
import json
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'src'))
import clr
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition, FieldAttributes
from Mono.Cecil.Cil import Instruction as I, OpCodes as O
from System import Int32
from simulation_optimization import method_digest, walk
from simulation_optimization_import import merge_helper
import object_display_patch as patch
from ui_mesh_patch import install_ui_mesh_capacity, ui_mesh_capacity_enabled

OUT = ROOT / 'jobs/minimap-display-20261104/regression'
ON_FILL = ('System.Void MapLinesWidget::OnFill(BetterList`1<UnityEngine.Vector3>,'
           'BetterList`1<UnityEngine.Vector2>,BetterList`1<UnityEngine.Color>)')
EXPECTED_HOOKS = {
    'System.Void UIPanel::Fill(UnityEngine.Material)': ('Submit', 'Retire'),
    'System.Void MapLinesWidget::set_lines(LineData[])': ('DeferMapLines',),
    'System.Boolean MapLinesWidget::OnUpdate()': ('MapLinesChanged', 'MapLinesChanged'),
    ON_FILL: ('BeforeMapFill', 'AfterMapFill', 'AfterMapFill'),
}
EXPECTED_STATE = 'System.Object MapLinesWidget::CIM2_MapLineSnapshot'


def fresh():
    return AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))


def native_types(module):
    return walk(t for t in module.Types if str(t.FullName) != patch.HELPER)


def methods(module):
    return {str(m.FullName): method_digest(m) for t in native_types(module) for m in t.Methods if m.HasBody}


def fields(module):
    return {str(f.FullName): int(f.Attributes) for t in native_types(module) for f in t.Fields}


def install_legacy_map(module, version):
    """Build an old installation from its pinned helper and original two panel hooks."""
    assert version in (1, 2, 3)
    template, stream = patch._template(version)
    try:
        runtime = merge_helper(module, template, patch.HELPER)
    finally:
        template.Dispose()
        stream.Dispose()
    patch._install_batch(module, runtime)
    if version != 1:
        assert patch._set_map_enabled(module, True)
    assert patch._version(module) == version
    assert patch._map_version(module) == int(version != 1)


def reject(module):
    try:
        patch.inspect(module)
    except RuntimeError:
        return
    raise AssertionError('tampered map accepted')


if __name__ == '__main__':
    OUT.mkdir(parents=True, exist_ok=True)
    checks = 0
    for ui, old_version in ((False, 1), (True, 3)):
        assembly = fresh()
        legacy = fresh()
        try:
            module = assembly.MainModule
            if ui:
                install_ui_mesh_capacity(module)
                install_ui_mesh_capacity(legacy.MainModule)
            before, before_fields = methods(module), fields(module)
            assert not patch.inspect(module)
            assert not patch.needs_upgrade(module)
            assert not patch.set_enabled(module, False)
            assert patch.set_enabled(module, True)
            assert patch.inspect(module) and not patch.needs_upgrade(module)
            after, after_fields = methods(module), fields(module)
            assert after.keys() == before.keys(), 'resolution is inline, with no added native method'
            assert {name for name in before if before[name] != after[name]} == EXPECTED_HOOKS.keys()
            assert after_fields == dict(before_fields, **{EXPECTED_STATE: int(FieldAttributes.Private)})
            for owner in ('UIPanel', 'MapLinesWidget'):
                for method in module.GetType(owner).Methods:
                    if str(method.FullName) in EXPECTED_HOOKS:
                        hooks = tuple(str(i.Operand.Name) for i in method.Body.Instructions
                                      if i.OpCode == O.Call and
                                      str(i.Operand.DeclaringType.FullName) == patch.HELPER)
                        assert hooks == EXPECTED_HOOKS[str(method.FullName)]
            assert not patch.set_enabled(module, True)
            target = OUT / ('map-v4-ui.dll' if ui else 'map-v4.dll')
            assembly.Write(str(target))
            reread = AssemblyDefinition.ReadAssembly(str(target))
            try:
                assert patch.inspect(reread.MainModule)
                assert ui_mesh_capacity_enabled(reread.MainModule) is ui
                assert patch.set_enabled(reread.MainModule, False)
                assert methods(reread.MainModule) == before
                assert fields(reread.MainModule) == before_fields
                assert not patch.inspect(reread.MainModule)
            finally:
                reread.Dispose()

            install_legacy_map(legacy.MainModule, old_version)
            legacy_file = OUT / f'legacy-v{old_version}-fixture.dll'
            legacy.Write(str(legacy_file))
            for enabled in (True, False):
                historical = AssemblyDefinition.ReadAssembly(str(legacy_file))
                try:
                    original = historical.MainModule
                    assert patch.inspect(original) and patch.needs_upgrade(original)
                    assert patch.set_enabled(original, enabled)
                    assert patch.inspect(original) is enabled
                    assert not patch.needs_upgrade(original)
                    assert methods(original) == (after if enabled else before)
                    assert fields(original) == (after_fields if enabled else before_fields)
                finally:
                    historical.Dispose()
            checks += 18
        finally:
            legacy.Dispose()
            assembly.Dispose()
    cases = ('original-nop', 'fixed-nop', 'legacy-threshold', 'map-without-helper', 'wrong-state-access')
    for mutation in cases:
        assembly = fresh()
        try:
            module = assembly.MainModule
            if mutation in ('fixed-nop', 'wrong-state-access'):
                patch.set_enabled(module, True)
            elif mutation in ('legacy-threshold', 'map-without-helper'):
                install_legacy_map(module, 1 if mutation == 'legacy-threshold' else 2)
            method = patch._map_target(module)
            if mutation in ('original-nop', 'fixed-nop'):
                method.Body.Instructions.Insert(0, I.Create(O.Nop))
            elif mutation == 'legacy-threshold':
                limit = next(i for i in method.Body.Instructions if i.OpCode == O.Ldc_I4 and i.Operand == 60000)
                limit.Operand = Int32(60004)
            elif mutation == 'map-without-helper':
                # Keep the historical uncapped map with the original panel.
                patch._strip(module)
                module.Types.Remove(module.GetType(patch.HELPER))
            elif mutation == 'wrong-state-access':
                state = next(f for f in module.GetType('MapLinesWidget').Fields if str(f.FullName) == EXPECTED_STATE)
                state.Attributes = FieldAttributes.Public
            reject(module)
            checks += 1
        finally:
            assembly.Dispose()
    (OUT / 'patch-results.json').write_text(json.dumps({'checks': checks, 'passed': True}, indent=2) + '\n')
    print('Minimap actual IL: ' + str(checks) + ' install/roundtrip/coexistence/legacy/tamper checks passed')
