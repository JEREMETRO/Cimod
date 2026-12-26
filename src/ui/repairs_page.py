"""Repair checkboxes edit the shared draft; the window saves all changes."""
from PySide6.QtCore import QUrl
from PySide6.QtGui import QDesktopServices
from PySide6.QtWidgets import QCheckBox, QFileDialog, QFrame, QHBoxLayout, QPushButton, QVBoxLayout, QWidget
from application.autosave_context import read_autosave_context
from application.game_diagnostics import read_diagnostics_directory
from application.settings_schema import FIELDS
from ui import copy
from ui.controls import PageBase, form_layout, label


class RepairsPage(PageBase):
    def __init__(self, session=None, parent=None):
        super().__init__('游戏修复', session=session, parent=parent)
        self._context = read_autosave_context()
        simulation_card = QFrame(self.body)
        simulation_card.setObjectName('simulationOptimizationCard')
        simulation_layout = QVBoxLayout(simulation_card)
        simulation_layout.setContentsMargins(16, 16, 16, 16)
        simulation_layout.setSpacing(8)
        for key in ('simulation.enabled', 'simulation.x64_enabled'):
            checkbox = QCheckBox(FIELDS[key].label, simulation_card)
            checkbox.setObjectName(key)
            checkbox.setAccessibleName(FIELDS[key].label)
            checkbox.toggled.connect(lambda value, k=key: self.edit_field(k, value))
            self.editors[key] = checkbox
            if key == 'simulation.x64_enabled':
                child_row = QWidget(simulation_card)
                child_layout = QHBoxLayout(child_row)
                child_layout.setContentsMargins(24, 0, 0, 0)
                child_layout.addWidget(checkbox)
                simulation_layout.addWidget(child_row)
            else:
                simulation_layout.addWidget(checkbox)
        self.body_layout.addWidget(simulation_card)
        for key, content in copy.FIXES.items():
            card = QFrame(self.body)
            card.setObjectName('card')
            layout = QVBoxLayout(card)
            layout.setContentsMargins(16, 16, 16, 16)
            layout.setSpacing(8)
            checkbox = QCheckBox(content['title'], card)
            path = 'fixes.' + key
            checkbox.setObjectName(path)
            checkbox.setAccessibleName(content['title'])
            checkbox.toggled.connect(lambda value, k=path: self.edit_field(k, value))
            self.editors[path] = checkbox
            layout.addWidget(checkbox)
            if content.get('description'):
                layout.addWidget(label(content['description'], 'helpText'))
            if key == 'multiplayer_sync':
                self.diagnostics_button = QPushButton('打开诊断日志文件夹', card)
                self.diagnostics_button.setObjectName('open_sync_diagnostics')
                self.diagnostics_button.clicked.connect(self._open_diagnostics)
                layout.addWidget(self.diagnostics_button)
            self.body_layout.addWidget(card)
        self._checkbox_card('hidpi.enabled', copy.HIDPI_FIX['title'])
        pov = self._checkbox_card('fixes.pov_camera', FIELDS['fixes.pov_camera'].label)
        pov.addWidget(label(copy.POV_DESCRIPTION, 'helpText'))
        self.editors['fixes.pov_camera'].setAccessibleDescription(copy.POV_DESCRIPTION)
        quick_layout = self._autosave_card('autosave.quicksave_enabled')
        quick_form = QWidget(self.body)
        interval_form = form_layout(quick_form)
        interval = self.add_field('autosave.interval_minutes', interval_form)
        interval_form.labelForField(interval).setWordWrap(False)
        quick_layout.addWidget(quick_form)
        daily_layout = self._autosave_card('autosave.daily_enabled')
        daily_form = QWidget(self.body)
        form = form_layout(daily_form)
        city = self.add_field('autosave.city_name', form)
        form.removeWidget(city)
        city_row = QWidget(daily_form)
        city_layout = QHBoxLayout(city_row)
        city_layout.setContentsMargins(0, 0, 0, 0)
        city_layout.setSpacing(8)
        self.auto_city = QCheckBox(FIELDS['autosave.auto_city'].label, city_row)
        self.auto_city.setObjectName('autosave.auto_city')
        self.auto_city.setAccessibleName(FIELDS['autosave.auto_city'].label)
        self.auto_city.toggled.connect(self._set_city_mode)
        self.editors['autosave.auto_city'] = self.auto_city
        city_layout.addWidget(self.auto_city)
        city_layout.addWidget(city, 1)
        form.setWidget(form.rowCount() - 1, form.ItemRole.FieldRole, city_row)
        path = self.add_field('autosave.daily_directory', form)
        form.removeWidget(path)
        path_row = QWidget(daily_form)
        row_layout = QHBoxLayout(path_row)
        row_layout.setContentsMargins(0, 0, 0, 0)
        row_layout.setSpacing(8)
        row_layout.addWidget(path, 1)
        self.browse_directory = QPushButton('选择文件夹…', path_row)
        self.browse_directory.setObjectName('browse_autosave_directory')
        self.browse_directory.clicked.connect(self._select_directory)
        row_layout.addWidget(self.browse_directory)
        form.setWidget(form.rowCount() - 1, form.ItemRole.FieldRole, path_row)
        daily_layout.addWidget(daily_form)
        self.body_layout.addStretch()
        self.load_session(session)

    def _refresh_diagnostics(self):
        directory = read_diagnostics_directory()
        self.diagnostics_button.setEnabled(directory is not None)
        self.diagnostics_button.setToolTip('' if directory is not None else copy.NO_SYNC_DIAGNOSTICS)
        return directory

    def _open_diagnostics(self):
        directory = self._refresh_diagnostics()
        if directory is not None:
            QDesktopServices.openUrl(QUrl.fromLocalFile(str(directory)))

    def showEvent(self, event):
        self._refresh_diagnostics()
        super().showEvent(event)

    def _autosave_card(self, key):
        return self._checkbox_card(key, FIELDS[key].label)

    def _checkbox_card(self, key, title):
        card = QFrame(self.body)
        card.setObjectName('card')
        layout = QVBoxLayout(card)
        layout.setContentsMargins(16, 16, 16, 16)
        layout.setSpacing(8)
        checkbox = QCheckBox(title, card)
        checkbox.setObjectName(key)
        checkbox.setAccessibleName(title)
        checkbox.toggled.connect(lambda value, k=key: self.edit_field(k, value))
        self.editors[key] = checkbox
        layout.addWidget(checkbox)
        self.body_layout.addWidget(card)
        return layout

    def load_session(self, session):
        if session is not None and session is not self.session:
            self._context = read_autosave_context()
        super().load_session(session)
        self._refresh_diagnostics()
        if session is None:
            return
        self._show_city_name()
        for key, default in (('autosave.daily_directory', self._context.directory),):
            if key not in session.raw_values and session.snapshot.values.get(key) == '':
                self.editors[key].setText(default)

    def _show_city_name(self):
        key = 'autosave.city_name'
        value = self._context.city_name if self.auto_city.isChecked() else self.session.raw_value(key)
        self.editors[key].setText(str(value))

    def _set_city_mode(self, automatic):
        if self.session is None or self._editing_locked:
            return
        key = 'autosave.city_name'
        if not automatic and key not in self.session.raw_values and not self.session.snapshot.values.get(key):
            self.session.set_value(key, self._context.city_name)
        self.edit_field('autosave.auto_city', automatic)
        self._show_city_name()

    def _select_directory(self):
        if self.session is None or self._editing_locked:
            return
        key = 'autosave.daily_directory'
        selected = QFileDialog.getExistingDirectory(self, FIELDS[key].label, self.editors[key].text())
        if selected:
            self.editors[key].setText(selected)
            self.edit_field(key, selected)

    def set_operation_busy(self, busy: bool) -> None:
        self.update_dependencies()

    def update_dependencies(self):
        snapshot = self.session.snapshot if self.session is not None else None
        for path, checkbox in self.editors.items():
            if not isinstance(checkbox, QCheckBox):
                continue
            known = snapshot is not None and type(snapshot.values.get(path)) is bool
            checkbox.setEnabled(known and not self._editing_locked)
            checkbox.setToolTip('' if known or path.startswith('autosave.') else copy.UNKNOWN_FIX)
        for switch, keys in (('autosave.quicksave_enabled', ('autosave.interval_minutes',)),
                             ('autosave.daily_enabled', ('autosave.auto_city', 'autosave.city_name', 'autosave.daily_directory'))):
            enabled = self.editors[switch].isEnabled() and self.editors[switch].isChecked()
            for key in keys:
                self.editors[key].setEnabled(enabled)
        main = self.editors['simulation.enabled']
        child = self.editors['simulation.x64_enabled']
        child.setEnabled(child.isEnabled() and main.isEnabled() and main.isChecked())
        if self.auto_city.isChecked():
            self.editors['autosave.city_name'].setEnabled(False)
        self.browse_directory.setEnabled(self.editors['autosave.daily_directory'].isEnabled())
