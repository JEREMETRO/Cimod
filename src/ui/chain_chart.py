"""One group's integer shares, with transactional native Qt drag previews."""
from __future__ import annotations

from collections.abc import Iterable, Mapping, Sequence

from PySide6.QtCore import QEvent, QPointF, QRectF, QSize, Qt, Signal
from PySide6.QtGui import QColor, QPainter, QPen
from PySide6.QtWidgets import QSizePolicy, QWidget

from ui import tokens


def redistribute(values: Mapping[str, int], selected_key: str, target: int,
                 allowed: Iterable[str] | None = None) -> dict[str, int]:
    """Set one share and split its delta equally, saturating donors at zero.

    Input order breaks integer ties, making the same edit reproducible. Excluded
    combinations must already be zero; malformed drafts are never normalized.
    """
    result = dict(values)
    permitted = set(result if allowed is None else allowed)
    if (not result or any(type(value) is not int or not 0 <= value <= 10000
                          for value in result.values()) or sum(result.values()) != 10000):
        raise ValueError('Distribution must contain integer shares totaling 10000')
    if not permitted <= result.keys() or any(value for key, value in result.items() if key not in permitted):
        raise ValueError('Excluded combinations must be zero')
    if selected_key not in permitted or selected_key not in result:
        raise ValueError('Selected combination is not editable')
    if type(target) is not int:
        raise ValueError('Target must be integer basis points')
    peers = [key for key in result if key in permitted and key != selected_key]
    if not peers:
        return result
    target = max(0, min(10000, target))
    delta = target - result[selected_key]
    result[selected_key] = target
    if delta <= 0:
        quotient, remainder = divmod(-delta, len(peers))
        for index, key in enumerate(peers):
            result[key] += quotient + (index < remainder)
        return result
    remaining = delta
    donors = [key for key in peers if result[key]]
    while remaining:
        quotient, remainder = divmod(remaining, len(donors))
        removed = 0
        for index, key in enumerate(donors):
            take = min(result[key], quotient + (index < remainder))
            result[key] -= take
            removed += take
        remaining -= removed
        donors = [key for key in donors if result[key]]
    return result


class ChainDistributionChart(QWidget):
    """Stacked shares plus a selected-share rail; one release is one edit.

    Both signals carry new dictionaries keyed exactly like ``keys``. Previews
    are transient; only ``distributionEdited`` should update an EditorSession.
    Refreshing, hiding, locking, deactivating or Escape cancels a pending drag.
    ``select_key`` lets the table select even a zero-width combination.
    """

    distributionEdited = Signal(object)
    distributionPreviewed = Signal(object)
    selectionChanged = Signal(str)

    def __init__(self, parent=None):
        super().__init__(parent)
        self._keys: tuple[str, ...] = ()
        self._labels: dict[str, str] = {}
        self._values: dict[str, int] = {}
        self._allowed: tuple[str, ...] = ()
        self._selected: str | None = None
        self._editable = False
        self._valid = False
        self._origin: dict[str, int] | None = None
        self._press_x = 0.0
        self._drag_mode = ''
        self._moved = False
        self.setObjectName('chainDistributionChart')
        self.setAccessibleName('活动组合概率')
        self.setFocusPolicy(Qt.FocusPolicy.StrongFocus)
        self.setSizePolicy(QSizePolicy.Policy.Expanding, QSizePolicy.Policy.Fixed)
        self.setMinimumWidth(120)
        self.setMouseTracking(True)

    def sizeHint(self):
        return QSize(380, self.minimumSizeHint().height())

    def editable(self) -> bool:
        return self._editable and self._valid and self.isEnabled()

    def minimumSizeHint(self):
        return QSize(120, self.fontMetrics().height() * 2 + 86)

    def set_distribution(self, keys: Sequence[str], labels: Sequence[str],
                         values: Sequence[int] | Mapping[str, int] | None,
                         editable: bool = True, allowed: Iterable[str] | None = None) -> None:
        keys, labels = tuple(keys), tuple(labels)
        if len(set(keys)) != len(keys) or len(keys) != len(labels):
            raise ValueError('Keys and labels must have matching unique entries')
        if values is None:
            row = {}
        elif isinstance(values, Mapping):
            if set(values) != set(keys):
                raise ValueError('Values must match keys')
            row = {key: values[key] for key in keys}
        else:
            if len(values) != len(keys):
                raise ValueError('Values must match keys')
            row = dict(zip(keys, values))
        permitted = tuple(keys if allowed is None else allowed)
        if not set(permitted) <= set(keys):
            raise ValueError('Allowed keys must be present')
        self.cancel_edit()
        self._keys, self._labels, self._values = keys, dict(zip(keys, labels)), row
        self._allowed, self._editable = permitted, bool(editable)
        self._valid = bool(row) and all(type(v) is int and 0 <= v <= 10000 for v in row.values())
        self._valid = self._valid and sum(row.values()) == 10000
        self._valid = self._valid and not any(v for k, v in row.items() if k not in permitted)
        if self._selected not in permitted:
            self._selected = next(iter(permitted), None)
        self._update_accessibility()
        self.updateGeometry()
        self.update()

    def distribution(self) -> dict[str, int]:
        return dict(self._values)

    def selected_key(self) -> str | None:
        return self._selected

    def select_key(self, key: str) -> None:
        if key not in self._allowed or key == self._selected:
            return
        self.cancel_edit()
        self._selected = key
        self._update_accessibility()
        self.selectionChanged.emit(key)
        self.update()

    def bar_rect(self) -> QRectF:
        return QRectF(12, self.fontMetrics().height() + 14, max(1, self.width() - 24), 30)

    def slider_rect(self) -> QRectF:
        bar = self.bar_rect()
        return QRectF(bar.left(), bar.bottom() + 15, bar.width(), 20)

    def _can_edit(self) -> bool:
        return (self.isEnabled() and self._editable and self._valid
                and self._selected in self._allowed and len(self._allowed) > 1)

    def _update_accessibility(self) -> None:
        text = self._labels.get(self._selected, '')
        if self._selected in self._values:
            text += f' {self._values[self._selected] / 100:.2f}%'
        self.setAccessibleDescription(text)
        self.setToolTip(text)

    def _color(self, index: int) -> QColor:
        color = QColor(tokens.ACCENT)
        # A small deterministic palette; selection also has an explicit outline.
        color.setHsv((color.hsvHue() + index * 29) % 360, 120 + index % 3 * 30, 190 + index % 2 * 35)
        if not self._can_edit():
            color.setHsv(color.hsvHue(), 10, 195 + index % 3 * 15)
        return color

    def paintEvent(self, event):
        painter = QPainter(self)
        painter.setRenderHint(QPainter.RenderHint.Antialiasing)
        painter.setPen(QColor(tokens.TEXT if self._can_edit() else tokens.SECONDARY))
        selected = self._selected
        text = self._labels.get(selected, '')
        value = self._values.get(selected)
        suffix = f'  {value / 100:.2f}%' if type(value) is int else ''
        metrics = self.fontMetrics()
        available = max(0, self.width() - 24 - metrics.horizontalAdvance(suffix))
        text = metrics.elidedText(text, Qt.TextElideMode.ElideRight, available) + suffix
        painter.drawText(QRectF(12, 0, self.width() - 24, metrics.height() + 6),
                         Qt.AlignmentFlag.AlignVCenter | Qt.AlignmentFlag.AlignLeft, text)
        bar = self.bar_rect()
        painter.fillRect(bar, QColor(tokens.BACKGROUND))
        offset = 0
        for index, key in enumerate(self._keys):
            share = self._values.get(key, 0)
            if type(share) is not int or share <= 0:
                continue
            segment = QRectF(bar.left() + bar.width() * offset / 10000, bar.top(),
                             bar.width() * min(share, 10000 - offset) / 10000, bar.height())
            if segment.width() > 0:
                color = self._color(index)
                painter.fillRect(segment, color)
                if key == selected:
                    painter.setPen(QPen(QColor(tokens.TEXT), 2))
                    painter.drawRect(segment.adjusted(1, 1, -1, -1))
                caption = f'{share / 100:.2f}%'
                if metrics.horizontalAdvance(caption) + 10 < segment.width():
                    channels = [part / 12.92 if part <= .04045 else ((part + .055) / 1.055) ** 2.4
                                for part in (color.redF(), color.greenF(), color.blueF())]
                    luminance = sum(part * weight for part, weight in zip(channels, (.2126, .7152, .0722)))
                    painter.setPen(QColor('black' if luminance > .179 else 'white'))
                    painter.drawText(segment, Qt.AlignmentFlag.AlignCenter, caption)
            offset += share
        painter.setPen(QPen(QColor(tokens.BORDER), 1))
        painter.drawRect(bar)
        rail = self.slider_rect()
        center_y = rail.center().y()
        painter.setPen(QPen(QColor(tokens.BORDER), 4, Qt.PenStyle.SolidLine, Qt.PenCapStyle.RoundCap))
        painter.drawLine(QPointF(rail.left(), center_y), QPointF(rail.right(), center_y))
        if type(value) is int:
            x = rail.left() + rail.width() * max(0, min(10000, value)) / 10000
            accent = QColor(tokens.ACCENT if self._can_edit() else tokens.SECONDARY)
            painter.setPen(QPen(accent, 4, Qt.PenStyle.SolidLine, Qt.PenCapStyle.RoundCap))
            painter.drawLine(QPointF(rail.left(), center_y), QPointF(x, center_y))
            painter.setBrush(QColor(tokens.SURFACE))
            painter.setPen(QPen(accent, 2))
            painter.drawEllipse(QPointF(x, center_y), 7, 7)
        painter.setPen(QColor(tokens.SECONDARY))
        numbers = QRectF(rail.left(), rail.bottom() + 2, rail.width(), metrics.height())
        painter.drawText(numbers, Qt.AlignmentFlag.AlignLeft | Qt.AlignmentFlag.AlignVCenter, '0%')
        painter.drawText(numbers, Qt.AlignmentFlag.AlignRight | Qt.AlignmentFlag.AlignVCenter, '100%')
        if self.hasFocus():
            painter.setPen(QPen(QColor(tokens.ACCENT), 1, Qt.PenStyle.DotLine))
            painter.setBrush(Qt.BrushStyle.NoBrush)
            painter.drawRect(self.rect().adjusted(2, 2, -3, -3))

    def _segment_at(self, x: float) -> str | None:
        bar = self.bar_rect()
        basis = (x - bar.left()) * 10000 / bar.width()
        cumulative = 0
        for key in self._keys:
            share = self._values.get(key, 0)
            if type(share) is not int:
                continue
            cumulative += share
            if share > 0 and basis < cumulative:
                return key
        return None

    def mousePressEvent(self, event):
        if event.button() != Qt.MouseButton.LeftButton:
            super().mousePressEvent(event)
            return
        point = event.position()
        if self.bar_rect().contains(point):
            key = self._segment_at(point.x())
            if key is not None:
                self.select_key(key)
            mode = 'segment'
        elif self.slider_rect().adjusted(-8, -4, 8, 4).contains(point):
            mode = 'slider'
        else:
            return
        self.setFocus(Qt.FocusReason.MouseFocusReason)
        if not self._can_edit():
            return
        self._origin = dict(self._values)
        self._press_x, self._drag_mode, self._moved = point.x(), mode, False
        self.grabMouse()
        if mode == 'slider':
            rail = self.slider_rect()
            handle_x = rail.left() + rail.width() * self._values[self._selected] / 10000
            if abs(point.x() - handle_x) > 9:
                self._moved = True
                self._preview_at(point.x())
        event.accept()

    def _preview_at(self, x: float) -> None:
        if self._origin is None or not self._can_edit():
            return
        if self._drag_mode == 'segment':
            target = self._origin[self._selected] + round((x - self._press_x) * 10000 / self.bar_rect().width())
        else:
            rail = self.slider_rect()
            target = round((x - rail.left()) * 10000 / rail.width())
        result = redistribute(self._origin, self._selected, target, self._allowed)
        if result != self._values:
            self._values = result
            self._update_accessibility()
            self.distributionPreviewed.emit(dict(result))
            self.update()

    def mouseMoveEvent(self, event):
        if self._origin is not None:
            self._moved = self._moved or abs(event.position().x() - self._press_x) >= 1
            if self._moved:
                self._preview_at(event.position().x())
            event.accept()
            return
        interactive = self._can_edit() and (self.bar_rect().contains(event.position())
                                             or self.slider_rect().contains(event.position()))
        self.setCursor(Qt.CursorShape.SizeHorCursor if interactive else Qt.CursorShape.ArrowCursor)
        super().mouseMoveEvent(event)

    def mouseReleaseEvent(self, event):
        if event.button() == Qt.MouseButton.LeftButton and self._origin is not None:
            if self._moved:
                self._preview_at(event.position().x())
            origin, self._origin = self._origin, None
            self.releaseMouse()
            if origin != self._values:
                self.distributionEdited.emit(dict(self._values))
            event.accept()
            return
        super().mouseReleaseEvent(event)

    def cancel_edit(self) -> None:
        if self._origin is None:
            return
        origin, self._origin = self._origin, None
        changed = self._values != origin
        self._values = origin
        self.releaseMouse()
        self._update_accessibility()
        if changed:
            self.distributionPreviewed.emit(dict(origin))
        self.update()

    def keyPressEvent(self, event):
        if event.key() == Qt.Key.Key_Escape and self._origin is not None:
            self.cancel_edit()
            event.accept()
            return
        if self._can_edit() and self._origin is None:
            key = event.key()
            step = 1 if event.modifiers() & Qt.KeyboardModifier.ControlModifier else 100
            value = self._values[self._selected]
            if key in (Qt.Key.Key_Left, Qt.Key.Key_Down):
                target = value - step
            elif key in (Qt.Key.Key_Right, Qt.Key.Key_Up):
                target = value + step
            elif key == Qt.Key.Key_Home:
                target = 0
            elif key == Qt.Key.Key_End:
                target = 10000
            else:
                super().keyPressEvent(event)
                return
            result = redistribute(self._values, self._selected, target, self._allowed)
            if result != self._values:
                self._values = result
                self._update_accessibility()
                self.update()
                self.distributionEdited.emit(dict(result))
            event.accept()
            return
        super().keyPressEvent(event)

    def focusOutEvent(self, event):
        self.cancel_edit()
        super().focusOutEvent(event)

    def hideEvent(self, event):
        self.cancel_edit()
        super().hideEvent(event)

    def changeEvent(self, event):
        if event.type() == QEvent.Type.EnabledChange and not self.isEnabled():
            self.cancel_edit()
        super().changeEvent(event)

    def event(self, event):
        if event.type() in (QEvent.Type.WindowDeactivate, QEvent.Type.UngrabMouse):
            self.cancel_edit()
        return super().event(event)
