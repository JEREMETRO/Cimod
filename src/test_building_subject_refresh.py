"""Check proactive subject admission and exact-key reuse on a frozen game DLL."""
import argparse
from pathlib import Path


def verify(candidate, managed):
    import clr
    from System import Activator, Array, Boolean, Int32, Object, UInt32, UInt64
    from System.Reflection import Assembly, BindingFlags
    from System.Runtime.Serialization import FormatterServices

    Assembly.LoadFile(str(managed / "UnityEngine.dll"))
    game = Assembly.LoadFile(str(candidate))
    instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
    static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
    nested = BindingFlags.Public | BindingFlags.NonPublic
    helper = game.GetType("CIM2WalkTiming", True)
    preparation = helper.GetNestedType("Preparation", nested)
    job_type = helper.GetNestedType("BuildingWalkJob", nested)
    driver_type = helper.GetNestedType("NativeLayerWalkDriver", nested)
    endpoint = driver_type.GetNestedType("End", nested)
    road_key = helper.GetNestedType("BuildingRoadKey", nested)
    endpoint_key = helper.GetNestedType("EndpointKey", nested)
    access_key = helper.GetNestedType("AccessKey", nested)

    def blank(name):
        return FormatterServices.GetUninitializedObject(game.GetType(name, True))

    def put(obj, name, value):
        owner = obj.GetType()
        while owner is not None:
            field = owner.GetField(name, instance)
            if field is not None:
                field.SetValue(obj, value)
                return
            owner = owner.BaseType
        raise AssertionError(name)

    def call(name, *values, owner=helper, target=None):
        arguments = Array[Object](values)
        method = owner.GetMethod(name, static if target is None else instance)
        return method.Invoke(target, arguments), arguments

    def prep(state, subject, roads=4, road_edited=False, transport_fence=False,
             road_fence=False, road_class=0):
        item = Activator.CreateInstance(preparation, True)
        for name, value in (
            ("State", state), ("RuntimeSubjectEdited", Int32(subject)),
            ("RoadEditRevision", Int32(roads)), ("RuntimeTransportFencePassed", Boolean(transport_fence)),
            ("RuntimeRoadEdited", Boolean(road_edited)), ("RuntimeRoadFencePassed", Boolean(road_fence)),
            ("RuntimeRoadClassification", Int32(road_class)),
        ):
            put(item, name, value)
        return item

    def rebuild(item):
        return bool(call("HasBuildingWalkRebuild", item)[0])

    if game.GetType("CIM2StageTransit") is not None:
        # Exercise the native single-player gate with no optimization adapter.
        multiplayer = game.GetType("SessionData", True).GetField("m_multiPlayer", static)
        adapter = helper.GetField("WalkIsMultiplayer", static)
        old_multiplayer, old_adapter = multiplayer.GetValue(None), adapter.GetValue(None)
        try:
            adapter.SetValue(None, None)
            multiplayer.SetValue(None, Boolean(False))
            assert call("CanPreparePublishedWalking")[0], "Stage-only single-player preparation was denied"
            multiplayer.SetValue(None, Boolean(True))
            assert not call("CanPreparePublishedWalking")[0], "Stage-only prepared walking in multiplayer"
        finally:
            multiplayer.SetValue(None, old_multiplayer)
            adapter.SetValue(None, old_adapter)

    state = blank("GameState")
    put(state, "m_pathManager", blank("PathManager"))
    put(state, "m_objectManager", blank("ObjectManager"))
    old = prep(state, 0)
    building_only = prep(state, 2)
    assert rebuild(building_only), "building-only change waited for a passenger or Layer 3"
    for subject in (1, 4, 8, 7):
        assert not rebuild(prep(state, subject)), "accepted an unfenced station or line update"
        assert rebuild(prep(state, subject, transport_fence=True)), "subject refresh did not start without a request"
    mixed = prep(state, 4, roads=5, road_edited=True, transport_fence=True)
    assert not rebuild(mixed), "mixed change entered before its road fence"
    put(mixed, "RuntimeRoadFencePassed", Boolean(True))
    assert not rebuild(mixed), "mixed change entered before its road classification"
    put(mixed, "RuntimeRoadClassification", Int32(1))
    assert rebuild(mixed)

    def construct(typ, *params):
        ctor = next(m for m in typ.GetConstructors(instance) if m.GetParameters().Length == len(params))
        return ctor.Invoke(Array[Object](params))

    def anchor():
        item = Activator.CreateInstance(endpoint, True)
        put(item, "A", blank("RoadPathSegment"))
        return item

    def access(from_, to, seed):
        item = Activator.CreateInstance(access_key)
        put(item, "From", construct(endpoint_key, from_))
        put(item, "To", construct(endpoint_key, to))
        put(item, "Seed", UInt64(seed))
        return item

    job = construct(job_type, old)
    a, b = anchor(), anchor()
    start = call("Intern", a, owner=job_type, target=job)[0]
    end = call("Intern", b, owner=job_type, target=job)[0]
    valid = access(a, b, 1337)
    known_no_path = access(b, a, 1337)
    call("RecordDistance", construct(road_key, Int32(start), Int32(end), UInt64(1337)), UInt32(24000),
         owner=job_type, target=job)
    call("RecordDistance", construct(road_key, Int32(end), Int32(start), UInt64(1337)), UInt32(0xffffffff),
         owner=job_type, target=job)
    put(job, "Published", Boolean(True))
    helper.GetField("previousSubjectBuildingWalk", static).SetValue(None, job)

    def retained(item, key):
        found, args = call("ReadPreviousSubjectBuildingDistance", item, key, Int32(-1), UInt32(0))
        return bool(found), int(args[2]), int(args[3])

    line_only = prep(state, 4, transport_fence=True)
    assert retained(line_only, valid) == (True, 1, 12000)
    assert retained(building_only, valid) == (True, 1, 12000)
    assert retained(line_only, known_no_path) == (True, 4, 0)
    assert not retained(line_only, access(a, b, 1338))[0], "wrong deterministic door/stop seed reused"
    assert not retained(line_only, access(a, anchor(), 1337))[0], "new physical endpoint reused"
    assert not retained(prep(state, 8, transport_fence=True), valid)[0], "unknown mutation reused geometry"
    assert not retained(mixed, valid)[0], "changed physical road epoch reused geometry"
    assert not retained(prep(state, 4), valid)[0], "unfenced line mutation borrowed an old result"
    put(state, "m_objectManager", blank("ObjectManager"))
    assert not retained(line_only, valid)[0], "different object world reused geometry"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("managed", type=Path)
    args = parser.parse_args()
    verify(args.candidate.resolve(), args.managed.resolve())
    print("Building subject refresh and exact-key reuse passed.")
