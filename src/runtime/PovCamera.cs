using System;
using UnityEngine;

// Optional world-view overlay. Never write the controller's animation targets,
// any simulation positions, the selection or the transforms of pooled models.
public static partial class CIM2PovCameraV1
{
    private static CameraController activeOwner;
    private static WeakReference target;
    private static WeakReference world;
    private static int toggleFrame = -1;
    private static int viewFrame = -1;
    private static int missingFrames;
    private static Camera view;
    private static Vector3 eye;
    private static Quaternion heading;

    private static Camera saved;
    private static Vector3 position;
    private static Quaternion rotation;
    private static float near;
    private static float fov;
    private static bool visibilityPass;

    private static void EndView()
    {
        if (object.ReferenceEquals(activeOwner, null)) return;
        activeOwner = null;
        view = null;
        viewFrame = -1;
        try { HudExit(); } catch (Exception) { }
        try { VisualExit(); } catch (Exception) { }
        try { MotionReset(); } catch (Exception) { }
    }

    public static void Leave(CameraController owner)
    {
        if (!object.ReferenceEquals(owner, activeOwner)) return;
        Restore();
        Toggle(null);
    }

    private static void Toggle(object candidate)
    {
        EndView();
        CharacterData actor = candidate as CharacterData;
        CitizenData rider = actor == null ? null : actor.m_owner as CitizenData;
        if (rider != null && rider.m_character == actor) candidate = rider;
        target = target == null && candidate != null ? new WeakReference(candidate) : null;
        world = null;
        view = null;
        missingFrames = 0;
        viewFrame = -1;
    }

    private static object Resolve(object selection, GameState state)
    {
        CitizenData citizen = selection as CitizenData;
        if (citizen != null)
        {
            if (citizen.m_gameState != state || citizen.m_status == CitizenData.Status.Removed)
                return null;
            if (citizen.m_status == CitizenData.Status.Transport)
                selection = citizen.m_currentTransport;
            else if (citizen.m_status == CitizenData.Status.Driving)
                return citizen.m_car;
            else return citizen.m_character;
        }
        DepotData.Vehicle depot = selection as DepotData.Vehicle;
        if (depot != null) selection = depot.m_lineVehicle;
        LineData.Vehicle line = selection as LineData.Vehicle;
        return line != null ? line.m_vehicle : selection;
    }

    private static bool Sample(GameState state, object model)
    {
        VehicleData car = model as VehicleData;
        CharacterData walker = model as CharacterData;
        if (car != null && car.m_gameState == state &&
            car.m_errorState != VehicleData.ErrorState.Deleted &&
            car.m_errorState != VehicleData.ErrorState.FatalError)
        {
            // Same request as CameraController.CenterOnObject. The visual may
            // not exist yet when an item was chosen in a distant line panel.
            state.m_objectManager.NeedUpdate(car);
            VehicleObject body = car.m_gameObject;
            if (body == null || body.m_vehicleData != car) return false;
            GeneratedVehicleInfo info = body.m_generatedInfo;
            if (info == null || info.m_length <= 0 || info.m_height <= 0) return false;
            Transform tr = body.transform;
            Vector3 forward = car.m_rotated ? -tr.forward : tr.forward;
            if (!(forward.sqrMagnitude > 0.001f && forward.sqrMagnitude < 2f)) return false;
            // VehicleData.Raycast treats the rendered origin as the midpoint.
            float nose = FixedMath.FixedToFloat(info.m_length) * 0.5f + 0.18f;
            float height = Mathf.Clamp(FixedMath.FixedToFloat(info.m_height) * 0.72f, 0.8f, 4f);
            eye = tr.position + forward * nose + tr.up * height;
            heading = Quaternion.LookRotation(forward, Vector3.up);
        }
        else if (walker != null && walker.m_gameState == state &&
                 walker.m_errorState != CharacterData.ErrorState.Deleted &&
                 walker.m_errorState != CharacterData.ErrorState.FatalError)
        {
            state.m_objectManager.NeedUpdate(walker);
            CharacterObject body = walker.m_gameObject;
            if (body == null || body.m_characterData != walker) return false;
            Transform tr = body.transform;
            Vector3 forward = tr.forward;
            forward.y = 0f;
            if (!(forward.sqrMagnitude > 0.001f && forward.sqrMagnitude < 2f)) return false;
            heading = Quaternion.LookRotation(forward, Vector3.up);
            eye = tr.position + Vector3.up * 1.58f + heading * Vector3.forward * 0.36f;
        }
        else return false;

        // Reject non-finite coordinates before touching Unity's culling matrix.
        return eye.sqrMagnitude < float.MaxValue && (heading * Vector3.forward).sqrMagnitude < 2f;
    }

    private static void Apply(Camera camera, bool visibility)
    {
        Transform tr = camera.transform;
        position = tr.position;
        rotation = tr.rotation;
        near = camera.nearClipPlane;
        fov = camera.fieldOfView;
        visibilityPass = visibility;
        saved = camera;
        tr.position = eye;
        tr.rotation = heading;
        camera.nearClipPlane = 0.12f;
        camera.fieldOfView = MotionFov();
    }

    private static void Restore()
    {
        Camera camera = saved;
        saved = null;
        visibilityPass = false;
        try
        {
            if (camera == null) return;
            Transform tr = camera.transform;
            tr.position = position;
            tr.rotation = rotation;
            camera.nearClipPlane = near;
            camera.fieldOfView = fov;
        }
        catch (Exception) { Toggle(null); }
    }

    // The native division/frustum pass precedes OnPreCull. Reuse only the
    // immediately preceding valid frame from this same ObjectManager.
    public static void BeginVisibility(ObjectManager manager)
    {
        if (target == null || world == null || saved != null) return;
        try
        {
            if (view != null && view.enabled && view.gameObject.activeInHierarchy && object.ReferenceEquals(world.Target, manager) &&
                Time.frameCount - viewFrame == 1)
                Apply(view, true);
        }
        catch (Exception) { Restore(); Toggle(null); }
    }

    public static void EndVisibility()
    {
        if (visibilityPass) Restore();
    }

    public static void Before(CameraController owner, GameState state, object focus)
    {
        try
        {
            if (saved != null) Restore();
            if (state == null || state.m_objectManager == null)
            {
                Toggle(null);
                return;
            }
            int frame = Time.frameCount;
            if (toggleFrame != frame && Input.GetKeyDown(KeyCode.F7) &&
                (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
            {
                toggleFrame = frame;
                if (target != null) { Toggle(null); return; }
                InfoTool info = UnityEngine.Object.FindObjectOfType(typeof(InfoTool)) as InfoTool;
                object selection = info == null ? null : info.SelectedObject;
                Toggle(selection ?? focus);
            }
            if (target == null) return;
            if (ConsumeEscape(KeyCode.Escape)) return;
            if (world == null) world = new WeakReference(state.m_objectManager);
            object selected = target.Target;
            if (selected == null || !object.ReferenceEquals(world.Target, state.m_objectManager))
            {
                Toggle(null);
                return;
            }
            object model = Resolve(selected, state);
            CitizenData citizen = selected as CitizenData;
            bool onboard = citizen != null && citizen.m_status == CitizenData.Status.Transport;
            if (!Sample(state, model))
            {
                // Allow model promotion and boarding. No stale pose is ever
                // displayed while waiting for the next visual.
                EndView();
                bool boarding = citizen != null && (onboard || citizen.m_status == CitizenData.Status.InitTransport ||
                    citizen.m_status == CitizenData.Status.WalkTransport);
                if (++missingFrames >= (boarding ? 120 : 12)) Toggle(null);
                return;
            }
            Camera camera = owner.GetComponent(typeof(Camera)) as Camera;
            if (camera == null || camera.orthographic) { Toggle(null); return; }
            if (!object.ReferenceEquals(activeOwner, owner)) EndView();
            activeOwner = owner;
            MotionUpdate(model, camera);
            if (!(eye.sqrMagnitude < float.MaxValue && (heading * Vector3.forward).sqrMagnitude < 2f))
            {
                Toggle(null);
                return;
            }
            missingFrames = 0;
            viewFrame = frame;
            view = camera;
            Apply(camera, false);
            VisualEnter(owner, state, camera, model);
            HudUpdate(owner, state, model, citizen);
        }
        catch (Exception) { Restore(); Toggle(null); }
    }

    public static void After(CameraController owner)
    {
        if (!visibilityPass && saved != null)
        {
            try { VisualAfter(owner); }
            catch (Exception) { Toggle(null); }
            finally { Restore(); }
        }
    }
}
