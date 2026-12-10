"""Real recovery install, deterministic owner hook and exact selective teardown."""
from pathlib import Path
import os
import unittest
import hashlib
import json
import tempfile
import threading
import time
from unittest.mock import patch
import clr
ROOT=Path(__file__).resolve().parents[1]
TEMP_ROOT=ROOT/'jobs/vehicle-junction-stall-20261104/recovery-test-temp'
TEMP_ROOT.mkdir(parents=True,exist_ok=True)
clr.AddReference(str(ROOT/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from transit_install import install_transit_guards
import simulation_optimization as component


def baseline():
    assembly=AssemblyDefinition.ReadAssembly(str(ROOT/'data/test_Assembly-CSharp.dll'))
    install_transit_guards(assembly.MainModule,2,True,180,45)
    return assembly


def state(module):
    return {'methods':{str(m.FullName):component.method_digest(m) for t in component.walk(module.Types) for m in t.Methods},
            'fields':{str(f.FullName):component._field_shape(f) for t in component.walk(module.Types) for f in t.Fields},
            'types':{str(t.FullName):int(t.Attributes) for t in component.walk(module.Types)},
            'refs':[str(r.FullName) for r in module.AssemblyReferences]}


def exercise_native_tick(test,assembly):
    """Real imported helper, real native queue, real PFA and reservation release.

    Only the road graph is synthetic. A bounded test worker drains the native
    Layer queue and runs its native Execute; no queue/PFA body is replaced.
    """
    import System
    flags=System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance
    def field(obj,name):
        owner=obj.GetType()
        while owner is not None:
            member=owner.GetField(name,flags)
            if member is not None:return member
            owner=owner.BaseType
        raise AssertionError('native fixture field missing: '+name)
    def get(obj,name):return field(obj,name).GetValue(obj)
    def put(obj,name,value):
        member=field(obj,name);kind=str(member.FieldType.FullName)
        if member.FieldType.IsEnum:value=System.Enum.ToObject(member.FieldType,System.Int32(value))
        elif kind=='System.Int32':value=System.Int32(value)
        elif kind=='System.UInt32':value=System.UInt32(value)
        elif kind=='System.Boolean':value=System.Boolean(value)
        member.SetValue(obj,value)
    def new(name):
        typ=assembly.GetType(name)
        return System.Activator.CreateInstance(typ) if typ.IsValueType else System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typ)
    def array(name,items):
        result=System.Array.CreateInstance(assembly.GetType(name),len(items))
        for index,item in enumerate(items):result.SetValue(item,index)
        return result
    def road(identity,length):
        obj=new('RoadData');put(obj,'m_objectID',identity);put(obj,'m_length',length)
        kind=new('RoadType');put(kind,'m_type',0);put(obj,'m_type',kind)
        lanes=[]
        for index in range(8):
            lane=new('RoadLane');put(lane,'m_length',length);put(lane,'m_typeMask',16777216|256);lanes.append(lane)
        put(obj,'m_lanes',array('RoadLane',lanes))
        for name in ('m_roadSegmentA','m_roadSegmentB'):
            segment=new('RoadPathSegment');put(segment,'m_road',obj);put(segment,'m_length',length);put(segment,'m_quality',50);put(segment,'m_typeMask',33);put(segment,'m_minLane',0);put(segment,'m_maxLane',7);put(obj,name,segment)
        return obj
    game=new('GameState');put(game,'m_simulationFrame',1024)
    manager=new('PathManager');transport=new('TransportManager');put(game,'m_pathManager',manager);put(game,'m_transportManager',transport)
    layer=new('PathManager+Layer');queue_lock=System.Object();put(layer,'m_queueLock',queue_lock)
    put(layer,'m_priorityBuffer',System.Array.CreateInstance(assembly.GetType('PathManager+Segment'),1024));put(manager,'m_layers',array('PathManager+Layer',[layer]))
    current=road(102822,7556);exit_road=road(121953,80624);end_road=road(122508,156827);middle=road(140922,80000)
    route=[get(r,'m_roadSegmentA') for r in (exit_road,middle,end_road)]
    for index,segment in enumerate(route):
        put(segment,'m_connectedTo',array('PathManager+Segment',route[index+1:index+2]))
        put(segment,'m_connectedFrom',array('PathManager+Segment',route[max(0,index-1):index] if index else []))
    prefix=[get(road(identity,50000),'m_roadSegmentA') for identity in (653130,653140,61650,61645)]+[get(current,'m_roadSegmentA')]
    old_path=array('RoadPathSegment',prefix+[route[-1]])
    head=new('VehicleData');tail=new('VehicleData')
    for body,segment,position,lane,next_lane,length in ((head,4,7159,5,0,19647),(tail,3,54553,1,5,9412)):
        put(body,'m_gameState',game);put(body,'m_path',old_path);put(body,'m_totalLength',length)
        for name in ('m_frameData1','m_frameData2'):
            frame=new('VehicleData+FrameData')
            for key,value in {'m_segmentIndex':segment,'m_segmentPos':position,'m_laneIndex':lane,'m_targetLane':-1,'m_nextLaneIndex':next_lane,'m_prevLaneIndex':1}.items():put(frame,key,value)
            put(body,name,frame)
    put(head,'m_trailer',tail);put(tail,'m_leader',head);put(head,'m_stopTimer',118656);put(head,'m_endLane',0);put(head,'m_endPos',32238);put(head,'m_passengerCount',3)
    old=new('RoadLaneDestination');alternate=new('RoadLaneDestination')
    for dest,target,lane in ((old,end_road,0),(alternate,exit_road,3)):
        put(dest,'m_road',target);put(dest,'m_lane',lane);put(dest,'m_types',16777216)
    put(alternate,'m_next',old);put(get(current,'m_lanes')[5],'m_destinations',alternate);put(old,'m_reserved',head)
    stop=new('StopData');put(stop,'m_parent',end_road);put(stop,'m_laneIndex',0);put(stop,'m_lanePosition',22415)
    slot=new('LineData+Stop');put(slot,'m_stop',stop);stops=System.Array.CreateInstance(assembly.GetType('LineData+Stop'),15);stops.SetValue(slot,14)
    run=new('LineData+Vehicle');put(run,'m_vehicle',head);put(run,'m_nextStopIndex',14);put(run,'m_waitingForPath',-1);put(head,'m_lineVehicle',run)
    line=new('LineData');put(line,'m_objectID',838068);put(line,'m_type',new('VehicleTypeObject'));put(line,'m_vehicles',array('LineData+Vehicle',[run]));put(line,'m_stops',stops);put(transport,'m_firstLine',line)
    errors=[];drained=[];cancel=threading.Event()
    def worker():
        try:
            deadline=time.monotonic()+8
            while not cancel.is_set() and time.monotonic()<deadline:
                System.Threading.Monitor.Enter(queue_lock)
                try:
                    action=get(layer,'m_queueFirst')
                    if action is not None:
                        put(layer,'m_queueFirst',get(action,'m_next'));put(layer,'m_queueLast',None)
                finally:System.Threading.Monitor.Exit(queue_lock)
                if action is not None:
                    action.GetType().GetMethod('Execute',flags).Invoke(action,System.Array[System.Object]([layer]));drained.append(action);return
                time.sleep(.001)
            if not cancel.is_set():errors.append('native queue did not receive a request')
        except BaseException as error:errors.append(str(error))
    thread=threading.Thread(target=worker,daemon=True);thread.start()
    try:assembly.GetType('CIM2VehicleRecovery').GetMethod('Tick').Invoke(None,System.Array[System.Object]([game]))
    finally:cancel.set();thread.join(2)
    test.assertFalse(thread.is_alive(),'native queue worker exited')
    test.assertFalse(errors,str(errors));test.assertEqual(len(drained),1,'actual Tick must issue a native road query')
    test.assertEqual(len(get(head,'m_path')),8,'actual PFA result adopted after native queue completion')
    test.assertTrue(System.Object.ReferenceEquals(get(head,'m_path'),get(tail,'m_path')))
    test.assertEqual(int(get(get(head,'m_frameData2'),'m_nextLaneIndex')),3)
    test.assertEqual(int(get(head,'m_stopTimer')),0)
    test.assertIsNone(get(old,'m_reserved'),'native protected RemoveReserved was callable')
    test.assertEqual(int(get(run,'m_nextStopIndex')),14);test.assertEqual(int(get(head,'m_passengerCount')),3)


class RecoveryIntegrationTests(unittest.TestCase):
    def test_install_contains_recovery_and_original_owner_step_hook(self):
        assembly=baseline()
        try:
            module=assembly.MainModule;before=state(module)
            self.assertTrue(component.install(module))
            ts=component._types(module)
            self.assertTrue('CIM2VehicleRecovery' in ts,'optimization installation must include vehicle recovery helper')
            step=component._method(ts['GameState'],'SimulationStep')
            hooks=[i for i in step.Body.Instructions if str(i.OpCode)=='call' and str(getattr(i.Operand,'FullName',''))=='System.Void CIM2VehicleRecovery::Tick(GameState)']
            self.assertEqual(len(hooks),1)
            hook=hooks[0]
            self.assertEqual(str(hook.Previous.OpCode),'ldarg.0')
            self.assertEqual(str(hook.Previous.Previous.Operand.FullName),'System.Void TransportManager::SimulationTick(System.UInt32)')
            instructions=list(step.Body.Instructions)
            apply=next(i for i in instructions if str(getattr(i.Operand,'FullName',''))=='System.Void ActionManager::ApplyFrame()')
            owner=next(i for i in instructions if str(i.OpCode)=='stfld' and str(i.Operand.FullName)=='System.Int32 GameState::m_simulationDataLocked')
            self.assertLess(instructions.index(apply),instructions.index(hook))
            self.assertLess(instructions.index(owner),instructions.index(hook))
            self.assertEqual(str(owner.Previous.OpCode),'ldc.i4.1')
            # `block` controls waiting for action frames, not simulation
            # advancement: native single-thread FixedUpdate passes false.
            self.assertEqual(str(step.Parameters[0].Name),'block')
            speed=next(i for i in instructions if str(i.OpCode)=='ldfld' and str(i.Operand.FullName)=='System.Int32 GameState::m_simulationSpeed')
            self.assertEqual(str(speed.Next.OpCode),'brtrue')
            positive=speed.Next.Operand
            self.assertLess(instructions.index(positive),instructions.index(hook))
            pause_tick=next(i for i in instructions if str(getattr(i.Operand,'FullName',''))=='System.Void TransportManager::PathFindTick(System.UInt32)')
            self.assertLess(instructions.index(speed),instructions.index(pause_tick))
            self.assertLess(instructions.index(pause_tick),instructions.index(positive))
            pause_exit=next(i for i in instructions[instructions.index(pause_tick)+1:instructions.index(positive)] if str(i.OpCode)=='br')
            self.assertGreater(instructions.index(pause_exit.Operand),instructions.index(hook),'paused branch must bypass recovery')
            increment=next(i for i in instructions[instructions.index(hook)+1:] if str(i.OpCode)=='stfld' and str(i.Operand.FullName)=='System.UInt32 GameState::m_simulationFrame')
            self.assertEqual(str(increment.Previous.OpCode),'add')
            self.assertEqual(str(increment.Previous.Previous.OpCode),'ldc.i4.1')
            loop=next(i for i in instructions[instructions.index(increment)+1:] if str(i.OpCode)=='blt')
            self.assertLessEqual(instructions.index(loop.Operand),instructions.index(hook))
            self.assertGreater(instructions.index(pause_exit.Operand),instructions.index(loop))
            for caller in ('FixedUpdate','SimulationThread'):
                method=component._method(ts['GameState'],caller)
                self.assertEqual(component.method_digest(method),before['methods'][str(method.FullName)],'original bool block call modes must remain unchanged')
            proof=component._proof(module)
            self.assertEqual(proof.get('vehicle_recovery_version'),1)
            self.assertEqual(proof.get('revision'),2)
            self.assertFalse(component.requires_upgrade(module))
            self.assertEqual([str(r.FullName) for r in module.AssemblyReferences],before['refs'])
            self.assertFalse(component.install(module))
            from simulation_vehicle_recovery_blob import SOURCE_SHA256
            for name,digest in SOURCE_SHA256.items():
                self.assertEqual(hashlib.sha256((ROOT/'src/runtime'/name).read_bytes()).hexdigest(),digest,'rebuild recovery template after source changes')
            with tempfile.TemporaryDirectory(prefix='recovery-',dir=TEMP_ROOT) as directory:
                path=Path(directory)/'Assembly-CSharp.dll';assembly.Write(str(path))
                import System
                managed=Path(os.environ.get('CIM2_TEST_MANAGED',r'D:/Program Files (x86)/Steam/steamapps/common/Cities in Motion 2/CIM2_Data/Managed'))
                clr.AddReference(str(managed/'UnityEngine.dll'))
                runtime=System.Reflection.Assembly.Load(System.Array[System.Byte](path.read_bytes()))
                tick=runtime.GetType('CIM2VehicleRecovery').GetMethod('Tick')
                System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(tick.MethodHandle)
                exercise_native_tick(self,runtime)
                loaded=AssemblyDefinition.ReadAssembly(str(path))
                try:
                    self.assertTrue(component.inspect(loaded.MainModule))
                    self.assertTrue(component.remove(loaded.MainModule))
                    self.assertEqual(state(loaded.MainModule),before,'complete normalized CLR state and visibility restoration')
                finally:loaded.Dispose()
        finally:assembly.Dispose()

    def test_legacy_with_liveness_upgrades_and_preserves_original_template(self):
        from simulation_path_liveness import has_liveness_fix
        blob=ROOT/'src/simulation_optimization_blob.py'
        before_blob=hashlib.sha256(blob.read_bytes()).hexdigest()
        assembly=baseline()
        original_proof=component._proof
        def legacy_proof(module,all_types=None):
            ts=component._types(module)
            if component.HELPERS[0] in ts:
                for field in ts[component.HELPERS[0]].Fields:
                    if str(field.Name)==component.PROOF:
                        record=json.loads(str(field.Constant));record.pop('revision',None);record.pop('vehicle_recovery_version',None)
                        field.Constant=json.dumps(record,separators=(',',':'))
            return original_proof(module,all_types)
        try:
            module=assembly.MainModule;before=state(module)
            with patch('simulation_vehicle_recovery.install',return_value=None),patch.object(component,'_proof',legacy_proof):
                self.assertTrue(component.install(module))
            self.assertTrue(has_liveness_fix(module))
            self.assertTrue(component.inspect(module),'legacy proof still requires exact original three-helper shapes')
            self.assertTrue(component.requires_upgrade(module))
            self.assertTrue(component.install(module),'liveness alone must not suppress recovery upgrade')
            self.assertFalse(component.requires_upgrade(module))
            self.assertTrue(component.inspect(module))
            component.remove(module)
            self.assertEqual(state(module),before)
            self.assertEqual(hashlib.sha256(blob.read_bytes()).hexdigest(),before_blob)
        finally:assembly.Dispose()

    def test_tampered_template_hook_proof_and_unknown_references_are_rejected(self):
        from Mono.Cecil import FieldDefinition,FieldAttributes
        from Mono.Cecil.Cil import Instruction,OpCodes
        assembly=baseline()
        try:
            module=assembly.MainModule;component.install(module)
            with tempfile.TemporaryDirectory(prefix='recovery-corrupt-',dir=TEMP_ROOT) as directory:
                path=Path(directory)/'Assembly-CSharp.dll';assembly.Write(str(path))
                for fault in ('helper','hook','partial','revision','unknown-call','unknown-type','unknown-field'):
                    loaded=AssemblyDefinition.ReadAssembly(str(path))
                    try:
                        target=loaded.MainModule;ts=component._types(target);helper=ts['CIM2VehicleRecovery']
                        if fault=='helper':component._method(helper,'Tick').Body.InitLocals=not component._method(helper,'Tick').Body.InitLocals
                        elif fault=='partial':target.Types.Remove(helper)
                        elif fault=='hook':
                            method=component._method(ts['GameState'],'SimulationStep');method.Body.InitLocals=not method.Body.InitLocals
                        elif fault=='revision':
                            field=next(f for f in ts[component.HELPERS[0]].Fields if str(f.Name)==component.PROOF)
                            record=json.loads(str(field.Constant));record['vehicle_recovery_version']=999;field.Constant=json.dumps(record)
                        elif fault=='unknown-field':ts['PathManager'].Fields.Add(FieldDefinition('UnexpectedRecoveryOwner',FieldAttributes.Public,helper))
                        else:
                            method=component._method(ts['PathManager'],'WaitUntilReady')
                            method.Body.Instructions.Insert(0,Instruction.Create(OpCodes.Call,component._method(helper,'Tick')) if fault=='unknown-call' else Instruction.Create(OpCodes.Ldtoken,helper))
                        with self.subTest(fault=fault):
                            with self.assertRaises(RuntimeError):component.inspect(target)
                            with self.assertRaises(RuntimeError):component.remove(target)
                    finally:loaded.Dispose()
        finally:assembly.Dispose()


if __name__=='__main__':unittest.main()
