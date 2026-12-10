"""Pure draft behavior; all snapshots below are synthetic, not game evidence."""
import copy
import json
from pathlib import Path
import subprocess
import sys
import unittest

from application.settings_schema import (
    EditorSnapshot, FileIdentity, SaveScope, ValidatedChanges, ValidationIssue,
    format_value, parse_value, validate_draft,
)
from application.editor_session import EditorSession


def synthetic_snapshot():
    return EditorSnapshot(
        FileIdentity(Path('synthetic/中文 游戏.dll'), 'a' * 64, None),
        {
            'weights.TimeImportance.Student': 30,
            'transit.group_penalty': 102400,
            'transit.max_lines_enabled': False,
            'transit.max_lines': 2,
            'transit.service_enabled': False,
            'transit.service_gap_minutes': 180,
            'daily.enabled': True,
            'daily.morning_minutes': 450,
            'daily.new_citizen_cutoff_minutes': 540,
            'daily.pregen_end_minutes': 330,
            'daily.morning_dispersion_minutes': 105,
            'daily.second_leisure_roll': 1,
            'daily.evening_supplement_percent': 35,
            'daily.chain_mode': 'template',
            'chains.friday.Student.0': 200,
            'chains.friday.Student.21': 9800,
            'fixes.ui_mesh_capacity': False,
            'fixes.multiplayer_sync': False,
            'fixes.map_recovery': False,
            'future.setting': {'nested': [1, 2]},
        }, {'future': {'nested': ['keep']}}, 'synthetic',
    )


class EditorSessionTests(unittest.TestCase):
    def setUp(self):
        self.snapshot = synthetic_snapshot()
        self.session = EditorSession(self.snapshot)

    def test_map_save_keeps_unrelated_and_held_draft(self):
        self.session.set_value('transit.group_penalty', '204800')
        self.session.set_daily_included(True)
        self.session.set_value('daily.morning_minutes', '08:00')
        self.session.set_daily_included(False)
        self.session.set_value('fixes.map_recovery', True)
        changes = self.session.validate(SaveScope.MAP_FIX)
        self.assertEqual(changes.dirty_keys, frozenset({'fixes.map_recovery'}))
        self.assertFalse(changes.include_daily_plan)
        saved = copy.deepcopy(self.snapshot.values)
        saved['fixes.map_recovery'] = True
        self.session.accept_saved(EditorSnapshot(self.snapshot.identity, saved,
                                                self.snapshot.metadata, 'synthetic'), SaveScope.MAP_FIX)
        self.assertEqual(self.session.active_dirty_keys, frozenset({'transit.group_penalty'}))
        self.assertEqual(self.session.held_dirty_keys, frozenset({'daily.morning_minutes'}))
        self.assertEqual(self.session.raw_value('daily.morning_minutes'), '08:00')

    def test_daily_off_retains_disk_values_and_drafts(self):
        self.session.set_daily_included(True)
        self.session.set_value('daily.second_leisure_roll', '3')
        self.session.set_daily_included(False)
        changes = self.session.validate(SaveScope.ALL_CHANGES)
        self.assertEqual(changes.dirty_keys, frozenset())
        self.assertEqual(changes.values['daily.second_leisure_roll'], 1)
        self.assertTrue(changes.values['daily.enabled'])
        self.session.set_daily_included(True)
        self.assertEqual(self.session.validate(SaveScope.ALL_CHANGES).values['daily.second_leisure_roll'], 3)

    def test_draft_returning_to_original_clears_dirty(self):
        self.session.set_value('transit.group_penalty', '204800')
        self.session.set_value('transit.group_penalty', '0102400')
        self.assertFalse(self.session.active_dirty_keys)

    def test_invalid_text_is_dirty_and_preserved(self):
        self.session.set_value('transit.group_penalty', 'unfinished')
        issues = self.session.validate(SaveScope.ALL_CHANGES)
        self.assertIsInstance(issues, tuple)
        self.assertEqual(issues[0].key, 'transit.group_penalty')
        self.assertEqual(self.session.raw_value('transit.group_penalty'), 'unfinished')
        self.assertIn('transit.group_penalty', self.session.active_dirty_keys)

    def test_single_fix_ignores_invalid_unrelated_draft(self):
        self.session.set_value('transit.group_penalty', '')
        self.session.set_value('fixes.ui_mesh_capacity', True)
        changes = self.session.validate(SaveScope.UI_FIX)
        self.assertIsInstance(changes, ValidatedChanges)
        self.assertEqual(changes.dirty_keys, frozenset({'fixes.ui_mesh_capacity'}))
        self.assertEqual(changes.values['transit.group_penalty'], 102400)

    def test_invalid_held_daily_does_not_block_transit(self):
        self.session.set_daily_included(True)
        self.session.set_value('daily.morning_minutes', 'bad')
        self.session.set_daily_included(False)
        self.session.set_value('transit.group_penalty', '204800')
        self.assertEqual(self.session.validate(SaveScope.ALL_CHANGES).dirty_keys,
                         frozenset({'transit.group_penalty'}))

    def test_unknown_and_hidden_values_survive_validation_and_accept(self):
        self.session.set_value('fixes.map_recovery', True)
        changes = self.session.validate(SaveScope.MAP_FIX)
        self.assertEqual(changes.values['daily.second_leisure_roll'], 1)
        self.assertEqual(changes.values['daily.evening_supplement_percent'], 35)
        self.assertEqual(changes.values['future.setting'], {'nested': [1, 2]})
        saved = EditorSnapshot(self.snapshot.identity, changes.values, self.snapshot.metadata, 'synthetic')
        self.session.accept_saved(saved, SaveScope.MAP_FIX)
        self.assertEqual(self.session.snapshot.metadata, {'future': {'nested': ['keep']}})

    def test_unknown_chain_extensions_do_not_enter_known_row_validation(self):
        self.snapshot.values['chains.future.Student.0'] = {'opaque': [1]}
        self.snapshot.values['chains.friday.Student.future'] = 9999
        changes = validate_draft(self.snapshot, {'daily.morning_minutes': '08:00'}, True,
                                 SaveScope.ALL_CHANGES)
        self.assertIsInstance(changes, ValidatedChanges)
        self.assertEqual(changes.values['chains.future.Student.0'], {'opaque': [1]})
        self.assertEqual(changes.values['chains.friday.Student.future'], 9999)

    def test_snapshot_and_result_trees_do_not_alias_caller_or_session(self):
        values = {'future': {'list': [1]}}
        metadata = {'nested': {'list': [2]}}
        snapshot = EditorSnapshot(self.snapshot.identity, values, metadata, 'synthetic')
        values['future']['list'].append(3)
        metadata['nested']['list'].append(4)
        session = EditorSession(snapshot)
        snapshot.values['future']['list'].append(5)
        result = session.validate(SaveScope.ALL_CHANGES)
        result.values['future']['list'].append(6)
        self.assertEqual(session.snapshot.values, {'future': {'list': [1]}})
        self.assertEqual(session.snapshot.metadata, {'nested': {'list': [2]}})

    def test_exact_probability_conversion_and_row_total(self):
        self.session.set_daily_included(True)
        self.session.set_value('chains.friday.Student.0', '2.01')
        self.session.set_value('chains.friday.Student.21', '97.99')
        changes = self.session.validate(SaveScope.ALL_CHANGES)
        self.assertEqual(changes.values['chains.friday.Student.0'], 201)
        self.assertEqual(changes.values['chains.friday.Student.21'], 9799)
        self.assertTrue(changes.include_daily_plan)
        self.assertEqual(format_value('chains.friday.Student.21', 9799), '97.99')

    def test_incomplete_probability_sum_locates_day_and_resident(self):
        self.session.set_daily_included(True)
        self.session.set_value('chains.friday.Student.21', '97.50')
        issues = self.session.validate(SaveScope.ALL_CHANGES)
        self.assertEqual(issues[0].key, 'chains.friday.Student.21')
        for text in ('周五', '学生', '99.50%', '100.00%'):
            self.assertIn(text, issues[0].message)

    def test_non_two_decimal_and_non_finite_probabilities_rejected(self):
        for raw in ('1.001', 'NaN', 'Infinity', '1e2', '100.01', '-0.01', '2%'):
            with self.subTest(raw=raw), self.assertRaises(ValueError):
                parse_value('chains.friday.Student.0', raw)

    def test_friday_only_template_rejected_on_other_day(self):
        issues = validate_draft(self.snapshot, {'chains.mon_thu.Student.2331': '1'}, True,
                                SaveScope.ALL_CHANGES)
        self.assertIsInstance(issues, tuple)
        self.assertIn('周五', issues[0].message)

    def test_schema_ranges_reject_outside_and_accept_boundaries(self):
        for key, lo, hi in (
            ('weights.TimeImportance.Student', 0, 100),
            ('transit.group_penalty', 0, 10000000), ('transit.time_multiplier', 0, 1000),
            ('transit.max_lines', 1, 100), ('transit.service_gap_minutes', 1, 1440),
            ('transit.first_buffer_minutes', 0, 1440), ('transit.search_strength', 1, 4096),
            ('daily.morning_dispersion_minutes', 1, 1000), ('daily.weekday_work', 0, 10),
            ('daily.second_leisure_roll', 0, 10),
        ):
            with self.subTest(key=key):
                self.assertEqual(parse_value(key, str(lo)), lo)
                self.assertEqual(parse_value(key, str(hi)), hi)
                for raw in (str(lo - 1), str(hi + 1), '2.0', '', True):
                    with self.assertRaises(ValueError):
                        parse_value(key, raw)

    def test_clock_range_and_cross_field_rule(self):
        self.assertEqual(parse_value('daily.morning_minutes', '00:00'), 0)
        self.assertEqual(parse_value('daily.morning_minutes', '23:59'), 1439)
        for raw in ('24:00', '07:60', '7:3', '12', ''):
            with self.assertRaises(ValueError):
                parse_value('daily.morning_minutes', raw)
        issues = validate_draft(self.snapshot, {'daily.pregen_end_minutes': '10:00'}, True,
                                SaveScope.ALL_CHANGES)
        self.assertEqual(issues[0].key, 'daily.pregen_end_minutes')
        self.assertIn('不能晚于', issues[0].message)

    def test_unmodified_out_of_scope_legacy_invalid_value_is_not_reset(self):
        self.snapshot.values['daily.second_leisure_roll'] = 22
        self.snapshot.values['transit.service_gap_minutes'] = 0
        changes = validate_draft(self.snapshot, {'fixes.map_recovery': True}, False, SaveScope.MAP_FIX)
        self.assertEqual(changes.values['daily.second_leisure_roll'], 22)
        self.assertEqual(changes.values['transit.service_gap_minutes'], 0)

    def test_no_daily_reinstall_for_only_transit_changes(self):
        changes = validate_draft(self.snapshot, {'transit.group_penalty': '204800'}, True,
                                 SaveScope.ALL_CHANGES)
        self.assertFalse(changes.include_daily_plan)

    def test_enabling_line_limit_validates_retained_limit(self):
        self.snapshot.values['transit.max_lines'] = 0
        issues = validate_draft(self.snapshot, {'transit.max_lines_enabled': True}, False,
                                SaveScope.ALL_CHANGES)
        self.assertIsInstance(issues, tuple)
        self.assertEqual(issues[0].key, 'transit.max_lines')

    def test_disabled_line_limit_holds_numeric_draft_until_enabled(self):
        self.session.set_value('transit.max_lines', '3')
        changes = self.session.validate(SaveScope.ALL_CHANGES)
        self.assertEqual(changes.dirty_keys, frozenset())
        self.assertEqual(changes.values['transit.max_lines'], 2)
        self.assertIn('transit.max_lines', self.session.held_dirty_keys)
        self.assertNotIn('transit.max_lines', self.session.active_dirty_keys)
        self.session.set_value('transit.max_lines_enabled', True)
        changes = self.session.validate(SaveScope.ALL_CHANGES)
        self.assertEqual(changes.values['transit.max_lines'], 3)
        self.assertEqual(changes.dirty_keys, frozenset({'transit.max_lines', 'transit.max_lines_enabled'}))

    def test_invalid_disabled_line_draft_does_not_block_other_settings(self):
        self.session.set_value('transit.max_lines', '')
        self.session.set_value('transit.group_penalty', '204800')
        changes = self.session.validate(SaveScope.ALL_CHANGES)
        self.assertIsInstance(changes, ValidatedChanges)
        self.assertEqual(changes.dirty_keys, frozenset({'transit.group_penalty'}))
        self.session.accept_saved(self.snapshot, SaveScope.ALL_CHANGES)
        self.assertEqual(self.session.raw_value('transit.max_lines'), '')

    def test_enabling_service_validates_retained_service_values(self):
        self.snapshot.values['transit.service_gap_minutes'] = 0
        issues = validate_draft(self.snapshot, {'transit.service_enabled': True}, False,
                                SaveScope.ALL_CHANGES)
        self.assertIsInstance(issues, tuple)
        self.assertEqual(issues[0].key, 'transit.service_gap_minutes')

    def test_daily_change_validates_retained_daily_values(self):
        self.snapshot.values['daily.second_leisure_roll'] = 22
        issues = validate_draft(self.snapshot, {'daily.morning_minutes': '08:00'}, True,
                                SaveScope.ALL_CHANGES)
        self.assertIsInstance(issues, tuple)
        self.assertEqual(issues[0].key, 'daily.second_leisure_roll')

    def test_template_mode_change_checks_existing_forbidden_probability(self):
        self.snapshot.values['daily.chain_mode'] = 'original'
        self.snapshot.values['chains.mon_thu.Student.2331'] = 10000
        issues = validate_draft(self.snapshot, {'daily.chain_mode': 'template'}, True,
                                SaveScope.ALL_CHANGES)
        self.assertIsInstance(issues, tuple)
        self.assertIn('周五', issues[0].message)

    def test_unknown_hidden_and_file_state_keys_cannot_be_edited(self):
        for key in ('future.setting', 'ruleset.foo', 'daily.enabled', 'daily.evening_supplement_percent'):
            with self.subTest(key=key), self.assertRaises(KeyError):
                self.session.set_value(key, '1')

    def test_unknown_fix_state_cannot_be_saved_as_false(self):
        self.snapshot.values['fixes.map_recovery'] = None
        changes = validate_draft(self.snapshot, {'fixes.map_recovery': False}, False, SaveScope.MAP_FIX)
        self.assertIsInstance(changes, tuple)
        self.assertIn('无法确认', changes[0].message)

    def test_accept_saved_keeps_edits_made_after_submission(self):
        self.session.set_value('transit.group_penalty', '204800')
        result = self.session.validate(SaveScope.ALL_CHANGES)
        self.session.set_value('transit.group_penalty', '307200')
        self.session.accept_saved(EditorSnapshot(self.snapshot.identity, result.values,
                                                self.snapshot.metadata, 'synthetic'), SaveScope.ALL_CHANGES)
        self.assertEqual(self.session.raw_value('transit.group_penalty'), '307200')
        self.assertIn('transit.group_penalty', self.session.active_dirty_keys)

    def test_accept_other_file_is_rejected(self):
        other = EditorSnapshot(FileIdentity(Path('other.dll'), 'b' * 64, None), {}, {}, 'synthetic')
        with self.assertRaises(ValueError):
            self.session.accept_saved(other, SaveScope.ALL_CHANGES)

    def test_save_all_upgrades_installed_repair_templates_without_toggling(self):
        for repair in ('map_recovery', 'multiplayer_sync'):
            with self.subTest(repair=repair):
                source = synthetic_snapshot()
                key = 'fixes.' + repair
                source.values[key] = True
                source.values[key + '_requires_upgrade'] = True
                session = EditorSession(source)
                changes = session.validate(SaveScope.ALL_CHANGES)
                self.assertEqual(changes.dirty_keys, frozenset({key}))
                self.assertTrue(changes.values[key])
                other_scope = SaveScope.UI_FIX
                self.assertEqual(session.validate(other_scope).dirty_keys, frozenset())
                source.values[key + '_requires_upgrade'] = False
                session.accept_saved(source, SaveScope.ALL_CHANGES)
                self.assertEqual(session.validate(SaveScope.ALL_CHANGES).dirty_keys, frozenset())

    def test_template_upgrade_does_not_turn_an_unknown_repair_on(self):
        for repair in ('map_recovery', 'multiplayer_sync'):
            source = synthetic_snapshot()
            key = 'fixes.' + repair
            source.values[key] = None
            source.values[key + '_requires_upgrade'] = True
            self.assertEqual(EditorSession(source).validate(SaveScope.ALL_CHANGES).dirty_keys, frozenset())

    def test_domain_imports_do_not_initialize_gui_or_clr(self):
        code = ('import application.settings_schema, application.editor_session, sys, json; '
                'print(json.dumps([n for n in sys.modules if '
                'n.startswith(("PySide6", "tkinter", "clr", "System", "cim2_modifier"))]))')
        result = subprocess.run([sys.executable, '-c', code], cwd=Path(__file__).parent,
                                text=True, capture_output=True, check=True)
        self.assertEqual(json.loads(result.stdout), [])


if __name__ == '__main__':
    unittest.main(verbosity=2)
