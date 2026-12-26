"""Validate full-table key identity and original door selection on a built DLL."""

import argparse
from pathlib import Path


def verify(candidate, managed):
    import clr
    from System import Activator, AppDomain, Array, Boolean, Int32, Int64, Object, UInt32, UInt64
    from System.Reflection import Assembly, AssemblyName, BindingFlags
    from System.Runtime.Serialization import FormatterServices

    def resolve(sender, args):
        path = managed / (str(AssemblyName(args.Name).Name) + '.dll')
        return Assembly.LoadFrom(str(path)) if path.is_file() else None

    AppDomain.CurrentDomain.AssemblyResolve += resolve
    try:
        game = Assembly.LoadFrom(str(candidate))
        flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
        helper = game.GetType('CIM2WalkTiming', True)
        key_type = helper.GetNestedType('BuildingRoadKey', flags)
        key_ctor = key_type.GetConstructors(flags)[0]

        def key(start, end, seed):
            return key_ctor.Invoke(Array[Object]([Int32(start), Int32(end), UInt64(seed)]))

        equal = next(m for m in key_type.GetMethods(flags) if m.Name == 'Equals' and
                     m.GetParameters()[0].ParameterType == key_type)
        first = key(1, 2, 1337)
        assert equal.Invoke(first, Array[Object]([key(1, 2, 1337)]))
        assert not equal.Invoke(first, Array[Object]([key(2, 1, 1337)]))
        assert not equal.Invoke(first, Array[Object]([key(1, 2, 1338)]))

        prepare = helper.GetNestedType('Preparation', flags)
        preparation = Activator.CreateInstance(prepare, True)
        state = FormatterServices.GetUninitializedObject(game.GetType('GameState', True))
        prepare.GetField('State', flags).SetValue(preparation, state)
        job_type = helper.GetNestedType('BuildingWalkJob', flags)
        job = job_type.GetConstructors(flags)[0].Invoke(Array[Object]([preparation]))
        witnesses = job_type.GetMethod('Witnesses', flags)
        fixed = game.GetType('FixedMath', True)
        seed_method = next(m for m in fixed.GetMethods(flags) if m.Name == 'CalculateSeed' and
                           len(m.GetParameters()) == 1 and
                           m.GetParameters()[0].ParameterType.FullName == 'System.Int32')
        random_method = next(m for m in fixed.GetMethods(flags) if m.Name == 'Random' and
                             len(m.GetParameters()) == 2 and
                             m.GetParameters()[1].ParameterType.FullName == 'System.UInt32')
        for number in (1, 2, 3, 4, 5, 17):
            result = witnesses.Invoke(job, Array[Object]([Int32(number)]))
            assert len(result) == number and all(citizen >= 0 for citizen in result)
            for index, citizen in enumerate(result):
                seed = seed_method.Invoke(None, Array[Object]([Int32(citizen)]))
                params = Array[Object]([UInt64(seed), UInt32(number)])
                assert index == random_method.Invoke(None, params)

        receipt_type = helper.GetNestedType('DemandStageEgress', flags)
        receipt = Activator.CreateInstance(receipt_type, True)
        building_type = game.GetType('BuildingData', True)
        destination = FormatterServices.GetUninitializedObject(building_type)
        distinct = FormatterServices.GetUninitializedObject(building_type)
        prefab_type = game.GetType('BuildingObject', True)
        prefab = FormatterServices.GetUninitializedObject(prefab_type)
        building_id = building_type.GetField('m_objectID', flags)
        building_prefab = building_type.GetField('m_prefabObject', flags)
        for building in (destination, distinct):
            building_id.SetValue(building, UInt32(21))
            building_prefab.SetValue(building, prefab)

        stop_type = game.GetType('StopData', True)
        first_stop = FormatterServices.GetUninitializedObject(stop_type)
        other_stop = FormatterServices.GetUninitializedObject(stop_type)
        measure_type = helper.GetNestedType('Measurement', flags)
        measurement = Activator.CreateInstance(measure_type, True)
        access_key_type = helper.GetNestedType('AccessKey', flags)
        access_key = Activator.CreateInstance(access_key_type)
        door_type = helper.GetNestedType('EndpointKey', flags)
        door = Activator.CreateInstance(door_type)
        door_type.GetField('HasDoor', flags).SetValue(door, Boolean(True))
        access_key_type.GetField('Seed', flags).SetValue(access_key, UInt64(1337))
        access_key_type.GetField('To', flags).SetValue(access_key, door)
        measure_type.GetField('Key', flags).SetValue(measurement, access_key)
        measure_type.GetField('Status', flags).SetValue(measurement, Int32(1))
        measure_type.GetField('Length', flags).SetValue(measurement, UInt32(321))

        remember_method = receipt_type.GetMethod('Remember', flags)
        read_method = receipt_type.GetMethod('Read', flags)
        def remember(citizen):
            remember_method.Invoke(receipt, Array[Object]([destination, Int32(citizen), first_stop, measurement]))
        def read(building, citizen, stop):
            args = Array[Object]([preparation, building, Int32(citizen), stop, Int64(-1)])
            return read_method.Invoke(receipt, args), int(args[4])

        remember(71)
        assert read(destination, 71, first_stop) == (1, 321)
        assert read(destination, 72, first_stop) == (-1, -1)
        assert read(destination, 71, other_stop) == (-1, -1)
        assert read(distinct, 71, first_stop) == (-1, -1)
        building_prefab.SetValue(destination, FormatterServices.GetUninitializedObject(prefab_type))
        assert read(destination, 71, first_stop) == (-1, -1)
        building_prefab.SetValue(destination, prefab)
        building_id.SetValue(destination, UInt32(22))
        assert read(destination, 71, first_stop) == (-1, -1)
        building_id.SetValue(destination, UInt32(21))
        angle = building_type.GetField('m_angle', flags)
        angle.SetValue(destination, Int32(1))
        assert read(destination, 71, first_stop) == (-1, -1)
        angle.SetValue(destination, Int32(0))

        # The 129th distinct passenger replaces an older receipt. An actual
        # refresh renews insertion order, while a Stage read leaves it alone.
        for citizen in range(1000, 1127):
            remember(citizen)
        remember(71)
        assert read(destination, 1000, first_stop) == (1, 321)
        remember(1127)
        assert read(destination, 1000, first_stop) == (-1, -1)
        assert read(destination, 1127, first_stop) == read(destination, 71, first_stop) == (1, 321)

        stage_grace = measure_type.GetField('StageGrace', flags)
        stage_grace.SetValue(measurement, Boolean(True))
        remember(1130)
        assert read(destination, 1130, first_stop) == (0, -1)
        stage_grace.SetValue(measurement, Boolean(False))
        status = measure_type.GetField('Status', flags)
        status.SetValue(measurement, Int32(4))
        remember(1130)
        assert read(destination, 1130, first_stop) == (4, -1)
        status.SetValue(measurement, Int32(1))

        door_type.GetField('Y', flags).SetValue(door, Int32(1))
        access_key_type.GetField('To', flags).SetValue(access_key, door)
        measure_type.GetField('Key', flags).SetValue(measurement, access_key)
        remember(71)
        assert read(destination, 71, first_stop) == (3, -1)

        items = receipt_type.GetField('rows', flags).GetValue(receipt)
        assert items.Count == 1
        receipt_type.GetMethod('Drop', flags).Invoke(receipt, Array[Object]([destination]))
        assert items.Count == 0
        assert read(destination, 1127, first_stop) == (-1, -1)

        # Invalid search seeds and full-table generations are rejected before
        # any read-only Stage receipt is allocated.
        pose_type = helper.GetNestedType('BuildingPose', flags)
        pose = Activator.CreateInstance(pose_type)
        remember_stage = helper.GetMethod('RememberDemandStageEgress', flags)
        receipt_field = prepare.GetField('StageEgress', flags)
        demand_only = prepare.GetField('RuntimeRoadDemandOnly', flags)
        for is_demand, seed in ((False, 1337), (True, 1338)):
            demand_only.SetValue(preparation, Boolean(is_demand))
            remember_stage.Invoke(None, Array[Object]([
                preparation, destination, Int32(71), UInt64(seed), pose, prefab,
                Int32(0), first_stop, measurement]))
            assert receipt_field.GetValue(preparation) is None
    finally:
        AppDomain.CurrentDomain.AssemblyResolve -= resolve


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('candidate', type=Path)
    parser.add_argument('managed', type=Path)
    args = parser.parse_args()
    verify(args.candidate.resolve(), args.managed.resolve())
    print('Building walk table checks passed')
