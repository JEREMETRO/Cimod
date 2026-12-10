"""Isolated combined installation order 1; keep each CLR run below 300 seconds."""
from pathlib import Path
import runpy
import sys
script=Path(__file__).with_name("test_multiplayer_combined.py")
sys.argv=[str(script),"--case-index","1"]
runpy.run_path(str(script),run_name="__main__")
