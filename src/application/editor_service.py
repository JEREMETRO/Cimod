"""Verified file use cases. Editors and CLR objects never leave an operation."""
from __future__ import annotations

from copy import deepcopy
from contextlib import contextmanager
from dataclasses import dataclass
import json
import logging
import os
from pathlib import Path
import shutil
import tempfile
import uuid

from assembly_editor import AssemblyEditor
import file_storage
from application.routing_backend import installed_editor, requested_editor, project
from model_settings import (ACTIVITY_PROBABILITY_DEFAULTS, CHAIN_DAY_TYPES,
                            CHAIN_TEMPLATES, EXPECTED_ASSEMBLY_SHA256, GROUPS, PLAN_DEFAULTS)
from application.settings_schema import (EditorSnapshot, FIELDS, FileIdentity, SaveScope, ValidatedChanges,
                                         format_value, validate_draft)

logger = logging.getLogger(__name__)
RECOVERY_SETTINGS = (*FIELDS, 'daily.enabled')


@dataclass(frozen=True)
class BackupRef:
    target: Path
    backup_path: Path
    sidecar_backup_path: Path | None
    created_at: str | None
    dll_sha256: str
    runtime_backup_path: Path | None = None
    runtime_targets: tuple[Path, ...] = ()


class OperationError(Exception):
    def __init__(self, code: str, message: str, file_state: str = 'unchanged',
                 diagnostic_id: str | None = None, backup: BackupRef | None = None):
        if file_state not in {'unchanged', 'rolled_back', 'unknown'}:
            raise ValueError('Invalid file state')
        super().__init__(message)
        self.code = code
        self.message = message
        self.file_state = file_state
        self.diagnostic_id = diagnostic_id or uuid.uuid4().hex
        self.backup = backup


@dataclass(frozen=True)
class SaveResult:
    snapshot: EditorSnapshot
    scope: SaveScope
    changed: bool
    backup: BackupRef | None


def _sidecar(path: Path) -> Path:
    return path.with_suffix(path.suffix + '.cim2mod.json')


def _remember_editor_settings(work: Path, values: dict) -> None:
    sidecar = _sidecar(work)
    meta = json.loads(sidecar.read_text(encoding='utf-8')) if sidecar.is_file() else {}
    meta['base_sha256'] = EXPECTED_ASSEMBLY_SHA256
    meta['modified_sha256'] = file_storage.sha256(work)
    meta['editor_settings'] = {key: values[key] for key in RECOVERY_SETTINGS if key in values}
    file_storage.drop_retired_schedule_setting(meta)
    sidecar.write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding='utf-8')


def _identity(path: Path) -> FileIdentity:
    from app_paths import RESOURCE_ROOT, BACKUP_ROOT
    from runtime64_contract import MANIFEST_SHA256
    from application.native_runtime import NativeRuntimeManager
    sidecar = _sidecar(path)
    native = NativeRuntimeManager(path, RESOURCE_ROOT / 'data/runtime64', BACKUP_ROOT, MANIFEST_SHA256)
    return FileIdentity(path.resolve(), file_storage.sha256(path),
                        file_storage.sha256(sidecar) if sidecar.exists() else None,
                        native.identity_digest())


def _merge(original: dict, updates: dict) -> dict:
    result = deepcopy(original)
    for key, value in updates.items():
        result[key] = _merge(result[key], value) if isinstance(result.get(key), dict) and isinstance(value, dict) else deepcopy(value)
    return result


def _cleanup_directory(path: Path) -> None:
    try:
        shutil.rmtree(path)
    except OSError:
        # Cleanup cannot invalidate a verified commit or mask its original error.
        logger.warning('Cleanup diagnostic %s; temporary material retained at %s',
                       uuid.uuid4().hex, path, exc_info=True)


@contextmanager
def _staging_directory(target: Path, prefix: str):
    folder = Path(tempfile.mkdtemp(prefix=prefix, dir=target.parent))
    try:
        yield folder
    finally:
        _cleanup_directory(folder)


class EditorService:
    def __init__(self, backup_root: Path, *, dpi_store=None, dpi_directory=None):
        self.backup_root = Path(backup_root)
        from application.player_dpi import WindowsLayers
        self._dpi_store = dpi_store if dpi_store is not None else (WindowsLayers() if os.name == "nt" else None)
        self._dpi_directory = Path(dpi_directory) if dpi_directory is not None else (
            Path(os.environ.get("LOCALAPPDATA", Path.home())) / "CIM2_Modifier" / "player-dpi")

    def _runtime_manager(self, path):
        from app_paths import RESOURCE_ROOT
        from runtime64_contract import MANIFEST_SHA256
        from application.native_runtime import NativeRuntimeManager
        return NativeRuntimeManager(path, RESOURCE_ROOT / 'data/runtime64', self.backup_root, MANIFEST_SHA256)

    def _dpi_executable(self, path):
        if self._dpi_store is None:
            return None
        manager = self._runtime_manager(path)
        if manager.game_root is None:
            return None
        executable = manager.game_root / 'CIM2.exe'
        return executable if executable.is_file() else None

    def _dpi_needs_upgrade(self, path, enabled):
        from application.player_dpi import DpiSession, PlayerDpiConflict, journal_path, plan

        executable = self._dpi_executable(path)
        if executable is None:
            return False
        executable = executable.resolve()
        try:
            journal = DpiSession(self._dpi_store, executable, journal_path(executable, self._dpi_directory))
            if journal.pending:
                return True
            if not enabled and journal.owner is None:
                return False
            return plan(self._dpi_store, executable, enabled, journal.owner).changed
        except (PlayerDpiConflict, OSError, ValueError):
            # Keep the editor usable so Save can report the specific conflict.
            return True

    def _refresh_dpi_readiness(self, snapshot):
        values = snapshot.values
        dpi_upgrade = self._dpi_needs_upgrade(snapshot.identity.path, bool(values.get('hidpi.enabled')))
        values['hidpi.dpi_requires_upgrade'] = dpi_upgrade
        values['hidpi.requires_upgrade'] = bool(values.get('hidpi.managed_requires_upgrade')) or dpi_upgrade

    def inspect(self, path: Path) -> EditorSnapshot:
        return self._inspect(path)

    def _inspect(self, path: Path, *, recover_timetable=False) -> EditorSnapshot:
        path = Path(path).resolve()
        try:
            identity = _identity(path)
            owner = installed_editor(path)
            editor = (owner or AssemblyEditor)(path)
            try:
                simulation_enabled, bus_timetable_enabled, percent = project(editor, recover_timetable)
                from managed_inspection import runtime_inspection
                with runtime_inspection(editor):
                    weights = editor.citizen_values()
                    schedule = editor.schedule_settings()
                    fixes = editor.game_fix_settings()
                    try:
                        autosave = editor.autosave_settings()
                        autosave_upgrade = editor.autosave_needs_upgrade()
                        hidpi = editor.hidpi_component_info()
                    except Exception as exc:
                        raise RuntimeError('修复组件校验失败。') from exc
                    values = {f'weights.{field}.{group}': items[index] for field, items in weights.items()
                              for index, group in enumerate(GROUPS)}
                    values.update({'transit.group_penalty': editor.group_penalty(),
                                   'transit.max_lines_enabled': schedule['max_lines_enabled'],
                                   'transit.max_lines': schedule['max_lines'] or 2,
                                   'transit.time_multiplier': schedule['transit_time_multiplier'],
                                   'transit.service_enabled': schedule['transit_service_enabled'],
                                   'transit.service_gap_minutes': schedule['transit_service_gap_minutes'],
                                   'transit.first_buffer_minutes': schedule['transit_first_departure_buffer_minutes'],
                                   'transit.search_strength': schedule['transit_search_strength'],
                                   'transit.candidate_percent': (schedule['transit_candidate_percent']
                                                                 if percent is None else percent),
                                   'transit.actual_walk': bool(owner and owner.walking and fixes['stage_transit']),
                                   'daily.enabled': schedule['enabled'], 'daily.chain_mode': schedule['chain_mode'],
                                   'fixes.ui_mesh_capacity': fixes['ui_mesh_capacity'],
                                   'fixes.stage_transit': fixes['stage_transit'],
                                   'fixes.multiplayer_sync': fixes['multiplayer_sync'],
                                   'fixes.bus_timetable': bus_timetable_enabled,
                                   'fixes.bus_timetable_requires_upgrade': editor._bus_timetable_requires_upgrade,
                                   'fixes.object_display': editor.object_display_settings(),
                                   'fixes.pov_camera': editor.pov_camera_settings(),
                                   'fixes.map_recovery': editor.map_recovery_settings()})
                    values.update({f'daily.{key}': schedule[key] for key in PLAN_DEFAULTS})
                    values['simulation.enabled'] = simulation_enabled
                    values['simulation.requires_upgrade'] = editor._simulation_requires_upgrade
                    runtime = self._runtime_manager(path)
                    values['simulation.x64_enabled'] = runtime.inspect()
                    values['simulation.runtime_targets'] = [str(p) for p in runtime.target_paths()]
                    values.update({'autosave.' + key: value for key, value in autosave.items()})
                    values['autosave.auto_city'] = not bool(autosave['city_name'])
                    values['autosave.requires_upgrade'] = autosave_upgrade
                    values['hidpi.enabled'] = hidpi['enabled']
                    values['hidpi.managed_requires_upgrade'] = hidpi['requires_upgrade']
                    values.update({'fixes.' + key + '_requires_upgrade': value
                                   for key, value in editor.repair_upgrade_settings().items()})
                    values.update({f'daily.{key}': value for key, value in schedule['activity_probabilities'].items()})
                    values.update({f'chains.{day}.{group}.{template}': count
                                   for day, groups in schedule['chain_probabilities'].items()
                                   for group, row in groups.items() for template, count in row.items()})
                    snapshot = EditorSnapshot(identity, values, editor.sidecar_meta, editor.trust_kind)
            finally:
                editor.close()
            self._check_identity(identity)
            self._refresh_dpi_readiness(snapshot)
            return snapshot
        except OperationError:
            raise
        except Exception as exc:
            raise self._error('inspect_failed', exc) from exc

    def _error(self, code: str, exc: Exception, state: str = 'unchanged', backup: BackupRef | None = None) -> OperationError:
        error = OperationError(code, str(exc), state, backup=backup)
        logger.error('File operation %s: %s', error.diagnostic_id, code, exc_info=True)
        return error

    def _check_identity(self, identity: FileIdentity) -> None:
        try:
            current = _identity(identity.path)
        except Exception as exc:
            raise self._error('external_change', exc) from exc
        if current != identity:
            raise OperationError('external_change', '游戏文件或对应设置已在外部更改，请重新读取。')

    def find_backup(self, identity: FileIdentity) -> BackupRef | None:
        manifest = self.backup_root / 'manifest.json'
        if not manifest.exists():
            return None
        try:
            record = json.loads(manifest.read_text(encoding='utf-8')).get(str(identity.path))
            if not record:
                return None
            path = Path(record['backup'])
            if not path.is_file() or file_storage.sha256(path) != record['sha256']:
                return None
            sidecar = Path(record['sidecar_backup']) if record.get('sidecar_backup') else None
            if sidecar is not None and not sidecar.is_file():
                return None
            if sidecar is not None:
                if record.get('sidecar_sha256') and file_storage.sha256(sidecar) != record['sidecar_sha256']:
                    return None
                if not file_storage._trusted_sidecar(sidecar, record['sha256']):
                    return None
            native = Path(record['native_runtime_backup']) if record.get('native_runtime_backup') else None
            if native is not None and not (native / 'record.json').is_file():
                return None
            targets = self._runtime_manager(identity.path).backup_target_paths(native) if native is not None else ()
            return BackupRef(identity.path, path, sidecar, record.get('created_at'), record['sha256'], native, targets)
        except Exception as exc:
            raise self._error('backup_lookup_failed', exc) from exc

    def _backup(self, identity: FileIdentity) -> BackupRef:
        file_storage.backup(identity.path, self.backup_root)
        manifest = self.backup_root / 'manifest.json'
        records = json.loads(manifest.read_text(encoding='utf-8'))
        record = records[str(identity.path)]
        native = None
        # file_storage preserves the first managed baseline. Its native
        # companion must be pinned too, rather than replaced on later saves.
        if not record.get('native_runtime_backup'):
            manager = self._runtime_manager(identity.path)
            if manager.inspect() and record['sha256'] != identity.dll_sha256:
                baseline = manager.baseline_path
                if (baseline / 'record.json').is_file():
                    native = baseline
            else:
                native = manager.capture_state()
        if native is not None:
            records[str(identity.path)]['native_runtime_backup'] = str(native)
            temporary = manifest.with_name('manifest.native.' + uuid.uuid4().hex + '.tmp')
            try:
                temporary.write_text(json.dumps(records, ensure_ascii=False, indent=2), encoding='utf-8')
                temporary.replace(manifest)
            finally:
                temporary.unlink(missing_ok=True)
        ref = self.find_backup(identity)
        if ref is None:
            raise OSError('创建的备份未通过指纹验证')
        return ref

    def save(self, snapshot: EditorSnapshot, changes: ValidatedChanges, scope: SaveScope) -> SaveResult:
        scope = SaveScope(scope)
        self._check_identity(snapshot.identity)
        repair_keys = {SaveScope.MAP_FIX: 'fixes.map_recovery',
                       SaveScope.UI_FIX: 'fixes.ui_mesh_capacity',
                       SaveScope.BUS_TIMETABLE_FIX: 'fixes.bus_timetable',
                       SaveScope.MULTIPLAYER_FIX: 'fixes.multiplayer_sync'}
        allowed = ({'fixes.stage_transit', 'transit.actual_walk'} if scope == SaveScope.STAGE_FIX else
                   {repair_keys[scope]} if scope in repair_keys else
                   frozenset(k for k in changes.dirty_keys if k.startswith('simulation.'))
                   if scope == SaveScope.SIMULATION_FIX else changes.dirty_keys)
        dirty = changes.dirty_keys & allowed
        if not dirty:
            backup = self.find_backup(snapshot.identity)
            enabled = bool(snapshot.values.get('hidpi.enabled'))
            if scope != SaveScope.ALL_CHANGES or not self._dpi_needs_upgrade(snapshot.identity.path, enabled):
                return SaveResult(deepcopy(snapshot), scope, False, backup)
            try:
                result, changed = self._commit_player_dpi(snapshot, None, None, backup, None, enabled)
            except OperationError:
                raise
            except Exception as error:
                raise self._error('dpi_commit_failed', error, backup=backup) from error
            return SaveResult(result, scope, changed, backup)
        if any(key.startswith(('daily.', 'chains.')) for key in dirty) and not changes.include_daily_plan:
            raise OperationError('invalid_scope', '日常活动草稿未纳入保存范围。')
        # Values from unselected pages never override the disk snapshot.
        values = deepcopy(snapshot.values)
        values.update({key: deepcopy(changes.values[key]) for key in dirty})
        backup = None
        committing = False
        try:
            desired_native = bool(snapshot.values.get('simulation.x64_enabled'))
            if dirty & {'simulation.enabled', 'simulation.x64_enabled'}:
                desired_native = bool(values.get('simulation.enabled') and values.get('simulation.x64_enabled'))
            native_plan = (None if dirty == {'fixes.bus_timetable'} else
                           self._runtime_manager(snapshot.identity.path).prepare(desired_native,
                               audio_enabled=bool(values.get('simulation.enabled'))))
            backup = self._backup(snapshot.identity)
            with _staging_directory(snapshot.identity.path, '.cim2mod.transaction.') as folder:
                work = folder / snapshot.identity.path.name
                source = snapshot.identity.path
                owner = installed_editor(source)
                changing = dirty & {'fixes.stage_transit', 'transit.actual_walk'}
                if owner and changing and owner is not requested_editor(values):
                    pristine = self._pristine(source, backup)
                    staged = self._rebuild(work, pristine, values)
                else:
                    shutil.copy2(source, work)
                    if _sidecar(source).exists():
                        shutil.copy2(_sidecar(source), _sidecar(work))
                    apply_values = values if scope == SaveScope.ALL_CHANGES else dict(values, **{'autosave.requires_upgrade': False})
                    self._apply(work, apply_values, dirty, changes.include_daily_plan)
                    staged = self.inspect(work)
                if staged.values.get('fixes.pov_camera') != values.get('fixes.pov_camera'):
                    raise RuntimeError('修复安装校验失败。')
                for key in dirty:
                    actual = native_plan.expected_enabled if key == 'simulation.x64_enabled' else staged.values.get(key)
                    if actual != values[key]:
                        raise ValueError(f'暂存结果未通过复读验证：{key}')
                    upgrade_key = key + '_requires_upgrade'
                    if (key in ('fixes.map_recovery', 'fixes.multiplayer_sync', 'fixes.object_display', 'fixes.stage_transit') and
                            values.get(upgrade_key) is True and
                            staged.values.get(upgrade_key) is not False):
                        raise RuntimeError('修复安装校验失败。')
                if ('hidpi.enabled' in dirty and values.get('hidpi.requires_upgrade') is True
                        and staged.values.get('hidpi.requires_upgrade') is not False):
                    raise RuntimeError('修复安装校验失败。')
                if ('simulation.enabled' in dirty and values.get('simulation.requires_upgrade') is True
                        and staged.values.get('simulation.requires_upgrade') is not False):
                    raise RuntimeError('修复安装校验失败。')
                saved_values = dict(staged.values)
                if native_plan is not None:
                    saved_values['simulation.x64_enabled'] = native_plan.expected_enabled
                _remember_editor_settings(work, saved_values)
                self._check_identity(snapshot.identity)
                committing = True
                staged_sidecar = _sidecar(work) if _sidecar(work).exists() else None
                if 'hidpi.enabled' in dirty:
                    result, _ = self._commit_player_dpi(snapshot, work, staged_sidecar, backup, native_plan,
                                                        bool(staged.values.get('hidpi.enabled')))
                else:
                    result = self._commit_and_read(snapshot, work, staged_sidecar, backup, native_plan=native_plan)
                return SaveResult(result, scope, True, backup)
        except OperationError:
            raise
        except Exception as exc:
            state = getattr(exc, 'file_state', 'unchanged') if committing else 'unchanged'
            raise self._error('commit_failed' if state != 'unchanged' else 'save_failed', exc, state, backup) from exc

    def _apply(self, work: Path, values: dict, dirty: frozenset[str], include_daily: bool) -> None:
        owner = installed_editor(work) or requested_editor(values)
        bus_key = 'fixes.bus_timetable'
        if owner.walking:
            from application.simulation_context import prepare_work, patch_managed
            if dirty == {bus_key}:
                self._patch_bus_timetable(work, values[bus_key])
                return
            prior_simulation = prepare_work(work)
            prior_bus = self._patch_bus_timetable(work, False)
        else:
            from classic293.simulation_context import prepare_work, patch_managed
            from classic293.classic_bus import stage
            prior_bus = b'CIM2.Bus\0' in work.read_bytes()
            stage(work, prior_bus)
            if dirty == {bus_key}:
                stage(work, values[bus_key], values['transit.candidate_percent'])
                return
            prior_simulation = prepare_work(work)
        bus_enabled = values[bus_key] if bus_key in dirty else prior_bus
        simulation_enabled = values.get('simulation.enabled', prior_simulation)
        original_meta = json.loads(_sidecar(work).read_text(encoding='utf-8')) if _sidecar(work).exists() else {}
        parameter_dirty = any(key.startswith(('weights.', 'transit.', 'daily.', 'chains.')) for key in dirty)
        schedule_written = False
        stage_upgrade = parameter_dirty and values.get('fixes.stage_transit') is True
        if dirty & {'fixes.ui_mesh_capacity', 'fixes.stage_transit', 'fixes.multiplayer_sync'} or stage_upgrade:
            editor = owner(work)
            try:
                editor.patch_game_fixes(
                    values['fixes.ui_mesh_capacity'] if 'fixes.ui_mesh_capacity' in dirty else None,
                    values['fixes.stage_transit'] if 'fixes.stage_transit' in dirty or stage_upgrade else None,
                    values['fixes.multiplayer_sync'] if 'fixes.multiplayer_sync' in dirty else None)
            finally:
                editor.close()
            original_meta = json.loads(_sidecar(work).read_text(encoding='utf-8')) if _sidecar(work).exists() else {}
        if parameter_dirty:
            editor = owner(work)
            try:
                if any(key.startswith('weights.') for key in dirty):
                    editor.patch_citizen_weights({field: [values[f'weights.{field}.{group}'] for group in GROUPS]
                                                 for field in editor.citizen_values()})
                if 'transit.group_penalty' in dirty:
                    editor.patch_group_penalty(values['transit.group_penalty'])
                transit = dict(transit_time_multiplier=values['transit.time_multiplier'],
                               max_lines=values['transit.max_lines'] if values['transit.max_lines_enabled'] else 0,
                               transit_service_enabled=values['transit.service_enabled'],
                               transit_service_gap_minutes=values['transit.service_gap_minutes'],
                               transit_first_departure_buffer_minutes=values['transit.first_buffer_minutes'],
                               transit_search_strength=values['transit.search_strength'])
                if 'transit.candidate_percent' in dirty:
                    transit['transit_candidate_percent'] = values['transit.candidate_percent']
                if include_daily:
                    kwargs = {key: values[f'daily.{key}'] for key in PLAN_DEFAULTS}
                    kwargs.update(activity_probabilities={key: values[f'daily.{key}'] for key in ACTIVITY_PROBABILITY_DEFAULTS},
                                  chain_mode=values['daily.chain_mode'],
                                  chain_probabilities={day: {group: {template: values[f'chains.{day}.{group}.{template}']
                                                                    for template in CHAIN_TEMPLATES} for group in GROUPS} for day in CHAIN_DAY_TYPES},
                                  **transit)
                    editor.patch_daily_plan_schedule(**kwargs)
                    schedule_written = True
                elif any(key.startswith('transit.') and key != 'transit.group_penalty' for key in dirty):
                    editor.patch_transit_options(**transit)
                    schedule_written = True
                else:
                    editor.write()
            finally:
                editor.close()
            updates = json.loads(_sidecar(work).read_text(encoding='utf-8'))
            if not schedule_written and 'plan_schedule' in original_meta:
                updates['plan_schedule'] = deepcopy(original_meta['plan_schedule'])
            meta = _merge(original_meta, updates)
            _sidecar(work).write_text(json.dumps(meta, ensure_ascii=False, indent=2), encoding='utf-8')
        if 'fixes.map_recovery' in dirty:
            editor = owner(work)
            try:
                editor.patch_map_recovery(values['fixes.map_recovery'])
            finally:
                editor.close()

        if 'fixes.object_display' in dirty:
            editor = owner(work)
            try:
                editor.patch_object_display(values['fixes.object_display'])
            finally:
                editor.close()

        autosave_dirty = {key.split('.', 1)[1]: values[key] for key in dirty
                          if key.startswith('autosave.') and key != 'autosave.auto_city'}
        if dirty & {'autosave.auto_city', 'autosave.city_name'}:
            autosave_dirty['city_name'] = '' if values.get('autosave.auto_city') else values['autosave.city_name']
        if autosave_dirty or values.get('autosave.requires_upgrade') is True:
            editor = owner(work)
            try:
                try:
                    editor.patch_autosave(**autosave_dirty)
                except Exception as exc:
                    raise RuntimeError('修复安装校验失败。') from exc
            finally:
                editor.close()

        if 'hidpi.enabled' in dirty:
            editor = owner(work)
            try:
                try:
                    editor.apply_hidpi_settings({'enabled': values['hidpi.enabled']})
                except Exception as exc:
                    raise RuntimeError('修复安装校验失败。') from exc
            finally:
                editor.close()

        if 'fixes.pov_camera' in dirty:
            editor = owner(work)
            try:
                editor.patch_pov_camera(values['fixes.pov_camera'])
            finally:
                editor.close()

        if not owner.walking:
            patch_managed(work, simulation_enabled)
            stage(work, bus_enabled, values['transit.candidate_percent'])
            return

        # The timetable sits inside the walk fences. Install inside-out.
        if simulation_enabled:
            from application.simulation_context import ensure_arrival
            ensure_arrival(work)
        if bus_enabled:
            self._patch_bus_timetable(work, True)
        patch_managed(work, simulation_enabled)

    @staticmethod
    def _patch_bus_timetable(work: Path, enabled: bool) -> bool:
        editor = AssemblyEditor(work)
        try:
            return editor.patch_bus_timetable(enabled)
        finally:
            editor.close()

    @staticmethod
    def _dpi_file_pair(target, sidecar):
        return file_storage.sha256(target), file_storage.sha256(sidecar) if sidecar is not None and sidecar.exists() else None

    def _commit_player_dpi(self, snapshot, work, sidecar, backup, native_plan, enabled):
        from application.player_dpi import locked_session

        target = snapshot.identity.path
        executable = self._dpi_executable(target)
        if executable is None:
            return self._commit_and_read(snapshot, work, sidecar, backup, native_plan=native_plan), False
        with locked_session(self._dpi_store, executable, self._dpi_directory) as dpi:
            self._check_identity(snapshot.identity)
            if work is not None and not enabled and dpi.owner is None and not dpi.pending:
                return self._commit_and_read(snapshot, work, sidecar, backup, native_plan=native_plan), False
            original = self._dpi_file_pair(target, _sidecar(target))
            recovered = bool(dpi.pending)
            dpi.recover(original, bool(snapshot.values.get('hidpi.enabled')))
            staged = original if work is None else self._dpi_file_pair(work, sidecar)
            changed = dpi.prepare(enabled, original, staged, native_plan is not None and native_plan.changed)
            try:
                if work is None:
                    result = self.inspect(target)
                    dpi.finish()
                    self._refresh_dpi_readiness(result)
                    return result, changed or recovered
                result = self._commit_and_read(snapshot, work, sidecar, backup, native_plan=native_plan,
                                               after_verified=dpi.finish if changed else None)
            except Exception as error:
                if dpi.pending and getattr(error, 'file_state', None) != 'unknown':
                    try:
                        dpi.abort(files_restored=self._dpi_file_pair(target, _sidecar(target)) == original)
                    except Exception as recovery:
                        raise self._error('dpi_rollback_failed', RuntimeError(
                            f'{error}；DPI 恢复记录已保留：{recovery}'), 'unknown', backup) from error
                raise
            self._refresh_dpi_readiness(result)
            return result, changed or recovered

    def _commit_and_read(self, snapshot: EditorSnapshot, work: Path, sidecar: Path | None, backup: BackupRef,
                         native_plan=None, after_verified=None) -> EditorSnapshot:
        if (native_plan is None or not native_plan.changed) and after_verified is None:
            return self._commit_pair_and_read(snapshot, work, sidecar, backup)
        # Keep the original pair through native verification and the DPI commit.
        target = snapshot.identity.path
        recovery = Path(tempfile.mkdtemp(prefix=target.name + '.cim2mod.runtime-pair.', dir=target.parent))
        old_dll, old_sidecar = recovery / 'original.dll', recovery / 'original.json'
        had_sidecar = _sidecar(target).exists()
        shutil.copy2(target, old_dll)
        if had_sidecar:
            shutil.copy2(_sidecar(target), old_sidecar)
        keep = False
        try:
            try:
                if native_plan is not None and native_plan.changed:
                    context = (native_plan.commit_context() if after_verified is None else
                               native_plan.commit_context(after_verified=after_verified))
                    with context:
                        result = self._commit_pair_and_read(snapshot, work, sidecar, backup)
                else:
                    result = self._commit_pair_and_read(snapshot, work, sidecar, backup)
                    after_verified()
                return result
            except Exception as error:
                unknown = getattr(error, 'file_state', None) == 'unknown'
                try:
                    with _staging_directory(target, '.cim2mod.runtime-rollback.') as folder:
                        restore = folder / target.name
                        shutil.copy2(old_dll, restore)
                        restore_meta = folder / 'restore.json' if had_sidecar else None
                        if restore_meta is not None:
                            shutil.copy2(old_sidecar, restore_meta)
                        file_storage.commit_file_pair(restore, restore_meta, target)
                except Exception as rollback:
                    keep = True
                    raise self._error('runtime_rollback_failed', RuntimeError(
                        f'运行文件恢复未完成；游戏文件恢复材料位于 {recovery}：{rollback}'), 'unknown', backup) from error
                if unknown:
                    keep = True
                raise self._error('runtime_commit_failed', RuntimeError(
                    f'{error}；游戏文件恢复材料：{recovery}' if unknown else str(error)),
                    'unknown' if unknown else 'rolled_back', backup) from error
        finally:
            if not keep:
                _cleanup_directory(recovery)

    def _commit_pair_and_read(self, snapshot: EditorSnapshot, work: Path, sidecar: Path | None, backup: BackupRef) -> EditorSnapshot:
        target = snapshot.identity.path
        recovery = Path(tempfile.mkdtemp(prefix=target.name + '.cim2mod.readback.', dir=target.parent))
        old_dll, old_sidecar = recovery / 'original.dll', recovery / 'original.json'
        keep = False
        try:
            shutil.copy2(target, old_dll)
            had_sidecar = _sidecar(target).exists()
            if had_sidecar:
                shutil.copy2(_sidecar(target), old_sidecar)
            try:
                file_storage.commit_file_pair(work, sidecar, target)
            except Exception as commit_error:
                if getattr(commit_error, 'file_state', None) == 'unknown':
                    keep = True
                    raise self._error('commit_failed', RuntimeError(f'提交结果无法确认；完整原文件副本保留在 {recovery}：{commit_error}'), 'unknown', backup) from commit_error
                raise
            try:
                return self.inspect(target)
            except Exception as read_error:
                try:
                    # Replacements consume their source files. Keep the sole
                    # original recovery pair untouched even if restore fails.
                    with _staging_directory(target, '.cim2mod.rollback-restore.') as restore_folder:
                        restore_dll = restore_folder / 'restore.dll'
                        restore_sidecar = restore_folder / 'restore.json' if had_sidecar else None
                        shutil.copy2(old_dll, restore_dll)
                        if restore_sidecar is not None:
                            shutil.copy2(old_sidecar, restore_sidecar)
                        file_storage.commit_file_pair(restore_dll, restore_sidecar, target)
                except Exception as rollback_error:
                    keep = True
                    raise self._error('readback_rollback_failed', RuntimeError(f'复读及恢复失败；原文件副本保留在 {recovery}：{rollback_error}'), 'unknown', backup) from rollback_error
                raise self._error('readback_failed', read_error, 'rolled_back', backup) from read_error
        finally:
            if not keep:
                _cleanup_directory(recovery)

    def restore(self, snapshot: EditorSnapshot, backup: BackupRef) -> SaveResult:
        self._check_identity(snapshot.identity)
        if backup.target.resolve() != snapshot.identity.path or self.find_backup(snapshot.identity) != backup:
            raise OperationError('invalid_backup', '备份与当前文件的清单不匹配。')
        try:
            native_plan = (self._runtime_manager(snapshot.identity.path).prepare_restore(backup.runtime_backup_path)
                           if backup.runtime_backup_path is not None else None)
            with _staging_directory(snapshot.identity.path, '.cim2mod.restore.') as folder:
                work = folder / snapshot.identity.path.name
                shutil.copy2(backup.backup_path, work)
                sidecar = _sidecar(work) if backup.sidecar_backup_path is not None else None
                if sidecar is not None:
                    shutil.copy2(backup.sidecar_backup_path, sidecar)
                staged = self.inspect(work)
                self._check_identity(snapshot.identity)
                result, _ = self._commit_player_dpi(snapshot, work, sidecar, backup, native_plan,
                                                     bool(staged.values.get('hidpi.enabled')))
                return SaveResult(result, SaveScope.ALL_CHANGES, True, backup)
        except OperationError:
            raise
        except Exception as exc:
            raise self._error('restore_failed', exc, getattr(exc, 'file_state', 'unchanged'), backup) from exc

    def _pristine(self, path: Path, backup: BackupRef | None) -> Path:
        pristine = self.backup_root / f'{path.name}.{EXPECTED_ASSEMBLY_SHA256[:16]}.bak'
        if backup is not None and backup.dll_sha256 == EXPECTED_ASSEMBLY_SHA256:
            pristine = backup.backup_path
        if not pristine.is_file() or file_storage.sha256(pristine) != EXPECTED_ASSEMBLY_SHA256:
            raise ValueError('找不到可用于重建的原版 DLL 备份，已保留当前文件和配置。')

        return pristine

    def _rebuild(self, work, pristine, previous, daily_default=False):
        shutil.copy2(pristine, work)
        clean = self.inspect(work)
        raw = {key: format_value(key, previous[key]) for key in FIELDS if key in previous
               and key != 'simulation.x64_enabled' and previous[key] is not None}
        changes = validate_draft(clean, raw, True, SaveScope.ALL_CHANGES)
        if not isinstance(changes, ValidatedChanges):
            raise ValueError('上次保存的设置无法恢复：' + changes[0].message)
        wanted = {key: previous[key] for key in RECOVERY_SETTINGS if previous.get(key) is not None
                  and key != 'simulation.x64_enabled'}
        daily_enabled = wanted.get('daily.enabled', daily_default)
        dirty = set(changes.dirty_keys)
        if daily_enabled:
            dirty.add('daily.enabled')
        self._apply(work, changes.values, frozenset(dirty), daily_enabled)
        staged = self.inspect(work)
        for key, value in wanted.items():
            if value != staged.values.get(key):
                label = FIELDS[key].label if key in FIELDS else '日常活动计划'
                raise ValueError('修复暂存文件的设置未通过验证：' + label)
        return staged

    def repair(self, path: Path) -> SaveResult:
        path = Path(path).resolve()
        try:
            identity = _identity(path)
            config = _sidecar(path)
            if not config.is_file():
                raise ValueError('找不到上次保存的配置文件，无法恢复原有设置。')
            meta = json.loads(config.read_text(encoding='utf-8'))
            if not isinstance(meta, dict) or meta.get('base_sha256') != EXPECTED_ASSEMBLY_SHA256:
                raise ValueError('上次保存的配置与此游戏版本不匹配。')
            previous = meta.get('editor_settings')
            if not isinstance(previous, dict):
                previous = self._inspect(path, recover_timetable=True).values
            if 'transit.actual_walk' not in previous and previous.get('fixes.stage_transit'):
                owner = installed_editor(path)
                previous = dict(previous, **{'transit.actual_walk': bool(owner and owner.walking)})
            pristine = self._pristine(path, self.find_backup(identity))
            with _staging_directory(path, '.cim2mod.repair.') as folder:
                work = folder / path.name
                staged = self._rebuild(work, pristine, previous, bool(meta.get('plan_schedule', {}).get('enabled')))
                _remember_editor_settings(work, dict(staged.values, **{
                    'simulation.x64_enabled': self._runtime_manager(path).inspect()}))
                self._check_identity(identity)
                # Keep the exact pre-repair pair separately from the clean baseline.
                recovery_root = self.backup_root / 'before-repair'
                recovery_root.mkdir(parents=True, exist_ok=True)
                recovery = Path(tempfile.mkdtemp(prefix='assembly-', dir=recovery_root)) / path.name
                shutil.copy2(path, recovery)
                shutil.copy2(config, _sidecar(recovery))
                if (file_storage.sha256(recovery) != identity.dll_sha256 or
                        file_storage.sha256(_sidecar(recovery)) != identity.sidecar_sha256):
                    raise OperationError('external_change', '游戏文件或配置已被外部改动。')
                self._check_identity(identity)
                original = EditorSnapshot(identity, previous, meta, 'recovery')
                reference = BackupRef(path, recovery, _sidecar(recovery), None, identity.dll_sha256)
                repaired = self._commit_pair_and_read(original, work, _sidecar(work), reference)
                return SaveResult(repaired, SaveScope.ALL_CHANGES, True, reference)
        except OperationError as error:
            if error.code != 'inspect_failed':
                raise
            raise self._error('repair_failed', RuntimeError('未能完整读取上一轮保存的配置：' + error.message)) from error
        except Exception as error:
            raise self._error('repair_failed', error, getattr(error, 'file_state', 'unchanged')) from error
