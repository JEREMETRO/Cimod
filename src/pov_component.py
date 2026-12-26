"""Reversible POV integration. Installation state comes only from executable IL."""
import base64
import hashlib
import json

from managed_inspection import candidate_methods
import pov_patch as pov
from simulation_optimization import method_digest, walk


def _require(ok):
    if not ok:
        raise RuntimeError('修复组件校验失败。')


def _digest(value):
    return hashlib.sha256(json.dumps(value, separators=(',', ':'), ensure_ascii=True).encode()).hexdigest()


def _method(method):
    # method_digest covers all branches, switches, handler ranges and locals.
    # Also bind named operands to their assembly and exact opcode (including
    # short branches), and reject a different P/Invoke or override target.
    from Mono.Cecil import MemberReference, TypeReference
    operands = []
    if method.HasBody:
        for ins in method.Body.Instructions:
            item = ins.Operand
            owner = item if isinstance(item, TypeReference) else (
                item.DeclaringType if isinstance(item, MemberReference) else None)
            operands.append((str(ins.OpCode), str(owner.Scope) if owner is not None else None))
    native = method.PInvokeInfo if method.HasPInvokeInfo else None
    return (str(method.FullName), method_digest(method), operands,
            [str(a.AttributeType) for a in method.CustomAttributes],
            [str(o) for o in method.Overrides],
            (str(native.Module.Name), str(native.EntryPoint), int(native.Attributes)) if native else None)


def _callbacks(module):
    return [m for name in ('CameraController', 'SelectionPanel') for m in module.GetType(name).Methods
            if str(m.Name) in (pov.CALLBACKS if name == 'CameraController' else ('OnCimodPov',))]


def _hooks(module):
    return [*pov._targets(module).values(), *pov._settings(module), *pov._detail_methods(module),
            *_callbacks(module)]


def fingerprint(module):
    helper = module.GetType(pov.HELPER)
    _require(helper is not None)
    # Ordered lists preserve duplicates. No metadata supplied by an edited
    # game assembly can establish the expected signature.
    types = [(str(t.FullName), int(t.Attributes), str(t.BaseType),
              [str(i.InterfaceType) for i in t.Interfaces],
              t.CustomAttributes.Count, t.Properties.Count, t.Events.Count, t.GenericParameters.Count,
              [(str(f.FullName), int(f.Attributes), str(f.Constant) if f.HasConstant else None,
                f.CustomAttributes.Count, bytes(f.InitialValue).hex()) for f in t.Fields],
              [_method(m) for m in t.Methods]) for t in walk([helper])]
    return _digest((types, [_method(m) for m in _hooks(module)]))


def _check_references(module, helper):
    prefix = 'CIM2Pov'
    names = (prefix, 'SelectionPanel::OnCimodPov', *('CameraController::' + n + '(' for n in pov.CALLBACKS))
    allowed = set()
    if helper is not None:
        allowed.update(_hooks(module))
        for typ in walk([helper]):
            allowed.update(typ.Methods)
    _require(all(m in allowed for m in candidate_methods(module, *names)))
    # The managed prefilter covers method bodies and signatures. Include
    # non-method references too before deleting a type or introducing one.
    if helper is not None:
        for owner in module.GetTypes():
            if str(owner.FullName).split('/')[0] == pov.HELPER:
                continue
            _require(prefix not in str(owner.BaseType)
                     and all(prefix not in str(f.FieldType) for f in owner.Fields)
                     and all(prefix not in str(i.InterfaceType) for i in owner.Interfaces)
                     and all(prefix not in str(p.PropertyType) for p in owner.Properties)
                     and all(prefix not in str(e.EventType) for e in owner.Events))


def inspect(module):
    matches = [t for t in module.Types if str(t.Name).startswith('CIM2Pov')]
    if not matches:
        pov._check_original(module)
        _check_references(module, None)
        return False
    from pov_blob import FINGERPRINT
    _require(len(matches) == 1 and str(matches[0].FullName) == pov.HELPER)
    _require(fingerprint(module) == FINGERPRINT)
    _check_references(module, matches[0])
    return True


def _strip(module):
    """Inverse of _inject, only after the complete installed fingerprint matched."""
    from Mono.Cecil.Cil import OpCodes
    from System import Single

    for callback in _callbacks(module):
        callback.DeclaringType.Methods.Remove(callback)
    for name, method in pov._targets(module).items():
        body = method.Body
        code = body.Instructions
        if name == 'UpdateGameObjects':
            body.ExceptionHandlers.RemoveAt(body.ExceptionHandlers.Count - 1)
            end = code[code.Count - 1]
            for ins in code:
                if ins.OpCode == OpCodes.Leave and ins.Operand == end:
                    ins.OpCode, ins.Operand = OpCodes.Ret, None
            for _ in range(3):
                code.RemoveAt(code.Count - 1)
        size = 4 if name in pov.INPUT_HOOKS else 6 if name == 'OnPreCull' else 2
        for _ in range(size):
            code.RemoveAt(0)
    for method in pov._settings(module):
        code = method.Body.Instructions
        index, = [i for i, ins in enumerate(code) if ins.OpCode == OpCodes.Call
                  and str(ins.Operand.DeclaringType) == pov.HELPER]
        code.RemoveAt(index)
        code.RemoveAt(index - 1)
    refresh, destroy, keyboard = pov._detail_methods(module)
    for method, size in ((destroy, 2), (keyboard, 5)):
        for _ in range(size):
            method.Body.Instructions.RemoveAt(0)
    code = refresh.Body.Instructions
    index, = [i for i, ins in enumerate(code) if ins.OpCode == OpCodes.Call
              and str(ins.Operand.DeclaringType) == pov.HELPER]
    code.RemoveAt(index)
    code[index - 1].OpCode, code[index - 1].Operand = OpCodes.Ldc_R4, Single(30)
    module.Types.Remove(module.GetType(pov.HELPER))
    pov._check_original(module)


def _install(module):
    from Mono.Cecil import AssemblyDefinition
    from System import Array, Byte
    from System.IO import MemoryStream
    from pov_blob import BLOB, TEMPLATE_SHA256
    data = base64.b64decode(BLOB, validate=True)
    _require(hashlib.sha256(data).hexdigest() == TEMPLATE_SHA256)
    stream = MemoryStream(Array[Byte](data))
    template = None
    try:
        template = AssemblyDefinition.ReadAssembly(stream)
        pov._inject(module, template)
    finally:
        if template is not None:
            template.Dispose()
        stream.Dispose()


def set_enabled(module, enabled):
    _require(type(enabled) is bool)
    if inspect(module) == enabled:
        return False
    refs = tuple(map(str, module.AssemblyReferences))
    if enabled:
        _install(module)
    else:
        _strip(module)
    _require(tuple(map(str, module.AssemblyReferences)) == refs)
    _require(inspect(module) == enabled)
    return True
