"""Independent patch state and reversible UI geometry repair regressions."""
from pathlib import Path
import clr

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
import ui_mesh_patch as ui

a = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
try:
    assert hasattr(ui, 'ui_mesh_capacity_enabled'), 'missing non-mutating actual-DLL patch inspection'
    assert not ui.ui_mesh_capacity_enabled(a.MainModule)
    before = {str(m.FullName): ui._fingerprint(m) for t in a.MainModule.Types for m in t.Methods if m.HasBody}
    assert ui.install_ui_mesh_capacity(a.MainModule)
    assert ui.ui_mesh_capacity_enabled(a.MainModule)
    assert ui.remove_ui_mesh_capacity(a.MainModule)
    assert not ui.ui_mesh_capacity_enabled(a.MainModule)
    after = {str(m.FullName): ui._fingerprint(m) for t in a.MainModule.Types for m in t.Methods if m.HasBody}
    assert before == after, 'disable changed original or unrelated methods'
    assert not ui.remove_ui_mesh_capacity(a.MainModule)
    assert ui.install_ui_mesh_capacity(a.MainModule)
    assert not ui.install_ui_mesh_capacity(a.MainModule)
    out = ROOT / 'jobs/test_workspace/game-fixes'; out.mkdir(parents=True, exist_ok=True)
    target = out / 'ui.dll'; a.Write(str(target))
    b = AssemblyDefinition.ReadAssembly(str(target))
    try:
        assert ui.ui_mesh_capacity_enabled(b.MainModule)
        assert ui.remove_ui_mesh_capacity(b.MainModule)
        assert not ui.ui_mesh_capacity_enabled(b.MainModule)
    finally:
        b.Dispose()
    from Mono.Cecil.Cil import OpCodes
    helper = next(m for t in a.MainModule.Types if str(t.Name) == 'UIDrawCall'
                  for m in t.Methods if str(m.Name) == ui.HELPER)
    helper.Body.Instructions[0].OpCode = OpCodes.Nop
    helper.Body.Instructions[0].Operand = None
    for action in (ui.ui_mesh_capacity_enabled, ui.install_ui_mesh_capacity, ui.remove_ui_mesh_capacity):
        try:
            action(a.MainModule)
        except RuntimeError:
            pass
        else:
            raise AssertionError('corrupt patch accepted')
finally:
    a.Dispose()
print('actual DLL state, reversible UI, unrelated preservation, roundtrip and corruption rejection passed')

from cim2_modifier import AssemblyEditor
import shutil
assert hasattr(AssemblyEditor, 'game_fix_settings'), 'missing actual-DLL editor state API'
target = out / 'editor.dll'
shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', target)
target.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
editor = AssemblyEditor(target)
weights, penalty = editor.citizen_values(), editor.group_penalty()
assert editor.game_fix_settings() == {'ui_mesh_capacity': False, 'stage_transit': False, 'multiplayer_sync': False}
editor.patch_game_fixes(True)
assert AssemblyEditor(target).game_fix_settings() == {'ui_mesh_capacity': True, 'stage_transit': False, 'multiplayer_sync': False}
AssemblyEditor(target).patch_transit_options(max_lines=2)
assert AssemblyEditor(target).game_fix_settings() == {'ui_mesh_capacity': True, 'stage_transit': False, 'multiplayer_sync': False}
AssemblyEditor(target).patch_game_fixes(False)
assert AssemblyEditor(target).game_fix_settings() == {'ui_mesh_capacity': False, 'stage_transit': False, 'multiplayer_sync': False}
AssemblyEditor(target).patch_transit_options(max_lines=2)
assert AssemblyEditor(target).game_fix_settings() == {'ui_mesh_capacity': False, 'stage_transit': False, 'multiplayer_sync': False}, 'transit save implicitly enabled UI fix'
AssemblyEditor(target).patch_game_fixes(True)
assert AssemblyEditor(target).game_fix_settings() == {'ui_mesh_capacity': True, 'stage_transit': False, 'multiplayer_sync': False}
AssemblyEditor(target).patch_game_fixes(False)
after = AssemblyEditor(target)
assert after.citizen_values() == weights and after.group_penalty() == penalty
assert after.schedule_settings()['max_lines'] == 2, 'disable reverted user transit setting'
assert after.game_fix_settings() == {'ui_mesh_capacity': False, 'stage_transit': False, 'multiplayer_sync': False}
after.pe = None
import gc
gc.collect()
print('editor independent switches, repeated saves, transit preservation and selective disable passed')

# Sidecar choices are intent only; executable state is authoritative.
import json
sidecar = target.with_suffix('.dll.cim2mod.json')
meta = json.loads(sidecar.read_text(encoding='utf-8'))
meta['game_fixes']['ui_mesh_capacity'] = True
sidecar.write_text(json.dumps(meta), encoding='utf-8')
assert not AssemblyEditor(target).game_fix_settings()['ui_mesh_capacity']
for enabled in (True, False):
    AssemblyEditor(target).patch_game_fixes(enabled)
    before_bytes = target.read_bytes(), sidecar.read_bytes()
    AssemblyEditor(target).patch_game_fixes(enabled)
    assert before_bytes == (target.read_bytes(), sidecar.read_bytes()), 'repeat save rewrote files'
    AssemblyEditor(target).patch_daily_plan_schedule(max_lines=2)
    assert AssemblyEditor(target).game_fix_settings()['ui_mesh_capacity'] == enabled, 'daily-plan save changed UI state'
print('sidecar intent ignored, byte-identical repeated repair saves, both transit paths preserve UI state')

# Old auto-installed V1 candidates load as enabled and reverse only UI edits.
target = out / 'legacy.dll'
for suffix in ('', '.cim2mod.json'):
    shutil.copy2(str(ROOT / 'data/fixtures/UIAutoInstalledV1.dll') + suffix, str(target) + suffix)
legacy = AssemblyEditor(target)
assert legacy.game_fix_settings()['ui_mesh_capacity']
legacy.patch_game_fixes(False)
legacy.patch_game_fixes(True)
assert legacy.game_fix_settings()['ui_mesh_capacity']
print('old auto-installed candidate state, disable/re-enable passed')

# A new caller of our helper is an unknown edit; deletion must not strand it.
a = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
try:
    ui.install_ui_mesh_capacity(a.MainModule)
    from Mono.Cecil.Cil import Instruction, OpCodes
    owner = next(t for t in a.MainModule.Types if str(t.Name) == 'UIDrawCall')
    helper = next(m for m in owner.Methods if str(m.Name) == ui.HELPER)
    other = next(m for m in owner.Methods if m.HasBody and str(m.Name) not in ('Set', ui.HELPER))
    other.Body.Instructions.Add(Instruction.Create(OpCodes.Call, helper))
    for action in (ui.ui_mesh_capacity_enabled, ui.install_ui_mesh_capacity, ui.remove_ui_mesh_capacity):
        try:
            action(a.MainModule)
        except RuntimeError:
            pass
        else:
            raise AssertionError(f'unknown helper caller accepted by {action.__name__}')
finally:
    a.Dispose()

# Unknown original edits and damaged V1 Set/metadata reject every UI operation,
# without changing even the in-memory module.
def method_fingerprints(module):
    return {str(m.FullName): ui._fingerprint(m) for t in module.Types if str(t.Name) == 'UIDrawCall'
            for m in t.Methods if m.HasBody}

for damage in ('original-il', 'patched-set', 'helper-metadata', 'duplicate-helper',
               'original-hasthis', 'helper-hasthis', 'helper-explicitthis', 'original-vararg',
               'helper-impl', 'helper-generic', 'helper-native'):
    a = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
    try:
        owner = next(t for t in a.MainModule.Types if str(t.Name) == 'UIDrawCall')
        method = next(m for m in owner.Methods if str(m.Name) == 'Set')
        if not damage.startswith('original-'):
            ui.install_ui_mesh_capacity(a.MainModule)
        if damage in ('original-il', 'patched-set'):
            method.Body.Instructions[0].OpCode = OpCodes.Nop
            method.Body.Instructions[0].Operand = None
        elif damage == 'original-hasthis':
            method.HasThis = False
        elif damage == 'original-vararg':
            from Mono.Cecil import MethodCallingConvention
            method.CallingConvention = MethodCallingConvention.VarArg
        else:
            helper = next(m for m in owner.Methods if str(m.Name) == ui.HELPER)
            if damage == 'helper-hasthis':
                helper.HasThis = True
            elif damage == 'helper-explicitthis':
                helper.ExplicitThis = True
            elif damage == 'helper-impl':
                from Mono.Cecil import MethodImplAttributes
                helper.ImplAttributes = MethodImplAttributes.Synchronized
            elif damage == 'helper-native':
                from Mono.Cecil import MethodImplAttributes
                helper.ImplAttributes = MethodImplAttributes.Native
            elif damage == 'helper-generic':
                from Mono.Cecil import GenericParameter
                helper.GenericParameters.Add(GenericParameter('T', helper))
            elif damage == 'helper-metadata':
                helper.Body.Variables[0].VariableType = a.MainModule.TypeSystem.Int64
            else:
                from Mono.Cecil import MethodDefinition
                owner.Methods.Add(MethodDefinition(ui.HELPER, helper.Attributes, helper.ReturnType))
        before = method_fingerprints(a.MainModule)
        for action in (ui.ui_mesh_capacity_enabled, ui.install_ui_mesh_capacity, ui.remove_ui_mesh_capacity):
            try:
                action(a.MainModule)
            except RuntimeError:
                pass
            else:
                raise AssertionError(f'{damage} accepted by {action.__name__}')
            assert method_fingerprints(a.MainModule) == before, 'rejection mutated unknown DLL'
    finally:
        a.Dispose()
print('unknown original, damaged Set/helper metadata and duplicate helper rejected without mutation')
