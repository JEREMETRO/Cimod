"""Thin Qt desktop and headless smoke entry; implementation lives in src."""
import sys

if any(arg == '--ui-measurement-config' or
       arg.startswith('--ui-measurement-config=') for arg in sys.argv[1:]):
    import time
    sys._modifier_process_entry_ns = time.perf_counter_ns()

from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent / 'src'))
from cim2_modifier import main

if __name__ == '__main__':
    main()
