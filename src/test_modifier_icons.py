"""Raster, vector and DPI icon acceptance using real Qt rendering."""
import os
os.environ.setdefault('QT_QPA_PLATFORM', 'offscreen')
from pathlib import Path
import unittest
from PySide6.QtCore import QSize
from PySide6.QtGui import QImage, QIcon
from PySide6.QtWidgets import QApplication
from ui.icons import application_icon, brand_pixmap, ASSET_ROOT

APP = QApplication.instance() or QApplication([])


class ModifierIconsTests(unittest.TestCase):
    def test_application_icon_and_all_required_frames(self):
        icon = application_icon()
        self.assertFalse(icon.isNull())
        for size in (16, 20, 24, 32, 48, 64, 128, 256):
            with self.subTest(size=size):
                expected = QImage(str(ASSET_ROOT / f'modifier-{size}.png'))
                actual = icon.pixmap(QSize(size, size), 1.0).toImage()
                self.assertFalse(expected.isNull())
                self.assertEqual(actual.size(), QSize(size, size))
                self.assertEqual(actual.convertToFormat(QImage.Format.Format_ARGB32),
                                 expected.convertToFormat(QImage.Format.Format_ARGB32))

    def test_dpi_output_size_alpha_and_purple_geometry(self):
        for size in (16, 20, 24, 32, 256):
            for dpr in (1, 1.25, 1.5, 2, 2.5):
                with self.subTest(size=size, dpr=dpr):
                    pixmap = brand_pixmap(size, dpr)
                    self.assertEqual(pixmap.size(), QSize(round(size * dpr), round(size * dpr)))
                    self.assertEqual(pixmap.devicePixelRatio(), dpr)
                    image = pixmap.toImage()
                    self.assertEqual(image.pixelColor(0, 0).alpha(), 0)
                    self.assertEqual(image.pixelColor(image.width() - 1, image.height() - 1).alpha(), 0)
                    colored = [image.pixelColor(x, y) for y in range(image.height())
                               for x in range(image.width()) if image.pixelColor(x, y).alpha() > 220]
                    self.assertGreater(len(colored), image.width() * image.height() * 0.2)
                    self.assertTrue(all(c.blue() > c.green() and c.red() > c.green() for c in colored))

    def test_cached_vector_renders_match_png_frames(self):
        for size in (16, 20, 24, 32, 48, 64, 128, 256):
            with self.subTest(size=size):
                first = brand_pixmap(size, 1.0)
                self.assertEqual(first.cacheKey(), brand_pixmap(size, 1.0).cacheKey())
                expected = QImage(str(ASSET_ROOT / f'modifier-{size}.png'))
                self.assertEqual(first.toImage().convertToFormat(QImage.Format.Format_ARGB32),
                                 expected.convertToFormat(QImage.Format.Format_ARGB32))


if __name__ == '__main__':
    unittest.main(verbosity=2)
