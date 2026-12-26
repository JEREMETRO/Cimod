import pathlib
import unittest


class RemovalCopyContract(unittest.TestCase):
    runtime = pathlib.Path(__file__).resolve().parent / "runtime"

    def read(self, name):
        return (self.runtime / name).read_text(encoding="utf-8")

    def test_owner_checks_station_binding_and_versions(self):
        copy = self.read("TransitBuildingRemovalCopy.cs")
        self.assertIn("TryReadCurrentStationAnchorBinding", copy)
        self.assertIn("!spatial.MatchesBinding", copy)
        self.assertIn("World.InheritedActiveRoadEdit", copy)
        self.assertIn("source.World.TopologyRevision!=World.TopologyRevision", copy)
        self.assertIn("!CanCommitBuildingProof(target.World)", copy)

    def test_numeric_worker_assembles_detached_tables(self):
        copy = self.read("TransitBuildingRemovalCopy.cs")
        worker = copy.split("sealed class RemovalNumericWork", 1)[1]
        self.assertIn("CopyDirtyUsers(true,false,users)", worker)
        self.assertIn("patch.AddStationBuildings", worker)
        self.assertIn("patch.CopyRetained", worker)
        self.assertIn("oldSpatial.CopyRetained", worker)
        self.assertNotIn("GetObject(", worker)
        self.assertNotIn("m_gameState", worker)

    def test_dirty_collection_uses_normal_building_collector(self):
        copy = self.read("TransitBuildingRemovalCopy.cs")
        walk = self.read("TransitBuildingWalk.cs")
        self.assertIn("CollectBuilding(removalBuildings[removalBuildingCursor++])", copy)
        self.assertIn("if(removalBuildings!=null){ScanRemovalBuildings();return;}", walk)
        self.assertNotIn("target.Buildings=", copy)
        self.assertNotIn("target.Doors=", copy)


    def test_mixed_grid_edit_requires_verified_removal_and_both_spatial_generations(self):
        copy = self.read("TransitBuildingRemovalCopy.cs")
        self.assertIn("!difference.TryGetChanges(out oldCells,out newCells,out oldRoads,out newRoads)", copy)
        self.assertIn("difference.HasInsertion && !difference.HasRemoval", copy)
        self.assertIn("access.Delta.PureAddition", copy)
        self.assertIn("oldSpatial.CopyAffected(oldCells,newCells,oldRoads,newRoads,affected)", copy)
        self.assertIn("patch.CopyDirtyUsers(true,false,users)", copy)

    def test_successor_carries_a_complete_published_source(self):
        copy = self.read("TransitBuildingRemovalCopy.cs")
        self.assertIn("source.CompleteBuildingCatalog.Count", copy)
        self.assertIn("target.retainedBuildingCatalog=source.CompleteBuildingCatalog", copy)
        self.assertIn("target.boardAnchors=retainedBoard", copy)
        self.assertIn("target.alightAnchors=retainedAlight", copy)
        self.assertIn("doors[i].Anchor=work.Ids.Walk.Include(doors[i].Anchor)", copy)
        self.assertIn("if(retainedAnchors.Count!=work.Ids.Walk.Count)return true", copy)
        self.assertNotIn("!retainedRemoval", copy)


if __name__ == "__main__":
    unittest.main()

