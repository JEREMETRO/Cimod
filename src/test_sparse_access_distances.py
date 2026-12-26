"""Check the sparse cache in a prebuilt game DLL and optionally migrate a prior DLL."""

import argparse
from pathlib import Path


def check_cache(candidate, managed):
    import clr
    from System import Activator, AppDomain, Array, Boolean, Int32, Object, UInt32, UInt64
    from System.Reflection import Assembly, AssemblyName, BindingFlags

    def resolve(sender, args):
        dependency = managed / (str(AssemblyName(args.Name).Name) + '.dll')
        return Assembly.LoadFrom(str(dependency)) if dependency.is_file() else None

    AppDomain.CurrentDomain.AssemblyResolve += resolve
    try:
        assembly = Assembly.LoadFrom(str(candidate))
        helper = assembly.GetType('CIM2WalkTiming', True)
        flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
        cache_type = helper.GetNestedType('SparseAccessDistances', flags)
        endpoint_type = helper.GetNestedType('EndpointKey', flags)
        key_type = helper.GetNestedType('AccessKey', flags)
        find, save, bucket = (cache_type.GetMethod(name, flags) for name in ('Find', 'Save', 'Bucket'))
        cache = Activator.CreateInstance(cache_type, True)

        def key(door=1, seed=1337, lane=2, offset=13, reverse=False):
            origin = Activator.CreateInstance(endpoint_type)
            for name, value in (('HasDoor', Boolean(True)), ('X', Int32(door)),
                                ('LaneA', Int32(lane)), ('OffsetB', Int32(offset))):
                endpoint_type.GetField(name).SetValue(origin, value)
            stop = Activator.CreateInstance(endpoint_type)
            result = Activator.CreateInstance(key_type)
            key_type.GetField('From').SetValue(result, stop if reverse else origin)
            key_type.GetField('To').SetValue(result, origin if reverse else stop)
            key_type.GetField('Seed').SetValue(result, UInt64(seed))
            return result

        def get(result):
            args = Array[Object]([result, Int32(0), UInt32(0)])
            return (int(args[1]), int(args[2])) if find.Invoke(cache, args) else None

        def put(result, status, distance):
            return bool(save.Invoke(cache, Array[Object]([result, Int32(status), UInt32(distance)])))

        sample = key()
        assert get(sample) is None
        assert not put(sample, 1, 2942)
        assert get(key()) == (1, 2942)
        for other in (key(door=2), key(seed=1338), key(lane=1), key(offset=14), key(reverse=True)):
            assert get(other) is None
        assert not put(key(reverse=True), 4, 0)
        assert get(key(reverse=True)) == (4, 0)
        assert get(sample) == (1, 2942)

        # Five distinct keys in one bucket exercise real replacement and hit promotion.
        cache = Activator.CreateInstance(cache_type, True)
        groups = {}
        for seed in range(4 * 65536 + 1):
            result = key(seed=seed)
            index = int(bucket.Invoke(None, Array[Object]([result])))
            group = groups.setdefault(index, [])
            group.append(result)
            if len(group) == 5:
                break
        assert len(group) == 5
        for index, result in enumerate(group[:4]):
            assert not put(result, 1, index)
        assert get(group[0]) == (1, 0)
        assert put(group[4], 4, 0)
        assert get(group[0]) == (1, 0)
        assert get(group[1]) is None
        assert cache_type.GetField('Count').GetValue(cache) == 4
        assert cache_type.GetField('Bytes').GetValue(cache) < 20 * 1024

        # The exact older mode remains available in an unoptimized DLL and in multiplayer.
        gate = helper.GetMethod('CanOptimizeWalkOnline', flags)
        optimizer = assembly.GetType('CIM2SimulationParallel', False)
        if optimizer is None:
            assert not gate.Invoke(None, None)
        else:
            mode = assembly.GetType('SessionData', True).GetField('m_multiPlayer', flags)
            saved = mode.GetValue(None)
            try:
                mode.SetValue(None, Boolean(False))
                assert gate.Invoke(None, None)
                mode.SetValue(None, Boolean(True))
                assert not gate.Invoke(None, None)
            finally:
                mode.SetValue(None, saved)
    finally:
        AppDomain.CurrentDomain.AssemblyResolve -= resolve


def check_migration(previous):
    import clr

    root = Path(__file__).resolve().parents[1]
    clr.AddReference(str(root / 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll'))
    from Mono.Cecil import AssemblyDefinition
    from Mono.Cecil.Cil import Instruction, OpCodes
    from arrival_patch import routing_runtime_version
    from transit_install import ensure_routing_runtime
    from walk_timing_blob import HELPER_SHA256
    from walk_timing_patch import ACCESS_ADAPTIVE_SHA256, validate_walk_timing, walk_contract

    assembly = AssemblyDefinition.ReadAssembly(str(previous))
    try:
        module = assembly.MainModule
        old = module.GetType('CIM2WalkTiming')
        assert walk_contract(old) == ACCESS_ADAPTIVE_SHA256
        assert HELPER_SHA256 != ACCESS_ADAPTIVE_SHA256, 'build the new committed template first'
        assert routing_runtime_version(module) == 'access-v4-cohort'
        body = next(method.Body for method in old.Methods if method.Name == 'RoutingWalkTimingVersion')
        changed = Instruction.Create(OpCodes.Nop)
        body.Instructions.Add(changed)
        try:
            validate_walk_timing(module)
        except RuntimeError:
            pass
        else:
            raise AssertionError('an unknown helper was accepted')
        finally:
            body.Instructions.Remove(changed)
        assert ensure_routing_runtime(module, True)
        assert walk_contract(module.GetType('CIM2WalkTiming')) == HELPER_SHA256
        assert routing_runtime_version(module) == 'current'
        assert not ensure_routing_runtime(module, True)
    finally:
        assembly.Dispose()


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('candidate', type=Path)
    parser.add_argument('managed', type=Path)
    parser.add_argument('--previous', type=Path)
    args = parser.parse_args()
    check_cache(args.candidate.resolve(), args.managed.resolve())
    if args.previous is not None:
        check_migration(args.previous.resolve())
    print('Sparse access distance checks passed')
