"""Disposable read-only Cecil sessions; proofs expire with the parsed bytes."""
from contextlib import contextmanager
from contextvars import ContextVar
from copy import deepcopy
from functools import wraps
from functools import lru_cache

_PROOFS = ContextVar('managed_read_proofs', default=None)


@contextmanager
def proof_scope():
    token = _PROOFS.set({})
    try:
        yield
    finally:
        _PROOFS.reset(token)


def read_proof(function):
    @wraps(function)
    def read(module):
        proofs = _PROOFS.get()
        if proofs is None:
            return function(module)
        key = (function, module)
        if key not in proofs:
            proofs[key] = deepcopy(function(module))
        return deepcopy(proofs[key])
    return read


@contextmanager
def runtime_inspection(editor):
    """Call only around readers; editing uses fresh, independently checked state."""
    if getattr(editor, '_runtime_inspection_module', None) is not None:
        yield
        return
    import clr
    from app_paths import RESOURCE_ROOT
    clr.AddReference(str(RESOURCE_ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    stream = MemoryStream(Array[Byte](editor.data))
    assembly = None
    try:
        assembly = AssemblyDefinition.ReadAssembly(stream)
        editor._runtime_inspection_module = assembly.MainModule
        with proof_scope():
            yield
    finally:
        editor._runtime_inspection_module = None
        if assembly is not None:
            assembly.Dispose()
        stream.Dispose()


@lru_cache(maxsize=1)
def _scanner():
    import base64, hashlib
    from pathlib import Path
    from managed_scan_blob import BLOB, SOURCE_SHA256
    source=Path(__file__).parent/'inspection/ManagedScan.cs'
    if source.is_file() and hashlib.sha256(source.read_bytes()).hexdigest()!=SOURCE_SHA256:
        raise RuntimeError('修复组件校验失败。')
    from System import Array, Byte
    from System.Reflection import Assembly
    Assembly.Load(Array[Byte](base64.b64decode(BLOB)))
    from CIM2ModifierInspection import ManagedScan
    return ManagedScan


def candidate_methods(module,*needles):
    """Conservative full-module prefilter; exact guards inspect each candidate."""
    from System import Array, String
    return _scanner().Candidates(module,Array[String](needles))
