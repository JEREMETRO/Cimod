"""Upgrade an immutable local v7 fixture, preserving its settings."""
from pathlib import Path
import inspect
import json
import shutil
from cim2_modifier import AssemblyEditor, PLAN_PATCH_VERSION, sha256

root = Path(__file__).resolve().parents[1]
source = root / 'data/fixtures/TrustedV7.dll'
assert json.loads(source.with_suffix('.dll.cim2mod.json').read_text(encoding='utf-8'))['plan_schedule']['patch_version'] == 7
before = sha256(source)
target = root / 'jobs' / 'test_workspace' / 'UpgradedInstalled.dll'
shutil.copy2(source, target)
shutil.copy2(source.with_suffix('.dll.cim2mod.json'), target.with_suffix('.dll.cim2mod.json'))
editor = AssemblyEditor(target)
weights, penalty = editor.citizen_values(), editor.group_penalty()
settings = editor.schedule_settings()
allowed = inspect.signature(AssemblyEditor.patch_daily_plan_schedule).parameters
arguments = {k: v for k, v in settings.items() if k in allowed}
editor.patch_daily_plan_schedule(**arguments)
again = AssemblyEditor(target)
assert again.citizen_values() == weights
assert again.group_penalty() == penalty
assert again.schedule_settings() == settings
assert json.loads(target.with_suffix('.dll.cim2mod.json').read_text(encoding='utf-8'))['plan_schedule']['patch_version'] == PLAN_PATCH_VERSION
again.patch_daily_plan_schedule(**arguments)
assert AssemblyEditor(target).schedule_settings() == settings
assert sha256(source) == before
print('trusted v7 fixture upgraded and re-saved; all settings retained; fixture SHA unchanged')
