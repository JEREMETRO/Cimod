"""File fingerprints and backup/restore compatibility helpers."""
from __future__ import annotations

from datetime import datetime, timezone
import hashlib
import json
import os
import shutil
import tempfile
from pathlib import Path
from app_paths import BACKUP_ROOT
from model_settings import EXPECTED_ASSEMBLY_SHA256

def drop_retired_schedule_setting(meta: dict) -> None:
    schedule = meta.get('plan_schedule')
    if isinstance(schedule, dict):
        schedule.pop('evening_supplement_percent', None)
    settings = meta.get('editor_settings')
    if isinstance(settings, dict):
        settings.pop('daily.evening_supplement_percent', None)


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for block in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest().upper()


def _trusted_sidecar(sidecar: Path, digest: str) -> bool:
    try:
        meta = json.loads(sidecar.read_text(encoding='utf-8'))
    except ValueError:
        return False
    return isinstance(meta, dict) and meta.get('base_sha256') == EXPECTED_ASSEMBLY_SHA256 and meta.get('modified_sha256') == digest


def backup(path: Path, backup_root: Path | None = None) -> Path:
    root = Path(backup_root) if backup_root is not None else BACKUP_ROOT
    root.mkdir(parents=True, exist_ok=True)
    manifest = root / "manifest.json"
    data = json.loads(manifest.read_text(encoding="utf-8")) if manifest.exists() else {}
    existing = data.get(str(path))
    if existing and Path(existing.get("backup", "")).exists():
        # Keep the first known-good baseline. Repeated saves must not turn a
        # previously modified file into the target used by "restore default".
        if not existing.get("sidecar_backup"):
            sidecar = path.with_suffix(path.suffix + ".cim2mod.json")
            if sidecar.exists() and sha256(path) == sha256(Path(existing["backup"])):
                if _trusted_sidecar(sidecar, sha256(path)):
                    sidecar_digest = sha256(sidecar)
                    sidecar_target = Path(str(existing["backup"]) + f'.{sidecar_digest[:16]}.cim2mod.json')
                    shutil.copy2(sidecar, sidecar_target)
                    existing["sidecar_backup"] = str(sidecar_target)
                    existing['sidecar_sha256'] = sidecar_digest
                    manifest.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
        return Path(existing["backup"])
    digest = sha256(path)
    target = root / f"{path.name}.{digest[:16]}.bak"
    if not target.exists():
        shutil.copy2(path, target)
    record = {"backup": str(target), "sha256": digest, 'created_at': datetime.now(timezone.utc).isoformat()}
    sidecar = path.with_suffix(path.suffix + ".cim2mod.json")
    if sidecar.exists():
        if _trusted_sidecar(sidecar, digest):
            sidecar_digest = sha256(sidecar)
            sidecar_target = Path(str(target) + f'.{sidecar_digest[:16]}.cim2mod.json')
            shutil.copy2(sidecar, sidecar_target)
            record["sidecar_backup"] = str(sidecar_target)
            record['sidecar_sha256'] = sidecar_digest
    data[str(path)] = record
    manifest.write_text(json.dumps(data, ensure_ascii=False, indent=2), encoding="utf-8")
    return target


def restore(path: Path, backup_root: Path | None = None) -> Path:
    root = Path(backup_root) if backup_root is not None else BACKUP_ROOT
    manifest = root / "manifest.json"
    if not manifest.exists():
        raise FileNotFoundError("没有找到本工具创建的备份")
    data = json.loads(manifest.read_text(encoding="utf-8"))
    record = data.get(str(path))
    if not record or not Path(record["backup"]).exists():
        raise FileNotFoundError("没有找到该文件的本工具备份")
    shutil.copy2(record["backup"], path)
    sidecar = path.with_suffix(path.suffix + ".cim2mod.json")
    saved_sidecar = record.get("sidecar_backup")
    if saved_sidecar and Path(saved_sidecar).exists():
        shutil.copy2(saved_sidecar, sidecar)
    else:
        sidecar.unlink(missing_ok=True)
    return Path(record["backup"])


class PairCommitError(OSError):
    def __init__(self, message: str, file_state: str, recovery: Path | None = None):
        super().__init__(message)
        self.file_state = file_state
        self.recovery = recovery


def _commit_assembly_pair(staged_dll: Path, staged_sidecar: Path, target: Path) -> None:
    commit_file_pair(staged_dll, staged_sidecar, target)


def commit_file_pair(staged_dll: Path, staged_sidecar: Path | None, target: Path) -> None:
    """Keep the selected DLL and its trusted metadata together on commit failure."""
    if not staged_dll.is_file() or (staged_sidecar is not None and not staged_sidecar.is_file()):
        raise FileNotFoundError('程序集或 sidecar 暂存文件缺失')
    sidecar = target.with_suffix(target.suffix + '.cim2mod.json')
    recovery = Path(tempfile.mkdtemp(prefix=target.name + '.cim2mod.rollback.', dir=target.parent))
    saved_dll, saved_sidecar = recovery / 'original.dll', recovery / 'original.json'
    had_sidecar = sidecar.exists()
    cleanup = True
    file_state = 'unchanged'
    try:
        shutil.copy2(target, saved_dll)
        if had_sidecar:
            shutil.copy2(sidecar, saved_sidecar)
        try:
            os.replace(staged_dll, target)
            if staged_sidecar is None:
                sidecar.unlink(missing_ok=True)
            else:
                os.replace(staged_sidecar, sidecar)
            file_state = 'unknown'  # Pair replaced; caller still needs verified readback.
        except Exception as commit_error:
            try:
                shutil.copy2(saved_dll, target)
                if had_sidecar:
                    shutil.copy2(saved_sidecar, sidecar)
                else:
                    sidecar.unlink(missing_ok=True)
                file_state = 'rolled_back'
            except Exception as rollback_error:
                cleanup = False
                raise PairCommitError(f'保存及恢复失败；原文件副本保留在 {recovery}', 'unknown', recovery) from rollback_error
            raise PairCommitError(str(commit_error), 'rolled_back') from commit_error
    finally:
        if cleanup:
            try:
                saved_dll.unlink(missing_ok=True)
                saved_sidecar.unlink(missing_ok=True)
                recovery.rmdir()
            except OSError as cleanup_error:
                raise PairCommitError(f'事务清理失败；请检查文件状态，恢复材料位于 {recovery}', file_state, recovery) from cleanup_error
