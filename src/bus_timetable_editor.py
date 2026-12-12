"""Read and persist the bus timetable component without changing other settings."""
from contextlib import contextmanager
from copy import deepcopy
import json
from pathlib import Path
import tempfile


def _has_markers(editor):
    return (any(str(row.TypeNamespace) == 'CIM2.Bus' for row in editor.pe.net.mdtables.TypeDef)
            or any(name.startswith('CIM2_Bus') for _, name in editor._method_tokens))


@contextmanager
def _read_assembly(editor):
    import clr
    from app_paths import RESOURCE_ROOT
    clr.AddReference(str(RESOURCE_ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition

    stream = MemoryStream(Array[Byte](editor.data))
    try:
        assembly = AssemblyDefinition.ReadAssembly(stream)
        try:
            yield assembly
        finally:
            assembly.Dispose()
    finally:
        stream.Dispose()


def _reparse(editor, data):
    editor.data = bytearray(data)
    editor.pe = editor.dnfile.dnPE(data=bytes(editor.data))
    editor._field_tokens.clear()
    editor._method_tokens.clear()
    editor._build_maps()


def read_bus_timetable(editor):
    if not _has_markers(editor):
        return False
    from bus_timetable_patch import inspect
    with _read_assembly(editor) as assembly:
        return inspect(assembly.MainModule)


def prepare_inspection(editor, *, recovery=False):
    """Return real switch state and expose the validated pre-bus image to readers."""
    editor._bus_timetable_requires_upgrade = False
    if not _has_markers(editor):
        return False
    from bus_timetable_patch import inspect_version, _native_view_unchecked
    with _read_assembly(editor) as assembly:
        module = assembly.MainModule
        try:
            version = inspect_version(module)
        except RuntimeError as error:
            # Recovery reads settings from a disposable image only. The
            # original timetable code is never copied to the rebuilt DLL.
            if (not recovery or editor.trust_kind != 'sidecar'
                    or editor.sidecar_meta.get('bus_timetable', {}).get('enabled') is not True
                    or str(error) != 'Bus timetable native/runtime contract changed'):
                raise
            version = 'previous'
        if version is None:
            return False
        editor._bus_timetable_requires_upgrade = version != 'current'
        from System.IO import MemoryStream
        output = MemoryStream()
        try:
            with _native_view_unchecked(module, legacy=version == '0.3.4'):
                assembly.Write(output)
            data = bytearray(output.ToArray())
        finally:
            output.Dispose()
    editor.pe.close()
    _reparse(editor, data)
    return True


def patch_bus_timetable(editor, enabled, expected_hash, file_hash, commit_pair):
    """Atomically persist a verified switch and return its previous DLL state."""
    if type(enabled) is not bool:
        raise ValueError('线路双向调度开关必须为布尔值。')
    previously_enabled = _has_markers(editor)
    if not enabled and not previously_enabled:
        return False
    from bus_timetable_patch import apply, inspect
    with tempfile.TemporaryDirectory(prefix='.cim2mod.bus.', dir=editor.path.parent) as directory:
        target = Path(directory) / editor.path.name
        staged = target.with_suffix(target.suffix + '.cim2mod.json')
        with _read_assembly(editor) as assembly:
            if not apply(assembly.MainModule, enabled):
                return enabled
            assembly.Write(str(target))
            from Mono.Cecil import AssemblyDefinition
            written = AssemblyDefinition.ReadAssembly(str(target))
            try:
                if inspect(written.MainModule) != enabled:
                    raise RuntimeError('线路双向调度复读校验失败。')
            finally:
                written.Dispose()

        meta = deepcopy(editor.sidecar_meta)
        meta.update(base_sha256=expected_hash, modified_sha256=file_hash(target))
        component = dict(meta.get('bus_timetable') or {})
        component.update(enabled=enabled, schema_version=1)
        meta['bus_timetable'] = component
        staged.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding='utf-8')
        if file_hash(editor.path) != editor.original_sha256:
            raise RuntimeError('游戏文件已在外部更改，请重新读取。')
        editor.close()
        try:
            commit_pair(target, staged, editor.path)
        except Exception as error:
            try:
                _reparse(editor, editor.path.read_bytes())
            except Exception as read_error:
                error.add_note(f'保存异常后的文件无法复读：{read_error}')
            raise
        _reparse(editor, editor.path.read_bytes())
        editor.sidecar_meta = meta
        editor.original_sha256 = meta['modified_sha256']
        return previously_enabled
