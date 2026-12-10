"""Real managed service + synthetic native PE transactions; never launches a game."""
from pathlib import Path
from tempfile import TemporaryDirectory
import logging
import shutil
import unittest

from application.editor_service import EditorService,OperationError
from application.editor_session import EditorSession
from application.native_runtime import NativeRuntimeManager,NativeRuntimeError
from application.settings_schema import SaveScope
from test_native_runtime import Fixture,SyntheticRuntimeManager

ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/'jobs/scale-integration-20261028/native-service';OUT.mkdir(parents=True,exist_ok=True)


def pair(path):
    sidecar=path.with_suffix(path.suffix+'.cim2mod.json')
    return path.read_bytes(),sidecar.read_bytes() if sidecar.is_file() else None


def save(service,snapshot,*,scope=SaveScope.SIMULATION_FIX,**changes):
    session=EditorSession(snapshot)
    for name,value in changes.items():session.set_value(name,value)
    return service.save(snapshot,session.validate(scope),scope)


class FixtureManager(SyntheticRuntimeManager):
    def __init__(self,fixture):
        self.fixture=fixture;self.inspect_calls=0;self.apply_calls=0
        super().__init__(fixture.dll,fixture.payload,fixture.backups,fixture.manifest_hash,running_check=lambda _:fixture.running)

    def inspect(self):
        actual=super().inspect();self.inspect_calls+=1
        # The plan's manager checks once before writing and once after yielding.
        # Public service readback uses a different manager and must succeed first.
        if getattr(self.fixture,'fail_after_managed_commit',False) and self.inspect_calls==2 and actual:
            self.fixture.post_commit_pair=pair(self.fixture.dll)
            raise NativeRuntimeError('injected native final inspection failure after managed commit')
        return actual

    def _apply_file(self,row):
        self.apply_calls+=1
        if getattr(self.fixture,'fail_third_native_file',False) and self.apply_calls==3:
            self.fixture.partial_failure_reached=True
            raise OSError('injected third native file failure')
        return super()._apply_file(row)


class FixtureService(EditorService):
    def __init__(self,fixture,backup_root=None):
        self.fixture=fixture
        super().__init__(backup_root or fixture.backups)

    def _runtime_manager(self,path):
        if Path(path).resolve()==self.fixture.dll.resolve():return FixtureManager(self.fixture)
        # A staged standalone DLL is deliberately not represented as a game.
        return NativeRuntimeManager(path,self.fixture.payload,self.fixture.backups,self.fixture.manifest_hash,running_check=lambda _:False)


class NativeRuntimeServiceTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        logging.getLogger('application.editor_service').setLevel(logging.CRITICAL)
        cls.workspace=TemporaryDirectory(dir=OUT);cls.master=Fixture(Path(cls.workspace.name)/'initial-install')
        shutil.copy2(ROOT/'data/test_Assembly-CSharp.dll',cls.master.dll)
        cls.master.original=cls.master.state()
        cls.initial_service=FixtureService(cls.master);cls.initial=cls.initial_service.inspect(cls.master.dll)
        cls.installed=save(cls.initial_service,cls.initial,**{'simulation.enabled':True,'simulation.x64_enabled':True})
        cls.optimized_pair=pair(cls.master.dll)
        print('Prepared actual managed optimization once from trusted original DLL with synthetic native64 payload',flush=True)

    @classmethod
    def tearDownClass(cls):cls.workspace.cleanup()

    def fixture32(self,name):
        fixture=Fixture(Path(self.workspace.name)/name)
        fixture.dll.write_bytes(self.optimized_pair[0])
        fixture.dll.with_suffix('.dll.cim2mod.json').write_bytes(self.optimized_pair[1])
        fixture.original=fixture.state()
        return fixture

    def test_enable_both_child_off_preserves_managed_and_restore_previous64(self):
        fixture=self.master
        self.assertFalse(self.initial.values['simulation.enabled']);self.assertFalse(self.initial.values['simulation.x64_enabled'])
        self.assertTrue(self.installed.snapshot.values['simulation.enabled']);self.assertTrue(self.installed.snapshot.values['simulation.x64_enabled'])
        self.assertTrue(fixture.manager().inspect());original64=fixture.state();original_pair=pair(fixture.dll)
        # A separate service backup baseline deliberately captures this complete
        # managed+native64 state; native32 recovery remains in fixture.backups.
        service=FixtureService(fixture,Path(self.workspace.name)/'prior64-pair-backup')
        snapshot=service.inspect(fixture.dll)
        result=save(service,snapshot,**{'simulation.x64_enabled':False})
        self.assertTrue(result.snapshot.values['simulation.enabled']);self.assertFalse(result.snapshot.values['simulation.x64_enabled'])
        self.assertFalse(fixture.manager().inspect());self.assertIsNotNone(result.backup.runtime_backup_path)
        restored=service.restore(result.snapshot,result.backup)
        self.assertTrue(restored.snapshot.values['simulation.enabled']);self.assertTrue(restored.snapshot.values['simulation.x64_enabled'])
        self.assertEqual(pair(fixture.dll),original_pair);self.assertEqual(fixture.state(),original64)

    def test_final_native_inspection_failure_rolls_back_native_and_committed_pair(self):
        fixture=self.fixture32('late-native-failure');service=FixtureService(fixture);snapshot=service.inspect(fixture.dll)
        before=fixture.state();old_pair=pair(fixture.dll);fixture.fail_after_managed_commit=True
        penalty=int(snapshot.values['transit.group_penalty'])+1
        with self.assertRaises(OperationError) as raised:
            save(service,snapshot,scope=SaveScope.ALL_CHANGES,**{'simulation.x64_enabled':True,'transit.group_penalty':str(penalty)})
        self.assertEqual(raised.exception.file_state,'rolled_back')
        self.assertTrue(hasattr(fixture,'post_commit_pair'),'native __exit__ failure was not exercised')
        self.assertNotEqual(fixture.post_commit_pair,old_pair,'managed change must have committed before late native failure')
        self.assertEqual(pair(fixture.dll),old_pair);self.assertEqual(fixture.state(),before)
        self.assertFalse(fixture.manager().inspect())

    def test_running_game_and_partial_native_failure_preserve_actual_pair(self):
        fixture=self.fixture32('early-native-failures');service=FixtureService(fixture);snapshot=service.inspect(fixture.dll)
        before=fixture.state();old_pair=pair(fixture.dll);fixture.running=True
        with self.assertRaises(OperationError) as raised:
            save(service,snapshot,**{'simulation.x64_enabled':True})
        self.assertEqual(raised.exception.file_state,'unchanged');self.assertEqual(fixture.state(),before)
        fixture.running=False;fixture.fail_third_native_file=True
        with self.assertRaises(OperationError) as raised:
            save(service,snapshot,**{'simulation.x64_enabled':True})
        self.assertEqual(raised.exception.file_state,'rolled_back');self.assertTrue(fixture.partial_failure_reached)
        self.assertEqual(pair(fixture.dll),old_pair);self.assertEqual(fixture.state(),before)


if __name__=='__main__':unittest.main()
