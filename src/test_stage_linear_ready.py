"""Registered entry for the frozen Stage ETA and readiness oracle."""
from pathlib import Path
import runpy,sys
root=Path(__file__).resolve().parents[1]
tool=root/'tools/routing_replay/test_stage_linear_ready.py'
sys.path.insert(0,str(tool.parent))
sys.argv=[str(tool),'--out',str(root/'jobs/test_workspace/stage-linear-ready')]
runpy.run_path(str(tool),run_name='__main__')
