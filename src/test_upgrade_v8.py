"""Upgrade a verified local v8 fixture twice without resetting user parameters."""
from pathlib import Path
import inspect,json,shutil
from cim2_modifier import AssemblyEditor, PLAN_PATCH_VERSION, sha256
ROOT=Path(__file__).resolve().parents[1]
for version in (8,9,10,11):
    source=ROOT/f'data/fixtures/TrustedV{version}.dll'
    assert json.loads(source.with_suffix('.dll.cim2mod.json').read_text())['plan_schedule']['patch_version']==version
    before=sha256(source)
    target=ROOT/f'jobs/test_workspace/upgrade-v{version}/Assembly-CSharp.dll';target.parent.mkdir(parents=True,exist_ok=True)
    shutil.copy2(source,target);shutil.copy2(source.with_suffix('.dll.cim2mod.json'),target.with_suffix('.dll.cim2mod.json'))
    ed=AssemblyEditor(target);settings=ed.schedule_settings();weights=ed.citizen_values();penalty=ed.group_penalty()
    allowed=inspect.signature(ed.patch_daily_plan_schedule).parameters
    args={k:v for k,v in settings.items() if k in allowed}
    ed.patch_game_fixes(None, True)
    check=AssemblyEditor(target)
    assert check.game_fix_settings()['stage_transit'] and check.schedule_settings()==settings
    from Mono.Cecil import AssemblyDefinition
    from Mono.Cecil.Cil import OpCodes
    from arrival_patch import routing_optimization_method
    from stage_legacy_reader import _service
    assembly=AssemblyDefinition.ReadAssembly(str(target))
    try:
        module=assembly.MainModule
        assert routing_optimization_method(module).Body.Instructions[0].OpCode==OpCodes.Ldc_I4_1
        assert _service(module)==(settings['transit_service_enabled'], settings['transit_service_gap_minutes'],
                                  settings['transit_first_departure_buffer_minutes'])
    finally:
        assembly.Dispose()
    ed=check
    for _ in range(2):
        ed.patch_daily_plan_schedule(**args)
        check=AssemblyEditor(target);ed=check
        assert check.schedule_settings()==settings and check.citizen_values()==weights and check.group_penalty()==penalty
        assert json.loads(target.with_suffix('.dll.cim2mod.json').read_text())['plan_schedule']['patch_version']==PLAN_PATCH_VERSION
    assert sha256(source)==before
    print(f'trusted v{version} upgraded and saved twice with all settings, weights and penalty preserved')
