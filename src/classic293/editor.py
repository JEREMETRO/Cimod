"""Retain one settings editor and bind only the 0.2.9.3 patch owners."""
from assembly_editor import AssemblyEditor as SharedEditor


class AssemblyEditor(SharedEditor):
    from classic293 import arrival_patch as arrival
    from classic293 import stage_transit_patch as stage
    from classic293 import multiplayer_sync_patch as multiplayer
    from classic293 import transit_install as transit
    from classic293 import autosave_editor as autosave
    walking = False

    def _write_candidate_percent(self, module, percent):
        # The classic bounds are attached after the timetable and simulation.
        return percent
