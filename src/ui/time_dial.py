"""Native two-ring minute editor. Acceptance changes a field draft, never files."""
from __future__ import annotations

import math

from PySide6.QtCore import QPoint, QPointF, QRectF, QSize, Qt, Signal
from PySide6.QtGui import QColor, QFont, QPainter, QPen
from PySide6.QtWidgets import (
    QApplication, QDialog, QDialogButtonBox, QLabel, QVBoxLayout, QWidget,
)

from ui import tokens


class TimeDial(QWidget):
    """Outer 24-hour and inner 60-minute tracks, in Qt logical coordinates.

    Left/Right select hours/minutes. Up/Down change the selected component;
    Home/End choose the field bounds. Pointer drags keep their starting track.
    """

    valueChanged = Signal(int)

    def __init__(self, initial_minutes: int, minimum: int = 0, maximum: int = 1439,
                 parent: QWidget | None = None):
        super().__init__(parent)
        if not 0 <= minimum <= maximum <= 1439:
            raise ValueError('TimeDial bounds must be within 0..1439')
        self.minimum = minimum
        self.maximum = maximum
        self._value = max(minimum, min(maximum, int(initial_minutes)))
        self._active = 'hour'
        self._dragging = False
        self.setObjectName('timeDial')
        self.setFocusPolicy(Qt.FocusPolicy.StrongFocus)
        self.setMinimumSize(300, 300)
        self.readout = QLabel(self)
        self.readout.setObjectName('timeDialReadout')
        self.readout.setAlignment(Qt.AlignmentFlag.AlignCenter)
        self.readout.setAttribute(Qt.WidgetAttribute.WA_TransparentForMouseEvents)
        font = QFont(self.font())
        font.setPixelSize(22)
        font.setWeight(QFont.Weight.DemiBold)
        self.readout.setFont(font)
        self._update_readout()

    def sizeHint(self) -> QSize:
        return QSize(320, 320)

    def value(self) -> int:
        return self._value

    def timeText(self) -> str:
        return f'{self._value // 60:02d}:{self._value % 60:02d}'

    def setValue(self, value: int) -> None:
        value = max(self.minimum, min(self.maximum, int(value)))
        if value == self._value:
            return
        self._value = value
        self._update_readout()
        self.update()
        self.valueChanged.emit(value)

    def _update_readout(self) -> None:
        text = self.timeText()
        self.readout.setText(text)
        self.setAccessibleDescription(text)

    def resizeEvent(self, event) -> None:
        super().resizeEvent(event)
        self.readout.setGeometry(self.width() // 2 - 49, self.height() // 2 - 20, 98, 40)

    def _geometry(self):
        return QPointF(self.width() / 2, self.height() / 2), min(self.width(), self.height()) / 2

    @staticmethod
    def _point(center: QPointF, radius: float, value: int, count: int) -> QPointF:
        angle = value * math.tau / count - math.pi / 2
        return center + QPointF(math.cos(angle) * radius, math.sin(angle) * radius)

    def paintEvent(self, event) -> None:
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        center, radius = self._geometry()
        painter.fillRect(self.rect(), QColor(tokens.SURFACE))
        font = QFont(self.font())
        font.setPixelSize(12)
        painter.setFont(font)
        hour, minute = divmod(self._value, 60)
        for ring, count, selected, scale, label_scale in (
            ('hour', 24, hour, .74, .90), ('minute', 60, minute, .51, .39),
        ):
            track_radius = radius * scale
            painter.setPen(QPen(QColor(tokens.BORDER), 1))
            painter.setBrush(Qt.BrushStyle.NoBrush)
            painter.drawEllipse(center, track_radius, track_radius)
            for value in range(count):
                major = ring == 'hour' or value % 5 == 0
                available = (self.minimum <= value * 60 + minute <= self.maximum
                             if ring == 'hour' else self.minimum <= hour * 60 + value <= self.maximum)
                color = tokens.SECONDARY if available else tokens.BORDER
                painter.setPen(QPen(QColor(color), 1))
                point = self._point(center, track_radius, value, count)
                inner = self._point(center, track_radius - (5 if major else 3), value, count)
                painter.drawLine(inner, point)
                if major:
                    label_point = self._point(center, radius * label_scale, value, count)
                    painter.drawText(QRectF(label_point.x() - 12, label_point.y() - 10, 24, 20),
                                     Qt.AlignmentFlag.AlignCenter, f'{value:02d}')
            point = self._point(center, track_radius, selected, count)
            active = ring == self._active
            painter.setPen(QPen(QColor(tokens.ACCENT), 2 if active else 1))
            painter.setBrush(QColor(tokens.ACCENT if active else tokens.SELECTED))
            painter.drawEllipse(point, 7 if active else 5, 7 if active else 5)
        if self.hasFocus():
            # A compact focus mark also identifies the keyboard-selected component.
            x = center.x() - 35 if self._active == 'hour' else center.x() + 8
            painter.setPen(QPen(QColor(tokens.ACCENT), tokens.FOCUS_WIDTH))
            painter.drawLine(QPointF(x, center.y() + 20), QPointF(x + 27, center.y() + 20))

    def _set_from_position(self, position: QPointF) -> None:
        center, _ = self._geometry()
        dx, dy = position.x() - center.x(), position.y() - center.y()
        # The exact center carries no angle; retain the latest draft when crossing it.
        if math.hypot(dx, dy) < 10:
            return
        angle = (math.atan2(dy, dx) + math.pi / 2) % math.tau
        count = 24 if self._active == 'hour' else 60
        component = int(math.floor(angle / math.tau * count + .5)) % count
        hour, minute = divmod(self._value, 60)
        self.setValue(component * 60 + minute if self._active == 'hour' else hour * 60 + component)

    def mousePressEvent(self, event) -> None:
        if event.button() != Qt.MouseButton.LeftButton:
            super().mousePressEvent(event)
            return
        center, radius = self._geometry()
        distance = math.hypot(event.position().x() - center.x(), event.position().y() - center.y())
        if radius * .29 <= distance <= radius * .99:
            self._active = 'hour' if distance > radius * .625 else 'minute'
            self._dragging = True
            self.setFocus(Qt.FocusReason.MouseFocusReason)
            self._set_from_position(event.position())
            self.update()
            event.accept()
        else:
            super().mousePressEvent(event)

    def mouseMoveEvent(self, event) -> None:
        if self._dragging:
            self._set_from_position(event.position())
            event.accept()
        else:
            super().mouseMoveEvent(event)

    def mouseReleaseEvent(self, event) -> None:
        if event.button() == Qt.MouseButton.LeftButton and self._dragging:
            self._set_from_position(event.position())
            self._dragging = False
            event.accept()
        else:
            super().mouseReleaseEvent(event)

    def keyPressEvent(self, event) -> None:
        key = event.key()
        if key in (Qt.Key.Key_Left, Qt.Key.Key_Right):
            self._active = 'hour' if key == Qt.Key.Key_Left else 'minute'
            self.update()
        elif key in (Qt.Key.Key_Up, Qt.Key.Key_Down):
            step = 60 if self._active == 'hour' else 1
            self.setValue(self._value + (step if key == Qt.Key.Key_Up else -step))
        elif key == Qt.Key.Key_Home:
            self.setValue(self.minimum)
        elif key == Qt.Key.Key_End:
            self.setValue(self.maximum)
        else:
            super().keyPressEvent(event)
            return
        event.accept()

    def focusInEvent(self, event) -> None:
        super().focusInEvent(event)
        self.update()

    def focusOutEvent(self, event) -> None:
        super().focusOutEvent(event)
        self._dragging = False
        self.update()


class TimeDialPopup(QDialog):
    """An anchored, nonblocking popup that commits only through explicit acceptance."""

    valueAccepted = Signal(int)

    def __init__(self, initial_minutes: int, minimum: int = 0, maximum: int = 1439,
                 parent: QWidget | None = None):
        super().__init__(parent, Qt.WindowType.Popup)
        self.setObjectName('timeDialPopup')
        self._committed = False
        root = QVBoxLayout(self)
        root.setContentsMargins(12, 12, 12, 12)
        root.setSpacing(8)
        self.dial = TimeDial(initial_minutes, minimum, maximum, self)
        root.addWidget(self.dial)
        self.buttons = QDialogButtonBox(QDialogButtonBox.StandardButton.Ok |
                                       QDialogButtonBox.StandardButton.Cancel, parent=self)
        for standard, text in ((QDialogButtonBox.StandardButton.Ok, '确定'),
                               (QDialogButtonBox.StandardButton.Cancel, '取消')):
            self.buttons.button(standard).setText(text)
        self.buttons.accepted.connect(self.accept)
        self.buttons.rejected.connect(self.reject)
        root.addWidget(self.buttons)
        self.setFocusProxy(self.dial)

    def value(self) -> int:
        return self.dial.value()

    def showEvent(self, event) -> None:
        self._committed = False
        super().showEvent(event)

    def accept(self) -> None:
        if not self._committed:
            self._committed = True
            self.valueAccepted.emit(self.value())
        super().accept()

    def keyPressEvent(self, event) -> None:
        if event.key() in (Qt.Key.Key_Return, Qt.Key.Key_Enter):
            self.accept()
            event.accept()
        else:
            super().keyPressEvent(event)

    def open_at(self, anchor: QWidget) -> None:
        self.adjustSize()
        # Realize native frame geometry before choosing screen-relative placement.
        self.winId()
        screen = anchor.screen() or QApplication.primaryScreen()
        available = screen.availableGeometry()
        below = anchor.mapToGlobal(QPoint(0, anchor.height()))
        above = anchor.mapToGlobal(QPoint(0, 0))
        x = max(available.left(), min(below.x(), available.right() - self.width() + 1))
        y = below.y()
        if y + self.height() > available.bottom() + 1:
            y = above.y() - self.height()
        y = max(available.top(), min(y, available.bottom() - self.height() + 1))
        self.move(x, y)
        self.show()
        self.dial.setFocus(Qt.FocusReason.PopupFocusReason)
