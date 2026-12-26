"""Exercise the installed building grace reader, including previously unreachable directed keys."""
import argparse
from pathlib import Path


def verify(candidate, managed):
    import clr
    from System import Activator, Array, Boolean, Byte, Int32, Int64, Object, UInt32, UInt64
    from System.Reflection import Assembly, BindingFlags
    from System.Runtime.Serialization import FormatterServices

    Assembly.LoadFile(str(managed / "UnityEngine.dll"))
    game = Assembly.LoadFile(str(candidate))
    flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic

    def blank(name):
        return FormatterServices.GetUninitializedObject(game.GetType("CIM2WalkTiming+" + name, True))

    def field(obj, name):
        return obj.GetType().GetField(name, flags)

    def put(obj, name, value):
        field(obj, name).SetValue(obj, value)

    def dictionary(obj, name):
        value = Activator.CreateInstance(field(obj, name).FieldType)
        put(obj, name, value)
        return value

    old = blank("BuildingAccessAIndex")
    put(old, "Subjects", Int32(4))
    endpoints = dictionary(old, "endpoints")
    results = dictionary(old, "results")
    patch = blank("BuildingAccessAIndex+BuildingAPatch")
    delta = blank("WalkProofGraph+Delta")
    for name in ("nodeMap", "roadMap"):
        put(delta, name, Array[Int32]([]))
    put(delta, "added", Boolean(True))
    put(delta, "onlyAdditions", Boolean(True))
    put(patch, "delta", delta)
    put(patch, "old", old)
    put(patch, "dimension", Int32(2))
    put(patch, "dirty", Array[Byte]([1, 1]))
    points = []
    for index in range(2):
        point = blank("EndpointKey")
        put(point, "OffsetA", Int32(index))
        endpoints.Add(point, Int32(index))
        points.append(point)
    origin = 635081037008800000
    interval = 6000000000
    keys = []
    for index in range(2):
        key = blank("AccessKey")
        encoded = blank("BuildingAccessAIndex+Key")
        for name, value in (("From", index), ("To", 1-index)):
            put(key, name, points[value])
            put(encoded, name, Int32(value))
        for item in (key, encoded):
            put(item, "Seed", UInt64(17))
        entry = blank("BuildingAccessAIndex+Entry")
        put(entry, "VerifiedAt", Int64(origin))
        put(entry, "Footprint", Int32(index))
        put(entry, "Length", UInt32(1234))
        put(entry, "Unreachable", Boolean(index == 1))
        results.Add(encoded, entry)
        keys.append(key)

    def read(index, elapsed, subjects=4):
        args = Array[Object]([keys[index], Int32(subjects), Int64(origin + elapsed), Int32(-1), UInt32(0)])
        ok = patch.GetType().GetMethod("ReadGrace", flags).Invoke(patch, args)
        return bool(ok), int(args[3]), int(args[4])

    miss = False, 0, 0
    for elapsed in (0, interval // 2, interval - 1):
        assert read(0, elapsed) == (True, 1, 1234)
        assert read(1, elapsed) == (True, 4, 0)
    for elapsed in (-1, interval, interval + 1):
        assert read(0, elapsed) == read(1, elapsed) == miss
    assert read(0, 1, 5) == miss
    put(delta, "onlyAdditions", Boolean(False))
    assert read(0, 1) == miss
    put(delta, "onlyAdditions", Boolean(True))
    put(patch, "dirty", Array[Byte]([0, 1]))
    assert read(0, 1) == miss
    put(keys[1], "Seed", UInt64(18))
    assert read(1, 1) == miss
    timing = game.GetType("CIM2WalkTiming", True)
    diagnostics = BindingFlags.Static | BindingFlags.Public
    previous = timing.GetMethod("GetBuildingAccessADependencyDiagnostics", diagnostics).Invoke(None, None)
    users = timing.GetMethod("GetBuildingAccessAUserIndexDiagnostics", diagnostics).Invoke(None, None)
    assert len(previous) == 13
    assert len(users) == 4 and list(users)[1:] == [0, 0, 0]

    numeric = Activator.CreateInstance(game.GetType("CIM2WalkTiming+BuildingAccessAIndex+NumericUserIndex", True), True)
    user_type = game.GetType("CIM2WalkTiming+BuildingAccessAIndex+DirtyUser", True)
    methods = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
    def call(name, *args):
        return numeric.GetType().GetMethod(name, methods).Invoke(numeric, Array[Object](args))
    def register(od, building, station, leaving=False, kind=0):
        user = Activator.CreateInstance(user_type)
        for name, value in (("Building", UInt32(building)), ("Station", UInt32(station)),
                            ("From", Int32(-1)), ("To", Int32(-1)), ("Leaving", Boolean(leaving)), ("Kind", Byte(kind))):
            user_type.GetField(name, flags).SetValue(user, value)
        call("AddUser", Int32(od), user, Boolean(False))
    def result(name, *args):
        owner = numeric.GetType().GetMethod(name, methods)
        values = Activator.CreateInstance(owner.GetParameters()[len(args)].ParameterType)
        accepted = call(name, *args, values)
        return accepted, [(int(row.Building), int(row.Station), int(row.Kind), int(row.From), int(row.To))
                          for row in values]

    walk_key_type = numeric.GetType().GetMethod("AddOd", methods).GetParameters()[3].ParameterType
    walk_key = Activator.CreateInstance(walk_key_type)
    shared = call("AddOd", Int32(17), Int32(23), UInt64(13), walk_key)
    clean = call("AddOd", Int32(40), Int32(44), UInt64(18), walk_key)
    additional = call("AddOd", Int32(51), Int32(52), UInt64(21), walk_key)
    unproved = call("AddOd", Int32(30), Int32(31), UInt64(19), walk_key)
    register(shared, 1, 8)
    register(shared, 2, 9, True)
    register(shared, 2, 9, True)
    register(clean, 1, 9)
    register(additional, 6, 19)
    register(unproved, 3, 8)
    register(-1, 4, 9, kind=2)
    register(-1, 5, 9, kind=3)
    call("Prove", Int32(shared), Int32(5), Int32(17), Int32(23))
    call("Prove", Int32(additional), Int32(5), Int32(51), Int32(52))
    call("Prove", Int32(clean), Int32(6), Int32(40), Int32(44))
    dirty = Activator.CreateInstance(numeric.GetType().GetMethod("CopyDirty", methods).GetParameters()[0].ParameterType)
    dirty.Add(Int32(5))
    accepted, rows = result("CopyDirty", dirty, Boolean(True), Boolean(True))
    assert accepted and sorted(rows) == [(1,8,0,17,23), (2,9,0,17,23), (3,8,1,30,31),
                                         (4,9,2,-1,-1), (5,9,3,-1,-1), (6,19,0,51,52)]
    assert result("CopyBuilding", UInt32(1)) == (True, [(1,8,0,17,23), (1,9,0,40,44)])
    accepted, rows = result("CopyDirty", dirty, Boolean(False), Boolean(False))
    assert accepted and sorted(rows) == [(1,8,0,17,23), (2,9,0,17,23), (6,19,0,51,52)]
    assert not call("Reserve", Int64(Int64.MaxValue))
    assert result("CopyDirty", dirty, Boolean(True), Boolean(True)) == (False, [])
    assert result("CopyBuilding", UInt32(1)) == (False, [])
    # Exercise the installed pure-numeric retention code for three successive
    # publications. Sparse old IDs simulate removed keys after a settled edit.
    import clr
    from System import Type
    from System.Reflection.Emit import DynamicMethod, OpCodes

    def new_index(initialize):
        obj = blank("BuildingAccessAIndex")
        for name in ("users", "userKeys", "results", "footprints", "byFootprintHash"):
            dictionary(obj, name)
        if initialize:
            put(obj, "limit", Int64(1024 * 1024))
            for name in ("bySearch", "byGeometry"):
                put(obj, name, Array.CreateInstance(field(obj, name).FieldType.GetElementType(), 0))
        return obj

    source = new_index(False)
    ledger = field(source, "users").GetValue(source)
    copy = ledger.GetType().GetMethod("CopyRetained", flags)
    signature = copy.GetParameters()
    old_distances = Activator.CreateInstance(signature[3].ParameterType)
    old_results = field(source, "results").GetValue(source)
    footprint = blank("WalkRoadFootprint")
    for name in ("Search", "Geometry"):
        put(footprint, name, Array[Int32]([]))
    put(footprint, "EstimatedBytes", Int32(64))
    put(footprint, "Hash", Int32(1))
    proof_rows = Array.CreateInstance(footprint.GetType(), 1)
    proof_rows.SetValue(footprint, 0)

    for building, a, b, length, unreachable in ((11, 67, 13, 37, False), (22, 13, 67, 0, True),
                                                 (33, 19, 81, 104, False), (44, 14, 26, 80, False),
                                                 (55, 66, 67, 69, False)):
        walk_key = blank("BuildingRoadKey")
        proof_key = blank("BuildingAccessAIndex+Key")
        entry = blank("BuildingAccessAIndex+Entry")
        for key, x, y in ((walk_key, a, b), (proof_key, a+300, b+300)):
            put(key, "From", Int32(x))
            put(key, "To", Int32(y))
            put(key, "Seed", UInt64(9))
        put(entry, "Length", UInt32(length))
        put(entry, "Unreachable", Boolean(unreachable))
        old_results.Add(proof_key, entry)
        old_distances.Add(walk_key, UInt32(UInt32.MaxValue if unreachable else length*2))
        od = ledger.GetType().GetMethod("AddOd", flags).Invoke(ledger, Array[Object]([
            Int32(a+100), Int32(b+100), UInt64(9), walk_key]))
        user = Activator.CreateInstance(user_type)
        put(user, "Building", UInt32(building))
        put(user, "Station", UInt32(91))
        put(user, "Leaving", Boolean(unreachable))
        ledger.GetType().GetMethod("AddUser", flags).Invoke(ledger, Array[Object]([
            Int32(od), user, Boolean(False)]))
        ledger.GetType().GetMethod("Prove", flags).Invoke(ledger, Array[Object]([
            Int32(od), Int32(0), Int32(a+300), Int32(b+300)]))

    proceed = DynamicMethod("ContinueNumericCopy", clr.GetClrType(Boolean), Array[Type]([]))
    il = proceed.GetILGenerator()
    il.Emit(OpCodes.Ldc_I4_1)
    il.Emit(OpCodes.Ret)
    callback = proceed.CreateDelegate(signature[8].ParameterType)
    expected = [37*2, int(UInt32.MaxValue), 104*2, 80*2, 69*2]
    for remove, removed_value in ((11, 37*2), (33, 104*2), (44, 80*2)):
        target = new_index(True)
        dirty_buildings = Activator.CreateInstance(signature[4].ParameterType)
        dirty_buildings.Add(UInt32(remove), Byte(0))
        next_distances = Activator.CreateInstance(signature[5].ParameterType)
        ids = Activator.CreateInstance(signature[6].ParameterType)
        totals = Array[Int64]([0, 0, 0, 0, 0, 0])
        assert copy.Invoke(ledger, Array[Object]([
            target, old_results, proof_rows, old_distances, dirty_buildings, next_distances, ids, totals, callback]))
        expected.remove(removed_value)
        assert sorted(int(value) for value in next_distances.Values) == sorted(expected)
        keys = list(next_distances.Keys)
        live_ids = {int(getattr(key, end)) for key in keys for end in ("From", "To")}
        walk_ids = field(ids, "Walk").GetValue(ids)
        count = int(walk_ids.GetType().GetMethod("get_Count", flags).Invoke(walk_ids, None))
        assert live_ids == set(range(count))
        assert int(totals[4]) == 1 and int(totals[5]) == len(expected)-1
        assert int(totals[1]) == 1 and int(totals[0]) == len(expected)-1
        old_distances = next_distances
        old_results = field(target, "results").GetValue(target)
        ledger = field(target, "users").GetValue(target)
    print("Three successive numeric access copies retain dense directed results and remove stale IDs.")
    print("Building dirty user keys, shared footprints, proofless records and memory fallback passed.")
    print("Building grace checks passed for both directions, old no-path, time, seed, subject and road changes.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("managed", type=Path)
    args = parser.parse_args()
    verify(args.candidate.resolve(), args.managed.resolve())
