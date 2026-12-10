"""The real file service installs and preserves the simulation component."""
from pathlib import Path
import shutil,tempfile,unittest
from application.editor_service import EditorService
from application.editor_session import EditorSession
from application.settings_schema import SaveScope

ROOT=Path(__file__).resolve().parents[1]

class SimulationServiceTests(unittest.TestCase):
 def test_scoped_install_parameter_edit_and_remove(self):
  parent=ROOT/'jobs/test_workspace/simulation_service';parent.mkdir(parents=True,exist_ok=True)
  with tempfile.TemporaryDirectory(dir=parent) as folder:
   path=Path(folder)/'Assembly-CSharp.dll';shutil.copy2(ROOT/'data/test_Assembly-CSharp.dll',path)
   service=EditorService(Path(folder)/'backups');before=service.inspect(path)
   self.assertIs(before.values['simulation.enabled'],False)
   self.assertIs(before.values['simulation.x64_enabled'],False)
   session=EditorSession(before);session.set_value('simulation.enabled',True)
   session.set_value('transit.group_penalty','204800')
   result=service.save(before,session.validate(SaveScope.SIMULATION_FIX),SaveScope.SIMULATION_FIX)
   self.assertIs(result.snapshot.values['simulation.enabled'],True)
   self.assertEqual(result.snapshot.values['transit.group_penalty'],before.values['transit.group_penalty'])
   self.assertEqual(result.snapshot.values['transit.service_enabled'],before.values['transit.service_enabled'])
   session.accept_saved(result.snapshot,SaveScope.SIMULATION_FIX)
   self.assertIn('transit.group_penalty',session.active_dirty_keys)
   result=service.save(result.snapshot,session.validate(SaveScope.ALL_CHANGES),SaveScope.ALL_CHANGES)
   self.assertIs(result.snapshot.values['simulation.enabled'],True)
   self.assertEqual(result.snapshot.values['transit.group_penalty'],204800)
   session=EditorSession(result.snapshot);session.set_value('simulation.enabled',False)
   result=service.save(result.snapshot,session.validate(SaveScope.SIMULATION_FIX),SaveScope.SIMULATION_FIX)
   self.assertIs(result.snapshot.values['simulation.enabled'],False)
   self.assertEqual(result.snapshot.values['transit.group_penalty'],204800)
   self.assertIsNotNone(result.backup)

if __name__=='__main__':unittest.main()
