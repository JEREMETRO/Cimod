using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public class Object
    {
        public bool Destroyed;
        public static bool operator ==(Object left, Object right)
        {
            bool leftNull = ReferenceEquals(left, null) || left.Destroyed;
            bool rightNull = ReferenceEquals(right, null) || right.Destroyed;
            return leftNull || rightNull ? leftNull == rightNull : ReferenceEquals(left, right);
        }
        public static bool operator !=(Object left, Object right) { return !(left == right); }
        public override bool Equals(object other) { return this == other as Object; }
        public override int GetHashCode() { return base.GetHashCode(); }
    }

    public sealed class Camera : Object
    {
        public int Mask;
        public int Reads;
        public int cullingMask { get { Reads++; return Mask; } }
    }
}

public sealed class UICamera
{
    private static List<UICamera> mList = new List<UICamera>();
    private UnityEngine.Camera mCam;
    public UnityEngine.Camera Offered;
    public int GetterCalls, Refreshes;
    public delegate void ReadCallback();
    public ReadCallback DuringRead;
    public bool Enabled;

    public UnityEngine.Camera cachedCamera
    {
        get
        {
            GetterCalls++;
            if (DuringRead != null) DuringRead();
            if (mCam == null)
            {
                Refreshes++;
                mCam = Offered;
            }
            return mCam;
        }
    }

    // This body only supplies matching managed references for Cecil. The
    // fixture replaces the entire IL and exception handler with the game body.
    public static UICamera FindCameraForLayer(int layer)
    {
        int mask = 1 << layer;
        foreach (UICamera handler in mList)
        {
            UnityEngine.Camera camera = handler.cachedCamera;
            if (camera != null && (camera.cullingMask & mask) != 0) return handler;
        }
        return null;
    }

    private static void Assert(bool truth, string scenario)
    {
        if (!truth) throw new Exception(scenario);
    }

    public static int Main(string[] args)
    {
        const int layer = 7;
        int bit = 1 << layer;
        UICamera noCamera = new UICamera();
        UICamera wrongMask = new UICamera { Offered = new UnityEngine.Camera { Mask = 2 }, Enabled = true };
        UICamera first = new UICamera { Offered = new UnityEngine.Camera { Mask = bit }, Enabled = false };
        UICamera second = new UICamera { Offered = new UnityEngine.Camera { Mask = bit }, Enabled = true };
        mList = new List<UICamera> { noCamera, wrongMask, first, second };

        Assert(ReferenceEquals(FindCameraForLayer(layer), first), "first match, even disabled");
        Assert(noCamera.GetterCalls == 1 && wrongMask.GetterCalls == 1 && first.GetterCalls == 1 &&
               second.GetterCalls == 0, "native visited getter sequence and lazy side effects");
        Assert(first.Refreshes == 1 && first.Offered.Reads == 1, "cached camera acquired and read");
        Assert(ReferenceEquals(FindCameraForLayer(layer + 32), first) && first.Refreshes == 1,
               "C# shift semantics and cached reuse");
        first.Offered.Destroyed = true;
        Assert(ReferenceEquals(FindCameraForLayer(layer), second) && first.Refreshes == 2,
               "fake null skipped and cache refreshed");
        Assert(FindCameraForLayer(12) == null, "no matching mask");

        mList = new List<UICamera>();
        Assert(FindCameraForLayer(layer) == null, "empty registry");
        mList = new List<UICamera> { null };
        try { FindCameraForLayer(layer); throw new Exception("null camera object accepted"); }
        catch (NullReferenceException) { }

        var badGetter = new UICamera();
        var expected = new ApplicationException("getter failure");
        badGetter.DuringRead = delegate { throw expected; };
        mList = new List<UICamera> { badGetter };
        try { FindCameraForLayer(layer); throw new Exception("getter exception swallowed"); }
        catch (ApplicationException actual) { Assert(ReferenceEquals(actual, expected), "original exception"); }

        var edit = new UICamera();
        edit.DuringRead = delegate { mList.Add(second); };
        mList = new List<UICamera> { edit };
        try { FindCameraForLayer(layer); throw new Exception("registry mutation accepted before MoveNext"); }
        catch (InvalidOperationException) { }

        var editAndReturn = new UICamera { Offered = new UnityEngine.Camera { Mask = bit } };
        editAndReturn.DuringRead = delegate { mList.Add(second); };
        mList = new List<UICamera> { editAndReturn };
        Assert(ReferenceEquals(FindCameraForLayer(layer), editAndReturn),
               "early return performs no extra MoveNext after mutation");

        var oldRegistry = new UICamera();
        oldRegistry.DuringRead = delegate { mList = new List<UICamera>(); };
        mList = new List<UICamera> { oldRegistry, second };
        Assert(ReferenceEquals(FindCameraForLayer(layer), second),
               "each invocation captures the current registry, further assignment leaves its enumerator alone");
        Assert(FindCameraForLayer(layer) == null, "next invocation reads the new registry");
        Console.WriteLine("PASS native camera registry order, getter side effects, and exceptions");
        return 0;
    }
}
