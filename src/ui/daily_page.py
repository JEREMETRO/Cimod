"""Daily time/generation/activity groups; enabling editing is a save-scope decision."""
from __future__ import annotations
from PySide6.QtCore import QSignalBlocker, Qt, QPersistentModelIndex, QEvent
from PySide6.QtGui import QColor, QPainter, QPen
from PySide6.QtWidgets import (
    QCheckBox, QComboBox, QHBoxLayout, QHeaderView, QLineEdit, QPushButton,
    QStyledItemDelegate, QTabWidget, QTableView, QVBoxLayout, QWidget, QToolButton,
)
from application.settings_schema import DAY_LABELS, GROUP_LABELS, FIELDS, TEMPLATE_LABELS, is_daily_key, parse_value, format_value
from ui import copy, tokens
from ui.controls import CollapsibleSection, PageBase, form_layout, label
from ui.chain_model import ChainTableModel
from ui.chain_chart import ChainDistributionChart
from ui.time_dial import TimeDialPopup


class ClockButton(QToolButton):
    def __init__(self, parent=None):
        super().__init__(parent)
        self.setFixedSize(36, 36)

    def paintEvent(self, event):
        super().paintEvent(event)
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        painter.setPen(QPen(QColor(tokens.ACCENT if self.isEnabled() else tokens.SECONDARY), 1.6))
        center = self.rect().center()
        painter.drawEllipse(center, 8, 8)
        painter.drawLine(center.x(), center.y(), center.x(), center.y() - 5)
        painter.drawLine(center.x(), center.y(), center.x() + 4, center.y() + 2)


class ProbabilityDelegate(QStyledItemDelegate):
    def createEditor(self, parent, option, index):
        editor = QLineEdit(parent)
        editor.setAccessibleName(FIELDS[index.data(Qt.ItemDataRole.UserRole)].label)
        editor.setPlaceholderText('0～100，最多两位小数')
        self.current_editor = editor
        self.current_index = QPersistentModelIndex(index)
        editor._chain_baseline = index.model().row_values()
        editor._chain_original = str(index.data(Qt.ItemDataRole.EditRole))
        editor._chain_cancelled = False
        editor.textEdited.connect(lambda raw, m=index.model(), i=QPersistentModelIndex(index): m.preview_raw(i, raw))
        return editor

    def eventFilter(self, editor, event):
        if event.type() == QEvent.Type.KeyPress and event.key() == Qt.Key.Key_Escape:
            if hasattr(editor, '_chain_original'):
                editor._chain_cancelled = True
                index = self.current_index
                if index.isValid():
                    index.model().preview_raw(index, editor._chain_original)
        return super().eventFilter(editor, event)

    def commit_pending(self, table):
        from shiboken6 import isValid
        editor = getattr(self, 'current_editor', None)
        if (editor is not None and isValid(editor) and editor.isVisible() and
                not editor._chain_cancelled and self.current_index.isValid()):
            self.setModelData(editor, table.model(), self.current_index)
            self.closeEditor.emit(editor)

    def setEditorData(self, editor, index):
        editor.setText(str(index.data(Qt.ItemDataRole.EditRole)))
        editor.selectAll()

    def setModelData(self, editor, model, index):
        if not editor._chain_cancelled:
            model.commit_value(index, editor.text(), editor._chain_baseline)


class AdaptiveChainTable(QTableView):
    def resizeEvent(self, event):
        super().resizeEvent(event)
        self.resizeRowsToContents()


class DailyPage(PageBase):
    def __init__(self, session=None, parent=None):
        super().__init__('日常活动', session=session, parent=parent)
        self.included = QCheckBox(copy.EDIT_DAILY, self.body)
        self.included.setObjectName('dailyIncluded')
        self.included.setAccessibleName(copy.EDIT_DAILY)
        self.included.toggled.connect(self._toggle_included)
        self.body_layout.addWidget(self.included)
        mode = QWidget(self.body)
        self.add_field('daily.chain_mode', form_layout(mode))
        self.body_layout.addWidget(mode)
        self.time_buttons = {}
        self._time_popup = None
        self.groups = QTabWidget(self.body)
        self.groups.setObjectName('dailyGroups')
        self.body_layout.addWidget(self.groups)
        timing = QWidget(self.groups)
        timing_layout = QVBoxLayout(timing)
        common = QWidget(timing)
        timing_form = form_layout(common)
        for key in ('morning_minutes', 'leisure_minutes', 'evening_minutes'):
            self._add_time_field('daily.' + key, timing_form)
        for key in ('morning_dispersion_minutes', 'leisure_dispersion_minutes', 'evening_dispersion_minutes'):
            self._add_time_field('daily.' + key, timing_form)
        timing_layout.addWidget(common)
        timing_advanced = CollapsibleSection(parent=timing)
        timing_advanced.toggle.setObjectName('dailyTimingAdvanced')
        timing_advanced_form = form_layout(timing_advanced.content)
        self._add_time_field('daily.new_citizen_cutoff_minutes', timing_advanced_form)
        self._add_time_field('daily.pregen_end_minutes', timing_advanced_form)
        timing_layout.addWidget(timing_advanced)
        self.timing_defaults_button = self.make_defaults_button('timing', timing)
        timing_layout.addWidget(self.timing_defaults_button)
        timing_layout.addStretch()
        self.groups.addTab(timing, copy.DAILY_GROUPS[0])
        generation = QWidget(self.groups)
        generation_layout = QVBoxLayout(generation)
        generation_common = QWidget(generation)
        generation_form = form_layout(generation_common)
        self.add_field('daily.weekday_work', generation_form)
        self.add_field('daily.weekend_work', generation_form)
        generation_layout.addWidget(generation_common)
        generation_advanced = CollapsibleSection(parent=generation)
        generation_advanced.toggle.setObjectName('dailyGenerationAdvanced')
        advanced_form = form_layout(generation_advanced.content)
        self.add_field('daily.leisure_branch_1', advanced_form)
        self.add_field('daily.leisure_branch_2', advanced_form)
        self.add_field('daily.leisure_branch_3', advanced_form)
        self.add_field('daily.second_leisure_roll', advanced_form)
        generation_layout.addWidget(generation_advanced)
        generation_layout.addStretch()
        self.groups.addTab(generation, copy.DAILY_GROUPS[1])
        chains = QWidget(self.groups)
        chains_layout = QVBoxLayout(chains)
        selectors = QHBoxLayout()
        self.day = QComboBox(chains)
        self.day.setAccessibleName('活动组合日型')
        self.group = QComboBox(chains)
        self.group.setAccessibleName('活动组合居民')
        for key, title in DAY_LABELS.items():
            self.day.addItem(title, key)
        for key, title in GROUP_LABELS.items():
            self.group.addItem(title, key)
        selectors.addWidget(self.day, 1)
        selectors.addWidget(self.group, 1)
        chains_layout.addLayout(selectors)
        self.chart = ChainDistributionChart(chains)
        self._chart_signature = None
        chains_layout.addWidget(self.chart)
        self.chain_model = ChainTableModel(session, self)
        self.table = AdaptiveChainTable(chains)
        self.table.setObjectName('chainTable')
        self.table.setAccessibleName('活动组合概率')
        self.table.setModel(self.chain_model)
        self.probability_delegate = ProbabilityDelegate(self.table)
        self.table.setItemDelegateForColumn(1, self.probability_delegate)
        self.table.setWordWrap(True)
        self.table.horizontalHeader().setSectionResizeMode(0, QHeaderView.ResizeMode.Stretch)
        self.table.horizontalHeader().setSectionResizeMode(1, QHeaderView.ResizeMode.Fixed)
        self.table.setColumnWidth(1, 104)
        self.table.verticalHeader().hide()
        self.table.setHorizontalScrollBarPolicy(Qt.ScrollBarPolicy.ScrollBarAlwaysOff)
        self.table.setMinimumHeight(190)
        chains_layout.addWidget(self.table)
        self.total = label('', 'chainTotalLabel')
        self.chain_error = label('', 'chainErrorLabel')
        self.chain_error.setObjectName('errorText')
        chains_layout.addWidget(self.total)
        chains_layout.addWidget(self.chain_error)
        self.load_preset_button = self.make_defaults_button('chains', chains)
        chains_layout.addWidget(self.load_preset_button)
        self.groups.addTab(chains, copy.DAILY_GROUPS[2])
        self.body_layout.addStretch()
        self.day.currentIndexChanged.connect(self._select_group)
        self.group.currentIndexChanged.connect(self._select_group)
        self.chain_model.draftChanged.connect(self._chain_edited)
        self.chart.distributionEdited.connect(self._chart_edited)
        self.chart.selectionChanged.connect(self._chart_selected)
        self.table.selectionModel().currentRowChanged.connect(self._table_selected)
        self.load_session(session)

    def _add_time_field(self, key, form):
        editor = self.add_field(key, form)
        taken = form.takeRow(editor)
        row = QWidget(self)
        layout = QHBoxLayout(row)
        layout.setContentsMargins(0, 0, 0, 0)
        button = ClockButton(row)
        button.setObjectName('clock_' + key)
        button.setAccessibleName(FIELDS[key].label)
        button.clicked.connect(lambda: self._open_time(key))
        self.time_buttons[key] = button
        layout.addWidget(editor, 1)
        layout.addWidget(button)
        form.addRow(taken.labelItem.widget(), row)

    def _open_time(self, key):
        if self.session is None or self._editing_locked or not self.session.daily_included:
            return
        if self._time_popup is not None:
            self._time_popup.reject()
        spec = FIELDS[key]
        try:
            current = parse_value(key, self.session.raw_value(key))
        except ValueError:
            current = self.session.snapshot.values[key]
        minimum, maximum = (0, 1439) if spec.kind == 'clock' else (int(spec.minimum), int(spec.maximum))
        popup = TimeDialPopup(current, minimum, maximum, self)
        popup.layout().insertWidget(0, label(spec.label))
        popup.setAccessibleName(spec.label)
        popup.dial.setAccessibleName(spec.label)
        popup.valueAccepted.connect(lambda value: self._accept_time(key, value))
        popup.finished.connect(popup.deleteLater)
        popup.finished.connect(lambda: setattr(self, '_time_popup', None))
        self._time_popup = popup
        popup.open_at(self.time_buttons[key])

    def _accept_time(self, key, value):
        if not self.defaults_allowed('timing'):
            return
        raw = format_value(key, value)
        self.editors[key].setText(raw)
        self.edit_field(key, raw)

    def hideEvent(self, event):
        if self._time_popup is not None:
            from shiboken6 import isValid
            if isValid(self._time_popup):
                self._time_popup.reject()
        super().hideEvent(event)

    def set_editing_locked(self, locked):
        if locked and self._time_popup is not None:
            from shiboken6 import isValid
            if isValid(self._time_popup):
                self._time_popup.reject()
        super().set_editing_locked(locked)

    def defaults_allowed(self, group):
        allowed = super().defaults_allowed(group) and self.session.daily_included
        return allowed and (group != 'chains' or self.session.current_value('daily.chain_mode') == 'template')

    def _select_group(self, *_):
        self.probability_delegate.commit_pending(self.table)
        self.chain_model.set_group(self.day.currentData(), self.group.currentData())
        self.table.resizeRowsToContents()
        self._refresh_chain()

    def _chart_selected(self, template):
        if template in self.chain_model.templates:
            self.table.setCurrentIndex(self.chain_model.index(self.chain_model.templates.index(template), 1))

    def _table_selected(self, current, previous):
        if current.isValid():
            self.chart.select_key(self.chain_model.templates[current.row()])

    def _chart_edited(self, row):
        if not self.defaults_allowed('chains'):
            return
        model = self.chain_model
        for template, value in row.items():
            key = f'chains.{model.day}.{model.group}.{template}'
            self.session.set_value(key, format_value(key, value))
        model.dataChanged.emit(model.index(0, 1), model.index(model.rowCount() - 1, 1))
        self._refresh_chain()
        self.fieldEdited.emit('chains.' + model.day + '.' + model.group, row)

    def _chain_edited(self, key, raw):
        self._refresh_chain()
        self.fieldEdited.emit(key, raw)

    def _refresh_chain(self):
        self.total.setText(self.chain_model.total_text())
        message = self.chain_model.error_text()
        self.chain_error.setText(message)
        self.chain_error.setVisible(bool(message))
        self.total.setToolTip(self.chain_model.metrics_text())
        keys = self.chain_model.templates
        row = self.chain_model.row_values()
        editable = self.defaults_allowed('chains')
        signature = (id(self.session), self.chain_model.day, self.chain_model.group, keys,
                     tuple(row.items()) if row is not None else None, editable)
        if signature != self._chart_signature:
            self.chart.set_distribution(keys, [TEMPLATE_LABELS[key] for key in keys], row, editable=editable)
            self._chart_signature = signature

    def _toggle_included(self, included: bool):
        if self.session is None:
            return
        if not included and any(is_daily_key(key) for key in self.session.active_dirty_keys):
            from ui.operation_dialogs import resolve_daily_draft
            choice = resolve_daily_draft(self, self.session)
            if choice == 'cancel':
                blocker = QSignalBlocker(self.included)
                self.included.setChecked(True)
                del blocker
                return
            if choice == 'discard':
                self.session.discard_daily_draft()
                self.load_session(self.session)
        self.set_daily_included(included)

    def set_daily_included(self, included: bool) -> None:
        if self.session is None:
            return
        self.session.set_daily_included(included)
        blocker = QSignalBlocker(self.included)
        self.included.setChecked(included)
        del blocker
        self.update_dependencies()
        self.fieldEdited.emit('daily_included', included)

    def load_session(self, session) -> None:
        super().load_session(session)
        if not hasattr(self, 'chain_model'):
            return
        blocker = QSignalBlocker(self.included)
        self.included.setChecked(session.daily_included if session is not None else False)
        self.included.setEnabled(session is not None)
        del blocker
        if self.chain_model.session is not session:
            self.chain_model.load_session(session)
        else:
            self.table.viewport().update()
        self.update_dependencies()
        self._refresh_chain()

    def update_dependencies(self):
        if not hasattr(self, 'chain_model'):
            return
        included = self.session is not None and self.session.daily_included
        locked = self._editing_locked
        self.included.setEnabled(self.session is not None and not locked)
        self.chain_model.editing_locked = locked
        # Navigation stays available while the fields remain read-only/excluded.
        self.groups.setEnabled(True)
        template = self.editors['daily.chain_mode'].currentData() == 'template'
        self.groups.widget(1).setEnabled(included and not template and not locked)
        for index in range(self.groups.count()):
            inactive = index == 1 and (template or not included)
            self.groups.tabBar().setTabTextColor(index, QColor('#9893A4' if inactive else tokens.TEXT))
        for key, widget in self.editors.items():
            enabled = included
            if key in ('daily.weekday_work', 'daily.weekend_work', 'daily.leisure_branch_1',
                       'daily.leisure_branch_2', 'daily.leisure_branch_3', 'daily.second_leisure_roll'):
                enabled = included and not template
            widget.setEnabled(enabled)
        for key, button in self.time_buttons.items():
            button.setEnabled(included and not locked)
        # The model's flags guard edits; these controls also serve read-only browsing.
        self.table.setEnabled(True)
        readonly = not self.defaults_allowed('chains')
        if self.table.property('readOnlyMode') != readonly:
            self.table.setProperty('readOnlyMode', readonly)
            self.table.style().unpolish(self.table)
            self.table.style().polish(self.table)
        self.day.setEnabled(not locked)
        self.group.setEnabled(not locked)
        self.load_preset_button.setEnabled(self.defaults_allowed('chains'))
        self._apply_editing_lock()
        self._refresh_chain()

    def _load_preset(self):
        self.apply_defaults('chains')

    def focus_issue(self, issue) -> bool:
        if issue.key.startswith('chains.'):
            _, day, group, template = issue.key.split('.')
            self.groups.setCurrentIndex(2)
            self.day.setCurrentIndex(self.day.findData(day))
            self.group.setCurrentIndex(self.group.findData(group))
            self.chain_model.set_group(day, group)
            if template in self.chain_model.templates:
                index = self.chain_model.index(self.chain_model.templates.index(template), 1)
                self.table.setCurrentIndex(index)
                self.table.scrollTo(index)
                self.table.setFocus()
                self.chain_error.setText(issue.message)
                self.chain_error.show()
                return True
            return False
        if issue.key not in self.editors:
            return False
        widget = self.editors[issue.key]
        for index in range(self.groups.count()):
            if self.groups.widget(index).isAncestorOf(widget):
                self.groups.setCurrentIndex(index)
                break
        return super().focus_issue(issue)
