// Compile this file together with runtime/PovCamera.cs. The stubs exercise the
// production control flow and pose math; they do not emulate a Unity renderer.
using System;
using UnityEngine;
using Pov = CIM2PovCameraV1;

namespace UnityEngine
{
    public class Object
    {
        public static Object selected;
        public static void Destroy(object item) { }
        public static GameObject Instantiate(GameObject source) { return new GameObject(); }
        public static Object FindObjectOfType(Type type) { return selected; }
    }

    public static class Time { public static int frameCount; public static float realtimeSinceStartup { get { return frameCount/60f; } } }
    public enum KeyCode { F7, LeftControl, RightControl, Home, F, LeftShift, RightShift, Escape }
    public static class Input
    {
        public static bool down, escape, control = true;
        public static bool free, shift, home;
        public static float mouse, wheel;
        public static bool GetKeyDown(KeyCode key) { return escape && key == KeyCode.Escape || down && key == KeyCode.F7 || free && key == KeyCode.F || home && key == KeyCode.Home; }
        public static bool GetKey(KeyCode key) { return control && key == KeyCode.RightControl || shift && key == KeyCode.LeftShift; }
        public static float GetAxis(string axis) { return axis == "Mouse X" ? mouse : axis == "Mouse ScrollWheel" ? wheel : 0; }
    }

    public static class Mathf
    {
        public static int Max(int x,int y) { return Math.Max(x,y); }
        public static float Max(float x,float y) { return Math.Max(x,y); }
        public static float Min(float x,float y) { return Math.Min(x,y); }
        public static float Abs(float x) { return Math.Abs(x); }
        public static float Round(float x) { return (float)Math.Round(x); }
        public static int RoundToInt(float x) { return (int)Math.Round(x); }
        public static float Clamp01(float x) { return Clamp(x,0,1); }
        public static float Sqrt(float x) { return (float)Math.Sqrt(x); }
        public static float Exp(float n) { return (float)Math.Exp(n); }
        public static float Clamp(float n, float min, float max) { return Math.Min(max, Math.Max(min, n)); }
    }

    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float a, float b, float c) { x = a; y = b; z = c; }
        public static readonly Vector3 up = new Vector3(0, 1, 0);
        public static readonly Vector3 forward = new Vector3(0, 0, 1);
        public float sqrMagnitude { get { return x*x + y*y + z*z; } }
        public static Vector3 operator +(Vector3 a, Vector3 b) { return new Vector3(a.x+b.x,a.y+b.y,a.z+b.z); }
        public static Vector3 operator -(Vector3 a) { return a * -1; }
        public static Vector3 operator *(Vector3 v, float n) { return new Vector3(v.x*n,v.y*n,v.z*n); }
    }

    // Only the image of the local forward axis is needed in these cases.
    public struct Quaternion
    {
        private Vector3 direction;
        public static Quaternion Euler(float pitch, float yaw, float roll)
        {
            double a = yaw * Math.PI / 180;
            return LookRotation(new Vector3((float)Math.Sin(a), 0, (float)Math.Cos(a)), Vector3.up);
        }
        public static Quaternion operator *(Quaternion q, Quaternion p)
        {
            Vector3 d = q.direction, r = p.direction;
            return LookRotation(new Vector3(d.x*r.z+d.z*r.x, 0, d.z*r.z-d.x*r.x), Vector3.up);
        }
        public static Quaternion Slerp(Quaternion a, Quaternion b, float t)
        {
            return LookRotation(a.direction * (1f-t) + b.direction * t, Vector3.up);
        }
        public static Quaternion LookRotation(Vector3 v, Vector3 up)
        {
            return new Quaternion { direction = v * (1f / (float)Math.Sqrt(v.sqrMagnitude)) };
        }
        public static Vector3 operator *(Quaternion q, Vector3 v)
        {
            if (!v.Equals(Vector3.forward)) throw new NotSupportedException();
            return q.direction;
        }
    }

    public sealed class Transform
    {
        public GameObject gameObject;
        public Transform parent;
        public Quaternion localRotation;
        public Vector3 localScale, localPosition;
        public Transform Find(string name) { return this; }
        public object GetComponent(Type type) { return gameObject.GetComponentInChildren(type); }
        public Vector3 position, up = Vector3.up;
        public Quaternion rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
        public Vector3 forward { get { return rotation * Vector3.forward; } }
    }

    public struct LayerMask
    {
        public int value;
        public static int NameToLayer(string name) { return name == "HUD" ? 3 : -1; }
        public static implicit operator LayerMask(int value) { return new LayerMask { value = value }; }
    }
    public class Component { }
    public enum CameraClearFlags { Skybox, SolidColor }
    public struct Color
    {
        public float a;
        public static Color cyan, white;
        public Color(float r,float g,float b,float alpha=1) { a=alpha; }
    }
    public enum AnisotropicFiltering { Disable, ForceEnable }
    public static class QualitySettings
    {
        public static AnisotropicFiltering anisotropicFiltering;
        public static int masterTextureLimit = 1;
        public static float lodBias = 1f;
    }
    public class Behaviour : Component { public bool enabled = true; }
    public sealed class TiltShift : Behaviour { }
    public sealed class Fog : Behaviour { }
    public sealed class Camera
    {
        public CameraClearFlags clearFlags;
        public Color backgroundColor;
        public int cullingMask = 63;
        public UICamera events = new UICamera();
        public TiltShift tilt = new TiltShift();
        public Fog fog = new Fog();
        public Component[] GetComponents(Type type) { return new Component[] { tilt, fog }; }
        public Component GetComponent(Type type) { return events; }
        public Transform transform = new Transform();
        public bool orthographic, failOnce, enabled = true;
        public class GameObject { public bool activeInHierarchy = true; }
        public GameObject gameObject = new GameObject();
        public float nearClipPlane = 2;
        private float fov = 45;
        public float fieldOfView
        {
            get { return fov; }
            set
            {
                if (failOnce) { failOnce = false; throw new InvalidOperationException("injected camera failure"); }
                fov = value;
            }
        }
    }
}

public class CameraController
{
    public Camera camera = new Camera();
    public Camera m_uiCamera = new Camera();
    public bool undergroundMode;
    public object GetComponent(Type type) { return type == typeof(Camera) ? camera : null; }
}
public class InfoTool : UnityEngine.Object { public object SelectedObject; }
public class UICamera : Component { public LayerMask eventReceiverMask = 15; }
public static class SettingsManager { public static object inputStealer; }
public class TerrainManager { public float height; public float SampleFinalHeight(Vector3 point) { return height; } }
public class GameState
{
    public ObjectManager m_objectManager = new ObjectManager();
    public TerrainManager m_terrainManager = new TerrainManager();
}
public static partial class CIM2PovCameraV1
{

    private static void RoofDraw(GameState state, Camera camera, object model) { }
    private static void RoofRelease() { }

}
public class ObjectManager { public void NeedUpdate(object data) { } }
public class DepotData { public class Vehicle { public int m_condition; public LineData.Vehicle m_lineVehicle; } }
public class LineData : ObjectData
{
    public class Vehicle { public VehicleData m_vehicle; public LineData m_line; public int m_nextStopIndex; public DepotData.Vehicle m_depotVehicle; }
    public class Stop { public object m_stop; }
    public Stop[] m_stops;
    public int m_number;
    public string m_name, m_id;
    public LineData m_type;
    public Color m_defaultColor;
}
public class BuildingData : ObjectData { }
public class PathManager { public class Segment { } }
public class TransportPathSegment : PathManager.Segment { public LineData m_line; public int m_stopIndex; }
public class CitizenData
{
    public enum Status { Walking, InitDriving, WalkDriving, Driving, InitTransport, WalkTransport, Transport, Removed }
    public class PathData { public PathManager.Segment[] m_path; }
    public PathData m_transportPath;
    public BuildingData m_sourceLocation, m_targetLocation;
    public int m_transportIndex;
    public Status m_status;
    public GameState m_gameState;
    public CharacterData m_character;
    public VehicleData m_car;
    public LineData.Vehicle m_currentTransport;
}
public class VehicleData : ModelData
{
    public enum ErrorState { Normal, Deleted, FatalError }
    public ErrorState m_errorState;
    public GameState m_gameState;
    public VehicleObject m_gameObject;
    public bool m_rotated;
}
public class CharacterData : ModelData
{
    public enum ErrorState { Normal, Deleted, FatalError }
    public ErrorState m_errorState;
    public GameState m_gameState;
    public object m_owner;
    public CharacterObject m_gameObject;
}
public static class FixedMath { public static int VectorLength3D(Vector3 v) { return 0; } public static float FixedToFloat(int v) { return v / 1000f; } }
public class GeneratedVehicleInfo { public int m_length = 10000, m_height = 3000; }
public class VehicleObject
{
    public Transform transform = new Transform();
    public VehicleData m_vehicleData;
    public GeneratedVehicleInfo m_generatedInfo = new GeneratedVehicleInfo();
}
public class CharacterObject
{
    public Transform transform = new Transform();
    public CharacterData m_characterData;
}

public static class PovHarness
{
    static readonly CameraController owner = new CameraController();
    static readonly Camera camera = owner.camera;
    static readonly GameState state = new GameState();
    static readonly Vector3 original = new Vector3(-11, 30, 90);
    static readonly Vector3 east = new Vector3(1, 0, 0);
    static readonly InfoTool info = new InfoTool();

    static void Expect(Vector3 eye, Vector3 heading, bool active, string label)
    {
        if (!((camera.transform.position + -eye).sqrMagnitude < 0.000001f &&
              (camera.transform.forward + -heading).sqrMagnitude < 0.000001f &&
              camera.nearClipPlane == (active ? 0.12f : 2f) &&
              camera.fieldOfView == (active ? 72f : 45f)))
            throw new Exception("Unexpected camera: " + label + " at frame " + Time.frameCount);
    }
    static void Original(string label) { Expect(original, -east, false, label); }
    static void End()
    {
        Pov.After(owner);
        Original("restore after rendering");
    }
    static void Frame(bool key = false, object focus = null)
    {
        ++Time.frameCount;
        Input.down = key;
        Pov.Before(owner, state, focus);
    }

    public static void Main()
    {
        Pov.CheckHud(owner);
        camera.transform.position = original;
        camera.transform.rotation = Quaternion.LookRotation(-east, Vector3.up);
        UnityEngine.Object.selected = info;
        VehicleData bus = new VehicleData { m_gameState = state };
        bus.m_gameObject = new VehicleObject { m_vehicleData = bus };
        bus.m_gameObject.transform.position = new Vector3(7, 0, 3);
        LineData.Vehicle line = new LineData.Vehicle { m_vehicle = bus };
        CharacterData walker = new CharacterData { m_gameState = state };
        walker.m_gameObject = new CharacterObject { m_characterData = walker };
        walker.m_gameObject.transform.rotation = Quaternion.LookRotation(new Vector3(1,1,0), Vector3.up);
        CitizenData citizen = new CitizenData { m_gameState = state, m_character = walker };
        walker.m_owner = citizen;
        info.SelectedObject = walker;

        Input.control = false;
        Frame(true);
        Original("unmodified F7");
        Input.control = true;
        Frame(true, bus);
        Vector3 onFoot = new Vector3(0.36f, 1.58f, 0);
        Expect(onFoot, east, true, "selection takes priority, level walking camera");
        Pov.Before(owner, state, bus);
        Expect(onFoot, east, true, "duplicate callback does not toggle twice");
        End();

        ++Time.frameCount;
        Pov.BeginVisibility(new ObjectManager());
        Original("foreign world");
        Pov.BeginVisibility(state.m_objectManager);
        Expect(onFoot, east, true, "previous frame culling");
        Pov.EndVisibility();
        Original("visibility restore");
        ++Time.frameCount;
        Pov.BeginVisibility(state.m_objectManager);
        Original("stale culling pose");

        citizen.m_status = CitizenData.Status.WalkTransport;
        citizen.m_currentTransport = line;
        Frame();
        Expect(onFoot, east, true, "pending vehicle does not board early");
        End();
        citizen.m_status = CitizenData.Status.Transport;
        citizen.m_currentTransport = line;
        Frame();
        Vector3 nose = new Vector3(7, 2.16f, 8.18f);
        Expect(nose, Vector3.forward, true, "board while walker still present");
        citizen.m_character = null;
        End();
        bus.m_rotated = true;
        Frame();
        Expect(new Vector3(7, 2.16f, -2.18f), -Vector3.forward, true, "reversed unit");
        End();
        bus.m_rotated = false;
        citizen.m_status = CitizenData.Status.InitTransport;
        for (int i = 0; i < 16; i++) { Frame(); Original("alighting gap"); }
        citizen.m_character = walker;
        citizen.m_status = CitizenData.Status.WalkTransport;
        Frame();
        Expect(onFoot, east, true, "walk again after alighting");
        End();
        citizen.m_status = CitizenData.Status.Driving;
        citizen.m_car = bus;
        Frame();
        Expect(nose, Vector3.forward, true, "private vehicle");
        End();
        Frame(true);
        Original("toggle off");
        citizen.m_status = CitizenData.Status.Transport;
        Frame(true);
        Expect(nose, Vector3.forward, true, "re-enter transit from citizen");
        Pov.Leave(owner);
        Original("exit during render");

        info.SelectedObject = null;
        Frame(true, new DepotData.Vehicle { m_lineVehicle = line });
        Expect(nose, Vector3.forward, true, "depot focus");
        End();
        Frame(true);
        Original("exit depot");
        info.SelectedObject = bus;
        Frame(true);
        Expect(nose, Vector3.forward, true, "direct vehicle");
        End();
        bus.m_gameObject.transform.position.x = float.NaN;
        Frame();
        Original("invalid coordinate");
        bus.m_gameObject.transform.position.x = 7;
        bus.m_gameObject.m_vehicleData = new VehicleData();
        for (int i = 0; i < 15; i++)
        {
            Frame();
            Original("pooled object reused");
        }
        bus.m_gameObject.m_vehicleData = bus;
        Frame();
        Original("lost target stays detached");

        camera.failOnce = true;
        Frame(true);
        if (camera.failOnce) throw new Exception("failure injection missed");
        Original("partial apply rollback");
        Frame();
        Original("failure cancels tracking");
        walker.m_owner = null;
        info.SelectedObject = walker;
        Frame(true);
        Expect(onFoot, east, true, "direct character");
        End();
        Pov.Before(owner, new GameState(), null);
        Original("world replaced");
        Frame();
        Original("previous target forgotten");
        info.SelectedObject = bus;
        state.m_terrainManager.height = 5;
        Input.mouse = 36f;
        Frame(true);
        Expect(nose, Vector3.forward, true, "mouse dormant until opted in");
        if (!owner.undergroundMode || camera.clearFlags != CameraClearFlags.SolidColor ||
            camera.tilt.enabled || camera.fog.enabled || owner.m_uiCamera.enabled ||
            QualitySettings.masterTextureLimit != 0 || QualitySettings.lodBias < 1.5f ||
            QualitySettings.anisotropicFiltering != AnisotropicFiltering.ForceEnable ||
            camera.cullingMask != 55 || owner.m_uiCamera.events.eventReceiverMask.value != 0 ||
            !Pov.MotionConsumesInput(owner)) throw new Exception("overlay isolation");
        End();
        if (camera.clearFlags != CameraClearFlags.Skybox) throw new Exception("sky restoration");
        Input.free = true;
        Frame();
        End();
        Input.free = false;
        Frame();
        Expect(nose, east, true, "manual turn");
        End();
        Input.mouse = 0;
        Input.wheel = 0.1f;
        Frame();
        if (camera.fieldOfView != 68f) throw new Exception("zoom");
        End();
        Input.shift = true;
        Frame();
        if (Math.Abs(camera.transform.position.y - 2.31f) > 0.001f) throw new Exception("height");
        End();
        Input.home = true;
        Input.shift = false;
        Input.wheel = 0;
        state.m_terrainManager.height = 0;
        Frame();
        Expect(nose, Vector3.forward, true, "home reset");
        if (owner.undergroundMode || !camera.fog.enabled) throw new Exception("surface recovery");
        End();
        Input.home = false;
        bus.m_gameObject.transform.rotation = Quaternion.LookRotation(east, Vector3.up);
        Frame();
        if (!(camera.transform.forward.z > 0 && camera.transform.forward.x > 0))
            throw new Exception("missing smoothing");
        Pov.Leave(owner);
        Original("focus loss");
        if (!camera.tilt.enabled || !owner.m_uiCamera.enabled || camera.cullingMask != 63 ||
            QualitySettings.masterTextureLimit != 1 || QualitySettings.lodBias != 1f ||
            QualitySettings.anisotropicFiltering != AnisotropicFiltering.Disable ||
            owner.m_uiCamera.events.eventReceiverMask.value != 15 || Pov.MotionConsumesInput(owner))
            throw new Exception("overlay restoration");
        Console.WriteLine("POV pose, selection, visibility and rollback checks passed");
    }
}
