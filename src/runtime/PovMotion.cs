using System;
using UnityEngine;

public static partial class CIM2PovCameraV1
{
    private static bool motionFree;
    private static float motionYaw, motionPitch, motionLift;
    private static float motionZoom = 72f;
    private static int motionFrame = -1;
    private static float motionTime;
    private static WeakReference motionSubject;
    private static Quaternion motionBase;

    // Called from the two mouse handlers only. Never skip HandleKeyEvents:
    // it also processes Esc, screenshots and the autosave component.
    public static bool MotionConsumesInput(CameraController owner)
    {
        try
        {
            if (target == null || view == null || owner == null) return false;
            int age = Time.frameCount - viewFrame;
            return age >= 0 && age <= 1 && object.ReferenceEquals(owner, activeOwner);
        }
        catch (Exception) { return false; }
    }

    private static float MotionFov() { return motionZoom; }

    private static void MotionSet(bool free, float yaw, float pitch, float lift, float fovDegrees)
    {
        motionFree = free;
        motionYaw = free ? yaw % 360f : 0f;
        motionPitch = free ? Mathf.Clamp(pitch, -80f, 80f) : 0f;
        motionLift = Mathf.Clamp(lift, -0.45f, 2.4f);
        motionZoom = Mathf.Clamp(fovDegrees, 30f, 95f);
    }

    private static void MotionReset()
    {
        MotionSet(false, 0f, 0f, 0f, 72f);
        motionFrame = -1;
        motionSubject = null;
    }

    private static void MotionInput()
    {
        if (SettingsManager.inputStealer != null) return;
        if (Input.GetKeyDown(KeyCode.Home))
        {
            MotionSet(false, 0f, 0f, 0f, 72f);
            return;
        }
        bool toggle = Input.GetKeyDown(KeyCode.F) &&
            (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));
        bool free = toggle ? !motionFree : motionFree;
        float yaw = motionYaw;
        float pitch = motionPitch;
        if (free && !toggle)
        {
            // Unity mouse axes are already per-frame displacement.
            float sensitivity = 2.5f * motionZoom / 72f;
            yaw += Input.GetAxis("Mouse X") * sensitivity;
            pitch -= Input.GetAxis("Mouse Y") * sensitivity;
        }
        float wheel = Input.GetAxis("Mouse ScrollWheel");
        bool lift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        MotionSet(free, yaw, pitch, motionLift + (lift ? wheel * 1.5f : 0f),
                  motionZoom - (lift ? 0f : wheel * 40f));
    }

    private static void MotionUpdate(object model, Camera camera)
    {
        // Keep the eye anchored to the actual front/face even on tight bends.
        // Damp only the carrier rotation, before adding manual look offsets.
        int frame = Time.frameCount;
        bool same = motionSubject != null && object.ReferenceEquals(motionSubject.Target, model)
                    && camera == view;
        if (frame != motionFrame || !same)
        {
            float now = Time.realtimeSinceStartup;
            float dt = now - motionTime;
            // Snap on reversals or long pauses instead of swinging through the vehicle.
            Vector3 difference = (motionBase * Vector3.forward) + -(heading * Vector3.forward);
            if (same && dt > 0f && dt < 0.35f && difference.sqrMagnitude < 2.5f)
                motionBase = Quaternion.Slerp(motionBase, heading, 1f - Mathf.Exp(-13f * dt));
            else
                motionBase = heading;
            if (!same) motionSubject = new WeakReference(model);
            if (motionFrame != frame) MotionInput();
            motionTime = now;
            motionFrame = frame;
        }
        eye = eye + Vector3.up * motionLift;
        heading = motionFree ? motionBase * Quaternion.Euler(motionPitch, motionYaw, 0f) : motionBase;
    }
}
