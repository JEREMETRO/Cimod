"""Deterministic gates verify serialized Qt background file operations."""
from copy import deepcopy
from dataclasses import FrozenInstanceError
import os
from pathlib import Path
from queue import SimpleQueue
import shutil
import tempfile
import threading
from time import perf_counter_ns
import unittest
from unittest.mock import patch

from PySide6.QtCore import QCoreApplication, QEventLoop, QThread, QTimer
from application.file_worker import FileCommand, FileWorker
import application.file_worker as worker_module
from application.editor_service import EditorService, OperationError
from application.editor_session import EditorSession
from application.settings_schema import SaveScope

APP = QCoreApplication.instance() or QCoreApplication([])
ROOT = Path(__file__).resolve().parents[1]


def until(predicate, timeout=30000):
    loop = QEventLoop()
    poll = QTimer()
    poll.setInterval(5)
    poll.timeout.connect(lambda: loop.quit() if predicate() else None)
    limit = QTimer()
    limit.setSingleShot(True)
    limit.timeout.connect(loop.quit)
    poll.start()
    limit.start(timeout)
    if not predicate():
        loop.exec()
    poll.stop()
    limit.stop()
    if not predicate():
        raise AssertionError('Timed out waiting for worker event')


class GateService:
    def __init__(self):
        self.gate = threading.Event()
        self.entered = threading.Event()
        self.calls = []

    def inspect(self, payload):
        self.calls.append((QThread.currentThread(), deepcopy(payload)))
        self.entered.set()
        if not self.gate.wait(10):
            raise TimeoutError('test gate never released')
        return payload

    def save(self, *args):
        return self.inspect(args)

    def restore(self, *args):
        raise OSError('controlled worker error')


class ObservedGateService(GateService):
    def __init__(self):
        super().__init__()
        self.native_calls = []
        self.error = OperationError('controlled_restore', 'controlled preserved failure',
                                    'rolled_back', diagnostic_id='original-error-id')

    def inspect(self, payload):
        call = {'native_id': threading.get_native_id(), 'start_ns': perf_counter_ns()}
        self.native_calls.append(call)
        try:
            return super().inspect(payload)
        finally:
            call['end_ns'] = perf_counter_ns()

    def restore(self, *args):
        call = {'native_id': threading.get_native_id(), 'start_ns': perf_counter_ns()}
        self.native_calls.append(call)
        try:
            raise self.error
        finally:
            call['end_ns'] = perf_counter_ns()


class WorkerTests(unittest.TestCase):
    def worker(self, service, **options):
        worker = FileWorker(service, **options)
        stopped = []
        worker.stopped.connect(lambda: stopped.append(True))
        def cleanup():
            if hasattr(service, 'gate'):
                service.gate.set()
            worker.shutdown_when_idle()
            until(lambda: bool(stopped))
        self.addCleanup(cleanup)
        return worker, stopped

    def test_busy_guard_copy_and_responsive_event_loop(self):
        service = GateService()
        worker, stopped = self.worker(service)
        completed = []
        worker.completed.connect(lambda request, result: completed.append((request, result)))
        payload = {'nested': ['original']}
        self.assertTrue(worker.submit(FileCommand('old-session', 'inspect', (payload,))))
        payload['nested'][0] = 'mutated'
        ticks = []
        timer = QTimer()
        timer.setInterval(5)
        timer.timeout.connect(lambda: ticks.append(True))
        timer.start()
        until(lambda: service.entered.is_set() and len(ticks) > 2)
        self.assertFalse(worker.submit(FileCommand('second-save', 'save', (1, 2, 3))))
        self.assertNotEqual(service.calls[0][0], APP.thread())
        self.assertEqual(service.calls[0][1], {'nested': ['original']})
        worker.shutdown_when_idle()
        self.assertFalse(stopped)
        self.assertFalse(worker.submit(FileCommand('closing', 'inspect', ('x',))))
        service.gate.set()
        until(lambda: bool(completed) and bool(stopped))
        timer.stop()
        self.assertEqual(len(service.calls), 1)
        self.assertEqual(completed[0][0], 'old-session')
        # UI filters request IDs; worker must preserve rather than relabel them.
        self.assertFalse(completed[0][0] == 'new-session')

    def test_exception_maps_to_operation_error_and_worker_can_continue(self):
        service = GateService()
        service.gate.set()
        worker, _ = self.worker(service)
        failed, complete = [], []
        worker.failed.connect(lambda request, error: failed.append((request, error)))
        worker.completed.connect(lambda request, result: complete.append((request, result)))
        with self.assertLogs('application.file_worker', level='ERROR') as logs:
            self.assertTrue(worker.submit(FileCommand('fail', 'restore', ())))
            until(lambda: bool(failed))
        self.assertIsInstance(failed[0][1], OperationError)
        self.assertEqual(failed[0][1].file_state, 'unchanged')
        self.assertTrue(failed[0][1].diagnostic_id)
        self.assertIn(failed[0][1].diagnostic_id, '\n'.join(logs.output))
        self.assertIn('OSError: controlled worker error', '\n'.join(logs.output))
        self.assertTrue(worker.submit(FileCommand('next', 'inspect', ('ok',))))
        until(lambda: bool(complete))
        self.assertEqual(complete[0], ('next', 'ok'))

    def assert_pair(self, samples, request_id, kind, service_call, submitted_ns):
        self.assertEqual(len(samples), 2)
        self.assertEqual([sample.phase for sample in samples], ['started', 'finished'])
        for sample in samples:
            self.assertIsInstance(sample, worker_module.WorkerObservation)
            self.assertEqual((sample.request_id, sample.kind), (request_id, kind))
            self.assertEqual(sample.worker_pid, os.getpid())
            self.assertEqual(type(sample.worker_native_thread_id), int)
            self.assertEqual(sample.worker_native_thread_id, service_call['native_id'])
            # A UI callback ID is a concrete invalid substitute for task identity.
            self.assertNotEqual(sample.worker_native_thread_id, threading.get_native_id())
        self.assertLessEqual(submitted_ns, samples[0].worker_timestamp_ns)
        self.assertLessEqual(samples[0].worker_timestamp_ns, service_call['start_ns'])
        self.assertLessEqual(service_call['end_ns'], samples[1].worker_timestamp_ns)
        self.assertLessEqual(samples[1].worker_timestamp_ns, perf_counter_ns())

    def test_observer_real_native_identity_and_success_boundaries(self):
        service, inbox = ObservedGateService(), SimpleQueue()
        worker, _ = self.worker(service, observer=inbox.put)
        complete = []
        worker.completed.connect(lambda request, result: complete.append((request, result, threading.get_native_id())))
        submitted_ns = perf_counter_ns()
        self.assertTrue(worker.submit(FileCommand('native-success', 'inspect', ('original',))))
        until(lambda: service.entered.is_set() and not inbox.empty())
        started = inbox.get_nowait()
        self.assertEqual(started.phase, 'started')
        self.assertFalse(complete)
        self.assertTrue(inbox.empty())
        with self.assertRaises(FrozenInstanceError):
            started.kind = 'mutated'
        service.gate.set()
        until(lambda: bool(complete) and not inbox.empty())
        samples = [started, inbox.get_nowait()]
        self.assert_pair(samples, 'native-success', 'inspect', service.native_calls[0], submitted_ns)
        self.assertEqual(complete[0], ('native-success', 'original', threading.get_native_id()))

    def test_observer_exception_pair_preserves_original_operation_error(self):
        service, inbox = ObservedGateService(), SimpleQueue()
        worker, _ = self.worker(service, observer=inbox.put)
        failed = []
        worker.failed.connect(lambda request, error: failed.append((request, error)))
        submitted_ns = perf_counter_ns()
        with self.assertLogs('application.file_worker', level='ERROR'):
            self.assertTrue(worker.submit(FileCommand('native-failure', 'restore', ())))
            until(lambda: bool(failed) and inbox.qsize() == 2)
        self.assertIs(failed[0][1], service.error)
        self.assertEqual(failed[0][1].file_state, 'rolled_back')
        self.assertEqual(failed[0][1].diagnostic_id, 'original-error-id')
        samples = [inbox.get_nowait(), inbox.get_nowait()]
        self.assert_pair(samples, 'native-failure', 'restore', service.native_calls[0], submitted_ns)

    def test_bad_observer_cannot_change_success_failure_or_next_request(self):
        service = ObservedGateService()
        service.gate.set()
        attempts = []
        def bad_observer(sample):
            attempts.append((sample.request_id, sample.phase))
            raise RuntimeError('controlled observer failure')
        worker, stopped = self.worker(service, observer=bad_observer)
        complete, failed = [], []
        worker.completed.connect(lambda request, result: complete.append((request, result)))
        worker.failed.connect(lambda request, error: failed.append((request, error)))
        with self.assertLogs('application.file_worker', level='WARNING') as logs:
            self.assertTrue(worker.submit(FileCommand('observer-success', 'inspect', ('ok',))))
            until(lambda: bool(complete))
            self.assertTrue(worker.submit(FileCommand('observer-failure', 'restore', ())))
            until(lambda: bool(failed))
            worker.shutdown_when_idle()
            until(lambda: bool(stopped))
        self.assertEqual(complete, [('observer-success', 'ok')])
        self.assertIs(failed[0][1], service.error)
        self.assertEqual(len(service.native_calls), 2)
        self.assertEqual(attempts, [('observer-success', 'started'), ('observer-success', 'finished'),
                                    ('observer-failure', 'started'), ('observer-failure', 'finished')])
        self.assertIn('controlled observer failure', '\n'.join(logs.output))

    def test_observer_and_warning_failure_cannot_interrupt_service(self):
        service = GateService()
        service.gate.set()
        def bad_observer(sample):
            raise RuntimeError('controlled receiver failure')
        worker, stopped = self.worker(service, observer=bad_observer)
        complete = []
        worker.completed.connect(lambda request, result: complete.append((request, result)))
        with patch.object(worker_module.logger, 'warning', side_effect=OSError('controlled warning failure')):
            self.assertTrue(worker.submit(FileCommand('logging-failure', 'inspect', ('still-ok',))))
            until(lambda: bool(complete))
            worker.shutdown_when_idle()
            until(lambda: bool(stopped))
        self.assertEqual(complete, [('logging-failure', 'still-ok')])
        self.assertEqual(len(service.calls), 1)

    def test_observer_busy_rejection_and_shutdown_keep_complete_pair(self):
        service, inbox = ObservedGateService(), SimpleQueue()
        worker, stopped = self.worker(service, observer=inbox.put)
        complete = []
        worker.completed.connect(lambda request, result: complete.append((request, result)))
        submitted_ns = perf_counter_ns()
        self.assertTrue(worker.submit(FileCommand('closing-active', 'inspect', ('ok',))))
        until(lambda: service.entered.is_set() and inbox.qsize() == 1)
        self.assertFalse(worker.submit(FileCommand('busy-rejected', 'save', (1, 2, 3))))
        worker.shutdown_when_idle()
        self.assertFalse(stopped)
        self.assertFalse(worker.submit(FileCommand('closing-rejected', 'inspect', ('no',))))
        service.gate.set()
        until(lambda: bool(stopped))
        self.assertEqual(complete, [('closing-active', 'ok')])
        self.assertEqual(inbox.qsize(), 2)
        samples = [inbox.get_nowait(), inbox.get_nowait()]
        self.assert_pair(samples, 'closing-active', 'inspect', service.native_calls[0], submitted_ns)
        self.assertEqual(len(service.calls), 1)

    def test_default_worker_never_samples_or_constructs_observation(self):
        service = GateService()
        service.gate.set()
        with patch.object(worker_module, 'get_native_id', side_effect=AssertionError('unexpected native sampling'), create=True) as native, \
             patch.object(worker_module, 'perf_counter_ns', side_effect=AssertionError('unexpected clock sampling'), create=True) as clock, \
             patch.object(worker_module, 'WorkerObservation', side_effect=AssertionError('unexpected observer allocation'), create=True) as sample:
            worker, stopped = self.worker(service)
            complete = []
            worker.completed.connect(lambda request, result: complete.append((request, result)))
            self.assertTrue(worker.submit(FileCommand('normal-mode', 'inspect', ('normal',))))
            until(lambda: bool(complete))
            worker.shutdown_when_idle()
            until(lambda: bool(stopped))
        self.assertEqual(complete, [('normal-mode', 'normal')])
        native.assert_not_called()
        clock.assert_not_called()
        sample.assert_not_called()

    def test_real_backend_inspect_save_in_background_then_release(self):
        folder = ROOT / 'jobs/test_workspace/ui-worker'
        folder.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=folder) as temporary:
            target = Path(temporary) / 'Assembly-CSharp.dll'
            shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', target)
            worker, stopped = self.worker(EditorService(Path(temporary) / 'backups'))
            complete, errors = [], []
            worker.completed.connect(lambda request, result: complete.append((request, result)))
            worker.failed.connect(lambda request, error: errors.append((request, error)))
            self.assertTrue(worker.submit(FileCommand('inspect', 'inspect', (target,))))
            # This is a real CLR/file transaction, not an interaction budget.
            # The preintegration backend also exceeds30s on the test host.
            until(lambda: complete or errors, timeout=120000)
            self.assertFalse(errors, errors)
            session = EditorSession(complete[-1][1])
            session.set_value('fixes.map_recovery', True)
            self.assertTrue(worker.submit(FileCommand('save', 'save', (session.snapshot, session.validate(SaveScope.MAP_FIX), SaveScope.MAP_FIX))))
            until(lambda: len(complete) == 2 or errors, timeout=120000)
            self.assertFalse(errors, errors)
            self.assertTrue(complete[-1][1].snapshot.values['fixes.map_recovery'])
            worker.shutdown_when_idle()
            until(lambda: bool(stopped))
            renamed = target.with_name('Released.dll')
            target.rename(renamed)
            renamed.rename(target)


if __name__ == '__main__':
    unittest.main()
