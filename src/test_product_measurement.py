"""Pure measurement contracts; optional Qt cases are synthetic functional fixtures.

Default execution is stdlib-only. --qt explicitly enables real Qt widgets/QThread
tests, never performance collection, native CLR checkpoints or game-file IO.
"""
from __future__ import annotations

import json
import importlib.util
import hashlib
import os
from contextlib import contextmanager
from dataclasses import FrozenInstanceError
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import uuid
from queue import SimpleQueue

ROOT = Path(__file__).resolve().parents[1]
QT_CASES = '--qt' in sys.argv
if QT_CASES:
    sys.argv.remove('--qt')


_SELECTED_ADAPTER = None


def adapter():
    global _SELECTED_ADAPTER
    if os.environ.get('MODIFIER_UI_ADAPTER_FIXTURE_SOURCE'):
        if _SELECTED_ADAPTER is None:
            path = Path(os.environ['MODIFIER_UI_ADAPTER_FIXTURE_SOURCE']).resolve()
            spec = importlib.util.spec_from_file_location('measurement_adapter_fixture_source', path)
            _SELECTED_ADAPTER = importlib.util.module_from_spec(spec)
            sys.modules[spec.name] = _SELECTED_ADAPTER
            spec.loader.exec_module(_SELECTED_ADAPTER)
        return _SELECTED_ADAPTER
    from ui import measurement
    return measurement


def trace_checks():
    # Pure validator only; loading it performs no Qt/native runtime queries.
    spec = importlib.util.spec_from_file_location('measurement_heartbeat_checks', ROOT / 'tools/product_ui_probe.py')
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class MeasurementContracts(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.folder = Path(self.temp.name)
        self.path = self.folder / 'config.json'
        self.config = {
            'protocol': 'modifier-product-ui-v1', 'scenario': 'startup',
            'event_file': str(self.folder / 'events.jsonl'),
            'control_file': str(self.folder / 'control.jsonl'),
            'artifact': {'kind': 'source', 'path': str(ROOT / 'CIM2_Modifier.py'),
                         'sha256': 'a' * 64, 'source_head': 'b' * 40},
        }

    def plan(self):
        self.path.write_text(json.dumps(self.config), encoding='utf-8')
        return adapter().load_plan(self.path)

    def test_normal_arguments_do_not_activate_or_import_qt(self):
        code = '''
import sys
from ui.measurement import split_measurement_arguments
arguments = ['modifier', '-platform', 'offscreen']
assert split_measurement_arguments(arguments) == (arguments, None)
assert not any(name.startswith(('PySide6', 'clr', 'pythonnet')) for name in sys.modules)
'''
        result = subprocess.run([sys.executable, '-S', '-c', code], cwd=ROOT / 'src',
                                capture_output=True, text=True, timeout=10)
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_explicit_arguments_remove_only_measurement_pair(self):
        path = str(self.path)
        argv = ['modifier', '--ui-measurement-config', path, '-platform', 'offscreen']
        remaining, config = adapter().split_measurement_arguments(argv)
        self.assertEqual(remaining, ['modifier', '-platform', 'offscreen'])
        self.assertEqual(config, self.path)
        self.assertEqual(argv[1], '--ui-measurement-config')

    def test_ambiguous_and_missing_configuration_rejected(self):
        for argv in (['app', '--ui-measurement-config'],
                     ['app', '--ui-measurement-config', 'relative.json'],
                     ['app', '--ui-measurement-config=relative.json'],
                     ['app', '--ui-measurement-config', str(self.path), '--ui-measurement-config', str(self.path)]):
            with self.subTest(argv=argv), self.assertRaises(ValueError):
                adapter().split_measurement_arguments(argv)

    def test_channels_confined_and_distinct(self):
        plan = self.plan()
        self.assertEqual(plan.scenario, 'startup')
        for key, value in (('event_file', str(self.folder.parent / 'escape.jsonl')),
                           ('control_file', self.config['event_file'])):
            with self.subTest(key=key):
                original = self.config[key]
                self.config[key] = value
                with self.assertRaises(ValueError):
                    self.plan()
                self.config[key] = original

    def test_unknown_protocol_scenario_or_bad_artifact_rejected(self):
        for key, value in (('protocol', 'old-probe'), ('scenario', 'cold')):
            original = self.config[key]
            self.config[key] = value
            with self.assertRaises(ValueError):
                self.plan()
            self.config[key] = original
        self.config['artifact']['sha256'] = 'A' * 64
        with self.assertRaises(ValueError):
            self.plan()

    def test_reused_trace_channel_is_not_new_measurement(self):
        (self.folder / 'events.jsonl').write_text('{"event":"old"}\n', encoding='utf-8')
        with self.assertRaises(ValueError):
            self.plan()

    def test_owned_clone_path_cannot_be_game_or_existing_stage(self):
        workspace = self.folder / 'workspace'
        target = workspace / 'jobs/test_workspace/ui-measurement-fixture/Assembly-CSharp.dll'
        target.parent.mkdir(parents=True)
        target.write_bytes(b'synthetic path fixture, not a game DLL')
        self.assertEqual(adapter().owned_clone(target, workspace), target.resolve())
        for wrong in (workspace / 'data/test_Assembly-CSharp.dll',
                      workspace / 'Stage/Assembly-CSharp.dll', target.with_name('Other.dll')):
            with self.assertRaises(ValueError):
                adapter().owned_clone(wrong, workspace)

    def test_missing_io_and_file_session_drivers_fail_closed_before_qt(self):
        for scenario, cycle in (('io', None), ('lifecycle', 'file_session')):
            self.config.update(scenario=scenario, cycle_kind=cycle)
            self.config['io_target'] = str(self.folder / 'not-a-parent-clone.dll')
            plan = self.plan()
            with self.assertRaises(adapter().MeasurementUnavailable):
                adapter().require_supported_driver(plan)
            with self.assertRaises(adapter().MeasurementUnavailable):
                adapter().create_measurement_window(None, config_path=self.path, trace=None,
                    environment_provider=None, process_entry_ns=1, imports_finished_ns=2)
        self.assertFalse(any(name.startswith('PySide6') for name in sys.modules))

    def test_child_lifecycle_requires_explicit_cycle_kind(self):
        self.config['scenario'] = 'lifecycle'
        with self.assertRaises(ValueError):
            self.plan()
        self.config['cycle_kind'] = 'child_window'
        adapter().require_supported_driver(self.plan())

    def test_mismatched_trace_refused_before_qt_import(self):
        self.plan()
        class WrongTrace:
            config = {'protocol': 'old-probe'}
            def emit(self, *args, **kwargs):
                raise AssertionError('Must not emit during invalid preflight')
            def read_commands(self):
                raise AssertionError('Must not poll during invalid preflight')
        with self.assertRaises(ValueError):
            adapter().create_measurement_window(object(), config_path=self.path,
                trace=WrongTrace(), environment_provider=lambda window: {},
                process_entry_ns=1, imports_finished_ns=2)
        self.assertFalse(any(name.startswith('PySide6') for name in sys.modules))

    def test_import_marker_finalizes_once_after_constructor_dependencies(self):
        ledger = adapter().PaintLedger(10, None)
        with self.assertRaises(ValueError):
            ledger.queue_first(30)
        with self.assertRaises(ValueError):
            ledger.mark_imports_finished(9)
        ledger.mark_imports_finished(20)
        with self.assertRaises(ValueError):
            ledger.mark_imports_finished(21)
        ledger.queue_first(30)
        self.assertEqual(ledger.publish_first(31)['imports_finished_ns'], 20)

    def test_paint_ledger_accepts_one_actual_post_paint_only(self):
        ledger = adapter().PaintLedger(10, 20)
        with self.assertRaises(ValueError):
            ledger.queue_first(19)
        self.assertTrue(ledger.queue_first(30))
        self.assertFalse(ledger.queue_first(31))
        with self.assertRaises(ValueError):
            ledger.publish_first(30)
        self.assertEqual(ledger.publish_first(32)['paint_finished_ns'], 30)
        with self.assertRaises(ValueError):
            ledger.publish_first(33)

    def test_action_cannot_be_paired_with_wrong_or_earlier_paint(self):
        ledger = adapter().ActionLedger()
        ledger.begin('one', 10, page='preferences')
        with self.assertRaises(ValueError):
            ledger.begin('two', 11, page='transit')
        self.assertFalse(ledger.matches(page='transit', logical_size=(1100, 760)))
        self.assertTrue(ledger.matches(page='preferences', logical_size=(1100, 760)))
        with self.assertRaises(ValueError):
            ledger.finish('one', 9)
        result = ledger.finish('one', 12)
        self.assertEqual(result['action_id'], 'one')
        self.assertIsNone(ledger.pending)

    def test_resize_pair_requires_actual_requested_logical_size(self):
        ledger = adapter().ActionLedger()
        ledger.begin('resize', 10, logical_size=(640, 480))
        self.assertFalse(ledger.matches(page='daily', logical_size=(800, 560)))
        self.assertTrue(ledger.matches(page='daily', logical_size=(640, 480)))

    def test_ack_requires_unique_matching_checkpoint_and_deadline(self):
        gate = adapter().AcknowledgmentGate()
        gate.begin('one', 100)
        with self.assertRaises(ValueError):
            gate.accept('other')
        with self.assertRaises(TimeoutError):
            gate.check_deadline(100 + 30_000_000_001)
        self.assertTrue(gate.accept('one'))
        with self.assertRaises(ValueError):
            gate.accept('one')
        with self.assertRaises(ValueError):
            gate.begin('one', 101)

    def test_worker_evidence_cannot_use_gui_thread_or_assume_safety(self):
        observation = {'request_id': 'actual-request', 'kind': 'save',
                       'started_ns': 20, 'finished_ns': 30, 'worker_native_thread_id': 2,
                       'safety_steps': {key: True for key in adapter().SAFETY_STEPS['save']}}
        adapter().validate_worker_observation(observation, ui_native_thread_id=1, submitted_ns=10)
        for field, value in (('worker_native_thread_id', 1), ('started_ns', 9), ('finished_ns', True)):
            changed = {**observation, field: value}
            with self.assertRaises(ValueError):
                adapter().validate_worker_observation(changed, ui_native_thread_id=1, submitted_ns=10)
        observation['safety_steps']['backup_verified'] = False
        with self.assertRaises(ValueError):
            adapter().validate_worker_observation(observation, ui_native_thread_id=1, submitted_ns=10)

    def test_due_driver_cannot_admit_work_before_actual_heartbeat(self):
        boundary = adapter().HeartbeatBoundary()
        self.assertFalse(boundary.may_start_work)
        with self.assertRaises(RuntimeError):
            boundary.require_work_start()
        boundary.record_heartbeat(10)
        self.assertTrue(boundary.may_start_work)
        boundary.require_work_start()

    def test_immediate_shutdown_cannot_skip_post_paint_heartbeat(self):
        boundary = adapter().HeartbeatBoundary()
        boundary.record_heartbeat(10)
        boundary.require_work_start()
        boundary.record_heartbeat(15)
        boundary.request_completion(20)
        self.assertFalse(boundary.may_start_work)
        self.assertFalse(boundary.completion_ready)
        with self.assertRaises(RuntimeError):
            boundary.require_completion()
        # A same-time sample still does not stand in for the next real callback.
        boundary.record_heartbeat(20)
        self.assertFalse(boundary.completion_ready)
        boundary.record_heartbeat(220)
        self.assertTrue(boundary.completion_ready)
        boundary.require_completion()

    def test_adverse_trace_keeps_full_long_terminal_gap_with_existing_validator(self):
        for scenario in ('navigation', 'resize'):
            with self.subTest(scenario=scenario):
                boundary = adapter().HeartbeatBoundary()
                events = []
                def event(kind, milliseconds, **fields):
                    row = dict(event=kind, timestamp_ns=milliseconds * 1_000_000, **fields)
                    events.append(row)
                    return row
                boundary.record_heartbeat(event('heartbeat', 10)['timestamp_ns'])
                boundary.require_work_start()
                event('action', 11)
                boundary.record_heartbeat(event('heartbeat', 15)['timestamp_ns'])
                boundary.request_completion(event('action_paint', 20)['timestamp_ns'])
                unsafe = {'events': [*events, {'event': 'scenario_complete',
                                             'timestamp_ns': 21_000_000, 'scenario': scenario, 'ok': True}]}
                with self.assertRaises(ValueError):
                    trace_checks().heartbeat_values(unsafe)
                self.assertFalse(boundary.completion_ready)
                boundary.record_heartbeat(event('heartbeat', 220)['timestamp_ns'])
                boundary.require_completion()
                event('scenario_complete', 221, scenario=scenario, ok=True)
                # No clipping the 205ms terminal gap to the requested 16ms.
                self.assertEqual(trace_checks().heartbeat_values({'events': events}), [5.0, 205.0])

    def test_worker_metadata_waits_for_pair_even_when_result_arrives_first(self):
        index = adapter().WorkerObservationIndex(worker_pid=7, ui_native_thread_id=8)
        sample = dict(request_id='one', kind='inspect', phase='started', worker_pid=7,
                      worker_native_thread_id=9, worker_timestamp_ns=100)
        index.note_result('one', True)
        self.assertIsNone(index.ready('one'))
        index.accept(sample)
        sample['worker_timestamp_ns'] = 999  # Caller mutation cannot alter retained start.
        self.assertIsNone(index.ready('one'))
        index.accept({**sample, 'phase': 'finished', 'worker_timestamp_ns': 200})
        pair, succeeded = index.ready('one')
        self.assertEqual((pair.started_ns, pair.finished_ns, pair.worker_native_thread_id), (100, 200, 9))
        self.assertIs(succeeded, True)
        with self.assertRaises(FrozenInstanceError):
            pair.started_ns = 123
        self.assertFalse(index.incomplete_requests)

    def test_worker_metadata_rejects_bad_identity_time_and_duplicate_phase(self):
        base = dict(request_id='one', kind='save', phase='started', worker_pid=7,
                    worker_native_thread_id=9, worker_timestamp_ns=100)
        for field, value in (('worker_pid', 6), ('worker_native_thread_id', 8),
                             ('worker_timestamp_ns', True), ('phase', 'unknown')):
            with self.subTest(field=field), self.assertRaises(ValueError):
                adapter().WorkerObservationIndex(worker_pid=7, ui_native_thread_id=8).accept({**base, field: value})
        for patch in ({'kind': 'restore'}, {'worker_native_thread_id': 10}, {'worker_timestamp_ns': 99}):
            index = adapter().WorkerObservationIndex(worker_pid=7, ui_native_thread_id=8)
            index.accept(base)
            with self.assertRaises(ValueError):
                index.accept({**base, 'phase': 'finished', 'worker_timestamp_ns': 200, **patch})
        index = adapter().WorkerObservationIndex(worker_pid=7, ui_native_thread_id=8)
        index.accept(base)
        with self.assertRaises(ValueError):
            index.accept(base)
        self.assertEqual(index.incomplete_requests, ('one',))

    def test_worker_queue_drain_keeps_original_native_clock_fields(self):
        import threading
        ui_id = threading.get_native_id()
        index = adapter().WorkerObservationIndex(worker_pid=os.getpid(), ui_native_thread_id=ui_id)
        queue = SimpleQueue()
        for phase, timestamp in (('started', 100), ('finished', 200)):
            queue.put(dict(request_id='one', kind='find_backup', phase=phase,
                           worker_pid=os.getpid(), worker_native_thread_id=ui_id + 1,
                           worker_timestamp_ns=timestamp))
        events = []
        adapter().drain_worker_observations(queue, index, lambda event, **fields: events.append((event, fields)))
        self.assertEqual([fields['worker_timestamp_ns'] for _, fields in events], [100, 200])
        self.assertTrue(all(event == 'worker_task_observed' for event, _ in events))
        self.assertTrue(all('timestamp_ns' not in fields for _, fields in events))
        self.assertIsNone(index.ready('one'), 'Metadata pair alone cannot prove a business result')


@unittest.skipUnless(QT_CASES, 'Prepared Qt fixture; root must schedule --qt separately')
class MeasurementQtFixtures(unittest.TestCase):
    @contextmanager
    def scenario_window(self, scenario, cycle_kind=None, on_emit=None, service=None, observation_queue=None):
        """Actual Qt product window; fabricated trace/ACKs never certify metrics."""
        from PySide6.QtTest import QTest
        from application.editor_service import EditorService
        from application.file_worker import FileWorker
        from ui.app import create_application
        import time
        application = create_application(['synthetic-measurement-fixture', '-platform', 'offscreen'])
        application.setQuitOnLastWindowClosed(False)
        class FixtureTrace:
            def __init__(self, config):
                self.config, self.events, self.commands = config, [], []
            def emit(self, event, *, environment, **fields):
                row = dict(event=event, timestamp_ns=time.perf_counter_ns(), environment=environment, **fields)
                self.events.append(row)
                if event == 'memory_checkpoint':
                    self.commands.append({'command': 'checkpoint_ack', 'checkpoint_id': fields['checkpoint_id']})
                if event == 'scenario_complete' and fields.get('ok') is True:
                    self.commands.append({'command': 'shutdown'})
                if on_emit is not None:
                    on_emit(window, self, row)
                return row
            def read_commands(self):
                commands, self.commands = self.commands, []
                return commands
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / 'config.json'
            config = {'protocol': 'modifier-product-ui-v1', 'scenario': scenario, 'cycle_kind': cycle_kind,
                'event_file': str(Path(folder) / 'events.jsonl'), 'control_file': str(Path(folder) / 'control.jsonl'),
                'artifact': {'kind': 'source', 'path': str(ROOT / 'CIM2_Modifier.py'), 'sha256': 'a' * 64, 'source_head': 'b' * 40}}
            path.write_text(json.dumps(config), encoding='utf-8')
            trace = FixtureTrace(config)
            actual_service = service if service is not None else EditorService(Path(folder) / 'backups')
            worker = (FileWorker(actual_service, observer=observation_queue.put)
                      if observation_queue is not None else FileWorker(actual_service))
            stopped, window = [], None
            worker.stopped.connect(lambda: stopped.append(True))
            try:
                entry = time.perf_counter_ns()
                window = adapter().create_measurement_window(worker, config_path=path, trace=trace,
                    environment_provider=lambda target: {'fixture_kind': 'synthetic_functional_only'},
                    process_entry_ns=entry, imports_finished_ns=time.perf_counter_ns(),
                    **({'worker_observation_queue': observation_queue} if observation_queue is not None else {}))
                window.show()
                yield window, trace, stopped
            finally:
                worker.shutdown_when_idle()
                deadline = time.monotonic() + 3
                while not stopped and time.monotonic() < deadline:
                    QTest.qWait(10)
                self.assertTrue(stopped, 'Fixture must observe actual cooperative thread exit')
                if window is not None:
                    window.close()
                    window.deleteLater()
                worker.deleteLater()
                application.processEvents()
                if os.environ.get('MODIFIER_UI_QT_FIXTURE_TRACE_DIR'):
                    directory = Path(os.environ['MODIFIER_UI_QT_FIXTURE_TRACE_DIR']).resolve()
                    if not (directory.is_relative_to(ROOT / 'jobs') or directory.is_relative_to(ROOT / '.superpowers/sdd')):
                        raise ValueError('Functional fixture traces must stay in the local ignored evidence area')
                    directory.mkdir(parents=True, exist_ok=True)
                    source = Path(adapter().__file__).resolve()
                    record = {'schema': 'modifier-functional-fixture-v1', 'qualification': 'NOT_PRODUCT_MEASUREMENT',
                              'fixture_kind': 'synthetic_functional_only', 'pid': os.getpid(),
                              'scenario': scenario, 'cycle_kind': cycle_kind,
                              'adapter_source': str(source), 'adapter_sha256': hashlib.sha256(source.read_bytes()).hexdigest(),
                              'test_sha256': hashlib.sha256(Path(__file__).read_bytes()).hexdigest(),
                              'events': trace.events}
                    destination = directory / f'{scenario}-{cycle_kind or "none"}-{uuid.uuid4().hex}.json'
                    destination.write_text(json.dumps(record, ensure_ascii=False, indent=2), encoding='utf-8')

    def test_adverse_qt_timer_order_preserves_real_heartbeat_boundaries(self):
        from PySide6.QtTest import QTest
        import time
        due_before_first_pulse = []
        paints_seen = []
        def observe(window, trace, row):
            observer = window._measurement_observer
            if row['event'] == 'first_frame':
                def due():
                    if (any(event['event'] == 'pages_warmed' for event in trace.events)
                            and not any(event['event'] == 'heartbeat' for event in trace.events)):
                        due_before_first_pulse.append(sum(event['event'] == 'action' for event in trace.events))
                observer.driver.timeout.connect(due)
            elif row['event'] == 'pages_warmed':
                # Real timer callbacks: the 20ms driver becomes due before this
                # delayed initial pulse, without inventing a sample timestamp.
                observer.heartbeat.setInterval(500)
            elif row['event'] == 'action_paint':
                paints_seen.append(row)
                if len(paints_seen) == 100:
                    observer.heartbeat.setInterval(180)
                    # Fake parent requests close immediately when success emits;
                    # it cannot rescue a missing terminal pulse with extra wait.
                    observer.control.setInterval(1)
        with self.scenario_window('navigation', on_emit=observe) as (window, trace, stopped):
            deadline = time.monotonic() + 12
            while not stopped and time.monotonic() < deadline:
                QTest.qWait(10)
            self.assertTrue(stopped)
            self.assertTrue(due_before_first_pulse, 'Actual adverse driver-before-heartbeat ordering was not observed')
            self.assertEqual(set(due_before_first_pulse), {0}, 'Driver admitted work before the initial pulse')
            self.assertFalse(any(row['event'] == 'measurement_failed' for row in trace.events), trace.events[-5:])
            finish = next(row for row in trace.events if row['event'] == 'scenario_complete')
            terminal = max(row['timestamp_ns'] for row in paints_seen)
            self.assertTrue(any(terminal < row['timestamp_ns'] < finish['timestamp_ns']
                                for row in trace.events if row['event'] == 'heartbeat'),
                            'Completion preceded the actual delayed terminal pulse')
            self.assertGreaterEqual(max(trace_checks().heartbeat_values({'events': trace.events})), 150)

    def test_actual_worker_metadata_is_drained_before_cooperative_stop(self):
        from PySide6.QtTest import QTest
        from application.file_worker import FileCommand
        import threading
        import time
        class GateService:
            def __init__(self):
                self.reached, self.release = threading.Event(), threading.Event()
                self.native_id = None
            def find_backup(self):
                self.native_id = threading.get_native_id()
                self.reached.set()
                if not self.release.wait(3):
                    raise TimeoutError('Functional GateService was not released')
                return None
        service, queue = GateService(), SimpleQueue()
        with self.scenario_window('startup', service=service, observation_queue=queue) as (window, trace, stopped):
            try:
                self.assertTrue(window.worker.submit(FileCommand('actual-metadata', 'find_backup', ())))
                deadline = time.monotonic() + 3
                while not service.reached.is_set() and time.monotonic() < deadline:
                    QTest.qWait(10)
                self.assertTrue(service.reached.is_set())
                observer = window._measurement_observer
                observer.drain_metadata()
                self.assertIsNone(observer.worker_metadata.ready('actual-metadata'))
                window.close()  # Actual work is still gated; close must cooperate.
                self.assertFalse(stopped)
            finally:
                service.release.set()
            deadline = time.monotonic() + 3
            while not stopped and time.monotonic() < deadline:
                QTest.qWait(10)
            self.assertTrue(stopped)
            self.assertFalse(observer.failed, trace.events[-5:])
            pair, succeeded = observer.worker_metadata.ready('actual-metadata')
            self.assertIs(succeeded, True)
            self.assertEqual(pair.worker_native_thread_id, service.native_id)
            self.assertNotEqual(pair.worker_native_thread_id, threading.get_native_id())
            self.assertEqual(pair.worker_pid, os.getpid())
            self.assertLessEqual(pair.started_ns, pair.finished_ns)
            raw = [row for row in trace.events if row['event'] == 'worker_task_observed']
            self.assertEqual([row['phase'] for row in raw], ['started', 'finished'])
            self.assertEqual([row['worker_timestamp_ns'] for row in raw], [pair.started_ns, pair.finished_ns])
            stop_position = next(index for index, row in enumerate(trace.events) if row['event'] == 'worker_stopped')
            self.assertTrue(all(trace.events.index(row) < stop_position for row in raw))
            self.assertFalse(any(row['event'] == 'io_verified' for row in trace.events))

    def test_navigation_has_100_actual_post_paint_pairs(self):
        from PySide6.QtTest import QTest
        import time
        with self.scenario_window('navigation') as (window, trace, stopped):
            deadline = time.monotonic() + 12
            while not stopped and time.monotonic() < deadline:
                QTest.qWait(10)
            self.assertTrue(stopped)
            self.assertFalse(any(row['event'] == 'measurement_failed' for row in trace.events), trace.events[-5:])
            actions = [row for row in trace.events if row['event'] == 'action']
            paints = [row for row in trace.events if row['event'] == 'action_paint']
            self.assertEqual(len(actions), 100)
            self.assertEqual({row['action_id'] for row in actions}, {row['action_id'] for row in paints})
            self.assertEqual(set(window._pages), set(adapter().PAGES))
            self.assertTrue(any(row['event'] == 'heartbeat' for row in trace.events))
            intervals = trace_checks().heartbeat_values({'events': trace.events})
            self.assertTrue(intervals)
            finish = next(row for row in trace.events if row['event'] == 'scenario_complete')
            terminal = max(row['timestamp_ns'] for row in paints)
            self.assertTrue(any(terminal < row['timestamp_ns'] <= finish['timestamp_ns']
                                for row in trace.events if row['event'] == 'heartbeat'))

    def test_child_window_cycles_destroy_before_gc_and_require_ack(self):
        from PySide6.QtTest import QTest
        import time
        with self.scenario_window('lifecycle', 'child_window') as (window, trace, stopped):
            deadline = time.monotonic() + 15
            while not stopped and time.monotonic() < deadline:
                QTest.qWait(10)
            self.assertTrue(stopped)
            self.assertFalse(any(row['event'] == 'measurement_failed' for row in trace.events), trace.events[-5:])
            children = [row for row in trace.events if row['event'] == 'child_window_observed']
            checkpoints = [row for row in trace.events if row['event'] == 'memory_checkpoint']
            self.assertEqual([row['cycle'] for row in children], list(range(30)))
            self.assertEqual(len(checkpoints), 60)
            self.assertEqual({(row['cycle'], row['gc_phase']) for row in checkpoints},
                             {(cycle, phase) for cycle in range(30) for phase in ('gc_before', 'gc_after')})
            self.assertEqual(window._measurement_observer.ack.pending, None)

    def test_first_frame_after_real_paint_and_cooperative_worker_stop(self):
        from PySide6.QtTest import QTest
        from application.editor_service import EditorService
        from application.file_worker import FileWorker
        from ui.app import create_application
        import time
        application = create_application(['synthetic-measurement-fixture', '-platform', 'offscreen'])
        application.setQuitOnLastWindowClosed(False)
        events = []
        class FixtureTrace:
            config = {'scenario': 'startup'}
            def emit(self, event, *, environment, **fields):
                row = dict(event=event, timestamp_ns=time.perf_counter_ns(), environment=environment, **fields)
                events.append(row)
                return row
            def read_commands(self):
                return []
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / 'config.json'
            path.write_text(json.dumps({'protocol': 'modifier-product-ui-v1', 'scenario': 'startup',
                'event_file': str(Path(folder) / 'events.jsonl'), 'control_file': str(Path(folder) / 'control.jsonl'),
                'artifact': {'kind': 'source', 'path': str(ROOT / 'CIM2_Modifier.py'), 'sha256': 'a' * 64, 'source_head': 'b' * 40}}), encoding='utf-8')
            worker = FileWorker(EditorService(Path(folder) / 'backups'))
            window = None
            stopped = []
            worker.stopped.connect(lambda: stopped.append(True))
            try:
                entry = time.perf_counter_ns()
                fixture_trace = FixtureTrace()
                fixture_trace.config = json.loads(path.read_text(encoding='utf-8'))
                window = adapter().create_measurement_window(worker, config_path=path,
                    trace=fixture_trace, environment_provider=lambda target: {'fixture_kind': 'synthetic_functional_only'},
                    process_entry_ns=entry, imports_finished_ns=time.perf_counter_ns())
                window.show()
                deadline = time.monotonic() + 3
                while not any(row['event'] == 'first_frame' for row in events) and time.monotonic() < deadline:
                    QTest.qWait(10)
                frames = [row for row in events if row['event'] == 'first_frame']
                self.assertEqual(len(frames), 1)
                self.assertLess(frames[0]['paint_finished_ns'], frames[0]['timestamp_ns'])
                window.update()
                QTest.qWait(30)
                self.assertEqual(len([row for row in events if row['event'] == 'first_frame']), 1)
                window.close()
                deadline = time.monotonic() + 3
                while not stopped and time.monotonic() < deadline:
                    QTest.qWait(10)
                self.assertTrue(stopped)
                self.assertEqual(len([row for row in events if row['event'] == 'worker_stopped']), 1)
            finally:
                worker.shutdown_when_idle()
                deadline = time.monotonic() + 3
                while not stopped and time.monotonic() < deadline:
                    QTest.qWait(10)
                if window is not None:
                    window.close()
                    window.deleteLater()
                worker.deleteLater()
                application.processEvents()


if __name__ == '__main__':
    unittest.main()
