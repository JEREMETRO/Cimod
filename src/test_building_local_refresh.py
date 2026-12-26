"""Verify pure-building batching leaves the published native station generation in place."""
import argparse
from pathlib import Path


def verify(candidate, managed):
    import clr
    from System import Activator, Array, Boolean, Int32, Int64, Object, UInt32
    from System.Reflection import Assembly, BindingFlags
    from System.Runtime.Serialization import FormatterServices

    Assembly.LoadFile(str(managed / "UnityEngine.dll"))
    game = Assembly.LoadFile(str(candidate))
    static = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
    instance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
    nested = BindingFlags.Public | BindingFlags.NonPublic
    timing = game.GetType("CIM2WalkTiming", True)
    prep = timing.GetNestedType("Preparation", nested)
    layer_output = timing.GetNestedType("WalkTopologyPreparation", nested)
    # The runtime importer carries the accessors as methods in the game DLL.
    layout_getter = layer_output.GetMethod("get_Planning", instance)

    def blank(type_):
        if isinstance(type_, str):
            type_ = game.GetType(type_, True)
        return FormatterServices.GetUninitializedObject(type_)

    def field(obj, name):
        owner = obj.GetType()
        while owner is not None:
            value = owner.GetField(name, instance)
            if value is not None:
                return value
            owner = owner.BaseType
        raise AssertionError(name)

    def put(obj, name, value):
        field(obj, name).SetValue(obj, value)

    def call(name, *items):
        return timing.GetMethod(name, static).Invoke(None, Array[Object](items))

    def static_field(name):
        return timing.GetField(name, static)

    def local_stage_egress(item):
        arguments = Array[Object]([owner, item, Int32(1), None, Int64(-1)])
        status = timing.GetMethod("ReadLocalStageEgress", static).Invoke(None, arguments)
        assert arguments[4] == -1
        return status

    def count_pending():
        pending = static_field("localBuildingPending").GetValue(None)
        return pending.GetType().GetProperty("Count").GetValue(pending)

    world = blank("GameState")
    put(world, "m_objectManager", blank("ObjectManager"))
    put(world, "m_pathManager", blank("PathManager"))
    owner = Activator.CreateInstance(prep, True)
    graph = blank(layer_output)
    published_layout = blank(layout_getter.ReturnType)
    layer_output.GetMethod("set_Planning", instance).Invoke(graph, Array[Object]([published_layout]))
    put(owner, "State", world)
    put(owner, "PlanningTopology", graph)
    first_epoch = call("WalkRoadEpoch")
    put(owner, "Epoch", Int32(first_epoch))
    static_field("current").SetValue(None, owner)

    def building(identity):
        item = blank("BuildingData")
        put(item, "m_gameState", world)
        put(item, "m_objectID", UInt32(identity))
        return item

    a, b = building(12), building(21)
    try:
        # The station layout is already published. Building work is only
        # collecting startup rows. Several writes to one building coalesce.
        assert static_field("buildingWalk").GetValue(None) is None
        for obj in (a, a, a, b):
            assert call("QueueLocalBuildingEdit", owner, obj, Boolean(False))
        assert count_pending() == 2
        assert call("HasLocalBuildingWork", owner)
        assert not call("HasReadyLocalBuildingWork", owner)
        assert call("WalkRoadEpoch") == first_epoch
        assert Object.ReferenceEquals(call("PlanningLayoutKey", owner), published_layout)

        # The removal callback receives the original object after the native
        # simulation has cleared its persistent identifier.
        put(a, "m_objectID", UInt32(0))
        assert call("QueueLocalBuildingEdit", owner, a, Boolean(True))
        assert count_pending() == 1
        assert local_stage_egress(a) == 3, "deleted object would fall back to its old base row"
        replacement = building(12)
        assert call("QueueLocalBuildingEdit", owner, replacement, Boolean(False))
        assert count_pending() == 2
        assert local_stage_egress(a) == 3, "ID reuse made an old object visible again"
        assert local_stage_egress(replacement) == 0, "replacement fell back before it had its own stamp"
        assert call("WalkRoadEpoch") == first_epoch
        assert Object.ReferenceEquals(call("PlanningLayoutKey", owner), published_layout)

        # Simulate selecting a patch for B, then receiving another edit for B.
        pending = static_field("localBuildingPending").GetValue(None)
        pending_args = Array[Object]([b])
        node = pending.GetType().GetProperty("Item").GetValue(pending, pending_args)
        active = node.GetType().GetProperty("Value").GetValue(node)
        static_field("localBuildingActive").SetValue(None, active)
        assert call("QueueLocalBuildingEdit", owner, b, Boolean(False))
        assert field(active, "Superseded").GetValue(active), "new edit did not invalidate the active patch"
        assert local_stage_egress(b) == 0, "superseded task exposed stale egress"

        put(owner, "Status", Int32(1))
        assert call("HasBuildingWalkRebuild", owner), "startup base never begins with a waiting building"
        assert not call("HasReadyLocalBuildingWork", owner), "partial startup base dispatched a localized patch"
    finally:
        call("ClearLocalBuildingWork", owner)
        static_field("current").SetValue(None, None)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("managed", type=Path)
    args = parser.parse_args()
    verify(args.candidate.resolve(), args.managed.resolve())
    print("Local building batching preserved the published station layout.")
