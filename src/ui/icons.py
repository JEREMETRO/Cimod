"""Local approved SVG assets, rendered once per logical size and DPR."""
from PySide6.QtCore import Qt
from PySide6.QtGui import QIcon, QPainter, QPixmap
from PySide6.QtSvg import QSvgRenderer
from app_paths import RESOURCE_ROOT

ASSET_ROOT = RESOURCE_ROOT / 'src' / 'ui' / 'assets' / 'branding'
_pixmaps: dict[tuple[int, float], QPixmap] = {}
_application_icon: QIcon | None = None


def brand_pixmap(logical_size: int, dpr: float = 1.0) -> QPixmap:
    if logical_size <= 0 or dpr <= 0:
        raise ValueError('Icon dimensions must be positive')
    key = (logical_size, float(dpr))
    if key not in _pixmaps:
        optical = f'modifier-symbol-{logical_size}.svg' if logical_size in (16, 20, 24) else 'modifier-symbol.svg'
        renderer = QSvgRenderer(str(ASSET_ROOT / optical))
        if not renderer.isValid():
            raise RuntimeError(f'Cannot load Modifier icon: {optical}')
        physical = round(logical_size * dpr)
        pixmap = QPixmap(physical, physical)
        pixmap.fill(Qt.GlobalColor.transparent)
        painter = QPainter(pixmap)
        renderer.render(painter)
        painter.end()
        pixmap.setDevicePixelRatio(dpr)
        _pixmaps[key] = pixmap
    return _pixmaps[key]


def application_icon() -> QIcon:
    global _application_icon
    if _application_icon is None:
        _application_icon = QIcon(str(ASSET_ROOT / 'modifier.ico'))
        if _application_icon.isNull():
            raise RuntimeError('Cannot load Modifier application icon')
    return QIcon(_application_icon)
