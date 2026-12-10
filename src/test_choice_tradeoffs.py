"""Registered actual-selector regression for transfer versus fare/quality."""
from pathlib import Path
import runpy,sys,uuid
root=Path(__file__).resolve().parents[1]
tool=root/'tools/routing_replay/test_choice_tradeoffs.py'
sys.argv=[str(tool),'--out',str(root/'jobs/test_workspace/choice-tradeoffs'/uuid.uuid4().hex)]
runpy.run_path(str(tool),run_name='__main__')
