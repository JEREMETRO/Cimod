"""Prove the emitted native frame branch in each independent patch combination."""

from pathlib import Path
import unittest


class StageWalkFrameTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        import clr
        from walk_timing_blob import SOURCE_SHA256

        if 'TransitStagePublishedWalk.cs' not in SOURCE_SHA256:
            raise unittest.SkipTest('requires the new frozen walking template')
        cls.root=Path(__file__).resolve().parents[1]
        clr.AddReference(str(cls.root/'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))

    def plan(self, stage, arrival, optimization):
        from Mono.Cecil import AssemblyDefinition
        from arrival_patch import bind_routing_optimization
        from stage_transit_patch import install_stage_transit
        from transit_install import install_transit_guards
        from walk_timing_patch import frame_payload, validate_walk_timing

        assembly=AssemblyDefinition.ReadAssembly(str(self.root/'data/test_Assembly-CSharp.dll'))
        self.addCleanup(assembly.Dispose)
        mod=assembly.MainModule
        if stage:
            self.assertTrue(install_stage_transit(mod))
            stage_owner=mod.GetType('CIM2StageTransit')
            version=next(m for m in stage_owner.Methods if str(m.Name)=='StageNearbyAlightWalkVersion')
            self.assertEqual([str(op.OpCode) for op in version.Body.Instructions],['ldc.i4.2','ret'])
            shared=mod.GetType('CIM2WalkTiming')
            self.assertTrue({'PublishedStageWalkHandle','TryGetPublishedStageTransferWalk',
                             'TryGetPublishedStageBuildingWalk'}.issubset(str(m.Name) for m in shared.Methods))
        if arrival:
            install_transit_guards(mod,2,False,180,45)
            bind_routing_optimization(mod,optimization)
        self.assertTrue(validate_walk_timing(mod))
        self.assertIsNone(mod.GetType('CIM2SimulationParallel'))
        method=next(m for m in mod.GetType('GameState').Methods if str(m.Name)=='SimulationStep')
        return frame_payload(method)

    def test_reinstall_rebinds_the_live_arrival_owner(self):
        from Mono.Cecil import AssemblyDefinition
        from transit_install import install_transit_guards
        from walk_timing_patch import frame_payload, validate_walk_timing
        assembly=AssemblyDefinition.ReadAssembly(str(self.root/'data/test_Assembly-CSharp.dll'))
        self.addCleanup(assembly.Dispose)
        module=assembly.MainModule
        step=next(m for m in module.GetType('GameState').Methods if m.Name=='SimulationStep')
        install_transit_guards(module,2,False,180,45)
        first=module.GetType('CIM2ArrivalMargin')
        install_transit_guards(module,3,True,120,30)
        current=module.GetType('CIM2ArrivalMargin')
        self.assertNotEqual(first,current)
        self.assertTrue(validate_walk_timing(module))
        frame=frame_payload(step)
        self.assertEqual(self.evaluate(frame,False,True),['Frame','WakeWalkRequests'])
        self.assertEqual(self.evaluate(frame,True,False),['Frame'])
        self.assertEqual(self.evaluate(frame,False,False),[])
        calls=[op for op in frame if str(getattr(op.Operand,'Name','')) in (
            'RoutingOptimizationEnabled','WakeWalkRequests')]
        self.assertEqual(len(calls),3)
        self.assertTrue(all(op.Operand.Resolve().DeclaringType==current for op in calls))
        # A broken branch must never be repaired by skipping validation.
        frame[1].Operand=frame[-1].Next
        with self.assertRaises(RuntimeError):
            install_transit_guards(module,3,True,120,30)

    def evaluate(self,payload,stage,enabled):
        cursor={instruction:index for index,instruction in enumerate(payload)}
        state=object()
        stack=[state]
        calls=[]
        pc=0
        while pc<len(payload):
            instruction=payload[pc]
            action=str(instruction.OpCode).removesuffix('.s')
            pc+=1
            if action=='dup':stack.append(stack[-1])
            elif action in ('brtrue','brfalse'):
                if bool(stack.pop())==(action=='brtrue'):pc=cursor.get(instruction.Operand,len(payload))
            elif action=='call':
                name=str(instruction.Operand.Name)
                if name=='StageOwnsWalkFrame':stack.append(stage)
                elif name=='RoutingOptimizationEnabled':stack.append(enabled)
                elif name in ('Frame','WakeWalkRequests'):
                    self.assertIs(stack.pop(),state)
                    calls.append(name)
                else:self.fail(name)
            else:self.fail(action)
        self.assertEqual(stack,[state])
        return calls

    def test_only_stage_keeps_the_native_frame(self):
        self.assertEqual(self.evaluate(self.plan(True,False,False),True,False),['Frame'])

    def test_stage_can_advance_with_arrival_explicitly_disabled(self):
        self.assertEqual(self.evaluate(self.plan(True,True,False),True,False),['Frame'])

    def test_arrival_wakeup_requires_its_own_enabled_setting(self):
        for stage,enabled,wanted in ((True,True,['Frame','WakeWalkRequests']),
                                      (False,True,['Frame','WakeWalkRequests']),
                                      (False,False,[])):
            with self.subTest(stage=stage,enabled=enabled):
                self.assertEqual(self.evaluate(self.plan(stage,True,enabled),stage,enabled),wanted)


if __name__=='__main__':
    unittest.main()
