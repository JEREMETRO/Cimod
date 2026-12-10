"""Registered regression for nearer boarding before native transfer walking."""
from pathlib import Path
import runpy,sys,uuid
root=Path(__file__).resolve().parents[1]
tool=root/'tools/routing_replay/test_transfer_stage.py'
sys.argv=[str(tool),'--runtime-root',str(root/'src/runtime'),'--out',str(root/'jobs/test_workspace/transfer-stage'/uuid.uuid4().hex)]
runpy.run_path(str(tool),run_name='__main__')
