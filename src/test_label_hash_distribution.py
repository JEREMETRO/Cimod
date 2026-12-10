"""Registered aligned-hash lookup regression for the request-private label map."""
from pathlib import Path
import runpy,sys
root=Path(__file__).resolve().parents[1]
tool=root/'tools/routing_replay/test_label_hash_distribution.py'
sys.argv=[str(tool),'--expect-mixed','--out',str(root/'jobs/test_workspace/label-hash-distribution')]
runpy.run_path(str(tool),run_name='__main__')
