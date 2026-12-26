"""Packaged smoke protocol independent of GUI initialization."""
from __future__ import annotations

import json
import os
import shutil
import sys
from pathlib import Path
from model_settings import *
from assembly_editor import AssemblyEditor
from file_storage import sha256

def _unified_smoke_test(source: Path, pristine: bytes | None = None) -> dict:
    """Exercise the actual bundled Qt file service with all repair components."""
    from application.editor_service import EditorService
    from application.editor_session import EditorSession
    from application.settings_schema import SaveScope, ValidatedChanges
    target = source.with_name('AllFeatures.dll')
    sidecar = source.with_suffix(source.suffix + '.cim2mod.json')
    target_sidecar = target.with_suffix(target.suffix + '.cim2mod.json')
    if pristine is not None:
        # The legacy fixture has already been edited by the time it is copied
        # under this new name. Pin its verified original before switching engines.
        from hashlib import sha256 as digest
        from file_storage import backup
        if digest(pristine).hexdigest().upper() != EXPECTED_ASSEMBLY_SHA256:
            raise ValueError('Unexpected original DLL in packaged self-check')
        target_sidecar.unlink(missing_ok=True)
        target.write_bytes(pristine)
        backup(target, BACKUP_ROOT)
    shutil.copy2(source, target)
    if sidecar.exists():
        shutil.copy2(sidecar, target_sidecar)
    else:
        target_sidecar.unlink(missing_ok=True)
    service = EditorService(BACKUP_ROOT)
    session = EditorSession(service.inspect(target))
    selections = {
        'simulation.enabled': True,
        'fixes.ui_mesh_capacity': True,
        'fixes.object_display': True,
        'fixes.pov_camera': True,
        'fixes.stage_transit': True,
        'fixes.bus_timetable': True,
        'fixes.map_recovery': True,
        'fixes.multiplayer_sync': True,
        'hidpi.enabled': True,
        'autosave.quicksave_enabled': True,
        'autosave.interval_minutes': '1',
        'autosave.daily_enabled': True,
        'autosave.auto_city': False,
        'autosave.city_name': '联合验证市',
        'autosave.daily_directory': '',
    }
    for key, value in selections.items():
        session.set_value(key, value)
    changes = session.validate(SaveScope.ALL_CHANGES)
    if not isinstance(changes, ValidatedChanges):
        raise RuntimeError('Unified packaged smoke input rejected: ' + repr(changes))
    saved = service.save(session.snapshot, changes, SaveScope.ALL_CHANGES)
    snapshot = saved.snapshot  # save() already verifies and re-reads the committed pair.
    expected = dict(selections, **{'autosave.interval_minutes': 1})
    for key, value in expected.items():
        if snapshot.values.get(key) != value:
            raise RuntimeError('Unified packaged smoke readback differs: ' + key)
    if snapshot.identity.dll_sha256 != sha256(target):
        raise RuntimeError('Unified packaged smoke identity differs')
    return {'path': str(target), 'sha256': sha256(target),
            'verified_settings': expected, 'file_service': True}


def _camera_routes_smoke_test(source: Path) -> dict:
    """Produce both playable, camera-enabled DLLs using the frozen application."""
    from uuid import uuid4
    from application.editor_service import EditorService
    from application.editor_session import EditorSession
    from application.settings_schema import SaveScope, ValidatedChanges
    from application.routing_backend import installed_editor

    run = uuid4().hex[:12]
    service = EditorService(source.parent / ('camera-backups-' + run))
    outputs = {}
    for mode, walk in (('Classic', False), ('Walking', True)):
        target = source.with_name(f'Pov{mode}-{run}.dll')
        with target.open('xb') as output, source.open('rb') as original:
            shutil.copyfileobj(original, output)
        session = EditorSession(service.inspect(target))
        choices = {'simulation.enabled': True, 'fixes.pov_camera': True,
                   'fixes.stage_transit': True, 'transit.service_enabled': True,
                   'transit.actual_walk': walk, 'fixes.bus_timetable': True,
                   'hidpi.enabled': True, 'autosave.daily_enabled': False,
                   'autosave.quicksave_enabled': False}
        for key, value in choices.items():
            session.set_value(key, value)
        plan = session.validate(SaveScope.ALL_CHANGES)
        if not isinstance(plan, ValidatedChanges):
            raise RuntimeError(f'{mode} camera settings rejected: {plan!r}')
        saved = service.save(session.snapshot, plan, SaveScope.ALL_CHANGES)
        snapshot = service.inspect(target)
        if (not saved.changed or saved.snapshot.identity != snapshot.identity
                or installed_editor(target).walking != walk
                or any(snapshot.values.get(k) != v for k, v in choices.items())):
            raise RuntimeError(f'{mode} camera and routing readback failed')
        outputs[mode] = {'path': str(target), 'sha256': sha256(target), 'settings': choices}
    return outputs


def packaged_runtime_test(path: Path) -> dict:
    """Switch only an explicitly copied test game's real native components."""
    from application.editor_service import EditorService
    from application.editor_session import EditorSession
    from application.settings_schema import SaveScope
    target = path.resolve()
    if target.name.casefold() != 'assembly-csharp.dll' or 'test_workspace' not in {p.casefold() for p in target.parts}:
        raise ValueError('运行组件自检只允许使用 test_workspace 中的游戏副本。')
    service = EditorService(target.parents[2].parent / 'runtime-test-backups')
    snapshot = service.inspect(target)
    if snapshot.values['simulation.x64_enabled']:
        raise ValueError('运行组件自检必须从32位副本开始。')
    sequence = []
    for native64 in (False, True, False):
        session = EditorSession(snapshot)
        session.set_value('simulation.enabled', True)
        session.set_value('simulation.x64_enabled', native64)
        result = service.save(snapshot, session.validate(SaveScope.SIMULATION_FIX), SaveScope.SIMULATION_FIX)
        snapshot = result.snapshot
        if snapshot.values['simulation.enabled'] is not True or snapshot.values['simulation.x64_enabled'] is not native64:
            raise RuntimeError('运行组件自检复读失败。')
        sequence.append({'native64': native64, 'dll_sha256': snapshot.identity.dll_sha256,
                         'native_sha256': snapshot.identity.runtime_sha256})
    return {'ok': True, 'path': str(target), 'sequence': sequence, 'native_game_started': False}


def _timetable_upgrade_smoke_test(target: Path) -> dict:
    """Exercise the normal settings read, upgrade, and readback on a copied release DLL."""
    from application.editor_service import EditorService
    from application.editor_session import EditorSession
    from application.settings_schema import SaveScope, ValidatedChanges

    service = EditorService(target.parent / 'timetable-upgrade-backups')
    snapshot = service.inspect(target)
    key = 'fixes.bus_timetable'
    upgrade_key = key + '_requires_upgrade'
    if snapshot.values.get(key) is not True or snapshot.values.get(upgrade_key) is not True:
        raise RuntimeError('The upgrade fixture does not contain a previous released timetable patch')
    changes = EditorSession(snapshot).validate(SaveScope.BUS_TIMETABLE_FIX)
    if not isinstance(changes, ValidatedChanges) or changes.dirty_keys != {key}:
        raise RuntimeError('The settings editor did not offer a timetable-only upgrade')
    result = service.save(snapshot, changes, SaveScope.BUS_TIMETABLE_FIX)
    reopened = service.inspect(target)
    expected = dict(snapshot.values, **{upgrade_key: False})
    # A timetable upgrade can update the shared walking helper and clear the
    # routing upgrade indicator. The routing switch and its settings stay put.
    stage_key = 'fixes.stage_transit_requires_upgrade'
    expected[stage_key] = bool(expected[stage_key] and reopened.values[stage_key])
    if not result.changed or reopened.values != expected or reopened.identity.dll_sha256 != sha256(target):
        differences = sorted(key for key in expected.keys() | reopened.values.keys()
                             if expected.get(key) != reopened.values.get(key))
        raise RuntimeError('Timetable upgrade readback differs: ' + (', '.join(differences) or 'save status or DLL hash'))
    return {'ok': True, 'before_sha256': snapshot.identity.dll_sha256,
            'after_sha256': reopened.identity.dll_sha256, 'other_settings_preserved': True}


def _timetable_repair_smoke_test(previous_config: Path, pristine: bytes) -> dict:
    """Rebuild a fully unreadable DLL from the previous release's saved configuration."""
    from application.editor_service import EditorService, OperationError

    target = previous_config.with_name('DamagedTimetable.dll')
    sidecar = target.with_suffix('.dll.cim2mod.json')
    damaged = b'Unreadable timetable DLL used by packaged repair verification'
    config = previous_config.read_bytes()
    target.write_bytes(damaged)
    sidecar.write_bytes(config)
    backup_root = target.parent / 'damaged-timetable-backups'
    backup_root.mkdir(exist_ok=True)
    (backup_root / f'{target.name}.{EXPECTED_ASSEMBLY_SHA256[:16]}.bak').write_bytes(pristine)
    service = EditorService(backup_root)
    try:
        service.inspect(target)
    except OperationError as error:
        if error.code != 'inspect_failed':
            raise
    else:
        raise RuntimeError('The packaged repair fixture must fail identification')
    result = service.repair(target)
    if (not result.changed or result.backup.backup_path.read_bytes() != damaged
            or result.backup.sidecar_backup_path.read_bytes() != config
            or result.snapshot.values['fixes.bus_timetable'] is not True
            or result.snapshot.values['fixes.bus_timetable_requires_upgrade'] is not False):
        raise RuntimeError('Packaged repair did not preserve the damaged DLL and its configuration')
    return {'ok': True, 'identification_failed_before_repair': True,
            'rebuilt_sha256': result.snapshot.identity.dll_sha256, 'original_pair_backed_up': True}


def packaged_smoke_test(path: Path) -> dict:
    """Exercise bundled dnfile/pythonnet/Mono.Cecil against a disposable copy."""
    target = path.resolve()
    if target.name.lower() != "assembly-csharp.dll" or "test_workspace" not in {
            part.lower() for part in target.parts}:
        raise ValueError("打包自检只允许使用 test_workspace 中的 Assembly-CSharp.dll")
    if sha256(target) != EXPECTED_ASSEMBLY_SHA256:
        raise ValueError("打包自检必须从原始测试 DLL 开始")
    camera_routes = _camera_routes_smoke_test(target)
    previous = target.with_name('PreviousTimetable.dll')
    pristine = target.read_bytes()
    target.with_suffix(target.suffix + ".cim2mod.json").unlink(missing_ok=True)
    independent = target.with_name('TransitOnly.dll')
    shutil.copy2(target, independent)
    independent.with_suffix('.dll.cim2mod.json').unlink(missing_ok=True)
    AssemblyEditor(independent).patch_transit_options(max_lines=2)
    independent_settings = AssemblyEditor(independent).schedule_settings()
    if independent_settings['enabled'] or independent_settings['max_lines'] != 2:
        raise RuntimeError('独立公交补丁未正确写入')
    editor = AssemblyEditor(target)
    editor.patch_daily_plan_schedule(
        chain_mode="template",
        chain_probabilities=CHAIN_RECOMMENDED_BP,
        transit_service_enabled=True, max_lines=2,
    )
    check = AssemblyEditor(target)
    settings = check.schedule_settings()
    if settings.get("chain_mode") != "template":
        raise RuntimeError("打包自检未能重新读取模板模式")
    meta = json.loads(target.with_suffix(target.suffix + ".cim2mod.json").read_text(
        encoding="utf-8"))
    if meta.get("plan_schedule", {}).get("patch_version") != PLAN_PATCH_VERSION:
        raise RuntimeError("打包自检 sidecar 版本不符")
    game_target = target.with_name('GameRuntime.dll')
    game_source = target.with_name('GameRuntimeSource.dll')
    for suffix in ('', '.cim2mod.json'):
        shutil.copy2(str(game_source) + suffix, str(game_target) + suffix)
    game_editor = AssemblyEditor(game_target)
    game_settings = game_editor.schedule_settings()
    game_editor.patch_transit_options(
        game_settings['transit_time_multiplier'], game_settings['max_lines'], True,
        game_settings['transit_service_gap_minutes'], game_settings['transit_first_departure_buffer_minutes'],
        transit_search_strength=256)
    unified = _unified_smoke_test(game_target, pristine)
    upgrade = {}
    if previous.is_file():
        previous_config = previous.with_suffix('.dll.cim2mod.json')
        upgrade['timetable_repair'] = _timetable_repair_smoke_test(previous_config, pristine)
        upgrade['timetable_upgrade'] = _timetable_upgrade_smoke_test(previous)
    return {
        "ok": True,
        "patch_version": PLAN_PATCH_VERSION,
        "chain_mode": settings["chain_mode"],
        "modified_sha256": sha256(target),
        "game_runtime_sha256": sha256(game_target),
        "independent_transit_sha256": sha256(independent),
        "resource_root": str(RESOURCE_ROOT),
        "backup_root": str(BACKUP_ROOT),
        "unified": unified,
        "camera_routes": camera_routes,
        **upgrade,
    }
