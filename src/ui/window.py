"""Responsive shell presenter; file transactions are connected by the controller."""
from __future__ import annotations
from pathlib import Path
import logging
import uuid
from PySide6.QtCore import Qt, Signal, QSignalBlocker
from PySide6.QtWidgets import (
    QApplication, QComboBox, QFileDialog, QHBoxLayout, QLabel, QListWidget,
    QMainWindow, QMenu, QPushButton, QSizePolicy, QStackedWidget, QToolButton, QVBoxLayout, QWidget, QLineEdit,
)
from application.editor_session import EditorSession
from application.settings_schema import EditorSnapshot, SaveScope
from ui import copy
from ui.controls import PageBase, label
from ui.icons import application_icon
from app_paths import BACKUP_ROOT

logger = logging.getLogger(__name__)


class EditablePath(QLineEdit):
    def __init__(self, parent=None):
        super().__init__(parent)
        self.setMinimumWidth(0)
        self.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Preferred)
        self.setPlaceholderText(copy.NO_FILE)
        self.setAccessibleName('游戏文件')

    @property
    def full_path(self) -> str:
        return self.text()

    def set_path(self, value: str) -> None:
        self.setText(value)
        self.setCursorPosition(0)
        self.setToolTip(value)


class ModifierWindow(QMainWindow):
    chooseFileRequested = Signal(object)
    saveScopeRequested = Signal(str)
    restoreRequested = Signal()

    def __init__(self, worker, parent=None, *, backup_root: Path | None = None):
        super().__init__(parent)
        self.worker = worker
        self.session: EditorSession | None = None
        self._pages: dict[str, PageBase] = {}
        self._current_page = 'preferences'
        self._busy = False
        self._backup = None
        self.backup_root = Path(backup_root) if backup_root is not None else BACKUP_ROOT
        self._generation = 0
        self._pending = None
        self._identity_valid = False
        self._after_save = None
        self._deferred_action = None
        self._worker_stopped = worker is None
        self._closing = False
        self.setWindowTitle(copy.APP_TITLE)
        self.setWindowIcon(application_icon())
        self.setMinimumSize(640, 480)
        self.body = QWidget(self)
        self.body.setObjectName('windowBody')
        self.setCentralWidget(self.body)
        layout = QVBoxLayout(self.body)
        layout.setContentsMargins(16, 12, 16, 12)
        layout.setSpacing(12)
        header = QHBoxLayout()
        header.addWidget(label(copy.APP_TITLE))
        header.addStretch()
        self.info_button = QPushButton('文件信息')
        self.info_button.setEnabled(False)
        self.info_button.clicked.connect(self.show_file_info)
        header.addWidget(self.info_button)
        about = QPushButton('关于')
        about.clicked.connect(self.show_about)
        header.addWidget(about)
        layout.addLayout(header)
        target = QHBoxLayout()
        target.addWidget(label('游戏文件'))
        self.path_label = EditablePath(self)
        self.path_label.setObjectName('gameFilePath')
        self.path_label.set_path('')
        self.path_label.returnPressed.connect(self._read_typed_path)
        target.addWidget(self.path_label, 1)
        self.copy_path_button = QPushButton('复制路径')
        self.copy_path_button.setObjectName('copyPathButton')
        self.copy_path_button.setEnabled(False)
        self.copy_path_button.clicked.connect(lambda: QApplication.clipboard().setText(self.path_label.full_path))
        target.addWidget(self.copy_path_button)
        self.select_button = QPushButton(copy.SELECT_FILE)
        self.select_button.setObjectName('selectFileButton')
        self.select_button.clicked.connect(self.choose_file)
        target.addWidget(self.select_button)
        layout.addLayout(target)
        self.compact_navigation = QComboBox()
        self.compact_navigation.setObjectName('compactNavigation')
        self.compact_navigation.setAccessibleName('页面选择')
        for key, title in copy.PAGES.items():
            self.compact_navigation.addItem(title, key)
        self.compact_navigation.currentIndexChanged.connect(lambda index: self.activate_page(self.compact_navigation.itemData(index)))
        layout.addWidget(self.compact_navigation)
        content = QHBoxLayout()
        self.navigation = QListWidget()
        self.navigation.setObjectName('pageNavigation')
        self.navigation.setAccessibleName('页面导航')
        self.navigation.setMaximumWidth(172)
        self.navigation.setMinimumWidth(148)
        self.navigation.addItems(list(copy.PAGES.values()))
        self.navigation.currentRowChanged.connect(lambda row: self.activate_page(tuple(copy.PAGES)[row]) if row >= 0 else None)
        content.addWidget(self.navigation)
        self.stack = QStackedWidget()
        self.stack.setObjectName('pageStack')
        self.stack.setMinimumWidth(0)
        content.addWidget(self.stack, 1)
        layout.addLayout(content, 1)
        footer = QHBoxLayout()
        self.state_label = label(copy.NO_FILE)
        self.state_label.setMinimumWidth(0)
        self.state_label.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Preferred)
        footer.addWidget(self.state_label, 1)
        self.restore_button = QPushButton(copy.RESTORE_BACKUP)
        self.restore_button.setObjectName('restoreButton')
        self.restore_button.clicked.connect(self.restoreRequested.emit)
        footer.addWidget(self.restore_button)
        self.save_button = QPushButton(copy.SAVE_ALL)
        self.save_button.setObjectName('saveAllButton')
        self.save_button.setProperty('class', 'primaryButton')
        self.save_button.clicked.connect(lambda: self.saveScopeRequested.emit('all_changes'))
        footer.addWidget(self.save_button)
        self.save_options = QToolButton(self)
        self.save_options.setObjectName('saveOptionsButton')
        self.save_options.setText(copy.SAVE_OPTIONS)
        self.save_options.setPopupMode(QToolButton.ToolButtonPopupMode.InstantPopup)
        save_menu = QMenu(self.save_options)
        self.save_bus_action = save_menu.addAction(copy.BUS_TIMETABLE_FIX['confirm'])
        self.save_bus_action.triggered.connect(lambda: self.saveScopeRequested.emit(SaveScope.BUS_TIMETABLE_FIX.value))
        self.save_options.setMenu(save_menu)
        footer.addWidget(self.save_options)
        layout.addLayout(footer)
        self.activate_page('preferences')
        self.path_label.textChanged.connect(lambda *_: self.refresh_state())
        self.refresh_state()
        if worker is not None:
            self.chooseFileRequested.connect(self.request_file)
            self.saveScopeRequested.connect(self.request_save)
            self.restoreRequested.connect(self.request_restore)
            worker.started.connect(self._operation_started)
            worker.completed.connect(self._operation_completed)
            worker.failed.connect(self._operation_failed)
            worker.stopped.connect(self._on_worker_stopped)
        screen = QApplication.primaryScreen()
        if screen is not None:
            available = screen.availableGeometry()
            self.resize(min(1100, available.width()), min(760, available.height()))
            self.move(available.center() - self.rect().center())
        self._set_compact(self.width() < 800)

    def _create_page(self, page_id: str) -> PageBase:
        if page_id == 'preferences':
            from ui.preferences_page import PreferencesPage
            return PreferencesPage(self.session)
        if page_id == 'transit':
            from ui.transit_page import TransitPage
            return TransitPage(self.session)
        if page_id == 'daily':
            from ui.daily_page import DailyPage
            return DailyPage(self.session)
        if page_id == 'repairs':
            from ui.repairs_page import RepairsPage
            page = RepairsPage(self.session)
            page.set_operation_busy(self._busy or not self._identity_valid)
            return page
        return PageBase(copy.PAGES[page_id], session=self.session)

    def activate_page(self, page_id: str) -> None:
        if page_id not in copy.PAGES:
            raise ValueError(f'Unknown page: {page_id}')
        if page_id not in self._pages:
            page = self._create_page(page_id)
            page.setObjectName('page_' + page_id)
            page.fieldEdited.connect(lambda *_: self.refresh_state())
            if hasattr(page, 'saveScopeRequested'):
                page.saveScopeRequested.connect(self.saveScopeRequested.emit)
            self._pages[page_id] = page
            self.stack.addWidget(page)
        self._pages[page_id].set_editing_locked(self._editing_is_locked())
        if hasattr(self._pages[page_id], 'set_operation_busy'):
            self._pages[page_id].set_operation_busy(self._busy or not self._identity_valid or self._closing)
        self._current_page = page_id
        self.stack.setCurrentWidget(self._pages[page_id])
        row = tuple(copy.PAGES).index(page_id)
        navigation_blocker = QSignalBlocker(self.navigation)
        compact_blocker = QSignalBlocker(self.compact_navigation)
        self.navigation.setCurrentRow(row)
        self.compact_navigation.setCurrentIndex(row)
        del navigation_blocker, compact_blocker

    def set_session(self, session: EditorSession | None) -> None:
        self._generation += 1
        self._identity_valid = session is not None
        self.session = session
        self._backup = None
        self.path_label.set_path(str(session.snapshot.identity.path) if session is not None else '')
        self.select_button.setText(copy.CHANGE_FILE if session is not None else copy.SELECT_FILE)
        for page in self._pages.values():
            page.load_session(session)
        self.refresh_state()

    def set_backup(self, backup) -> None:
        self._backup = backup
        self.refresh_state()

    def set_busy(self, busy: bool, message: str = '') -> None:
        self._busy = busy
        for page in self._pages.values():
            page.set_editing_locked(self._editing_is_locked())
            if hasattr(page, 'set_operation_busy'):
                page.set_operation_busy(busy or not self._identity_valid or self._closing)
        self.refresh_state(message)

    def _editing_is_locked(self) -> bool:
        return self._closing or (self._pending is not None and self._pending['kind'] in ('inspect', 'restore', 'repair'))

    def refresh_state(self, message: str = '') -> None:
        valid = self.session is not None
        writable = valid and self._identity_valid and not self._closing and self._path_matches_session()
        save_available = valid and (bool(self.session.active_dirty_keys)
                                   or any(self.session.snapshot.values.get(key) is True for key in
                                          ('autosave.requires_upgrade', 'hidpi.requires_upgrade',
                                           'simulation.requires_upgrade',
                                           'fixes.map_recovery_requires_upgrade',
                                           'fixes.object_display_requires_upgrade',
                                           'fixes.stage_transit_requires_upgrade',
                                           'fixes.bus_timetable_requires_upgrade',
                                           'fixes.multiplayer_sync_requires_upgrade')))
        self.save_button.setEnabled(writable and not self._busy and save_available)
        bus_dirty = valid and ('fixes.bus_timetable' in self.session.active_dirty_keys or
                               self.session.snapshot.values.get('fixes.bus_timetable_requires_upgrade') is True)
        self.save_options.setVisible(bus_dirty)
        self.save_options.setEnabled(writable and not self._busy and bus_dirty)
        self.restore_button.setEnabled(writable and not self._busy and self._backup is not None)
        self.restore_button.setToolTip('' if self._backup is not None else copy.NO_BACKUP)
        self.select_button.setEnabled(not self._busy and not self._closing)
        self.path_label.setReadOnly(self._busy or self._closing)
        self.copy_path_button.setEnabled(bool(self.path_label.text()))
        self.info_button.setEnabled(valid)
        for page in self._pages.values():
            if hasattr(page, 'set_operation_busy'):
                page.set_operation_busy(self._busy or not self._identity_valid or self._closing)
        if message:
            self.state_label.setText(message)
        elif self._busy:
            self.state_label.setText(copy.SAVING)
        elif self.session is None:
            self.state_label.setText(copy.NO_FILE)
        else:
            self.state_label.setText(copy.dirty_status(len(self.session.active_dirty_keys), len(self.session.held_dirty_keys)))

    def _path_matches_session(self) -> bool:
        if self.session is None:
            return False
        try:
            return Path(self.path_label.text().strip().strip('"')).resolve() == self.session.snapshot.identity.path.resolve()
        except (OSError, ValueError):
            return False

    def _read_typed_path(self) -> None:
        text = self.path_label.text().strip().strip('"')
        if text and not self._busy and not self._closing:
            target = Path(text)
            self.path_label.set_path(str(self.session.snapshot.identity.path) if self.session else '')
            self.request_file(target)

    def choose_file(self) -> None:
        path, _ = QFileDialog.getOpenFileName(self, '选择游戏文件', '', '游戏 DLL (*.dll);;所有文件 (*)')
        if path:
            self.chooseFileRequested.emit(Path(path))

    def _set_compact(self, compact: bool) -> None:
        self.navigation.setVisible(not compact)
        self.compact_navigation.setVisible(compact)

    def resizeEvent(self, event):
        super().resizeEvent(event)
        if hasattr(self, 'navigation'):
            self._set_compact(self.width() < 800)

    def show_operation_error(self, error) -> None:
        from ui.operation_dialogs import show_operation_error
        target = self._error_target if hasattr(self, '_error_target') else None
        show_operation_error(self, error, target)

    def show_file_info(self) -> None:
        if self.session is not None:
            from ui.operation_dialogs import show_file_info
            show_file_info(self, self.session.snapshot, self._backup)

    def show_about(self) -> None:
        from ui.operation_dialogs import show_about
        show_about(self)

    def _submit(self, kind: str, args: tuple, target: Path | None = None) -> bool:
        if self.worker is None or self._closing or self._busy or self.worker.busy:
            return False
        from application.file_worker import FileCommand
        request_id = uuid.uuid4().hex
        if not self.worker.submit(FileCommand(request_id, kind, args)):
            return False
        self._pending = {'id': request_id, 'kind': kind, 'generation': self._generation,
                         'target': target, 'session': self.session}
        message = {'inspect': copy.READING, 'find_backup': '正在查找备份…', 'restore': '正在恢复备份…',
                   'repair': '正在根据上次保存的配置修复游戏文件…'}.get(kind, copy.SAVING)
        self.set_busy(True, message)
        return True

    def _has_drafts(self) -> bool:
        return self.session is not None and bool(self.session.active_dirty_keys | self.session.held_dirty_keys)

    def _resolve_before_action(self, action: tuple) -> bool:
        if not self._has_drafts():
            return True
        from ui.operation_dialogs import resolve_unsaved, resolve_held_drafts
        choice = resolve_unsaved(self, self.session)
        if choice == 'cancel':
            return False
        if choice == 'discard':
            # Keep current session until new inspection/restoration is successful.
            return True
        if not self.session.active_dirty_keys:
            return resolve_held_drafts(self, self.session) == 'discard'
        self._after_save = action
        if not self.request_save(SaveScope.ALL_CHANGES):
            self._after_save = None
        return False

    def request_file(self, path: Path) -> bool:
        if self.worker is None or self._busy or self._closing:
            return False
        path = Path(path)
        self.path_label.set_path(str(self.session.snapshot.identity.path) if self.session else '')
        if not self._resolve_before_action(('open', path)):
            return False
        return self._submit('inspect', (path,), path)

    def request_save(self, scope: SaveScope | str = SaveScope.ALL_CHANGES) -> bool:
        if self.worker is None or self.session is None or not self._identity_valid or self._busy or self._closing or not self._path_matches_session():
            return False
        scope = SaveScope(scope)
        changes = self.session.validate(scope)
        if isinstance(changes, tuple):
            issue = changes[0]
            page = 'preferences' if issue.key.startswith('weights.') else 'transit' if issue.key.startswith('transit.') or issue.key in ('fixes.stage_transit', 'fixes.bus_timetable') else 'repairs' if issue.key.startswith(('fixes.', 'autosave.')) else 'daily'
            self.activate_page(page)
            self._pages[page].focus_issue(issue)
            self.state_label.setText(copy.INVALID)
            return False
        if not changes.dirty_keys:
            self.state_label.setText('此项设置未改变。')
            return False
        from ui.operation_dialogs import confirm_save
        current = self.session.snapshot
        if not confirm_save(self, current, changes, scope, self.backup_root):
            self.refresh_state(copy.CANCELLED)
            return False
        return self._submit('save', (current, changes, scope), current.identity.path)

    def request_restore(self) -> bool:
        if self.worker is None or self.session is None or not self._identity_valid or self._busy or self._closing or self._backup is None or not self._path_matches_session():
            return False
        if not self._resolve_before_action(('restore', self._backup)):
            return False
        return self._restore_confirmed(self._backup)

    def _restore_confirmed(self, backup) -> bool:
        from ui.operation_dialogs import confirm_restore
        snapshot = self.session.snapshot
        if not confirm_restore(self, snapshot, backup):
            self.refresh_state(copy.CANCELLED)
            return False
        return self._submit('restore', (snapshot, backup), snapshot.identity.path)

    def _operation_started(self, request_id):
        if self._pending is None or self._pending['id'] != request_id:
            return
        logger.info('Operation started %s %s', request_id, self._pending['kind'])

    def _take_result(self, request_id):
        if self._pending is None or self._pending['id'] != request_id:
            logger.info('Ignored obsolete operation result %s', request_id)
            return None
        pending, self._pending = self._pending, None
        self.set_busy(False)
        if pending['generation'] != self._generation:
            logger.info('Ignored operation result from old session %s', request_id)
            return None
        return pending

    def _operation_completed(self, request_id, result):
        pending = self._take_result(request_id)
        if pending is None:
            return
        kind = pending['kind']
        logger.info('Operation completed %s %s', request_id, kind)
        if kind == 'inspect':
            self.set_session(EditorSession(result))
            self.refresh_state(copy.CLEAN)
        elif kind == 'find_backup':
            self.set_backup(result)
            if self._deferred_action is None:
                return
        elif kind == 'save':
            pending['session'].accept_saved(result.snapshot, result.scope)
            for page in self._pages.values():
                page.load_session(self.session)
            self.refresh_state(copy.SAVED if result.changed else '此项设置未改变。')
        elif kind == 'restore':
            self.set_session(EditorSession(result.snapshot))
            self.refresh_state(copy.RESTORED)
        elif kind == 'repair':
            self.set_session(EditorSession(result.snapshot))
            self.refresh_state('已按上次保存的设置修复游戏文件。')
            self.state_label.setToolTip(str(result.backup.backup_path))
        action, self._after_save = self._after_save, None
        if self._deferred_action is not None:
            action, self._deferred_action = self._deferred_action, None
        if action is not None:
            self._continue_action(action)
            if self._busy or self._closing:
                return
        if kind != 'find_backup' and self.session is not None and self._identity_valid:
            self._submit('find_backup', (self.session.snapshot.identity,), self.session.snapshot.identity.path)

    def _continue_action(self, action):
        from ui.operation_dialogs import resolve_held_drafts
        if self.session is not None and self.session.active_dirty_keys:
            if not self._resolve_before_action(action):
                return
        elif self.session is not None and self.session.held_dirty_keys:
            if resolve_held_drafts(self, self.session) != 'discard':
                self.refresh_state()
                return
        kind, value = action
        if kind == 'close':
            self._begin_shutdown()
        elif kind == 'open':
            self._submit('inspect', (value,), value)
        elif kind == 'restore':
            self._restore_confirmed(value)

    def _operation_failed(self, request_id, error):
        pending = self._take_result(request_id)
        if pending is None:
            return
        self._after_save = None
        self._deferred_action = None
        self._error_target = pending['target']
        if pending['kind'] == 'inspect' and error.code == 'inspect_failed' and pending['target'] is not None:
            from ui.operation_dialogs import confirm_file_repair
            if confirm_file_repair(self, pending['target']) and self._submit('repair', (pending['target'],), pending['target']):
                return
        if error.file_state == 'unknown' or error.code == 'external_change':
            self._identity_valid = False
            for page in self._pages.values():
                if hasattr(page, 'set_operation_busy'):
                    page.set_operation_busy(True)
        self.refresh_state('操作未完成。请查看错误详情。')
        self.show_operation_error(error)

    def request_close(self) -> bool:
        if self._worker_stopped:
            return True
        if self._closing:
            return False
        if self._busy:
            self._deferred_action = ('close', None)
            self.state_label.setText('正在完成当前操作，完成后处理关闭。')
            return False
        if not self._resolve_before_action(('close', None)):
            return False
        self._begin_shutdown()
        return False

    def _begin_shutdown(self):
        if self.worker is None:
            self._worker_stopped = True
            self.close()
            return
        self._closing = True
        self.set_busy(True, '正在关闭…')
        self.worker.shutdown_when_idle()

    def _on_worker_stopped(self):
        self._worker_stopped = True
        if self._closing:
            self.close()

    def closeEvent(self, event):
        if self.request_close():
            event.accept()
        else:
            event.ignore()
