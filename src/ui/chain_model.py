"""One activity row group at a time; QTableView delegates create temporary editors."""
from __future__ import annotations
from decimal import Decimal
from PySide6.QtCore import QAbstractTableModel, QModelIndex, Qt, Signal
from PySide6.QtGui import QColor
from application.settings_schema import DAY_LABELS, GROUP_LABELS, TEMPLATE_LABELS, parse_value, format_value
from ui.chain_chart import redistribute
from model_settings import chain_row_metrics
from ui import tokens


class ChainTableModel(QAbstractTableModel):
    draftChanged = Signal(str, object)

    def __init__(self, session=None, parent=None):
        super().__init__(parent)
        self.session = session
        self.editing_locked = False
        self.day = 'mon_thu'
        self.group = 'BlueCollar'
        self.templates = self._templates()

    def _templates(self) -> tuple[str, ...]:
        return tuple(key for key in TEMPLATE_LABELS if self.day == 'friday' or key not in ('2331', '242331'))

    def load_session(self, session) -> None:
        self.beginResetModel()
        self.session = session
        self.endResetModel()

    def set_group(self, day: str, group: str) -> None:
        if day not in DAY_LABELS or group not in GROUP_LABELS:
            raise ValueError('Unknown activity group')
        self.beginResetModel()
        self.day, self.group = day, group
        self.templates = self._templates()
        self.endResetModel()

    def key_for_row(self, row: int) -> str:
        return f'chains.{self.day}.{self.group}.{self.templates[row]}'

    def rowCount(self, parent=QModelIndex()) -> int:
        return 0 if parent.isValid() else len(self.templates)

    def columnCount(self, parent=QModelIndex()) -> int:
        return 0 if parent.isValid() else 2

    def data(self, index, role=Qt.ItemDataRole.DisplayRole):
        if not index.isValid() or not 0 <= index.row() < len(self.templates):
            return None
        key = self.key_for_row(index.row())
        if role == Qt.ItemDataRole.UserRole:
            return key
        if role in (Qt.ItemDataRole.DisplayRole, Qt.ItemDataRole.EditRole):
            if index.column() == 0:
                return TEMPLATE_LABELS[self.templates[index.row()]]
            return self.session.raw_value(key) if self.session is not None else ''
        if role == Qt.ItemDataRole.TextAlignmentRole and index.column() == 1:
            return Qt.AlignmentFlag.AlignRight | Qt.AlignmentFlag.AlignVCenter
        if role == Qt.ItemDataRole.ToolTipRole:
            return '百分比，最多两位小数。' if index.column() == 1 else TEMPLATE_LABELS[self.templates[index.row()]]
        if role == Qt.ItemDataRole.ForegroundRole and index.column() == 1 and self.session is not None:
            try:
                parse_value(key, self.session.raw_value(key))
            except ValueError:
                return QColor(tokens.ERROR)
        return None

    def headerData(self, section, orientation, role=Qt.ItemDataRole.DisplayRole):
        if role == Qt.ItemDataRole.DisplayRole and orientation == Qt.Orientation.Horizontal:
            return ('活动顺序', '概率（%）')[section]
        return None

    def flags(self, index):
        if not index.isValid():
            return Qt.ItemFlag.NoItemFlags
        flags = Qt.ItemFlag.ItemIsEnabled | Qt.ItemFlag.ItemIsSelectable
        editable = (not self.editing_locked and self.session is not None and self.session.daily_included and
                    self.session.current_value('daily.chain_mode') == 'template')
        return flags | Qt.ItemFlag.ItemIsEditable if editable and index.column() == 1 else flags

    def setData(self, index, value, role=Qt.ItemDataRole.EditRole) -> bool:
        if role != Qt.ItemDataRole.EditRole or not index.isValid() or index.column() != 1:
            return False
        if not self.flags(index) & Qt.ItemFlag.ItemIsEditable:
            return False
        if not isinstance(value, str):
            return False
        return self.commit_value(index, value)

    def preview_raw(self, index, value):
        if self.session is not None and self.flags(index) & Qt.ItemFlag.ItemIsEditable:
            key = self.key_for_row(index.row())
            self.session.set_value(key, value)
            self.draftChanged.emit(key, value)

    def commit_value(self, index, value, baseline=None) -> bool:
        if not self.flags(index) & Qt.ItemFlag.ItemIsEditable:
            return False
        key = self.key_for_row(index.row())
        current = self.row_values()
        before = current if baseline is None else baseline
        if baseline is not None and (current is None or any(current[k] != baseline[k]
                for k in baseline if k != self.templates[index.row()])):
            before = None
        try:
            target = parse_value(key, value)
        except ValueError:
            target = None
        if target is not None and before is not None and sum(before.values()) == 10000:
            for template, count in redistribute(before, self.templates[index.row()], target).items():
                path = f'chains.{self.day}.{self.group}.{template}'
                self.session.set_value(path, value if path == key else format_value(path, count))
        else:
            self.session.set_value(key, value)
        # Retain even invalid text. Schema owns the error; losing the editor text is unsafe.
        self.dataChanged.emit(self.index(0, 1), self.index(self.rowCount() - 1, 1),
                              [Qt.ItemDataRole.DisplayRole, Qt.ItemDataRole.ForegroundRole])
        self.draftChanged.emit(key, value)
        return True

    def row_values(self) -> dict[str, int] | None:
        if self.session is None:
            return None
        try:
            return {template: parse_value(self.key_for_row(row), self.session.raw_value(self.key_for_row(row)))
                    for row, template in enumerate(self.templates)}
        except ValueError:
            return None

    def total_text(self) -> str:
        row = self.row_values()
        return '合计待检查' if row is None else f'合计{Decimal(sum(row.values())) / 100:.2f}%'

    def error_text(self) -> str:
        row = self.row_values()
        if row is None:
            return '请检查此组概率，最多两位小数。' if self.session is not None else ''
        total = sum(row.values())
        if total != 10000:
            return f'{DAY_LABELS[self.day]} · {GROUP_LABELS[self.group]}的概率合计为{Decimal(total) / 100:.2f}%，请调整为100.00%。'
        return ''

    def metrics_text(self) -> str:
        row = self.row_values()
        if row is None:
            return '输入有效概率后显示统计。'
        work, repeated, segments = chain_row_metrics(row)
        return f'工作组合占比：{work:.2f}%\n连续休闲占比：{repeated:.2f}%\n平均活动段数：{segments:.2f}'
