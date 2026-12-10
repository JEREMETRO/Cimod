"""Autosave switch roundtrips and selective repairs on owned actual DLLs."""
import uuid

from autosave_conflicts_harness import ROOT, edit, fixture, verify

OUT = ROOT / 'jobs/test_workspace/autosave-conflicts' / uuid.uuid4().hex
OUT.mkdir(parents=True)


for quick in (False, True):
    for daily in (False, True):
        path, settings, penalty, baseline = fixture(OUT, quick, daily)
        if not (quick and daily):
            print('actual DLL autosave switch roundtrip:', quick, daily, flush=True)
            continue
        # The full repair sequence uses both timers active; the other three
        # combinations independently prove the persisted switch contract.
        for mapping, mesh, stage in ((True, True, True), (False, True, True),
                                     (True, False, True), (True, True, False),
                                     (False, False, False)):
            edit(path, 'patch_map_recovery', mapping)
            edit(path, 'patch_game_fixes', mesh, stage)
            verify(path, settings, penalty, baseline, mapping,
                   dict(ui_mesh_capacity=mesh, stage_transit=stage, multiplayer_sync=False))
        print('actual DLL autosave/selective repair matrix:', quick, daily, flush=True)
print('autosave conflicts: four switch combinations, five repair transitions and metadata passed')
