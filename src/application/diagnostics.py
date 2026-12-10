"""Small, application-owned rotating diagnostics without global logging changes."""
from __future__ import annotations

import logging
from logging.handlers import RotatingFileHandler
from pathlib import Path
import threading
import time

_NAMESPACES = ('application', 'ui')
_lock = threading.RLock()
_handler: RotatingFileHandler | None = None
_log_path: Path | None = None
_previous_levels: dict[str, int] = {}


def configure_application_logging(log_root: Path) -> Path:
    """Open UTF-8 diagnostics and return the absolute active log path.

    Call during bootstrap, or after file workers stop when changing paths.
    Directory/open errors propagate; an existing configuration stays active.
    The root and third-party loggers and all unrelated handlers are untouched.
    """
    global _handler, _log_path, _previous_levels
    path = Path(log_root).resolve() / 'modifier.log'
    with _lock:
        if _handler is not None and path == _log_path:
            return path
        path.parent.mkdir(parents=True, exist_ok=True)
        candidate = RotatingFileHandler(path, maxBytes=2 * 1024 * 1024,
                                        backupCount=2, encoding='utf-8', delay=False)
        formatter = logging.Formatter('%(asctime)sZ %(levelname)s %(name)s %(message)s',
                                      datefmt='%Y-%m-%dT%H:%M:%S')
        formatter.converter = time.gmtime
        candidate.setFormatter(formatter)
        candidate.setLevel(logging.INFO)
        old_handler = _handler
        if old_handler is None:
            _previous_levels = {name: logging.getLogger(name).level for name in _NAMESPACES}
        for name in _NAMESPACES:
            logger = logging.getLogger(name)
            if old_handler is not None:
                logger.removeHandler(old_handler)
            logger.addHandler(candidate)
            logger.setLevel(logging.INFO)
        _handler, _log_path = candidate, path
        if old_handler is not None:
            old_handler.close()
        return path


def close_application_logging() -> None:
    """Flush/release only this module's handler after background workers stop."""
    global _handler, _log_path, _previous_levels
    with _lock:
        if _handler is None:
            return
        handler = _handler
        for name in _NAMESPACES:
            logger = logging.getLogger(name)
            logger.removeHandler(handler)
            logger.setLevel(_previous_levels[name])
        _handler, _log_path, _previous_levels = None, None, {}
        try:
            handler.flush()
        finally:
            handler.close()
