"""Locate the desktop game's diagnostics without creating or changing files."""
from pathlib import Path

from application.autosave_context import _local_low_directory


def read_diagnostics_directory() -> Path | None:
    local_low = _local_low_directory()
    if local_low is None:
        return None
    directory = local_low / 'Colossal Order' / 'Cities in Motion 2' / 'SyncDiagnostics'
    try:
        return directory if directory.is_dir() else None
    except OSError:
        return None
