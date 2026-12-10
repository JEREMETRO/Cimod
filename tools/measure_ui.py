"""External Windows UI meter. Launch argv directly, never through a shell.

The target writes first_frame JSON lines to MODIFIER_UI_EVENT_FILE. Frozen
startup starts before Popen, so extraction belongs to the measured interval.
Cold runs require real reboot evidence and are deliberately not supported by
the initial compatibility stage. No cache flushes or automatic reboot.
"""
import argparse
import ctypes
import hashlib
from ctypes import wintypes
import json
import importlib.util
import math
import os
from pathlib import Path
import platform
import statistics
import shutil
import subprocess
import sys
import tempfile
import time


def product_api():
    # File loading keeps the external meter usable both as a tools script and
    # from isolated stdlib tests. It does not execute the product or Qt imports.
    path = Path(__file__).with_name('product_ui_probe.py')
    spec = importlib.util.spec_from_file_location('modifier_product_trace_checks', path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def evaluate_budget(report, budget):
    """Pure full-product decision from retained raw traces; never launches a UI."""
    decision = {'status': 'failed', 'exit_code': 1, 'failures': [], 'metrics': [],
                'scope': 'declared_approved_budget_metrics', 'full_product_acceptance': False}
    def fail(code, message, **context):
        decision['failures'].append({'code': code, 'message': message, **context})
    if not isinstance(budget, dict) or budget.get('acceptance_enabled') is not True:
        fail('acceptance_disabled', 'Product budget acceptance is not explicitly enabled.')
        return decision
    if (budget.get('status') != 'approved_product_budget' or budget.get('target_kind') != 'full_product'
            or budget.get('schema_version') != 1):
        fail('budget_not_approved', 'An approved full-product budget contract is required.')
        return decision
    api = product_api()
    try:
        if not isinstance(report, dict) or report.get('schema_version') != 2 or report.get('target_kind') != 'full_product':
            raise ValueError('Legacy/minimal-probe report cannot certify the full product')
        api.environment_matches(report.get('environment', {}), budget.get('environment', {}))
    except (ValueError, TypeError, KeyError, AttributeError) as exc:
        fail('environment_or_target_mismatch', str(exc))
        return decision
    metrics = budget.get('metrics')
    if not isinstance(metrics, list) or not metrics:
        fail('invalid_budget', 'At least one explicit approved product metric is required.')
        return decision
    seen = set()
    for metric in metrics:
        context = {}
        try:
            if not isinstance(metric, dict):
                raise ValueError('Metric must be an object')
            context = {'metric': metric['metric'], 'scenario': metric['scenario']}
            identity = (metric['scenario'], metric['metric'])
            if identity in seen:
                raise ValueError('Duplicate budget metric')
            seen.add(identity)
            count = metric['sample_count']
            if isinstance(count, bool) or not isinstance(count, int) or count < 1:
                raise ValueError('sample_count must be a positive integer')
            api.number(metric['limit'])
            api.number(metric['baseline_p50'])
            api.number(metric['baseline_p95'])
            if not isinstance(metric.get('justification'), str) or not metric['justification'].strip():
                raise ValueError('Metric approval justification missing')
            record = report.get('scenarios', {}).get(metric['scenario'])
            if not isinstance(record, dict):
                raise ValueError('Required scenario/raw evidence missing')
            observed, samples = api.metric_value(record, metric, budget['environment'])
            decision['metrics'].append({**context, 'unit': metric['unit'], 'sample_count': samples,
                                        'observed': observed, 'limit': metric['limit']})
            if observed > metric['limit']:
                fail('limit_exceeded', 'Observed raw metric exceeds the approved limit.', **context)
        except (ValueError, TypeError, KeyError, AttributeError, ZeroDivisionError, OverflowError) as exc:
            fail('invalid_or_missing_evidence', str(exc), **context)
    if not decision['failures']:
        decision.update(status='passed', exit_code=0)
    return decision


def read_product_events(path, *, final=False):
    if not path.exists():
        return []
    text = path.read_text(encoding='utf-8')
    if final and text and not text.endswith('\n'):
        raise ValueError('Product exited with an incomplete retained event record')
    lines = text.splitlines()
    events = []
    for index, line in enumerate(lines):
        try:
            event = json.loads(line)
        except json.JSONDecodeError:
            if index == len(lines) - 1 and not text.endswith('\n'):
                break  # Retry only a concurrently incomplete final record.
            raise ValueError('Malformed retained product event')
        if not isinstance(event, dict):
            raise ValueError('Product event must be a JSON object')
        events.append(event)
    return events


def verify_product_artifact(artifact, argv):
    """Parent-side identity checks before launch; readonly Git/metadata only.

    This function is never called by the pure evaluate_budget path.
    """
    kind = artifact['kind']
    if kind not in {'source', 'frozen'}:
        raise ValueError('Actual product source/frozen artifact kind required')
    root = Path(__file__).resolve().parents[1]
    path = Path(artifact['path']).resolve()
    launched = Path(argv[1] if kind == 'source' and len(argv) >= 2 else argv[0]).resolve()
    expected_names = ({'Cimod.py', 'CIM2_Modifier.py'} if kind == 'source'
                      else {'Cimod.exe', 'CIM2_Modifier.exe'})
    if path != launched or path.name not in expected_names or not path.is_file():
        raise ValueError('Launch must name the actual product entry/EXE bound by artifact config')
    digest = hashlib.sha256(path.read_bytes()).hexdigest()
    if artifact.get('sha256') != digest:
        raise ValueError('Actual product artifact SHA256 mismatch')
    try:
        commit = subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=root, text=True).strip()
        dirty = subprocess.check_output(['git', 'status', '--porcelain'], cwd=root, text=True).strip()
    except (OSError, subprocess.CalledProcessError) as exc:
        raise ValueError('Actual source binding cannot be verified') from exc
    if dirty or artifact.get('source_head') != commit:
        raise ValueError('Product measurement requires matching clean committed source')
    if kind == 'source' and path.parent != root:
        raise ValueError('Source measurement must use this workspace actual product entry')
    if kind == 'frozen':
        metadata = json.loads((path.parent / 'VERSION.json').read_text(encoding='utf-8-sig'))
        if metadata.get('source_commit') != commit or metadata.get('sha256', {}).get(path.name) != digest:
            raise ValueError('Frozen candidate VERSION.json does not bind this EXE/current HEAD')
        artifact['exe_bytes'] = path.stat().st_size
    artifact['source_binding_verified'] = True
    return artifact


def verify_io_files(event, allowed_paths):
    """Parent hashes actual phase outputs before allowing the driver to continue."""
    phase = event['phase']
    required = {'input', 'output'} if phase == 'inspect' else {'input', 'output', 'sidecar', 'backup'}
    files = event['file_evidence']
    if len(files) != len(required) or {row['role'] for row in files} != required:
        raise ValueError('Actual IO phase file evidence missing/duplicated')
    observed = {}
    for row in files:
        path = Path(row['path']).resolve()
        if not any(path.is_relative_to(directory) for directory in allowed_paths):
            raise ValueError('IO evidence must stay within the fresh measurement copy/backups')
        declared = event.get(row['role'] + '_sha256')
        if row['role'] == 'sidecar' and event.get('sidecar_absent') is True:
            if declared is not None or path.exists():
                raise ValueError('Actual absent-sidecar state does not match restore evidence')
            observed[row['role']] = None
        else:
            digest = hashlib.sha256(path.read_bytes()).hexdigest()
            if not declared or digest != declared:
                raise ValueError('Actual IO phase output hash mismatch')
            observed[row['role']] = digest
    return {'phase': phase, 'checkpoint_id': event['checkpoint_id'], 'verified': True,
            'sha256': observed, 'files': files}


def sample_product_run(argv, output_dir, scenario, timeout, config, environment):
    """Launch the actual product argv; refuse missing hooks, never substitute probe.

    Config/events/control/raw samples remain on disk. The root-owned product
    driver performs actions and graceful shutdown through this protocol.
    """
    api = product_api()
    folder = Path(tempfile.mkdtemp(prefix='product-', dir=output_dir)).resolve()
    event_file, control_file = folder / 'events.jsonl', folder / 'control.jsonl'
    config_path = folder / 'config.json'
    workspace = Path(__file__).resolve().parents[1]
    io_directory = None
    if scenario == 'io' or (scenario == 'lifecycle' and config.get('cycle_kind') == 'file_session'):
        # Never accept a supplied Stage/game target. Only this freshly created
        # disposable canonical copy is passed to the reviewed product driver.
        copies = workspace / 'jobs/test_workspace'
        copies.mkdir(parents=True, exist_ok=True)
        io_directory = Path(tempfile.mkdtemp(prefix='ui-measurement-', dir=copies)).resolve()
        target = io_directory / 'Assembly-CSharp.dll'
        shutil.copy2(config['io_fixture_source'], target)
        config = {**config, 'io_target': str(target)}
    config = {**config, 'protocol': api.PROTOCOL, 'scenario': scenario,
              'event_file': str(event_file), 'control_file': str(control_file)}
    config_path.write_text(json.dumps(config, indent=2, ensure_ascii=False), encoding='utf-8')
    result = {'status': 'failed', 'events': [], 'raw_samples': [], 'artifact': config['artifact'],
              'environment': environment, 'config': str(config_path), 'pid_tree': [],
              'io_file_verifications': []}
    seen, checkpoints = set(), set()
    shutdown_sent, child = False, None
    frame, idle_index = None, 0
    def control(command, **fields):
        with control_file.open('a', encoding='utf-8') as stream:
            stream.write(json.dumps({'command': command, **fields}) + '\n')
    def memory(now, checkpoint_id=None):
        pids = process_tree(child.pid)
        seen.update(pids)
        rows, errors = [], []
        for pid in pids:
            try:
                rows.append(private_usage(pid))
            except OSError as exc:
                errors.append({'pid': pid, 'error': str(exc)})
        if not pids or (frame is not None and frame['pid'] not in pids):
            errors.append({'code': 'missing_owned_ui_tree'})
        complete = bool(pids) and not errors and {row['pid'] for row in rows} == set(pids)
        row = {'timestamp_ns': now, 'discovered_pids': pids, 'processes': rows, 'errors': errors,
               'complete': complete, 'private_usage_bytes': sum(item['private_usage_bytes'] for item in rows) if complete else None}
        if checkpoint_id is not None:
            row['checkpoint_id'] = checkpoint_id
        result['raw_samples'].append(row)
    try:
        with (folder / 'stdout.log').open('w', encoding='utf-8') as stdout, (folder / 'stderr.log').open('w', encoding='utf-8') as stderr:
            result['parent_launch_ns'] = time.perf_counter_ns()
            child = subprocess.Popen([*argv, '--ui-measurement-config', str(config_path)], shell=False,
                                     stdout=stdout, stderr=stderr,
                                     env={**os.environ, 'TEMP': str(folder), 'TMP': str(folder)})
            result['root_pid'] = child.pid
            while child.poll() is None:
                now = time.perf_counter_ns()
                if (now - result['parent_launch_ns']) / 1e9 > timeout:
                    raise ValueError('Actual product exceeded timeout; forced cleanup is a failed run')
                result['events'] = read_product_events(event_file)
                frame = next((event for event in result['events'] if event.get('event') == 'first_frame'), None)
                if frame:
                    if frame.get('protocol') != api.PROTOCOL or frame.get('target_kind') != 'full_product':
                        raise ValueError('Old/minimal probe cannot satisfy product handshake')
                    result['ui_pid'] = frame['pid']
                complete = any(event.get('event') == 'scenario_complete' and event.get('scenario') == scenario and event.get('ok') is True for event in result['events'])
                if frame and scenario == 'idle':
                    deadline = frame['timestamp_ns'] + (30 + idle_index) * 1_000_000_000
                    if idle_index < 60 and now >= deadline:
                        memory(now)
                        idle_index += 1
                elif not shutdown_sent:
                    memory(now)
                for event in result['events']:
                    checkpoint = event.get('checkpoint_id') if event.get('event') == 'memory_checkpoint' else None
                    if checkpoint and checkpoint not in checkpoints:
                        memory(time.perf_counter_ns(), checkpoint)
                        checkpoints.add(checkpoint)
                        control('checkpoint_ack', checkpoint_id=checkpoint)
                    io_checkpoint = event.get('checkpoint_id') if event.get('event') == 'io_verified' else None
                    if io_checkpoint and io_checkpoint not in checkpoints:
                        if io_directory is None:
                            raise ValueError('Unexpected IO phase without a fresh disposable target')
                        verification = verify_io_files(event, [io_directory, (workspace / 'jobs/backups').resolve()])
                        result['io_file_verifications'].append(verification)
                        checkpoints.add(io_checkpoint)
                        control('checkpoint_ack', checkpoint_id=io_checkpoint)
                if (frame and scenario == 'startup') or complete:
                    if not shutdown_sent:
                        control('shutdown')
                        shutdown_sent = True
                time.sleep(.01 if scenario == 'startup' else .05)
            child.wait(timeout=10)
            result['exit_code'] = child.returncode
        result['events'] = read_product_events(event_file, final=True)
        if child.returncode != 0 or not shutdown_sent:
            raise ValueError('Product failed/exited before measurement and graceful shutdown')
        if not any(event.get('event') == 'worker_stopped' for event in result['events']):
            raise ValueError('No actual graceful worker-stopped evidence')
        if any(not row['complete'] for row in result['raw_samples']):
            raise ValueError('Incomplete live PID-tree memory sample')
        result['status'] = 'measured'
        frame = api.frame_for(result, environment, config['artifact'])
        result['first_frame_ms'] = (frame['timestamp_ns'] - result['parent_launch_ns']) / 1e6
        result['startup_segments_ms'] = {
            'launch_to_python_entry_including_unpack': (frame['process_entry_ns'] - result['parent_launch_ns']) / 1e6,
            'entry_to_imports_finished': (frame['imports_finished_ns'] - frame['process_entry_ns']) / 1e6,
            'imports_finished_to_first_frame': (frame['timestamp_ns'] - frame['imports_finished_ns']) / 1e6,
        }
        if scenario == 'idle':
            api.idle_values(result, frame)
        elif scenario in {'navigation', 'resize'}:
            api.input_latencies(result, scenario)
            api.heartbeat_values(result)
        elif scenario == 'io':
            api.io_values(result)
            api.heartbeat_values(result)
        elif scenario == 'lifecycle':
            kind = config.get('cycle_kind')
            if kind not in {'file_session', 'child_window'}:
                raise ValueError('Lifecycle requires explicit actual file_session/child_window driver')
            api.lifecycle_values(result, kind)
    except (ValueError, OSError, KeyError, TypeError) as exc:
        result.update(status='failed', error=str(exc))
    finally:
        try:
            if child is not None and child.poll() is None:
                # Only this launch's descendants. Never a game/external UI target.
                result['forced_cleanup'] = True
                result['status'] = 'failed'
                for pid in reversed(process_tree(child.pid)):
                    subprocess.run(['taskkill', '/PID', str(pid), '/T', '/F'], capture_output=True)
                if child.poll() is None:
                    child.terminate()  # Direct Popen-owned process if tree discovery raced.
                child.wait(timeout=10)
                result['exit_code'] = child.returncode
        except (OSError, subprocess.SubprocessError) as exc:
            result.update(status='failed', cleanup_error=str(exc))
        result['pid_tree'] = sorted(seen)
        (folder / 'run.json').write_text(json.dumps(result, indent=2, ensure_ascii=False), encoding='utf-8')
    return result


def process_tree(root_pid):
    """Snapshot the live descendant PIDs, including onefile bootloader children."""
    class Entry(ctypes.Structure):
        _fields_ = [('dwSize', wintypes.DWORD), ('cntUsage', wintypes.DWORD),
                    ('th32ProcessID', wintypes.DWORD), ('th32DefaultHeapID', ctypes.c_size_t),
                    ('th32ModuleID', wintypes.DWORD), ('cntThreads', wintypes.DWORD),
                    ('th32ParentProcessID', wintypes.DWORD), ('pcPriClassBase', wintypes.LONG),
                    ('dwFlags', wintypes.DWORD), ('szExeFile', wintypes.WCHAR * 260)]
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    kernel.CreateToolhelp32Snapshot.argtypes = [wintypes.DWORD, wintypes.DWORD]
    kernel.CreateToolhelp32Snapshot.restype = wintypes.HANDLE
    kernel.Process32FirstW.argtypes = [wintypes.HANDLE, ctypes.POINTER(Entry)]
    kernel.Process32NextW.argtypes = [wintypes.HANDLE, ctypes.POINTER(Entry)]
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    snapshot = kernel.CreateToolhelp32Snapshot(2, 0)
    if snapshot == ctypes.c_void_p(-1).value:
        raise ctypes.WinError(ctypes.get_last_error())
    parents = {}
    entry = Entry()
    entry.dwSize = ctypes.sizeof(Entry)
    try:
        available = kernel.Process32FirstW(snapshot, ctypes.byref(entry))
        while available:
            parents[int(entry.th32ProcessID)] = int(entry.th32ParentProcessID)
            available = kernel.Process32NextW(snapshot, ctypes.byref(entry))
    finally:
        kernel.CloseHandle(snapshot)
    found = {root_pid}
    while True:
        added = {pid for pid, parent in parents.items() if parent in found} - found
        if not added:
            return sorted(found & parents.keys())
        found.update(added)


def private_usage(pid):
    """PROCESS_MEMORY_COUNTERS_EX.PrivateUsage is private commit, not RSS."""
    class Counters(ctypes.Structure):
        _fields_ = [('cb', wintypes.DWORD), ('PageFaultCount', wintypes.DWORD)] + [
            (name, ctypes.c_size_t) for name in (
                'PeakWorkingSetSize', 'WorkingSetSize', 'QuotaPeakPagedPoolUsage',
                'QuotaPagedPoolUsage', 'QuotaPeakNonPagedPoolUsage', 'QuotaNonPagedPoolUsage',
                'PagefileUsage', 'PeakPagefileUsage', 'PrivateUsage')]
    kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    psapi = ctypes.WinDLL('psapi', use_last_error=True)
    kernel.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    kernel.OpenProcess.restype = wintypes.HANDLE
    kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    psapi.GetProcessMemoryInfo.argtypes = [wintypes.HANDLE, ctypes.POINTER(Counters), wintypes.DWORD]
    kernel.GetProcessHandleCount.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD)]
    handle = kernel.OpenProcess(0x1000 | 0x10, False, pid)
    if not handle:
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        counters = Counters()
        counters.cb = ctypes.sizeof(counters)
        if not psapi.GetProcessMemoryInfo(handle, ctypes.byref(counters), counters.cb):
            raise ctypes.WinError(ctypes.get_last_error())
        count = wintypes.DWORD()
        if not kernel.GetProcessHandleCount(handle, ctypes.byref(count)):
            raise ctypes.WinError(ctypes.get_last_error())
        return {'pid': pid, 'private_usage_bytes': int(counters.PrivateUsage), 'handles': count.value}
    finally:
        kernel.CloseHandle(handle)


def sample_run(argv, output_dir, scenario, timeout):
    with tempfile.TemporaryDirectory(prefix='measurement-', dir=output_dir) as folder:
        event_file = Path(folder) / 'events.jsonl'
        stdout_path = output_dir / (Path(folder).name + '.stdout.log')
        stderr_path = output_dir / (Path(folder).name + '.stderr.log')
        result = {'status': 'failed', 'events': [], 'raw_samples': [], 'pid_tree': [],
                  'stdout': str(stdout_path), 'stderr': str(stderr_path)}
        with stdout_path.open('w', encoding='utf-8') as stdout, stderr_path.open('w', encoding='utf-8') as stderr:
            start = time.perf_counter_ns()
            result['parent_launch_ns'] = start
            child = subprocess.Popen(argv, shell=False, stdout=stdout, stderr=stderr,
                                     env={**os.environ, 'MODIFIER_UI_EVENT_FILE': str(event_file),
                                          'TEMP': folder, 'TMP': folder})
            result['root_pid'] = child.pid
            seen = set()
            first_frame = None
            idle_index = 0
            try:
                while child.poll() is None:
                    now = time.perf_counter_ns()
                    if (now - start) / 1e9 > timeout:
                        result['error'] = 'Target exceeded measurement timeout.'
                        break
                    if event_file.exists():
                        lines = event_file.read_text(encoding='utf-8').splitlines()
                        events = []
                        for line in lines:
                            try:
                                events.append(json.loads(line))
                            except json.JSONDecodeError:
                                pass  # A concurrently written final line is read on the next poll.
                        result['events'] = events
                        first_frame = next((e for e in events if e.get('event') == 'first_frame'), None)
                    if first_frame and scenario == 'idle':
                        idle_end = first_frame['timestamp_ns'] + 90_000_000_000
                        if now >= idle_end:
                            result['status'] = 'measured'
                            break
                        # Absolute deadlines at +30,+31,...,+89 seconds.
                        # Collection cost must not be added to the next period.
                        deadline = (first_frame['timestamp_ns'] + (30 + idle_index) * 1_000_000_000
                                    if idle_index < 60 else idle_end)
                        if now < deadline:
                            time.sleep(min(1, (deadline - now) / 1e9))
                            continue
                    pids = process_tree(child.pid)
                    seen.update(pids)
                    rows, errors = [], []
                    for pid in pids:
                        try:
                            rows.append(private_usage(pid))
                        except OSError as exc:
                            errors.append({'pid': pid, 'error': str(exc)})
                    if not pids:
                        errors.append({'code': 'empty_pid_tree', 'error': 'No live owned process discovered.'})
                    if first_frame and first_frame['pid'] not in pids:
                        errors.append({'code': 'missing_ui_pid', 'pid': first_frame['pid'],
                                       'error': 'Active UI PID is absent from the discovered tree.'})
                    complete = bool(pids) and not errors and {r['pid'] for r in rows} == set(pids)
                    result['raw_samples'].append({'timestamp_ns': now, 'processes': rows,
                                                 'discovered_pids': pids, 'complete': complete,
                                                 'private_usage_bytes': sum(r['private_usage_bytes'] for r in rows) if complete else None,
                                                 'errors': errors})
                    if first_frame and scenario == 'idle':
                        idle_index += 1
                    if first_frame and scenario == 'startup':
                        result['status'] = 'measured'
                        break
                    if not (first_frame and scenario == 'idle'):
                        time.sleep(0.01)
                if first_frame:
                    result['first_frame_ms'] = (first_frame['timestamp_ns'] - start) / 1e6
                    result['frozen'] = first_frame.get('frozen')
                    result['ui_pid'] = first_frame['pid']
                    if 'process_entry_ns' in first_frame and 'imports_finished_ns' in first_frame:
                        result['startup_segments_ms'] = {
                            'launch_to_python_entry_including_unpack': (first_frame['process_entry_ns'] - start) / 1e6,
                            'qt_imports': (first_frame['imports_finished_ns'] - first_frame['process_entry_ns']) / 1e6,
                            'app_to_first_frame': (first_frame['timestamp_ns'] - first_frame['imports_finished_ns']) / 1e6,
                        }
                else:
                    result.setdefault('error', 'No first_frame event received; construction/show timing is not accepted.')
                if scenario == 'idle' and first_frame:
                    result['idle_samples'] = [row for row in result['raw_samples']
                                              if first_frame['timestamp_ns'] + 30_000_000_000 <= row['timestamp_ns']
                                              < first_frame['timestamp_ns'] + 90_000_000_000]
                    if len(result['idle_samples']) < 60 or first_frame.get('clr_loaded') is not False:
                        result.update(status='failed', error='Idle requires 60 samples after 30s and an unloaded CLR at first frame; whole-idle CLR needs separate evidence.')
                if any(not row['complete'] for row in result['raw_samples']):
                    result.update(status='failed', error='Incomplete PrivateUsage PID-tree samples are not acceptable.')
                result['pid_tree'] = sorted(seen)
            finally:
                if child.poll() is None:
                    # Only meter-owned probe/UI processes; never a game process.
                    for pid in reversed(process_tree(child.pid)):
                        subprocess.run(['taskkill', '/PID', str(pid), '/T', '/F'], capture_output=True)
                child.wait(timeout=10)
                result['exit_code'] = child.returncode
        return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--command-json')
    parser.add_argument('--mode', choices=['cold', 'warm'])
    parser.add_argument('--runs', type=int)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--scenario', choices=['startup', 'idle', 'navigation', 'resize', 'io', 'lifecycle'], default='startup')
    parser.add_argument('--budget', type=Path)
    parser.add_argument('--evaluate-report', type=Path, help='Pure decision on retained full-product raw evidence; no target launch')
    parser.add_argument('--product-config', type=Path, help='Opt-in real product protocol; requires root-owned entry/window wiring')
    parser.add_argument('--environment', type=Path, help='Released current measurement environment, independently captured by controller')
    parser.add_argument('--timeout', type=float, default=120)
    args = parser.parse_args()
    report = {'schema_version': 1, 'status': 'not_run', 'mode': args.mode,
              'scenario': args.scenario, 'samples': [], 'windows': platform.platform(),
              'acceptance_status': 'not_evaluated',
              'memory_metric': 'PROCESS_MEMORY_COUNTERS_EX.PrivateUsage',
              'cache_conditions': 'warm=new process; OS caches untouched',
              'cold': {'status': 'not_run', 'reason': 'No verified post-reboot evidence supplied.'}}
    try:
        inputs = [path for path in (args.budget, args.evaluate_report, args.product_config, args.environment) if path]
        if any(args.output.resolve() == path.resolve() for path in inputs):
            # Refuse before the final report writer, preserving all input evidence.
            parser.error('output must differ from every input evidence/config file')
        if (args.evaluate_report or args.product_config) and args.output.exists():
            parser.error('preserve existing product evidence; choose a new output path')
        if args.evaluate_report:
            if not args.budget or args.command_json or args.product_config or args.environment:
                raise ValueError('Offline evaluation requires only evaluate-report, budget and output.')
            raw_report = json.loads(args.evaluate_report.read_text(encoding='utf-8-sig'))
            budget = json.loads(args.budget.read_text(encoding='utf-8-sig'))
            decision = evaluate_budget(raw_report, budget)
            report.update(schema_version=2, status=decision['status'],
                          acceptance_status=decision['status'], decision=decision,
                          evaluated_report=str(args.evaluate_report), budget=str(args.budget))
            args.output.parent.mkdir(parents=True, exist_ok=True)
            args.output.write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding='utf-8')
            return decision['exit_code']
        if not args.command_json or not args.mode or args.runs is None:
            raise ValueError('Collection requires command-json, mode and runs.')
        argv = json.loads(args.command_json)
        if not isinstance(argv, list) or not argv or not all(isinstance(a, str) and a for a in argv):
            raise ValueError('command-json must be a nonempty argv array of strings.')
        if args.runs < 1 or not math.isfinite(args.timeout) or args.timeout <= 0:
            raise ValueError('runs and timeout must be positive.')
        if args.mode == 'cold':
            raise ValueError('Cold startup needs separately verified real reboot evidence; no runs performed.')
        if sys.platform != 'win32':
            raise ValueError('Windows PrivateUsage measurement is unavailable on this platform.')
        if args.product_config:
            if not args.environment:
                raise ValueError('Full-product collection requires current independently captured environment.')
            if args.output.exists():
                parser.error('preserve existing full-product report; choose a new output path')
            config = json.loads(args.product_config.read_text(encoding='utf-8-sig'))
            environment = json.loads(args.environment.read_text(encoding='utf-8-sig'))
            api = product_api()
            api.environment_matches(environment, environment)
            if not isinstance(config, dict) or config.get('protocol') != api.PROTOCOL:
                raise ValueError('Product config protocol missing/mismatched')
            budget = None
            if args.budget:
                budget = json.loads(args.budget.read_text(encoding='utf-8-sig'))
                if budget.get('acceptance_enabled') is not True:
                    report['code'] = 'acceptance_disabled'
                    raise ValueError('Budget acceptance disabled; no product target launched.')
                if budget.get('status') != 'approved_product_budget' or budget.get('target_kind') != 'full_product':
                    raise ValueError('Full-product budget must be explicitly approved before collection.')
                api.environment_matches(environment, budget.get('environment', {}))
            artifact = verify_product_artifact(config['artifact'], argv)
            config['artifact'] = artifact
            kind = artifact['kind']
            if args.scenario in {'io', 'lifecycle'}:
                if args.scenario == 'io' or config.get('cycle_kind') == 'file_session':
                    source = Path(config['io_fixture_source']).resolve()
                    allowed = (Path(__file__).resolve().parents[1] / 'data/test_Assembly-CSharp.dll').resolve()
                    canonical = '2bd1ca1353c228fbbcc04df2355d9cbc545f29ddd06ec1c10a6dd62d7bfda4d2'
                    if source != allowed or not source.is_file() or hashlib.sha256(source.read_bytes()).hexdigest() != canonical:
                        raise ValueError('Real IO requires this workspace canonical fixture; meter creates a fresh jobs/test_workspace copy')
            suffix = {'startup': 'warm_startup', 'idle': 'idle_no_file',
                      'navigation': 'navigation', 'resize': 'resize', 'io': 'io',
                      'lifecycle': 'lifecycle_' + str(config.get('cycle_kind', 'missing'))}[args.scenario]
            scenario_name = kind + '_' + suffix
            report.update(schema_version=2, target_kind='full_product', environment=environment,
                          environment_capture_origin='controller supplied snapshot; matched against each actual target event',
                          argv=argv, artifact=artifact, scenarios={})
            args.output.parent.mkdir(parents=True, exist_ok=True)
            runs = [sample_product_run(argv, args.output.parent, args.scenario, args.timeout, config, environment)
                    for _ in range(args.runs)]
            report['samples'] = runs
            report['status'] = 'measured' if all(run['status'] == 'measured' for run in runs) else 'failed'
            report['scenarios'][scenario_name] = {'status': report['status'], 'target_kind': 'full_product',
                                                 'environment': environment, 'artifact': artifact, 'runs': runs}
            if kind == 'frozen':
                report['scenarios']['frozen_exe_size'] = {'status': 'measured', 'target_kind': 'full_product',
                                                        'environment': environment, 'artifact': artifact}
            if budget is not None:
                decision = evaluate_budget(report, budget)
                report.update(decision=decision, acceptance_status=decision['status'])
                if decision['exit_code'] != 0:
                    report['status'] = 'failed'
            args.output.write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding='utf-8')
            return 0 if report['status'] == 'measured' else 1
        if args.environment:
            raise ValueError('environment is for explicit full-product collection only')
        if args.scenario not in ('startup', 'idle'):
            raise ValueError('This scenario requires the Task 10 target event adapter; not implemented yet.')
        if args.budget:
            report['code'] = 'budget_acceptance_not_implemented'
            raise ValueError('Budget acceptance is not implemented in Task 1; collection-only without --budget is supported.')
        args.output.parent.mkdir(parents=True, exist_ok=True)
        report['argv'] = argv
        for _ in range(args.runs):
            report['samples'].append(sample_run(argv, args.output.parent, args.scenario, args.timeout))
        report['status'] = 'measured' if all(r['status'] == 'measured' for r in report['samples']) else 'failed'
        values = [r['first_frame_ms'] for r in report['samples'] if 'first_frame_ms' in r]
        if values:
            report['first_frame_ms'] = {'p50': statistics.median(values),
                                         'p95': sorted(values)[max(0, math.ceil(.95 * len(values)) - 1)]}
    except (ValueError, OSError, KeyError, TypeError, AttributeError) as exc:
        report['error'] = str(exc)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(report, indent=2, ensure_ascii=False), encoding='utf-8')
    return 0 if report['status'] == 'measured' else 1


if __name__ == '__main__':
    raise SystemExit(main())
