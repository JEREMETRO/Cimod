"""Registered aligned/colliding reference topology index regression."""
from pathlib import Path
import runpy,sys
root=Path(__file__).resolve().parents[1]
tool=root/'tools/routing_replay/test_topology_index.py'
sys.argv=[str(tool),'--out',str(root/'jobs/test_workspace/topology-index')]
runpy.run_path(str(tool),run_name='__main__')
