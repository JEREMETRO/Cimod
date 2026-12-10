"""Read native save location and the last saved city without changing game files."""
from dataclasses import dataclass
import ctypes
import os
from pathlib import Path
import re
from uuid import UUID

from autosave_editor import derive_city_name


@dataclass(frozen=True)
class AutosaveContext:
    directory: str
    city_name: str


def _local_low_directory() -> Path | None:
    """Ask Windows for LocalAppDataLow, honoring native folder redirection."""
    if os.name != 'nt':
        return None

    class GUID(ctypes.Structure):
        _fields_ = [('Data1', ctypes.c_uint32), ('Data2', ctypes.c_uint16),
                    ('Data3', ctypes.c_uint16), ('Data4', ctypes.c_ubyte * 8)]

    folder_id = GUID.from_buffer_copy(UUID('A520A1A4-1780-4FF6-BD18-167343C5AF16').bytes_le)
    native_path = ctypes.c_wchar_p()
    try:
        shell32 = ctypes.WinDLL('shell32', use_last_error=True)
        ole32 = ctypes.WinDLL('ole32', use_last_error=True)
        get_path = shell32.SHGetKnownFolderPath
        get_path.argtypes = (ctypes.POINTER(GUID), ctypes.c_uint32,
                             ctypes.c_void_p, ctypes.POINTER(ctypes.c_wchar_p))
        get_path.restype = ctypes.c_long
        free = ole32.CoTaskMemFree
        free.argtypes = (ctypes.c_void_p,)
        free.restype = None
        try:
            # DONT_VERIFY permits a not-yet-created directory. NO_PACKAGE_REDIRECTION
            # selects the desktop game's profile even when this reader is packaged.
            # Neither flag creates a profile directory.
            result = get_path(ctypes.byref(folder_id), 0x4000 | 0x10000, None,
                              ctypes.byref(native_path))
            if result != 0 or not native_path.value:
                return None
            directory = Path(native_path.value)
            return directory if directory.is_absolute() else None
        finally:
            if native_path:
                free(ctypes.cast(native_path, ctypes.c_void_p))
    except (AttributeError, OSError, ValueError):
        return None


def read_autosave_context() -> AutosaveContext:
    """Return native Unity save context, or empty values if Windows cannot resolve it."""
    local_low = _local_low_directory()
    if local_low is None:
        return AutosaveContext('', '')
    return read_profile_context(local_low / 'Colossal Order' / 'Cities in Motion 2')


def read_profile_context(root: str | Path) -> AutosaveContext:
    """Read DefaultPlayer.ini under a game persistent-data root, without scanning saves."""
    root = Path(root)
    saves = root / 'Saves'
    empty = AutosaveContext(saves.as_posix(), '')
    try:
        content = (root / 'DefaultPlayer.ini').read_text(encoding='utf-8-sig')
        values = []
        for line in content.splitlines():
            if line.partition('=')[0].strip() != 'm_lastMapName':
                continue
            match = re.fullmatch(r'\s*m_lastMapName\s*=\s*"([^"\x00-\x1f]*)"\s*', line)
            if match is None:
                return empty
            values.append(match[1])
        if len(values) != 1 or not values[0]:
            return empty
        saved = Path(values[0])
        if not saved.is_absolute():
            # Native relative names refer to Saves; do not reinterpret paths
            # from some other working directory as a player's last save.
            if saved.name != values[0]:
                return empty
            saved = saves / saved
        if saved.suffix.lower() != '.save' or not saved.is_file():
            return empty
        return AutosaveContext(saves.as_posix(), derive_city_name(str(saved)) or '')
    except (OSError, UnicodeError, ValueError):
        return empty
