"""Registered request-private timetable buffer ownership/refresh regression."""
from pathlib import Path
import runpy,sys
root=Path(__file__).resolve().parents[1]
tool=root/'tools/routing_replay/test_line_view_pool.py'
sys.argv=[str(tool),'--out',str(root/'jobs/test_workspace/line-view-pool')]
runpy.run_path(str(tool),run_name='__main__')
