"""Switch signed distance engines using the regular editor and a private original DLL."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import tempfile
import unittest

from application.editor_session import EditorSession
from application.editor_service import EditorService, OperationError
from application.settings_schema import SaveScope, ValidatedChanges

ROOT = Path(__file__).resolve().parents[1]
PARENT = 'fixes.stage_transit'
DISTANCE = 'transit.actual_walk'


class RouteModeFiles(unittest.TestCase):
    def setUp(self):
        parent = Path(os.environ.get('CIMOD_COMMITTED_BUILDS', ROOT / 'jobs')) / 'test_workspace'
        parent.mkdir(parents=True, exist_ok=True)
        private = tempfile.TemporaryDirectory(dir=parent)
        self.addCleanup(private.cleanup)
        self.file = Path(private.name) / 'Assembly-CSharp.dll'
        shutil.copyfile(ROOT / 'data/test_Assembly-CSharp.dll', self.file)
        self.side = self.file.with_name(self.file.name + '.cim2mod.json')
        self.service = EditorService(self.file.parent / 'backups')
        self.view = self.service.inspect(self.file)
        self.assertIs(self.view.values.get(DISTANCE), False)

    def edit(self, changes, scope=SaveScope.ALL_CHANGES):
        session = EditorSession(self.view)
        for key, value in changes.items():
            session.set_value(key, value)
        validated = session.validate(scope)
        self.assertIsInstance(validated, ValidatedChanges)
        result = self.service.save(self.view, validated, scope)
        self.assertTrue(result.changed)
        self.view = self.service.inspect(self.file)
        self.assertEqual(self.view.values, result.snapshot.values)
        return result

    def expect(self, walk, sim):
        import dnfile
        assembly = dnfile.dnPE(str(self.file))
        try:
            types = {str(t.TypeName) for t in assembly.net.mdtables.TypeDef}
            self.assertEqual('CIM2WalkTiming' in types, walk)
            self.assertEqual('CIM2SimulationParallel' in types, sim)
            self.assertEqual('CIM2WalkPreparation' in types, walk and not sim)
            self.assertIn('BusDualDispatch', types)
        finally:
            assembly.close()
        values = self.view.values
        self.assertEqual(values[DISTANCE], walk)
        self.assertEqual(values['simulation.enabled'], sim)
        self.assertIs(values['fixes.bus_timetable'], True)
        self.assertEqual(values['transit.candidate_percent'], 13)
        self.assertEqual(values['transit.group_penalty'], 204800)
        self.assertEqual(values['transit.first_buffer_minutes'], 25)
        self.assertIs(values['daily.enabled'], False)
        side = json.loads(self.side.read_text(encoding='utf8'))
        self.assertEqual(side['editor_settings'][DISTANCE], walk)
        digest = hashlib.sha256(self.file.read_bytes()).hexdigest().upper()
        self.assertEqual(side['modified_sha256'], digest)
        print('validated walk=%s simulation=%s sha256=%s' % (walk, sim, digest), flush=True)

    def test_round_trip_and_no_drift_when_simulation_changes(self):
        initial = self.edit({PARENT:True, 'transit.service_enabled':True, 'transit.candidate_percent':'13',
                             'transit.group_penalty':'204800', 'transit.first_buffer_minutes':'25',
                             'simulation.enabled':True, 'fixes.bus_timetable':True})
        self.expect(False, True)
        self.edit({DISTANCE:True}, SaveScope.STAGE_FIX)
        self.expect(True, True)
        self.edit({'simulation.enabled':False}, SaveScope.SIMULATION_FIX)
        self.expect(True, False)
        self.edit({DISTANCE:False})
        self.expect(False, False)
        before = self.file.read_bytes(), self.side.read_bytes()
        view = self.service.inspect(self.file)
        result = self.service.save(view, EditorSession(view).validate(SaveScope.ALL_CHANGES),
                                   SaveScope.ALL_CHANGES)
        self.assertFalse(result.changed)
        self.assertEqual(before, (self.file.read_bytes(), self.side.read_bytes()))
        self.assertTrue(initial.backup.backup_path.is_file())

    def test_missing_backup_does_not_replace_either_file(self):
        self.edit({PARENT:True, 'transit.service_enabled':True, DISTANCE:True})
        before = self.file.read_bytes(), self.side.read_bytes()
        other = EditorService(self.file.parent / 'unrelated-empty-backup-root')
        self.service = other
        self.view = other.inspect(self.file)
        with self.assertRaises(OperationError):
            self.edit({DISTANCE:False})
        self.assertEqual(before, (self.file.read_bytes(), self.side.read_bytes()))

    def test_camera_follows_both_rebuilds_and_survives_scoped_edits(self):
        camera = 'fixes.pov_camera'
        self.edit({PARENT: True, 'fixes.bus_timetable': True, 'hidpi.enabled': True,
                   'simulation.enabled': True, camera: True})
        for walk in (True, False):
            self.edit({DISTANCE: walk}, SaveScope.STAGE_FIX)
            self.assertIs(self.view.values[DISTANCE], walk)
            for key in (camera, 'simulation.enabled', 'fixes.bus_timetable', 'hidpi.enabled'):
                self.assertIs(self.view.values[key], True, key)
            self.assertIs(self.view.metadata['editor_settings'][camera], True)
            expected = self.view.values.copy()
            for enabled in (False, True):
                self.edit({camera: enabled})
                expected[camera] = enabled
                self.assertEqual(self.view.values, expected)
                self.assertIs(self.view.metadata['game_fixes']['pov_camera'], enabled)


if __name__ == '__main__':
    unittest.main()
