"""First bounded Qt transit cases; retain DLL/max/[strength] native CLI mode."""
import sys
from transit_independent_harness import native_execute, run_configurations

if __name__ == '__main__':
    if len(sys.argv) > 1:
        native_execute(sys.argv[1], int(sys.argv[2]), int(sys.argv[3]) if len(sys.argv) > 3 else 256)
    else:
        run_configurations(((1, 1), (2, 256)), 'transit-independent-first')
