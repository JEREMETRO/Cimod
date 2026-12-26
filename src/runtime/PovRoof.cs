using System;
using UnityEngine;

public static partial class CIM2PovCameraV1
{
    // The stock underground pass cuts the top off its tunnel meshes. Submit
    // a local soffit to this camera only. There is no scene object or collider.
    private static Mesh roofMesh;
    private static Material roofMaterial;
    private static Texture2D roofTexture;
    private static Vector3[] roofPoints;
    private static Vector2[] roofUV;
    private static int roofStrips;
    private static bool roofFailed;
    private const int RoofRows = 96;

    private static void RoofRelease()
    {
        if (roofMesh != null) UnityEngine.Object.Destroy(roofMesh);
        if (roofMaterial != null) UnityEngine.Object.Destroy(roofMaterial);
        if (roofTexture != null) UnityEngine.Object.Destroy(roofTexture);
        roofMesh = null;
        roofMaterial = null;
        roofTexture = null;
        roofPoints = null;
        roofUV = null;
        roofStrips = 0;
        roofFailed = false;
    }

    private static void RoofCreate()
    {
        // Fixed function fallback for older Unity players which strip unused
        // built-in shaders. The surface participates in ordinary depth tests.
        roofMaterial = new Material(@"Shader ""Hidden/CimodTunnel"" {
            Properties { _MainTex (""Concrete"", 2D) = ""white"" {} }
            SubShader { Pass { Lighting Off Cull Off ZWrite On ZTest LEqual
                SetTexture [_MainTex] { combine texture }
            } }
        }");
        roofTexture = new Texture2D(128, 128, TextureFormat.RGBA32, true);
        Color32[] pixels = new Color32[128 * 128];
        System.Random noise = new System.Random(817);
        for (int i = 0; i < pixels.Length; i++)
        {
            int x = i % 128, y = i / 128;
            int v = 39 + noise.Next(13);
            if (x < 2 || y < 2) v -= 16;
            else if (x == 2 || y == 2) v += 9;
            pixels[i] = new Color32((byte)v, (byte)(v + 1), (byte)(v + 2), 255);
        }
        roofTexture.SetPixels32(pixels);
        roofTexture.Apply(true, true);
        roofMaterial.mainTexture = roofTexture;
        roofMesh = new Mesh();
        roofMesh.MarkDynamic();
        roofPoints = new Vector3[RoofRows * 4];
        roofUV = new Vector2[RoofRows * 4];
        int[] triangles = new int[RoofRows * 6];
        for (int i = 0; i < RoofRows; i++)
        {
            int a = i * 4, b = i * 6;
            triangles[b] = a; triangles[b+1] = a+1; triangles[b+2] = a+2;
            triangles[b+3] = a+1; triangles[b+4] = a+3; triangles[b+5] = a+2;
        }
        roofMesh.vertices = roofPoints;
        roofMesh.triangles = triangles;
    }

    private static void RoofDraw(GameState state, Camera camera, object model)
    {
        roofStrips = 0;
        if (roofFailed || state.m_terrainManager == null) return;
        try
        {
            // Use the carrier tangent even when looking sideways. A surveyed
            // static segment supplies its own tangent through the test camera.
            Vector3 along = (model is RoadData ? camera.transform.forward : motionBase * Vector3.forward);
            Vector3 side = Vector3.Cross(Vector3.up, along).normalized;
            if (side.sqrMagnitude < 0.5f) return;
            Vector3 center = eye + Vector3.up * (3.3f - motionLift);
            float depth = state.m_terrainManager.SampleFinalHeight(eye) - eye.y;
            if (depth < 0.9f) return;
            if (roofMesh == null) RoofCreate();
            float limit = Mathf.Clamp(depth * 8f, 6f, 144f);
            float halfWidth = Mathf.Clamp(depth * 3f, 8f, 40f);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                for (int row = 0; row < RoofRows / 2; row++)
                {
                    float start = row * 3f;
                    if (start >= limit) break;
                    Vector3 a = center + along * (start * sign);
                    Vector3 b = a + along * (3f * sign);
                    Vector3 mid = (a + b) * 0.5f;
                    // End at the first portal, even if another tunnel follows.
                    if (state.m_terrainManager.SampleFinalHeight(mid) < mid.y - 2.4f) break;
                    int p = roofStrips++ * 4;
                    roofPoints[p] = a - side * halfWidth;
                    roofPoints[p+1] = a + side * halfWidth;
                    roofPoints[p+2] = b - side * halfWidth;
                    roofPoints[p+3] = b + side * halfWidth;
                    for (int j = p; j < p + 4; j++)
                    {
                        Vector3 v = roofPoints[j];
                        roofUV[j] = new Vector2(v.x * 0.25f, v.z * 0.25f);
                    }
                }
            }
            if (roofStrips == 0) return;
            for (int i = roofStrips * 4; i < roofPoints.Length; i++) roofPoints[i] = center;
            roofMesh.vertices = roofPoints;
            roofMesh.uv = roofUV;
            roofMesh.RecalculateBounds();
            Graphics.DrawMesh(roofMesh, Matrix4x4.identity, roofMaterial, 0, camera, 0, null, false, false);
        }
        catch (Exception e)
        {
            roofFailed = true;
            roofStrips = 0;
            Debug.LogWarning("Cimod POV tunnel: " + e.Message);
        }
    }
}
