"""Prepared budget rejection cases; execution awaits the game-owner release.

All thresholds/data here are synthetic decision fixtures, never product budgets.
MODIFIER_BUDGET_MODULE can select the retained pre-Task10 source for future RED.
"""
from copy import deepcopy
from datetime import datetime, timedelta, timezone
import importlib.util
import json
import os
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1]


def prepared_meter():
    path = Path(os.environ.get('MODIFIER_BUDGET_MODULE', ROOT / 'tools/measure_ui.py'))
    spec = importlib.util.spec_from_file_location('prepared_budget_meter', path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def fixture():
    environment = {'os': 'fixture-Windows', 'machine': 'AMD64', 'cpu': 'fixture-CPU',
                   'python': '3.12.fixture', 'qt': '6.fixture', 'power_scheme': 'fixture-power',
                   'remote_session': False, 'load_condition': 'fixture-released',
                   'antivirus': 'fixture-recorded',
                   'display': {'screen': 'fixture-screen', 'dpr': 1.0,
                               'renderer': 'fixture-raster', 'scale_mode': 'physical'}}
    artifact = {'kind': 'source', 'source_head': 'a' * 40, 'sha256': 'b' * 64,
                'source_binding_verified': True}
    runtime = {'python_clr_loaded': False, 'pythonnet_loaded': False,
               'native_clr_modules': [], 'native_query_ok': True}
    runs = []
    for index in range(10):
        start = (index + 1) * 100_000_000_000
        event = {'event': 'first_frame', 'protocol': 'modifier-product-ui-v1',
                 'target_kind': 'full_product', 'pid': 100 + index,
                 'frozen': False, 'timestamp_ns': start + 10_000_000,
                 'sequence': 1,
                 'paint_finished_ns': start + 9_000_000,
                 'process_entry_ns': start + 1_000_000,
                 'imports_finished_ns': start + 2_000_000,
                 'environment': deepcopy(environment), 'artifact': deepcopy(artifact),
                 'runtime': deepcopy(runtime)}
        stop = {**deepcopy(event), 'event': 'worker_stopped', 'sequence': 2,
                'timestamp_ns': event['timestamp_ns'] + 1_000_000}
        runs.append({'status': 'measured', 'exit_code': 0, 'parent_launch_ns': start,
                     'events': [event, stop], 'raw_samples': [], 'environment': deepcopy(environment),
                     'artifact': deepcopy(artifact), 'ui_pid': 100 + index})
    record = {'status': 'measured', 'target_kind': 'full_product',
              'environment': deepcopy(environment), 'artifact': deepcopy(artifact), 'runs': runs}
    report = {'schema_version': 2, 'target_kind': 'full_product',
              'environment': deepcopy(environment), 'scenarios': {'source_warm_startup': record}}
    budget = {'schema_version': 1, 'status': 'approved_product_budget',
              'acceptance_enabled': True, 'target_kind': 'full_product',
              'environment': deepcopy(environment), 'metrics': [
                  {'metric': 'first_frame_p95', 'unit': 'ms',
                   'scenario': 'source_warm_startup', 'sample_count': 10,
                   'baseline_p50': 10, 'baseline_p95': 10, 'limit': 11,
                   'justification': 'synthetic test fixture only'}]}
    return report, budget


class PreparedBudgetTests(unittest.TestCase):
    def setUp(self):
        self.meter = prepared_meter()
        self.assertTrue(callable(getattr(self.meter, 'evaluate_budget', None)),
                        'Missing pure full-product budget decision interface')
        self.report, self.budget = fixture()

    def decide(self):
        return self.meter.evaluate_budget(self.report, self.budget)

    def test_fixture_pass_uses_raw_first_frame_and_ignores_summary_minimum(self):
        self.report['first_frame_ms'] = {'p95': 0, 'minimum': 0}
        self.assertEqual(self.decide()['exit_code'], 0)
        event = self.report['scenarios']['source_warm_startup']['runs'][-1]['events'][0]
        event['timestamp_ns'] += 10_000_000
        self.report['scenarios']['source_warm_startup']['runs'][-1]['events'][1]['timestamp_ns'] += 10_000_000
        result = self.decide()
        self.assertEqual(result['exit_code'], 1)
        self.assertIn('limit_exceeded', [row['code'] for row in result['failures']])

    def test_disabled_actual_diagnostic_budget_never_accepts(self):
        self.budget = json.loads((ROOT / 'docs/ui-design/performance-budget.json').read_text(encoding='utf-8'))
        result = self.decide()
        self.assertEqual(result['exit_code'], 1)
        self.assertIn('acceptance_disabled', [row['code'] for row in result['failures']])

    def test_missing_runs_and_missing_scenario_fail(self):
        for mutation in ('run', 'scenario'):
            with self.subTest(mutation=mutation):
                self.report, self.budget = fixture()
                if mutation == 'run':
                    self.report['scenarios']['source_warm_startup']['runs'].pop()
                else:
                    self.report['scenarios'].clear()
                self.assertEqual(self.decide()['exit_code'], 1)

    def test_cpu_dpr_renderer_or_run_environment_mismatch_fails(self):
        for field in ('cpu', 'dpr', 'renderer', 'run_cpu'):
            with self.subTest(field=field):
                self.report, self.budget = fixture()
                if field in ('dpr', 'renderer'):
                    self.report['environment']['display'][field] = 1.5 if field == 'dpr' else 'other-renderer'
                elif field == 'run_cpu':
                    self.report['scenarios']['source_warm_startup']['runs'][0]['environment']['cpu'] = 'other'
                else:
                    self.report['environment']['cpu'] = 'other'
                self.assertEqual(self.decide()['exit_code'], 1)

    def test_probe_target_or_unfinished_paint_is_not_product_evidence(self):
        for mutation in ('target', 'paint', 'frozen'):
            with self.subTest(mutation=mutation):
                self.report, self.budget = fixture()
                event = self.report['scenarios']['source_warm_startup']['runs'][0]['events'][0]
                if mutation == 'target':
                    event['target_kind'] = 'minimal_probe'
                elif mutation == 'paint':
                    event['paint_finished_ns'] = event['timestamp_ns'] + 1
                else:
                    event['frozen'] = True
                self.assertEqual(self.decide()['exit_code'], 1)

    def test_nan_boolean_zero_count_and_unapproved_budget_are_rejected(self):
        for field, value in [('limit', float('nan')), ('limit', True), ('sample_count', 0)]:
            with self.subTest(field=field, value=value):
                self.report, self.budget = fixture()
                self.budget['metrics'][0][field] = value
                self.assertEqual(self.decide()['exit_code'], 1)
        self.report, self.budget = fixture()
        self.budget['status'] = 'diagnostic_proposal_not_approved_for_product'
        self.assertEqual(self.decide()['exit_code'], 1)

    def idle_fixture(self):
        run = self.report['scenarios']['source_warm_startup']['runs'][0]
        frame = run['events'][0]
        start = frame['timestamp_ns']
        run['events'] = [frame]
        run['raw_samples'] = [
            {'timestamp_ns': start + index * 1_000_000_000,
             'complete': True, 'discovered_pids': [100], 'errors': [],
             'processes': [{'pid': 100, 'private_usage_bytes': 1000, 'handles': 20}],
             'private_usage_bytes': 1000}
            for index in range(30, 90)]
        run['events'].extend([
            {**deepcopy(frame), 'event': 'runtime_checkpoint',
             'sequence': second + 1,
             'timestamp_ns': start + second * 1_000_000_000}
            for second in range(1, 91)])
        run['events'].append({**deepcopy(frame), 'event': 'scenario_complete',
                              'scenario': 'idle', 'timestamp_ns': start + 90_000_000_000,
                              'sequence': 92,
                              'ok': True})
        run['events'].append({**deepcopy(frame), 'event': 'worker_stopped', 'sequence': 93,
                              'timestamp_ns': start + 90_001_000_000})
        record = deepcopy(self.report['scenarios']['source_warm_startup'])
        record['runs'] = [run]
        self.report['scenarios'] = {'source_idle_no_file': record}
        self.budget['metrics'][0].update(metric='idle_private_p95', unit='bytes',
                                        scenario='source_idle_no_file', sample_count=60,
                                        baseline_p50=1000, baseline_p95=1000, limit=1100)
        return run

    def test_idle_requires_all_pid_rows_and_whole_idle_runtime_checkpoints(self):
        for mutation in ('none', 'partial', 'missing', 'runtime_gap', 'clr'):
            with self.subTest(mutation=mutation):
                self.report, self.budget = fixture()
                run = self.idle_fixture()
                if mutation == 'partial':
                    run['raw_samples'][0]['discovered_pids'].append(101)
                elif mutation == 'missing':
                    run['raw_samples'].pop()
                elif mutation == 'runtime_gap':
                    run['events'] = [event for event in run['events'] if event['event'] != 'runtime_checkpoint']
                elif mutation == 'clr':
                    run['events'][20]['runtime']['native_clr_modules'] = ['clr.dll']
                self.assertEqual(self.decide()['exit_code'], 0 if mutation == 'none' else 1)

    def test_post_gc_lifecycle_growth_is_not_hidden_by_minimum(self):
        run = self.report['scenarios']['source_warm_startup']['runs'][0]
        frame = run['events'][0]
        run['events'] = [frame]
        run['raw_samples'] = []
        for cycle in range(30):
            for phase_index, phase in enumerate(('gc_before', 'gc_after')):
                checkpoint = f'{cycle}-{phase}'
                run['events'].append({**deepcopy(frame), 'event': 'memory_checkpoint',
                                      'sequence': len(run['events']) + 1,
                                      'timestamp_ns': frame['timestamp_ns'] + (cycle * 2 + phase_index + 1) * 1_000_000_000,
                                      'checkpoint_id': checkpoint, 'cycle': cycle,
                                      'cycle_kind': 'file_session', 'gc_phase': phase})
                memory = 1000 + 20 * cycle + (100 if phase == 'gc_before' else 0)
                run['raw_samples'].append({'checkpoint_id': checkpoint, 'timestamp_ns': frame['timestamp_ns'] + (cycle * 2 + phase_index + 1) * 1_000_000_000 + 50_000_000,
                                          'complete': True, 'discovered_pids': [100], 'errors': [],
                                          'processes': [{'pid': 100, 'private_usage_bytes': memory, 'handles': 20 + cycle}],
                                          'private_usage_bytes': memory})
        run['events'].append({**deepcopy(frame), 'event': 'scenario_complete',
                              'sequence': 62, 'timestamp_ns': frame['timestamp_ns'] + 61_000_000_000,
                              'scenario': 'lifecycle', 'ok': True})
        run['events'].append({**deepcopy(frame), 'event': 'worker_stopped', 'sequence': 63,
                              'timestamp_ns': frame['timestamp_ns'] + 61_001_000_000})
        record = deepcopy(self.report['scenarios']['source_warm_startup'])
        record['runs'] = [run]
        self.report['scenarios'] = {'source_lifecycle_file_session': record}
        self.budget['metrics'][0].update(metric='lifecycle_private_slope', unit='bytes/cycle',
                                        scenario='source_lifecycle_file_session', sample_count=30,
                                        baseline_p50=0, baseline_p95=0, limit=10)
        self.report['minimum_private_usage_bytes'] = 1000
        result = self.decide()
        self.assertEqual(result['exit_code'], 1)
        self.assertEqual(result['metrics'][0]['observed'], 20)

    def navigation_fixture(self):
        run = self.report['scenarios']['source_warm_startup']['runs'][0]
        frame = run['events'][0]
        run['events'] = [frame]
        def add(name, milliseconds, **fields):
            run['events'].append({**deepcopy(frame), **fields, 'event': name,
                                  'sequence': len(run['events']) + 1,
                                  'timestamp_ns': frame['timestamp_ns'] + milliseconds * 1_000_000})
        add('pages_warmed', 1, pages=['preferences', 'transit', 'daily', 'repairs'])
        for index in range(100):
            add('heartbeat', index * 30 + 2, interval_ms=.001)
            add('action', index * 30 + 3, action_id=str(index))
            add('action_paint', index * 30 + 8, action_id=str(index))
        add('heartbeat', 3002, interval_ms=.001)
        add('scenario_complete', 3003, scenario='navigation', ok=True)
        add('worker_stopped', 3004)
        record = deepcopy(self.report['scenarios']['source_warm_startup'])
        record['runs'] = [run]
        self.report['scenarios'] = {'source_navigation': record}
        self.budget['metrics'][0].update(metric='input_paint_p95', scenario='source_navigation',
                                        sample_count=100, baseline_p50=5, baseline_p95=5, limit=6)
        return run

    def test_navigation_requires_all_paints_and_uses_actual_heartbeat_times(self):
        run = self.navigation_fixture()
        self.assertEqual(self.decide()['exit_code'], 0)
        self.budget['metrics'][0].update(metric='heartbeat_p95', limit=20)
        result = self.decide()
        self.assertEqual(result['exit_code'], 1)
        self.assertEqual(result['metrics'][0]['observed'], 30)
        run['events'] = [event for event in run['events'] if not (event['event'] == 'action_paint' and event.get('action_id') == '99')]
        self.assertEqual(self.decide()['exit_code'], 1)

    def test_heartbeat_prefix_cannot_certify_navigation_work(self):
        run = self.navigation_fixture()
        beats = [event for event in run['events'] if event['event'] == 'heartbeat'][:2]
        run['events'] = [event for event in run['events'] if event['event'] != 'heartbeat' or event in beats]
        for sequence, event in enumerate(run['events'], start=1):
            event['sequence'] = sequence
        # Count is deliberately satisfied: rejection must depend on work-span
        # coverage, not sequence gaps or an unrelated minimum count.
        self.budget['metrics'][0].update(metric='heartbeat_p95', sample_count=1, limit=31)
        result = self.decide()
        self.assertEqual(result['exit_code'], 1)
        self.assertIn('heartbeat', result['failures'][0]['message'].lower())

    def test_heartbeat_covers_navigation_resize_and_io_work_spans(self):
        api = self.meter.product_api()
        for scenario in ('navigation', 'resize', 'io'):
            with self.subTest(scenario=scenario):
                work = ([{'event': 'io_verified', 'submitted_ns': 250_000_000,
                          'finished_ns': 1_000_000_000}]
                        if scenario == 'io' else
                        [{'event': 'action', 'timestamp_ns': 250_000_000},
                         {'event': 'action_paint', 'timestamp_ns': 1_000_000_000}])
                run = {'events': [{'event': 'heartbeat', 'timestamp_ns': 100_000_000},
                                  {'event': 'heartbeat', 'timestamp_ns': 116_000_000},
                                  *work,
                                  {'event': 'scenario_complete', 'scenario': scenario,
                                   'timestamp_ns': 1_001_000_000, 'ok': True}]}
                with self.assertRaisesRegex(ValueError, 'heartbeat'):
                    api.heartbeat_values(run)
                # Actual enclosing checkpoints retain the blocked-work gap;
                # do not replace it with only the fast prefix intervals.
                run['events'].insert(-1, {'event': 'heartbeat', 'timestamp_ns': 1_001_000_000})
                self.assertEqual(api.heartbeat_values(run), [885])

    def test_copied_single_launch_cannot_satisfy_ten_warm_starts(self):
        record = self.report['scenarios']['source_warm_startup']
        one_launch = record['runs'][0]
        record['runs'] = [deepcopy(one_launch) for _ in range(10)]
        # Different log/root-PID labels cannot turn one copied clock interval
        # into independent Popen launches.
        for index, run in enumerate(record['runs']):
            run['root_pid'] = 1000 + index
        result = self.decide()
        self.assertEqual(result['exit_code'], 1)
        self.assertIn('launch', result['failures'][0]['message'].lower())

    def test_distinct_launches_allow_os_ui_pid_reuse(self):
        runs = self.report['scenarios']['source_warm_startup']['runs']
        for run in runs:
            run['ui_pid'] = 100
            for event in run['events']:
                event['pid'] = 100
        self.assertEqual(self.decide()['exit_code'], 0)

    def test_relabelled_parent_time_does_not_create_new_process_entry(self):
        record = self.report['scenarios']['source_warm_startup']
        one_launch = record['runs'][0]
        record['runs'] = [deepcopy(one_launch) for _ in range(10)]
        for index, run in enumerate(record['runs']):
            # All labels stay before the copied entry and below the threshold;
            # rejection must identify repeated target entry, not bad timing.
            run['parent_launch_ns'] += index * 1000
        result = self.decide()
        self.assertEqual(result['exit_code'], 1)
        self.assertIn('launch', result['failures'][0]['message'].lower())

    def test_qpa_when_present_must_match_every_target_event(self):
        self.budget['environment']['display']['qpa'] = 'windows'
        self.report['environment']['display']['qpa'] = 'windows'
        record = self.report['scenarios']['source_warm_startup']
        record['environment']['display']['qpa'] = 'windows'
        for run in record['runs']:
            run['environment']['display']['qpa'] = 'windows'
            for event in run['events']:
                event['environment']['display']['qpa'] = 'windows'
        record['runs'][0]['events'][0]['environment']['display']['qpa'] = 'offscreen'
        self.assertEqual(self.decide()['exit_code'], 1)

    def test_io_without_real_phase_and_parent_file_proof_fails(self):
        record = self.report['scenarios'].pop('source_warm_startup')
        self.report['scenarios']['source_io'] = record
        self.budget['metrics'][0].update(metric='io_total_p95', scenario='source_io', sample_count=3)
        self.assertEqual(self.decide()['exit_code'], 1)

    def test_missing_binding_and_frozen_size_over_limit_fail(self):
        record = self.report['scenarios']['source_warm_startup']
        record['artifact']['source_binding_verified'] = False
        self.assertEqual(self.decide()['exit_code'], 1)
        self.report, self.budget = fixture()
        record = self.report['scenarios'].pop('source_warm_startup')
        record['artifact'].update(kind='frozen', exe_bytes=2000)
        record.pop('runs')
        self.report['scenarios']['frozen_exe_size'] = record
        self.budget['metrics'][0].update(metric='frozen_exe_size', scenario='frozen_exe_size',
                                        unit='bytes', sample_count=1, baseline_p50=1900,
                                        baseline_p95=1900, limit=1999)
        result = self.decide()
        self.assertEqual(result['exit_code'], 1)
        self.assertEqual(result['metrics'][0]['observed'], 2000)


class TargetEnvironmentProviderTests(unittest.TestCase):
    def setUp(self):
        self.api = prepared_meter().product_api()
        self.assertTrue(callable(getattr(self.api, 'TargetEnvironmentProvider', None)),
                        'Missing opt-in target environment provider')
        self.clock = [0]
        self.utc = [datetime(2026, 10, 14, tzinfo=timezone.utc)]
        self.counts = {field: 0 for field in ('os', 'machine', 'cpu', 'python', 'power_scheme', 'remote_session', 'qt')}
        self.values = {'os': 'fixture-Windows-build', 'machine': 'AMD64', 'cpu': 'fixture-CPU',
                       'python': '3.12.14', 'power_scheme': 'fixture-power', 'remote_session': False, 'qt': '6.11.2'}
        def reader(field):
            def read():
                self.counts[field] += 1
                value = self.values[field]
                if isinstance(value, Exception):
                    raise value
                return value
            return read
        self.readers = {field: reader(field) for field in self.counts if field != 'qt'}
        self.qt_reader = reader('qt')
        self.context = {
            field: {'value': 'fixture-' + field, 'source': 'controller_observation',
                    'reference': 'fixture-observation-only', 'verified': True,
                    'observed_at_utc': '2026-10-14T00:00:00Z',
                    'valid_until_utc': '2026-10-14T00:10:00Z'}
            for field in ('load_condition', 'antivirus')}
        self.display = {'screen': 'fixture-screen-A', 'dpr': 1.0, 'qpa': 'windows',
                        'renderer': 'fixture-actual-paint-engine', 'scale_mode': 'physical'}

    def provider(self):
        return self.api.TargetEnvironmentProvider(
            self.context, qt_version_reader=self.qt_reader, readers=self.readers,
            monotonic_ns=lambda: self.clock[0], utc_now=lambda: self.utc[0])

    def test_static_reads_once_and_dynamic_reads_at_one_second(self):
        provider = self.provider()
        provider.snapshot(self.display)
        for frame in range(1, 31):
            self.clock[0] = frame * 16_000_000
            provider.snapshot(self.display)
        self.assertEqual(self.counts, {field: 1 for field in self.counts})
        self.values['power_scheme'] = 'fixture-new-power'
        self.clock[0] = 1_000_000_000
        sample = provider.snapshot(self.display)
        self.assertEqual(sample['power_scheme'], 'fixture-new-power')
        self.assertEqual(self.counts['power_scheme'], 2)
        self.assertEqual(self.counts['remote_session'], 2)
        self.assertEqual(self.counts['qt'], 1)

    def test_display_overlay_is_current_and_returned_copies_are_isolated(self):
        provider = self.provider()
        first = provider.snapshot(self.display)
        first['cpu'] = 'tampered'
        first['evidence']['controller']['antivirus']['value'] = 'tampered'
        self.display.update(screen='fixture-screen-B', dpr=1.5)
        second = provider.snapshot(self.display)
        self.assertEqual(second['display']['screen'], 'fixture-screen-B')
        self.assertEqual(second['display']['dpr'], 1.5)
        self.assertEqual(second['cpu'], 'fixture-CPU')
        self.assertEqual(second['antivirus'], 'fixture-antivirus')

    def test_provenance_labels_controller_and_injected_facts_honestly(self):
        sample = self.provider().snapshot(self.display)
        evidence = sample['evidence']
        self.assertEqual(evidence['capture_mode'], 'fixture')
        self.assertEqual(evidence['system']['cpu']['source'], 'fixture_reader')
        self.assertEqual(evidence['system']['qt']['source'], 'adapter_runtime_callback')
        self.assertFalse(evidence['controller']['load_condition']['automatic'])
        self.assertEqual(evidence['controller']['antivirus']['source'], 'controller_observation')
        self.assertEqual(evidence['display']['source'], 'adapter_current_event')

    def test_unknown_unverified_stale_and_future_context_fail_closed(self):
        original = deepcopy(self.context)
        for mutation in ('missing', 'unknown', 'unverified', 'stale', 'future', 'missing_reference'):
            with self.subTest(mutation=mutation):
                self.context = deepcopy(original)
                proof = self.context['antivirus']
                if mutation == 'missing':
                    self.context.pop('antivirus')
                elif mutation == 'unknown':
                    proof['value'] = 'unknown'
                elif mutation == 'unverified':
                    proof['verified'] = False
                elif mutation == 'stale':
                    proof['valid_until_utc'] = '2026-10-13T23:59:59Z'
                elif mutation == 'future':
                    proof['observed_at_utc'] = '2026-10-14T00:01:00Z'
                else:
                    proof['reference'] = ''
                with self.assertRaises(ValueError):
                    self.provider()
        self.context = original
        provider = self.provider()
        provider.snapshot(self.display)
        self.utc[0] += timedelta(minutes=11)
        with self.assertRaises(ValueError):
            provider.snapshot(self.display)

    def test_invalid_display_or_offscreen_physical_claim_fails(self):
        provider = self.provider()
        for field, value in [('qpa', None), ('renderer', 'unknown'), ('dpr', True),
                             ('screen', ''), ('qpa', 'offscreen')]:
            with self.subTest(field=field, value=value):
                display = {**self.display, field: value}
                with self.assertRaises(ValueError):
                    provider.snapshot(display)

    def test_dynamic_failure_does_not_reuse_last_good_cache(self):
        provider = self.provider()
        provider.snapshot(self.display)
        self.clock[0] = 1_000_000_000
        for value in (OSError('fixture inaccessible power scheme'), 'unknown'):
            with self.subTest(value=str(value)):
                self.values['power_scheme'] = value
                with self.assertRaises(ValueError):
                    provider.snapshot(self.display)

    def test_partial_fixture_mapping_rejects_before_any_reader(self):
        self.readers.pop('cpu')
        with self.assertRaises(ValueError):
            self.provider()
        self.assertEqual(self.counts, {field: 0 for field in self.counts})

    def test_unknown_static_or_qt_value_has_no_controller_fallback(self):
        for field in ('cpu', 'qt'):
            with self.subTest(field=field):
                self.values[field] = 'unknown'
                with self.assertRaisesRegex(ValueError, field):
                    self.provider()
                self.values[field] = 'fixture-CPU' if field == 'cpu' else '6.11.2'


if __name__ == '__main__':
    unittest.main(verbosity=2)
