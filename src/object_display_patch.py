"""Reversible, structurally verified splitting at the native UIPanel submission."""
import base64
from managed_inspection import read_proof

HELPER = 'CIM2ObjectDisplayV1'
MAP_STATE = 'CIM2_MapLineSnapshot'
VERSION = 4
# Filled from the pinned original fixture, never from the target being edited.
ORIGINAL_FILL = '564adc7bc128d1475d303abf3a3894fac8fa34f70bc223f0485784620f8ac468'
ORIGINAL_MAP_FILL = '7f8e91f78d138656c1234143d251ba972a7a58fefce7d6e58f39a7f982431a3f'
FULL_MAP_FILL = '45085908f7d407d300797024dbce01c777572cc62b61e6b200d89a33d00cc065'
ORIGINAL_MAP_SET = 'd5064ea58642e39224e46628edc4b0f095383f923f0e6d43153e9b62d21803c4'
ORIGINAL_MAP_UPDATE = '0d56307f8880b5083c8885b5f5abb9d9cddae3303bd6be075ed592a9f80e2a8f'


def _target(module):
    return next(m for t in module.Types if str(t.FullName) == 'UIPanel'
                for m in t.Methods if str(m.Name) == 'Fill')


def _map_target(module):
    return _map_methods(module)['OnFill']


def _map_methods(module):
    owner = module.GetType('MapLinesWidget')
    names = ('set_lines', 'OnUpdate', 'OnFill')
    methods = [m for m in owner.Methods if str(m.Name) in names]
    if len(methods) != len(names) or len({str(m.Name) for m in methods}) != len(names):
        raise RuntimeError('修复组件校验失败。')
    return {str(m.Name): m for m in methods}


def _map_fields(module):
    return [f for f in module.GetType('MapLinesWidget').Fields if str(f.Name) == MAP_STATE]


def _map_projection(module):
    from Mono.Cecil import FieldReference, MethodReference
    from simulation_optimization import method_digest
    return {
        name: (method_digest(method),
               tuple(str(i.Operand.DeclaringType.Scope) for i in method.Body.Instructions
                     if isinstance(i.Operand, (FieldReference, MethodReference))))
        for name, method in _map_methods(module).items()
    }


def _map_version(module):
    from simulation_optimization import method_digest
    methods = _map_methods(module)
    if (method_digest(methods['set_lines']) != ORIGINAL_MAP_SET or
            method_digest(methods['OnUpdate']) != ORIGINAL_MAP_UPDATE):
        raise RuntimeError('修复组件校验失败。')
    digest = method_digest(methods['OnFill'])
    if digest == ORIGINAL_MAP_FILL:
        return 0
    if digest == FULL_MAP_FILL:
        return 1
    raise RuntimeError('修复组件校验失败。')


def _set_map_enabled(module, enabled):
    """Remove only the native pre-batching cap; restore its exact IL on removal."""
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    from System import Int32
    if bool(_map_version(module)) == bool(enabled):
        return False
    method = _map_target(module)
    items = list(method.Body.Instructions)
    il = method.Body.GetILProcessor()
    if enabled:
        limit = next(n for n, i in enumerate(items) if str(i.OpCode) == 'ldc.i4' and i.Operand == 60000)
        block = items[limit - 7:limit + 3]
        # The pinned original has no incoming branches or EH boundaries here.
        for instruction in block:
            il.Remove(instruction)
    else:
        visible = next(i for i in items if str(getattr(i.Operand, 'FullName', '')) == 'System.Boolean ObjectData::m_visible')
        anchor = visible.Next.Next
        size = next(i.Operand for i in items if str(i.OpCode) == 'ldfld'
                    and str(getattr(i.Operand, 'FullName', '')) == 'System.Int32 BetterList`1<UnityEngine.Vector3>::size')
        block = (I.Create(O.Ldarg_1), I.Create(O.Ldfld, size), I.Create(O.Ldloc_3), I.Create(O.Ldfld, size),
                 I.Create(O.Ldc_I4_4), I.Create(O.Mul), I.Create(O.Add), I.Create(O.Ldc_I4, Int32(60000)),
                 I.Create(O.Ble, anchor), I.Create(O.Br, items[-1]))
        for instruction in block:
            il.InsertBefore(anchor, instruction)
    if bool(_map_version(module)) != bool(enabled):
        raise RuntimeError('修复安装校验失败。')
    return True


def _template(version=VERSION):
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    if version == 1:
        from object_display_legacy_blob import BLOB
    elif version == 2:
        from object_display_legacy_v2_blob import BLOB
    elif version == 3:
        from object_display_legacy_v3_blob import BLOB
    else:
        from object_display_blob import BLOB
    stream = MemoryStream(Array[Byte](base64.b64decode(BLOB)))
    return AssemblyDefinition.ReadAssembly(stream), stream


def _install_map(module, runtime):
    from Mono.Cecil import FieldAttributes, FieldDefinition
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    methods = _map_methods(module)
    if _map_fields(module) or _map_version(module) != 1:
        raise RuntimeError('修复组件校验失败。')
    owner = module.GetType('MapLinesWidget')
    state = FieldDefinition(MAP_STATE, FieldAttributes.Private, module.TypeSystem.Object)
    owner.Fields.Add(state)
    fields = {str(f.Name): f for f in owner.Fields}
    changed = next(f for f in module.GetType('UIWidget').Fields if str(f.Name) == 'mChanged')
    refs = {str(m.Name): m for m in runtime.Methods}

    def state_address():
        return [I.Create(O.Ldarg_0), I.Create(O.Ldflda, state)]

    def inputs():
        return state_address() + [I.Create(O.Ldarg_0)] + [instruction for name in ('mLines', 'mLineWidth', 'mOuterUV')
                                  for instruction in (I.Create(O.Ldarg_0), I.Create(O.Ldfld, fields[name]))]

    setter = methods['set_lines']
    il = setter.Body.GetILProcessor()
    dirty_store = next(i for i in setter.Body.Instructions if i.OpCode == O.Stfld and i.Operand == changed)
    ret = setter.Body.Instructions[setter.Body.Instructions.Count - 1]
    anchor = dirty_store.Previous.Previous
    for instruction in state_address() + [I.Create(O.Call, refs['DeferMapLines']), I.Create(O.Brtrue, ret)]:
        il.InsertBefore(anchor, instruction)

    fill = methods['OnFill']
    il = fill.Body.GetILProcessor()
    head = fill.Body.Instructions[0]
    for instruction in inputs() + [I.Create(O.Call, refs['BeforeMapFill'])]:
        il.InsertBefore(head, instruction)

    for method, bridge in ((methods['OnUpdate'], 'MapLinesChanged'), (fill, 'AfterMapFill')):
        il = method.Body.GetILProcessor()
        for old_ret in [i for i in method.Body.Instructions if i.OpCode == O.Ret]:
            # Branches targeting a return must run its hook as well. Any
            # native bool return value remains below the hook's own arguments.
            new_ret = I.Create(O.Ret)
            block = inputs() + [I.Create(O.Call, refs[bridge])]
            if bridge == 'MapLinesChanged':
                block += [I.Create(O.Brfalse, new_ret), I.Create(O.Ldarg_0),
                          I.Create(O.Ldc_I4_1), I.Create(O.Stfld, changed)]
            old_ret.OpCode = block[0].OpCode
            old_ret.Operand = None
            for instruction in block[1:] + [new_ret]:
                il.InsertAfter(old_ret, instruction)
                old_ret = instruction
    for method in methods.values():
        method.Body.MaxStackSize = max(method.Body.MaxStackSize, 6)


def _strip_map(module):
    from System import Array
    from Mono.Cecil import FieldAttributes
    from Mono.Cecil.Cil import Instruction, OpCodes as O

    fields = _map_fields(module)
    if len(fields) != 1:
        raise RuntimeError('修复组件校验失败。')
    state = fields[0]
    if (int(state.Attributes) != int(FieldAttributes.Private) or
            str(state.FieldType.FullName) != 'System.Object' or state.HasConstant or
            state.CustomAttributes.Count or state.HasLayoutInfo or state.HasMarshalInfo):
        raise RuntimeError('修复组件校验失败。')

    def drop(method, block, restore_return=False):
        # The original ret is retained as the entry for branches already
        # present in the native method. Other incoming edges are invalid.
        removed = set(block[1:] if restore_return else block)
        if (any(i.Operand in removed for i in method.Body.Instructions
                if i not in removed and isinstance(i.Operand, Instruction)) or
                any(target in removed for i in method.Body.Instructions if i not in removed
                    and isinstance(i.Operand, Array[Instruction]) for target in i.Operand) or
                any(getattr(handler, name) in removed for handler in method.Body.ExceptionHandlers
                    for name in ('TryStart', 'TryEnd', 'HandlerStart', 'HandlerEnd', 'FilterStart'))):
            raise RuntimeError('修复组件校验失败。')
        if restore_return:
            block[0].OpCode, block[0].Operand = O.Ret, None
        il = method.Body.GetILProcessor()
        for instruction in block:
            if instruction in removed:
                il.Remove(instruction)

    methods = _map_methods(module)
    expected = {
        'set_lines': {'DeferMapLines': (2, 1, False, 1)},
        'OnUpdate': {'MapLinesChanged': (9, 5, True, 2)},
        'OnFill': {'BeforeMapFill': (9, 0, False, 1), 'AfterMapFill': (9, 1, True, 2)},
    }
    for method_name, bridges in expected.items():
        method = methods[method_name]
        for name, (before, after, restore_return, count) in bridges.items():
            items = list(method.Body.Instructions)
            anchors = [index for index, i in enumerate(items) if i.OpCode == O.Call
                       and str(getattr(getattr(i.Operand, 'DeclaringType', None), 'FullName', '')) == HELPER
                       and str(i.Operand.Name) == name]
            if len(anchors) != count:
                raise RuntimeError('修复组件校验失败。')
            for index in reversed(anchors):
                if index < before or index + after >= len(items):
                    raise RuntimeError('修复组件校验失败。')
                block = items[index - before:index + after + 1]
                if block[0].OpCode != O.Ldarg_0 or block[1].OpCode != O.Ldflda or block[1].Operand != state:
                    raise RuntimeError('修复组件校验失败。')
                drop(method, block, restore_return)
    state.DeclaringType.Fields.Remove(state)
    if _map_version(module) != 1:
        raise RuntimeError('修复组件校验失败。')


def _shape(owner):
    from simulation_optimization import method_digest
    def walk(t):
        yield t
        for child in t.NestedTypes:
            yield from walk(child)
    return [(str(t.FullName), int(t.Attributes), str(t.BaseType),
             [(str(f.FullName), int(f.Attributes), str(f.Constant) if f.HasConstant else None) for f in t.Fields],
             [(str(m.FullName), method_digest(m)) for m in t.Methods],
             t.Interfaces.Count, t.CustomAttributes.Count, t.Properties.Count, t.Events.Count)
            for t in walk(owner)]


def _strip(module):
    """Undo only the two exact hooks; their original projection is verified next."""
    from Mono.Cecil.Cil import OpCodes as O
    method = _target(module)
    items = list(method.Body.Instructions)
    calls = [i for i in items if str(getattr(getattr(i.Operand, 'DeclaringType', None), 'FullName', '')) == HELPER]
    if len(calls) != 2:
        raise RuntimeError('修复组件校验失败。')
    submit = next((i for i in calls if str(i.Operand.Name) == 'Submit'), None)
    retire = next((i for i in calls if str(i.Operand.Name) == 'Retire'), None)
    if submit is None or retire is None or str(submit.OpCode) != 'call' or str(submit.Previous.OpCode) != 'ldarg.0':
        raise RuntimeError('修复组件校验失败。')
    if ([str(retire.Previous.Previous.OpCode), str(retire.Previous.OpCode), str(retire.OpCode)] != ['ldarg.0', 'ldarg.1', 'call']
            or str(retire.Next.OpCode) != 'ldarg.0'):
        raise RuntimeError('修复组件校验失败。')
    owner = next(t for t in module.Types if str(t.FullName) == 'UIDrawCall')
    native_set = next(m for m in owner.Methods if str(m.Name) == 'Set')
    il = method.Body.GetILProcessor()
    native_anchor = retire.Next
    blocks = [[submit.Previous], [retire.Previous.Previous, retire.Previous, retire]]
    for block in blocks:
        following = block[-1].Next
        for ins in items:
            if ins.Operand == block[0]:
                ins.Operand = following
        for ins in block:
            il.Remove(ins)
    submit.OpCode = O.Callvirt
    submit.Operand = native_set
    # Offsets describe the pre-edit image until Cecil writes it again. Preserve
    # the verified anchor by identity for an immediate helper upgrade.
    return native_anchor


@read_proof
def _version(module):
    from simulation_optimization import method_digest, walk
    matches = [t for t in module.Types if str(t.FullName) == HELPER]
    method = _target(module)
    if not matches:
        if method_digest(method) != ORIGINAL_FILL or _map_fields(module) or _map_version(module):
            raise RuntimeError('修复组件校验失败。')
        return 0
    if len(matches) != 1:
        raise RuntimeError('修复组件校验失败。')
    runtime = matches[0]
    version = 0
    actual_shape = _shape(runtime)
    for candidate in (VERSION, 3, 2, 1):
        template, stream = _template(candidate)
        try:
            expected = next(t for t in template.MainModule.Types if str(t.FullName) == HELPER)
            if candidate == VERSION and not any(str(m.Name) == 'MapLinesChanged' for m in expected.Methods):
                continue
            if actual_shape == _shape(expected):
                version = candidate
                break
        finally:
            template.Dispose(); stream.Dispose()
    if not version:
        raise RuntimeError('修复组件校验失败。')
    if version < VERSION:
        if _map_fields(module):
            raise RuntimeError('修复组件校验失败。')
        _map_version(module)
    # Verify without mutating the target module, including every caller.
    allowed = {str(m.FullName) for t in walk([runtime]) for m in t.Methods} | {str(method.FullName)}
    if version == VERSION:
        allowed.update(str(m.FullName) for m in _map_methods(module).values())
    from managed_inspection import candidate_methods
    for caller in candidate_methods(module, HELPER, MAP_STATE):
        if str(caller.FullName) in allowed:
            continue
        if any(HELPER in str(i.Operand) or f'MapLinesWidget::{MAP_STATE}' in str(i.Operand)
               for i in caller.Body.Instructions):
            raise RuntimeError('修复组件校验失败。')
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    copy_stream = MemoryStream()
    try:
        module.Assembly.Write(copy_stream)
        copy_stream.Position = 0
        copy = AssemblyDefinition.ReadAssembly(copy_stream)
        try:
            _strip(copy.MainModule)
            if method_digest(_target(copy.MainModule)) != ORIGINAL_FILL:
                raise RuntimeError('修复组件校验失败。')
            if version == VERSION:
                # Inverse projection verifies the native paths. Reapplying the
                # exact bridge also proves hook operands, branches and positions.
                expected_map = _map_projection(copy.MainModule)
                _strip_map(copy.MainModule)
                _install_map(copy.MainModule, copy.MainModule.GetType(HELPER))
                if expected_map != _map_projection(copy.MainModule):
                    raise RuntimeError('修复组件校验失败。')
        finally:
            copy.Dispose()
    finally:
        copy_stream.Dispose()
    return version


def inspect(module):
    return bool(_version(module))


def needs_upgrade(module):
    version = _version(module)
    return bool(version and version < VERSION)


def set_enabled(module, enabled):
    version = _version(module)
    current = bool(version)
    upgrade_anchor = None
    if current and enabled and version < VERSION:
        # Only a fully verified historical helper reaches this migration.
        # Native hook projections/callers were validated by _version first.
        upgrade_anchor = _strip(module)
        module.Types.Remove(next(t for t in module.Types if str(t.FullName) == HELPER))
        current = False
    if current == bool(enabled):
        return False
    if not enabled:
        if version == VERSION:
            _strip_map(module)
        _set_map_enabled(module, False)
        _strip(module)
        module.Types.Remove(next(t for t in module.Types if str(t.FullName) == HELPER))
        if inspect(module):
            raise RuntimeError('修复组件校验失败。')
        return True
    from simulation_optimization_import import merge_helper
    template, stream = _template()
    try:
        runtime = merge_helper(module, template, HELPER)
    finally:
        template.Dispose(); stream.Dispose()
    _install_batch(module, runtime, upgrade_anchor)
    _set_map_enabled(module, True)
    _install_map(module, runtime)
    if not inspect(module):
        raise RuntimeError('修复组件校验失败。')
    return True


def _install_batch(module, runtime, upgrade_anchor=None):
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    methods = {str(m.Name): m for m in runtime.Methods}
    fill = _target(module)
    original = list(fill.Body.Instructions)
    il = fill.Body.GetILProcessor()
    call = next(i for i in original if str(getattr(i.Operand, 'FullName', '')).startswith('System.Void UIDrawCall::Set('))
    il.InsertBefore(call, I.Create(O.Ldarg_0))
    call.OpCode = O.Call; call.Operand = methods['Submit']
    anchor = upgrade_anchor if upgrade_anchor is not None else next(i for i in original if i.Offset == 0x0187)
    block = [I.Create(O.Ldarg_0), I.Create(O.Ldarg_1), I.Create(O.Call, methods['Retire'])]
    for ins in original:
        if ins.Operand == anchor:
            ins.Operand = block[0]
        if str(ins.OpCode.OperandType) == 'ShortInlineBrTarget':
            ins.OpCode = getattr(O, str(ins.OpCode.Code)[:-2])
    for ins in block:
        il.InsertBefore(anchor, ins)
    fill.Body.MaxStackSize = max(fill.Body.MaxStackSize, 8)
