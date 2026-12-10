"""Second bounded pair of real Qt transit saves and native execution cases."""
from transit_independent_harness import run_configurations

if __name__ == '__main__':
    run_configurations(((0, 1024), (2, 4096)), 'transit-independent-extended', initial=(2, 256))
