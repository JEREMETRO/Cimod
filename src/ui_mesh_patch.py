"""Fix original NGUI's logical-count versus upload-capacity mismatch."""
import hashlib,json

ORIGINAL_SET_SHA256='dfba865ea471d8280f4953524e6700033992730305ea50f513ba84c73a90ac9a'
HELPER='CIM2_NormalizeUIBuffersV1'
PATCHED_SET_SHA256='cbdcbbbb58d6791af855a326747dfadf6a869e5d4f09eee8e38dfd8bd3fedb1b'
PATCHED_HELPER_SHA256='44c2f03aafc0eccd4ae110f832ad54524078721dd01b95c647ed0a304ca18be9'
HIDPI_BOUNDS='System.Void CIM2HiDpiV1::GeometryBoundsAlreadyUpdated(UnityEngine.Mesh)'


def _hidpi_bounds_call(method):
    calls=[i for i in method.Body.Instructions if str(i.Operand)==HIDPI_BOUNDS]
    if len(calls)>1:raise RuntimeError('Duplicate HiDPI mesh bounds hooks')
    if calls and str(calls[0].OpCode)!='call':raise RuntimeError('Invalid HiDPI mesh bounds call')
    return calls[0] if calls else None

def _fingerprint(method):
    instructions=list(method.Body.Instructions)
    def operand(value):
        return ['target',instructions.index(value)] if hasattr(value,'OpCode') else str(value)
    # The separate HiDPI guard verifies this exact helper and its callers. Its
    # bounds hook preserves all of this component's capacity edits.
    return hashlib.sha256(json.dumps([('callvirt','System.Void UnityEngine.Mesh::RecalculateBounds()')
        if str(i.Operand)==HIDPI_BOUNDS else (str(i.OpCode),operand(i.Operand))
        for i in instructions],sort_keys=True).encode()).hexdigest()

def _validate_helper_callers(module, method, helper):
    def walk(types):
        for item in types:
            yield item
            yield from walk(item.NestedTypes)
    from managed_inspection import candidate_methods
    candidates=set(candidate_methods(module,HELPER))
    for item in walk(module.Types):
        for caller in item.Methods:
            if caller not in candidates:continue
            if caller == method or not caller.HasBody:
                continue
            if any(str(getattr(ins.Operand, 'Name', '')) == HELPER
                   and str(getattr(ins.Operand, 'FullName', '')) == str(helper.FullName)
                   for ins in caller.Body.Instructions):
                raise RuntimeError('UI helper has an unknown caller; refusing an unverified rewrite')

def _valid_call_shape(method, has_this):
    return (method.HasBody and method.HasThis == has_this and not method.ExplicitThis
            and str(method.CallingConvention) == 'Default' and not method.HasGenericParameters
            and int(method.ImplAttributes) == 0)

def install_ui_mesh_capacity(module, *, _inspect_only=False, _skip_hidpi_guard=False):
    from System import Int32
    from Mono.Cecil import MethodDefinition,MethodAttributes,ParameterDefinition,TypeReference,MethodReference
    from Mono.Cecil.Cil import Instruction as I,OpCodes as O,VariableDefinition
    owner=next((t for t in module.Types if str(t.Name)=='UIDrawCall'),None)
    if owner is None:raise RuntimeError('Missing original UIDrawCall; UI stability patch was not applied')
    method=next(m for m in owner.Methods if str(m.Name)=='Set')
    if _hidpi_bounds_call(method) is not None and not _skip_hidpi_guard:
        from hidpi_patch import read_component_info
        if not read_component_info(module)['enabled']:
            raise RuntimeError('Unverified HiDPI mesh bounds hook')
    expected_types=['BetterList`1<UnityEngine.Vector3>','BetterList`1<UnityEngine.Vector3>',
                    'BetterList`1<UnityEngine.Vector4>','BetterList`1<UnityEngine.Vector2>','BetterList`1<UnityEngine.Color>']
    valid_shape=(_valid_call_shape(method, True) and
                 str(method.Attributes)=='CompilerControlled, Public, HideBySig' and
                 str(method.ReturnType.FullName)=='System.Void' and
                 [str(p.ParameterType.FullName) for p in method.Parameters]==expected_types and
                 method.Body.InitLocals and method.Body.ExceptionHandlers.Count==0 and
                 [str(v.VariableType.FullName) for v in method.Body.Variables]==['System.Int32']*6 and
                 method.Body.MaxStackSize>=4)
    if not valid_shape:raise RuntimeError('UIDrawCall.Set metadata differs from the verified original')
    helpers=[m for m in owner.Methods if str(m.Name)==HELPER]
    if len(helpers)>1:raise RuntimeError('Duplicate UI stability helpers; refusing an unverified rewrite')
    existing=helpers[0] if helpers else None
    if existing is not None:
        valid=(_valid_call_shape(existing, False) and _fingerprint(method)==PATCHED_SET_SHA256
               and _fingerprint(existing)==PATCHED_HELPER_SHA256)
        for candidate,attributes,locals_count,stack_min in [(method,'CompilerControlled, Public, HideBySig',6,5),
                                                          (existing,'CompilerControlled, Private, Static, HideBySig',1,2)]:
            valid=valid and _valid_call_shape(candidate, candidate == method)
            valid=valid and str(candidate.Attributes)==attributes and str(candidate.ReturnType.FullName)=='System.Void'
            valid=valid and [str(p.ParameterType.FullName) for p in candidate.Parameters]==expected_types
            valid=valid and candidate.Body.InitLocals and candidate.Body.ExceptionHandlers.Count==0
            valid=valid and [str(v.VariableType.FullName) for v in candidate.Body.Variables]==['System.Int32']*locals_count
            valid=valid and candidate.Body.MaxStackSize>=stack_min
        if not valid:
            raise RuntimeError('Incomplete UI stability patch; refusing an unverified rewrite')
        _validate_helper_callers(module, method, existing)
        return bool(_inspect_only)
    if _fingerprint(method)!=ORIGINAL_SET_SHA256:
        raise RuntimeError('UIDrawCall.Set differs from the verified original; refusing an unverified rewrite')
    if _inspect_only:
        return False
    original=list(method.Body.Instructions);offsets={i.Offset:i for i in original}
    buffers={str(i.Operand.DeclaringType.FullName):i.Operand for i in original
             if str(i.OpCode)=='ldfld' and str(getattr(i.Operand,'Name',''))=='buffer'}
    trims={str(i.Operand.DeclaringType.FullName):i.Operand for i in original
           if str(getattr(i.Operand,'Name',''))=='Trim'}
    size=next(i.Operand for i in original if str(getattr(i.Operand,'Name',''))=='size')
    min_ref=MethodReference('Min',module.TypeSystem.Int32,TypeReference('System','Math',module,module.TypeSystem.CoreLibrary))
    min_ref.Parameters.Add(ParameterDefinition(module.TypeSystem.Int32));min_ref.Parameters.Add(ParameterDefinition(module.TypeSystem.Int32))
    helper=MethodDefinition(HELPER,MethodAttributes.Private|MethodAttributes.Static|MethodAttributes.HideBySig,module.TypeSystem.Void)
    for p in method.Parameters:helper.Parameters.Add(ParameterDefinition(p.Name,p.Attributes,p.ParameterType))
    owner.Methods.Add(helper);body=helper.Body;body.InitLocals=True;body.MaxStackSize=2
    capacity=VariableDefinition(module.TypeSystem.Int32);body.Variables.Add(capacity)
    emit=body.Instructions.Add
    emit(I.Create(O.Ldc_I4,Int32(65000)));emit(I.Create(O.Stloc,capacity))
    # Shared upload length may only shrink. All valid original inputs have
    # enough storage for their active prefix; optional normals/tangents can
    # have grown to different capacities after a panel mode change.
    for p in helper.Parameters:
        skip=I.Create(O.Nop);emit(I.Create(O.Ldarg,p));emit(I.Create(O.Brfalse,skip))
        emit(I.Create(O.Ldloc,capacity));emit(I.Create(O.Ldarg,p));emit(I.Create(O.Ldfld,buffers[str(p.ParameterType.FullName)]))
        emit(I.Create(O.Ldlen));emit(I.Create(O.Conv_I4));emit(I.Create(O.Call,min_ref));emit(I.Create(O.Stloc,capacity));emit(skip)
    apply=I.Create(O.Nop)
    emit(I.Create(O.Ldloc,capacity));emit(I.Create(O.Ldarg,helper.Parameters[0]));emit(I.Create(O.Ldfld,size));emit(I.Create(O.Bge,apply));emit(I.Create(O.Ret));emit(apply)
    for p in helper.Parameters:
        skip=I.Create(O.Nop);emit(I.Create(O.Ldarg,p));emit(I.Create(O.Brfalse,skip))
        emit(I.Create(O.Ldarg,p));emit(I.Create(O.Ldloc,capacity));emit(I.Create(O.Callvirt,trims[str(p.ParameterType.FullName)]));emit(skip)
    emit(I.Create(O.Ret))
    il=method.Body.GetILProcessor()
    # Clamp the existing 17/16 preallocation to avoid an unnecessary oversized
    # temporary array before the common upload length is normalized.
    for ins in original:
        if str(ins.OpCode)=='shr' and str(ins.Next.OpCode)=='callvirt' and str(getattr(ins.Next.Operand,'Name',''))=='Trim':
            limit=I.Create(O.Ldc_I4,Int32(65000));il.InsertAfter(ins,limit);il.InsertAfter(limit,I.Create(O.Call,min_ref))
    anchor=offsets[0x02af];entry=I.Create(O.Ldarg_1)
    method.Body.MaxStackSize=max(method.Body.MaxStackSize,5)
    for ins in [entry,I.Create(O.Ldarg_2),I.Create(O.Ldarg_3),I.Create(O.Ldarg,method.Parameters[3]),I.Create(O.Ldarg,method.Parameters[4]),I.Create(O.Call,helper)]:il.InsertBefore(anchor,ins)
    for ins in original:
        if ins.Operand==anchor:ins.Operand=entry
        if str(ins.OpCode.OperandType)=='ShortInlineBrTarget':ins.OpCode=getattr(O,str(ins.OpCode.Code)[:-2])
    return True


def ui_mesh_capacity_enabled(module):
    """Inspect the entire verified patch, without relying on sidecar intent."""
    return install_ui_mesh_capacity(module, _inspect_only=True)


def remove_ui_mesh_capacity(module):
    """Reverse only V1's verified edits; never replace the user's whole DLL."""
    if not ui_mesh_capacity_enabled(module):
        return False
    owner = next(t for t in module.Types if str(t.Name) == 'UIDrawCall')
    method = next(m for m in owner.Methods if str(m.Name) == 'Set')
    helper = next(m for m in owner.Methods if str(m.Name) == HELPER)
    il = method.Body.GetILProcessor()
    call = next(i for i in method.Body.Instructions if i.Operand == helper)
    block = [call]
    for _ in range(5):
        block.insert(0, block[0].Previous)
    anchor = call.Next
    for ins in method.Body.Instructions:
        if ins.Operand == block[0]:
            ins.Operand = anchor
    for ins in block:
        il.Remove(ins)
    for ins in list(method.Body.Instructions):
        if str(ins.OpCode) == 'shr':
            limit, minimum = ins.Next, ins.Next.Next
            if str(limit.OpCode) == 'ldc.i4' and int(limit.Operand) == 65000:
                il.Remove(minimum)
                il.Remove(limit)
    # The verified original uses long branches. Fingerprint the result
    # before dropping our helper.
    if _fingerprint(method) != ORIGINAL_SET_SHA256:
        raise RuntimeError('UI repair reversal did not match the verified original')
    owner.Methods.Remove(helper)
    method.Body.MaxStackSize = 4
    return True
