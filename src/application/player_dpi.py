"""Plan current-user startup DPI compatibility for a selected CIM2 player.

This module performs no registry operation on import. The caller owns the
durable intent record and the file commit, and serializes work per player path.
"""
import hashlib
import json
import os
import re
import tempfile
from contextlib import contextmanager
from dataclasses import asdict, dataclass
from pathlib import Path
from typing import Protocol


class PlayerDpiConflict(RuntimeError):
    """The existing Windows compatibility setup must be preserved."""


@dataclass(frozen=True)
class LayerValue:
    text: str
    kind: int = 1  # REG_SZ


class LayerStore(Protocol):
    def read(self, executable: Path, *, machine: bool = False) -> LayerValue | None: ...

    def compare_exchange(self, executable: Path, expected: LayerValue | None,
                         replacement: LayerValue | None) -> bool: ...


@dataclass(frozen=True)
class DpiOwnership:
    executable: Path
    before: LayerValue | None
    installed: LayerValue


@dataclass(frozen=True)
class PlayerDpiPlan:
    executable: Path
    before: LayerValue | None
    after: LayerValue | None
    machine: LayerValue | None
    previous_owner: DpiOwnership | None
    next_owner: DpiOwnership | None

    @property
    def changed(self):
        return self.before != self.after


_LAYER_KEY = r'Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers'
_TOKEN = 'HIGHDPIAWARE'
_OPPOSED = frozenset({'DPIUNAWARE', 'GDIDPISCALING', 'PERPROCESSSYSTEMDPIFORCEOFF'})


def _tokens(value: LayerValue | None) -> frozenset[str]:
    if value is None:
        return frozenset()
    if value.kind != 1 or not isinstance(value.text, str) or '\0' in value.text.rstrip('\0'):
        raise PlayerDpiConflict('无法安全解析现有 Windows 游戏兼容性设置。')
    return frozenset(token.upper() for token in re.findall(r'[^ \t]+', value.text.rstrip('\0')))


def plan(store: LayerStore, executable: Path, enabled: bool,
         owner: DpiOwnership | None = None) -> PlayerDpiPlan:
    executable = executable.resolve(strict=True)
    if executable.name.casefold() != 'cim2.exe' or not executable.is_file():
        raise ValueError('需要实际游戏的 CIM2.exe 路径。')
    before = store.read(executable)
    machine = store.read(executable, machine=True)
    if owner is not None and (owner.executable != executable or before != owner.installed):
        raise PlayerDpiConflict('游戏兼容性设置已在修改器之外变更。')
    after = before
    next_owner = owner
    if enabled:
        tokens = _tokens(before) | _tokens(machine)
        if tokens & _OPPOSED:
            raise PlayerDpiConflict('现有 Windows DPI 兼容性设置与此修复冲突。')
        if _TOKEN not in tokens:
            text = before.text if before else '~ '
            if '\0' in text:
                raise PlayerDpiConflict('无法安全扩展带终止符的现有 Windows 游戏兼容性设置。')
            separator = ' ' if text and not text.endswith((' ', '\t')) else ''
            after = LayerValue(text + separator + _TOKEN)
            next_owner = DpiOwnership(executable, before, after)
    elif owner is not None:
        after = owner.before
        next_owner = None
    return PlayerDpiPlan(executable, before, after, machine, owner, next_owner)


def _exchange(store: LayerStore, intent: PlayerDpiPlan,
              expected: LayerValue | None, replacement: LayerValue | None) -> None:
    path = intent.executable
    if expected == replacement:
        if store.read(path) == expected:
            return
    elif store.compare_exchange(path, expected, replacement) and store.read(path) == replacement:
        return
    raise PlayerDpiConflict('Windows 游戏兼容性设置与计划不一致。')


def apply(store: LayerStore, intent: PlayerDpiPlan) -> DpiOwnership | None:
    if store.read(intent.executable, machine=True) != intent.machine:
        raise PlayerDpiConflict('系统级游戏兼容性设置已变更。')
    _exchange(store, intent, intent.before, intent.after)
    return intent.next_owner


def rollback(store: LayerStore, intent: PlayerDpiPlan) -> DpiOwnership | None:
    _exchange(store, intent, intent.after, intent.before)
    return intent.previous_owner


def reconcile(store: LayerStore, intent: PlayerDpiPlan, *,
              committed: bool) -> DpiOwnership | None:
    """Recover a previously persisted intent after the file state was proved."""
    current = store.read(intent.executable)
    if committed:
        if current == intent.after and store.read(intent.executable, machine=True) == intent.machine:
            return intent.next_owner
        return apply(store, intent)
    if current == intent.before:
        return intent.previous_owner
    return rollback(store, intent)


class WindowsLayers:
    """Thin HKCU adapter. Win32 exposes a checked update, not a native atomic CAS."""

    def read(self, executable: Path, *, machine: bool = False) -> LayerValue | None:
        import winreg

        hive = winreg.HKEY_LOCAL_MACHINE if machine else winreg.HKEY_CURRENT_USER
        try:
            with winreg.OpenKey(hive, _LAYER_KEY) as key:
                value, kind = winreg.QueryValueEx(key, str(executable))
        except FileNotFoundError:
            return None
        return LayerValue(value, kind)

    def compare_exchange(self, executable: Path, expected: LayerValue | None,
                         replacement: LayerValue | None) -> bool:
        import winreg

        if replacement is None and expected is None:
            return self.read(executable) is None
        if self.read(executable) != expected:
            return False
        # A path lock at the caller serializes modifier instances. External
        # Windows settings tools can still race the read/write pair.
        if replacement is None:
            with winreg.OpenKey(winreg.HKEY_CURRENT_USER, _LAYER_KEY, 0, winreg.KEY_SET_VALUE) as key:
                winreg.DeleteValue(key, str(executable))
        else:
            with winreg.CreateKeyEx(winreg.HKEY_CURRENT_USER, _LAYER_KEY, 0, winreg.KEY_SET_VALUE) as key:
                winreg.SetValueEx(key, str(executable), 0, replacement.kind, replacement.text)
        return True

def _value(record):
    return None if record is None else LayerValue(**record)


def _owner(record, executable):
    if record is None:
        return None
    if Path(record['executable']) != executable:
        raise PlayerDpiConflict('DPI 恢复记录对应另一游戏路径。')
    return DpiOwnership(executable, _value(record['before']), _value(record['installed']))


class DpiSession:
    """Persistent state for one executable. Use under its path lock."""

    def __init__(self, store, executable, journal):
        self.store, self.executable, self.journal = store, executable.resolve(), journal
        try:
            self.record = json.loads(journal.read_text(encoding='utf-8'))
        except FileNotFoundError:
            self.record = dict(schema=1, executable=str(self.executable), owner=None, pending=None)
        if self.record.get('schema') != 1 or Path(self.record['executable']) != self.executable:
            raise PlayerDpiConflict('DPI 恢复记录无法识别。')

    @property
    def pending(self):
        return self.record['pending']

    @property
    def owner(self):
        return _owner(self.record['owner'], self.executable)

    def _save(self, **changes):
        record = dict(self.record, **changes)
        self.journal.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.NamedTemporaryFile(mode='w', encoding='utf-8',
                                         dir=self.journal.parent, delete=False) as stream:
            temp = Path(stream.name)
            try:
                json.dump(record, stream, default=str)
                stream.flush()
                os.fsync(stream.fileno())
                stream.close()
                os.replace(temp, self.journal)
            finally:
                stream.close()
                temp.unlink(missing_ok=True)
        self.record = record

    def prepare(self, enabled, original_files, staged_files, native_changed):
        if self.pending:
            raise PlayerDpiConflict('请先完成之前的 DPI 恢复。')
        intent = plan(self.store, self.executable, enabled, _owner(self.record['owner'], self.executable))
        if intent.changed:
            self._save(pending=dict(intent=asdict(intent), original=list(original_files),
                                    staged=list(staged_files), native=bool(native_changed), phase='prepared'))
        return intent.changed

    def _intent(self):
        row = self.pending['intent']
        if Path(row['executable']) != self.executable:
            raise PlayerDpiConflict('DPI 恢复记录对应另一游戏路径。')
        return PlayerDpiPlan(self.executable, _value(row['before']), _value(row['after']),
                             _value(row['machine']), _owner(row['previous_owner'], self.executable),
                             _owner(row['next_owner'], self.executable))

    def _finalize(self, owner):
        self._save(owner=None if owner is None else asdict(owner), pending=None)

    def finish(self):
        if self.pending:
            intent = self._intent()
            self._save(pending=dict(self.pending, phase='registry_started'))
            self._finalize(apply(self.store, intent))

    def abort(self, *, files_restored):
        if not self.pending or not files_restored:
            return
        intent = self._intent()
        owner = (reconcile(self.store, intent, committed=False)
                 if self.pending['phase'] == 'registry_started' else intent.previous_owner)
        self._finalize(owner)

    def recover(self, files, enabled):
        if not self.pending:
            return
        intent = self._intent()
        current = list(files)
        if self.pending['native']:
            raise PlayerDpiConflict('上次事务同时改变了游戏运行文件，请先核对恢复材料。')
        if current == self.pending['original'] and (
                current != self.pending['staged'] or self.pending['phase'] == 'prepared'):
            self.abort(files_restored=True)
        elif current == self.pending['staged'] and enabled == (intent.next_owner is not None):
            if self.pending['phase'] == 'prepared':
                self.finish()
            else:
                self._finalize(reconcile(self.store, intent, committed=True))
        else:
            raise PlayerDpiConflict('上次事务的游戏文件状态无法确认，已保留 DPI 恢复记录。')


def journal_path(executable, directory):
    key = hashlib.sha256(os.path.normcase(str(executable)).encode('utf-8')).hexdigest()
    return directory / (key + '.json')


@contextmanager
def locked_session(store, executable, directory):
    import msvcrt

    executable = executable.resolve(strict=True)
    journal = journal_path(executable, directory)
    directory.mkdir(parents=True, exist_ok=True)
    with journal.with_suffix('.lock').open('a+b') as lock:
        lock.seek(0)
        try:
            msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)
        except OSError as error:
            raise PlayerDpiConflict('另一修改器实例正在更改该游戏的 DPI 设置。') from error
        try:
            yield DpiSession(store, executable, journal)
        finally:
            lock.seek(0)
            msvcrt.locking(lock.fileno(), msvcrt.LK_UNLCK, 1)
