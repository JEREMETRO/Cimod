"""Object-display inspection and paired persistence using the existing editor."""
import gc
import json
from app_paths import RESOURCE_ROOT


def read_object_display(editor):
    from autosave_editor import _read_runtime
    from object_display_patch import inspect
    return _read_runtime(editor, inspect)


def patch_object_display(editor, enabled, resource_root, expected_hash, file_hash, commit_pair):
    from object_display_patch import inspect, set_enabled
    patch_boolean_component(editor, enabled, resource_root, expected_hash, file_hash, commit_pair,
                            'object_display', inspect, set_enabled)


def patch_boolean_component(editor, enabled, resource_root, expected_hash, file_hash, commit_pair,
                            key, inspect, set_enabled):
    import clr
    clr.AddReference(str(resource_root / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    stream = MemoryStream(Array[Byte](editor.data))
    assembly = None
    target = editor.path.with_name(editor.path.name + f'.cim2mod.{key}.tmp')
    staged = target.with_suffix(target.suffix + '.cim2mod.json')
    try:
        assembly = AssemblyDefinition.ReadAssembly(stream)
        if not set_enabled(assembly.MainModule, enabled):
            return
        assembly.Write(str(target))
        check = AssemblyDefinition.ReadAssembly(str(target))
        try:
            if inspect(check.MainModule) != bool(enabled):
                raise RuntimeError('修复安装校验失败。')
        finally:
            check.Dispose()
        meta = dict(editor.sidecar_meta)
        meta.update(base_sha256=expected_hash, modified_sha256=file_hash(target))
        meta.setdefault('plan_schedule', {'enabled': False})
        fixes = dict(meta.get('game_fixes') or {})
        fixes.setdefault("schema_version", 1)
        fixes[key] = bool(enabled)
        meta['game_fixes'] = fixes
        staged.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding='utf-8')
        editor.close()
        gc.collect()
        commit_pair(target, staged, editor.path)
        editor.data = bytearray(editor.path.read_bytes())
        editor.sidecar_meta = meta
        editor.original_sha256 = meta['modified_sha256']
        editor.pe = editor.dnfile.dnPE(data=bytes(editor.data))
        editor._field_tokens.clear(); editor._method_tokens.clear(); editor._build_maps()
    finally:
        if assembly is not None:
            assembly.Dispose()
        stream.Dispose()
        target.unlink(missing_ok=True)
        staged.unlink(missing_ok=True)
