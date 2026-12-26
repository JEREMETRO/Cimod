"""Run each script in a fresh CLR process, with bounded runtime and saved logs."""
from pathlib import Path
import subprocess
import sys
import json
import argparse
import hashlib
import os
from datetime import datetime, timezone

root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root / 'src'))
from validation_manifest import TESTS

tests = list(TESTS)
parser = argparse.ArgumentParser()
parser.add_argument('--only', nargs='+', choices=tests, help='Run selected registered tests in separate processes')
parser.add_argument('--output', type=Path, default=root / 'jobs/validation', help='Keep this run under a new jobs directory')
parser.add_argument('--temporary-root', type=Path, help='Use an explicit directory for per-test temporary files')
args = parser.parse_args()
out = args.output.resolve()
if not out.is_relative_to((root / 'jobs').resolve()):
    parser.error('--output must be under this workspace jobs directory')
out.mkdir(parents=True, exist_ok=True)
temporary_root = args.temporary_root.resolve() if args.temporary_root else out / 'temp'
temporary_root.mkdir(parents=True, exist_ok=True)
tests = args.only or tests
def source_hashes():
    return {str(p.relative_to(root)).replace('\\', '/'): hashlib.sha256(p.read_bytes()).hexdigest()
            for p in sorted((root / 'src').rglob('*'))
            if p.is_file() and p.suffix in ('.py', '.cs', '.svg', '.ico', '.png')}

before = source_hashes()
started = datetime.now(timezone.utc).isoformat()
results = {}
for test in tests:
    temporary = temporary_root / Path(test).stem
    temporary.mkdir(parents=True, exist_ok=True)
    environment = dict(os.environ, TEMP=str(temporary), TMP=str(temporary))
    with (out / (test + '.log')).open('wb') as log:
        try:
            # Native transaction and compatibility suites repeatedly stage and
            # reread complete managed assemblies. Keep a bounded window for
            # slow Windows I/O and CLR startup without skipping any assertion.
            # The real object-display service suite exercises multiple full
            # assembly transactions and rollback; do not truncate the final
            # independent-save case on slow Windows storage.
            # Round trips rebuild both complete engines and verify every
            # preserved setting. Keep a bound for the whole sequence.
            timeout = {'test_object_display_service.py': 1800,
                       'test_route_mode_service.py': 4800,
                       'test_chain_model.py': 2400}.get(test, 900)
            result = subprocess.run([sys.executable, str(root / "src" / test)], cwd=root,
                                    stdout=log, stderr=subprocess.STDOUT, timeout=timeout,
                                    env=environment)
            results[test] = result.returncode
        except subprocess.TimeoutExpired:
            results[test] = 'timeout'
    print(test, results[test], flush=True)
(out / 'results.json').write_text(json.dumps(results, indent=2), encoding='utf-8')
unchanged = source_hashes() == before
(out / 'manifest.json').write_text(json.dumps(dict(started_utc=started,
    finished_utc=datetime.now(timezone.utc).isoformat(), full_suite=not args.only,
    interpreter=sys.executable, qt_platform=os.environ.get('QT_QPA_PLATFORM'),
    temporary_root=str(temporary_root),
    sources=before, sources_unchanged=unchanged, tests=tests, results=results), indent=2), encoding='utf-8')
assert unchanged, 'Source changed during validation; this run cannot validate a single revision'
sys.exit(any(code != 0 for code in results.values()))
