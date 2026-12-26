"""Independently versioned recovery at the original simulation owner boundary."""
import base64

HELPER = 'CIM2VehicleRecovery'
VERSION = 2
PREVIOUS_VERSION = 1


def template(version=VERSION):
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    if type(version) is not int:
        raise RuntimeError('模拟进程优化版本不匹配。')
    if version == VERSION:
        from simulation_vehicle_recovery_blob import BLOB
    elif version == PREVIOUS_VERSION:
        from simulation_vehicle_recovery_previous import BLOB
    else:
        raise RuntimeError('模拟进程优化版本不匹配。')
    stream = MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    assembly = AssemblyDefinition.ReadAssembly(stream)
    helpers = [t for t in assembly.MainModule.Types if str(t.FullName) == HELPER]
    versions = [f for t in helpers for f in t.Fields if str(f.Name) == 'Version']
    if len(helpers) != 1 or len(versions) != 1 or not versions[0].HasConstant or int(versions[0].Constant) != version:
        assembly.Dispose()
        stream.Dispose()
        raise RuntimeError('模拟进程优化版本不匹配。')
    return assembly, stream


def _calls(method, signature):
    return [i for i in method.Body.Instructions if str(i.OpCode) in ('call', 'callvirt')
            and str(getattr(i.Operand, 'FullName', '')) == signature]


def _under_try(method, at):
    positions = {i: n for n, i in enumerate(method.Body.Instructions)}
    return any(e.TryStart is not None and e.TryEnd is not None
               and positions[e.TryStart] <= positions[at] < positions[e.TryEnd]
               for e in method.Body.ExceptionHandlers)


def _lifecycle_anchors(game):
    # Bus backups can contain dormant copies of the full native body.
    # Only inspect the live entry or a method it demonstrably calls.
    from simulation_optimization import _method
    for name, parameters in (('SaveToStream', ['CloudStream']),
                             ('LoadFromStream', ['CloudStream', 'System.String'])):
        method = _method(game, name)
        if not method.HasBody:
            raise RuntimeError('车辆解困存读档方法没有原生实现。')
        enter = _calls(method, 'System.Void GameState::EnterSimulationData(System.Boolean)')
        wait = _calls(method, 'System.Void PathManager::WaitUntilReady()')
        if not enter and not wait:
            original = _method(game, 'CIM2_BusOriginal_' + name)
            if not original.HasBody or len(_calls(method, str(original.FullName))) != 1:
                raise RuntimeError('车辆解困存读档原生实现不匹配。')
            method = original
            enter = _calls(method, 'System.Void GameState::EnterSimulationData(System.Boolean)')
            wait = _calls(method, 'System.Void PathManager::WaitUntilReady()')
        if [str(p.ParameterType.FullName) for p in method.Parameters] != parameters or not method.HasThis:
            raise RuntimeError('车辆解困存读档方法签名不匹配。')
        if (len(enter) != 1 or len(wait) != 1
                or not _under_try(method, wait[0])
                or list(method.Body.Instructions).index(enter[0]) >= list(method.Body.Instructions).index(wait[0])):
            raise RuntimeError('车辆解困存读档所有权挂点不匹配。')
        if any(i.Operand == wait[0] for i in method.Body.Instructions):
            raise RuntimeError('车辆解困存读档等待存在未知分支。')
        yield method, wait[0]


def _single_helper_method(helper, name, parameters):
    methods = [m for m in helper.Methods if str(m.Name) == name and m.IsStatic and m.IsPublic
               and str(m.ReturnType.FullName) == 'System.Void'
               and [str(p.ParameterType.FullName) for p in m.Parameters] == parameters]
    if len(methods) != 1:
        raise RuntimeError('车辆解困运行时入口不匹配：' + name)
    return methods[0]


def install(module):
    from simulation_optimization import _types, _method, _widen
    from simulation_optimization_import import merge_helper
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    ts = _types(module)
    game = ts['GameState']
    step = _method(game, 'SimulationStep')
    if [str(p.ParameterType.FullName) for p in step.Parameters] != ['System.Boolean'] or not step.HasThis:
        raise RuntimeError('模拟进程优化初始化方法不匹配。')
    instructions = list(step.Body.Instructions)
    transport = _calls(step, 'System.Void TransportManager::SimulationTick(System.UInt32)')
    applied = _calls(step, 'System.Void ActionManager::ApplyFrame()')
    owner = [i for i in instructions if str(i.OpCode) == 'stfld' and
             str(getattr(i.Operand, 'FullName', '')) == 'System.Int32 GameState::m_simulationDataLocked'
             and str(i.Previous.OpCode) == 'ldc.i4.1']
    if (len(transport) != 1 or len(applied) != 1 or len(owner) != 1
            or not instructions.index(owner[0]) < instructions.index(applied[0]) < instructions.index(transport[0])):
        raise RuntimeError('模拟进程优化初始化方法不匹配。')
    anchor = transport[0]
    operands = instructions[instructions.index(anchor)-4:instructions.index(anchor)]
    if ([str(i.OpCode) for i in operands] != ['ldarg.0', 'ldfld', 'ldarg.0', 'ldfld']
            or str(operands[1].Operand.FullName) != 'TransportManager GameState::m_transportManager'
            or str(operands[3].Operand.FullName) != 'System.UInt32 GameState::m_simulationFrame'
            or not _under_try(step, anchor)):
        raise RuntimeError('模拟进程优化初始化方法不匹配。')
    queue = _method(ts['PathManager'], 'AddAction')
    if (not queue.HasThis or str(queue.ReturnType.FullName) != 'System.Void'
            or [str(p.ParameterType.FullName) for p in queue.Parameters] != ['System.Int32', 'PathManager/Action']
            or len(_calls(queue, 'System.Void PathManager/Layer::AddAction(PathManager/Action)')) != 1):
        raise RuntimeError('车辆解困道路队列挂点不匹配。')
    native_query = ts['PathManager/PathFindAction']
    execute = _method(native_query, 'Execute')
    if (native_query.IsSealed or not execute.IsVirtual or not execute.IsAssembly or execute.IsFinal
            or [str(p.ParameterType.FullName) for p in execute.Parameters] != ['PathManager/Layer']):
        raise RuntimeError('车辆解困道路动作入口不匹配。')
    lifecycle = list(_lifecycle_anchors(game))
    assembly, stream = template()
    try:
        helper = merge_helper(module, assembly, HELPER)
    finally:
        assembly.Dispose()
        stream.Dispose()
    tick = _single_helper_method(helper, 'Tick', ['GameState'])
    invalidate = _single_helper_method(helper, 'Invalidate', [])
    edit = _single_helper_method(helper, 'RoadEdit', ['System.Int32', 'PathManager/Action'])

    il = step.Body.GetILProcessor()
    load = I.Create(O.Ldarg_0)
    il.InsertAfter(anchor, load)
    il.InsertAfter(load, I.Create(O.Call, tick))
    step.Body.MaxStackSize = max(8, step.Body.MaxStackSize)
    _widen(step)
    for method, wait in lifecycle:
        method.Body.GetILProcessor().InsertBefore(wait, I.Create(O.Call, invalidate))
        _widen(method)
    il = queue.Body.GetILProcessor()
    entry = queue.Body.Instructions[0]
    for item in (I.Create(O.Ldarg_1), I.Create(O.Ldarg_2), I.Create(O.Call, edit)):
        il.InsertBefore(entry, item)
    queue.Body.MaxStackSize = max(8, queue.Body.MaxStackSize)
    _widen(queue)


def validate(module, types, helper_shape, version=VERSION):
    assembly, stream = template(version)
    try:
        expected = next(t for t in assembly.MainModule.Types if str(t.FullName) == HELPER)
        if HELPER not in types or helper_shape(types[HELPER]) != helper_shape(expected):
            raise RuntimeError('模拟进程优化运行时校验失败：' + HELPER)
    finally:
        assembly.Dispose()
        stream.Dispose()
