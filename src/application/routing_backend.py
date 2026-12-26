"""Select a signed patch owner before opening a private editing transaction."""
from pathlib import Path

from assembly_editor import AssemblyEditor as WalkingEditor
from classic293.editor import AssemblyEditor as ClassicEditor


def installed_editor(path: Path):
    # These metadata names select the reader only. Every owner is checked by
    # its normal IL verifier before any field is accepted or an edit staged.
    data = path.read_bytes()
    if b'CIM2WalkTiming\0' in data:
        return WalkingEditor
    if b'CIM2ArrivalMargin\0' in data:
        return ClassicEditor
    if b'CIM2.Bus\0' in data:
        # Timetables can also be installed on an otherwise untouched game.
        from classic293.bus_hook_signatures import OWNED
        if any(key.encode('ascii') + b'\0' in data for key in OWNED if key.startswith('<')):
            return ClassicEditor
        return WalkingEditor
    return None


def requested_editor(values):
    return (WalkingEditor if values.get('fixes.stage_transit') and values.get('transit.actual_walk')
            else ClassicEditor)


def project(editor, recover_timetable):
    """Unwrap in inverse installation order. Only the temporary read view changes."""
    if not editor.walking:
        from classic293.classic_bus import project as strip
        from classic293.simulation_context import prepare_inspection
        bus, percent = strip(editor)
        return prepare_inspection(editor), bus, percent

    from application.simulation_context import prepare_inspection
    from bus_timetable_editor import prepare_inspection as prepare_bus
    simulation = prepare_inspection(editor)
    bus = (prepare_bus(editor, recovery=True) if recover_timetable
           else editor.prepare_bus_timetable_inspection())
    return simulation, bus, None
