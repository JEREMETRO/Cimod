"""Small native Qt controls. Presenters own raw drafts, never file writes."""
from __future__ import annotations
from PySide6.QtCore import Qt, Signal, QSignalBlocker
from PySide6.QtWidgets import (
    QCheckBox, QComboBox, QFormLayout, QFrame, QHBoxLayout, QLabel, QLineEdit,
    QScrollArea, QToolButton, QVBoxLayout, QWidget, QPushButton,
)
from application.editor_session import EditorSession
from application.settings_schema import FIELDS, ValidationIssue, parse_value, format_value
from ui import copy


def label(text: str, name: str = '', parent: QWidget | None = None) -> QLabel:
    widget = QLabel(text, parent)
    widget.setTextFormat(Qt.TextFormat.PlainText)
    widget.setWordWrap(True)
    if name:
        widget.setObjectName(name)
    widget.setTextInteractionFlags(Qt.TextInteractionFlag.TextSelectableByMouse)
    return widget


def form_layout(parent: QWidget) -> QFormLayout:
    form = QFormLayout(parent)
    form.setFieldGrowthPolicy(QFormLayout.FieldGrowthPolicy.AllNonFixedFieldsGrow)
    form.setRowWrapPolicy(QFormLayout.RowWrapPolicy.WrapLongRows)
    form.setHorizontalSpacing(16)
    form.setVerticalSpacing(12)
    return form


class CollapsibleSection(QWidget):
    def __init__(self, title: str = '高级设置', parent: QWidget | None = None):
        super().__init__(parent)
        layout = QVBoxLayout(self)
        layout.setContentsMargins(0, 0, 0, 0)
        self.toggle = QToolButton(self)
        self.toggle.setText(title)
        self.toggle.setAccessibleName(title)
        self.toggle.setCheckable(True)
        self.toggle.setToolButtonStyle(Qt.ToolButtonStyle.ToolButtonTextBesideIcon)
        self.toggle.setArrowType(Qt.ArrowType.RightArrow)
        self.content = QWidget(self)
        self.content.hide()
        layout.addWidget(self.toggle)
        layout.addWidget(self.content)
        self.toggle.toggled.connect(self.set_expanded)

    def set_expanded(self, expanded: bool = True) -> None:
        blocker = QSignalBlocker(self.toggle)
        self.toggle.setChecked(expanded)
        del blocker
        self.toggle.setArrowType(Qt.ArrowType.DownArrow if expanded else Qt.ArrowType.RightArrow)
        self.content.setVisible(expanded)


class PageBase(QWidget):
    fieldEdited = Signal(str, object)

    def __init__(self, title: str, description: str = '', session: EditorSession | None = None,
                 parent: QWidget | None = None):
        super().__init__(parent)
        self.session = session
        self._editing_locked = False
        self.editors: dict[str, QWidget] = {}
        self._default_buttons = {}
        self._root = QVBoxLayout(self)
        self._root.setContentsMargins(20, 16, 20, 12)
        self._root.setSpacing(12)
        self._root.addWidget(label(title, 'pageTitle'))
        if description:
            self._root.addWidget(label(description, 'helpText'))
        self.error_label = label('', 'errorText')
        self.error_label.hide()
        self._root.addWidget(self.error_label)
        self.scroll = QScrollArea(self)
        self.scroll.setWidgetResizable(True)
        self.scroll.setFrameShape(QFrame.Shape.NoFrame)
        self.body = QWidget(self.scroll)
        self.body_layout = QVBoxLayout(self.body)
        self.body_layout.setContentsMargins(0, 0, 4, 4)
        self.body_layout.setSpacing(16)
        self.scroll.setWidget(self.body)
        # setWidget enables autofill; let both layers show the parent surface.
        self.body.setAutoFillBackground(False)
        self.scroll.viewport().setAutoFillBackground(False)
        self._root.addWidget(self.scroll, 1)

    def add_field(self, key: str, form: QFormLayout, help_text: str = '', *, indent=0) -> QWidget:
        spec = FIELDS[key]
        field_label = None
        if spec.kind == 'boolean':
            widget = QCheckBox(spec.label)
            if indent:
                row = QHBoxLayout()
                row.setContentsMargins(indent, 0, 0, 0)
                row.addWidget(widget)
                form.addRow(row)
            else:
                form.addRow(widget)
            widget.toggled.connect(lambda value, k=key: self.edit_field(k, value))
        elif spec.kind == 'choice':
            widget = QComboBox()
            for choice in spec.choices:
                widget.addItem('游戏原有分支' if choice == 'original' else '自定义活动组合', choice)
            field_label = label(spec.label)
            form.addRow(field_label, widget)
            widget.currentIndexChanged.connect(lambda index, k=key, w=widget: self.edit_field(k, w.itemData(index)))
        else:
            widget = QLineEdit()
            widget.setAccessibleName(spec.label)
            if spec.kind not in ('city_name', 'directory'):
                widget.setPlaceholderText('07:30' if spec.kind == 'clock' else f'{spec.minimum}～{spec.maximum}')
            field_label = label(spec.label)
            form.addRow(field_label, widget)
            widget.textEdited.connect(lambda value, k=key: self.edit_field(k, value))
        widget.setObjectName(key)
        widget.setAccessibleName(spec.label)
        self.editors[key] = widget
        if help_text:
            widget.setToolTip(help_text)
            if field_label is not None:
                field_label.setToolTip(help_text)
        return widget

    def edit_field(self, key: str, raw: str | bool) -> None:
        if self.session is None or self._editing_locked:
            return
        self.session.set_value(key, raw)
        widget = self.editors.get(key)
        try:
            parse_value(key, raw)
        except ValueError as exc:
            if widget is not None:
                widget.setProperty('invalid', True)
            self.error_label.setText(f'{FIELDS[key].label}：{exc}')
            self.error_label.show()
        else:
            if widget is not None:
                widget.setProperty('invalid', False)
            self.error_label.hide()
        if widget is not None:
            widget.style().unpolish(widget)
            widget.style().polish(widget)
        self.update_dependencies()
        self._apply_editing_lock()
        self.fieldEdited.emit(key, raw)

    def make_defaults_button(self, group: str, parent=None) -> QPushButton:
        button = QPushButton('载入默认', parent or self.body)
        button.setObjectName('defaults_' + group)
        button.clicked.connect(lambda: self.apply_defaults(group))
        self._default_buttons[group] = button
        return button

    def defaults_allowed(self, group: str) -> bool:
        return self.session is not None and not self._editing_locked

    def apply_defaults(self, group: str) -> None:
        if not self.defaults_allowed(group):
            return
        from application.default_profile import DEFAULT_GROUPS
        for key, value in DEFAULT_GROUPS[group].items():
            self.session.set_value(key, format_value(key, value))
        self.load_session(self.session)
        self.fieldEdited.emit('defaults.' + group, group)

    def load_session(self, session: EditorSession | None) -> None:
        self.session = session
        for key, widget in self.editors.items():
            blocker = QSignalBlocker(widget)
            raw = session.raw_value(key) if session is not None else ''
            if isinstance(widget, QLineEdit):
                widget.setText(str(raw))
            elif isinstance(widget, QCheckBox):
                widget.setChecked(raw is True)
            elif isinstance(widget, QComboBox):
                widget.setCurrentIndex(max(0, widget.findData(raw)))
            widget.setEnabled(session is not None)
            was_invalid = widget.property('invalid') is True
            widget.setProperty('invalid', False)
            if was_invalid:
                widget.style().unpolish(widget)
                widget.style().polish(widget)
            del blocker
        self.error_label.hide()
        self.update_dependencies()
        self._apply_editing_lock()

    def set_editing_locked(self, locked: bool) -> None:
        self._editing_locked = locked
        for widget in self.editors.values():
            widget.setEnabled(self.session is not None)
        self.update_dependencies()
        self._apply_editing_lock()

    def _apply_editing_lock(self) -> None:
        for group, button in self._default_buttons.items():
            button.setEnabled(self.defaults_allowed(group))
        for widget in self.editors.values():
            if isinstance(widget, QLineEdit):
                widget.setReadOnly(self._editing_locked)
            elif self._editing_locked:
                widget.setEnabled(False)

    def update_dependencies(self) -> None:
        pass

    def focus_issue(self, issue: ValidationIssue) -> bool:
        widget = self.editors.get(issue.key)
        if widget is None:
            return False
        ancestor = widget.parentWidget()
        while ancestor is not None and ancestor is not self:
            if isinstance(ancestor, CollapsibleSection):
                ancestor.set_expanded(True)
            ancestor = ancestor.parentWidget()
        widget.setProperty('invalid', True)
        widget.style().unpolish(widget)
        widget.style().polish(widget)
        self.error_label.setText(issue.message)
        self.error_label.show()
        self.scroll.ensureWidgetVisible(widget)
        widget.setFocus(Qt.FocusReason.OtherFocusReason)
        return True
