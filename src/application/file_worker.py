"""One persistent Qt thread serializes file use cases and owns all editors."""
from __future__ import annotations

from collections.abc import Callable
from copy import deepcopy
from dataclasses import dataclass
import logging
from os import getpid
from threading import get_native_id
from time import perf_counter_ns

from PySide6.QtCore import QObject, QThread, Qt, Signal, Slot
from application.editor_service import EditorService, OperationError

logger = logging.getLogger(__name__)
KINDS = frozenset({'inspect', 'find_backup', 'save', 'restore', 'repair'})


@dataclass(frozen=True)
class FileCommand:
    request_id: str
    kind: str
    args: tuple

    def __post_init__(self):
        if self.kind not in KINDS:
            raise ValueError(f'Unsupported file operation: {self.kind}')
        if not isinstance(self.request_id, str) or not isinstance(self.args, tuple):
            raise TypeError('FileCommand requires a string request ID and tuple arguments')
        object.__setattr__(self, 'args', deepcopy(self.args))


@dataclass(frozen=True)
class WorkerObservation:
    """Executor-captured scalar evidence; finished does not imply success."""
    request_id: str
    kind: str
    phase: str
    worker_pid: int
    worker_native_thread_id: int
    worker_timestamp_ns: int


class _Executor(QObject):
    started = Signal(str)
    completed = Signal(str, object)
    failed = Signal(str, object)

    def __init__(self, service: EditorService, *, observer: Callable[[WorkerObservation], None] | None = None):
        super().__init__()
        self._service = service
        self._observer = observer

    def _observe_safely(self, command: FileCommand, phase: str) -> None:
        try:
            sample = WorkerObservation(command.request_id, command.kind, phase,
                                       getpid(), get_native_id(), perf_counter_ns())
            self._observer(sample)
        except Exception:
            # A failed measurement must never change the file operation outcome.
            try:
                logger.warning('Worker observation failed (%s/%s)', command.request_id, phase, exc_info=True)
            except Exception:
                pass  # Even an unavailable diagnostic sink cannot affect a commit.

    @Slot(object)
    def execute(self, command: FileCommand) -> None:
        armed = self._observer is not None
        if armed:
            self._observe_safely(command, 'started')
        try:
            self.started.emit(command.request_id)
            try:
                result = getattr(self._service, command.kind)(*command.args)
            except Exception as exc:
                error = exc if isinstance(exc, OperationError) else OperationError('worker_failed', str(exc))
                logger.exception('Background file operation %s (%s)', error.diagnostic_id, command.kind)
                self.failed.emit(command.request_id, error)
            else:
                self.completed.emit(command.request_id, result)
        finally:
            if armed:
                self._observe_safely(command, 'finished')


class FileWorker(QObject):
    """GUI-side guard. Every service call runs in the associated worker thread.

    Call submit/shutdown on the owning UI thread. `stopped` confirms graceful
    shutdown, allowing the window to close without waiting in the UI event loop.
    An optional bench-only observer runs on the executor thread. Use a bounded,
    nonblocking receiver such as SimpleQueue.put; never touch Qt UI objects there.
    """
    started = Signal(str)
    completed = Signal(str, object)
    failed = Signal(str, object)
    idle = Signal()
    stopped = Signal()
    _dispatch = Signal(object)

    def __init__(self, service: EditorService, *, observer: Callable[[WorkerObservation], None] | None = None):
        super().__init__()
        self._busy = False
        self._closing = False
        self._thread = QThread(self)
        self._executor = _Executor(service, observer=observer)
        self._executor.moveToThread(self._thread)
        self._dispatch.connect(self._executor.execute, Qt.ConnectionType.QueuedConnection)
        self._executor.started.connect(self.started, Qt.ConnectionType.QueuedConnection)
        self._executor.completed.connect(self._completed, Qt.ConnectionType.QueuedConnection)
        self._executor.failed.connect(self._failed, Qt.ConnectionType.QueuedConnection)
        self._thread.finished.connect(self._executor.deleteLater)
        self._thread.finished.connect(self.stopped)
        self._thread.start()

    @property
    def busy(self) -> bool:
        return self._busy

    def submit(self, command: FileCommand) -> bool:
        if QThread.currentThread() != self.thread():
            raise RuntimeError('Submit must run on the worker owner thread')
        if self._busy or self._closing:
            return False
        copied = deepcopy(command)
        self._busy = True
        self._dispatch.emit(copied)
        return True

    @Slot(str, object)
    def _completed(self, request_id: str, result: object) -> None:
        self._busy = False
        self.completed.emit(request_id, result)
        self._settle()

    @Slot(str, object)
    def _failed(self, request_id: str, error: OperationError) -> None:
        self._busy = False
        self.failed.emit(request_id, error)
        self._settle()

    def _settle(self) -> None:
        if not self._busy:
            self.idle.emit()
            if self._closing:
                self._thread.quit()

    def shutdown_when_idle(self) -> None:
        if QThread.currentThread() != self.thread():
            raise RuntimeError('Shutdown must run on the worker owner thread')
        self._closing = True
        if not self._busy:
            self._thread.quit()
