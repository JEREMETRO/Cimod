"""Validated autosave settings and atomic editor persistence."""
import gc
import json
import re
from pathlib import PureWindowsPath
from datetime import date
from app_paths import RESOURCE_ROOT

DEFAULT_SETTINGS = dict(quicksave_enabled=False, interval_minutes=10,
                        daily_enabled=False, city_name='', daily_directory='')
_INVALID = re.compile(r'[<>:"/\\|?*\x00-\x1f]')
_DEVICE = re.compile(r'^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)', re.I)
_AUTO_BOUNDARY = re.compile(r'[_\-–—()（）\[\]【】\u0009-\u000d\u0020\u0085\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]')


def _component(value):
    try:
        units = len(value.encode('utf-16-le')) // 2
    except UnicodeEncodeError:
        return False
    return bool(value and value not in ('.', '..') and not _INVALID.search(value)
                and units <= 255 and not value.endswith(('.', ' ')) and not _DEVICE.match(value))


def derive_city_name(save_path, original_map_name=''):
    """Preview the runtime automatic city name using known save/map names only.

    After dated suffixes, split at the first clear separator when non-leading,
    then use a leading contiguous BMP CJK run ending in 市. Other bases remain
    unchanged. Two-digit date years are validated against
    2000..2099 and weekday labels independently, matching the runtime rule.
    """
    def extract(value):
        if not isinstance(value, str) or not value:
            return None
        if value.startswith(('!', '*')):
            value = value[1:]
        name = PureWindowsPath(value).name
        # Match native Path.GetFileNameWithoutExtension for saves and map assets.
        if '.' in name:
            name = name.rsplit('.', 1)[0]
        name = name.strip()
        while True:
            match = re.search(r'_(\d{2})(\d{2})(\d{2})_(Mon|Tue|Wed|Thu|Fri|Sat|Sun)$', name, re.I)
            if match is None:
                break
            try:
                date(2000 + int(match[1]), int(match[2]), int(match[3]))
            except ValueError:
                break
            name = name[:match.start()]
        boundary = _AUTO_BOUNDARY.search(name)
        if boundary is not None and boundary.start() > 0:
            name = name[:boundary.start()]
        prefix = re.match(r'[\u3400-\u4dbf\u4e00-\u9fff\uf900-\ufaff]+', name)
        if prefix is not None and prefix[0].endswith('市'):
            name = prefix[0]
        if name.lower() == 'quicksave' or not _component(name):
            return None
        if len(name.encode('utf-16-le')) // 2 > 239:
            return None
        return name
    return extract(save_path) or extract(original_map_name)


def normalize_settings(current, *, quicksave_enabled=None, interval_minutes=None,
                       daily_enabled=None, city_name=None, daily_directory=None):
    settings = {key: current.get(key, value) for key, value in DEFAULT_SETTINGS.items()}
    changes = dict(quicksave_enabled=quicksave_enabled, interval_minutes=interval_minutes,
                   daily_enabled=daily_enabled, city_name=city_name, daily_directory=daily_directory)
    settings.update({key: value for key, value in changes.items() if value is not None})
    for name in ('quicksave_enabled', 'daily_enabled'):
        if type(settings[name]) is not bool:
            raise ValueError(name + ' must be a boolean')
    interval = settings['interval_minutes']
    if type(interval) is not int or not 1 <= interval <= 1440:
        raise ValueError('interval_minutes must be an integer from 1 to 1440')
    city = settings['city_name']
    if not isinstance(city, str):
        raise ValueError('city_name must be a string')
    if any(ord(c) < 32 for c in city):
        raise ValueError('city_name cannot contain control characters')
    city = city.strip()
    if city and (not _component(city) or len(city.encode('utf-16-le')) // 2 > 239):
        raise ValueError('city_name is not a valid Windows filename component')
    settings['city_name'] = city
    directory = settings['daily_directory']
    if not isinstance(directory, str):
        raise ValueError('daily_directory must be a string')
    if directory:
        path = PureWindowsPath(directory)
        if (not path.is_absolute() or any(ord(c) < 32 for c in directory)
                or any(c in directory for c in '<>"|?*')
                or directory.startswith(('\\\\?\\', '\\\\.\\'))
                or any(not _component(part) for part in path.parts[1:])):
            raise ValueError('daily_directory must be an absolute Windows directory')
        # The drive/UNC anchor is omitted by parts[1:], so validate its shape too.
        if path.drive.startswith('\\\\'):
            if any(not _component(part) for part in path.drive[2:].split('\\')):
                raise ValueError('daily_directory has an invalid UNC anchor')
        elif not re.fullmatch(r'[A-Za-z]:', path.drive):
            raise ValueError('daily_directory has an invalid drive')
    return settings


def _read_runtime(editor, operation):
    module = getattr(editor, '_runtime_inspection_module', None)
    if module is not None:
        return operation(module)
    import clr
    clr.AddReference(str(RESOURCE_ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    stream = MemoryStream(Array[Byte](editor.data))
    assembly = None
    try:
        assembly = AssemblyDefinition.ReadAssembly(stream)
        return operation(assembly.MainModule)
    finally:
        if assembly is not None:
            assembly.Dispose()
        stream.Dispose()


def read_autosave(editor):
    from classic293.autosave_patch import read_autosave as read_runtime
    return _read_runtime(editor, read_runtime)


def needs_upgrade(editor):
    """Return true only for the exact, fully validated previous runtime."""
    from classic293.autosave_patch import needs_upgrade as runtime_needs_upgrade
    return _read_runtime(editor, runtime_needs_upgrade)


def patch_autosave(editor, resource_root, expected_hash, file_hash, commit_pair, **changes):
    import clr
    clr.AddReference(str(resource_root / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from classic293.autosave_patch import configure_autosave, read_autosave as read_runtime
    stream = MemoryStream(Array[Byte](editor.data))
    assembly = None
    target = editor.path.with_name(editor.path.name + '.cim2mod.autosave.tmp')
    staged = target.with_suffix(target.suffix + '.cim2mod.json')
    try:
        assembly = AssemblyDefinition.ReadAssembly(stream)
        settings = normalize_settings(read_runtime(assembly.MainModule), **changes)
        if not configure_autosave(assembly.MainModule, settings):
            return
        if read_runtime(assembly.MainModule) != settings:
            raise RuntimeError('Autosave runtime settings verification failed')
        assembly.Write(str(target))
        meta = dict(editor.sidecar_meta)
        meta.update(base_sha256=expected_hash, modified_sha256=file_hash(target))
        autosave = dict(meta.get('autosave') or {})
        autosave.update(settings, schema_version=1)
        meta['autosave'] = autosave
        staged.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding='utf-8')
        if editor.pe is not None:
            editor.pe.close()
        editor.pe = None
        gc.collect()
        try:
            commit_pair(target, staged, editor.path)
        except Exception:
            # commit_pair restores the original pair on an ordinary commit
            # failure. Keep this editor usable with its unchanged in-memory data.
            editor.pe = editor.dnfile.dnPE(data=bytes(editor.data))
            editor._field_tokens.clear()
            editor._method_tokens.clear()
            editor._build_maps()
            raise
        editor.data = bytearray(editor.path.read_bytes())
        editor.sidecar_meta = meta
        editor.original_sha256 = meta['modified_sha256']
        editor.pe = editor.dnfile.dnPE(data=bytes(editor.data))
        editor._field_tokens.clear()
        editor._method_tokens.clear()
        editor._build_maps()
    finally:
        if assembly is not None:
            assembly.Dispose()
        stream.Dispose()
        target.unlink(missing_ok=True)
        staged.unlink(missing_ok=True)
