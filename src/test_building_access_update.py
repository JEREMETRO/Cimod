"""Test B epoch/expiry decisions on a committed candidate without launching Unity."""

import argparse
from pathlib import Path


def check(assembly_path, managed):
    import clr
    from System import Activator, AppDomain, Array, DateTime, Environment, Int32, Int64, Object, UInt32, UInt64
    from System.Reflection import Assembly, AssemblyName, BindingFlags
    from System.Runtime.Serialization import FormatterServices

    def resolve(sender, args):
        dependency = managed / (str(AssemblyName(args.Name).Name) + '.dll')
        return Assembly.LoadFrom(str(dependency)) if dependency.is_file() else None

    AppDomain.CurrentDomain.AssemblyResolve += resolve
    try:
        Environment.SetEnvironmentVariable('CIM2_WALK_ACCESS_UPDATE', 'B')
        Environment.SetEnvironmentVariable('CIM2_WALK_FORCE_FULL', None)
        assembly = Assembly.LoadFrom(str(assembly_path))
        helper = assembly.GetType('CIM2WalkTiming', True)
        mode = BindingFlags.Static | BindingFlags.NonPublic
        method = helper.GetMethod('NativeAccessValidationIsFresh', mode)
        ten = 10 * 60 * 10_000_000
        changed = 4 * ten

        def fresh(kind, edit, validation, now, review=ten):
            return bool(method.Invoke(None, Array[Object]([
                Int32(kind), Int64(edit), Int64(validation), Int64(now), Int64(review)])))

        assert fresh(1, -1, 0, 100 * ten)
        assert not fresh(1, changed, changed - 1, changed)
        assert not fresh(1, changed, changed - 1, changed + 100 * ten)
        assert fresh(1, changed, changed + 1, changed + 10 * ten)
        assert fresh(1, changed, changed, changed + ten - 1, 3 * ten)
        assert not fresh(1, changed, changed, changed + ten, 3 * ten)
        assert not fresh(2, -1, 1, 1 + ten)
        assert fresh(2, -1, 1, ten)
        assert not fresh(2, -1, 100, 99)
        assert not fresh(2, -1, -1, 0)

        flags = mode | BindingFlags.Public | BindingFlags.Instance
        prepare_type = helper.GetNestedType('Preparation', flags)
        entry_type = helper.GetNestedType('Measurement', flags)
        cache_type = helper.GetNestedType('NativeAccessVersionCache', flags)
        key_type = helper.GetNestedType('AccessKey', flags)
        endpoint_type = helper.GetNestedType('EndpointKey', flags)
        game_type = assembly.GetType('GameState', True)
        world = FormatterServices.GetUninitializedObject(game_type)
        epoch = helper.GetMethod('Epoch', flags)
        current = helper.GetField('current', flags)

        def put(owner, obj, field, value):
            owner.GetField(field, flags).SetValue(obj, value)

        def prep():
            result = Activator.CreateInstance(prepare_type, True)
            put(prepare_type, result, 'State', world)
            put(prepare_type, result, 'Epoch', Int32(epoch.Invoke(None, None)))
            put(prepare_type, result, 'Status', Int32(1))
            current.SetValue(None, result)
            return result

        def cache(p):
            return cache_type.GetConstructors(flags)[0].Invoke(Array[Object]([p]))

        old = prep()
        old_cache = cache(old)
        key = Activator.CreateInstance(key_type)
        endpoint = Activator.CreateInstance(endpoint_type)
        put(endpoint_type, endpoint, 'X', Int32(7))
        put(key_type, key, 'From', endpoint)
        put(key_type, key, 'Seed', UInt64(1337))
        entry = Activator.CreateInstance(entry_type, True)
        put(entry_type, entry, 'Key', key)
        put(entry_type, entry, 'Status', Int32(4))
        put(game_type, world, 'm_simulationTime', DateTime(changed))
        from System import Boolean
        cache_type.GetMethod('Save', flags).Invoke(old_cache, Array[Object]([entry, Boolean(True)]))
        initial = Array[Object]([key, Int32(0), UInt32(0)])
        assert cache_type.GetMethod('TryRead', flags).Invoke(old_cache, initial) and initial[1] == 4
        helper.GetMethod('InvalidateWalkRoads', flags).Invoke(None, None)
        helper.GetMethod('RememberNativeAccessVersionChange', flags).Invoke(None, Array[Object]([old]))
        second = prep()
        new_cache = cache(second)
        assert not cache_type.GetMethod('TryRead', flags).Invoke(old_cache, initial)
        assert not cache_type.GetMethod('TryRead', flags).Invoke(new_cache, initial)
        put(entry_type, entry, 'Status', Int32(1))
        put(entry_type, entry, 'Length', UInt32(188))
        cache_type.GetMethod('Save', flags).Invoke(new_cache, Array[Object]([entry, Boolean(True)]))
        assert cache_type.GetMethod('TryRead', flags).Invoke(new_cache, initial) and initial[1] == 1 and initial[2] == 188
        # A second edit while the simulation clock is still paused must retire
        # even a result validated at exactly this same game tick.
        helper.GetMethod('InvalidateWalkRoads', flags).Invoke(None, None)
        helper.GetMethod('RememberNativeAccessVersionChange', flags).Invoke(None, Array[Object]([second]))
        third = prep()
        third_cache = cache(third)
        assert not cache_type.GetMethod('TryRead', flags).Invoke(new_cache, initial)
        assert not cache_type.GetMethod('TryRead', flags).Invoke(third_cache, initial)
        diagnostic = helper.GetMethod('GetBuildingAccessUpdateDiagnostics', flags).Invoke(None, None)
        assert diagnostic[2] == 2

        # The edit alone must not acquire a ticket for this exact key.
        store_type = helper.GetNestedType('AccessStore', flags)
        store = store_type.GetConstructors(flags)[0].Invoke(Array[Object]([third]))
        native_end = helper.GetNestedType('NativeLayerWalkDriver', flags).GetNestedType('End', flags)
        start, stop = (Activator.CreateInstance(native_end, True) for _ in range(2))
        args = Array[Object]([key, start, stop, UInt64(1337), Boolean(False)])
        acquire = store_type.GetMethod('Acquire', flags)
        assert diagnostic[9] == 0
        first, second_lookup = acquire.Invoke(store, args), acquire.Invoke(store, args)
        assert Object.ReferenceEquals(first, second_lookup)
        assert entry_type.GetField('Status').GetValue(first) == 0
        assert entry_type.GetField('Ticket').GetValue(first) is not None
        after = helper.GetMethod('GetBuildingAccessUpdateDiagnostics', flags).Invoke(None, None)
        assert after[9] == 1 and after[10] == 1
    finally:
        AppDomain.CurrentDomain.AssemblyResolve -= resolve


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('assembly', type=Path)
    parser.add_argument('managed', type=Path)
    args = parser.parse_args()
    check(args.assembly.resolve(), args.managed.resolve())
    print('Building access strategy B and TTL boundary checks passed')
