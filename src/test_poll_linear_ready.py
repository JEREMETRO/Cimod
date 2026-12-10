"""Registered simulation-owned route validation equivalence regression."""
from pathlib import Path
import runpy,sys,uuid
root=Path(__file__).resolve().parents[1]
tool=root/'tools/routing_replay/test_poll_linear_ready.py'
sys.argv=[str(tool),'--out',str(root/'jobs/test_workspace/poll-linear-ready'/uuid.uuid4().hex)]
runpy.run_path(str(tool),run_name='__main__')
