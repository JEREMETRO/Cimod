"""Exercise the runtime's private original-search worker and real priority join."""
import os
import time
import unittest

import clr

from System import Activator, Array, Boolean, Convert, Delegate, Environment, Int32, Int64, Object, UInt32, UInt64
from System.Reflection import BindingFlags
from System.Runtime.InteropServices import DllImportAttribute
from System.Runtime.Serialization import FormatterServices
from System.Threading import Monitor, Thread, ThreadStart
import test_loading_walk_native as fixtures


@unittest.skipUnless(os.environ.get("CIM2_REV8_SIMULATION_DLL"), "set the frozen runtime worker candidate")
class RuntimeRoadTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        Environment.SetEnvironmentVariable("CIM2_WALK_ACCESS_UPDATE", "A")
        Environment.SetEnvironmentVariable("CIM2_WALK_FORCE_FULL", None)
        fixtures.LoadingWalkNativeTests.setUpClass.__func__(cls)

    make = fixtures.LoadingWalkNativeTests.make
    invoke = fixtures.LoadingWalkNativeTests.invoke

    def admit(self,pool,work,priority):
        return Convert.ToInt32(self.invoke(pool,"TrySubmitRuntime",work,Boolean(priority)))

    def test_retry_budget_uses_cooldown_and_exact_wall_deadline(self):
        owner=self.assembly.GetType("CIM2WalkTiming+RuntimeRoadAdmission")
        fields=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic
        pause=int(owner.GetField("RetryDelay",fields).GetValue(None))
        window=int(owner.GetField("RetryWindow",fields).GetValue(None))
        retry=Activator.CreateInstance(owner)
        self.assertFalse(self.invoke(retry,"Expired",Int64(0)))
        self.assertTrue(self.invoke(retry,"RetryAfterPressure",Int64(0)))
        self.assertTrue(self.invoke(retry,"Waiting",Int64(pause-1)))
        self.assertFalse(self.invoke(retry,"Waiting",Int64(pause)))
        self.assertFalse(self.invoke(retry,"Expired",Int64(window-1)))
        self.assertTrue(self.invoke(retry,"Expired",Int64(window)))
        retry=Activator.CreateInstance(owner)
        self.assertTrue(self.invoke(retry,"RetryAfterPressure",Int64(10)))
        self.assertTrue(self.invoke(retry,"RetryAfterPressure",Int64(10+pause)))
        self.assertFalse(self.invoke(retry,"RetryAfterPressure",Int64(10+2*pause)))
        self.assertTrue(self.invoke(retry,"Expired",Int64(10+2*pause)))

    def test_runtime_admission_classifies_contention_and_uses_available_capacity(self):
        get=self.assembly.GetType
        pool_type=get("CIM2WalkTiming+LoadingRoadPool")
        progress_type=get("CIM2WalkTiming+LoadingRoadPool+Progress")
        node_type=get("CIM2WalkTiming+LoadingRoadNode")
        work_type=get("CIM2WalkTiming+LoadingRoadWork")
        pool=self.make(pool_type,Array.CreateInstance(node_type,0),
                       Array[Int32]([]),self.make(progress_type,Int32(4),Int32(1)))
        queue_gate=pool_type.GetField("gate",self.instance).GetValue(pool)
        result=[]
        work=self.make(work_type)
        contender=Thread(ThreadStart(lambda: result.append(self.admit(pool,work,False))))
        Monitor.Enter(queue_gate)
        try:
            contender.Start()
            self.assertTrue(contender.Join(2000),"runtime dispatch blocked on the worker gate")
        finally:
            Monitor.Exit(queue_gate)
        self.assertEqual(result,[2])
        self.assertIsNone(work_type.GetField("RuntimeLease").GetValue(work))
        self.assertEqual(self.admit(pool,work,False),1)
        self.assertEqual(self.admit(pool,work,False),0)  # already owned
        second=self.make(work_type)
        self.assertEqual(self.admit(pool,second,False),1)
        priority=self.make(work_type)
        self.assertEqual(self.admit(pool,priority,True),3)
        self.assertIsNone(work_type.GetField("RuntimeLease").GetValue(priority))
        self.assertTrue(Object.ReferenceEquals(self.invoke(pool,"TakeRuntime"),work))
        third=self.make(work_type)
        self.assertEqual(self.admit(pool,third,False),1)
        self.assertEqual(self.admit(pool,priority,True),3)
        self.assertTrue(Object.ReferenceEquals(self.invoke(pool,"TakeRuntime"),second))
        self.assertEqual(self.admit(pool,priority,True),1)
        self.assertTrue(Object.ReferenceEquals(self.invoke(pool,"TakeRuntime"),priority))
        self.assertTrue(Object.ReferenceEquals(self.invoke(pool,"TakeRuntime"),third))
        self.invoke(pool,"CancelRuntime")
        self.assertEqual(self.admit(pool,self.make(work_type),True),0)

    def test_released_and_replaced_owner_tickets_cannot_submit_again(self):
        get=self.assembly.GetType
        driver_type=get("CIM2WalkTiming+NativeLayerWalkDriver")
        ticket_type=get("CIM2WalkTiming+NativeLayerWalkDriver+Ticket")
        work_type=get("CIM2WalkTiming+LoadingRoadWork")
        epoch_type=get("CIM2WalkTiming+RuntimeWalkRoadEpoch")
        driver=FormatterServices.GetUninitializedObject(driver_type)
        ticket=self.make(ticket_type)
        owner=self.make(epoch_type,Int32(17))
        work=self.make(work_type)

        def put(name,value):
            ticket_type.GetField(name,self.instance).SetValue(ticket,value)

        def read(name):
            return ticket_type.GetField(name,self.instance).GetValue(ticket)

        def advance():
            return Convert.ToInt32(self.invoke(driver,"Advance",ticket,Int32(1),Int32(0),UInt32(0)))

        put("RuntimeSearch",work)
        put("RuntimeSearchOwner",owner)
        self.assertEqual(advance(),4)  # driver no longer owns this search
        self.assertIsNone(read("Action"))
        self.assertIsNone(work_type.GetField("RuntimeLease").GetValue(work))
        put("RuntimeOffer",work)
        put("RuntimeOfferOwner",owner)
        self.invoke(driver,"Release",ticket)
        for field in ("RuntimeSearch","RuntimeSearchOwner","RuntimeOffer","RuntimeOfferOwner","Action"):
            self.assertIsNone(read(field))
        self.assertFalse(self.invoke(read("RuntimeAdmission"),"get_Retrying"))
        self.assertEqual(advance(),4)
        self.assertIsNone(read("Action"))

    def test_owned_native_scratch_reaches_and_exhausts_then_releases_workers(self):
        get = self.assembly.GetType
        runtime = get("CIM2WalkTiming")
        pool_type = get("CIM2WalkTiming+LoadingRoadPool")
        progress_type = get("CIM2WalkTiming+LoadingRoadPool+Progress")
        node_type = get("CIM2WalkTiming+LoadingRoadNode")
        work_type = get("CIM2WalkTiming+LoadingRoadWork")
        static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public
        reserve = runtime.GetMethod("TryReserveWalkRuntimeWorkers", static)
        held = int(reserve.Invoke(None, Array[Object]([Int32(2)])))
        if not held:
            self.skipTest("the fixture host has no spare runtime worker slots")
        nodes = Array.CreateInstance(node_type, 3)
        for i, (first, count) in enumerate(((0, 0), (0, 1), (1, 0))):
            item = self.make(node_type, UInt32(102400), UInt32(52000), UInt32(0), UInt32(0),
                             Int32(first), Int32(count))
            nodes.SetValue(item, i)
        progress = self.make(progress_type, Int32(Environment.ProcessorCount), Int32(held))
        pool = self.make(pool_type, nodes, Array[Int32]([Int32(0)]), progress)
        self.invoke(pool, "EnableRuntimeRole", Int32(held))
        try:
            self.assertTrue(self.invoke(pool, "Start"))
            result = work_type.GetField("Result")
            for destination, expected_result, expedited in ((1, 1, False), (2, 2, True)):
                work = self.make(work_type)
                for field, value in (("FromA", 0), ("FromB", -1), ("ToA", destination), ("ToB", -1),
                                     ("FromOffsetA", 1000), ("ToOffsetA", 3000)):
                    work_type.GetField(field).SetValue(work, Int32(value))
                work_type.GetField("Seed").SetValue(work, UInt64(1337))
                deadline = time.monotonic() + 5
                while self.admit(pool, work, expedited)!=1:
                    self.assertLess(time.monotonic(), deadline)
                    time.sleep(.001)
                while not int(result.GetValue(work)):
                    self.assertLess(time.monotonic(), deadline, "the private native worker did not finish")
                    time.sleep(.001)
                self.assertEqual(int(result.GetValue(work)), expected_result)
        finally:
            self.invoke(pool, "CancelRuntime")
        # Cecil imports the executable getter without recreating PropertyDefinition.
        deadline = time.monotonic() + 5
        while not self.invoke(pool, "get_RuntimeReservationReleased"):
            self.assertLess(time.monotonic(), deadline)
            time.sleep(.001)

    def test_pending_work_does_not_follow_stopped_pool_into_replacement(self):
        get = self.assembly.GetType
        pool_type = get("CIM2WalkTiming+LoadingRoadPool")
        progress_type = get("CIM2WalkTiming+LoadingRoadPool+Progress")
        node_type = get("CIM2WalkTiming+LoadingRoadNode")
        work_type = get("CIM2WalkTiming+LoadingRoadWork")

        def pool():
            return self.make(pool_type, Array.CreateInstance(node_type, 0),
                             Array[Int32]([]), self.make(progress_type, Int32(4), Int32(1)))

        def queue(owner):
            request = self.make(work_type)
            self.assertEqual(self.admit(owner, request, False),1)
            return request

        old = pool()
        prior = queue(old)
        queue_gate = pool_type.GetField("gate", self.instance).GetValue(old)
        cancel = Delegate.CreateDelegate(clr.GetClrType(ThreadStart), old, pool_type.GetMethod("CancelRuntime"))
        worker = Thread(cancel)
        Monitor.Enter(queue_gate)
        try:
            worker.Start()
            self.assertTrue(worker.Join(2000), "the runtime owner waited on a contended worker queue")
            self.assertEqual(work_type.GetField("Result").GetValue(prior), 0)
        finally:
            Monitor.Exit(queue_gate)

        middle = pool()
        midway = queue(middle)
        self.assertEqual(self.invoke(old, "ObserveRuntime", prior), -1)
        self.assertEqual(self.invoke(middle, "ObserveRuntime", prior), -1)
        self.assertEqual(self.invoke(middle, "ObserveRuntime", midway), 0)
        self.invoke(middle, "CancelRuntime")
        newest = pool()
        self.assertEqual(self.invoke(newest, "ObserveRuntime", prior), -1)
        self.assertEqual(self.invoke(newest, "ObserveRuntime", midway), -1)

    def test_imported_thread_cpu_entry_points(self):
        if str(Environment.OSVersion.Platform) != "Win32NT":
            self.skipTest("this replay records native thread CPU only on its Windows player platform")
        get = self.assembly.GetType
        cpu = get("CIM2WalkTiming+RuntimeThreadCpu")
        static = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public
        for name in ("GetCurrentThread", "GetThreadTimes"):
            attrs = cpu.GetMethod(name, static).GetCustomAttributes(clr.GetClrType(DllImportAttribute), False)
            self.assertEqual(len(attrs), 1, "the imported helper lost PInvoke metadata")
            self.assertEqual(str(attrs[0].Value).lower(), "kernel32.dll")
            self.assertEqual(str(attrs[0].EntryPoint), name)
        self.assertGreaterEqual(int(cpu.GetMethod("Read", static).Invoke(None, None)), 0)
    def test_foreground_joins_prearranged_exact_measurement(self):
        get = self.assembly.GetType
        walk = get("CIM2WalkTiming")
        flags = self.instance | BindingFlags.Static
        prep, store_type, end_type, endpoint_type, key_type = (
            get("CIM2WalkTiming+"+name) for name in (
                "Preparation", "AccessStore", "NativeLayerWalkDriver+End", "EndpointKey", "AccessKey"))
        state = FormatterServices.GetUninitializedObject(get("GameState"))
        p = self.make(prep)
        for name, value in (("State", state), ("Status", Int32(1)),
                            ("Epoch", Int32(walk.GetMethod("Epoch", flags).Invoke(None,None)))):
            prep.GetField(name, flags).SetValue(p,value)
        walk.GetField("current",flags).SetValue(None,p)
        queue_type = get("CIM2WalkTiming+WalkQueueLease")
        prep.GetField("Queue", flags).SetValue(p, self.make(queue_type,Int32(12),Boolean(False)))
        store = self.make(store_type,p)
        origin, stop = self.make(end_type), self.make(end_type)
        end_type.GetField("OffsetA").SetValue(origin,Int32(14))
        key = Activator.CreateInstance(key_type)
        for name,value in (("From",self.make(endpoint_type,origin)),
                           ("To",self.make(endpoint_type,stop)),("Seed",UInt64(1337))):
            key_type.GetField(name).SetValue(key,value)
        background = self.invoke(store,"AcquireProactive",key,origin,stop,UInt64(1337))
        foreground = self.invoke(store,"Acquire",key,origin,stop,UInt64(1337),Boolean(False))
        try:
            self.assertTrue(Object.ReferenceEquals(background,foreground))
            typ=background.GetType()
            self.assertTrue(typ.GetField("RealBuildingDemand").GetValue(background))
            self.assertIsNotNone(typ.GetField("Ticket").GetValue(background))
        finally:
            self.invoke(store,"Release",foreground)
            self.invoke(store,"Release",background)


if __name__ == "__main__":
    unittest.main()
