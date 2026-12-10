"""Approved simulation card labels and shared draft/parent dependencies."""
import os
os.environ['QT_QPA_PLATFORM']='offscreen'
from pathlib import Path
import unittest
from PySide6.QtWidgets import QApplication,QCheckBox,QLabel
from application.editor_session import EditorSession
from application.settings_schema import EditorSnapshot,FileIdentity
from autosave_editor import DEFAULT_SETTINGS
from ui.repairs_page import RepairsPage

APP=QApplication.instance() or QApplication([])

class SimulationUiTests(unittest.TestCase):
 def session(self):
  values={'simulation.enabled':False,'simulation.x64_enabled':False,
          'fixes.ui_mesh_capacity':False,'fixes.map_recovery':False,
          'fixes.multiplayer_sync':False,'autosave.auto_city':True}
  values.update({'autosave.'+k:v for k,v in DEFAULT_SETTINGS.items()})
  return EditorSession(EditorSnapshot(FileIdentity(Path('D:/fixture/Assembly-CSharp.dll'),'a'*64,None),values,{},'fixture'))
 def test_names_drafts_and_parent(self):
  session=self.session();page=RepairsPage(session)
  try:
   main=page.findChild(QCheckBox,'simulation.enabled');child=page.findChild(QCheckBox,'simulation.x64_enabled')
   self.assertIsNotNone(main);self.assertIsNotNone(child)
   self.assertEqual(main.text(),'模拟进程优化');self.assertEqual(child.text(),'64位运行')
   self.assertFalse(child.isEnabled());main.setChecked(True)
   self.assertTrue(child.isEnabled());child.setChecked(True)
   self.assertFalse(session.snapshot.values['simulation.enabled'])
   self.assertEqual(session.raw_values['simulation.x64_enabled'],True)
   main.setChecked(False);self.assertFalse(child.isEnabled())
   self.assertIn('simulation.x64_enabled',session.held_dirty_keys)
   card=main.parentWidget();self.assertEqual(card.findChildren(QLabel),[])
  finally:page.close();page.deleteLater();APP.processEvents()
 def test_no_file_disables_choices(self):
  page=RepairsPage()
  try:
   self.assertFalse(page.findChild(QCheckBox,'simulation.enabled').isEnabled())
   self.assertFalse(page.findChild(QCheckBox,'simulation.x64_enabled').isEnabled())
  finally:page.close();page.deleteLater();APP.processEvents()

if __name__=='__main__':unittest.main()
