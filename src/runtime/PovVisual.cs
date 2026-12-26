using System;
using UnityEngine;

public static partial class CIM2PovCameraV1
{
    private static CameraController visualOwner;
    private static Camera visualCamera;
    private static Camera visualUi;
    private static UICamera visualEvents;
    private static LayerMask visualReceiverMask;
    private static bool visualUiEnabled;
    private static int visualLayers;
    private static int visualOriginalLayers;
    private static bool visualOriginalMode;
    private static bool visualUnderground;
    private static Behaviour visualFog;
    private static bool fogWasEnabled;
    private static bool tunnelClear;
    private static CameraClearFlags clearFlags;
    private static Color clearColor;

    private static void RestoreBackground()
    {
        if (!tunnelClear) return;
        tunnelClear = false;
        if (visualCamera == null) return;
        visualCamera.clearFlags = clearFlags;
        visualCamera.backgroundColor = clearColor;
    }
    private static Behaviour[] visualEffects;
    private static bool[] visualEnabled;
    private static bool visualQualityActive;
    private static AnisotropicFiltering visualFiltering;
    private static int visualTextureLimit;
    private static float visualLod;

    private static void VisualQualityEnter()
    {
        // These are process-wide Unity overrides, not persisted game settings.
        // Changing mip limits can reload textures. Only write on transitions.
        visualFiltering = QualitySettings.anisotropicFiltering;
        visualTextureLimit = QualitySettings.masterTextureLimit;
        visualLod = QualitySettings.lodBias;
        visualQualityActive = true;
        if (visualFiltering != AnisotropicFiltering.ForceEnable)
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
        if (visualTextureLimit > 0) QualitySettings.masterTextureLimit = 0;
        // One step above CIM2's minimum (1 + 0.5 * lodDistance).
        if (visualLod < 1.5f) QualitySettings.lodBias = 1.5f;
    }

    private static void VisualQualityExit()
    {
        if (!visualQualityActive) return;
        visualQualityActive = false;
        // Do not overwrite a new value applied independently by SettingsDialog.
        try
        {
            if (visualFiltering != AnisotropicFiltering.ForceEnable &&
                QualitySettings.anisotropicFiltering == AnisotropicFiltering.ForceEnable)
                QualitySettings.anisotropicFiltering = visualFiltering;
        }
        catch (Exception) { }
        try
        {
            if (visualTextureLimit > 0 && QualitySettings.masterTextureLimit == 0)
                QualitySettings.masterTextureLimit = visualTextureLimit;
        }
        catch (Exception) { }
        try
        {
            if (visualLod < 1.5f && QualitySettings.lodBias == 1.5f)
                QualitySettings.lodBias = visualLod;
        }
        catch (Exception) { }
    }

    private static int VisualLayer(string name)
    {
        int index = LayerMask.NameToLayer(name);
        return index < 0 ? 0 : 1 << index;
    }

    private static void VisualEnter(CameraController owner, GameState state, Camera camera, object model)
    {
        if (owner != visualOwner || camera != visualCamera || owner.m_uiCamera != visualUi)
        {
            VisualExit();
            // Match the native HUD toggle. Do not deactivate the NGUI tree or
            // change the registered camera mask used by the HiDPI component.
            Camera ui = owner.m_uiCamera;
            UICamera events = ui == null ? null : ui.GetComponent(typeof(UICamera)) as UICamera;
            visualUiEnabled = ui != null && ui.enabled;
            if (events != null) visualReceiverMask = events.eventReceiverMask;
            visualLayers = VisualLayer("HUD") | VisualLayer("Trees") | VisualLayer("Buildings");
            visualOriginalLayers = camera.cullingMask & visualLayers;
            visualOriginalMode = owner.undergroundMode;
            visualUnderground = visualOriginalMode;
            visualOwner = owner;
            visualCamera = camera;
            visualUi = ui;
            visualEvents = events;
            VisualQualityEnter();

            // Only touch effects on this world camera. Keep the game's
            // shadow, reflection and UI controllers running.
            Component[] components = camera.GetComponents(typeof(Behaviour));
            visualEffects = new Behaviour[components.Length];
            visualEnabled = new bool[components.Length];
            for (int i = 0; i < components.Length; i++)
            {
                Behaviour effect = components[i] as Behaviour;
                if (effect == null) continue;
                string name = effect.GetType().Name;
                if (name == "Fog")
                {
                    visualFog = effect;
                    fogWasEnabled = effect.enabled;
                    continue;
                }
                if (name != "TiltShift" && name != "DepthOfField34" &&
                    name != "DepthOfFieldScatter" && name != "BloomAndLensFlares" &&
                    name != "GlowEffect" && name != "FlareLayer") continue;
                visualEffects[i] = effect;
                visualEnabled[i] = effect.enabled;
            }
        }
        if (visualUi != null && visualUi != camera && visualUi.enabled) visualUi.enabled = false;
        if (visualEvents != null) visualEvents.eventReceiverMask = 0;
        for (int i = 0; i < visualEffects.Length; i++)
        {
            Behaviour effect = visualEffects[i];
            if (effect != null && effect.enabled) effect.enabled = false;
        }

        // Sample the eye, not a tunnel flag on the vehicle. This works for
        // pedestrians and partial portal crossings. Hysteresis avoids rapid
        // reflection rebuilds at changes in terrain height.
        if (state.m_terrainManager != null)
        {
            Vector3 point = camera.transform.position;
            float depth = state.m_terrainManager.SampleFinalHeight(point) - point.y;
            if (depth > 0.4f) visualUnderground = true;
            else if (depth < -0.15f) visualUnderground = false;
        }
        if (owner.undergroundMode != visualUnderground)
            owner.undergroundMode = visualUnderground;
        // CIM2 applies atmospheric scattering as a full-screen image effect.
        // It would turn even a solid background into blue sky underground.
        if (visualFog != null && fogWasEnabled && visualFog.enabled == visualUnderground)
            visualFog.enabled = !visualUnderground;
        // The native cutaway removes the terrain roof.
        if (visualUnderground) RoofDraw(state, camera, model);
        if (visualUnderground && !tunnelClear)
        {
            clearFlags = camera.clearFlags;
            clearColor = camera.backgroundColor;
            tunnelClear = true;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.035f, 0.043f, 0.053f, 1f);
        }
        int hud = VisualLayer("HUD");
        if ((camera.cullingMask & hud) != 0) camera.cullingMask &= ~hud;
    }

    private static void VisualAfter(CameraController owner)
    {
        RestoreBackground();
        // Native OnPostRender still needs the current mode to clear the
        // global shader flag. Do not switch modes on each frame boundary.
        if (owner == visualOwner && visualCamera == null) VisualExit();
    }

    private static void VisualExit()
    {
        try { RoofRelease(); } catch (Exception) { }
        try { RestoreBackground(); } catch (Exception) { }
        try { if (visualFog != null && fogWasEnabled) visualFog.enabled = true; }
        catch (Exception) { }
        visualFog = null;
        VisualQualityExit();
        // Unity can destroy one component before the rest during scene exits.
        // A failed restoration must not prevent recovery of the remaining UI.
        try { if (visualUi != null) visualUi.enabled = visualUiEnabled; }
        catch (Exception) { }
        try { if (visualEvents != null) visualEvents.eventReceiverMask = visualReceiverMask; }
        catch (Exception) { }
        if (visualEffects != null)
        {
            for (int i = 0; i < visualEffects.Length; i++)
            {
                try
                {
                    if (visualEffects[i] != null && visualEffects[i].enabled != visualEnabled[i])
                        visualEffects[i].enabled = visualEnabled[i];
                }
                catch (Exception) { }
            }
        }
        try
        {
            if (visualOwner != null && visualOwner.undergroundMode != visualOriginalMode)
                visualOwner.undergroundMode = visualOriginalMode;
        }
        catch (Exception) { }
        try
        {
            if (visualCamera != null)
                visualCamera.cullingMask = (visualCamera.cullingMask & ~visualLayers) | visualOriginalLayers;
        }
        catch (Exception) { }
        visualOwner = null;
        visualCamera = null;
        visualUi = null;
        visualEvents = null;
        visualEffects = null;
        visualEnabled = null;
    }
}
