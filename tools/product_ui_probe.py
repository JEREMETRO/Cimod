"""Opt-in trace boundary for the real product, plus pure raw-trace checks.

This module has no standalone GUI launcher. Root must wire ProductTrace into
the real application; importing it does not import Qt, initialize CLR, or sample.
"""
from __future__ import annotations

import ctypes
from ctypes import wintypes
from copy import deepcopy
from datetime import datetime, timezone
from functools import lru_cache
import json
import math
import os
from pathlib import Path
import sys
import threading
import time
import uuid

PROTOCOL = 'modifier-product-ui-v1'
ENVIRONMENT_FIELDS = ('os', 'machine', 'cpu', 'python', 'qt', 'power_scheme',
                      'remote_session', 'load_condition', 'antivirus')
DISPLAY_FIELDS = ('screen', 'dpr', 'renderer', 'scale_mode')


@lru_cache(maxsize=3)
def _environment_library(name):
    """Real system libraries are lazy: pure fixture paths never call this."""
    if sys.platform != 'win32':
        raise OSError('Actual target environment queries require Windows')
    return ctypes.WinDLL(name, use_last_error=True, winmode=0x00000800)


def _environment_os():
    import winreg
    with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE,
                        r'SOFTWARE\Microsoft\Windows NT\CurrentVersion', 0,
                        winreg.KEY_READ | winreg.KEY_WOW64_64KEY) as key:
        major = winreg.QueryValueEx(key, 'CurrentMajorVersionNumber')[0]
        minor = winreg.QueryValueEx(key, 'CurrentMinorVersionNumber')[0]
        build = winreg.QueryValueEx(key, 'CurrentBuildNumber')[0]
        revision = winreg.QueryValueEx(key, 'UBR')[0]
    if any(type(value) is not int or value < 0 for value in (major, minor, revision)) or not str(build).isdigit():
        raise ValueError('Unknown Windows registry build inventory')
    return f'Windows NT {major}.{minor}.{build}.{revision}'


def _environment_machine():
    kernel = _environment_library('kernel32.dll')
    kernel.GetCurrentProcess.restype = wintypes.HANDLE
    query = kernel.IsWow64Process2
    query.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.USHORT), ctypes.POINTER(wintypes.USHORT)]
    query.restype = wintypes.BOOL
    process, native = wintypes.USHORT(), wintypes.USHORT()
    if not query(kernel.GetCurrentProcess(), ctypes.byref(process), ctypes.byref(native)):
        raise ctypes.WinError(ctypes.get_last_error())
    names = {0x014c: 'x86', 0x8664: 'AMD64', 0xaa64: 'ARM64'}
    if native.value not in names:
        raise ValueError('Unknown native machine architecture')
    return names[native.value]


def _environment_cpu():
    import winreg
    with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE,
                        r'HARDWARE\DESCRIPTION\System\CentralProcessor\0') as key:
        value, kind = winreg.QueryValueEx(key, 'ProcessorNameString')
    if kind != winreg.REG_SZ:
        raise ValueError('Unknown CPU registry inventory type')
    return value


def _environment_power():
    class Guid(ctypes.Structure):
        _fields_ = [('data1', wintypes.DWORD), ('data2', wintypes.WORD),
                    ('data3', wintypes.WORD), ('data4', wintypes.BYTE * 8)]
    pointer = ctypes.POINTER(Guid)()
    power = _environment_library('PowrProf.dll').PowerGetActiveScheme
    power.argtypes = [wintypes.HKEY, ctypes.POINTER(ctypes.POINTER(Guid))]
    power.restype = wintypes.DWORD
    free = _environment_library('kernel32.dll').LocalFree
    free.argtypes = [wintypes.HLOCAL]
    free.restype = wintypes.HLOCAL
    try:
        error = power(None, ctypes.byref(pointer))
        if error or not pointer:
            raise OSError(error, 'Active power scheme query failed')
        return str(uuid.UUID(bytes_le=ctypes.string_at(pointer, 16)))
    finally:
        if pointer and free(ctypes.cast(pointer, ctypes.c_void_p)):
            raise OSError('Active power scheme returned memory could not be freed')


def _environment_remote():
    library = _environment_library('wtsapi32.dll')
    query = library.WTSQuerySessionInformationW
    query.argtypes = [wintypes.HANDLE, wintypes.DWORD, ctypes.c_int,
                      ctypes.POINTER(ctypes.c_void_p), ctypes.POINTER(wintypes.DWORD)]
    query.restype = wintypes.BOOL
    library.WTSFreeMemory.argtypes = [ctypes.c_void_p]
    library.WTSFreeMemory.restype = None
    buffer, length = ctypes.c_void_p(), wintypes.DWORD()
    try:
        # Current local server/current calling session; protocol info class 16.
        if not query(None, 0xffffffff, 16, ctypes.byref(buffer), ctypes.byref(length)):
            raise ctypes.WinError(ctypes.get_last_error())
        if not buffer or length.value < ctypes.sizeof(wintypes.USHORT):
            raise ValueError('Current session protocol data unavailable')
        protocol = ctypes.cast(buffer, ctypes.POINTER(wintypes.USHORT)).contents.value
        if protocol not in (0, 2):
            raise ValueError('Current session protocol unknown/reserved')
        return protocol == 2
    finally:
        if buffer:
            library.WTSFreeMemory(buffer)


def _native_environment_readers():
    return {'os': _environment_os, 'machine': _environment_machine,
            'cpu': _environment_cpu,
            'python': lambda: '.'.join(map(str, sys.version_info[:3])),
            'power_scheme': _environment_power, 'remote_session': _environment_remote}


def _environment_text(value, field):
    if not isinstance(value, str) or not value.strip():
        raise ValueError(f'Unknown environment field: {field}')
    value = value.strip()
    if any(token in value.casefold() for token in ('unknown', 'unverified', 'not_run', 'not queried', '未知', '未验证', '未查询')):
        raise ValueError(f'Unknown environment field: {field}')
    return value


def _context_records(context, now):
    if not isinstance(now, datetime) or now.utcoffset() != timezone.utc.utcoffset(now):
        raise ValueError('Actual context check requires an aware UTC time')
    result = {}
    for field in ('load_condition', 'antivirus'):
        record = context.get(field) if isinstance(context, dict) else None
        if not isinstance(record, dict) or record.get('verified') is not True:
            raise ValueError(f'Controller evidence not verified: {field}')
        source = record.get('source')
        if source not in {'controller_observation', 'controller_evidence'}:
            raise ValueError(f'Controller evidence source missing: {field}')
        value = _environment_text(record.get('value'), field)
        reference = _environment_text(record.get('reference'), field + '_reference')
        try:
            observed = datetime.fromisoformat(record['observed_at_utc'].replace('Z', '+00:00'))
            valid_until = datetime.fromisoformat(record['valid_until_utc'].replace('Z', '+00:00'))
        except (KeyError, TypeError, AttributeError, ValueError) as exc:
            raise ValueError(f'Controller evidence times missing: {field}') from exc
        if (observed.utcoffset() != timezone.utc.utcoffset(observed)
                or valid_until.utcoffset() != timezone.utc.utcoffset(valid_until)
                or not observed <= now <= valid_until):
            raise ValueError(f'Controller evidence stale/future/non-UTC: {field}')
        result[field] = {**deepcopy(record), 'value': value, 'reference': reference,
                         'automatic': False}
    return result


class TargetEnvironmentProvider:
    """Explicit measurement-mode provider; no background polling/Qt imports.

    Real readers are not invoked at import. Complete fixture injection forbids
    an omitted test field from falling back to an actual native query.
    Use on its owning UI/adapter thread; controller proofs do not measure load.
    """
    def __init__(self, controller_context, *, qt_version_reader, readers=None,
                 monotonic_ns=None, utc_now=None):
        required = {'os', 'machine', 'cpu', 'python', 'power_scheme', 'remote_session'}
        if readers is not None and (not isinstance(readers, dict) or set(readers) != required
                                    or not all(callable(reader) for reader in readers.values())):
            raise ValueError('Complete six-field fixture reader mapping required')
        if not callable(qt_version_reader):
            raise ValueError('Actual adapter Qt runtime version callback required')
        self._clock = monotonic_ns or time.perf_counter_ns
        self._utc = utc_now or (lambda: datetime.now(timezone.utc))
        self._owner_thread = threading.get_ident()
        self._context = deepcopy(controller_context)
        _context_records(self._context, self._utc())
        self._mode = 'native' if readers is None else 'fixture'
        self._readers = _native_environment_readers() if readers is None else dict(readers)
        self._base, self._base_evidence = {}, {}
        for field in ('os', 'machine', 'cpu', 'python'):
            value, evidence = self._read(field, self._readers[field])
            self._base[field], self._base_evidence[field] = value, evidence
        value, evidence = self._read('qt', qt_version_reader, source='adapter_runtime_callback')
        self._base['qt'], self._base_evidence['qt'] = value, evidence
        self._dynamic, self._dynamic_evidence, self._dynamic_at = {}, {}, None

    def _read(self, field, reader, source=None):
        started = self._clock()
        sources = {'os': 'windows_registry_build', 'machine': 'IsWow64Process2',
                   'cpu': 'windows_registry_cpu_inventory', 'python': 'sys.version_info',
                   'power_scheme': 'PowerGetActiveScheme', 'remote_session': 'WTSClientProtocolType'}
        try:
            value = reader()
            if field == 'remote_session':
                if type(value) is not bool:
                    raise ValueError('Remote session is not a known boolean')
            else:
                value = _environment_text(value, field)
        except Exception as exc:
            raise ValueError(f'Target environment read failed: {field}: {exc}') from exc
        finished = self._clock()
        if started < 0 or finished < started:
            raise ValueError('Environment reader monotonic clock invalid')
        return value, {'source': source or ('fixture_reader' if self._mode == 'fixture' else sources[field]),
                       'automatic': True, 'observed_at_ns': finished,
                       'read_elapsed_ns': finished - started}

    def snapshot(self, display):
        if threading.get_ident() != self._owner_thread:
            raise ValueError('Environment snapshot must run on the owning adapter thread')
        proofs = _context_records(self._context, self._utc())
        if not isinstance(display, dict):
            raise ValueError('Current adapter display overlay required')
        overlay = {key: display.get(key) for key in (*DISPLAY_FIELDS, 'qpa')}
        for field in ('screen', 'renderer', 'scale_mode', 'qpa'):
            overlay[field] = _environment_text(overlay[field], 'display_' + field)
        number(overlay['dpr'], positive=True)
        if overlay['scale_mode'] not in {'physical', 'synthetic'}:
            raise ValueError('Actual scale evidence mode unknown')
        if overlay['scale_mode'] == 'physical' and overlay['qpa'] != 'windows':
            raise ValueError('Physical Windows display evidence requires the Windows QPA')
        now = self._clock()
        if now < 0 or (self._dynamic_at is not None and now < self._dynamic_at):
            raise ValueError('Environment snapshot monotonic clock invalid')
        if self._dynamic_at is None or now - self._dynamic_at >= 1_000_000_000:
            # Invalidate before attempting refresh. A failed refresh cannot
            # publish the previous power/session value as a fresh observation.
            self._dynamic, self._dynamic_evidence, self._dynamic_at = {}, {}, None
            values, evidence = {}, {}
            for field in ('power_scheme', 'remote_session'):
                values[field], evidence[field] = self._read(field, self._readers[field])
            self._dynamic, self._dynamic_evidence, self._dynamic_at = values, evidence, self._clock()
        environment = {**self._base, **self._dynamic,
                       **{field: proof['value'] for field, proof in proofs.items()},
                       'display': overlay,
                       'evidence': {'capture_mode': self._mode,
                                    'system': {**self._base_evidence, **self._dynamic_evidence},
                                    'controller': proofs,
                                    'display': {'source': 'adapter_current_event', 'observed_at_ns': now}}}
        return deepcopy(environment)


def number(value, *, positive=False):
    if isinstance(value, bool) or not isinstance(value, (int, float)) or not math.isfinite(value):
        raise ValueError('A finite numeric value is required')
    if value < 0 or (positive and value == 0):
        raise ValueError('A nonnegative/positive value is required')
    return value


def environment_matches(actual, expected):
    for key in ENVIRONMENT_FIELDS:
        if key not in expected or key not in actual or actual[key] != expected[key]:
            raise ValueError(f'Environment mismatch or missing field: {key}')
        if expected[key] is None or expected[key] == '' or expected[key] == 'unknown':
            raise ValueError(f'Unverified environment field: {key}')
        if key == 'remote_session':
            if not isinstance(actual[key], bool) or not isinstance(expected[key], bool):
                raise ValueError('remote_session must be an actual boolean')
        elif not isinstance(expected[key], str) or not isinstance(actual[key], str):
            raise ValueError(f'Environment identity must be recorded as text: {key}')
    for key in DISPLAY_FIELDS:
        a, b = actual.get('display', {}), expected.get('display', {})
        if key not in a or key not in b or a[key] != b[key] or b[key] in (None, '', 'unknown'):
            raise ValueError(f'Display mismatch or missing field: {key}')
    number(expected['display']['dpr'], positive=True)
    if expected['display']['scale_mode'] not in {'physical', 'synthetic'}:
        raise ValueError('Scale evidence must explicitly distinguish physical/synthetic')
    if not all(isinstance(expected['display'][key], str) for key in ('screen', 'renderer')):
        raise ValueError('Screen/renderer evidence must be recorded as text')
    # Legacy fixture contracts had no QPA. A current target/approved context
    # supplying it must bind that field on both sides rather than ignoring it.
    a, b = actual['display'], expected['display']
    if 'qpa' in a or 'qpa' in b:
        if (_environment_text(a.get('qpa'), 'qpa') != _environment_text(b.get('qpa'), 'qpa')):
            raise ValueError('QPA environment mismatch')


def runtime_unloaded(state):
    return (isinstance(state, dict) and state.get('native_query_ok') is True
            and state.get('python_clr_loaded') is False
            and state.get('pythonnet_loaded') is False
            and state.get('native_clr_modules') == [])


def runtime_state():
    """Actual in-process Python/native CLR checkpoint; failure remains explicit."""
    result = {'python_clr_loaded': 'clr' in sys.modules,
              'pythonnet_loaded': bool(getattr(sys.modules.get('pythonnet'), '_LOADED', False)),
              'native_clr_modules': None, 'native_query_ok': False}
    if sys.platform != 'win32':
        result['error'] = 'Native runtime enumeration requires Windows'
        return result
    try:
        kernel = ctypes.WinDLL('kernel32', use_last_error=True)
        psapi = ctypes.WinDLL('psapi', use_last_error=True)
        kernel.GetCurrentProcess.restype = wintypes.HANDLE
        psapi.EnumProcessModulesEx.argtypes = [wintypes.HANDLE, ctypes.POINTER(wintypes.HMODULE),
                                               wintypes.DWORD, ctypes.POINTER(wintypes.DWORD), wintypes.DWORD]
        psapi.EnumProcessModulesEx.restype = wintypes.BOOL
        psapi.GetModuleFileNameExW.argtypes = [wintypes.HANDLE, wintypes.HMODULE,
                                              wintypes.LPWSTR, wintypes.DWORD]
        psapi.GetModuleFileNameExW.restype = wintypes.DWORD
        process = kernel.GetCurrentProcess()
        capacity = 256
        while True:
            modules = (wintypes.HMODULE * capacity)()
            needed = wintypes.DWORD()
            if not psapi.EnumProcessModulesEx(process, modules, ctypes.sizeof(modules), ctypes.byref(needed), 3):
                raise ctypes.WinError(ctypes.get_last_error())
            if needed.value <= ctypes.sizeof(modules):
                break
            capacity = needed.value // ctypes.sizeof(wintypes.HMODULE) + 16
        matches = []
        for module in modules[:needed.value // ctypes.sizeof(wintypes.HMODULE)]:
            filename = ctypes.create_unicode_buffer(32768)
            if not psapi.GetModuleFileNameExW(process, module, filename, len(filename)):
                raise ctypes.WinError(ctypes.get_last_error())
            if Path(filename.value).name.lower() in {'clr.dll', 'coreclr.dll', 'mscoree.dll', 'python.runtime.dll'}:
                matches.append(filename.value)
        result.update(native_query_ok=True, native_clr_modules=sorted(matches))
    except (OSError, AttributeError) as exc:
        result['error'] = str(exc)
    return result


class ProductTrace:
    """Root-owned Qt observer calls this only in explicit measurement mode.

    Every emitted environment must be freshly obtained from the real target.
    Config environment is not used as a substitute for measured target state.
    """
    def __init__(self, config_path, *, target_module):
        if target_module != 'ui.window.ModifierWindow':
            raise ValueError('Only the actual ModifierWindow product can emit this protocol')
        config_path = Path(config_path)
        self.config = json.loads(config_path.read_text(encoding='utf-8'))
        if self.config.get('protocol') != PROTOCOL:
            raise ValueError('Unrecognized product measurement config')
        self.event_file = Path(self.config['event_file'])
        self.control_file = Path(self.config['control_file'])
        if not self.event_file.is_absolute() or not self.control_file.is_absolute():
            raise ValueError('Measurement channels must be absolute paths')
        # Meter-created channels are confined to its unique config directory.
        directory = config_path.resolve().parent
        if self.event_file.resolve().parent != directory or self.control_file.resolve().parent != directory:
            raise ValueError('Measurement channels must remain beside their config')
        self._lock = threading.Lock()
        self._sequence = 0
        self._commands_read = 0

    def emit(self, event, *, environment, **fields):
        with self._lock:
            self._sequence += 1
            row = {**fields, 'event': event, 'protocol': PROTOCOL,
                   'target_kind': 'full_product', 'pid': os.getpid(),
                   'frozen': bool(getattr(sys, 'frozen', False)),
                   'timestamp_ns': time.perf_counter_ns(), 'sequence': self._sequence,
                   'environment': environment, 'artifact': self.config['artifact']}
            if event in {'first_frame', 'runtime_checkpoint'}:
                row['runtime'] = runtime_state()
            with self.event_file.open('a', encoding='utf-8') as stream:
                stream.write(json.dumps(row, ensure_ascii=False) + '\n')
        return row

    def read_commands(self):
        """Nonblocking poll from a Qt timer; never wait/block the UI thread."""
        if not self.control_file.exists():
            return []
        lines = self.control_file.read_text(encoding='utf-8').splitlines()
        commands = []
        for line in lines[self._commands_read:]:
            try:
                command = json.loads(line)
            except json.JSONDecodeError:
                break  # Concurrent incomplete final write; retry next timer tick.
            if command.get('command') not in {'shutdown', 'checkpoint_ack'}:
                raise ValueError('Unrecognized meter command')
            commands.append(command)
            self._commands_read += 1
        return commands


def frame_for(run, expected_environment, artifact):
    if run.get('status') != 'measured' or run.get('artifact') != artifact:
        raise ValueError('Failed run or mismatched artifact')
    if type(run.get('exit_code')) is not int or run['exit_code'] != 0 or run.get('forced_cleanup') is True:
        raise ValueError('Failed/forced shutdown cannot certify a product run')
    environment_matches(run.get('environment', {}), expected_environment)
    frames = [event for event in run.get('events', []) if event.get('event') == 'first_frame']
    if len(frames) != 1:
        raise ValueError('Exactly one actual product first-frame event is required')
    times, sequences = [], []
    for event in run['events']:
        if event.get('protocol') != PROTOCOL or event.get('target_kind') != 'full_product':
            raise ValueError('Old/minimal probe events cannot certify the product')
        if event.get('pid') != run.get('ui_pid') or event.get('artifact') != artifact:
            raise ValueError('Event PID/artifact mismatch')
        if event.get('frozen') is not (artifact['kind'] == 'frozen'):
            raise ValueError('Event source/frozen identity mismatch')
        times.append(number(event.get('timestamp_ns'), positive=True))
        sequences.append(event.get('sequence'))
        environment_matches(event.get('environment', {}), expected_environment)
    if any(type(sequence) is not int for sequence in sequences) or sequences != list(range(1, len(sequences) + 1)) or times != sorted(times):
        raise ValueError('Incomplete/out-of-order actual product trace')
    if len([event for event in run['events'] if event.get('event') == 'worker_stopped']) != 1:
        raise ValueError('Actual graceful worker-stopped evidence missing')
    frame = frames[0]
    if not isinstance(frame.get('pid'), int) or isinstance(frame['pid'], bool) or frame['pid'] < 1:
        raise ValueError('Actual positive UI PID required')
    if frame.get('frozen') is not (artifact['kind'] == 'frozen'):
        raise ValueError('Source/frozen identity mismatch')
    times = [run.get('parent_launch_ns'), frame.get('process_entry_ns'),
             frame.get('imports_finished_ns'), frame.get('paint_finished_ns'), frame.get('timestamp_ns')]
    for value in times:
        number(value, positive=True)
    if not (times[0] <= times[1] <= times[2] <= times[3] < times[4]):
        raise ValueError('First-frame must be queued after actual top-level paint')
    if not runtime_unloaded(frame.get('runtime')):
        raise ValueError('CLR/native runtime state at initial frame is unverified or loaded')
    return frame


def checked_memory(row, ui_pid):
    pids = row.get('discovered_pids', [])
    processes = row.get('processes', [])
    if (row.get('complete') is not True or row.get('errors') or not pids
            or len(pids) != len(set(pids)) or ui_pid not in pids
            or len(processes) != len(pids) or {p.get('pid') for p in processes} != set(pids)):
        raise ValueError('Incomplete full PID-tree memory/handle sample')
    if any(isinstance(pid, bool) or not isinstance(pid, int) or pid < 1 for pid in pids):
        raise ValueError('Actual positive discovered PIDs required')
    if type(row.get('timestamp_ns')) is not int or row['timestamp_ns'] < 1:
        raise ValueError('Actual positive monotonic sample timestamp required')
    if any(type(process.get('private_usage_bytes')) is not int or type(process.get('handles')) is not int for process in processes):
        raise ValueError('Actual byte/handle counters must be integers')
    memory = sum(number(process.get('private_usage_bytes'), positive=True) for process in processes)
    handles = sum(number(process.get('handles')) for process in processes)
    if number(row.get('private_usage_bytes'), positive=True) != memory:
        raise ValueError('PrivateUsage aggregate does not match its process rows')
    return memory, handles


def completed(run, scenario):
    events = [event for event in run['events'] if event.get('event') == 'scenario_complete']
    if len(events) != 1 or events[0].get('scenario') != scenario or events[0].get('ok') is not True:
        raise ValueError('Actual scenario completion missing or failed')


def idle_values(run, frame):
    completed(run, 'idle')
    start = frame['timestamp_ns']
    rows = [row for row in run.get('raw_samples', [])
            if start + 30_000_000_000 <= row['timestamp_ns'] < start + 90_000_000_000]
    slots = [(row['timestamp_ns'] - start) // 1_000_000_000 for row in rows]
    if slots != list(range(30, 90)):
        raise ValueError('Idle needs all 60 distinct absolute sampling slots')
    checkpoints = [frame] + [event for event in run['events'] if event.get('event') == 'runtime_checkpoint']
    if not all(runtime_unloaded(event.get('runtime')) for event in checkpoints):
        raise ValueError('Whole-idle native/Python runtime evidence missing or loaded')
    times = sorted(event['timestamp_ns'] for event in checkpoints)
    if times[-1] < start + 90_000_000_000 or any(b - a > 1_500_000_000 for a, b in zip(times, times[1:])):
        raise ValueError('Whole-idle runtime checkpoint coverage incomplete')
    return [checked_memory(row, frame['pid'])[0] for row in rows]


def input_latencies(run, scenario):
    completed(run, scenario)
    actions = {}
    paints = {}
    for event in run['events']:
        if event.get('event') in {'action', 'action_paint'}:
            group = actions if event['event'] == 'action' else paints
            identity = event['action_id']
            if identity in group:
                raise ValueError('Duplicate action/paint identity')
            group[identity] = event
    if not actions or set(actions) != set(paints):
        raise ValueError('Missing input-to-actual-paint pairs')
    if scenario == 'navigation':
        if len(actions) != 100 or not any(event.get('event') == 'pages_warmed' and event.get('pages') == ['preferences', 'transit', 'daily', 'repairs'] for event in run['events']):
            raise ValueError('Navigation needs four-page warmup and 100 actions')
    if scenario == 'resize':
        times = [event['timestamp_ns'] for event in actions.values()]
        if max(times) - min(times) < 10_000_000_000:
            raise ValueError('Resize needs at least ten seconds of actual actions')
        sizes = {tuple(event.get('logical_size', [])) for event in actions.values()}
        if not {(1100, 760), (800, 560), (640, 480)}.issubset(sizes):
            raise ValueError('Resize must cover the three reviewed logical sizes')
    return [number((paints[key]['timestamp_ns'] - event['timestamp_ns']) / 1e6)
            for key, event in actions.items()]


def heartbeat_values(run):
    times = [number(event.get('timestamp_ns'), positive=True) for event in run['events'] if event.get('event') == 'heartbeat']
    if len(times) < 2:
        raise ValueError('No actual heartbeat intervals')
    finishes = [event for event in run['events'] if event.get('event') == 'scenario_complete']
    if len(finishes) != 1 or finishes[0].get('ok') is not True:
        raise ValueError('Actual heartbeat work completion missing')
    scenario = finishes[0].get('scenario')
    if scenario in {'navigation', 'resize'}:
        starts = [number(event.get('timestamp_ns'), positive=True) for event in run['events'] if event.get('event') == 'action']
        ends = [number(event.get('timestamp_ns'), positive=True) for event in run['events'] if event.get('event') == 'action_paint']
    elif scenario == 'io':
        starts = [number(event.get('submitted_ns'), positive=True) for event in run['events'] if event.get('event') == 'io_verified']
        ends = [number(event.get('finished_ns'), positive=True) for event in run['events'] if event.get('event') == 'io_verified']
    else:
        raise ValueError('Unsupported heartbeat work scenario')
    if not starts or not ends:
        raise ValueError('Actual heartbeat work interval missing')
    start, end = min(starts), max(ends)
    if (start >= end or number(finishes[0].get('timestamp_ns'), positive=True) < end
            or times[0] > start or times[-1] < end):
        raise ValueError('Actual heartbeat checkpoints do not cover the full work interval')
    intervals = [(a, b, number((b - a) / 1e6, positive=True)) for a, b in zip(times, times[1:])]
    # Retain the full observed boundary gaps; fast warmup/post-work pulses cannot
    # dilute p95/max, and stalled work cannot be replaced by its prefix samples.
    return [value for a, b, value in intervals if b > start and a < end]


def io_values(run):
    completed(run, 'io')
    events = [event for event in run['events'] if event.get('event') == 'io_verified']
    phases = {event.get('phase'): event for event in events}
    if len(events) != 3 or set(phases) != {'inspect', 'save', 'restore'}:
        raise ValueError('Real inspect/save/restore evidence is required')
    values = []
    parent_rows = run.get('io_file_verifications', [])
    verifications = {row.get('phase'): row for row in parent_rows}
    if len(parent_rows) != 3 or set(verifications) != set(phases):
        raise ValueError('Independent parent file verification required for every real IO phase')
    for phase, event in phases.items():
        if event.get('verified') is not True or event.get('safety_steps_complete') is not True:
            raise ValueError('IO verification/safety steps missing')
        ui_thread, worker_thread = event.get('ui_native_thread_id'), event.get('worker_native_thread_id')
        if not isinstance(ui_thread, int) or not isinstance(worker_thread, int) or ui_thread <= 0 or worker_thread <= 0 or ui_thread == worker_thread:
            raise ValueError('Actual independent native task thread evidence required')
        required = ('input_sha256', 'output_sha256') if phase == 'inspect' else ('input_sha256', 'output_sha256', 'backup_sha256')
        if phase != 'inspect' and event.get('sidecar_absent') is not True:
            required += ('sidecar_sha256',)
        if any(not isinstance(event.get(key), str) or len(event[key]) != 64 or any(c not in '0123456789abcdef' for c in event[key]) for key in required):
            raise ValueError('Actual produced file hashes missing')
        parent = verifications[phase]
        roles = ('input', 'output') if phase == 'inspect' else ('input', 'output', 'sidecar', 'backup')
        if (parent.get('verified') is not True or parent.get('checkpoint_id') != event.get('checkpoint_id')
                or any(parent.get('sha256', {}).get(role) != event.get(role + '_sha256') for role in roles)):
            raise ValueError('Parent file hashes do not match actual IO phase')
        if phase != 'inspect' and event.get('sidecar_absent') is True and event.get('sidecar_sha256') is not None:
            raise ValueError('Absent-sidecar evidence must not carry a fabricated hash')
        submitted, finished = number(event['submitted_ns'], positive=True), number(event['finished_ns'], positive=True)
        if not submitted <= finished <= event['timestamp_ns']:
            raise ValueError('Actual task-phase timestamps are inconsistent')
        values.append(number((event['finished_ns'] - event['submitted_ns']) / 1e6))
    canonical = '2bd1ca1353c228fbbcc04df2355d9cbc545f29ddd06ec1c10a6dd62d7bfda4d2'
    if phases['inspect']['input_sha256'] != canonical or phases['inspect']['output_sha256'] != canonical:
        raise ValueError('Inspect must read the unmodified canonical disposable copy')
    if (phases['save']['input_sha256'] != canonical or phases['save']['backup_sha256'] != canonical
            or phases['save']['output_sha256'] == canonical
            or phases['restore']['input_sha256'] != phases['save']['output_sha256']
            or phases['restore']['output_sha256'] != canonical or phases['restore']['backup_sha256'] != canonical
            or phases['save']['submitted_ns'] < phases['inspect']['finished_ns']
            or phases['restore']['submitted_ns'] < phases['save']['finished_ns']):
        raise ValueError('Actual inspect/save/restore file chain is incomplete or unchanged')
    return values


def lifecycle_values(run, kind, handles=False):
    completed(run, 'lifecycle')
    checkpoints = [event for event in run['events'] if event.get('event') == 'memory_checkpoint' and event.get('cycle_kind') == kind]
    identities = {(event.get('cycle'), event.get('gc_phase')): event.get('checkpoint_id') for event in checkpoints}
    if len(checkpoints) != 60 or set(identities) != {(cycle, phase) for cycle in range(30) for phase in ('gc_before', 'gc_after')}:
        raise ValueError('Lifecycle needs all 30 before/after-GC cycles')
    raw_rows = [row for row in run.get('raw_samples', []) if row.get('checkpoint_id')]
    rows = {row.get('checkpoint_id'): row for row in raw_rows}
    if len(raw_rows) != len(checkpoints) or len(rows) != len(checkpoints) or not set(identities.values()).issubset(rows):
        raise ValueError('Lifecycle external checkpoint samples missing or duplicated')
    # Validate both phases; evaluate all post-GC rows rather than the minimum.
    for identity in identities.values():
        checked_memory(rows[identity], run['ui_pid'])
    return [checked_memory(rows[identities[(cycle, 'gc_after')]], run['ui_pid'])[int(handles)] for cycle in range(30)]


def percentile95(values):
    return sorted(values)[max(0, math.ceil(.95 * len(values)) - 1)]


def slope(values):
    # Discard warmup cycles 0..4 only; never choose a best run/GC minimum.
    values = values[5:]
    xs = list(range(5, 5 + len(values)))
    xmean, ymean = sum(xs) / len(xs), sum(values) / len(values)
    return sum((x - xmean) * (y - ymean) for x, y in zip(xs, values)) / sum((x - xmean) ** 2 for x in xs)


def metric_value(record, metric, expected_environment):
    artifact = record.get('artifact', {})
    kind = artifact.get('kind')
    if (artifact.get('source_binding_verified') is not True
            or kind not in {'source', 'frozen'} or len(artifact.get('sha256', '')) != 64
            or len(artifact.get('source_head', '')) != 40
            or any(c not in '0123456789abcdef' for c in artifact['sha256'] + artifact['source_head'])):
        raise ValueError('Actual artifact hash/source binding missing')
    scenario = metric['scenario']
    if not scenario.startswith(kind + '_') or record.get('target_kind') != 'full_product' or record.get('status') != 'measured':
        raise ValueError('Scenario does not match actual full-product source/frozen identity')
    environment_matches(record.get('environment', {}), expected_environment)
    if metric['metric'] == 'frozen_exe_size' and scenario == 'frozen_exe_size':
        if kind != 'frozen' or metric['unit'] != 'bytes' or metric['sample_count'] != 1:
            raise ValueError('Actual frozen EXE size requires one byte measurement')
        return number(artifact.get('exe_bytes'), positive=True), 1
    runs = record.get('runs', [])
    if not runs:
        raise ValueError('No raw product runs')
    name = metric['metric']
    values = []
    parent_launches, process_entries = set(), set()
    expected_unit = 'ms'
    for run in runs:
        frame = frame_for(run, expected_environment, artifact)
        for row in run.get('raw_samples', []):
            checked_memory(row, frame['pid'])
        if name == 'first_frame_p95' and scenario.endswith('_warm_startup'):
            launch, entry = run['parent_launch_ns'], frame['process_entry_ns']
            if launch in parent_launches or entry in process_entries:
                raise ValueError('Duplicate launch/process-entry evidence cannot count as independent warm starts')
            parent_launches.add(launch)
            process_entries.add(entry)
            # PIDs may be reused by Windows; these two clock origins describe
            # the independent Popen + target-entry pair, not global PID uniqueness.
            values.append((frame['timestamp_ns'] - run['parent_launch_ns']) / 1e6)
        elif name in {'idle_private_p95', 'idle_private_peak'} and scenario.endswith('_idle_no_file'):
            expected_unit = 'bytes'
            values.extend(idle_values(run, frame))
        elif name == 'input_paint_p95' and scenario.endswith(('_navigation', '_resize')):
            values.extend(input_latencies(run, 'navigation' if scenario.endswith('_navigation') else 'resize'))
        elif name in {'heartbeat_p95', 'heartbeat_max'} and scenario.endswith(('_navigation', '_resize', '_io')):
            if scenario.endswith('_io'):
                io_values(run)
            else:
                input_latencies(run, 'navigation' if scenario.endswith('_navigation') else 'resize')
            values.extend(heartbeat_values(run))
        elif name == 'io_total_p95' and scenario.endswith('_io'):
            values.extend(io_values(run))
        elif name in {'lifecycle_private_slope', 'lifecycle_handles_slope', 'lifecycle_private_last10_peak', 'lifecycle_handles_last10_peak'} and scenario.endswith(('_lifecycle_file_session', '_lifecycle_child_window')):
            if len(runs) != 1:
                raise ValueError('Lifecycle needs one continuous same-process series')
            handles = 'handles' in name
            values = lifecycle_values(run, 'file_session' if scenario.endswith('_file_session') else 'child_window', handles)
            expected_unit = ('handles' if handles else 'bytes') + ('/cycle' if name.endswith('_slope') else '')
        else:
            raise ValueError(f'Unsupported metric/scenario pair: {name}/{scenario}')
    required = metric['sample_count']
    if name == 'first_frame_p95':
        required = max(10, required)
    elif name.startswith('idle_private'):
        required = max(60, required)
    elif name.startswith('lifecycle_'):
        required = max(30, required)
    if len(values) < required or metric['unit'] != expected_unit:
        raise ValueError('Missing raw samples or unit mismatch')
    if name.endswith('_slope'):
        value = slope(values)
    elif name.endswith('_last10_peak'):
        value = max(values[-10:])
    elif name.endswith(('_peak', '_max')):
        value = max(values)
    else:
        value = percentile95(values)
    return value, len(values)
