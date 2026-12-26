using System;
using UnityEngine;

public static partial class CIM2PovCameraV1
{
    private const string HudKey = "CIM2.Modifier.PovHud";
    private const string HudControl = "CIM2 POV Checkbox";
    private const int Speed = 1, Road = 2, Route = 4, Stop = 8, Riders = 16, Capacity = 32,
                      Condition = 64, Shortcuts = 128, Origin = 256, Destination = 512,
                      Mode = 1024, Journey = 2048, AllFields = 4095;
    private static int hudEnabled = -1, hudFields = AllFields;
    private static readonly string[] hudEnglish = { "Speed", "Road", "Line", "Next / Exit",
        "Passengers", "Capacity", "Cond. / Status", "Shortcuts", "Origin", "Destination", "Travel mode", "Itinerary" };
    private static readonly string[] hudZh = { "速度", "道路", "线路", "下一站/目的站", "乘客人数", "载客容量", "车况/状态", "快捷键", "起始点", "目的地", "出行方式", "乘车路线" };

    private static bool HudEnabled()
    {
        if (hudEnabled < 0)
        {
            try
            {
                hudEnabled = PlayerPrefs.GetInt(HudKey, 1);
                int mask = PlayerPrefs.GetInt(HudKey + ".FieldsV2", -1);
                hudFields = mask >= 0 ? mask & AllFields :
                    (PlayerPrefs.GetInt(HudKey + ".Fields", 255) & 255) | (AllFields ^ 255);
            }
            catch (Exception) { hudEnabled = 1; hudFields = AllFields; }
        }
        return hudEnabled != 0;
    }

    private static bool Show(int field) { return (hudFields & field) != 0; }

    private static bool HudIsChinese()
    {
        string code = (Locale.GetCurrentLocaleCode() ?? "").ToLowerInvariant();
        return code.StartsWith("zh") || code.StartsWith("cn") || code.StartsWith("ch");
    }

    private static string HudRow(int index)
    {
        return index < 0 ? HudControl : HudControl + " " + index;
    }

    // The draft lives on the dialog. Switching tabs must neither commit nor
    // discard the choice. Cancel simply destroys the rows with the dialog.
    public static void HudAttach(SettingsDialog dialog)
    {
        if (dialog.m_selectedPage != 3) return;
        GameObject clone = null;
        try
        {
            Transform page = dialog.m_pages[3].transform;
            Transform source = page.Find("Tutorial Checkbox");
            bool chinese = HudIsChinese();
            bool enabled = HudEnabled();
            Transform header = page.Find("CIM2 POV Heading");
            if (header == null)
            {
                Transform original = source.Find("Label");
                clone = (GameObject)UnityEngine.Object.Instantiate(original.gameObject);
                clone.name = "CIM2 POV Heading";
                header = clone.transform;
                header.parent = page;
                header.localRotation = original.localRotation;
                header.localScale = original.localScale;
                header.localPosition = new Vector3(0, 156, source.localPosition.z);
                UILocalize translation = clone.GetComponent(typeof(UILocalize)) as UILocalize;
                if (translation != null)
                {
                    translation.enabled = false;
                    UnityEngine.Object.Destroy(translation);
                }
            }
            UILabel title = header.GetComponent(typeof(UILabel)) as UILabel;
            title.text = chinese ? "第一人称信息栏" : "First-person info bar";
            title.color = new Color(0.42f, 0.9f, 1f);
            for (int i = -1; i < hudEnglish.Length; i++)
            {
                clone = null;
                string name = HudRow(i);
                Transform row = page.Find(name);
                if (row == null)
                {
                    clone = (GameObject)UnityEngine.Object.Instantiate(source.gameObject);
                    clone.name = name;
                    row = clone.transform;
                    row.parent = page;
                    row.localRotation = source.localRotation;
                    row.localScale = source.localScale;
                    Vector3 position = source.localPosition;
                    if (i < 0) position.y = page.Find("Bright Night Checkbox").localPosition.y - 40;
                    else
                    {
                        position.x = 110 + (i % 2) * 138;
                        position.y = 129 - (i / 2) * 24;
                        BoxCollider hit = clone.GetComponent(typeof(BoxCollider)) as BoxCollider;
                        hit.size = new Vector3(134, 24, 0);
                        hit.center = new Vector3(-45, 0, 0);
                    }
                    row.localPosition = position;
                    Checkbox check = clone.GetComponentInChildren(typeof(Checkbox)) as Checkbox;
                    check.functionName = String.Empty;
                    check.eventReceiver = null;
                    check.startsChecked = i < 0 ? enabled : Show(1 << i);
                    check.ForceChecked(check.startsChecked);
                    UILocalize translate = row.Find("Label").GetComponent(typeof(UILocalize)) as UILocalize;
                    if (translate != null)
                    {
                        translate.enabled = false;
                        UnityEngine.Object.Destroy(translate);
                    }
                }
                UILabel label = row.Find("Label").GetComponent(typeof(UILabel)) as UILabel;
                label.text = i < 0 ? (chinese ? "显示第一人称信息栏" : "Show first-person info bar")
                    : (chinese ? hudZh[i] : hudEnglish[i]);
            }
        }
        catch (Exception error)
        {
            if (clone != null) UnityEngine.Object.Destroy(clone);
            Debug.LogWarning("Cimod POV settings: " + error);
        }
    }

    public static void HudCommit(SettingsDialog dialog)
    {
        try
        {
            Transform page = dialog.m_pages[3].transform;
            if (page.Find(HudControl) == null) return;
            HudAttach(dialog);
            int value = 0, mask = 0;
            for (int i = -1; i < hudEnglish.Length; i++)
            {
                Transform row = page.Find(HudRow(i));
                if (row == null) return;
                Checkbox check = row.Find("Active Box").GetComponent(typeof(Checkbox)) as Checkbox;
                if (!check.isChecked) continue;
                if (i < 0) value = 1;
                else mask |= 1 << i;
            }
            if (value == hudEnabled && mask == hudFields) return;
            PlayerPrefs.SetInt(HudKey, value);
            PlayerPrefs.SetInt(HudKey + ".FieldsV2", mask);
            PlayerPrefs.Save();
            hudEnabled = value;
            hudFields = mask;
            HudExit();
        }
        catch (Exception error) { Debug.LogWarning("Cimod POV save: " + error); }
    }
}
