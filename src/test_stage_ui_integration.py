"""Scope, actual widgets and failure recovery for the committed Stage port."""
from copy import deepcopy
import os
from pathlib import Path
import shutil
import sys
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(os.environ.get('STAGE_TEST_ROOT', Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(ROOT / 'src'))
os.environ['QT_QPA_PLATFORM'] = 'offscreen'
os.environ['TEMP'] = str(ROOT / 'jobs/ui-probe/temp')
os.environ['TMP'] = os.environ['TEMP']
os.environ['PYTHONDONTWRITEBYTECODE'] = '1'
from application.editor_service import EditorService, OperationError
from application.editor_session import EditorSession
from application.settings_schema import EditorSnapshot, FileIdentity, SaveScope, ValidatedChanges
from model_settings import EXPECTED_ASSEMBLY_SHA256
from PySide6.QtCore import QPoint, Qt, QTimer
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication, QCheckBox, QDialogButtonBox, QLabel, QPushButton
from ui.repairs_page import RepairsPage
from ui.transit_page import TransitPage
from ui.operation_dialogs import confirm_save
from ui import copy

APP = QApplication.instance() or QApplication([])

class StageWidgetTests(unittest.TestCase):
    def setUp(self):
        self.snapshot = EditorSnapshot(FileIdentity(Path('synthetic.dll'), 'a'*64, None),
            {'fixes.stage_transit': False, 'fixes.ui_mesh_capacity': False, 'fixes.multiplayer_sync': False,
             'fixes.map_recovery': False, 'transit.group_penalty': 102400,
             'daily.morning_minutes': 450}, {}, 'synthetic')
        self.session = EditorSession(self.snapshot)

    def test_stage_scope_and_accept_keep_other_drafts(self):
        self.session.set_value('fixes.stage_transit', True)
        self.session.set_value('fixes.ui_mesh_capacity', True)
        self.session.set_value('transit.group_penalty', '204800')
        self.session.set_daily_included(True)
        self.session.set_value('daily.morning_minutes', '08:00')
        self.session.set_daily_included(False)
        changes = self.session.validate(SaveScope.STAGE_FIX)
        self.assertEqual(changes.dirty_keys, frozenset({'fixes.stage_transit'}))
        updated = deepcopy(self.snapshot.values)
        updated['fixes.stage_transit'] = True
        self.session.accept_saved(EditorSnapshot(self.snapshot.identity, updated, {}, 'synthetic'), SaveScope.STAGE_FIX)
        self.assertEqual(self.session.active_dirty_keys, frozenset({'fixes.ui_mesh_capacity', 'transit.group_penalty'}))
        self.assertEqual(self.session.held_dirty_keys, frozenset({'daily.morning_minutes'}))

    def test_checkbox_pointer_edit_and_exact_compatibility_confirmation(self):
        page = TransitPage(self.session)
        self.addCleanup(page.close)
        page.resize(680, 680)
        page.show()
        APP.processEvents()
        self.assertEqual(page.editors['fixes.stage_transit'].text(), '算路算法优化')
        events = []
        page.fieldEdited.connect(lambda key, raw: events.append((key, raw)))
        checkbox = page.findChild(QCheckBox, 'fixes.stage_transit')
        QTest.mouseClick(checkbox, Qt.MouseButton.LeftButton, pos=QPoint(8, checkbox.height() // 2))
        self.assertEqual(events, [('fixes.stage_transit', True)])
        self.assertTrue(self.session.current_value('fixes.stage_transit'))
        self.assertFalse(self.snapshot.values['fixes.stage_transit'])
        self.assertIsNone(page.findChild(QPushButton, 'save_stage_fix'))
        self.assertFalse(any(label.objectName().startswith('state_') or
                             '文件中：' in label.text() or '待保存：' in label.text()
                             for label in page.findChildren(QLabel)))
        self.session.set_value('fixes.map_recovery', True)
        texts, errors = [], []
        def respond():
            modal = APP.activeModalWidget()
            try:
                texts.extend(label.text() for label in modal.findChildren(QLabel))
                self.assertEqual(modal.windowTitle(), '保存此项')
                QTest.mouseClick(modal.findChild(QDialogButtonBox).button(QDialogButtonBox.StandardButton.Cancel), Qt.MouseButton.LeftButton)
            except BaseException as exc:
                errors.append(exc)
                if modal:
                    modal.reject()
        QTimer.singleShot(0, respond)
        self.assertFalse(confirm_save(page, self.snapshot, self.session.validate(SaveScope.STAGE_FIX), SaveScope.STAGE_FIX, Path('backup')))
        self.assertFalse(errors, errors)
        self.assertIn('算路算法优化：启用', texts)
        self.assertFalse(any('地图' in text for text in texts))

    def test_unknown_stage_is_unavailable(self):
        self.snapshot.values['fixes.stage_transit'] = None
        page = TransitPage(EditorSession(self.snapshot))
        self.addCleanup(page.close)
        checkbox = page.findChild(QCheckBox, 'fixes.stage_transit')
        self.assertFalse(checkbox.isEnabled())
        self.assertEqual(checkbox.toolTip(), copy.UNKNOWN_FIX)
        self.assertIsNone(page.findChild(QPushButton, 'save_stage_fix'))
        self.assertIsNone(page.findChild(QLabel, 'state_stage_transit'))

    def test_transit_order_and_independent_switches(self):
        page = TransitPage(self.session)
        self.addCleanup(page.close)
        page.resize(680, 680)
        page.show()
        APP.processEvents()
        stage = page.editors['fixes.stage_transit']
        service = page.editors['transit.service_enabled']
        self.assertLess(stage.mapTo(page, QPoint()).y(), service.mapTo(page, QPoint()).y())
        for enabled in (True, False):
            service.setChecked(enabled)
            self.assertTrue(stage.isEnabled())
        stage.setChecked(True)
        self.assertFalse(service.isChecked())
        self.assertIsNone(page.findChild(QPushButton, 'save_stage_fix'))
        page.set_operation_busy(True)
        self.assertTrue(stage.isEnabled())
        page.set_operation_busy(False)
        page.set_editing_locked(True)
        self.assertFalse(stage.isEnabled())
        repairs = RepairsPage(self.session)
        self.addCleanup(repairs.close)
        self.assertNotIn('fixes.stage_transit', repairs.editors)

    def test_only_global_save_exists_and_stays_disabled_while_busy(self):
        from ui.window import ModifierWindow
        window = ModifierWindow(None)
        def close_window():
            window.set_session(None)
            window.set_busy(False)
            window.close()
        self.addCleanup(close_window)
        self.session.set_value('fixes.stage_transit', True)
        window.set_session(self.session)
        window.show()
        events = []
        window.saveScopeRequested.connect(events.append)
        for page_id in ('transit', 'repairs', 'daily'):
            window.activate_page(page_id)
        APP.processEvents()
        save_buttons = [button for button in window.findChildren(QPushButton) if '保存' in button.text()]
        self.assertEqual(save_buttons, [window.save_button])
        self.assertTrue(window.save_button.isEnabled())
        QTest.mouseClick(window.save_button, Qt.MouseButton.LeftButton)
        self.assertEqual(events, ['all_changes'])
        window.set_busy(True)
        window.activate_page('transit')
        self.assertFalse(window.save_button.isEnabled())
        QTest.mouseClick(window.save_button, Qt.MouseButton.LeftButton)
        self.assertEqual(events, ['all_changes'])
        window.set_busy(False)
        self.assertTrue(window.save_button.isEnabled())
        self.session.set_value('fixes.stage_transit', False)

    def test_pending_stage_upgrade_can_be_saved_without_an_edit(self):
        from ui.window import ModifierWindow
        from ui import copy

        self.snapshot.values['fixes.stage_transit'] = True
        self.snapshot.values['fixes.stage_transit_requires_upgrade'] = True
        session = EditorSession(self.snapshot)
        self.assertFalse(session.active_dirty_keys)
        window = ModifierWindow(None)
        self.addCleanup(window.close)
        window.set_session(session)
        self.addCleanup(window.set_session, None)
        window.activate_page('transit')
        self.assertTrue(window.save_button.isEnabled())
        self.assertEqual(window._pages['transit'].editors['fixes.stage_transit'].toolTip(),
                         copy.STAGE_FIX['upgrade'])
        self.assertEqual(session.validate(SaveScope.ALL_CHANGES).dirty_keys,
                         frozenset({'fixes.stage_transit'}))
        self.assertFalse(session.validate(SaveScope.UI_FIX).dirty_keys)


class StageFileTests(unittest.TestCase):
    def setUp(self):
        folder = ROOT / 'jobs/test_workspace/stage-ui'
        folder.mkdir(parents=True, exist_ok=True)
        self.temp = tempfile.TemporaryDirectory(dir=folder)
        self.addCleanup(self.temp.cleanup)
        self.target = Path(self.temp.name) / 'Assembly-CSharp.dll'
        shutil.copy2(ROOT / 'data/test_Assembly-CSharp.dll', self.target)
        self.sidecar = self.target.with_suffix('.dll.cim2mod.json')
        self.service = EditorService(Path(self.temp.name) / 'backups')
        self.snapshot = self.service.inspect(self.target)

    def save(self, snapshot, key, value, scope):
        session = EditorSession(snapshot)
        session.set_value(key, value)
        return self.service.save(snapshot, session.validate(scope), scope)

    def test_stage_service_filter_restore_and_parameter_independence(self):
        session = EditorSession(self.snapshot)
        for key in ('fixes.stage_transit', 'fixes.ui_mesh_capacity', 'fixes.map_recovery'):
            session.set_value(key, True)
        session.set_value('transit.group_penalty', '204800')
        session.set_daily_included(True)
        session.set_value('daily.morning_minutes', '08:00')
        session.set_daily_included(False)
        # Service must enforce the scope even for a caller handing it all dirty keys.
        broad = ValidatedChanges(session.validate(SaveScope.ALL_CHANGES).values,
            session.active_dirty_keys, False)
        result = self.service.save(self.snapshot, broad, SaveScope.STAGE_FIX)
        expected = deepcopy(self.snapshot.values)
        expected['fixes.stage_transit'] = True
        self.assertEqual(result.snapshot.values, expected)
        session.accept_saved(result.snapshot, SaveScope.STAGE_FIX)
        self.assertIn('fixes.ui_mesh_capacity', session.active_dirty_keys)
        self.assertIn('daily.morning_minutes', session.held_dirty_keys)
        no_change = self.service.save(result.snapshot, session.validate(SaveScope.STAGE_FIX), SaveScope.STAGE_FIX)
        self.assertFalse(no_change.changed)
        restored = self.service.restore(result.snapshot, result.backup)
        self.assertEqual(restored.snapshot.identity.dll_sha256, EXPECTED_ASSEMBLY_SHA256)
        self.assertIsNone(restored.snapshot.identity.sidecar_sha256)

    def test_three_repairs_save_independently_and_preserve_metadata(self):
        import json
        metadata = {'base_sha256': EXPECTED_ASSEMBLY_SHA256,
                    'modified_sha256': self.snapshot.identity.dll_sha256,
                    'plan_schedule': {'enabled': False}, 'future': {'keep': [1, 2]},
                    'game_fixes': {'unknown_fix': {'keep': True}}}
        self.sidecar.write_text(json.dumps(metadata), encoding='utf-8')
        snap = self.service.inspect(self.target)
        for key, scope in [('fixes.stage_transit', SaveScope.STAGE_FIX),
                           ('fixes.ui_mesh_capacity', SaveScope.UI_FIX),
                           ('fixes.map_recovery', SaveScope.MAP_FIX)]:
            snap = self.save(snap, key, True, scope).snapshot
            self.assertTrue(snap.values['fixes.stage_transit'])
        for enabled, gap, buffer in [(True, 180, 45), (True, 90, 25), (False, 90, 25)]:
            session = EditorSession(snap)
            session.set_value('transit.service_enabled', enabled)
            session.set_value('transit.service_gap_minutes', str(gap))
            session.set_value('transit.first_buffer_minutes', str(buffer))
            snap = self.service.save(snap, session.validate(SaveScope.ALL_CHANGES), SaveScope.ALL_CHANGES).snapshot
            self.assertTrue(all(snap.values[key] for key in ('fixes.stage_transit', 'fixes.ui_mesh_capacity', 'fixes.map_recovery')))
            self.assertEqual(snap.metadata['future'], metadata['future'])
            self.assertEqual(snap.metadata['game_fixes']['unknown_fix'], {'keep': True})
            self.assertEqual(snap.values['daily.enabled'], self.snapshot.values['daily.enabled'])
        snap = self.save(snap, 'fixes.stage_transit', False, SaveScope.STAGE_FIX).snapshot
        self.assertFalse(snap.values['fixes.stage_transit'])
        self.assertTrue(snap.values['fixes.ui_mesh_capacity'])
        self.assertTrue(snap.values['fixes.map_recovery'])

    def test_stage_readback_failure_rolls_back_exact_file_pair(self):
        session = EditorSession(self.snapshot)
        session.set_value('fixes.stage_transit', True)
        before = self.target.read_bytes()
        original = self.service.inspect
        def inspect(path):
            if Path(path) == self.snapshot.identity.path:
                raise RuntimeError('controlled post-commit readback failure')
            return original(path)
        with patch.object(self.service, 'inspect', side_effect=inspect):
            with self.assertRaises(OperationError) as caught:
                self.service.save(self.snapshot, session.validate(SaveScope.STAGE_FIX), SaveScope.STAGE_FIX)
        self.assertEqual(caught.exception.file_state, 'rolled_back')
        self.assertEqual(self.target.read_bytes(), before)
        self.assertFalse(self.sidecar.exists())
        self.assertIn('fixes.stage_transit', session.active_dirty_keys)
        self.assertIsNotNone(caught.exception.backup)

if __name__ == '__main__':
    unittest.main(defaultTest='StageWidgetTests')
