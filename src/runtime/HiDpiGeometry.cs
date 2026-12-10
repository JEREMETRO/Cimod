using UnityEngine;

public static partial class CIM2HiDpiV1
{
    // Same live size and vertex order as BetterList's iterator, without an
    // iterator object for every moving label. Native normal/tangent work stays.
    public static void GeometryApplyVertices(BetterList<Vector3> source,
                                            BetterList<Vector3> target,
                                            Matrix4x4 matrix)
    {
        for(int index=0;index<source.size;index++)
            target.Add(matrix.MultiplyPoint3x4(source.buffer[index]));
    }

    // UIDrawCall.Set has just assigned triangles. Unity 4.3 documents that this
    // assignment recalculates bounds, so the following explicit pass is duplicate.
    public static void GeometryBoundsAlreadyUpdated(Mesh mesh) { }

    // Retain the exact original Unity reference for reversible uninstallation.
    private static void GeometryNativeBounds(Mesh mesh) { mesh.RecalculateBounds(); }
}
