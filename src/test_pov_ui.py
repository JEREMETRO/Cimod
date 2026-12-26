"""Real offscreen POV card, keyboard, cancellation and paired save/readback."""
import os
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
WORK = ROOT / 'jobs/pov-local/tmp'
WORK.mkdir(parents=True, exist_ok=True)
os.environ.update(QT_QPA_PLATFORM='offscreen', TEMP=str(WORK), TMP=str(WORK), PYTHONDONTWRITEBYTECODE='1')

from PySide6.QtCore import Qt
from PySide6.QtGui import QFontDatabase, QFontMetrics
from ui.app import create_application
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QLabel
from application.settings_schema import SaveScope
from qt_test_support import RealEditorWindow
from ui import operation_dialogs

KEY = 'fixes.pov_camera'


class PovCardTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.app = create_application(['pov-offscreen'])
        if os.name == 'nt' and cls.app.platformName() == 'offscreen':
            # The offscreen backend may not discover installed Windows fonts.
            directory = Path(os.environ['WINDIR']) / 'Fonts'
            for name in ('msyh.ttc', 'msyhbd.ttc'):
                path = directory / name
                if path.is_file():
                    font_id = QFontDatabase.addApplicationFont(str(path))
                    if font_id < 0:
                        raise RuntimeError(f'Cannot register offscreen font {path}')
                    cls.addClassCleanup(QFontDatabase.removeApplicationFont, font_id)

    def test_real_page(self):
        with tempfile.TemporaryDirectory(dir=WORK) as folder, RealEditorWindow(Path(folder) / 'backups') as ui:
            target = Path(folder) / 'Assembly-CSharp.dll'
            shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', target)
            original = target.read_bytes()
            ui.read(target)
            self.assertFalse(ui.errors, ui.errors)
            ui.window.activate_page('repairs')
            page = ui.window._pages['repairs']
            box = page.editors[KEY]
            dpi = page.editors['hidpi.enabled']
            card = box.parentWidget()
            self.assertEqual(page.body_layout.indexOf(card), page.body_layout.indexOf(dpi.parentWidget()) + 1)
            self.assertFalse(box.isChecked())
            self.assertTrue(box.isEnabled())
            self.assertEqual(box.text(), '第一人称视角')
            self.assertEqual(box.accessibleName(), box.text())
            description, = card.findChildren(QLabel)
            self.assertEqual(description.text(), '开启后，可点击车辆或市民详情页的摄像机按钮进入第一人称视角。')
            self.assertEqual(box.accessibleDescription(), description.text())
            ui.window.activateWindow()
            for width, height in ((640, 480), (800, 560), (1100, 760)):
                ui.window.resize(width, height)
                ui.application.processEvents()
                page.scroll.ensureWidgetVisible(card, 0, 40)
                ui.application.processEvents()
                self.assertTrue(card.isVisible())
                self.assertEqual(page.scroll.horizontalScrollBar().maximum(), 0)
                self.assertGreaterEqual(box.width(), box.minimumSizeHint().width())
                self.assertGreater(description.geometry().top(), box.geometry().bottom())
                self.assertGreaterEqual(description.height(), description.heightForWidth(description.width()))
                self.assertTrue(card.rect().contains(description.geometry()))
                self.assertTrue(page.scroll.viewport().rect().contains(
                    card.mapTo(page.scroll.viewport(), card.rect().center())))
            dpi.setFocus()
            QTest.keyClick(dpi, Qt.Key.Key_Tab)
            self.assertTrue(box.hasFocus())
            QTest.keyClick(box, Qt.Key.Key_Space)
            self.assertTrue(box.isChecked())
            self.assertEqual(ui.session.validate(SaveScope.ALL_CHANGES).dirty_keys, frozenset({KEY}))
            with patch.object(operation_dialogs, 'confirm_save', return_value=False):
                self.assertFalse(ui.window.request_save())
            self.assertTrue(box.isChecked())
            self.assertEqual(original, target.read_bytes())
            self.assertFalse(target.with_suffix('.dll.cim2mod.json').exists())
            self.assertTrue(ui.save())
            self.assertFalse(ui.errors, ui.errors)
            self.assertIs(ui.session.snapshot.values[KEY], True)
            self.assertTrue(box.isChecked())
            self.assertFalse(ui.session.active_dirty_keys)
            capture = os.environ.get('CIM2_POV_UI_PNG')
            if capture:
                for widget in (box, description):
                    self.assertTrue(QFontMetrics(widget.font()).inFontUcs4(0x7b2c),
                                    f'Missing Chinese glyphs in {widget.font().family()}')
                output = Path(capture).resolve()
                output.relative_to(ROOT / 'jobs')
                output.parent.mkdir(parents=True, exist_ok=True)
                page.scroll.ensureWidgetVisible(card, 0, 100)
                ui.application.processEvents()
                self.assertTrue(ui.window.grab().save(str(output), 'PNG'))
            QTest.keyClick(box, Qt.Key.Key_Space)
            self.assertTrue(ui.save())
            self.assertFalse(ui.errors, ui.errors)
            self.assertIs(ui.session.snapshot.values[KEY], False)
            self.assertFalse(box.isChecked())


if __name__ == '__main__':
    unittest.main(verbosity=2)
