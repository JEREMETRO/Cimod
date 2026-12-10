"""Verify the bus component's outer hooks against the existing repair stack."""
from pathlib import Path
import shutil
import tempfile
import unittest

from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import SaveScope


ROOT = Path(__file__).resolve().parents[1]
BUS = 'fixes.bus_timetable'
AUTOSAVE_INTERVAL = 'autosave.interval_minutes'
COMPONENTS = (
    'fixes.multiplayer_sync',
    'fixes.ui_mesh_capacity',
    'fixes.object_display',
    'simulation.enabled',
    'autosave.quicksave_enabled',
    'autosave.daily_enabled',
)


class BusComponentCoexistenceTests(unittest.TestCase):
    def test_repair_stack_round_trip_and_independent_bus_removal(self):
        with tempfile.TemporaryDirectory(prefix='cim2-bus-coexistence-') as directory:
            folder = Path(directory)
            target = folder / 'Assembly-CSharp.dll'
            shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', target)
            service = EditorService(folder / 'backups')
            baseline = service.inspect(target)
            session = EditorSession(baseline)
            for key in (BUS, *COMPONENTS):
                self.assertIs(baseline.values[key], False, key)
                session.set_value(key, True)
            session.set_value(AUTOSAVE_INTERVAL, '17')

            changes = session.validate(SaveScope.ALL_CHANGES)
            self.assertEqual(changes.dirty_keys, {BUS, AUTOSAVE_INTERVAL, *COMPONENTS})
            enabled = service.save(baseline, changes, SaveScope.ALL_CHANGES)
            self.assertTrue(enabled.changed)
            for key in (BUS, *COMPONENTS):
                self.assertIs(enabled.snapshot.values[key], True, key)
            self.assertEqual(enabled.snapshot.values[AUTOSAVE_INTERVAL], 17)

            session.accept_saved(enabled.snapshot, enabled.scope)
            session.set_value(BUS, False)
            session.set_value(AUTOSAVE_INTERVAL, '23')
            changes = session.validate(SaveScope.BUS_TIMETABLE_FIX)
            self.assertEqual(changes.dirty_keys, {BUS})
            disabled = service.save(enabled.snapshot, changes, SaveScope.BUS_TIMETABLE_FIX)
            self.assertTrue(disabled.changed)
            self.assertIs(disabled.snapshot.values[BUS], False)
            for key in COMPONENTS:
                self.assertIs(disabled.snapshot.values[key], True, key)
            self.assertEqual(disabled.snapshot.values[AUTOSAVE_INTERVAL], 17)
            session.accept_saved(disabled.snapshot, disabled.scope)
            self.assertEqual(session.active_dirty_keys, {AUTOSAVE_INTERVAL})
            self.assertEqual(session.current_value(AUTOSAVE_INTERVAL), 23)


if __name__ == '__main__':
    unittest.main(verbosity=2)
