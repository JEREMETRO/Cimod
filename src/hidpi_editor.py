"""High-DPI component persistence using the existing atomic file-pair contract."""
import gc
import json


def _validate(settings):
    if type(settings) is not dict or set(settings) != {'enabled'} or type(settings['enabled']) is not bool:
        raise ValueError('请检查标出的设置。')
    return dict(settings)


def read_hidpi(editor):
    return _validate({'enabled': read_hidpi_info(editor)['enabled']})


def read_hidpi_info(editor):
    from autosave_editor import _read_runtime
    from hidpi_patch import read_component_info
    return _read_runtime(editor, read_component_info)


def apply_hidpi(editor, settings, resource_root, expected_hash, file_hash, commit_pair):
    settings = _validate(settings)
    import clr
    clr.AddReference(str(resource_root / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from hidpi_patch import apply, read_settings, read_component_info
    stream = MemoryStream(Array[Byte](editor.data))
    assembly = None
    target = editor.path.with_name(editor.path.name + '.cim2mod.hidpi.tmp')
    staged = target.with_suffix(target.suffix + '.cim2mod.json')
    try:
        assembly = AssemblyDefinition.ReadAssembly(stream)
        info = read_component_info(assembly.MainModule)
        if _validate({'enabled':info['enabled']}) == settings and not info['requires_upgrade']:
            return
        apply(assembly.MainModule, settings)
        if _validate(read_settings(assembly.MainModule)) != settings:
            raise RuntimeError('修复安装校验失败。')
        assembly.Write(str(target))
        meta = dict(editor.sidecar_meta)
        meta.update(base_sha256=expected_hash, modified_sha256=file_hash(target))
        meta.setdefault('plan_schedule', {'enabled': False})
        component = dict(meta.get('hidpi') or {})
        component.update(settings, schema_version=1)
        meta['hidpi'] = component
        staged.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding='utf-8')
        editor.close()
        gc.collect()
        try:
            commit_pair(target, staged, editor.path)
        finally:
            # Read the actual remaining bytes even when pair rollback fails.
            editor.data = bytearray(editor.path.read_bytes())
            editor.pe = editor.dnfile.dnPE(data=bytes(editor.data))
            editor._field_tokens.clear()
            editor._method_tokens.clear()
            editor._build_maps()
        editor.sidecar_meta = meta
        editor.original_sha256 = meta['modified_sha256']
    finally:
        if assembly is not None:
            assembly.Dispose()
        stream.Dispose()
        target.unlink(missing_ok=True)
        staged.unlink(missing_ok=True)
