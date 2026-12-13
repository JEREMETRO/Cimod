"""Attach the current timetable last and remove it first in a disposable editor view."""
import json
from pathlib import Path

import bus_timetable_patch as bus
from bus_hook_signatures import INSTALLED, OWNED, PATH_INSTALLED, PATH_BACKUP
from depot_vehicle_display import display_sites
from file_storage import sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256
from classic_bridge import bridge


def verify_bus(m):
    if bus._canonical(bus.contracts(m, OWNED)) != bus._canonical(INSTALLED):
        raise ValueError('班表组件校验失败。请恢复原版备份。')
    display_sites(m, installed=True)
    if m.GetType('CIM2ArrivalMargin') is None:
        for method, expected in [(bus._path_method(m), PATH_INSTALLED), (bus._path_backup(m), PATH_BACKUP)]:
            if bus._canonical(bus._method_contract(method)) != bus._canonical(expected):
                raise ValueError('班表路径校验失败。')
    elif bus._path_backup(m) is not None:
        raise ValueError('检测到重复的公交路径补丁。')


def strip(m):
    from stage_transit_patch import fingerprint, method_shape
    verify_bus(m)
    if m.GetType('CIM2ArrivalMargin') is not None:
        # Reconstruct every prefix from the pinned bridge, compare complete bodies,
        # then leave only the original methods for the 0.2.8 inspectors.
        def snapshot(fn):
            return fingerprint(fn), method_shape(fn)
        observed = {}
        def detach(fn, count, has_local):
            body = fn.Body
            for _ in range(count):
                body.Instructions.RemoveAt(0)
            if has_local:
                body.Variables.RemoveAt(body.Variables.Count-1)
        def capture(fn, ops):
            local = fn.Name not in ('Allowed','WindowActive')
            if local:
                fn.Body.Variables.RemoveAt(fn.Body.Variables.Count-1)
            observed[str(fn.FullName)] = snapshot(fn)
            detach(fn, len(ops), local)
        bridge(m, capture)
        added = []
        bridge(m, record=added)
        for fn, count, local in added:
            if snapshot(fn) != observed[str(fn.FullName)]:
                raise ValueError('直线算路班表入口校验失败。')
            detach(fn,count,local)
    bus._remove(m)


def project(editor):
    if not any(str(t.TypeNamespace)=='CIM2.Bus' for t in editor.pe.net.mdtables.TypeDef):
        return False
    from simulation_optimization_editor import _read_raw
    def read(m):
        from System.IO import MemoryStream
        strip(m)
        stream = MemoryStream()
        try:
            m.Assembly.Write(stream)
            return bytearray(stream.ToArray())
        finally:
            stream.Dispose()
    data = _read_raw(editor,read)
    editor.pe.close()
    editor.data = data
    editor.pe = editor.dnfile.dnPE(data=bytes(data))
    editor._field_tokens.clear()
    editor._method_tokens.clear()
    editor._build_maps()
    return True


def stage(path, enable):
    # The caller owns this private transaction directory and backs up both files.
    from app_paths import RESOURCE_ROOT
    import clr
    clr.AddReference(str(RESOURCE_ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from Mono.Cecil import AssemblyDefinition
    from System.IO import MemoryStream
    from System import Array,Byte
    stream = MemoryStream(Array[Byte](path.read_bytes()))
    a = AssemblyDefinition.ReadAssembly(stream)
    try:
        m = a.MainModule
        if enable:
            bus._install(m)
            if m.GetType('CIM2ArrivalMargin') is not None:
                bridge(m)
        else:
            strip(m)
        a.Write(str(path))
    finally:
        a.Dispose()
        stream.Dispose()
    side = Path(str(path)+'.cim2mod.json')
    meta = json.loads(side.read_text(encoding='utf-8')) if side.exists() else {}
    meta.update(base_sha256=EXPECTED_ASSEMBLY_SHA256, modified_sha256=sha256(path))
    side.write_text(json.dumps(meta,ensure_ascii=False,indent=2),encoding='utf-8')
