"""Approved Modifier visual constants, in Qt logical pixels (never multiply by DPR)."""
from app_paths import RESOURCE_ROOT
ACCENT = '#7C3AED'
ACCENT_HOVER = '#6D28D9'
SELECTED = '#EDE9FE'
BACKGROUND = '#F7F7FB'
SURFACE = '#FFFFFF'
TEXT = '#242332'
SECONDARY = '#6F6B80'
ERROR = '#B42318'
BORDER = '#DCD9E6'
FONT_FAMILY = 'Microsoft YaHei UI'
BODY_SIZE = 14
HELP_SIZE = 12
TITLE_SIZE = 24
SPACING = (4, 8, 12, 16, 20)
CONTROL_HEIGHT = 36
FOCUS_WIDTH = 2
_CHEVRON = (RESOURCE_ROOT / 'src/ui/assets/branding/dropdown-chevron.svg').as_posix()
_CHECKMARK = (RESOURCE_ROOT / 'src/ui/assets/branding/checkmark.svg').as_posix()

# Kept deliberately small. Native layouts manage geometry and scrolling.
STYLESHEET = f'''
QWidget {{ color: {TEXT}; font-family: "{FONT_FAMILY}"; font-size: {BODY_SIZE}px; }}
QMainWindow, QWidget#windowBody {{ background: {BACKGROUND}; }}
QFrame#card {{ background: {SURFACE}; border: 1px solid {BORDER}; border-radius: 8px; }}
QLabel#pageTitle {{ font-size: {TITLE_SIZE}px; font-weight: 600; }}
QLabel#helpText {{ font-size: {HELP_SIZE}px; color: {SECONDARY}; }}
QLabel#errorText {{ color: {ERROR}; }}
QLabel {{ selection-background-color: {ACCENT}; selection-color: white; }}
QMenu {{ color: {TEXT}; background: {SURFACE}; border: 1px solid {BORDER}; padding: 4px; }}
QMenu::item {{ padding: 6px 18px; }}
QMenu::item:selected {{ color: {ACCENT}; background: {SELECTED}; }}
QMenu::item:disabled {{ color: #9893A4; }}
QPushButton {{ background: {SURFACE}; border: 1px solid {BORDER}; border-radius: 6px; padding: 6px 12px; min-height: 22px; }}
QPushButton:hover {{ border-color: {ACCENT}; }}
QPushButton:focus, QLineEdit:focus, QComboBox:focus, QTableView:focus {{ border: {FOCUS_WIDTH}px solid {ACCENT}; }}
QPushButton#primaryButton, QPushButton[class="primaryButton"] {{ color: white; background: {ACCENT}; border-color: {ACCENT}; }}
QPushButton#primaryButton:hover, QPushButton[class="primaryButton"]:hover {{ background: {ACCENT_HOVER}; }}
QPushButton:disabled {{ color: {SECONDARY}; background: {BACKGROUND}; border-color: {BORDER}; }}
QToolButton {{ color: {TEXT}; background: {SURFACE}; border: 1px solid {BORDER}; border-radius: 6px; padding: 4px 8px; }}
QToolButton:hover, QToolButton:focus {{ border-color: {ACCENT}; }}
QToolButton:checked {{ color: {ACCENT}; background: {SELECTED}; border-color: {ACCENT}; }}
QToolButton:disabled {{ color: {SECONDARY}; background: {BACKGROUND}; border-color: {BORDER}; }}
QLineEdit, QComboBox {{ color: {TEXT}; background: {SURFACE}; border: 1px solid {BORDER}; border-radius: 6px; padding: 6px; min-height: 22px; selection-background-color: {ACCENT}; selection-color: white; }}
QComboBox {{ padding-right: 30px; }}
QComboBox::drop-down {{ subcontrol-origin: padding; subcontrol-position: top right; width: 28px; border: none; background: transparent; }}
QComboBox::down-arrow {{ image: url("{_CHEVRON}"); width: 12px; height: 8px; }}
QComboBox QAbstractItemView {{ color: {TEXT}; background: {SURFACE}; border: 1px solid {BORDER}; outline: none; selection-background-color: {SELECTED}; selection-color: {ACCENT}; }}
QComboBox QAbstractItemView::item {{ min-height: 28px; padding: 2px 8px; }}
QComboBox QAbstractItemView::item:selected {{ color: {ACCENT}; background: {SELECTED}; }}
QLineEdit:disabled, QComboBox:disabled {{ color: #9893A4; background: #F0EFF4; }}
QLabel:disabled, QCheckBox:disabled {{ color: #9893A4; }}
QCheckBox {{ spacing: 8px; }}
QCheckBox::indicator {{ width: 18px; height: 18px; background: {SURFACE}; border: 1px solid {BORDER}; border-radius: 4px; }}
QCheckBox::indicator:hover, QCheckBox::indicator:focus {{ border-color: {ACCENT}; }}
QCheckBox::indicator:checked {{ image: url("{_CHECKMARK}"); background: {ACCENT}; border-color: {ACCENT}; }}
QCheckBox::indicator:disabled {{ background: #F0EFF4; border-color: {BORDER}; }}
QCheckBox::indicator:checked:disabled {{ background: #B7B2C5; border-color: #B7B2C5; }}
QLineEdit[invalid="true"] {{ border: {FOCUS_WIDTH}px solid {ERROR}; }}
QListWidget {{ background: transparent; border: none; outline: none; }}
QListWidget::item {{ padding: 10px 12px; margin: 2px; border-radius: 6px; }}
QListWidget::item:selected {{ color: {ACCENT}; background: {SELECTED}; }}
QTabWidget::pane {{ border: none; }}
QTabBar::tab {{ background: transparent; border-bottom: 2px solid transparent; padding: 8px 12px; }}
QTabBar::tab:selected {{ background: {SELECTED}; border-bottom-color: {ACCENT}; }}
QTabBar::tab:hover {{ background: {SELECTED}; }}
QTabBar::tab:disabled {{ color: #9893A4; }}
QTableView {{ background: {SURFACE}; border: 1px solid {BORDER}; gridline-color: {BORDER}; selection-background-color: {SELECTED}; selection-color: {TEXT}; }}
QTableView::item:selected {{ color: {TEXT}; background: {SELECTED}; }}
QTableView[readOnlyMode="true"] {{ color: {SECONDARY}; background: {BACKGROUND}; }}
QTableView[readOnlyMode="true"]::item {{ color: {SECONDARY}; background: {BACKGROUND}; }}
QTableView[readOnlyMode="true"]::item:selected {{ color: {SECONDARY}; background: #E7E5ED; }}
'''
