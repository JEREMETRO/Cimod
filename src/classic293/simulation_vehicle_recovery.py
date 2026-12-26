"""Independently versioned recovery at the original simulation owner boundary."""
import base64

HELPER = 'CIM2VehicleRecovery'
VERSION = 1


def template():
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    from classic293.simulation_vehicle_recovery_blob import BLOB
    stream = MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    assembly = AssemblyDefinition.ReadAssembly(stream)
    helpers = [t for t in assembly.MainModule.Types if str(t.FullName) == HELPER]
    versions = [f for t in helpers for f in t.Fields if str(f.Name) == 'Version']
    if len(helpers) != 1 or len(versions) != 1 or not versions[0].HasConstant or int(versions[0].Constant) != VERSION:
        assembly.Dispose(); stream.Dispose()
        raise RuntimeError('模拟进程优化版本不匹配。')
    return assembly, stream


def install(module):
    from classic293.simulation_optimization import _types, _method, _widen
    from simulation_optimization_import import merge_helper
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    ts = _types(module)
    step = _method(ts['GameState'], 'SimulationStep')
    if [str(p.ParameterType.FullName) for p in step.Parameters] != ['System.Boolean'] or not step.HasThis:
        raise RuntimeError('模拟进程优化初始化方法不匹配。')
    instructions = list(step.Body.Instructions)
    transport = [i for i in instructions if str(i.OpCode) == 'callvirt' and
                 str(getattr(i.Operand, 'FullName', '')) == 'System.Void TransportManager::SimulationTick(System.UInt32)']
    applied = [i for i in instructions if str(i.OpCode) == 'callvirt' and
               str(getattr(i.Operand, 'FullName', '')) == 'System.Void ActionManager::ApplyFrame()']
    owner = [i for i in instructions if str(i.OpCode) == 'stfld' and
             str(getattr(i.Operand, 'FullName', '')) == 'System.Int32 GameState::m_simulationDataLocked'
             and str(i.Previous.OpCode) == 'ldc.i4.1']
    if (len(transport) != 1 or len(applied) != 1 or len(owner) != 1
            or not instructions.index(owner[0]) < instructions.index(applied[0]) < instructions.index(transport[0])):
        raise RuntimeError('模拟进程优化初始化方法不匹配。')
    anchor = transport[0]
    operands = instructions[instructions.index(anchor)-4:instructions.index(anchor)]
    if ([str(i.OpCode) for i in operands] != ['ldarg.0','ldfld','ldarg.0','ldfld']
            or str(operands[1].Operand.FullName) != 'TransportManager GameState::m_transportManager'
            or str(operands[3].Operand.FullName) != 'System.UInt32 GameState::m_simulationFrame'):
        raise RuntimeError('模拟进程优化初始化方法不匹配。')
    # Stay within the original simulation owner's protected body and leave
    # its finally/release path intact if the helper fails.
    if not any(e.TryStart is not None and e.TryEnd is not None
               and instructions.index(e.TryStart) <= instructions.index(anchor) < instructions.index(e.TryEnd)
               for e in step.Body.ExceptionHandlers):
        raise RuntimeError('模拟进程优化初始化方法不匹配。')
    assembly, stream = template()
    try:
        helper = merge_helper(module, assembly, HELPER)
    finally:
        assembly.Dispose(); stream.Dispose()
    ticks = [m for m in helper.Methods if str(m.Name) == 'Tick' and m.IsStatic
             and str(m.ReturnType.FullName) == 'System.Void'
             and [str(p.ParameterType.FullName) for p in m.Parameters] == ['GameState']]
    if len(ticks) != 1:
        raise RuntimeError('模拟进程优化初始化方法不匹配。')
    il = step.Body.GetILProcessor()
    load = I.Create(O.Ldarg_0)
    il.InsertAfter(anchor, load)
    il.InsertAfter(load, I.Create(O.Call, ticks[0]))
    step.Body.MaxStackSize = max(8, step.Body.MaxStackSize)
    _widen(step)


def validate(module, types, helper_shape):
    assembly, stream = template()
    try:
        expected = next(t for t in assembly.MainModule.Types if str(t.FullName) == HELPER)
        if HELPER not in types or helper_shape(types[HELPER]) != helper_shape(expected):
            raise RuntimeError('模拟进程优化运行时校验失败：'+HELPER)
    finally:
        assembly.Dispose(); stream.Dispose()
