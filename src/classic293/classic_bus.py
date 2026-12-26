"""Attach the current timetable last and remove it first in a disposable editor view."""
import json
from pathlib import Path

import classic293.bus_timetable_patch as bus
from classic293.bus_hook_signatures import INSTALLED, OWNED, PATH_INSTALLED, PATH_BACKUP
from depot_vehicle_display import display_sites
from file_storage import sha256
from model_settings import EXPECTED_ASSEMBLY_SHA256
from classic293.classic_bridge import bridge
from classic293.classic_range import configure, DEFAULT


# Detect the installed implementation, independently of the app version and
# the on/off switch. Never upgrade an unsigned or partially installed runtime.
RELEASE_292 = '652133c9837217f3c26ee94653750ceeb4ee7c90ec7147f8c281bcaaae1ada66'
RELEASE_293 = '095c84df0285d031429d67076dd59928cac4060c1ead954162cced8c7a01270e'
LOOP_293 = '5c4fdd1258a750385c5ec1e4af6d47fa840cb7acd62409765ae5352fe4a62be4'
CURRENT_REVISION = 7
CURRENT = 'e021c0f2307b87aefb03d228b1cfbc1e86cf89a4b2cbf74b482cbbcaa5690d88'
EDITOR_292 = 'b2f38f996c89a255265b0fa4a1f46dcc25ce10873221b0438cac61465f09386e'
PREVIEW_292 = '73da9407e9565aed4d5c38c181ad64c321c079c3222d2225a7c13570f54fdbb3'


def bus_revision(m):
    import hashlib
    actual = bus._canonical(bus.contracts(m, OWNED))
    digest = hashlib.sha256(actual.encode()).hexdigest()
    if digest == CURRENT:
        revision = CURRENT_REVISION
    elif digest == LOOP_293:
        revision = 6
    elif digest == RELEASE_293:
        revision = 5
    elif digest == EDITOR_292:
        revision = 4
    elif digest == PREVIEW_292:
        revision = 3
    elif digest == RELEASE_292:
        revision = 2
    elif actual == bus._canonical(INSTALLED):
        revision = 1
    else:
        raise ValueError('班表组件校验失败。请恢复原版备份。')
    display_sites(m, installed=True)
    if m.GetType('CIM2ArrivalMargin') is None:
        for method, expected in [(bus._path_method(m), PATH_INSTALLED), (bus._path_backup(m), PATH_BACKUP)]:
            if bus._canonical(bus._method_contract(method)) != bus._canonical(expected):
                raise ValueError('班表路径校验失败。')
    elif bus._path_backup(m) is not None:
        raise ValueError('检测到重复的公交路径补丁。')
    return revision


def verify_bus(m):
    return bus_revision(m) == CURRENT_REVISION


def worker_enabled(m):
    owner = m.GetType('CIM2ArrivalMargin')
    return owner is not None and any(str(fn.Name).startswith('CIM2_SimOriginal_') for fn in owner.Methods)


def optimize(m, remove):
    from classic293.classic_quality import edit as quality
    from classic293.classic_quantum import edit as quantum
    if remove:
        quality(m, remove=True)
        quantum(m, remove=True)
    else:
        quantum(m)
        quality(m)


def strip(m):
    from classic293.stage_transit_patch import fingerprint, method_shape
    revision = bus_revision(m)
    if revision >= 2 and worker_enabled(m):
        optimize(m, True)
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
    return revision != CURRENT_REVISION


def project(editor):
    editor._bus_timetable_requires_upgrade = False
    enabled = any(str(t.TypeNamespace)=='CIM2.Bus' for t in editor.pe.net.mdtables.TypeDef)
    if not enabled and ('CIM2ArrivalMargin','CandidateBound') not in editor._method_tokens:
        return False, DEFAULT
    from classic293.simulation_optimization_editor import _read_raw
    def read(m):
        from System.IO import MemoryStream
        editor.classic_percent = configure(m)
        if enabled:
            editor._bus_timetable_requires_upgrade = strip(m)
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
    return enabled, editor.classic_percent


def stage(path, enable, percent=None):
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
        has_range = any(str(t.Name)=='CIM2ArrivalMargin' and any(str(fn.Name)=='CandidateBound' for fn in t.Methods) for t in m.Types)
        if not enable and not has_range:
            return
        if percent is None:
            configure(m)
            if enable:
                strip(m)
        elif enable:
            bus._install(m)
            if m.GetType('CIM2ArrivalMargin') is not None:
                bridge(m)
                if worker_enabled(m):
                    optimize(m, False)
        if percent is not None:
            configure(m,percent)
        a.Write(str(path))
    finally:
        a.Dispose()
        stream.Dispose()
    side = Path(str(path)+'.cim2mod.json')
    meta = json.loads(side.read_text(encoding='utf-8')) if side.exists() else {}
    meta.update(base_sha256=EXPECTED_ASSEMBLY_SHA256, modified_sha256=sha256(path))
    side.write_text(json.dumps(meta,ensure_ascii=False,indent=2),encoding='utf-8')
