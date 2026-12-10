"""Twenty-four known travel preferences with native layouts and raw input."""
from PySide6.QtWidgets import QFrame, QGridLayout, QLineEdit, QSizePolicy
from application.settings_schema import GROUP_LABELS, WEIGHT_LABELS, FIELDS
from ui.controls import PageBase, label


class PreferencesPage(PageBase):
    def __init__(self, session=None, parent=None):
        super().__init__('出行偏好', session=session, parent=parent)
        card = QFrame(self.body)
        card.setObjectName('card')
        grid = QGridLayout(card)
        grid.setContentsMargins(16, 16, 16, 16)
        grid.setHorizontalSpacing(8)
        grid.setVerticalSpacing(12)
        grid.addWidget(label('居民'), 0, 0)
        for column, (field, title) in enumerate(WEIGHT_LABELS.items(), 1):
            heading = label(title + '\n0～100', 'helpText')
            heading.setMinimumWidth(0)
            grid.addWidget(heading, 0, column)
            grid.setColumnStretch(column, 1)
        for row, (group, title) in enumerate(GROUP_LABELS.items(), 1):
            grid.addWidget(label(title), row, 0)
            for column, field in enumerate(WEIGHT_LABELS, 1):
                key = f'weights.{field}.{group}'
                edit = QLineEdit(card)
                edit.setObjectName(key)
                edit.setAccessibleName(FIELDS[key].label)
                edit.setMinimumWidth(44)
                edit.setSizePolicy(QSizePolicy.Policy.Ignored, QSizePolicy.Policy.Preferred)
                edit.setPlaceholderText('0～100')
                edit.textEdited.connect(lambda raw, k=key: self.edit_field(k, raw))
                self.editors[key] = edit
                grid.addWidget(edit, row, column)
        self.body_layout.addWidget(card)
        self.defaults_button = self.make_defaults_button('preferences')
        self.body_layout.addWidget(self.defaults_button)
        self.body_layout.addStretch()
        self.load_session(session)
