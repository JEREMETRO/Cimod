using System;
using UnityEngine;

public static partial class CIM2PovCameraV1
{
    private const string DetailName = "CIM2 POV View";
    private static int escapeFrame = -1;

    private static readonly System.Collections.ArrayList detailPanels = new System.Collections.ArrayList();
    private static Texture2D detailTexture;
    private static Material detailMaterial;

    // Side elevation of a camcorder. Rasterize at 4x for the sloping lens
    // and rounded body, preserving transparent margins in the native button.
    private static Color CameraPixel(float x, float y)
    {
        float dx = Mathf.Max(0, Mathf.Abs(x - 6.5f) - 4.5f);
        float dy = Mathf.Max(0, Mathf.Abs(y - 8) - 3.75f);
        bool body = dx*dx + dy*dy <= 2.25f;
        float slope = 2.25f + (x - 13.5f)*0.61f;
        bool lens = x >= 13.5f && x < 19.5f && Mathf.Abs(y - 8) < slope;
        if (!body && !lens) return new Color(0.72f, 0.92f, 1f, 0);
        if (body && x > 2.3f && x < 5.1f && y > 9.2f && y < 10.8f)
            return new Color(0.14f, 0.42f, 0.62f);
        float edge = body ? 5.25f : slope;
        if (y > 8 + edge - 1.2f || lens && x >= 18.5f) return new Color(0.96f, 1, 1);
        if (y < 8 - edge + 1.2f) return new Color(0.17f, 0.43f, 0.61f);
        float t = Mathf.Clamp01((y - 3)/10);
        return new Color(0.35f + 0.46f*t, 0.72f + 0.23f*t, 0.92f + 0.08f*t);
    }

    private static void CameraIcon(SelectionPanel panel, Transform button)
    {
        Transform label = button.Find("Label");
        UISprite original = label.GetComponent(typeof(UISprite)) as UISprite;
        if (detailMaterial == null)
        {
            detailTexture = new Texture2D(80, 64, TextureFormat.RGBA32, true);
            detailTexture.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 80; x++)
                    detailTexture.SetPixel(x, y, CameraPixel((x + 0.5f)/4, (y + 0.5f)/4));
            detailTexture.Apply(true, true);
            detailMaterial = new Material(original.material);
            detailMaterial.name = "CIM2 POV Camera";
            detailMaterial.mainTexture = detailTexture;
        }
        original.enabled = false;
        GameObject lens = new GameObject("Camera Icon");
        lens.layer = label.gameObject.layer;
        lens.transform.parent = button;
        lens.transform.localRotation = label.localRotation;
        lens.transform.localPosition = label.localPosition;
        lens.transform.localScale = new Vector3(20, 16, 1);
        UITexture icon = lens.AddComponent(typeof(UITexture)) as UITexture;
        icon.pivot = UIWidget.Pivot.Center;
        icon.depth = original.depth;
        icon.material = detailMaterial;
        detailPanels.Add(panel);
    }

    public static void DetailRelease(SelectionPanel panel)
    {
        detailPanels.Remove(panel);
        if (detailPanels.Count != 0) return;
        if (detailMaterial != null) UnityEngine.Object.Destroy(detailMaterial);
        if (detailTexture != null) UnityEngine.Object.Destroy(detailTexture);
        detailMaterial = null;
        detailTexture = null;
    }

    private static void CameraTooltip(GameObject clone)
    {
        Tooltip tip = clone.GetComponent(typeof(Tooltip)) as Tooltip;
        if (tip == null) tip = clone.AddComponent(typeof(Tooltip)) as Tooltip;
        tip.SetObject(null);
        tip.m_eventTarget = null;
        tip.m_eventName = "OnShowTooltip";
        tip.m_texture = null;
        tip.m_align = UIWidget.Pivot.BottomLeft;
        tip.m_avoidCollider = true;
        tip.m_tooltipText = HudIsChinese() ? "第一人称视角" : "First-person view";
    }

    // Reserve the slot immediately left of Center. Refresh lays out all the
    // remaining buttons relative to this offset on every change of page.
    public static float DetailSpacing(SelectionPanel panel)
    {
        GameObject clone = null;
        try
        {
            Transform center = panel.m_centerButton.transform;
            Transform existing = center.parent.Find(DetailName);
            object item = panel.m_object;
            bool supported = item is CitizenData || item is VehicleData || item is CharacterData ||
                             item is LineData.Vehicle || item is DepotData.Vehicle;
            if (existing != null)
            {
                if (existing.gameObject.activeSelf != supported)
                    existing.gameObject.SetActive(supported);
                if (supported) CameraTooltip(existing.gameObject);
                return supported ? 60 : 30;
            }
            if (!supported) return 30;
            clone = (GameObject)UnityEngine.Object.Instantiate(center.gameObject);
            clone.name = DetailName;
            Transform button = clone.transform;
            button.parent = center.parent;
            button.localScale = center.localScale;
            button.localRotation = center.localRotation;
            Vector3 position = center.localPosition;
            position.x -= 30;
            button.localPosition = position;
            Checkbox check = clone.GetComponent(typeof(Checkbox)) as Checkbox;
            check.functionName = String.Empty;
            check.parameter = String.Empty;
            check.option = false;
            check.ForceChecked(false);
            check.eventReceiver = panel.gameObject;
            check.functionName = "OnCimodPov";
            CameraIcon(panel, button);
            CameraTooltip(clone);
            return 60;
        }
        catch (Exception e)
        {
            if (clone != null)
            {
                DetailRelease(panel);
                UnityEngine.Object.Destroy(clone);
            }
            Debug.LogWarning("Cimod POV button: " + e);
            return 30;
        }
    }

    public static void DetailClick(SelectionPanel panel, bool pressed)
    {
        if (!pressed || panel == null) return;
        Transform button = panel.m_centerButton.transform.parent.Find(DetailName);
        if (button == null) return;
        Checkbox check = button.GetComponent(typeof(Checkbox)) as Checkbox;
        check.ForceChecked(false);
        if (panel.m_object != null && target == null) Toggle(panel.m_object);
    }

    public static bool ConsumeEscape(KeyCode key)
    {
        if (key != KeyCode.Escape) return false;
        if (escapeFrame == Time.frameCount) return true;
        if (target == null || !Input.GetKeyDown(KeyCode.Escape)) return false;
        escapeFrame = Time.frameCount;
        Toggle(null);
        return true;
    }
}
