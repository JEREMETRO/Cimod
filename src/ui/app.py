"""Qt application creation, independent from game files and CLR initialization."""
from __future__ import annotations
import os
import sys
from pathlib import Path
from PySide6.QtCore import Qt, QLibraryInfo, QTranslator
from PySide6.QtGui import QFont
from PySide6.QtWidgets import QApplication
from ui.icons import application_icon
from ui import tokens
from ui.copy import APP_TITLE


def application_arguments(argv: list[str], platform: str | None = None,
                          environment: dict[str, str] | None = None) -> list[str]:
    """Use the supported Windows GDI font engine without altering global settings."""
    arguments = list(argv) or [APP_TITLE]
    platform = sys.platform if platform is None else platform
    environment = os.environ if environment is None else environment
    explicit = any(argument == '-platform' or argument.startswith('-platform=') for argument in arguments)
    if platform == 'win32' and not explicit and not environment.get('QT_QPA_PLATFORM'):
        arguments.extend(['-platform', 'windows:fontengine=gdi'])
    return arguments


def create_application(argv: list[str]) -> QApplication:
    existing = QApplication.instance()
    if existing is not None:
        if not hasattr(existing, '_modifier_chinese_translator'):
            install_chinese_translation(existing)
        return existing
    QApplication.setHighDpiScaleFactorRoundingPolicy(Qt.HighDpiScaleFactorRoundingPolicy.PassThrough)
    application = QApplication(application_arguments(argv))
    install_chinese_translation(application)
    application.setApplicationName(APP_TITLE)
    application.setOrganizationName('CIM2 Modifier')
    font = QFont(tokens.FONT_FAMILY)
    font.setPixelSize(tokens.BODY_SIZE)
    application.setFont(font)
    application.setWindowIcon(application_icon())
    # Retain wrappers: PySide may destroy the temporary style-hints parent wrapper.
    application._style_hints = application.styleHints()
    application._accessibility_hints = application._style_hints.accessibility()
    accessibility = application._accessibility_hints
    def apply_contrast(preference):
        application.setStyleSheet('' if preference == Qt.ContrastPreference.HighContrast else tokens.STYLESHEET)
    apply_contrast(accessibility.contrastPreference())
    accessibility.contrastPreferenceChanged.connect(apply_contrast)
    return application


def install_chinese_translation(application):
    """Load the actual Qt catalog; retain its wrapper for standard UI strings."""
    if getattr(sys, 'frozen', False):
        root = getattr(sys, '_MEIPASS', None)
        if root is None:
            raise RuntimeError('冻结程序缺少 Qt 中文翻译资源根目录。')
        catalog = Path(root) / 'PySide6/translations/qtbase_zh_CN.qm'
    else:
        catalog = Path(QLibraryInfo.path(QLibraryInfo.LibraryPath.TranslationsPath)) / 'qtbase_zh_CN.qm'
    translator = QTranslator(application)
    if not catalog.is_file() or not translator.load(str(catalog)) or not application.installTranslator(translator):
        translator.deleteLater()
        raise RuntimeError('无法加载 Qt 中文翻译资源：' + str(catalog))
    application._modifier_chinese_translator = translator
    application._modifier_translation_path = str(catalog)


def run(argv: list[str]) -> int:
    """Start real services and close diagnostics only after graceful worker exit."""
    import logging
    from app_paths import BACKUP_ROOT, JOBS_ROOT
    from application.diagnostics import configure_application_logging, close_application_logging
    from PySide6.QtWidgets import QMessageBox
    measurement = any(arg == '--ui-measurement-config' or
                      arg.startswith('--ui-measurement-config=') for arg in argv)
    config_path, provider, trace, observations = None, None, None, None
    if measurement:
        try:
            import time
            from queue import SimpleQueue
            from PySide6.QtCore import qVersion
            from ui.measurement import (split_measurement_arguments, load_plan,
                                        require_supported_driver, create_measurement_window,
                                        display_snapshot)
            argv, config_path = split_measurement_arguments(argv)
            plan = load_plan(config_path)
            require_supported_driver(plan)
            entry_ns = getattr(sys, '_modifier_process_entry_ns', None)
            if type(entry_ns) is not int or not 0 < entry_ns <= time.perf_counter_ns():
                raise ValueError('Explicit measurement requires the actual thin-entry timestamp')
            from tools.product_ui_probe import ProductTrace, TargetEnvironmentProvider
            trace = ProductTrace(config_path, target_module='ui.window.ModifierWindow')
            provider = TargetEnvironmentProvider(trace.config.get('controller_context'),
                                                 qt_version_reader=qVersion)
            observations = SimpleQueue()
        except Exception as exc:
            print(f'Measurement preflight failed: {type(exc).__name__}: {exc}', file=sys.stderr)
            return 1
    try:
        application = create_application(argv)
    except Exception as exc:
        print(f'Qt application creation failed: {type(exc).__name__}: {exc}', file=sys.stderr)
        return 1
    try:
        log_path = configure_application_logging(JOBS_ROOT / 'logs')
    except OSError as exc:
        if measurement:
            print(f'Measurement logging unavailable: {exc}', file=sys.stderr)
        else:
            QMessageBox.critical(None, '无法建立诊断记录',
                                 '无法创建操作日志，请检查目录权限后重新启动。\n' + str(exc))
        return 1
    logger = logging.getLogger(__name__)
    logger.info('Application starting; diagnostics %s', log_path)
    worker, window = None, None
    worker_stopped, logs_closed = False, False
    cleanup_loop = None
    exit_code = 0
    application.setQuitOnLastWindowClosed(False)
    def close_logs():
        nonlocal logs_closed
        if not logs_closed:
            close_application_logging()
            logs_closed = True
    def finish_stop():
        nonlocal exit_code
        if window is not None and measurement and window._measurement_observer.failed:
            exit_code = 1
        logger.info('File worker stopped; application exiting')
        close_logs()
        if cleanup_loop is not None:
            cleanup_loop.quit()
        else:
            application.exit(exit_code)
    def stopped():
        nonlocal worker_stopped
        worker_stopped = True
        # Same-signal adapter slots drain/record their final worker evidence first.
        from PySide6.QtCore import QTimer
        QTimer.singleShot(0, finish_stop)
    try:
        from application.editor_service import EditorService
        from application.file_worker import FileWorker
        from ui.window import ModifierWindow
        service = EditorService(BACKUP_ROOT)
        worker = (FileWorker(service, observer=observations.put) if measurement
                  else FileWorker(service))
        # Protect the running thread before constructing any fallible window.
        application._modifier_worker = worker
        worker.stopped.connect(stopped)
        if measurement:
            window = create_measurement_window(worker, config_path=config_path, trace=trace,
                        environment_provider=lambda actual: provider.snapshot(display_snapshot(actual)),
                        process_entry_ns=entry_ns, imports_finished_ns=None,
                        backup_root=BACKUP_ROOT, worker_observation_queue=observations)
            window.mark_imports_finished(time.perf_counter_ns())
        else:
            window = ModifierWindow(worker, backup_root=BACKUP_ROOT)
        application._modifier_window = window
        window.show()
        return application.exec()
    except Exception as exc:
        exit_code = 1
        logger.exception('Application startup failed')
        if window is not None:
            window.hide()
        if worker is not None and not worker_stopped:
            from PySide6.QtCore import QEventLoop
            cleanup_loop = QEventLoop(application)
            worker.shutdown_when_idle()
            if not worker_stopped:
                cleanup_loop.exec()
        else:
            close_logs()
        if measurement:
            print(f'Measurement startup failed: {type(exc).__name__}: {exc}', file=sys.stderr)
        else:
            QMessageBox.critical(None, '无法启动界面', '界面启动失败，诊断记录已保存。\n' + str(exc))
        return 1
