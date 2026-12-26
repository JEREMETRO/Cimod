"""Verify the three loading-frame hooks on the original game IL, without a build."""

from pathlib import Path
import unittest

import clr
from System import Single

ROOT = Path(__file__).resolve().parents[1]
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition, MethodAttributes, MethodDefinition, ParameterAttributes, ParameterDefinition
from Mono.Cecil import TypeAttributes, TypeDefinition
from Mono.Cecil.Cil import Instruction, OpCodes

from walk_warmup_patch import install


class WalkLoadingGateTests(unittest.TestCase):
    def setUp(self):
        self.assembly = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
        self.addCleanup(self.assembly.Dispose)
        self.module = self.assembly.MainModule
        game = self.module.GetType('GameState')
        self.update = next(method for method in game.Methods if method.Name == 'Update')
        self.bar = next(method for method in self.module.GetType('LoadingBar').Methods if method.Name == 'Update')
        system = self.module.TypeSystem
        helper = TypeDefinition('', 'CIM2WalkTiming', TypeAttributes.Public, system.Object)
        self.module.Types.Add(helper)
        for name, result, state in (
            ('ObserveWalkLoading', system.Void, True),
            ('AdvanceBeforeGameStart', system.Boolean, True),
            ('KeepWalkLoadingScreen', system.Boolean, False),
            ('ShowWalkLoadingProgress', system.Single, False),
        ):
            method = MethodDefinition(name, MethodAttributes.Public | MethodAttributes.Static, result)
            if state:
                method.Parameters.Add(ParameterDefinition('state', ParameterAttributes(0), game))
            if name == 'ShowWalkLoadingProgress':
                label = self.module.GetType('UILabel')
                method.Parameters.Add(ParameterDefinition('label', ParameterAttributes(0), label))
                method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_R4, Single(0.0)))
            helper.Methods.Add(method)
            if result == system.Boolean:
                method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldc_I4_1))
            method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret))

    def calls(self, method, owner):
        return [i for i in method.Body.Instructions if i.OpCode == OpCodes.Call and
                str(i.Operand.DeclaringType.FullName) == owner]

    def test_single_player_yields_to_loading_frames(self):
        first, second = [i for i in self.calls(self.update, 'GameState') if i.Operand.Name == 'StartGame']
        first_in = first.Previous
        multiplayer = next(i for i in self.update.Body.Instructions
                           if str(i.Operand) == 'System.Boolean SessionData::m_multiPlayer' and
                           i.Next.Operand == second.Previous)
        state19 = next(i for i in self.bar.Body.Instructions if i.OpCode in (OpCodes.Beq, OpCodes.Beq_S)
                       and i.Previous.OpCode == OpCodes.Ldc_I4_S and int(i.Previous.Operand) == 19)
        native_hide = state19.Operand
        install(self.module)
        observe, advance = self.calls(self.update, 'CIM2WalkTiming')
        self.assertEqual(str(observe.Operand.Name), 'ObserveWalkLoading')
        self.assertEqual(str(observe.Next.Next.Operand), 'Threading.ActionThread GameState::m_loadingThread')
        self.assertEqual(str(advance.Operand.Name), 'AdvanceBeforeGameStart')
        self.assertEqual(multiplayer.Next.Operand, advance.Previous)
        self.assertEqual(advance.Next.OpCode, OpCodes.Brtrue)
        self.assertEqual(advance.Next.Operand, second.Previous)
        self.assertEqual(advance.Next.Next.OpCode, OpCodes.Ret)
        self.assertEqual(first.Previous, first_in)

        hold, show = self.calls(self.bar, 'CIM2WalkTiming')
        self.assertEqual(str(hold.Operand.Name), 'KeepWalkLoadingScreen')
        self.assertEqual(hold.Next.OpCode, OpCodes.Brfalse)
        self.assertEqual(hold.Next.Operand, native_hide)
        self.assertEqual(state19.Operand, hold)
        self.assertEqual(hold.Next.Next.OpCode, OpCodes.Ldarg_0)
        self.assertEqual(show.Previous.Previous.OpCode, OpCodes.Ldarg_0)
        self.assertEqual(show.Previous.OpCode, OpCodes.Ldfld)
        self.assertEqual(str(show.Previous.Operand), 'UILabel LoadingBar::m_label')
        self.assertEqual(str(show.Operand), 'System.Single CIM2WalkTiming::ShowWalkLoadingProgress(UILabel)')
        self.assertEqual(show.Next.OpCode, OpCodes.Call)
        self.assertEqual(str(show.Next.Operand), 'System.Void LoadingBar::SetPosition(System.Single)')
        self.assertEqual(show.Next.Next.OpCode, OpCodes.Br)
        self.assertEqual(show.Next.Next.Operand.OpCode, OpCodes.Ret)

    def test_unknown_loading_overlay_does_not_partially_patch_game_update(self):
        unload = next(i for i in self.calls(self.bar, 'LoadingBar') if i.Operand.Name == 'Unload')
        unload.OpCode = OpCodes.Nop
        with self.assertRaises(RuntimeError):
            install(self.module)
        self.assertEqual(self.calls(self.update, 'CIM2WalkTiming'), [])


if __name__ == '__main__':
    unittest.main()
