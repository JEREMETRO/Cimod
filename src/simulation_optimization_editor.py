"""Raw runtime inspection and atomic persistence for simulation optimization."""
import gc
import json

def _read_raw(editor,operation):
    # Intentionally bypass autosave_editor normalization: this is the raw switch.
    import clr
    from app_paths import RESOURCE_ROOT
    clr.AddReference(str(RESOURCE_ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from System import Array,Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    stream=MemoryStream(Array[Byte](editor.data));assembly=None
    try:
        assembly=AssemblyDefinition.ReadAssembly(stream)
        return operation(assembly.MainModule)
    finally:
        if assembly is not None:assembly.Dispose()
        stream.Dispose()

def read_simulation_optimization(editor):
    from simulation_optimization import inspect
    return _read_raw(editor,inspect)

def patch_simulation_optimization(editor,enabled,resource_root,expected_hash,file_hash,commit_pair,*,editing=False):
    """Persist the requested switch and return its fully validated prior state."""
    if type(enabled) is not bool:raise ValueError('simulation optimization must be a boolean')
    import clr
    clr.AddReference(str(resource_root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from System import Array,Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from simulation_optimization import inspect,install,remove,_proof
    stream=MemoryStream(Array[Byte](editor.data));assembly=None
    target=editor.path.with_name(editor.path.name+'.cim2mod.simulation.tmp')
    staged=target.with_suffix(target.suffix+'.cim2mod.json')
    try:
        assembly=AssemblyDefinition.ReadAssembly(stream);module=assembly.MainModule
        # Install/remove each validate their own input and resulting in-memory
        # state. Rechecking that same state here would repeat the entire proof.
        proof=_proof(module)
        prior=proof is not None and not proof.get('walk_only',False)
        if enabled:
            changed=install(module)
        elif editing:
            changed=remove(module)
        else:
            from simulation_optimization import install_walk_preparation
            from arrival_patch import routing_optimization_state
            changed=install_walk_preparation(module) if routing_optimization_state(module) else remove(module)
        if changed and not enabled:
            from simulation_path_liveness import migrate_shared_guard
            migrate_shared_guard(module)
        if not changed:return prior
        assembly.Write(str(target))
        check=AssemblyDefinition.ReadAssembly(str(target))
        try:
            if inspect(check.MainModule)!=enabled:raise RuntimeError('模拟进程优化复读校验失败。')
        finally:check.Dispose()
        meta=dict(editor.sidecar_meta);meta.update(base_sha256=expected_hash,modified_sha256=file_hash(target))
        settings=dict(meta.get('simulation_optimization') or {});settings.update(enabled=enabled,schema_version=1);meta['simulation_optimization']=settings
        staged.write_text(json.dumps(meta,ensure_ascii=False,indent=2),encoding='utf-8')
        if editor.pe is not None:editor.pe.close()
        editor.pe=None;gc.collect()
        try:commit_pair(target,staged,editor.path)
        except Exception:
            editor.pe=editor.dnfile.dnPE(data=bytes(editor.data));editor._field_tokens.clear();editor._method_tokens.clear();editor._build_maps();raise
        editor.data=bytearray(editor.path.read_bytes());editor.sidecar_meta=meta;editor.original_sha256=meta['modified_sha256']
        editor.pe=editor.dnfile.dnPE(data=bytes(editor.data));editor._field_tokens.clear();editor._method_tokens.clear();editor._build_maps()
        return prior
    finally:
        if assembly is not None:assembly.Dispose()
        stream.Dispose();target.unlink(missing_ok=True);staged.unlink(missing_ok=True)

def normalize_for_edit(module):
    """Return prior enable state after restoring the original methods in memory."""
    from simulation_optimization import remove
    return remove(module)

def finalize_edit(module,enabled):
    from simulation_optimization import install,remove
    return (install if enabled else remove)(module)
