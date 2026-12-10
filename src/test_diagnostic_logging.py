"""Low-load stdlib tests for durable app diagnostics and safe log lifecycle."""
from pathlib import Path
import logging
import os
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

from application.diagnostics import configure_application_logging, close_application_logging

ROOT = Path(__file__).resolve().parents[1]


class DiagnosticLoggingTests(unittest.TestCase):
    def setUp(self):
        base = ROOT / 'jobs/test_workspace/diagnostic-logging'
        base.mkdir(parents=True, exist_ok=True)
        self.temporary = tempfile.TemporaryDirectory(dir=base)
        self.addCleanup(self.temporary.cleanup)
        self.addCleanup(close_application_logging)
        self.root = Path(self.temporary.name)

    def test_chinese_id_traceback_and_both_namespaces_are_durable(self):
        log = configure_application_logging(self.root / '中文 日志')
        try:
            raise ValueError('真实诊断异常')
        except ValueError:
            logging.getLogger('application.editor_service').exception('diagnostic_id=诊断编号42')
        logging.getLogger('application.file_worker').error('worker diagnostic_id=线程编号7')
        logging.getLogger('ui.window').warning('窗口关闭诊断')
        close_application_logging()
        text = log.read_text(encoding='utf-8')
        for expected in ('诊断编号42', '线程编号7', '窗口关闭诊断', 'Traceback (most recent call last)', 'ValueError: 真实诊断异常'):
            self.assertIn(expected, text)
        self.assertEqual(log.parent, (self.root / '中文 日志').resolve())

    def test_same_path_reinitialization_records_each_event_once(self):
        folder = self.root / 'logs'
        first = configure_application_logging(folder)
        second = configure_application_logging(folder / '.')
        self.assertEqual(first, second)
        logging.getLogger('application.editor_service').error('unique-app-event')
        logging.getLogger('ui.window').error('unique-ui-event')
        close_application_logging()
        text = first.read_text(encoding='utf-8')
        self.assertEqual(text.count('unique-app-event'), 1)
        self.assertEqual(text.count('unique-ui-event'), 1)

    def test_switch_and_close_release_file_handles(self):
        first = configure_application_logging(self.root / 'first')
        logging.getLogger('application.file_worker').warning('before-switch')
        second = configure_application_logging(self.root / 'second')
        renamed = first.with_name('old-released.log')
        first.rename(renamed)
        logging.getLogger('application.file_worker').warning('after-switch')
        close_application_logging()
        second.rename(second.with_name('new-released.log'))
        self.assertIn('before-switch', renamed.read_text(encoding='utf-8'))
        self.assertNotIn('after-switch', renamed.read_text(encoding='utf-8'))
        self.assertIn('after-switch', (second.parent / 'new-released.log').read_text(encoding='utf-8'))
        close_application_logging()  # Idempotent shutdown.

    def test_failed_directory_creation_preserves_previous_logging(self):
        current = configure_application_logging(self.root / 'current')
        with patch.object(Path, 'mkdir', side_effect=PermissionError('controlled log-directory denial')):
            with self.assertRaises(PermissionError):
                configure_application_logging(self.root / 'denied')
        logging.getLogger('application.editor_service').error('still-durable-after-directory-failure')
        close_application_logging()
        self.assertIn('still-durable-after-directory-failure', current.read_text(encoding='utf-8'))

    def test_failed_file_open_preserves_previous_logging(self):
        current = configure_application_logging(self.root / 'current')
        with patch('builtins.open', side_effect=PermissionError('controlled log-file denial')):
            with self.assertRaises(PermissionError):
                configure_application_logging(self.root / 'denied')
        logging.getLogger('ui.window').error('still-durable-after-open-failure')
        close_application_logging()
        self.assertIn('still-durable-after-open-failure', current.read_text(encoding='utf-8'))

    def test_unrelated_handlers_and_logger_configuration_are_preserved(self):
        root = logging.getLogger()
        third_party = logging.getLogger('third_party')
        application = logging.getLogger('application')
        ui = logging.getLogger('ui')
        before = (tuple(root.handlers), root.level, tuple(third_party.handlers), third_party.level)
        original_levels = (application.level, ui.level)
        unrelated = logging.NullHandler()
        application.addHandler(unrelated)
        try:
            configure_application_logging(self.root / 'logs')
            self.assertIn(unrelated, application.handlers)
            close_application_logging()
            self.assertIn(unrelated, application.handlers)
            self.assertEqual((application.level, ui.level), original_levels)
            self.assertEqual((tuple(root.handlers), root.level, tuple(third_party.handlers), third_party.level), before)
        finally:
            application.removeHandler(unrelated)
            unrelated.close()

    def test_rotation_bounds_retention_and_keeps_latest_diagnostic(self):
        log = configure_application_logging(self.root / 'logs')
        logger = logging.getLogger('application.editor_service')
        # Real 2MiB rotation, about 7MiB sequential writes; no GUI/CLR/game work.
        for index in range(112):
            logger.error('rotation-event-%03d %s', index, 'x' * (64 * 1024))
        logger.error('latest-diagnostic-id=轮转终点')
        close_application_logging()
        retained = sorted(log.parent.glob(log.name + '*'))
        self.assertEqual(len(retained), 3)
        self.assertTrue(all(path.stat().st_size <= 2 * 1024 * 1024 for path in retained))
        self.assertIn('latest-diagnostic-id=轮转终点', log.read_text(encoding='utf-8'))
        self.assertFalse(any('rotation-event-000' in path.read_text(encoding='utf-8') for path in retained))

    def test_import_and_configure_are_gui_and_clr_free(self):
        code = "from pathlib import Path; import sys; from application.diagnostics import configure_application_logging,close_application_logging; configure_application_logging(Path(sys.argv[1])); close_application_logging(); assert not any(n=='tkinter' or n.startswith(('PySide6','clr','System')) for n in sys.modules)"
        result = subprocess.run([sys.executable, '-c', code, str(self.root / 'child')],
                                env={**os.environ, 'PYTHONPATH': str(ROOT / 'src'), 'PYTHONDONTWRITEBYTECODE': '1'},
                                capture_output=True, text=True)
        self.assertEqual(result.returncode, 0, result.stderr)


if __name__ == '__main__':
    unittest.main()
