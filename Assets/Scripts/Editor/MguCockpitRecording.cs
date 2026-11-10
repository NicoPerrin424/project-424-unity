using System;
using System.IO;
using Path = System.IO.Path;
using System.Linq;
using System.Text;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Input;
using UnityEngine;
using Perrinn424;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using VehiclePhysics;

// Editor-only, two bounded fresh Play Mode passes. Never saves scenes or prefabs.
[InitializeOnLoad]
public static class MguCockpitRecording
{
    const string Key = "Perrinn424.AudioCockpit.";
    const string Request = "Temp/424-cockpit-request.json";
    const string Status = "Temp/424-cockpit-status.json";
    const int Fps = 30, Warmup = 90, Frames = 600;
    const float CaptureGain = .2f;
    static RecorderController recorder;
    static RecorderControllerSettings settings;
    static MovieRecorderSettings movie;
    static Perrinn424CarController car;
    static Autopilot pilot;
    static MGUAudioUpdater motor;
    static CameraController camera;
    static StringBuilder telemetry;
    static float priorTexture;
    static int firstFrame, lastFrame = -1, testFrame, testStage;
    static double nextPoll, listenUntil;
    static string Phase { get => SessionState.GetString(Key + "phase", "idle"); set => SessionState.SetString(Key + "phase", value); }
    static string Output => SessionState.GetString(Key + "output", "");
    static int Pass { get => SessionState.GetInt(Key + "pass", 0); set => SessionState.SetInt(Key + "pass", value); }
    static string Label => Pass == 0 ? "before" : "after";
    [Serializable] class Job { public string output; public bool resumeAfter; public bool captureUi; public float auditionPitch; }
    [Serializable] class Report
    {
        public string phase, message, scene, label, output, motorClipFront, motorClipRear;
        public bool playing, sceneDirty, interior, autopilot, referenceSound;
        public int audioSources, playingAudioSources, sampleRate, frames;
        public bool frontLowPass, rearLowPass;
        public float frontLowPassHz, rearLowPassHz;
        public float timeScale, listenerVolume, speed;
    }

    static MguCockpitRecording()
    {
        int processId = System.Diagnostics.Process.GetCurrentProcess().Id;
        if (SessionState.GetInt(Key + "process", 0) != processId)
        {
            SessionState.SetInt(Key + "process", processId);
            Phase = "idle";
        }
        listenUntil = EditorApplication.timeSinceStartup + 120;
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += PlayState;
        AssemblyReloadEvents.beforeAssemblyReload += BeforeReload;
        EditorApplication.delayCall += () => {
            WriteStatus("Editor capture state after assembly reload.");
            if (Phase == "entering" && !EditorApplication.isPlayingOrWillChangePlaymode)
                EditorApplication.EnterPlaymode();
        };
    }

    [MenuItem("PERRINN 424/Development/Audio/Record cockpit before and after", priority = 240)]
    public static void Record()
    {
        Begin(Path.GetFullPath("Temp/424-cockpit-review"));
    }

    static void Begin(string output, bool resumeAfter = false, bool captureUi = false, float auditionPitch = 0)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop the existing Play Mode session first.");
        if (EditorSceneManager.loadedSceneCount != 1) throw new InvalidOperationException("Use a single loaded driving scene.");
        var scene = EditorSceneManager.GetActiveScene();
        if (!scene.path.StartsWith("Assets/Scenes/424 ") || !scene.path.EndsWith(" Scene.unity"))
            throw new InvalidOperationException("Open a shared 424 driving scene first.");
        var cars = UnityEngine.Object.FindObjectsOfType<Perrinn424CarController>();
        if (cars.Length != 1) throw new InvalidOperationException("The cockpit review requires exactly one active car.");
        Directory.CreateDirectory(output);
        if (File.Exists(Path.Combine(output, "after.mp4")) || (!resumeAfter && File.Exists(Path.Combine(output, "before.mp4"))))
            throw new InvalidOperationException("Output already contains recordings; choose a fresh directory.");
        SessionState.SetBool(Key + "toolEnabled", MguMotorAudition.ToolEnabled);
        SessionState.SetBool(Key + "revisedEnabled", MguMotorAudition.IsRevisedEnabled);
        SessionState.SetFloat(Key + "auditionPitch", MguMotorAudition.CurrentPitch);
        SessionState.SetFloat(Key + "volume", AudioListener.volume);
        SessionState.SetBool(Key + "listenerPause", AudioListener.pause);
        SessionState.SetBool(Key + "background", Application.runInBackground);
        SessionState.SetFloat(Key + "scale", Time.timeScale);
        SessionState.SetString(Key + "output", output);
        if (auditionPitch > 0) MguMotorAudition.SetPitch(auditionPitch);
        SessionState.SetBool(Key + "captureUi", captureUi);
        SessionState.SetString(Key + "scene", scene.path);
        SessionState.SetString(Key + "deadline", DateTime.UtcNow.AddMinutes(10).Ticks.ToString());
        if (resumeAfter && !File.Exists(Path.Combine(output, "before-telemetry.csv")))
            throw new InvalidOperationException("A completed baseline is required to resume the after pass.");
        Pass = resumeAfter ? 1 : 0;
        Phase = "entering";
        WriteStatus("Starting two fresh Play Mode passes; existing unsaved scene state is preserved.");
        EditorApplication.EnterPlaymode();
    }

    static void PlayState(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode && Phase == "entering") Phase = "preparing";
        if (state == PlayModeStateChange.EnteredEditMode && Phase == "leaving")
        {
            if (Pass == 0)
            {
                Pass = 1; Phase = "entering";
                EditorApplication.delayCall += () => EditorApplication.EnterPlaymode();
            }
            else { RestoreGlobals(); Phase = "complete"; WriteStatus("Both full-mix cockpit passes and lifecycle checks finished."); }
        }
        else if (state == PlayModeStateChange.EnteredEditMode && Phase == "error") RestoreGlobals();
        else if (state == PlayModeStateChange.EnteredEditMode && Phase != "idle" && Phase != "complete" && Phase != "error")
            Fail("Play Mode ended before the recording completed.");
    }

    static void BeforeReload()
    {
        if (Phase == "recording" || Phase == "testing") Fail("Compilation interrupted the active recording.");
    }

    static void Tick()
    {
        try
        {
            double now = EditorApplication.timeSinceStartup;
            if ((Phase == "idle" || Phase == "complete" || Phase == "error") && now < listenUntil && now >= nextPoll)
            {
                nextPoll = now + .5;
                if (File.Exists(Request) && !EditorApplication.isCompiling && !EditorApplication.isUpdating)
                {
                    var job = JsonUtility.FromJson<Job>(File.ReadAllText(Request));
                    File.Delete(Request);
                    Begin(Path.GetFullPath(job.output), job.resumeAfter, job.captureUi, job.auditionPitch);
                }
            }
            if (Phase == "idle" || Phase == "complete" || Phase == "error") return;
            if (long.TryParse(SessionState.GetString(Key + "deadline", "0"), out long deadline) && DateTime.UtcNow.Ticks > deadline)
                throw new TimeoutException("Cockpit capture exceeded its ten-minute limit.");
            if (!EditorApplication.isPlaying || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            if (Phase == "preparing") { Prepare(); return; }
            if (Phase == "recording") RecordFrame();
            if (Phase == "testing" && Time.frameCount >= testFrame) LifecycleStep();
        }
        catch (Exception ex) { Fail(ex.Message); }
    }

    static void Prepare()
    {
        car = UnityEngine.Object.FindObjectOfType<Perrinn424CarController>();
        if (car == null || car.telemetry.latest.frame <= 0) return;
        motor = car.GetComponentInChildren<MGUAudioUpdater>();
        pilot = car.GetComponentInChildren<Autopilot>();
        camera = UnityEngine.Object.FindObjectOfType<CameraController>();
        if (motor == null || pilot == null || !pilot.HasReference || camera == null)
            throw new InvalidOperationException("Car, motor audio, autopilot reference and cockpit camera are required.");
        // These changes apply only to runtime instances; no authoring objects are saved.
        foreach (var hardware in UnityEngine.Object.FindObjectsOfType<MotionSystemsPlatform>(true)) hardware.enabled = false;
        foreach (var writer in UnityEngine.Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true)) writer.enabled = false;
        Application.runInBackground = true;
        Time.timeScale = 1;
        AudioListener.pause = false;
        AudioListener.volume = CaptureGain;
        UnityEngine.Random.InitState(424);
        MguMotorAudition.SetRevisedEnabled(Pass == 1);
        car.paused = false;
        if (!pilot.IsOn) pilot.ToggleStatus();
        if (!pilot.IsOn) throw new InvalidOperationException("Autopilot refused the current start position.");
        camera.SetMode(CameraController.Mode.Driver);
        var input = VehiclePhysics.InputManagement.InputManager.instance;
        if (input != null) input.runtime.disableForceFeedback = true;
        settings = ScriptableObject.CreateInstance<RecorderControllerSettings>();
        settings.FrameRate = Fps;
        settings.CapFrameRate = false;
        settings.SetRecordModeToFrameInterval(Warmup, Warmup + Frames - 1);
        movie = ScriptableObject.CreateInstance<MovieRecorderSettings>();
        movie.name = "424 cockpit " + Label;
        movie.Enabled = true;
        movie.OutputFormat = MovieRecorderSettings.VideoRecorderOutputFormat.MP4;
        movie.VideoBitRateMode = VideoBitrateMode.High;
        if (SessionState.GetBool(Key + "captureUi", false))
            movie.ImageInputSettings = new GameViewInputSettings { OutputWidth = 1280, OutputHeight = 720 };
        else
            movie.ImageInputSettings = new CameraInputSettings { Source = ImageSource.MainCamera, OutputWidth = 1280, OutputHeight = 720, CaptureUI = false };
        movie.AudioInputSettings.PreserveAudio = true;
        movie.OutputFile = Path.Combine(Output, Label);
        settings.AddRecorderSettings(movie);
        recorder = new RecorderController(settings);
        telemetry = new StringBuilder("frame,time,x,y,z,speed,frontRpm,rearRpm,frontTorque,rearTorque,interior,referenceSound\n");
        firstFrame = Time.frameCount; lastFrame = -1;
        recorder.PrepareRecording();
        if (!recorder.StartRecording()) throw new InvalidOperationException("Unity Recorder could not start.");
        Phase = "recording";
        WriteStatus("Recording the complete cockpit mix after three seconds of warmup.");
    }

    static void RecordFrame()
    {
        camera.SetMode(CameraController.Mode.Driver);
        // Recorder intentionally pauses Time.timeScale between fixed-rate captured frames.
        if (AudioListener.volume != CaptureGain || !pilot.IsOn)
            throw new InvalidOperationException("Playback speed, listener gain or autopilot changed during capture.");
        int frame = Time.frameCount - firstFrame;
        if (Time.frameCount != lastFrame)
        {
            lastFrame = Time.frameCount;
            Vector3 p = car.transform.position;
            var vpp = UnityEngine.Object.FindObjectOfType<VPCameraController>();
            telemetry.AppendFormat(CultureInfo.InvariantCulture, "{0},{1:F6},{2:F5},{3:F5},{4:F5},{5:F5},{6:F3},{7:F3},{8:F3},{9:F3},{10},{11}\n",
                frame, Time.time, p.x, p.y, p.z, car.speed, motor.frontMGU.rpm, motor.rearMGU.rpm,
                motor.frontMGU.mechanical, motor.rearMGU.mechanical, vpp != null && vpp.isInteriorCamera, motor.useReferenceMotorSound);
            if (frame % 60 == 0) WriteStatus("Capturing frame " + frame);
        }
        if (frame < Warmup + Frames || recorder.IsRecording()) return;
        recorder.StopRecording(); recorder = null;
        File.WriteAllText(Path.Combine(Output, Label + "-telemetry.csv"), telemetry.ToString());
        WriteStatus("Recorded pass.", Path.Combine(Output, Label + "-report.json"));
        if (Pass == 0) LeavePass();
        else { Phase = "testing"; testStage = 0; testFrame = Time.frameCount + 3; }
    }

    static void LifecycleStep()
    {
        var front = motor.frontMGU;
        switch (testStage++)
        {
            case 0:
                priorTexture = motor.referenceGearTexture;
                motor.referenceGearTexture = 0; break;
            case 1:
                if (front.audioSource.isPlaying || motor.rearMGU.audioSource.isPlaying || !front.playbackSource.isPlaying)
                    throw new InvalidOperationException("Zero texture did not isolate the synthetic motor.");
                motor.referenceGearTexture = .37f; break;
            case 2:
                foreach (var axle in new[] { motor.frontMGU, motor.rearMGU })
                {
                    float expected = Mathf.Clamp01(axle.baseVolume + Mathf.Abs(axle.mechanical) * axle.trqGain) * .37f;
                    if (!axle.audioSource.isPlaying || Mathf.Abs(axle.audioSource.volume - expected) > .001f
                        || axle.audioSource.clip != axle.originalClip)
                        throw new InvalidOperationException("Gear texture did not reuse the original loop at the requested gain.");
                    if (axle.generatedSource.transform.parent != axle.audioSource.transform)
                        throw new InvalidOperationException("The motor and texture emitters no longer share the axle position.");
                }
                motor.referenceGearTexture = priorTexture; break;
            case 3:
                if (front.runtimeClip == null || front.playbackSource.clip != front.runtimeClip || !front.playbackSource.isPlaying)
                    throw new InvalidOperationException("Reference motor did not play its generated clip.");
                car.paused = true; break;
            case 4:
                if (front.playbackSource.isPlaying || motor.rearMGU.playbackSource.isPlaying) throw new InvalidOperationException("Pause did not stop both motors.");
                car.paused = false; break;
            case 5:
                if (!front.playbackSource.isPlaying) throw new InvalidOperationException("Motor did not resume.");
                motor.enabled = false; break;
            case 6:
                if (front.runtimeClip != null || front.playbackSource.clip == null || front.playbackSource.clip.name != "gearwhine")
                    throw new InvalidOperationException("Disable did not restore the original clip.");
                motor.enabled = true; break;
            case 7:
                if (front.runtimeClip == null || !front.playbackSource.isPlaying) throw new InvalidOperationException("Re-enable did not restore generated audio.");
                MguMotorAudition.SetRevisedEnabled(false); break;
            case 8:
                if (front.runtimeClip != null || front.playbackSource.clip.name != "gearwhine" || !front.playbackSource.isPlaying)
                    throw new InvalidOperationException("Switching to legacy did not restore and play its clip.");
                MguMotorAudition.SetRevisedEnabled(true); break;
            case 9:
                if (front.runtimeClip == null || !front.playbackSource.isPlaying) throw new InvalidOperationException("Switching back did not play generated audio.");
                File.WriteAllText(Path.Combine(Output, "lifecycle-checks.json"), "{\"generatedPlayback\":true,\"pauseBothMotors\":true,\"resume\":true,\"disableRestoresOriginal\":true,\"reEnable\":true,\"legacySwitch\":true,\"referenceSwitch\":true}");
                BeginVerifyToolSession(); break;
            default:
                FinishVerifyToolSession();
                VerifySettingsSave();
                LeavePass(); return;
        }
        testFrame = Time.frameCount + 5;
    }

    static void BeginVerifyToolSession()
    {
        var state = motor.GetComponent<MguMotorAuditionState>();
        if (state == null || !state.captured) throw new InvalidOperationException("Audition snapshot missing.");
        bool originalMode = state.revised;
        float originalPitch = state.pitch, originalTexture = state.texture;
        var originalDynamics = state.dynamics;
        MguMotorAudition.SetToolEnabled(false);
        if (motor.useReferenceMotorSound != originalMode || motor.referencePitchMultiplier != originalPitch
            || motor.referenceGearTexture != originalTexture || !motor.volumeResponse.Equals(originalDynamics))
            throw new InvalidOperationException("Closing sound tuning did not restore the initial car settings.");
        if (!EditorApplication.ExecuteMenuItem("PERRINN 424/Development/Audio/Sound tuning"))
            throw new InvalidOperationException("Sound tuning menu unavailable.");
    }

    static void FinishVerifyToolSession()
    {
        var liveViews = new System.Collections.Generic.List<MguMotorAuditionOverlay>();
        foreach (var view in Resources.FindObjectsOfTypeAll<MguMotorAuditionOverlay>())
            if (view.gameObject.scene.IsValid() && view.gameObject.scene.isLoaded && view.isActiveAndEnabled)
                liveViews.Add(view);
        var views = liveViews.ToArray();
        if (!MguMotorAudition.ToolEnabled || views.Length != 1 || views[0].controls == null)
            throw new InvalidOperationException("Reopening sound tuning failed: enabled=" + MguMotorAudition.ToolEnabled + ", views=" + views.Length + ", connected=" + (views.Length > 0 && views[0].controls != null));
        var prior = MguMotorAudition.CurrentDynamics;
        var changed = new MguSoundDynamics { powerVolume = .8f, regenVolume = 1.5f, torqueResponse = .7f };
        MguMotorAudition.SetDynamics(changed);
        if (!motor.volumeResponse.Equals(changed)) throw new InvalidOperationException("Live dynamics controls were not applied.");
        MguMotorAudition.SetDynamics(prior);
        File.WriteAllText(Path.Combine(Output, "sound-tool-checks.json"),
            "{\"menuReopensControls\":true,\"closingRestoresCar\":true,\"liveDynamics\":true}");
    }

    static void VerifySettingsSave()
    {
        string targetPath = AssetDatabase.GenerateUniqueAssetPath("Assets/424-audio-save-proof.asset");
        string otherPath = AssetDatabase.GenerateUniqueAssetPath("Assets/424-audio-unrelated-proof.asset");
        MguMotorSoundSettings target = null;
        try
        {
            target = ScriptableObject.CreateInstance<MguMotorSoundSettings>();
            var other = ScriptableObject.CreateInstance<MguMotorSoundSettings>();
            AssetDatabase.CreateAsset(target, targetPath);
            AssetDatabase.CreateAsset(other, otherPath);
            string unrelated = File.ReadAllText(otherPath);
            other.gearTexture = .71f;
            EditorUtility.SetDirty(other);
            MguMotorAudition.SaveSettings(target, .91f, .37f, new MguSoundDynamics {
                powerVolume = .8f, regenVolume = 1.5f, torqueResponse = .7f
            });
            string text = File.ReadAllText(targetPath);
            if (!text.Contains("pitchMultiplier: 0.91") || !text.Contains("gearTexture: 0.37")
                || !text.Contains("powerVolume: 0.8") || !text.Contains("regenVolume: 1.5")
                || !text.Contains("torqueResponse: 0.7") || File.ReadAllText(otherPath) != unrelated)
                throw new InvalidOperationException("Sound settings save did not isolate and persist all five settings.");
            File.WriteAllText(Path.Combine(Output, "texture-save-checks.json"),
                "{\"zeroTextureIsolatesMotor\":true,\"legacyLoopAndGain\":true,\"axlePositions\":true,\"bothSettingsSaved\":true,\"dynamicsSaved\":true,\"unrelatedDirtyAssetUntouched\":true}");
        }
        finally
        {
            if (target != null) Undo.ClearUndo(target);
            AssetDatabase.DeleteAsset(targetPath);
            AssetDatabase.DeleteAsset(otherPath);
        }
    }

    static void LeavePass()
    {
        Phase = "leaving";
        EditorApplication.ExitPlaymode();
    }

    static void Fail(string message)
    {
        if (recorder != null) { recorder.StopRecording(); recorder = null; }
        bool owned = Phase == "preparing" || Phase == "recording" || Phase == "testing" || Phase == "entering";
        Phase = "error";
        WriteStatus(message);
        if (owned && EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
    }

    static void RestoreGlobals()
    {
        AudioListener.volume = SessionState.GetFloat(Key + "volume", 1);
        AudioListener.pause = SessionState.GetBool(Key + "listenerPause", false);
        Application.runInBackground = SessionState.GetBool(Key + "background", false);
        Time.timeScale = SessionState.GetFloat(Key + "scale", 1);
        MguMotorAudition.SetPitch(SessionState.GetFloat(Key + "auditionPitch", MguMotorAudition.SavedPitch));
        MguMotorAudition.SetRevisedEnabled(SessionState.GetBool(Key + "revisedEnabled", false));
        MguMotorAudition.SetToolEnabled(SessionState.GetBool(Key + "toolEnabled", false));
    }

    static void WriteStatus(string message, string path = Status)
    {
        var scene = EditorSceneManager.GetActiveScene();
        var vpp = UnityEngine.Object.FindObjectOfType<VPCameraController>();
        var report = new Report { phase = Phase, message = message, scene = scene.path, sceneDirty = scene.isDirty,
            label = Label, output = Output, playing = EditorApplication.isPlaying, sampleRate = AudioSettings.outputSampleRate,
            timeScale = Time.timeScale, listenerVolume = AudioListener.volume, frames = Time.frameCount - firstFrame,
            interior = vpp != null && vpp.isInteriorCamera, autopilot = pilot != null && pilot.IsOn,
            referenceSound = motor != null && motor.useReferenceMotorSound, speed = car != null ? car.speed : 0,
            audioSources = UnityEngine.Object.FindObjectsOfType<AudioSource>().Length,
            playingAudioSources = UnityEngine.Object.FindObjectsOfType<AudioSource>().Count(source => source.isPlaying),
            motorClipFront = motor != null && motor.frontMGU.playbackSource.clip != null ? motor.frontMGU.playbackSource.clip.name : "",
            motorClipRear = motor != null && motor.rearMGU.playbackSource.clip != null ? motor.rearMGU.playbackSource.clip.name : "" };
        if (motor != null)
        {
            var front = motor.frontMGU.playbackSource.GetComponent<AudioLowPassFilter>();
            var rear = motor.rearMGU.playbackSource.GetComponent<AudioLowPassFilter>();
            report.frontLowPass = front != null && front.enabled;
            report.rearLowPass = rear != null && rear.enabled;
            report.frontLowPassHz = front != null ? front.cutoffFrequency : 0;
            report.rearLowPassHz = rear != null ? rear.cutoffFrequency : 0;
        }
        File.WriteAllText(path, JsonUtility.ToJson(report, true));
    }
}
