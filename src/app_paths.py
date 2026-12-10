"""Keep runtime data outside source, release packages and build candidates."""
from pathlib import Path
import os
import sys

FROZEN = getattr(sys, "frozen", False)
RESOURCE_ROOT = Path(getattr(sys, "_MEIPASS", Path(__file__).resolve().parents[1]))
if FROZEN:
    executable_dir = Path(sys.executable).resolve().parent
    PROJECT_ROOT = next((p for p in (executable_dir, *executable_dir.parents)
                         if (p / '.cim2-modifier-workspace').is_file()), None)
    if PROJECT_ROOT is None:
        PROJECT_ROOT = Path(os.environ.get('LOCALAPPDATA', Path.home())) / 'CIM2_Modifier'
else:
    PROJECT_ROOT = Path(__file__).resolve().parents[1]
JOBS_ROOT = PROJECT_ROOT / 'jobs'
BACKUP_ROOT = JOBS_ROOT / 'backups'
