"""Repeated transit/daily saves preserve autosave and reverse preservation."""
import uuid

from autosave_conflicts_harness import ROOT, edit, fixture, mod, release, verify

OUT = ROOT / 'jobs/test_workspace/autosave-conflicts-transit' / uuid.uuid4().hex
OUT.mkdir(parents=True)

# The repair matrix ends with all repairs removed before its transit saves.
# A fresh both-timers fixture must have that same starting state.
path, settings, penalty, baseline = fixture(OUT, True, True)
verify(path, settings, penalty, baseline, map_enabled=False,
       fixes=dict(ui_mesh_capacity=False, stage_transit=False, multiplayer_sync=False))

for service, gap, buffer in ((True, 180, 45), (True, 90, 25), (False, 90, 25)):
    options = dict(transit_service_enabled=service, transit_service_gap_minutes=gap,
                   transit_first_departure_buffer_minutes=buffer, max_lines=2)
    edit(path, 'patch_transit_options', **options)
    verify(path, settings, penalty, baseline)
    edit(path, 'patch_daily_plan_schedule', **options)
    verify(path, settings, penalty, baseline)

# Autosave configuration cannot undo existing plan/service or independent repairs.
edit(path, 'patch_map_recovery', True)
edit(path, 'patch_game_fixes', True, True)
settings.update(interval_minutes=23, city_name='')
edit(path, 'patch_autosave', interval_minutes=23, city_name='')
verify(path, settings, penalty, map_enabled=True,
       fixes=dict(ui_mesh_capacity=True, stage_transit=True, multiplayer_sync=False))
editor = mod.AssemblyEditor(path)
try:
    assert editor.schedule_settings()['enabled']
    assert not editor.schedule_settings()['transit_service_enabled']
    assert editor.schedule_settings()['transit_service_gap_minutes'] == 90
finally:
    release(editor)
print('autosave conflicts transit: three repeated transit/daily saves and reverse preservation passed')
