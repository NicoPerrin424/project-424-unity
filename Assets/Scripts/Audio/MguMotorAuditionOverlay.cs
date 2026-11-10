#if UNITY_EDITOR
using UnityEngine;
using Perrinn424;

public interface IMguMotorAuditionControls
{
    bool IsRevisedEnabled { get; }
    float CurrentPitch { get; }
    float CurrentGearTexture { get; }
    MguSoundDynamics CurrentDynamics { get; }
    bool HasUnsavedSettings { get; }
    void SetRevisedEnabled(bool enabled);
    void SetPitch(float value);
    void SetGearTexture(float value);
    void SetDynamics(MguSoundDynamics value);
    void SaveProjectSettings();
}

// Attached only by the Editor audition helper during Play Mode; never saved or built.
public sealed class MguMotorAuditionOverlay : MonoBehaviour
{
    [System.NonSerialized] public IMguMotorAuditionControls controls;
    GUIStyle button, label;
    string saveError;

    bool volumePage;

    void OnGUI()
    {
        if (controls == null) return;
        if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.F8)
        {
            controls.SetRevisedEnabled(!controls.IsRevisedEnabled);
            Event.current.Use();
        }
        if (button == null)
        {
            button = new GUIStyle(GUI.skin.button) { fontSize = 15 };
            label = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft };
        }
        bool revised = controls.IsRevisedEnabled;
        float width = Mathf.Min(480, Screen.width - 24);
        float x = (Screen.width - width) / 2;
        bool wrapSave = width < 360;
        button.fontSize = width < 300 ? 12 : 15;
        float y = Mathf.Max(12, Screen.height - (wrapSave ? 272 : 220) - (saveError == null ? 0 : 28));
        float tabWidth = 76;
        float half = (width - tabWidth - 16) / 2;
        DrawMode(new Rect(x, y, half, 44), "2025", !revised, false);
        DrawMode(new Rect(x + half + 8, y, half, 44), "2026", revised, true);
        if (GUI.Button(new Rect(x + width - tabWidth, y, tabWidth, 44), volumePage ? "Tone" : "Volume", button))
            volumePage = !volumePage;
        y += 52;
        if (volumePage)
        {
            var dynamics = controls.CurrentDynamics;
            var next = dynamics;
            next.powerVolume = DrawAdjustment(x, y, width, "Power", dynamics.powerVolume, 0, 2);
            y += 52;
            next.regenVolume = DrawAdjustment(x, y, width, "Regen", dynamics.regenVolume, 0, 2);
            y += 52;
            next.torqueResponse = DrawAdjustment(x, y, wrapSave ? width : width - 96, "Torque curve", dynamics.torqueResponse, .25f, 2);
            if (!next.Equals(dynamics)) controls.SetDynamics(next);
        }
        else
        {
            float pitch = controls.CurrentPitch;
            float nextPitch = DrawAdjustment(x, y, width, "Pitch", pitch,
                MguMotorSoundSettings.MinPitch, MguMotorSoundSettings.MaxPitch);
            if (Mathf.Abs(nextPitch - pitch) > .004f) controls.SetPitch(nextPitch);
            y += 52;
            float texture = controls.CurrentGearTexture;
            float nextTexture = DrawAdjustment(x, y, width, "Gear texture", texture, 0, 1);
            if (Mathf.Abs(nextTexture - texture) > .004f) controls.SetGearTexture(nextTexture);
            y += 52;
        }
        float saveX = wrapSave ? x + (width - 88) / 2 : x + width - 88;
        float saveY = wrapSave ? y + 52 : y;
        bool enabled = GUI.enabled;
        GUI.enabled = enabled && controls.HasUnsavedSettings;
        if (GUI.Button(new Rect(saveX, saveY, 88, 44), new GUIContent(
            controls.HasUnsavedSettings ? "Save" : "Saved", "Save pitch, gear texture, power/regen levels and torque curve to the project"), button))
        {
            try { controls.SaveProjectSettings(); saveError = null; }
            catch (System.Exception ex) { saveError = "Could not save sound settings. Check the Console."; Debug.LogException(ex); }
        }
        GUI.enabled = enabled;
        if (saveError != null) GUI.Label(new Rect(x, saveY + 46, width, 24), saveError, label);
    }

    float DrawAdjustment(float x, float y, float width, string name, float value, float min, float max)
    {
        float labelWidth = Mathf.Min(128, width - 104);
        GUI.Label(new Rect(x, y, labelWidth, 44), new GUIContent(name + " " + Mathf.RoundToInt(value * 100) + "%",
            name == "Torque curve" ? "100% is linear. Lower makes partial torque louder; higher makes it quieter. Applies to 2026 sound." : "Applies to 2026 sound."), label);
        float minusX = x + labelWidth + 8;
        float plusX = width >= 360 ? x + width - 44 : minusX + 52;
        float next = value;
        if (GUI.Button(new Rect(minusX, y, 44, 44), new GUIContent("−", "Lower " + name.ToLowerInvariant() + " by 1%"), button))
            next = value - .01f;
        if (width >= 360)
            next = GUI.HorizontalSlider(new Rect(minusX + 52, y + 14, plusX - minusX - 60, 30), next, min, max);
        if (GUI.Button(new Rect(plusX, y, 44, 44), new GUIContent("+", "Raise " + name.ToLowerInvariant() + " by 1%"), button))
            next = value + .01f;
        return Mathf.Clamp(Mathf.Round(next * 100) / 100, min, max);
    }

    void DrawMode(Rect rect, string text, bool selected, bool revised)
    {
        Color previous = GUI.backgroundColor;
        GUI.backgroundColor = selected ? new Color(.25f, .65f, .95f) : Color.gray;
        button.fontStyle = selected ? FontStyle.Bold : FontStyle.Normal;
        if (GUI.Button(rect, new GUIContent(selected ? "✓ " + text : text,
            "Switch powertrain sound without restarting. F8 also toggles."), button))
            controls.SetRevisedEnabled(revised);
        GUI.backgroundColor = previous;
    }
}
#endif
