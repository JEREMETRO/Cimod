"""Map repair editor operations, independent of other game repairs."""
import gc
import json
from app_paths import RESOURCE_ROOT


def read_map_recovery(editor):
    from autosave_editor import _read_runtime
    from map_recovery_patch import map_recovery_enabled
    return _read_runtime(editor, map_recovery_enabled)


def patch_map_recovery(editor, enabled, resource_root, expected_hash, file_hash, commit_pair):
    import clr
    clr.AddReference(str(resource_root / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from map_recovery_patch import configure_map_recovery, map_recovery_enabled
    stream = MemoryStream(Array[Byte](editor.data))
    assembly = None
    target = editor.path.with_name(editor.path.name + '.cim2mod.map.tmp')
    staged = target.with_suffix(target.suffix + '.cim2mod.json')
    try:
        assembly = AssemblyDefinition.ReadAssembly(stream)
        if not configure_map_recovery(assembly.MainModule, bool(enabled)):
            return
        if map_recovery_enabled(assembly.MainModule) != bool(enabled):
            raise RuntimeError('地图修复写入后的状态校验失败')
        assembly.Write(str(target))
        meta = dict(editor.sidecar_meta)
        meta.update(base_sha256=expected_hash, modified_sha256=file_hash(target))
        meta.setdefault('plan_schedule', {'enabled': False})
        fixes = dict(meta.get('game_fixes') or {})
        fixes.update(schema_version=1, map_recovery=bool(enabled))
        meta['game_fixes'] = fixes
        staged.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding='utf-8')
        if editor.pe is not None:
            editor.pe.close()
        editor.pe = None
        gc.collect()
        commit_pair(target, staged, editor.path)
        editor.data = bytearray(editor.path.read_bytes())
        editor.sidecar_meta = meta
        editor.original_sha256 = meta['modified_sha256']
        editor.pe = editor.dnfile.dnPE(data=bytes(editor.data))
        editor._field_tokens.clear(); editor._method_tokens.clear()
        editor._build_maps()
    finally:
        if assembly is not None:
            assembly.Dispose()
        stream.Dispose()
        target.unlink(missing_ok=True)
        staged.unlink(missing_ok=True)
