"""Execute production cache/lifecycle code in CLR, then verify installed hooks."""
from pathlib import Path
import hashlib, os, subprocess, uuid

ROOT = Path(__file__).resolve().parents[1]
assert (ROOT / 'src/runtime/MapRecovery.cs').exists(), 'missing exact-identity map recovery runtime'
out = ROOT / 'jobs/test_workspace/map-recovery'; out.mkdir(parents=True, exist_ok=True)
csc = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework/v4.0.30319/csc.exe'
exe = out / ('MapRecoveryTests-' + uuid.uuid4().hex + '.exe')
subprocess.run([str(csc), '/nologo', '/target:exe', '/optimize+', f'/out:{exe}',
                str(ROOT / 'src/runtime/MapRecovery.cs'), str(ROOT / 'src/runtime/WorkshopMapCache.cs'), str(ROOT / 'src/test_map_recovery_runtime.cs')], check=True)
subprocess.run([str(exe), str(out)], check=True, timeout=120)

import clr
clr.AddReference(str(ROOT / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
from Mono.Cecil import AssemblyDefinition
from map_recovery_patch import configure_map_recovery, map_recovery_enabled
from map_recovery_patch import _fingerprint
from map_recovery_blob import SOURCE_SHA256
assert SOURCE_SHA256 == {name: hashlib.sha256((ROOT / 'src/runtime' / name).read_bytes()).hexdigest()
                         for name in ('MapRecovery.cs', 'WorkshopMapCache.cs')}, 'stale deployed map runtime blob'
a = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
try:
    before = {str(m.FullName): _fingerprint(m) for t in a.MainModule.Types for m in t.Methods if m.HasBody}
    assert not map_recovery_enabled(a.MainModule)
    assert configure_map_recovery(a.MainModule, True)
    assert map_recovery_enabled(a.MainModule)
    assert not configure_map_recovery(a.MainModule, True)
    target = out / ('patched-' + uuid.uuid4().hex + '.dll'); a.Write(str(target))
    b = AssemblyDefinition.ReadAssembly(str(target))
    try:
        assert map_recovery_enabled(b.MainModule)
        assert configure_map_recovery(b.MainModule, False)
        assert not map_recovery_enabled(b.MainModule)
        assert before == {str(m.FullName): _fingerprint(m) for t in b.MainModule.Types for m in t.Methods if m.HasBody}
    finally:
        b.Dispose()
    owner = next(t for t in a.MainModule.Types if str(t.Name) == 'CIM2MapRecoveryV1')
    method = next(m for m in owner.Methods if str(m.Name) == 'Fallback')
    from Mono.Cecil.Cil import OpCodes
    method.Body.Instructions[0].OpCode = OpCodes.Nop
    method.Body.Instructions[0].Operand = None
    try:
        configure_map_recovery(a.MainModule, False)
    except RuntimeError:
        pass
    else:
        raise AssertionError('corrupt map runtime accepted')
finally:
    a.Dispose()
print('map hooks, roundtrip, exact reversal, unrelated preservation and corruption rejection passed')

# The exact runtime shipped at f684 remains readable and can be migrated in
# place, including when another independent component is already installed.
import map_recovery_patch as map_patch
from map_recovery_blob import LEGACY_BLOBS
from unittest.mock import patch
from autosave_patch import configure_autosave, read_autosave
legacy = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
try:
    module = legacy.MainModule
    settings = dict(quicksave_enabled=True, interval_minutes=7, daily_enabled=True,
                    city_name='Existing City', daily_directory='D:/Existing/Daily')
    configure_autosave(module, settings)
    unrelated = {str(m.FullName): _fingerprint(m) for t in module.Types for m in t.Methods if m.HasBody}
    with patch.object(map_patch, 'BLOB', LEGACY_BLOBS['f68472d']):
        assert configure_map_recovery(module, True)
    assert map_recovery_enabled(module), 'exact legacy runtime no longer inspectable'
    assert map_patch.map_recovery_needs_upgrade(module), 'legacy runtime not identified for migration'
    assert configure_map_recovery(module, True), 'enabled legacy runtime was not upgraded'
    assert not map_patch.map_recovery_needs_upgrade(module)
    assert not configure_map_recovery(module, True), 'current runtime was rewritten unnecessarily'
    assert read_autosave(module) == settings, 'map migration changed autosave configuration'
    assert configure_map_recovery(module, False)
    assert not map_patch.map_recovery_needs_upgrade(module)
    assert unrelated == {str(m.FullName): _fingerprint(m) for t in module.Types for m in t.Methods if m.HasBody}
    with patch.object(map_patch, 'BLOB', LEGACY_BLOBS['f68472d']):
        assert configure_map_recovery(module, True)
    owner = next(t for t in module.Types if str(t.Name) == 'CIM2MapRecoveryV1')
    broken = next(m for m in owner.Methods if str(m.Name) == 'Fallback')
    broken.Body.Instructions[0].OpCode = OpCodes.Nop
    broken.Body.Instructions[0].Operand = None
    for enabled in (True, False):
        try:
            configure_map_recovery(module, enabled)
        except RuntimeError:
            pass
        else:
            raise AssertionError('unknown legacy map runtime accepted')
    try:
        map_patch.map_recovery_needs_upgrade(module)
    except RuntimeError:
        pass
    else:
        raise AssertionError('unknown legacy runtime reported a migration state')
finally:
    legacy.Dispose()
print('exact f684 migration, independent settings preservation and unknown legacy rejection passed')

# Calling-signature bits live outside the method attribute/IL fingerprint.
# Reject corrupted signatures before any inspection state or mutation is accepted.
from Mono.Cecil import GenericParameter, MethodCallingConvention

def call_shape(method):
    return (bool(method.HasThis), bool(method.ExplicitThis), str(method.CallingConvention), method.GenericParameters.Count)

def map_state(module):
    targets = tuple((call_shape(m), map_patch._metadata(m), _fingerprint(m)) for m in map_patch._targets(module))
    owners = tuple((t.GenericParameters.Count, tuple((str(m.Name), call_shape(m), map_patch._metadata(m), _fingerprint(m)) for m in t.Methods))
                   for t in module.Types if str(t.Name) == map_patch.RUNTIME)
    return module.Types.Count, module.AssemblyReferences.Count, targets, owners

signatures = 0
for kind in ('original', 'current', 'f684'):
    fixture = out / ('signature-' + kind + '-' + uuid.uuid4().hex + '.dll')
    good = AssemblyDefinition.ReadAssembly(str(ROOT / 'data/test_Assembly-CSharp.dll'))
    try:
        if kind == 'current':
            configure_map_recovery(good.MainModule, True)
        elif kind == 'f684':
            with patch.object(map_patch, 'BLOB', LEGACY_BLOBS['f68472d']):
                configure_map_recovery(good.MainModule, True)
        good.Write(str(fixture))
    finally:
        good.Dispose()
    mutations = [('native-has-this', index) for index in range(7)]
    if kind != 'original':
        mutations += [(name, None) for name in ('helper-has-this', 'helper-explicit-this', 'helper-calling-convention', 'helper-generic')]
    original_bytes = fixture.read_bytes()
    for mutation, index in mutations:
        for operation in ('inspect', 'upgrade', 'enable', 'disable'):
            bad = AssemblyDefinition.ReadAssembly(str(fixture))
            try:
                module = bad.MainModule
                if mutation == 'native-has-this':
                    map_patch._targets(module)[index].HasThis = False
                else:
                    owner = next(t for t in module.Types if str(t.Name) == map_patch.RUNTIME)
                    method = next(m for m in owner.Methods if str(m.Name) == ('.cctor' if mutation == 'helper-generic' else 'Reset'))
                    if mutation == 'helper-has-this': method.HasThis = True
                    elif mutation == 'helper-explicit-this': method.ExplicitThis = True
                    elif mutation == 'helper-calling-convention': method.CallingConvention = MethodCallingConvention.VarArg
                    elif mutation == 'helper-generic': method.GenericParameters.Add(GenericParameter('Unknown', method))
                before = map_state(module)
                try:
                    if operation == 'inspect': map_recovery_enabled(module)
                    elif operation == 'upgrade': map_patch.map_recovery_needs_upgrade(module)
                    else: configure_map_recovery(module, operation == 'enable')
                except RuntimeError:
                    pass
                else:
                    raise AssertionError('corrupt map calling signature accepted: ' + '/'.join((kind, mutation, operation)))
                assert map_state(module) == before, 'rejected signature mutated the module'
                signatures += 1
            finally:
                bad.Dispose()
    assert fixture.read_bytes() == original_bytes, 'signature checks wrote the input DLL'
print('map calling-signature corruption rejected without mutation: ' + str(signatures) + ' operations')
