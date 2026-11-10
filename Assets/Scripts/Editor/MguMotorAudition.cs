using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Perrinn424;

// Explicit Editor authoring session; only Play Mode instances are auditioned.
[InitializeOnLoad]
public static class MguMotorAudition
{
    const string Prefix = "Perrinn424.MotorAudition.";
    const string Menu = "PERRINN 424/Development/Audio/Sound tuning";
    static MguMotorSoundSettings preset;
    static MguMotorAuditionOverlay overlay;
    static MguMotorSoundSettings Preset => preset != null ? preset : (preset = MguMotorSoundSettings.LoadProject());
    public static bool ToolEnabled => SessionState.GetBool(Prefix + "ToolEnabled", false);
    public static bool IsRevisedEnabled => SessionState.GetBool(Prefix + "Enabled", true);
    public static float SavedPitch => Preset != null ? Preset.pitchMultiplier : MguMotorSoundSettings.DefaultPitch;
    public static float SavedGearTexture => Preset != null ? Preset.gearTexture : MguMotorSoundSettings.DefaultGearTexture;
    public static MguSoundDynamics SavedDynamics => Preset != null ? Preset.dynamics.Normalized : MguSoundDynamics.Default;
    public static float CurrentPitch => SessionState.GetFloat(Prefix + "Pitch", SavedPitch);
    public static float CurrentGearTexture => SessionState.GetFloat(Prefix + "GearTexture", SavedGearTexture);
    public static MguSoundDynamics CurrentDynamics => new MguSoundDynamics {
        powerVolume = SessionState.GetFloat(Prefix + "PowerVolume", SavedDynamics.powerVolume),
        regenVolume = SessionState.GetFloat(Prefix + "RegenVolume", SavedDynamics.regenVolume),
        torqueResponse = SessionState.GetFloat(Prefix + "TorqueResponse", SavedDynamics.torqueResponse)
    }.Normalized;
    public static bool HasUnsavedPitch => Mathf.Abs(CurrentPitch - SavedPitch) > .0001f;
    public static bool HasUnsavedSettings => Preset == null || HasUnsavedPitch
        || Mathf.Abs(CurrentGearTexture - SavedGearTexture) > .0001f
        || !CurrentDynamics.Equals(SavedDynamics);

    sealed class Controls : IMguMotorAuditionControls
    {
        public bool IsRevisedEnabled => MguMotorAudition.IsRevisedEnabled;
        public float CurrentPitch => MguMotorAudition.CurrentPitch;
        public float CurrentGearTexture => MguMotorAudition.CurrentGearTexture;
        public MguSoundDynamics CurrentDynamics => MguMotorAudition.CurrentDynamics;
        public bool HasUnsavedSettings => MguMotorAudition.HasUnsavedSettings;
        public void SetRevisedEnabled(bool value) => MguMotorAudition.SetRevisedEnabled(value);
        public void SetPitch(float value) => MguMotorAudition.SetPitch(value);
        public void SetGearTexture(float value) => MguMotorAudition.SetGearTexture(value);
        public void SetDynamics(MguSoundDynamics value) => MguMotorAudition.SetDynamics(value);
        public void SaveProjectSettings() => MguMotorAudition.SaveProjectSettings();
    }
    static readonly Controls controls = new Controls();

    static MguMotorAudition()
    {
        MGUAudioUpdater.EditorEnabled += motor => {
            if (ToolEnabled && EditorApplication.isPlaying) ApplyMotor(motor);
            EditorApplication.delayCall += Apply;
        };
        EditorApplication.playModeStateChanged += state => {
            if (state == PlayModeStateChange.EnteredPlayMode) EditorApplication.delayCall += Apply;
            if (state == PlayModeStateChange.ExitingPlayMode) RestoreMotors();
            if (state == PlayModeStateChange.EnteredEditMode) Report();
        };
        SceneManager.sceneLoaded += (scene, mode) => { if (EditorApplication.isPlaying) EditorApplication.delayCall += Apply; };
        Undo.undoRedoPerformed += () => { preset = null; Apply(); };
        EditorApplication.delayCall += () => {
            if (File.Exists("Temp/424-motor-audition-enable"))
            {
                File.Delete("Temp/424-motor-audition-enable");
                SessionState.SetBool(Prefix + "ToolEnabled", true);
            }
            Apply();
        };
    }

    [MenuItem(Menu, priority = 239)]
    public static void Toggle() => SetToolEnabled(!ToolEnabled);
    [MenuItem(Menu, true)]
    static bool Validate() { UnityEditor.Menu.SetChecked(Menu, ToolEnabled); return true; }

    public static void SetToolEnabled(bool enabled)
    {
        if (enabled && !ToolEnabled) SessionState.SetBool(Prefix + "Enabled", true);
        SessionState.SetBool(Prefix + "ToolEnabled", enabled);
        Apply();
    }
    public static void SetRevisedEnabled(bool enabled)
    {
        SessionState.SetBool(Prefix + "ToolEnabled", true);
        SessionState.SetBool(Prefix + "Enabled", enabled);
        Apply();
    }
    public static void SetPitch(float value)
    {
        SessionState.SetFloat(Prefix + "Pitch", MguMotorSoundSettings.ClampPitch(Round(value)));
        Apply();
    }
    public static void SetGearTexture(float value)
    {
        SessionState.SetFloat(Prefix + "GearTexture", MguMotorSoundSettings.ClampGearTexture(Round(value)));
        Apply();
    }
    public static void SetDynamics(MguSoundDynamics value)
    {
        value = value.Normalized;
        SessionState.SetFloat(Prefix + "PowerVolume", Round(value.powerVolume));
        SessionState.SetFloat(Prefix + "RegenVolume", Round(value.regenVolume));
        SessionState.SetFloat(Prefix + "TorqueResponse", Round(value.torqueResponse));
        Apply();
    }
    static float Round(float value) => Mathf.Round(value * 100) / 100;

    public static void SaveProjectSettings()
    {
        SaveSettings(Preset, CurrentPitch, CurrentGearTexture, CurrentDynamics);
        Report();
    }
    public static void SaveProjectPitch() { SaveSettings(Preset, CurrentPitch); Report(); }
    public static void SaveSettings(MguMotorSoundSettings target, float pitch, float? gearTexture = null, MguSoundDynamics? dynamics = null)
    {
        if (target == null || !AssetDatabase.Contains(target))
            throw new System.ArgumentException("A project settings asset is required.");
        Undo.RecordObject(target, "Save powertrain sound settings");
        target.pitchMultiplier = MguMotorSoundSettings.ClampPitch(pitch);
        if (gearTexture.HasValue) target.gearTexture = MguMotorSoundSettings.ClampGearTexture(gearTexture.Value);
        if (dynamics.HasValue) target.dynamics = dynamics.Value.Normalized;
        EditorUtility.SetDirty(target);
        AssetDatabase.SaveAssetIfDirty(target);
    }

    static MGUAudioUpdater[] FindSceneMotors()
    {
        var result = new System.Collections.Generic.List<MGUAudioUpdater>();
        foreach (var motor in Resources.FindObjectsOfTypeAll<MGUAudioUpdater>())
            if (motor != null && motor.gameObject.scene.IsValid() && motor.gameObject.scene.isLoaded
                && !UnityEditor.SceneManagement.EditorSceneManager.IsPreviewScene(motor.gameObject.scene)
                && motor.gameObject.activeInHierarchy) result.Add(motor);
        return result.ToArray();
    }
    static void ApplyMotor(MGUAudioUpdater motor)
    {
        MguMotorAuditionState state = null;
        foreach (var candidate in motor.GetComponents<MguMotorAuditionState>())
            if (candidate.motor == motor) { state = candidate; break; }
        if (state == null) state = motor.gameObject.AddComponent<MguMotorAuditionState>();
        state.hideFlags = HideFlags.DontSave | HideFlags.HideInInspector;
        state.Capture(motor);
        motor.useReferenceMotorSound = IsRevisedEnabled;
        motor.referencePitchMultiplier = CurrentPitch;
        motor.referenceGearTexture = CurrentGearTexture;
        motor.volumeResponse = CurrentDynamics;
    }
    static void RestoreMotors()
    {
        foreach (var state in Resources.FindObjectsOfTypeAll<MguMotorAuditionState>())
        {
            if (!state.gameObject.scene.IsValid()) continue;
            state.Restore();
            Object.DestroyImmediate(state);
        }
    }
    static void Apply()
    {
        foreach (var candidate in Resources.FindObjectsOfTypeAll<MguMotorAuditionOverlay>())
        {
            if (!candidate.gameObject.scene.IsValid() || !candidate.gameObject.scene.isLoaded) continue;
            if (overlay == null) overlay = candidate;
            else if (candidate != overlay) Object.DestroyImmediate(candidate.gameObject);
        }
        if (EditorApplication.isPlaying && ToolEnabled)
        {
            foreach (var motor in FindSceneMotors()) ApplyMotor(motor);
            if (overlay == null)
            {
                var host = new GameObject("Sound tuning (Editor)") { hideFlags = HideFlags.DontSave };
                Object.DontDestroyOnLoad(host);
                overlay = host.AddComponent<MguMotorAuditionOverlay>();
            }
            // Nonserialized interface must be rebound after every assembly reload.
            overlay.controls = controls;
            overlay.enabled = true;
        }
        else
        {
            if (EditorApplication.isPlaying) RestoreMotors();
            if (overlay != null) Object.DestroyImmediate(overlay.gameObject);
        }
        Report();
    }
    [System.Serializable] class Status
    {
        public bool toolEnabled, enabledForEditorSession, playing, overlayVisible;
        public float pitchMultiplier, savedPitchMultiplier, gearTexture, savedGearTexture;
        public MguSoundDynamics dynamics, savedDynamics;
    }
    static void Report()
    {
        Directory.CreateDirectory("Temp");
        File.WriteAllText("Temp/424-motor-audition-status.json", JsonUtility.ToJson(new Status {
            toolEnabled = ToolEnabled, enabledForEditorSession = IsRevisedEnabled,
            playing = EditorApplication.isPlaying, overlayVisible = overlay != null && overlay.isActiveAndEnabled,
            pitchMultiplier = CurrentPitch, savedPitchMultiplier = SavedPitch,
            gearTexture = CurrentGearTexture, savedGearTexture = SavedGearTexture,
            dynamics = CurrentDynamics, savedDynamics = SavedDynamics
        }, true));
    }
}
