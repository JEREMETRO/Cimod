"""Non-destructive ruleset parser/write smoke test."""
from pathlib import Path
import shutil
import tempfile
from cim2_modifier import RulesetEditor, sha256

ROOT = Path(__file__).resolve().parents[1]
source = ROOT / "data/fixtures/Real.ruleset"
if not source.exists():
    raise SystemExit("ruleset test source is unavailable")
with tempfile.TemporaryDirectory(dir=ROOT / "jobs" / "test_workspace") as d:
    target = Path(d) / "Real.ruleset"
    shutil.copy2(source, target)
    before = sha256(target)
    values = RulesetEditor(target).read_values()
    assert values
    key = next(iter(values))
    RulesetEditor(target).write_values({key: values[key]})
    assert sha256(target) == before
print("ruleset read/write atomic smoke test passed")
