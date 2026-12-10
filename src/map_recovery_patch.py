"""Install/inspect/reverse only the verified single-player terrain recovery hooks."""
import base64
import hashlib
import json
from managed_inspection import read_proof
from map_recovery_blob import BLOB, LEGACY_BLOBS


def _fingerprint(method, instructions=None, overrides=None):
    items = list(method.Body.Instructions) if instructions is None else instructions
    def operand(value):
        return ['target', items.index(value)] if hasattr(value, 'OpCode') else str(value)
    changes = overrides or {}
    return hashlib.sha256(json.dumps([(str(changes.get(i, (i.OpCode, i.Operand))[0]),
                                      operand(changes.get(i, (i.OpCode, i.Operand))[1]))
                                     for i in items], sort_keys=True).encode()).hexdigest()

RUNTIME = 'CIM2MapRecoveryV1'
ORIGINAL = {'OnLoadGame': 'be89eae64a2165355bb1862f643f406c2de67418ad5abd9ddf82f17c48065a9f',
            'LoadTerrainData': '02e2bddf35585237e0a21cd0efe79e220d987d88e6f38cb86ad3ba98e159febb',
            'Awake': '4141dd1e776086bf85a9e6f528ea2934f350859298d20bda64c67af723678b77',
            'CloudEnumerateUserSubscribedFilesResult': '3e561346791f0d3aca4a125ee705e94e52d7d12604af10a32d14c99910247ee3',
            'CloudGetPublishedFileDetailsResult': '05bfff54ecaa8c7a12a941e0dc5d49928fdf5bed8619bd75e87cd05a612a256d',
            'CloudDownloadUGCResult': 'fb9418a7ee207ee8f32900fc57b293f7c65b7f1f09bb4c9d26d1749d98439ffd',
            'ReadFile': 'ed77dbd87c232e563a3f59c4af72fd4b9999e226f21b81c4ff79e715bb04ff25'}
ORIGINAL_METADATA = {
    'OnLoadGame': ('CompilerControlled, Private, HideBySig', 'System.Void', ('System.String',), True, ('System.String',), ()),
    'LoadTerrainData': ('CompilerControlled, Public, HideBySig', 'GameState/SerializableTerrainData', ('System.String',), True,
                        ('System.String', 'GameState/SerializableTerrainData', 'CloudStream', 'GameState/SerializableMetaData'),
                        (('Finally', 'None', 41, 96, 96, 99, None),)),
    'Awake': ('CompilerControlled, Private, HideBySig', 'System.Void', (), True,
              ('System.Boolean', 'ManagedSteam.Exceptions.AlreadyLoadedException', 'ManagedSteam.Exceptions.SteamInitializeFailedException', 'ManagedSteam.Exceptions.SteamInterfaceInitializeFailedException', 'System.DllNotFoundException'),
              (('Catch', 'ManagedSteam.Exceptions.AlreadyLoadedException', 2, 6, 6, 25, None), ('Catch', 'ManagedSteam.Exceptions.SteamInitializeFailedException', 2, 6, 25, 44, None), ('Catch', 'ManagedSteam.Exceptions.SteamInterfaceInitializeFailedException', 2, 6, 44, 63, None), ('Catch', 'System.DllNotFoundException', 2, 6, 63, 82, None))),
    'CloudEnumerateUserSubscribedFilesResult': ('CompilerControlled, Private, HideBySig', 'System.Void', ('ManagedSteam.CallbackStructures.CloudEnumerateUserSubscribedFilesResult', 'System.Boolean'), True, ('System.Int32', 'System.Int32'), ()),
    'CloudGetPublishedFileDetailsResult': ('CompilerControlled, Private, HideBySig', 'System.Void', ('ManagedSteam.CallbackStructures.CloudGetPublishedFileDetailsResult', 'System.Boolean'), True, ('SteamManager/WorkshopFile', 'System.UInt64', 'ManagedSteam.SteamTypes.PublishedFileId', 'ManagedSteam.SteamTypes.PublishedFileId'), ()),
    'CloudDownloadUGCResult': ('CompilerControlled, Private, HideBySig', 'System.Void', ('ManagedSteam.CallbackStructures.CloudDownloadUGCResult', 'System.Boolean'), True, (), ()),
    'ReadFile': ('CompilerControlled, Public, HideBySig', 'CloudStream', ('System.String', 'System.Int32'), True, ('System.String[]', 'System.UInt64', 'SteamManager/WorkshopFile', 'System.Int32', 'System.Int32', 'System.Int32', 'System.Int32', 'System.String', 'System.Exception', 'CloudStream'), (('Catch', 'System.Exception', 2, 140, 140, 151, None),))}


def _targets(module):
    return [next(m for t in module.Types if str(t.Name) == owner for m in t.Methods if str(m.Name) == name)
            for owner, name in [('MainMenu', 'OnLoadGame'), ('GameState', 'LoadTerrainData'), ('SteamManager', 'Awake'),
                                ('SteamManager', 'CloudEnumerateUserSubscribedFilesResult'), ('SteamManager', 'CloudGetPublishedFileDetailsResult'),
                                ('SteamManager', 'CloudDownloadUGCResult'), ('CloudManager', 'ReadFile')]]


def _metadata(method, instructions=None):
    items = list(method.Body.Instructions) if instructions is None else instructions
    def index(value):
        return None if value is None else items.index(value)
    return (str(method.Attributes), str(method.ReturnType.FullName),
            tuple(str(p.ParameterType.FullName) for p in method.Parameters),
            bool(method.Body.InitLocals), tuple(str(v.VariableType.FullName) for v in method.Body.Variables),
            tuple((str(e.HandlerType), str(e.CatchType), *(index(getattr(e, attr)) for attr in
                  ('TryStart', 'TryEnd', 'HandlerStart', 'HandlerEnd', 'FilterStart')))
                  for e in method.Body.ExceptionHandlers))


def _call_shape(method):
    return (bool(method.HasThis), bool(method.ExplicitThis), str(method.CallingConvention),
            method.GenericParameters.Count)


def _template(blob=None):
    from System import Array, Byte
    from System.IO import MemoryStream
    from Mono.Cecil import AssemblyDefinition
    stream = MemoryStream(Array[Byte](base64.b64decode(BLOB if blob is None else blob)))
    # Cecil lazily reads method bodies. Keep its image stream alive until
    # the returned assembly is disposed by the caller.
    return AssemblyDefinition.ReadAssembly(stream)


def _runtime_valid(owner, blob=None):
    template = _template(blob)
    try:
        source = next(t for t in template.MainModule.Types if str(t.Name) == RUNTIME)
        def fields(t):
            return [(str(f.Name), str(f.Attributes), str(f.FieldType.FullName), str(f.Constant) if f.HasConstant else None) for f in t.Fields]
        if (str(owner.Attributes) != str(source.Attributes) or str(owner.Namespace) != str(source.Namespace) or
                str(owner.BaseType) != str(source.BaseType) or fields(owner) != fields(source) or
                owner.NestedTypes.Count or owner.Properties.Count or owner.Events.Count or
                owner.Interfaces.Count or owner.CustomAttributes.Count or
                owner.GenericParameters.Count != source.GenericParameters.Count):
            return False
        if owner.Methods.Count != source.Methods.Count:
            return False
        for actual, expected in zip(owner.Methods, source.Methods):
            if (str(actual.Name) != str(expected.Name) or str(actual.ImplAttributes) != str(expected.ImplAttributes) or
                    _call_shape(actual) != _call_shape(expected) or
                    actual.CustomAttributes.Count or actual.Overrides.Count or
                    [(str(p.Name), str(p.Attributes)) for p in actual.Parameters] !=
                    [(str(p.Name), str(p.Attributes)) for p in expected.Parameters] or
                    _metadata(actual) != _metadata(expected) or _fingerprint(actual) != _fingerprint(expected)):
                return False
        return True
    finally:
        template.Dispose()


def _blocks(module, owner):
    menu, terrain, awake, subscriptions, details, download, readfile = _targets(module)
    start = list(menu.Body.Instructions)[:5]
    if ([str(i.OpCode) for i in start] != ['ldarg.0', 'ldarg.1', 'call', 'brtrue', 'ret'] or
            str(getattr(start[2].Operand, 'DeclaringType', '')) != RUNTIME or
            str(getattr(start[2].Operand, 'Name', '')) != 'BeginLoad' or start[3].Operand != start[4].Next):
        raise RuntimeError('Incomplete map preflight hook; refusing an unverified rewrite')
    calls = [i for i in terrain.Body.Instructions if str(getattr(i.Operand, 'DeclaringType', '')) == RUNTIME]
    if len(calls) != 1:
        raise RuntimeError('Incomplete map recovery hook')
    call = calls[0]; fallback = [call.Previous, call, call.Next]
    if ([str(i.OpCode) for i in fallback] != ['ldarg.1', 'call', 'castclass'] or
            str(getattr(call.Operand, 'Name', '')) != 'Fallback' or str(call.Next.Operand) != 'CloudStream' or
            str(getattr(call.Previous.Previous.Operand, 'FullName', '')) != 'CloudStream CloudManager::ReadFile(System.String,System.Int32)'):
        raise RuntimeError('Unverified map recovery hook')
    blocks = [(menu, start), (terrain, fallback)]
    def hook(method, name):
        found = [i for i in method.Body.Instructions if str(getattr(i.Operand, 'DeclaringType', '')) == RUNTIME and str(getattr(i.Operand, 'Name', '')) == name]
        if len(found) != 1: raise RuntimeError('Incomplete map cache hook: ' + name)
        return found[0]
    restore = hook(awake, 'RestoreSubscriptions')
    if str(restore.Previous.OpCode) != 'ldarg.0' or str(getattr(restore.Previous.Previous.Operand, 'Name', '')) != 'set_FileSizes':
        raise RuntimeError('Map list restoration moved before original dictionaries')
    blocks.append((awake, [restore.Previous, restore]))
    for method, name, guarded in [(subscriptions, 'ObserveSubscriptions', True), (details, 'ObserveDetails', False), (download, 'CompleteDownload', False)]:
        length = 7 if guarded else 5
        block = list(method.Body.Instructions)[:length]
        expected = ['ldarg.0', 'ldarg.1', 'box', 'ldarg.2', 'call'] + (['brtrue', 'ret'] if guarded else [])
        if [str(i.OpCode) for i in block] != expected or block[4] != hook(method, name) or str(block[2].Operand) != str(method.Parameters[0].ParameterType):
            raise RuntimeError('Unverified map callback hook: ' + name)
        if guarded and block[5].Operand != block[6].Next: raise RuntimeError('Unverified map subscription branch')
        blocks.append((method, block))
    block = list(readfile.Body.Instructions)[:8]
    if [str(i.OpCode) for i in block] != ['ldarg.1', 'ldarg.2', 'call', 'castclass', 'dup', 'brfalse', 'ret', 'pop'] or block[2] != hook(readfile, 'ReadCachedWorkshop') or str(block[3].Operand) != 'CloudStream' or block[5].Operand != block[7]:
        raise RuntimeError('Unverified cache read priority')
    blocks.append((readfile, block))
    wrapped = hook(details, 'DownloadIfNeeded')
    boxing = wrapped.Previous.Previous
    if str(wrapped.OpCode) != 'call' or str(wrapped.Previous.OpCode) != 'ldc.i4.0' or str(boxing.OpCode) != 'box' or str(boxing.Operand) != 'ManagedSteam.SteamTypes.UGCHandle':
        raise RuntimeError('Unverified conditional download hook')
    blocks.append((details, [boxing]))
    expected_calls = {'OnLoadGame': 1, 'LoadTerrainData': 1, 'Awake': 1, 'ReadFile': 1, 'CloudEnumerateUserSubscribedFilesResult': 1, 'CloudGetPublishedFileDetailsResult': 2, 'CloudDownloadUGCResult': 1}
    for method in _targets(module):
        count = sum(str(getattr(i.Operand, 'DeclaringType', '')) == RUNTIME for i in method.Body.Instructions)
        if count != expected_calls[str(method.Name)]: raise RuntimeError('Unexpected extra map hooks')
    return blocks, wrapped


def _native_download(module):
    return next(i.Operand for t in module.Types if str(t.Name) == 'CloudStream' for m in t.Methods if m.HasBody
                for i in m.Body.Instructions if str(getattr(i.Operand, 'FullName', '')) == 'System.Void ManagedSteam.ICloud::UGCDownload(ManagedSteam.SteamTypes.UGCHandle,System.UInt32)')


@read_proof
def map_recovery_enabled(module):
    owners = [t for t in module.Types if str(t.Name) == RUNTIME]
    if len(owners) > 1:
        raise RuntimeError('Duplicate map recovery runtime')
    owner = owners[0] if owners else None
    blocks, wrapped = _blocks(module, owner) if owner is not None else ([], None)
    removed = {}
    for method, block in blocks: removed.setdefault(str(method.Name), []).extend(block)
    from Mono.Cecil.Cil import OpCodes
    for method in _targets(module):
        if _call_shape(method) != (True, False, 'Default', 0):
            raise RuntimeError('Map load method metadata differs from the original')
        items = [i for i in method.Body.Instructions if i not in removed.get(str(method.Name), [])]
        overrides = {wrapped: (OpCodes.Callvirt, _native_download(module))} if str(method.Name) == 'CloudGetPublishedFileDetailsResult' and wrapped is not None else None
        if _fingerprint(method, items, overrides) != ORIGINAL[str(method.Name)]:
            raise RuntimeError('Map load method differs from the verified original')
        if _metadata(method, items) != ORIGINAL_METADATA[str(method.Name)]:
            raise RuntimeError('Map load method metadata differs from the original')
    if owner is not None and not (_runtime_valid(owner) or any(_runtime_valid(owner, blob) for blob in LEGACY_BLOBS.values())):
        raise RuntimeError('Map recovery runtime is damaged or unsupported')
    return owner is not None


def map_recovery_needs_upgrade(module):
    """Inspect every native hook and accept only current or exact known legacy runtimes."""
    if not map_recovery_enabled(module):
        return False
    owner = next(t for t in module.Types if str(t.Name) == RUNTIME)
    return not _runtime_valid(owner)


def _merge(module):
    """Copy a self-contained non-generic runtime, retargeting BCL to game CLR."""
    from System import Int32, Int64, SByte, Single, Double
    from Mono.Cecil import TypeDefinition, TypeReference, ArrayType, ByReferenceType, FieldDefinition, MethodDefinition, ParameterDefinition, FieldReference, MethodReference
    from Mono.Cecil.Cil import Instruction, OpCodes, VariableDefinition, ExceptionHandler
    template = _template()
    try:
        source = next(t for t in template.MainModule.Types if str(t.Name) == RUNTIME)
        owner = TypeDefinition(source.Namespace, source.Name, source.Attributes, module.TypeSystem.Object)
        module.Types.Add(owner); mapping = {source: owner}
        def typ(t):
            if str(t.FullName) == RUNTIME: return owner
            if isinstance(t, ArrayType): return ArrayType(typ(t.ElementType), t.Rank)
            if isinstance(t, ByReferenceType): return ByReferenceType(typ(t.ElementType))
            primitive = getattr(module.TypeSystem, str(t.MetadataType), None)
            if primitive is not None: return primitive
            scope = module.TypeSystem.CoreLibrary if str(t.Scope.Name) == 'mscorlib' else next(
                (r for r in module.AssemblyReferences if str(r.Name) == str(t.Scope.Name)), None)
            if scope is None: raise RuntimeError('Unsupported map runtime dependency: ' + str(t.Scope))
            return TypeReference(t.Namespace, t.Name, module, scope, t.IsValueType)
        for f in source.Fields:
            nf = FieldDefinition(f.Name, f.Attributes, typ(f.FieldType)); owner.Fields.Add(nf); mapping[f] = nf
            if f.HasConstant: nf.Constant = Int64(f.Constant) if str(f.FieldType.FullName) == 'System.Int64' else Int32(f.Constant)
        for m in source.Methods:
            nm = MethodDefinition(m.Name, m.Attributes, typ(m.ReturnType)); owner.Methods.Add(nm); mapping[m] = nm
            for p in m.Parameters:
                np = ParameterDefinition(p.Name, p.Attributes, typ(p.ParameterType)); nm.Parameters.Add(np); mapping[p] = np
        def operand(value):
            if value is None: return None
            if value in mapping: return mapping[value]
            if isinstance(value, TypeReference): return typ(value)
            if isinstance(value, FieldReference): return FieldReference(value.Name, typ(value.FieldType), typ(value.DeclaringType))
            if isinstance(value, MethodReference):
                if str(value.DeclaringType.FullName) == RUNTIME:
                    return next(m for m in owner.Methods if str(m.Name) == str(value.Name))
                ref = MethodReference(value.Name, typ(value.ReturnType), typ(value.DeclaringType))
                ref.HasThis = value.HasThis; ref.ExplicitThis = value.ExplicitThis; ref.CallingConvention = value.CallingConvention
                for p in value.Parameters: ref.Parameters.Add(ParameterDefinition(typ(p.ParameterType)))
                return ref
            return value
        for m in source.Methods:
            body = mapping[m].Body; body.InitLocals = m.Body.InitLocals; body.MaxStackSize = m.Body.MaxStackSize
            for v in m.Body.Variables:
                nv = VariableDefinition(typ(v.VariableType)); body.Variables.Add(nv); mapping[v] = nv
            for ins in m.Body.Instructions:
                ni = Instruction.Create(OpCodes.Nop); ni.OpCode = ins.OpCode; body.Instructions.Add(ni); mapping[ins] = ni
            for ins in m.Body.Instructions:
                value = operand(ins.Operand)
                box = {'InlineI': Int32, 'InlineI8': Int64, 'ShortInlineI': SByte, 'InlineR': Double, 'ShortInlineR': Single}.get(str(ins.OpCode.OperandType))
                mapping[ins].Operand = box(value) if box is not None else value
            for eh in m.Body.ExceptionHandlers:
                ne = ExceptionHandler(eh.HandlerType)
                for attr in ('TryStart', 'TryEnd', 'HandlerStart', 'HandlerEnd', 'FilterStart'): setattr(ne, attr, mapping.get(getattr(eh, attr)))
                if eh.CatchType is not None: ne.CatchType = typ(eh.CatchType)
                body.ExceptionHandlers.Add(ne)
        return owner
    finally:
        template.Dispose()


def configure_map_recovery(module, enabled):
    actual = map_recovery_enabled(module)
    upgrading = actual and bool(enabled) and not _runtime_valid(next(t for t in module.Types if str(t.Name) == RUNTIME))
    if actual == bool(enabled) and not upgrading: return False
    from Mono.Cecil.Cil import Instruction as I, OpCodes as O
    if actual:
        owner = next(t for t in module.Types if str(t.Name) == RUNTIME)
        blocks, wrapped = _blocks(module, owner)
        wrapped.OpCode = O.Callvirt; wrapped.Operand = _native_download(module)
        for method, block in blocks:
            for ins in block: method.Body.GetILProcessor().Remove(ins)
        module.Types.Remove(owner)
    if enabled:
        owner = _merge(module)
        menu, terrain, awake, subscriptions, details, download, readfile = _targets(module)
        begin = next(m for m in owner.Methods if str(m.Name) == 'BeginLoad')
        fallback = next(m for m in owner.Methods if str(m.Name) == 'Fallback')
        il = menu.Body.GetILProcessor(); entry = menu.Body.Instructions[0]
        for ins in [I.Create(O.Ldarg_0), I.Create(O.Ldarg_1), I.Create(O.Call, begin), I.Create(O.Brtrue, entry), I.Create(O.Ret)]: il.InsertBefore(entry, ins)
        il = terrain.Body.GetILProcessor()
        read = next(i for i in terrain.Body.Instructions if str(getattr(i.Operand, 'FullName', '')) == 'CloudStream CloudManager::ReadFile(System.String,System.Int32)')
        anchor = read.Next
        cloud = next(t for t in module.Types if str(t.Name) == 'CloudStream')
        for ins in [I.Create(O.Ldarg_1), I.Create(O.Call, fallback), I.Create(O.Castclass, cloud)]: il.InsertBefore(anchor, ins)
        terrain.Body.MaxStackSize = max(terrain.Body.MaxStackSize, 2)
        methods = {str(m.Name): m for m in owner.Methods}
        files = next(i for i in awake.Body.Instructions if str(getattr(i.Operand, 'Name', '')) == 'set_FileSizes')
        il = awake.Body.GetILProcessor(); anchor = files.Next
        for ins in [I.Create(O.Ldarg_0), I.Create(O.Call, methods['RestoreSubscriptions'])]: il.InsertBefore(anchor, ins)
        for method, name, guarded in [(subscriptions, 'ObserveSubscriptions', True), (details, 'ObserveDetails', False), (download, 'CompleteDownload', False)]:
            il = method.Body.GetILProcessor(); entry = method.Body.Instructions[0]
            block = [I.Create(O.Ldarg_0), I.Create(O.Ldarg_1), I.Create(O.Box, method.Parameters[0].ParameterType), I.Create(O.Ldarg_2), I.Create(O.Call, methods[name])]
            if guarded: block.extend([I.Create(O.Brtrue, entry), I.Create(O.Ret)])
            for ins in block: il.InsertBefore(entry, ins)
        native = next(i for i in details.Body.Instructions if str(getattr(i.Operand, 'FullName', '')) == str(_native_download(module)))
        handle = native.Previous.Previous.Operand.ReturnType
        details.Body.GetILProcessor().InsertBefore(native.Previous, I.Create(O.Box, handle))
        native.OpCode = O.Call; native.Operand = methods['DownloadIfNeeded']
        il = readfile.Body.GetILProcessor(); entry = readfile.Body.Instructions[0]; empty = I.Create(O.Pop)
        for ins in [I.Create(O.Ldarg_1), I.Create(O.Ldarg_2), I.Create(O.Call, methods['ReadCachedWorkshop']), I.Create(O.Castclass, cloud), I.Create(O.Dup), I.Create(O.Brfalse, empty), I.Create(O.Ret), empty]: il.InsertBefore(entry, ins)
        for method in _targets(module): method.Body.MaxStackSize = max(method.Body.MaxStackSize, 8)
    if map_recovery_enabled(module) != bool(enabled): raise RuntimeError('Map repair verification failed')
    return True
