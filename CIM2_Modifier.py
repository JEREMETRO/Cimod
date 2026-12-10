"""Legacy launcher for the Cimod desktop application."""

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from Cimod import main

if __name__ == '__main__':
    main()
