"""Readable native modal confirmations; accepting a dialog never writes files."""
from __future__ import annotations
from pathlib import Path
from PySide6.QtCore import QPoint, QRect, Qt
from PySide6.QtWidgets import (
    QApplication, QDialog, QDialogButtonBox, QFrame, QLabel, QScrollArea,
    QPushButton, QStyle, QVBoxLayout, QWidget,
)
from application.settings_schema import FIELDS, SaveScope, is_daily_key
from app_paths import RESOURCE_ROOT
from ui import copy, tokens
from ui.controls import label


class TextDialog(QDialog):
    def __init__(self, parent, title: str, lines: list[str], buttons, *,
                 heading: str | None = None, preferred_width: int = 480):
        super().__init__(parent)
        self.setWindowTitle(title)
        self._preferred_width = preferred_width
        root = QVBoxLayout(self)
        root.setContentsMargins(20, 16, 20, 16)
        root.setSpacing(12)
        self.heading = label(heading if heading is not None else title, 'pageTitle')
        root.addWidget(self.heading)
        scroll = QScrollArea(self)
        self.scroll = scroll
        scroll.setWidgetResizable(True)
        scroll.setFrameShape(QFrame.Shape.NoFrame)
        scroll.setMinimumSize(0, 0)
        scroll.setHorizontalScrollBarPolicy(Qt.ScrollBarPolicy.ScrollBarAlwaysOff)
        self.content = QWidget(scroll)
        self.content.setMinimumWidth(0)
        self.content_layout = QVBoxLayout(self.content)
        self.content_layout.setContentsMargins(0, 0, 4, 4)
        self.content_layout.setSpacing(8)
        for text in lines:
            self.content_layout.addWidget(label(text))
        self.content_layout.addStretch()
        scroll.setWidget(self.content)
        root.addWidget(scroll, 1)
        self.buttons = QDialogButtonBox(buttons, self)
        root.addWidget(self.buttons)
        self.buttons.accepted.connect(self.accept)
        self.buttons.rejected.connect(self.reject)
        names = {
            QDialogButtonBox.StandardButton.Save: '保存', QDialogButtonBox.StandardButton.Cancel: '取消',
            QDialogButtonBox.StandardButton.Discard: '放弃更改', QDialogButtonBox.StandardButton.Ok: '确定',
            QDialogButtonBox.StandardButton.Close: '关闭',
        }
        for button, text in names.items():
            widget = self.buttons.button(button)
            if widget is not None:
                widget.setText(text)
    def _fit_content(self) -> None:
        self.ensurePolished()
        self.content.ensurePolished()
        parent = self.parentWidget()
        screen = parent.screen() if parent is not None else self.screen() or QApplication.primaryScreen()
        available = screen.availableGeometry()
        bounds = (QRect(parent.mapToGlobal(QPoint()), parent.size()).intersected(available)
                  if parent is not None else available)
        if bounds.isEmpty():
            bounds = available
        width_limit = max(1, bounds.width() - 32)
        height_limit = max(1, bounds.height() - 48)
        root = self.layout()
        root.activate()
        minimum_width = root.minimumSize().width()
        if (bounds.width() < minimum_width + 32 or
                bounds.height() < root.minimumSize().height() + 48):
            bounds = available
            width_limit = max(1, bounds.width() - 32)
            height_limit = max(1, bounds.height() - 48)
        width = min(width_limit, max(minimum_width, min(self._preferred_width, width_limit)))
        margins = root.contentsMargins()
        content_width = max(1, width - margins.left() - margins.right())
        heading_height = (self.heading.heightForWidth(content_width) if self.heading.hasHeightForWidth()
                          else self.heading.sizeHint().height())
        chrome_height = (margins.top() + margins.bottom() + heading_height +
                         self.buttons.sizeHint().height() + 2 * root.spacing())
        self.content_layout.invalidate()
        content_height = self.content_layout.totalHeightForWidth(content_width)
        if content_height < 0:
            content_height = self.content_layout.sizeHint().height()
        if content_height + chrome_height > height_limit:
            content_width = max(1, content_width - self.style().pixelMetric(QStyle.PixelMetric.PM_ScrollBarExtent))
            content_height = self.content_layout.totalHeightForWidth(content_width)
        height = min(height_limit, max(root.minimumSize().height(), content_height + chrome_height))
        self.resize(width, height)
        root.activate()
        frame = self.frameGeometry()
        frame.moveCenter(bounds.center())
        self.move(frame.topLeft())

    def showEvent(self, event):
        self._fit_content()
        super().showEvent(event)


def _change_lines(changes) -> list[str]:
    lines = []
    chain_groups = set()
    for key in sorted(changes.dirty_keys):
        if key.startswith('chains.'):
            chain_groups.add(tuple(key.split('.')[1:3]))
            continue
        spec = FIELDS.get(key)
        if spec is None:
            continue
        value = changes.values.get(key)
        if spec.kind == 'boolean':
            flag = (key + '_requires_upgrade' if key.startswith('fixes.') else
                    key.split('.')[0] + '.requires_upgrade' if key.endswith('.enabled') else None)
            upgrading = flag is not None and changes.values.get(flag) is True
            text = '升级（保持启用）' if value and upgrading else '启用' if value else '关闭'
        elif spec.kind == 'choice':
            text = '自定义活动组合' if value == 'template' else '游戏原有分支'
        else:
            from application.settings_schema import format_value
            text = str(format_value(key, value))
        lines.append(f'{spec.label}：{text}')
    if chain_groups:
        from application.settings_schema import DAY_LABELS, GROUP_LABELS
        lines.append('活动组合：' + '、'.join(f'{DAY_LABELS[day]} · {GROUP_LABELS[group]}'
                                           for day, group in sorted(chain_groups)))
    return lines or ['此项设置未改变。']


def confirm_save(parent, snapshot, changes, scope: SaveScope, backup_root: Path) -> bool:
    scope = SaveScope(scope)
    repair_keys = {SaveScope.UI_FIX: 'ui_mesh_capacity', SaveScope.MAP_FIX: 'map_recovery',
                   SaveScope.MULTIPLAYER_FIX: 'multiplayer_sync'}
    title = (copy.SAVE_ALL if scope == SaveScope.ALL_CHANGES else FIELDS['simulation.enabled'].label
             if scope == SaveScope.SIMULATION_FIX else copy.STAGE_FIX['confirm']
             if scope == SaveScope.STAGE_FIX else copy.FIXES[repair_keys[scope]]['confirm'])
    targets = [str(snapshot.identity.path)]
    if changes.dirty_keys & {'simulation.enabled', 'simulation.x64_enabled'}:
        desired = bool(changes.values.get('simulation.enabled') and changes.values.get('simulation.x64_enabled'))
        if desired != bool(snapshot.values.get('simulation.x64_enabled')):
            targets.extend(snapshot.values.get('simulation.runtime_targets') or [])
    lines = [copy.SAVE_WARNING, *targets, '将保存：', *_change_lines(changes),
             '备份位置：', str(backup_root)]
    dialog = TextDialog(parent, title, lines,
                        QDialogButtonBox.StandardButton.Save | QDialogButtonBox.StandardButton.Cancel)
    return dialog.exec() == QDialog.DialogCode.Accepted


def confirm_restore(parent, snapshot, backup) -> bool:
    lines = [copy.RESTORE_WARNING, '目标：', str(snapshot.identity.path), '备份来源：', str(backup.backup_path),
             '备份时间：' + (backup.created_at or '未知'),
             '对应设置：' + (str(backup.sidecar_backup_path) if backup.sidecar_backup_path is not None else '此备份没有对应设置文件')]
    if backup.runtime_backup_path is not None:
        lines.extend(['目标：', *(str(p) for p in backup.runtime_targets),
                      '备份来源：', str(backup.runtime_backup_path)])
    dialog = TextDialog(parent, '恢复备份', lines,
                        QDialogButtonBox.StandardButton.Ok | QDialogButtonBox.StandardButton.Cancel)
    dialog.buttons.button(QDialogButtonBox.StandardButton.Ok).setText('恢复')
    return dialog.exec() == QDialog.DialogCode.Accepted


def confirm_file_repair(parent, target: Path) -> bool:
    dialog = TextDialog(parent, '识别失败，是否尝试修复游戏文件？',
                        [str(target), '将用原版备份和上次保存的配置重建游戏补丁。重建通过验证后才会替换，并保留修复前的文件。'],
                        QDialogButtonBox.StandardButton.Ok | QDialogButtonBox.StandardButton.Cancel)
    dialog.buttons.button(QDialogButtonBox.StandardButton.Ok).setText('尝试修复')
    dialog.buttons.button(QDialogButtonBox.StandardButton.Cancel).setDefault(True)
    return dialog.exec() == QDialog.DialogCode.Accepted


def resolve_unsaved(parent, session) -> str:
    active, held = len(session.active_dirty_keys), len(session.held_dirty_keys)
    lines = [f'{active}项未保存更改。']
    if held:
        lines.append(f'另有{held}项暂存草稿未纳入保存，离开后会丢失。')
    dialog = TextDialog(parent, '处理未保存更改', lines,
                        QDialogButtonBox.StandardButton.Save | QDialogButtonBox.StandardButton.Discard |
                        QDialogButtonBox.StandardButton.Cancel)
    choice = 'cancel'
    def selected(button):
        nonlocal choice
        role = dialog.buttons.standardButton(button)
        if role == QDialogButtonBox.StandardButton.Save:
            choice = 'save'
        elif role == QDialogButtonBox.StandardButton.Discard:
            choice = 'discard'
        else:
            choice = 'cancel'
        dialog.done(QDialog.DialogCode.Accepted if choice != 'cancel' else QDialog.DialogCode.Rejected)
    dialog.buttons.clicked.connect(selected)
    dialog.exec()
    return choice


def resolve_daily_draft(parent, session) -> str:
    held = sum(is_daily_key(key) for key in session.active_dirty_keys | session.held_dirty_keys)
    dialog = TextDialog(parent, '暂不保存日常活动',
                        [f'日常活动有{held}项草稿。'],
                        QDialogButtonBox.StandardButton.Save | QDialogButtonBox.StandardButton.Discard |
                        QDialogButtonBox.StandardButton.Cancel)
    dialog.buttons.button(QDialogButtonBox.StandardButton.Save).setText('保留草稿并暂不保存')
    dialog.buttons.button(QDialogButtonBox.StandardButton.Discard).setText('放弃本页更改')
    choice = 'cancel'
    def selected(button):
        nonlocal choice
        role = dialog.buttons.standardButton(button)
        choice = 'keep' if role == QDialogButtonBox.StandardButton.Save else 'discard' if role == QDialogButtonBox.StandardButton.Discard else 'cancel'
        dialog.done(QDialog.DialogCode.Accepted if choice != 'cancel' else QDialog.DialogCode.Rejected)
    dialog.buttons.clicked.connect(selected)
    dialog.exec()
    return choice


def resolve_held_drafts(parent, session) -> str:
    """A successful active save never implies consent to discard held raw input."""
    dialog = TextDialog(parent, '仍有暂存草稿',
                        [f'还有{len(session.held_dirty_keys)}项草稿未纳入保存。'],
                        QDialogButtonBox.StandardButton.Ok | QDialogButtonBox.StandardButton.Discard |
                        QDialogButtonBox.StandardButton.Cancel)
    dialog.buttons.button(QDialogButtonBox.StandardButton.Ok).setText('返回编辑')
    choice = 'cancel'
    def selected(button):
        nonlocal choice
        role = dialog.buttons.standardButton(button)
        choice = 'edit' if role == QDialogButtonBox.StandardButton.Ok else 'discard' if role == QDialogButtonBox.StandardButton.Discard else 'cancel'
        dialog.done(QDialog.DialogCode.Accepted if choice != 'cancel' else QDialog.DialogCode.Rejected)
    dialog.buttons.clicked.connect(selected)
    dialog.exec()
    return choice


def confirm_builtin_preset(parent) -> bool:
    dialog = TextDialog(parent, '载入内置方案',
                        ['将更新全部四种日型、六类居民的活动组合草稿，并切换为自定义活动组合。',
                         '需要保存才会写入游戏文件。'],
                        QDialogButtonBox.StandardButton.Ok | QDialogButtonBox.StandardButton.Cancel)
    dialog.buttons.button(QDialogButtonBox.StandardButton.Ok).setText('载入草稿')
    return dialog.exec() == QDialog.DialogCode.Accepted


def show_operation_error(parent, error, target: Path | None = None) -> None:
    message = {
        'unchanged': '操作失败，未保存更改。所选文件保持操作前的状态。',
        'rolled_back': '保存失败，已恢复保存前的文件。更改仍保留在界面中。',
        'unknown': '操作未完成，文件状态需要检查。请查看详情和备份位置，并重新读取游戏文件。',
    }[error.file_state]
    lines = [message]
    if error.code == 'external_change':
        lines = ['文件自读取后已发生变化。请重新读取后再保存。']
    if target is not None:
        lines.extend(['目标：', str(target)])
    dialog = TextDialog(parent, '操作未完成', lines, QDialogButtonBox.StandardButton.Close)
    detail_text = f'{message}\n{error.message}\n记录编号：{error.diagnostic_id}\n操作类型：{error.code}'
    if error.backup is not None:
        for title, path in (('备份位置', error.backup.backup_path), ('设置备份', error.backup.sidecar_backup_path)):
            if path is not None:
                detail_text += f'\n{title}：{path}'
    copy_button = QPushButton('复制错误详情', dialog.content)
    copy_button.setToolTip(detail_text)
    copy_button.clicked.connect(lambda: QApplication.clipboard().setText(detail_text))
    dialog.content_layout.insertWidget(dialog.content_layout.count() - 1, copy_button)
    dialog.exec()


def show_file_info(parent, snapshot, backup) -> None:
    lines = [str(snapshot.identity.path), 'SHA-256：', snapshot.identity.dll_sha256,
             '对应设置SHA-256：' + (snapshot.identity.sidecar_sha256 or '无对应设置文件'),
             '识别结果：' + snapshot.compatibility,
             '备份位置：' + (str(backup.backup_path) if backup is not None else '无可用备份')]
    dialog = TextDialog(parent, '文件信息', lines, QDialogButtonBox.StandardButton.Close)
    copy_button = QPushButton('复制 SHA-256', dialog.content)
    copy_button.clicked.connect(lambda: QApplication.clipboard().setText(snapshot.identity.dll_sha256))
    dialog.content_layout.insertWidget(dialog.content_layout.count() - 1, copy_button)
    dialog.exec()


def show_about(parent) -> None:
    version_path = RESOURCE_ROOT / 'VERSION'
    version = version_path.read_text(encoding='utf-8').strip() if version_path.exists() else '未知'
    dialog = TextDialog(parent, '关于 CIM2 Modifier',
                        ['应用版本：' + version, copy.APP_SUBTITLE], QDialogButtonBox.StandardButton.Close,
                        heading=copy.APP_TITLE, preferred_width=400)
    dialog.setObjectName('aboutDialog')
    dialog.content_layout.setSpacing(6)
    for item in dialog.content.findChildren(QLabel):
        item.setStyleSheet(f'color: {tokens.SECONDARY};')
    dialog.exec()
