using System.Collections.Generic;
using UnityEngine;
// Compile-only declarations. Only CIM2ObjectDisplayV1 is imported.
public class BetterList<T> { public T[] buffer; public int size; }
public class UIPanel : MonoBehaviour
{
    public bool generateNormals;
    public List<UIDrawCall> drawCalls { get { return null; } }
}
public class UIWidget : MonoBehaviour
{
    public enum Pivot { Center }
    public Pivot pivot { get { return Pivot.Center; } }
    public Transform cachedTransform { get { return null; } }
}
public class MapLinesWidget : UIWidget {}
public class ObjectData { public bool m_visible; }
public class LineData : ObjectData
{
    public BetterList<Vector3> m_mapPoints;
    public VehicleTypeObject m_type;
}
public class VehicleTypeObject { public Color m_defaultColor; }
public class UIDrawCall : MonoBehaviour
{
    public Material material { get { return null; } set {} }
    public bool depthPass { get { return false; } set {} }
    public void Set(BetterList<Vector3> v, BetterList<Vector3> n, BetterList<Vector4> t,
                    BetterList<Vector2> u, BetterList<Color> c) {}
}
public static class NGUITools { public static Camera FindCameraForLayer(int layer) { return null; } }
