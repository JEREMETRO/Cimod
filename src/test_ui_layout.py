"""Synthetic Qt DPI/layout regression; no DLL, native monitor or game writes."""
import os
import json
from pathlib import Path
import subprocess
import sys
import tempfile
from datetime import datetime, timezone

ROOT = Path(__file__).resolve().parents[1]
SCALES = ('1', '1.25', '1.5', '2', '2.5')
if len(sys.argv) == 1:
    for scale in SCALES:
        print(f'CHILD_START scale={scale} utc={datetime.now(timezone.utc).isoformat()}', flush=True)
        result = subprocess.run([sys.executable, __file__, scale], cwd=ROOT, timeout=45,
                                env={**os.environ, 'QT_QPA_PLATFORM': 'offscreen', 'QT_SCALE_FACTOR': scale,
                                     'PYTHONDONTWRITEBYTECODE': '1'})
        print(f'CHILD_EXIT scale={scale} utc={datetime.now(timezone.utc).isoformat()} code={result.returncode}', flush=True)
        result.check_returncode()
    print('Five synthetic DPI scales passed; native monitor changes are not covered')
    raise SystemExit(0)
assert len(sys.argv) == 2 and sys.argv[1] in SCALES

from PySide6.QtCore import QPoint, QPointF, QObject, QEvent, qVersion
from PySide6.QtGui import QFont
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QLineEdit, QPushButton, QTableView
from qt_test_support import synthetic_session
from ui.app import create_application
from ui.controls import CollapsibleSection
from ui.window import ModifierWindow

# Qt's default offscreen screen is 800x800 physical pixels. At DPR 2.5 it
# cannot hit-test a 1100x760 logical window. Keep DPR under QT_SCALE_FACTOR
# and configure a large enough synthetic screen via the platform's JSON API.
screen_temp_root = ROOT / 'jobs/ui-probe/temp'
screen_temp_root.mkdir(parents=True, exist_ok=True)
screen_directory = tempfile.TemporaryDirectory(prefix='qt-layout-screen-', dir=screen_temp_root)
screen_config = Path(screen_directory.name) / 'screen.json'
screen_config.write_text(json.dumps({'windowFrameMargins': False, 'screens': [{
    'name': 'layout-test', 'x': 0, 'y': 0, 'width': 4096, 'height': 3072,
    'logicalDpi': 96, 'logicalBaseDpi': 96, 'dpr': 1.0,
}]}), encoding='utf-8')
# Relative paths avoid the Windows drive colon becoming a platform separator.
platform_config = screen_config.relative_to(ROOT).as_posix()
application = create_application(['qt-layout', '-platform', f'offscreen:configfile={platform_config}'])
print(f'SCREEN Qt={qVersion()} geometry={application.primaryScreen().geometry()} '
      f'dpr={application.primaryScreen().devicePixelRatio()}', flush=True)
class WheelTrace(QObject):
    delivered_position = None
    delivered_global = None

    def eventFilter(self, watched, event):
        if event.type() == QEvent.Type.Wheel:
            if watched is window.windowHandle():
                self.delivered_position = QPointF(event.position())
                self.delivered_global = QPointF(event.globalPosition())
            if os.environ.get('UI_LAYOUT_TRACE'):
                print('WHEEL_EVENT', type(watched).__name__, watched.objectName(),
                      event.position(), event.globalPosition(), event.angleDelta(), flush=True)
        return False

assert abs(application.primaryScreen().devicePixelRatio() - float(sys.argv[1])) < .01
window = ModifierWindow(None)
window.move(0, 0)
wheel_trace = WheelTrace(application)
application.installEventFilter(wheel_trace)
session = synthetic_session()
window.set_session(session)
window.show()
window.activate_page('transit')
transit = window._pages['transit']
timetable = transit.editors['fixes.bus_timetable']
routing = transit.editors['fixes.stage_transit']
service = transit.editors['transit.service_enabled']
layout = timetable.parentWidget().layout()
assert timetable.text() == '启用可自定义间隔、支持上下行的时刻表'
assert timetable.isEnabled() and not timetable.isChecked()
assert layout.getWidgetPosition(routing)[0] < layout.getWidgetPosition(service)[0]
assert layout.getWidgetPosition(service)[0] < layout.getWidgetPosition(timetable)[0]
window.activate_page('preferences')


def wheel(widget, dx, dy):
    # Window-system delivery includes normal hit testing and propagation.
    visible_region = widget.visibleRegion()
    assert not visible_region.isEmpty(), 'Wheel target has no visible region'
    local_point = visible_region.boundingRect().center()
    position = widget.mapTo(window, local_point)
    expected_global = QPointF(widget.mapToGlobal(local_point))
    hit = application.widgetAt(expected_global.toPoint())
    assert hit is not None and (hit is widget or widget.isAncestorOf(hit)), (
        'Wheel target is not hit-testable', widget.objectName(), type(hit).__name__)
    QTest.mouseMove(window.windowHandle(), position)
    wheel_trace.delivered_position = None
    wheel_trace.delivered_global = None
    # Qt 6.11.2's qt_handleWheelEvent forwards positions directly to QPA,
    # unlike qt_handleMouseEvent which converts logical to native positions.
    # Supply native coordinates here; assert the actual delivered logical point.
    # A zero window origin also preserves the correct native global position.
    input_position = QPointF(position)
    if qVersion() == '6.11.2':
        input_position *= window.windowHandle().devicePixelRatio()
    QTest.wheelEvent(window.windowHandle(), input_position, QPoint(dx, dy))
    application.processEvents()
    delivered = wheel_trace.delivered_position
    assert delivered is not None and (delivered - QPointF(position)).manhattanLength() < .6, (
        'Wheel was delivered at the wrong logical position', position, delivered)
    assert (wheel_trace.delivered_global - expected_global).manhattanLength() < .6, (
        'Wheel was delivered at the wrong global position', expected_global, wheel_trace.delivered_global)


try:
    for width, height in ((1100, 760), (800, 560), (640, 480)):
        window.resize(width, height)
        application.processEvents()
        assert (window.width(), window.height()) == (width, height)
        assert application.primaryScreen().geometry().contains(window.geometry()), 'Window exceeds the synthetic screen'
        for page_id in ('preferences', 'transit', 'daily', 'repairs'):
            window.activate_page(page_id)
            page = window._pages[page_id]
            group_indices = range(page.groups.count()) if page_id == 'daily' else (None,)
            for group_index in group_indices:
                if group_index is not None:
                    page.groups.setCurrentIndex(group_index)
                for section in page.findChildren(CollapsibleSection):
                    section.set_expanded(True)
                application.processEvents()
                for name in ('selectFileButton', 'saveAllButton', 'restoreButton'):
                    button = window.findChild(QPushButton, name)
                    assert button.isVisible(), name
                    origin = button.mapTo(window, QPoint())
                    assert window.rect().contains(origin), (sys.argv[1], width, height, name)
                    assert window.rect().contains(origin + QPoint(button.width() - 1, button.height() - 1)), name
                assert page.scroll.height() > 50
                vertical = page.scroll.verticalScrollBar()
                vertical.setValue(vertical.maximum())
                application.processEvents()
                assert vertical.value() == vertical.maximum()
                vertical.setValue(0)
                editors = [widget for widget in page.findChildren(QLineEdit)
                           if widget.isVisible() and widget.isEnabled()]
                # A page without enabled text inputs may fit without a visible
                # scrollbar. Deliver through its visible viewport in that case.
                target = editors[0] if editors else page.scroll.viewport()
                if editors:
                    page.scroll.ensureWidgetVisible(target, 0, 0)
                application.processEvents()
                value = target.text() if isinstance(target, QLineEdit) else None
                before = dict(session.raw_values)
                previous_scroll = vertical.value()
                wheel(target, 0, -120)
                if previous_scroll < vertical.maximum():
                    if vertical.value() <= previous_scroll:
                        global_target = target.mapToGlobal(QPoint(3, 3))
                        hit = application.widgetAt(global_target)
                        print('WHEEL_DIAGNOSTIC ' + json.dumps({
                            'scale': sys.argv[1], 'logical_window': [width, height],
                            'window_geometry': str(window.geometry()),
                            'screen_geometry': str(application.primaryScreen().geometry()),
                            'screen_dpr': application.primaryScreen().devicePixelRatio(),
                            'page': page_id, 'group': group_index,
                            'viewport': str(page.scroll.viewport().geometry()),
                            'target_type': type(target).__name__, 'target_name': target.objectName(),
                            'target_geometry': str(target.geometry()),
                            'target_visible': target.isVisible(), 'target_enabled': target.isEnabled(),
                            'target_visible_region': str(target.visibleRegion().boundingRect()),
                            'target_global': [global_target.x(), global_target.y()],
                            'hit_type': type(hit).__name__ if hit is not None else None,
                            'hit_name': hit.objectName() if hit is not None else None,
                            'scroll_min': vertical.minimum(), 'scroll_max': vertical.maximum(),
                            'scroll_before': previous_scroll, 'scroll_after': vertical.value(),
                        }, ensure_ascii=False), flush=True)
                    assert vertical.value() > previous_scroll, (page_id, group_index, 'wheel did not scroll')
                assert session.raw_values == before, 'Wheel changed a draft'
                if value is not None:
                    assert target.text() == value, 'Wheel changed a parameter'
                if page_id == 'daily' and group_index == 2:
                    table = page.findChild(QTableView, 'chainTable')
                    # Friday exercises all ten templates in the real model.
                    page.day.setCurrentIndex(page.day.findData('friday'))
                    assert table.isVisible() and table.isEnabled()
                    page.scroll.ensureWidgetVisible(table, 0, 0)
                    application.processEvents()
                    for column in range(table.model().columnCount()):
                        right = table.columnViewportPosition(column) + table.columnWidth(column)
                        assert right <= table.viewport().width() + 2, (column, right, table.viewport().width())
                    last = table.model().index(table.model().rowCount() - 1, 1)
                    table.scrollTo(last)
                    application.processEvents()
                    assert table.viewport().rect().intersects(table.visualRect(last)), 'Last activity row is unreachable'
                    inner_scroll = table.verticalScrollBar()
                    # The normal view can fit all ten rows. Separately make an
                    # large-text view fixture to test nested wheel routing,
                    # without changing model values or production code.
                    original_font = QFont(table.font())
                    large_font = QFont(original_font)
                    large_font.setPixelSize(40)
                    table.setFont(large_font)
                    table.resizeRowsToContents()
                    application.processEvents()
                    inner_scroll.setValue(0)
                    assert inner_scroll.maximum() > 0, 'Ten-row table fixture must exercise inner scrolling'
                    before = dict(session.raw_values)
                    wheel(table.viewport(), 0, -120)
                    assert inner_scroll.value() > 0, 'Nested table vertical wheel did not scroll'
                    assert session.raw_values == before, 'Table wheel changed a draft'
                    table.scrollTo(last)
                    application.processEvents()
                    assert table.viewport().rect().intersects(table.visualRect(last)), 'Last overflowing row is unreachable'
                    table.setFont(original_font)
                    table.resizeRowsToContents()
                    application.processEvents()
        assert window.findChild(QLineEdit, 'daily.evening_supplement_percent') is None
        assert not any(widget.objectName().startswith('ruleset.') for widget in window.findChildren(QLineEdit))
        print(f'PASS logical {width}x{height}, synthetic DPR {sys.argv[1]}: actions, four pages/three daily groups, '
              'full columns/last row, outer wheel, large-text nested wheel and passive inputs', flush=True)
finally:
    window.close()
    window.deleteLater()
    application.processEvents()
    screen_directory.cleanup()
