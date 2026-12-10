"""Opt-in full-window measurement adapter; no Qt/native resources on import.

Root must wire the explicit --ui-measurement-config branch. Prepared Qt drivers
are unverified until separately scheduled. IO/file-session drivers are refused
until real backend-native timing and safety instrumentation is integrated.
"""
from __future__ import annotations

from dataclasses import dataclass
from copy import deepcopy
import gc
import json
import logging
import os
from pathlib import Path
from queue import Empty
import threading
import time
import uuid

PROTOCOL = 'modifier-product-ui-v1'
PAGES = ('preferences', 'transit', 'daily', 'repairs')
SIZES = ((1100, 760), (800, 560), (640, 480))
SCENARIOS = frozenset({'startup', 'idle', 'navigation', 'resize', 'io', 'lifecycle'})
SAFETY_STEPS = {
    'inspect': ('identity_checked', 'reread_verified'),
    'save': ('input_validated', 'identity_checked', 'backup_verified',
             'staging_verified', 'pair_committed', 'reread_verified'),
    'restore': ('identity_checked', 'backup_verified', 'staging_verified',
                'pair_committed', 'reread_verified'),
}


class MeasurementUnavailable(RuntimeError):
    """Requested scenario has no complete reviewed product driver."""


def _positive_integer(value):
    if type(value) is not int or value <= 0:
        raise ValueError('An actual positive integer timestamp/thread ID is required')
    return value


def _hash(value, length):
    if not isinstance(value, str) or len(value) != length or any(c not in '0123456789abcdef' for c in value):
        raise ValueError('A complete lowercase hexadecimal source/artifact hash is required')
    return value


def split_measurement_arguments(argv):
    """Pure parser. Root calls this before QApplication and strips only our pair."""
    remaining = list(argv)
    if any(value.startswith('--ui-measurement-config=') for value in remaining):
        raise ValueError('Use the explicit measurement flag/path pair')
    positions = [index for index, value in enumerate(remaining) if value == '--ui-measurement-config']
    if not positions:
        return remaining, None
    if len(positions) != 1:
        raise ValueError('Measurement config may be specified only once')
    index = positions[0]
    if index + 1 >= len(remaining):
        raise ValueError('Measurement config path is missing')
    path = Path(remaining[index + 1])
    if not path.is_absolute():
        raise ValueError('Measurement config path must be absolute')
    del remaining[index:index + 2]
    return remaining, path


@dataclass(frozen=True)
class MeasurementPlan:
    config_path: Path
    scenario: str
    cycle_kind: str | None
    event_file: Path
    control_file: Path
    artifact: dict


def load_plan(config_path):
    path = Path(config_path)
    if not path.is_absolute():
        raise ValueError('Measurement config path must be absolute')
    path = path.resolve()
    config = json.loads(path.read_text(encoding='utf-8'))
    if not isinstance(config, dict) or config.get('protocol') != PROTOCOL:
        raise ValueError('Unrecognized product measurement protocol')
    scenario = config.get('scenario')
    if scenario not in SCENARIOS:
        raise ValueError('Unsupported scenario; cold/DPI collection needs its own evidence')
    cycle_kind = config.get('cycle_kind')
    if scenario == 'lifecycle' and cycle_kind not in {'file_session', 'child_window'}:
        raise ValueError('Lifecycle needs an explicit cycle kind')
    channels = []
    for key in ('event_file', 'control_file'):
        channel = Path(config[key])
        if not channel.is_absolute() or channel.resolve().parent != path.parent:
            raise ValueError('Measurement channels must be confined beside their config')
        if channel.exists() and channel.stat().st_size:
            raise ValueError('Refusing reused nonempty measurement channels')
        channels.append(channel.resolve())
    if len({path, *channels}) != 3:
        raise ValueError('Config, event and control channels must be distinct')
    artifact = config.get('artifact')
    if not isinstance(artifact, dict) or artifact.get('kind') not in {'source', 'frozen'}:
        raise ValueError('Actual source/frozen artifact identity is required')
    if not Path(artifact['path']).is_absolute():
        raise ValueError('Artifact path must be absolute')
    expected_names = ({'Cimod.py', 'CIM2_Modifier.py'} if artifact['kind'] == 'source'
                      else {'Cimod.exe', 'CIM2_Modifier.exe'})
    if Path(artifact['path']).name not in expected_names:
        raise ValueError('Artifact must name the actual product entry/EXE')
    _hash(artifact.get('sha256'), 64)
    _hash(artifact.get('source_head'), 40)
    return MeasurementPlan(path, scenario, cycle_kind, *channels, deepcopy(artifact))


def require_supported_driver(plan):
    if plan.scenario == 'io' or (plan.scenario == 'lifecycle' and plan.cycle_kind == 'file_session'):
        raise MeasurementUnavailable('IO/file-session driver unavailable: real worker safety/timing instrumentation and owned-clone controller driver are not integrated')


def owned_clone(target, workspace):
    """Path precondition only; canonical hash/ownership must also be checked by parent."""
    target, root = Path(target).resolve(), Path(workspace).resolve()
    copies = root / 'jobs/test_workspace'
    if (target.name != 'Assembly-CSharp.dll' or target.parent.parent != copies
            or not target.parent.name.startswith('ui-measurement-') or not target.is_file()):
        raise ValueError('Only a parent-created fresh measurement clone is allowed')
    return target


class PaintLedger:
    def __init__(self, process_entry_ns, imports_finished_ns):
        self.entry = _positive_integer(process_entry_ns)
        self.imports = None
        if imports_finished_ns is not None:
            self.mark_imports_finished(imports_finished_ns)
        self.paint = None
        self.published = False

    def mark_imports_finished(self, timestamp_ns):
        timestamp_ns = _positive_integer(timestamp_ns)
        if self.imports is not None or timestamp_ns < self.entry:
            raise ValueError('Imports must finalize once after the actual entry')
        self.imports = timestamp_ns

    def queue_first(self, paint_finished_ns):
        _positive_integer(paint_finished_ns)
        if self.imports is None or paint_finished_ns < self.imports:
            raise ValueError('First paint predates actual imports')
        if self.paint is not None:
            return False
        self.paint = paint_finished_ns
        return True

    def publish_first(self, queued_ns):
        _positive_integer(queued_ns)
        if self.paint is None or self.published or queued_ns <= self.paint:
            raise ValueError('First frame must occur once, queued after actual post-super paint')
        self.published = True
        return {'process_entry_ns': self.entry, 'imports_finished_ns': self.imports,
                'paint_finished_ns': self.paint}


class ActionLedger:
    def __init__(self):
        self.pending = None
        self._seen = set()

    def begin(self, identity, submitted_ns, *, page=None, logical_size=None):
        _positive_integer(submitted_ns)
        if self.pending is not None or not isinstance(identity, str) or not identity or identity in self._seen:
            raise ValueError('Action must be unique and previous paint must be completed')
        if page is not None and page not in PAGES:
            raise ValueError('Unknown product page')
        if logical_size is not None and tuple(logical_size) not in SIZES:
            raise ValueError('Unknown measured logical size')
        if (page is None) == (logical_size is None):
            raise ValueError('Action needs exactly one page or logical-size target')
        self._seen.add(identity)
        self.pending = {'action_id': identity, 'submitted_ns': submitted_ns,
                        'page': page, 'logical_size': tuple(logical_size) if logical_size is not None else None}
        return dict(self.pending)

    def matches(self, *, page, logical_size):
        return self.pending is not None and (
            self.pending['page'] == page if self.pending['page'] is not None
            else self.pending['logical_size'] == tuple(logical_size))

    def finish(self, identity, paint_finished_ns):
        _positive_integer(paint_finished_ns)
        if (self.pending is None or self.pending['action_id'] != identity
                or paint_finished_ns < self.pending['submitted_ns']):
            raise ValueError('Missing, mismatched or earlier actual action paint')
        result, self.pending = self.pending, None
        return {**result, 'paint_finished_ns': paint_finished_ns}


class HeartbeatBoundary:
    """Admit work only after a real pulse and finish after a new terminal pulse.

    Callers pass timestamps returned by actual trace emission, never the timer's
    nominal interval or a timestamp invented to cover a missing callback.
    """
    def __init__(self):
        self.latest = None
        self.terminal_paint = None

    @property
    def may_start_work(self):
        return self.latest is not None and self.terminal_paint is None

    @property
    def completion_ready(self):
        return (self.terminal_paint is not None and self.latest is not None
                and self.latest > self.terminal_paint)

    def record_heartbeat(self, timestamp_ns):
        _positive_integer(timestamp_ns)
        if self.latest is not None and timestamp_ns <= self.latest:
            raise ValueError('Actual heartbeat timestamps must advance')
        self.latest = timestamp_ns

    def require_work_start(self):
        if not self.may_start_work:
            raise RuntimeError('Measured action must wait for the actual initial heartbeat')

    def request_completion(self, paint_event_ns):
        _positive_integer(paint_event_ns)
        if self.latest is None or self.terminal_paint is not None or paint_event_ns < self.latest:
            raise ValueError('Terminal actual paint must follow the observed heartbeat series once')
        self.terminal_paint = paint_event_ns

    def require_completion(self):
        if not self.completion_ready:
            raise RuntimeError('Scenario success must wait for an actual post-final-paint heartbeat')


class AcknowledgmentGate:
    def __init__(self):
        self.pending = None
        self._seen = set()

    def begin(self, checkpoint_id, timestamp_ns):
        _positive_integer(timestamp_ns)
        if self.pending is not None or not isinstance(checkpoint_id, str) or not checkpoint_id or checkpoint_id in self._seen:
            raise ValueError('Checkpoint must be unique and previous parent ACK completed')
        self._seen.add(checkpoint_id)
        self.pending = (checkpoint_id, timestamp_ns)

    def accept(self, checkpoint_id):
        if self.pending is None or checkpoint_id != self.pending[0]:
            raise ValueError('Unexpected, duplicate or stale parent checkpoint ACK')
        self.pending = None
        return True

    def check_deadline(self, timestamp_ns):
        _positive_integer(timestamp_ns)
        if self.pending is not None and timestamp_ns - self.pending[1] > 30_000_000_000:
            raise TimeoutError('Parent checkpoint ACK missing beyond the deadline')


def validate_worker_observation(observation, *, ui_native_thread_id, submitted_ns):
    """Future backend bridge: validate declarations, never invent native milestones.

    `_Executor` must capture real native thread ID and start/end. Service-owned
    safety_steps may become True only after the corresponding real step succeeds.
    This pure validation is a contract, not proof that such wiring exists.
    """
    _positive_integer(ui_native_thread_id)
    _positive_integer(submitted_ns)
    if not isinstance(observation, dict) or observation.get('kind') not in SAFETY_STEPS:
        raise ValueError('Actual inspect/save/restore worker observation required')
    if not isinstance(observation.get('request_id'), str) or not observation['request_id']:
        raise ValueError('Actual request identity required')
    worker_id = _positive_integer(observation.get('worker_native_thread_id'))
    started = _positive_integer(observation.get('started_ns'))
    finished = _positive_integer(observation.get('finished_ns'))
    if worker_id == ui_native_thread_id or not submitted_ns <= started <= finished:
        raise ValueError('Independent worker-native thread and actual ordered timings required')
    steps = observation.get('safety_steps')
    if not isinstance(steps, dict) or any(steps.get(step) is not True for step in SAFETY_STEPS[observation['kind']]):
        raise ValueError('Missing actual service safety milestones')
    return deepcopy(observation)


@dataclass(frozen=True)
class WorkerTimingPair:
    request_id: str
    kind: str
    worker_pid: int
    worker_native_thread_id: int
    started_ns: int
    finished_ns: int


class WorkerObservationIndex:
    """Join executor scalar records and actual result signals; never certify IO."""
    FIELDS = ('request_id', 'kind', 'phase', 'worker_pid',
              'worker_native_thread_id', 'worker_timestamp_ns')

    def __init__(self, *, worker_pid, ui_native_thread_id):
        self.worker_pid = _positive_integer(worker_pid)
        self.ui_native_thread_id = _positive_integer(ui_native_thread_id)
        self.samples = {}
        self.results = {}

    def accept(self, observation):
        if isinstance(observation, dict):
            if set(observation) != set(self.FIELDS):
                raise ValueError('Worker payload must contain only the six scalar fields')
            row = dict(observation)
        else:
            row = {key: getattr(observation, key) for key in self.FIELDS}
        if (not isinstance(row['request_id'], str) or not row['request_id']
                or row['kind'] not in {'inspect', 'save', 'restore', 'find_backup'}
                or row['phase'] not in {'started', 'finished'}):
            raise ValueError('Actual worker request/kind/phase required')
        for key in ('worker_pid', 'worker_native_thread_id', 'worker_timestamp_ns'):
            _positive_integer(row[key])
        if row['worker_pid'] != self.worker_pid or row['worker_native_thread_id'] == self.ui_native_thread_id:
            raise ValueError('Worker observation must originate in this process on an independent native thread')
        previous = self.samples.get(row['request_id'], {})
        if row['phase'] in previous:
            raise ValueError('Duplicate worker observation phase')
        phases = {**previous, row['phase']: row}
        if len(phases) == 2:
            start, end = phases['started'], phases['finished']
            if (any(start[key] != end[key] for key in ('kind', 'worker_pid', 'worker_native_thread_id'))
                    or start['worker_timestamp_ns'] > end['worker_timestamp_ns']):
                raise ValueError('Worker observation pair has mismatched identity or time order')
        self.samples[row['request_id']] = phases
        return dict(row)

    def note_result(self, request_id, succeeded):
        if (not isinstance(request_id, str) or not request_id or type(succeeded) is not bool
                or request_id in self.results):
            raise ValueError('Actual unique worker outcome required')
        self.results[request_id] = succeeded

    def ready(self, request_id):
        phases = self.samples.get(request_id, {})
        if len(phases) != 2 or request_id not in self.results:
            return None
        start, end = phases['started'], phases['finished']
        pair = WorkerTimingPair(request_id, start['kind'], start['worker_pid'], start['worker_native_thread_id'],
                                start['worker_timestamp_ns'], end['worker_timestamp_ns'])
        return pair, self.results[request_id]

    @property
    def incomplete_requests(self):
        return tuple(sorted(identity for identity in set(self.samples) | set(self.results)
                            if self.ready(identity) is None))


def drain_worker_observations(observation_queue, index, emit):
    """UI-only nonblocking drain. Preserve executor clock fields in raw records."""
    if threading.get_native_id() != index.ui_native_thread_id:
        raise RuntimeError('Worker trace records must be consumed on the actual UI thread')
    while True:
        try:
            observation = observation_queue.get_nowait()
        except Empty:
            return
        row = index.accept(observation)
        emit('worker_task_observed', **row)


def display_snapshot(window):
    """Observe current Qt display/surface/style; never infer a GPU renderer."""
    from PySide6.QtWidgets import QApplication
    screen, handle = window.screen(), window.windowHandle()
    if screen is None or handle is None:
        raise ValueError('Actual target screen/window handle is unavailable')
    qpa = QApplication.platformName()
    synthetic = qpa in {'offscreen', 'minimal'} or any(
        os.environ.get(key) for key in ('QT_SCALE_FACTOR', 'QT_SCREEN_SCALE_FACTORS'))
    geometry = screen.geometry()
    name = screen.name() or f'{qpa} screen ({geometry.x()},{geometry.y()},{geometry.width()}x{geometry.height()})'
    return {'screen': name, 'dpr': handle.devicePixelRatio(),
            'renderer': f'Qt surface={handle.surfaceType().name}; style={window.style().metaObject().className()}',
            'scale_mode': 'synthetic' if synthetic else 'physical',
            'qpa': qpa, 'qpa_platform': qpa}


def create_measurement_window(worker, *, config_path, trace, environment_provider,
                              process_entry_ns, imports_finished_ns, backup_root=None,
                              worker_observation_queue=None):
    """Explicit-mode factory only. Returns an actual ModifierWindow subclass.

    trace must be platform ProductTrace(target_module='ui.window.ModifierWindow').
    environment_provider(window) must freshly capture target/context, not echo
    the config environment. Root must keep the returned window alive as usual.
    """
    plan = load_plan(config_path)
    require_supported_driver(plan)  # Refuse unresolved drivers before importing Qt.
    if not callable(environment_provider) or worker is None:
        raise ValueError('Actual worker and fresh target environment provider are required')
    if worker_observation_queue is not None and not callable(getattr(worker_observation_queue, 'get_nowait', None)):
        raise ValueError('Worker observation queue must support nonblocking get_nowait')
    config = getattr(trace, 'config', {})
    if (not callable(getattr(trace, 'emit', None)) or not callable(getattr(trace, 'read_commands', None))
            or config.get('protocol') != PROTOCOL or config.get('scenario') != plan.scenario
            or config.get('artifact') != plan.artifact):
        raise ValueError('Trace transport does not match the explicit product configuration')
    ledger = PaintLedger(process_entry_ns, imports_finished_ns)
    from PySide6.QtCore import QObject, QTimer, Qt
    from PySide6.QtWidgets import QApplication, QDialogButtonBox
    from ui.window import ModifierWindow

    class Observer(QObject):
        def __init__(self, window):
            super().__init__(window)
            self.window = window
            self.trace = trace
            self.actions = ActionLedger()
            self.heartbeat_bounds = HeartbeatBoundary()
            self.ack = AcknowledgmentGate()
            self.worker_metadata = (WorkerObservationIndex(worker_pid=os.getpid(),
                                    ui_native_thread_id=threading.get_native_id())
                                    if worker_observation_queue is not None else None)
            self.first_ns = None
            self.failed = False
            self.finished = False
            self.closing = False
            self.stopped = False
            self.queued_action = None
            self.timer_list = []
            self.stage = 'waiting_for_first_paint'
            self.index = 0
            self.cycle = 0
            self.dialog = None
            self.dialog_destroyed = False
            self.child_deadline = None
            self.driver_deadline = None
            self.resize_start = None
            self.control = self.timer(20, self.poll_control)
            self.heartbeat = self.timer(16, self.heartbeat_tick, start=False)
            self.runtime = self.timer(1000, self.idle_checkpoint, start=False)
            self.driver = self.timer(20, self.advance, start=False)
            # A distinct timer can deliver inside About's nested modal loop;
            # the timer whose slot opened that loop must not be reused for close.
            self.dialog_timer = self.timer(20, self.poll_dialog, start=False)
            worker.stopped.connect(self.worker_stopped)
            if self.worker_metadata is not None:
                worker.completed.connect(lambda identity, _result: self.guard(
                    lambda: self.worker_metadata.note_result(identity, True)))
                worker.failed.connect(lambda identity, _error: self.guard(
                    lambda: self.worker_metadata.note_result(identity, False)))

        def timer(self, interval, function, *, start=True):
            timer = QTimer(self)
            timer.setTimerType(Qt.TimerType.PreciseTimer)
            timer.setInterval(interval)
            timer.timeout.connect(lambda: self.guard(function))
            self.timer_list.append(timer)
            if start:
                timer.start()
            return timer

        def guard(self, function):
            if self.failed or self.stopped:
                return
            try:
                function()
            except Exception as exc:
                self.fail(exc)

        def emit(self, event, **fields):
            environment = environment_provider(self.window)
            if not isinstance(environment, dict):
                raise ValueError('Fresh target environment snapshot missing')
            environment = deepcopy(environment)
            environment['display'] = {
                **environment.get('display', {}), **display_snapshot(self.window),
            }
            return self.trace.emit(event, environment=environment, **fields)

        def fail(self, error):
            if self.failed:
                return
            self.failed = True
            for timer in self.timer_list:
                timer.stop()
            try:
                self.emit('measurement_failed', scenario=plan.scenario, ok=False,
                          error=f'{type(error).__name__}: {error}')
            except Exception:
                logging.getLogger(__name__).exception('Measurement failure trace unavailable')
            finally:
                # Real normal close handles drafts/busy work; never quit/terminate.
                self.window.close()

        def post_paint(self, paint_finished_ns):
            if self.failed or self.stopped or not self.window.isVisible():
                return
            if ledger.queue_first(paint_finished_ns):
                QTimer.singleShot(0, lambda: self.guard(self.publish_first))
            elif (self.actions.matches(page=self.window._current_page,
                                       logical_size=(self.window.width(), self.window.height()))
                  and self.queued_action is None):
                identity = self.actions.pending['action_id']
                self.queued_action = identity
                QTimer.singleShot(0, lambda: self.guard(lambda: self.publish_action(identity, paint_finished_ns)))

        def publish_first(self):
            fields = ledger.publish_first(time.perf_counter_ns())
            row = self.emit('first_frame', **fields, ui_native_thread_id=threading.get_native_id(),
                            logical_size=[self.window.width(), self.window.height()])
            self.first_ns = row['timestamp_ns']
            if plan.scenario == 'startup':
                return  # Parent issues shutdown after independently receiving frame.
            if plan.scenario == 'idle':
                self.runtime.start()
                return
            self.stage = 'warming' if plan.scenario == 'navigation' else plan.scenario
            if plan.scenario == 'resize':
                self.heartbeat.start()
            self.driver_deadline = time.perf_counter_ns() + 30_000_000_000
            self.driver.start()

        def publish_action(self, identity, paint_finished_ns):
            fields = self.actions.finish(identity, paint_finished_ns)
            self.queued_action = None
            if self.stage == 'warming':
                self.index += 1
                if self.index == len(PAGES):
                    if any(page not in self.window._pages for page in PAGES):
                        raise RuntimeError('Actual four-page warmup did not construct all pages')
                    self.emit('pages_warmed', pages=list(PAGES))
                    self.stage, self.index = 'navigation', 0
                    self.heartbeat.start()
            else:
                row = self.emit('action_paint', **fields)
                self.index += 1
                if self.stage == 'navigation' and self.index == 100:
                    self.heartbeat_bounds.request_completion(row['timestamp_ns'])
                    self.stage = 'heartbeat_tail'
                elif self.stage == 'resize' and fields['action_event_ns'] - self.resize_start >= 10_000_000_000:
                    self.heartbeat_bounds.request_completion(row['timestamp_ns'])
                    self.stage = 'heartbeat_tail'

        def begin_action(self, *, page=None, logical_size=None):
            if self.stage != 'warming':
                self.heartbeat_bounds.require_work_start()
            now = time.perf_counter_ns()
            fields = self.actions.begin(uuid.uuid4().hex, now, page=page, logical_size=logical_size)
            if self.stage != 'warming':
                row = self.emit('action', **fields)
                self.actions.pending['action_event_ns'] = row['timestamp_ns']
            if page is not None:
                self.window.activate_page(page)
            else:
                if self.resize_start is None:
                    self.resize_start = row['timestamp_ns']
                self.window.resize(*logical_size)
            self.window.update()

        def heartbeat_tick(self):
            if self.closing:
                return
            row = self.emit('heartbeat')
            self.heartbeat_bounds.record_heartbeat(row['timestamp_ns'])
            if (not self.finished and self.stage == 'heartbeat_tail'
                    and self.heartbeat_bounds.completion_ready):
                self.complete()

        def idle_checkpoint(self):
            row = self.emit('runtime_checkpoint')  # ProductTrace calls actual native runtime_state.
            if row['timestamp_ns'] - self.first_ns >= 90_000_000_000:
                self.runtime.stop()
                self.complete()

        def complete(self):
            if self.finished or self.failed:
                raise RuntimeError('Scenario cannot complete twice or after failure')
            if plan.scenario in {'navigation', 'resize'}:
                self.heartbeat_bounds.require_completion()
            self.finished = True
            self.driver.stop()
            self.runtime.stop()
            self.emit('scenario_complete', scenario=plan.scenario, ok=True)
            # Keep command polling until parent verifies and requests normal close.

        def poll_control(self):
            self.drain_metadata()
            self.ack.check_deadline(time.perf_counter_ns())
            for command in self.trace.read_commands():
                if command.get('command') == 'shutdown':
                    if self.first_ns is None or self.ack.pending is not None or (plan.scenario != 'startup' and not self.finished):
                        raise RuntimeError('Parent shutdown before scenario/checkpoint completion')
                    self.closing = True
                    for timer in (self.driver, self.runtime, self.heartbeat):
                        timer.stop()
                    self.window.close()
                elif command.get('command') == 'checkpoint_ack':
                    self.ack.accept(command.get('checkpoint_id'))
                    if self.stage == 'gc_before_ack':
                        gc.collect()
                        self.stage = 'gc_after_ready'
                    elif self.stage == 'gc_after_ack':
                        self.cycle += 1
                        self.stage = 'lifecycle'
                        if self.cycle == 30:
                            self.complete()
                    else:
                        raise RuntimeError('ACK has no awaiting lifecycle phase')
                else:
                    raise ValueError('Unknown measurement control command')

        def checkpoint(self, phase):
            if self.window._busy or worker.busy or self.window._pending is not None:
                raise RuntimeError('Checkpoint requires a settled actual product')
            identity = uuid.uuid4().hex
            self.ack.begin(identity, time.perf_counter_ns())
            self.stage = phase + '_ack'
            self.emit('memory_checkpoint', checkpoint_id=identity, cycle_kind='child_window',
                      cycle=self.cycle, gc_phase=phase)

        def advance(self):
            now = time.perf_counter_ns()
            if self.finished or self.closing or self.ack.pending is not None:
                return
            if self.stage in {'warming', 'navigation', 'resize', 'heartbeat_tail'}:
                if now > self.driver_deadline:
                    raise TimeoutError('Actual paint/action driver exceeded its deadline')
                if self.stage == 'heartbeat_tail' or (self.stage in {'navigation', 'resize'}
                                                     and not self.heartbeat_bounds.may_start_work):
                    return
                if self.actions.pending is None:
                    if self.stage == 'warming':
                        self.begin_action(page=PAGES[self.index])
                    elif self.stage == 'navigation':
                        self.begin_action(page=PAGES[(self.index + 1) % len(PAGES)])
                    else:
                        self.begin_action(logical_size=SIZES[self.index % len(SIZES)])
            elif self.stage == 'lifecycle':
                self.stage = 'child_modal'
                self.dialog_destroyed = False
                self.child_deadline = now + 10_000_000_000
                self.dialog_timer.start()
                self.window.show_about()  # Actual product child and modal event loop.
                self.dialog_timer.stop()
                if self.dialog is None:
                    raise RuntimeError('Actual About child was not observed')
                self.dialog.deleteLater()
                self.dialog = None
                self.stage = 'child_destroying'
            elif self.stage == 'child_destroying':
                if now > self.child_deadline:
                    raise TimeoutError('Actual child deferred destruction did not finish')
                if self.dialog_destroyed:
                    self.checkpoint('gc_before')
            elif self.stage == 'gc_after_ready':
                self.checkpoint('gc_after')

        def poll_dialog(self):
            if self.stage == 'child_modal':
                now = time.perf_counter_ns()
                if now > self.child_deadline:
                    dialog = QApplication.activeModalWidget()
                    if dialog is not None and dialog.parentWidget() is self.window:
                        dialog.reject()
                    raise TimeoutError('Actual child confirmation did not appear/close')
                dialog = QApplication.activeModalWidget()
                if dialog is not None and dialog.parentWidget() is self.window and dialog.windowTitle() == '关于 Cimod':
                    buttons = dialog.findChild(QDialogButtonBox)
                    button = buttons.button(QDialogButtonBox.StandardButton.Close) if buttons is not None else None
                    if button is None or not button.isEnabled() or not dialog.isVisible():
                        raise RuntimeError('Real About Close button is not available')
                    self.dialog = dialog
                    dialog.destroyed.connect(self.child_destroyed)
                    self.emit('child_window_observed', cycle=self.cycle, title=dialog.windowTitle())
                    button.click()  # Existing real dialog handler, no patched consent.

        def child_destroyed(self, *_):
            self.dialog_destroyed = True

        def drain_metadata(self):
            if self.worker_metadata is not None:
                drain_worker_observations(worker_observation_queue, self.worker_metadata, self.emit)

        def worker_stopped(self):
            if self.stopped:
                return
            # Even a previously failed run drains the final scalar records;
            # the normal guard intentionally skips work after failure.
            try:
                self.drain_metadata()
            except Exception as exc:
                self.fail(exc)
            incomplete = self.worker_metadata.incomplete_requests if self.worker_metadata is not None else ()
            if incomplete and not self.failed:
                self.fail(RuntimeError('Incomplete worker observation/result pairs at stopped: ' + ', '.join(incomplete)))
            self.stopped = True
            for timer in self.timer_list:
                timer.stop()
            try:
                self.emit('worker_stopped', ui_native_thread_id=threading.get_native_id(),
                          scenario_finished=self.finished, normal_close_requested=self.closing)
            except Exception as exc:
                self.fail(exc)

    class MeasurementWindow(ModifierWindow):
        def __init__(self):
            super().__init__(worker, backup_root=backup_root)
            self._measurement_observer = Observer(self)

        def mark_imports_finished(self, timestamp_ns):
            ledger.mark_imports_finished(timestamp_ns)

        def paintEvent(self, event):
            super().paintEvent(event)
            observer = getattr(self, '_measurement_observer', None)
            if observer is not None:
                observer.guard(lambda: observer.post_paint(time.perf_counter_ns()))

    return MeasurementWindow()
