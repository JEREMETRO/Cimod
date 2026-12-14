"""Rebuild the staged classic DLL from a verified original and matching saved settings."""
from pathlib import Path
from copy import deepcopy
import tempfile
import shutil
import json
import file_storage
from application.settings_schema import (FIELDS, EditorSnapshot, SaveScope, ValidatedChanges,
                                         format_value, validate_draft, parse_value)
from model_settings import EXPECTED_ASSEMBLY_SHA256
from classic_bus import stage

SETTINGS = (*FIELDS, 'daily.enabled')


def remember(work, values, previous=None):
    from application.editor_service import _sidecar
    side = _sidecar(work)
    meta = json.loads(side.read_text(encoding='utf-8')) if side.is_file() else {}
    # Keep extension metadata without copying incompatible newer patch descriptors.
    if previous:
        for key, value in previous.items():
            if key not in ('plan_schedule','game_fixes','simulation_optimization','editor_settings',
                           'base_sha256','modified_sha256','autosave','hidpi','bus_timetable'):
                meta.setdefault(key,value)
    old = (previous or meta).get('editor_settings')
    saved = dict(old) if isinstance(old,dict) else {}
    saved.update({k:values[k] for k in SETTINGS if k in values})
    meta.update(base_sha256=EXPECTED_ASSEMBLY_SHA256,modified_sha256=file_storage.sha256(work),
                editor_settings=saved)
    side.write_text(json.dumps(meta,ensure_ascii=False,indent=2),encoding='utf-8')


def repair(self, path, original=None):
    from application.editor_service import (_sidecar, _identity, _staging_directory,
                                             BackupRef, SaveResult, OperationError)
    path = Path(path).resolve()
    try:
        identity = _identity(path)
        config = _sidecar(path)
        if not config.is_file():
            raise ValueError('缺少和 DLL 配套的 .cim2mod.json，请找回原配置文件。')
        meta = json.loads(config.read_text(encoding='utf-8-sig'))
        if (not isinstance(meta,dict) or meta.get('base_sha256') != EXPECTED_ASSEMBLY_SHA256
                or meta.get('modified_sha256') != identity.dll_sha256):
            raise ValueError('当前 DLL 与配置文件不匹配，已保留原文件。')
        previous = meta.get('editor_settings')
        if isinstance(previous,dict):
            previous = {'transit.candidate_percent':10, **previous}
        if not isinstance(previous,dict) or any(k not in previous for k in SETTINGS):
            raise ValueError('配置缺少完整的上次保存设置，请先用原修改器重新保存。')
        if original is None:
            pristine = self.backup_root / f'{path.name}.{EXPECTED_ASSEMBLY_SHA256[:16]}.bak'
            if not pristine.is_file() or file_storage.sha256(pristine)!=EXPECTED_ASSEMBLY_SHA256:
                ref = self.find_backup(identity)
                if not ref or ref.dll_sha256!=EXPECTED_ASSEMBLY_SHA256:
                    raise OperationError('need_original','找不到已验证的原版备份。')
                pristine = ref.backup_path
        else:
            pristine = Path(original).resolve(strict=True)
        if file_storage.sha256(pristine)!=EXPECTED_ASSEMBLY_SHA256:
            raise ValueError('需要 v1.6.3 原版 Assembly-CSharp.dll 或对应的原版备份。')
        with _staging_directory(path,'.cim2mod.repair.') as folder:
            work = folder/path.name
            shutil.copy2(pristine,work)
            clean = self.inspect(work)
            if clean.identity.dll_sha256!=EXPECTED_ASSEMBLY_SHA256:
                raise ValueError('原版备份已变更。')
            wanted = {k:previous[k] for k in SETTINGS if k!='simulation.x64_enabled' and previous[k] is not None}
            raw = {k:format_value(k,wanted[k]) for k in FIELDS if k in wanted}
            changes = validate_draft(clean,raw,True,SaveScope.ALL_CHANGES)
            if not isinstance(changes,ValidatedChanges):
                raise ValueError('配置校验失败：'+changes[0].message)
            values = deepcopy(changes.values)
            dirty = set(changes.dirty_keys)
            for key in raw:
                if values.get(key)!=wanted[key]:
                    values[key] = parse_value(key,raw[key])
                    dirty.add(key)
            daily = wanted.get('daily.enabled',False)
            if type(daily) is not bool:
                raise ValueError('无效的日常活动设置。')
            if daily:
                dirty.add('daily.enabled')
            self._apply(work,values,frozenset(dirty),daily)
            stage(work,values['fixes.bus_timetable'],values['transit.candidate_percent'])
            actual_x64 = self._runtime_manager(path).inspect()
            remember(work,dict(values,**{'daily.enabled':daily,'simulation.x64_enabled':actual_x64}),meta)
            staged = self.inspect(work)
            for k,v in wanted.items():
                if staged.values.get(k)!=v or type(staged.values.get(k)) is not type(v):
                    raise ValueError('修复后设置不一致：'+k)
            self._check_identity(identity)
            before = self.backup_root/'before-repair'
            before.mkdir(parents=True,exist_ok=True)
            saved = Path(tempfile.mkdtemp(prefix='classic-',dir=before))/path.name
            shutil.copy2(path,saved)
            shutil.copy2(config,_sidecar(saved))
            if (file_storage.sha256(saved)!=identity.dll_sha256 or
                    file_storage.sha256(_sidecar(saved))!=identity.sidecar_sha256):
                raise OperationError('external_change','修复前备份校验失败。')
            ref = BackupRef(path,saved,_sidecar(saved),None,identity.dll_sha256)
            current = EditorSnapshot(identity,previous,meta,'recovery')
            self._check_identity(identity)
            result = self._commit_pair_and_read(current,work,_sidecar(work),ref)
            return SaveResult(result,SaveScope.ALL_CHANGES,True,ref)
    except OperationError:
        raise
    except Exception as exc:
        raise self._error('repair_failed',exc,getattr(exc,'file_state','unchanged')) from exc
