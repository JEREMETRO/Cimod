using System.Collections.Generic;
using UnityEngine;
// Compile-only declarations. Only CIM2ObjectDisplayV1 is imported.
public class BetterList<T> { public T[] buffer; public int size; }
public class UIPanel : MonoBehaviour { public List<UIDrawCall> drawCalls { get { return null; } } }
public class UIDrawCall : MonoBehaviour
{
    public Material material { get { return null; } set {} }
    public bool depthPass { get { return false; } set {} }
    public void Set(BetterList<Vector3> v, BetterList<Vector3> n, BetterList<Vector4> t,
                    BetterList<Vector2> u, BetterList<Color> c) {}
}
public static class NGUITools { public static Camera FindCameraForLayer(int layer) { return null; } }
