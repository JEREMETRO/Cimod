"""Real Qt/service fixtures for isolated DLL integration scripts only."""
from contextlib import ExitStack
from datetime import datetime, timezone
from pathlib import Path
import time
from unittest.mock import patch

from PySide6.QtCore import QEventLoop, QTimer

from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.file_worker import FileWorker
from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope
from model_settings import ACTIVITY_PROBABILITY_DEFAULTS, CHAIN_RECOMMENDED_BP, GROUPS, PLAN_DEFAULTS
from ui.app import create_application
from ui.window import ModifierWindow


def synthetic_session():
    """Complete layout fixture, never a game-state or DLL acceptance result."""
    values = {f'weights.{field}.{group}': 30 + index
              for index, group in enumerate(GROUPS)
              for field in ('TimeImportance', 'MoneyImportance', 'QualityImportance', 'CarProbability')}
    values.update({
        'transit.max_lines_enabled': False, 'transit.max_lines': 2,
        'transit.group_penalty': 102400, 'transit.time_multiplier': 7,
        'transit.service_enabled': False, 'transit.service_gap_minutes': 180,
        'transit.first_buffer_minutes': 60, 'transit.search_strength': 256,
        'transit.candidate_percent': 10,
        'daily.enabled': True, 'daily.chain_mode': 'template',
        'fixes.ui_mesh_capacity': False, 'fixes.map_recovery': False,
        'fixes.stage_transit': False, 'fixes.multiplayer_sync': False,
        'fixes.object_display': False, 'fixes.bus_timetable': False,
    })
    values.update({f'daily.{key}': value for key, value in PLAN_DEFAULTS.items()})
    values.update({f'daily.{key}': value for key, value in ACTIVITY_PROBABILITY_DEFAULTS.items()})
    values['daily.second_leisure_roll'] = 1
    values['daily.evening_supplement_percent'] = 35
    values.update({f'chains.{day}.{group}.{template}': value
                   for day, groups in CHAIN_RECOMMENDED_BP.items()
                   for group, row in groups.items() for template, value in row.items()})
    session = EditorSession(EditorSnapshot(FileIdentity(Path('synthetic.dll'), 'a' * 64, None),
                                           values, {'unknown': {'keep': [1]}}, 'synthetic'))
    session.set_daily_included(True)
    return session


class RealEditorWindow:
    """Keep real widgets, worker and file service; answer only consent dialogs."""

    def __init__(self, backup_root: Path):
        self.application = create_application(['isolated-ui-integration'])
        self.application.setQuitOnLastWindowClosed(False)
        self.worker = FileWorker(EditorService(backup_root))
        self.stopped = False
        self.worker.stopped.connect(self._stopped)
        try:
            self.window = ModifierWindow(self.worker, backup_root=backup_root)
        except Exception:
            self.worker.shutdown_when_idle()
            self.wait(lambda: self.stopped)
            raise
        self.errors = []
        self.operations = {}
        self.worker.started.connect(self._operation_started)
        self.worker.completed.connect(self._operation_finished)
        self.worker.failed.connect(self._operation_finished)
        self.patches = ExitStack()
        self.patches.enter_context(patch('ui.operation_dialogs.confirm_save', return_value=True))
        self.patches.enter_context(patch('ui.operation_dialogs.confirm_restore', return_value=True))
        self.patches.enter_context(patch('ui.operation_dialogs.resolve_unsaved', return_value='discard'))
        self.patches.enter_context(patch('ui.operation_dialogs.resolve_held_drafts', return_value='discard'))
        self.patches.enter_context(patch.object(self.window, 'show_operation_error', side_effect=self.errors.append))
        self.window.show()

    def _stopped(self):
        self.stopped = True

    def _operation_started(self, request_id):
        pending = self.window._pending
        kind = pending['kind'] if pending and pending['id'] == request_id else 'unknown'
        self.operations[request_id] = (kind, time.monotonic())
        print(f"Qt operation observed start {kind} {request_id} {datetime.now(timezone.utc).isoformat()}", flush=True)

    def _operation_finished(self, request_id, result):
        kind, started = self.operations.pop(request_id, ('unknown', time.monotonic()))
        print(f'Qt operation observed end {kind} {request_id} {time.monotonic() - started:.3f}s', flush=True)

    def wait(self, condition, timeout=90):
        if condition():
            return
        # A nested native event loop releases the GIL for FileWorker's real
        # Python/CLR work; qWait polling severely delayed this real worker.
        loop, poll, expiry = QEventLoop(), QTimer(), QTimer()
        expiry.setSingleShot(True)
        errors = []
        def check():
            try:
                done = condition()
            except BaseException as exc:
                errors.append(exc)
                loop.quit()
            else:
                if done:
                    loop.quit()
        poll.timeout.connect(check)
        expiry.timeout.connect(loop.quit)
        poll.start(10)
        expiry.start(max(0, round(timeout * 1000)))
        try:
            loop.exec()
        finally:
            poll.stop()
            expiry.stop()
        if errors:
            raise errors[0]
        assert condition(), ('Real Qt operation exceeded the fixture deadline',
                             self.worker.busy, self.window._busy, self.window._pending)

    def settle(self):
        self.wait(lambda: not self.worker.busy and not self.window._busy)

    @property
    def session(self):
        return self.window.session

    def read(self, path: Path):
        assert self.window.request_file(path), 'File selection was unexpectedly refused'
        self.settle()

    def save(self, scope=SaveScope.ALL_CHANGES):
        accepted = self.window.request_save(scope)
        if accepted:
            self.settle()
        else:
            changes = self.session.validate(scope)
            assert not isinstance(changes, tuple) and not changes.dirty_keys, (
                'Save was refused while valid changes remained', changes)
        return accepted

    def restore(self):
        assert self.window.request_restore(), 'Verified backup restore was unexpectedly refused'
        self.settle()

    def close(self):
        # Fixture cleanup never discards a running file operation or kills its thread.
        self.worker.shutdown_when_idle()
        self.wait(lambda: self.stopped)
        self.window.close()
        self.window.deleteLater()
        self.worker.deleteLater()
        self.application.processEvents()
        self.patches.close()

    def __enter__(self):
        return self

    def __exit__(self, *error):
        self.close()
