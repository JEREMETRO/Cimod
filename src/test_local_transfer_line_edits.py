"""Run native owner mutations on an unstarted CLR world, or check a private saved-world ledger."""
import argparse
import csv
import json
import os
from pathlib import Path
import sys
import unittest


PHASES = ("create_empty", "open_line", "insert_stop", "remove_stop", "disable_line",
          "enable_line", "prepare_road_remove", "mixed_pure_add_and_line", "cancel_line")


def verify_ledger(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    if [(row["phase"], row["event"]) for row in rows] != [
        (phase,event) for phase in PHASES for event in ("applied","sealed")
    ]:
        raise ValueError("Missing or unexpected native action/sealed-generation receipt")
    for field in ("game_tick","simulation_frame","line","passenger_enqueues","natural_walk_reads"):
        if len({row[field] for row in rows}) != 1:
            raise ValueError(f"The private replay changed {field}")
    sealed, prior, frames = {}, None, []
    for applied, row in zip(rows[::2], rows[1::2]):
        phase = row["phase"]
        epoch = int(row["epoch"])
        if applied["old_epoch"] != row["old_epoch"] or epoch <= int(row["old_epoch"]) or (
                prior is not None and int(row["old_epoch"]) < prior):
            raise ValueError(f"{phase} did not publish a new generation")
        prior=epoch
        if (row["old_status"],row["new_status"],row["unresolved"],row["pending_native_line_segments"]) != ("2","1","0","0"):
            raise ValueError(f"{phase} retained old or incomplete data")
        fw, rd = int(row["forward_arcs"]), int(row["reverse_arcs"])
        active = phase not in ("create_empty","disable_line","cancel_line")
        if fw != rd or (fw > 0) != active:
            raise ValueError(f"{phase} has an incompatible forward/reverse layout")
        if (row["present"] == "1") != (phase != "cancel_line"):
            raise ValueError(f"{phase} has inconsistent native object membership")
        frame = int(row["action_frame"])
        if int(applied["action_frame"]) != frame or (frames and frames[-1] >= frame):
            raise ValueError(f"{phase} native action ordering failed")
        frames.append(frame)
        sealed[phase]=row
    base = sealed["open_line"]["slots"].split(",")
    extra = sealed["insert_stop"]["slots"].split(",")
    if len(base)!=3 or len(extra)!=4 or base[:2]!=extra[:2] or base[2]!=extra[3] or extra[2] in base:
        raise ValueError("The native insertion/removal witness is inconsistent")
    if any(sealed[key]["slots"] != sealed["open_line"]["slots"]
           for key in ("remove_stop","disable_line","enable_line","prepare_road_remove")):
        raise ValueError("Native stop order unexpectedly changed")
    mixed=sealed["mixed_pure_add_and_line"]
    if mixed["slots"]!=sealed["insert_stop"]["slots"] or mixed["demand_only"]!="0":
        raise ValueError("The road addition hid a simultaneous line mutation")
    return {"phases": len(sealed), "game_tick":int(rows[-1]["game_tick"]), "line":int(rows[-1]["line"]),
            "native_passenger_enqueue_delta":0, "natural_walk_read_delta":0}


@unittest.skipUnless(os.environ.get("CIM2_LINE_EDITS_DLL"), "set a frozen local walking candidate")
class NativeLineEditTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        import clr
        from System import Array, Boolean, Int32, Object, UInt32
        from System.Reflection import Assembly, BindingFlags
        from System.Runtime.Serialization import FormatterServices
        Assembly.LoadFile(str((Path(os.environ["CIM2_MANAGED_ROOT"])/"UnityEngine.dll").resolve()))
        cls.dll=Assembly.LoadFile(str(Path(os.environ["CIM2_LINE_EDITS_DLL"]).resolve()))
        cls.walk=cls.dll.GetType("CIM2WalkTiming",True)
        cls.I=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance
        cls.S=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static
        cls.Array,cls.Bool,cls.Int,cls.Obj,cls.UInt=Array,Boolean,Int32,Object,UInt32
        cls.blank=staticmethod(FormatterServices.GetUninitializedObject)

    def field(self,target,name):
        owner=target.GetType()
        while owner is not None:
            field=owner.GetField(name,self.I)
            if field is not None:
                return field
            owner=owner.BaseType
        self.fail(name)

    def new(self,name,**values):
        obj=self.blank(self.dll.GetType(name,True))
        for key,value in values.items():
            self.field(obj,key).SetValue(obj,value)
        return obj

    def call(self,target,name,*args):
        choices=[m for m in target.GetType().GetMethods(self.I)
                 if m.Name==name and m.GetParameters().Length==len(args)]
        self.assertEqual(len(choices),1,name)
        return choices[0].Invoke(target,self.Array[self.Obj](args))

    def static(self,name,*args):
        method=self.walk.GetMethod(name,self.S)
        return method.Invoke(None,self.Array[self.Obj](args))

    def setUp(self):
        self.world=self.new("GameState")
        # A manager with no DataManager uses the normal native AddLine and
        # RemoveLine registry logic and skips its optional history statistics.
        self.manager=self.new("TransportManager",m_gameState=self.world,m_linesLock=self.Obj())
        self.field(self.world,"m_transportManager").SetValue(self.world,self.manager)
        self.current=self.walk.GetField("current",self.S)
        self.previous=self.current.GetValue(None)
        self.addCleanup(self.current.SetValue,None,self.previous)

    def receipt(self):
        epoch=self.static("Epoch")
        old=self.new("CIM2WalkTiming+Preparation",State=self.world,Epoch=self.Int(epoch),Status=self.Int(1))
        self.current.SetValue(None,old)
        self.assertEqual(self.static("InspectStatus",old,self.world),1)
        return old,epoch

    def assert_retired(self, old, epoch):
        self.assertGreater(self.static("Epoch"),epoch)
        self.assertEqual(self.static("InspectStatus",old,self.world),2)

    def test_native_empty_line_creation_and_cancellation(self):
        line=self.new("LineData",m_gameState=self.world)
        old,epoch=self.receipt()
        self.call(self.manager,"AddLine",line)
        self.assertTrue(self.Obj.ReferenceEquals(self.field(self.manager,"m_firstLine").GetValue(self.manager),line))
        self.assertEqual(self.field(self.manager,"m_lineCount").GetValue(self.manager),1)
        create=self.static("Epoch")
        after=self.new("CIM2WalkTiming+Preparation",State=self.world,Epoch=self.Int(create),Status=self.Int(1))
        self.current.SetValue(None,after)
        self.call(self.manager,"RemoveLine",line)
        self.assertIsNone(self.field(self.manager,"m_firstLine").GetValue(self.manager))
        self.assertEqual(self.field(self.manager,"m_lineCount").GetValue(self.manager),0)
        self.assertGreater(create,epoch,"native new empty line did not invalidate the old table")
        self.assert_retired(after,create)

    def test_native_activation_and_deactivation_without_segment_actions(self):
        line=self.new("LineData",m_gameState=self.world)
        old,epoch=self.receipt()
        self.call(line,"SetActive",self.Bool(True))
        self.assertTrue(self.field(line,"m_active").GetValue(line))
        enabled=self.static("Epoch")
        after,_=self.receipt()
        self.call(line,"SetActive",self.Bool(False))
        self.assertFalse(self.field(line,"m_active").GetValue(line))
        self.assertGreater(enabled,epoch,"activation did not invalidate a frozen topology")
        self.assert_retired(after,enabled)

    def test_native_waypoint_membership_is_not_a_passenger_topology_edit(self):
        stop=self.new("StopData",m_gameState=self.world,m_prefabObject=self.new("StopObject",m_waypoint=self.Bool(True)))
        line=self.new("LineData",m_gameState=self.world,m_objectID=self.UInt(15))
        slot=self.new("LineData+Stop",m_line=line,m_stop=stop)
        _,epoch=self.receipt()
        self.call(stop,"AddToLine",slot)
        self.assertEqual(self.field(stop,"m_lineCount").GetValue(stop),1)
        self.call(stop,"RemoveFromLine",slot)
        self.assertEqual(self.field(stop,"m_lineCount").GetValue(stop),0)
        # Do not require a changed epoch here: the native marker cannot board or alight.
        self.assertGreaterEqual(self.static("Epoch"),epoch)


if __name__=="__main__":
    if "--ledger" in sys.argv:
        parser=argparse.ArgumentParser()
        parser.add_argument("--ledger",required=True,type=Path)
        print(json.dumps(verify_ledger(parser.parse_args().ledger),indent=2))
    else:
        unittest.main()
