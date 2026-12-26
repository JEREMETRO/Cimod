"""Project optimized assemblies for existing inspectors; only edit staged files."""
from pathlib import Path


def prepare_inspection(editor):
    from classic293.simulation_optimization_editor import _read_raw
    from classic293.simulation_optimization import remove

    def projection(module):
        from classic293.simulation_optimization import requires_upgrade
        upgrade = requires_upgrade(module)
        enabled = remove(module)
        if not enabled:
            return False, None, False
        from System.IO import MemoryStream
        stream = MemoryStream()
        try:
            module.Assembly.Write(stream)
            return True, bytearray(stream.ToArray()), upgrade
        finally:
            stream.Dispose()

    enabled, data, upgrade = _read_raw(editor, projection)
    editor._simulation_requires_upgrade = upgrade
    if data is not None:
        editor.pe.close()
        editor.data = data
        editor.pe = editor.dnfile.dnPE(data=bytes(data))
        editor._field_tokens.clear()
        editor._method_tokens.clear()
        editor._build_maps()
    return enabled


def patch_managed(path: Path, enabled: bool):
    from classic293.editor import AssemblyEditor
    from app_paths import RESOURCE_ROOT
    from file_storage import sha256, _commit_assembly_pair
    from model_settings import EXPECTED_ASSEMBLY_SHA256
    from classic293.simulation_optimization_editor import _read_raw, patch_simulation_optimization
    editor = AssemblyEditor(path)
    try:
        has_arrival = (not enabled or _read_raw(editor, lambda m: any(str(t.Name) == 'CIM2ArrivalMargin' for t in m.Types)))
        if not has_arrival:
            settings = editor.schedule_settings()
            editor.patch_transit_options(
                transit_time_multiplier=settings['transit_time_multiplier'],
                max_lines=settings['max_lines'] if settings['max_lines_enabled'] else 0,
                transit_service_enabled=settings['transit_service_enabled'],
                transit_service_gap_minutes=settings['transit_service_gap_minutes'],
                transit_first_departure_buffer_minutes=settings['transit_first_departure_buffer_minutes'],
                transit_search_strength=settings['transit_search_strength'])
            editor.close()
            editor = AssemblyEditor(path)
        return patch_simulation_optimization(editor, enabled, RESOURCE_ROOT, EXPECTED_ASSEMBLY_SHA256,
                                             sha256, _commit_assembly_pair)
    finally:
        editor.close()


def prepare_work(path: Path):
    return patch_managed(path, False)
