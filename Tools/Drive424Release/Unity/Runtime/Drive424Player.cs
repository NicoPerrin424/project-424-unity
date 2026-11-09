using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;
using Perrinn424.TelemetryLapSystem;
using UnityEngine.Networking;
using UnityEngine.ResourceManagement;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace Perrinn.Drive424
{
    public sealed class Drive424Player : MonoBehaviour
    {
        const string ContentRoot = "http://127.0.0.1:42485/content/";
        readonly List<UnityWebRequest> requests = new List<UnityWebRequest>();
        string resultPath, message = "Opening simulation…", track, sceneName;
        bool loaded, failed;
        string loadingStage = "Preparing simulation…";
        float loadingProgress = -1;
        GUIStyle loadingTitleStyle, loadingStageStyle;
        Drive424CarSettingsData carSettings;
        Drive424AppearanceData driverAppearance;
        Drive424EchoAdmission echoAdmission;
        int appliedVehicles;
        float observedReverseLimiter;
        bool referenceLoaded;
        Perrinn424.AutopilotSystem.RecordedLap sessionReference;
        string referenceHash;

        IEnumerator Start()
        {
            DontDestroyOnLoad(gameObject);
            Application.runInBackground = true;
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            // Unity 2021 Metal VSync can stall the Mac player well below refresh rate.
            // Keep rendering uncapped; the 120 FPS cap caused a slowdown through the native launcher.
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
#endif
            // Override a windowed preference saved by an earlier base build.
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
            // Match the tested borderless presentation size without changing the desktop resolution.
            int renderWidth = Mathf.Min(2560, Display.main.systemWidth);
            int renderHeight = Mathf.Min(1440, Display.main.systemHeight);
            Screen.SetResolution(renderWidth, renderHeight, FullScreenMode.FullScreenWindow);
#else
            var display = Screen.currentResolution;
            Screen.SetResolution(display.width, display.height, FullScreenMode.FullScreenWindow);
#endif
            resultPath = Argument("-drive424Result");
            yield return null; // Paint startup feedback before verification begins.
            yield return Guard(Open());
        }

        IEnumerator Open()
        {
            track = Argument("-drive424Track") ?? "nordschleife";
            if (track != "nordschleife" && track != "silverstone" && track != "le-mans") throw new InvalidOperationException("Unsupported circuit.");
            sceneName = track == "le-mans" ? "424 Le Mans Scene" : track == "silverstone" ? "424 Silverstone Scene" : "424 Nordschleife Scene";
            string path = Argument("-drive424Catalog"), expected = Argument("-drive424CatalogSha256");
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(expected) || !File.Exists(path))
                throw new InvalidOperationException("Open this simulation from Drive 424.");
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant() != expected)
                    throw new InvalidOperationException("Catalog verification failed.");
            string settingsPath = Argument("-drive424Settings"), settingsHash = Argument("-drive424SettingsSha256");
            if (string.IsNullOrEmpty(settingsPath) || string.IsNullOrEmpty(settingsHash) || !File.Exists(settingsPath)
                || new FileInfo(settingsPath).Length > 16384) throw new InvalidOperationException("Compatible car settings are required.");
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(settingsPath))).Replace("-", "").ToLowerInvariant() != settingsHash)
                    throw new InvalidOperationException("Car settings verification failed.");
            carSettings = Drive424CarSettingsData.Parse(File.ReadAllText(settingsPath));
            Drive424LapSession.Load(Argument("-drive424Session"), Argument("-drive424SessionSha256"));
            if (Drive424LapSession.Current != null && Drive424LapSession.Current.trackId != track)
                throw new InvalidOperationException("Recording session circuit mismatch.");
            driverAppearance = Drive424AppearanceData.Read(Argument("-drive424Appearance"), Argument("-drive424AppearanceSha256"), Drive424LapSession.Current?.accountUid);
            echoAdmission = Drive424EchoAdmission.Read(Argument("-drive424Echo"), Argument("-drive424EchoSha256"), Drive424LapSession.Current?.accountUid, track);
            Time.timeScale = 0;
            string cachePath = Path.Combine(Argument("-drive424DataPath") ?? Application.persistentDataPath, "bundles");
            Directory.CreateDirectory(cachePath);
            var cache = Caching.GetCacheByPath(cachePath);
            if (!cache.valid) cache = Caching.AddCache(cachePath);
            Caching.currentCacheForWriting = cache;
            Addressables.WebRequestOverride = request => {
                requests.Add(request);
                request.timeout = 60;
                request.redirectLimit = 0;
                if (requests.Count > 128 || (request.url.StartsWith("http") && !request.url.StartsWith(ContentRoot))) request.Abort();
            };
            var init = Addressables.InitializeAsync(false);
            yield return Wait(init, 60, "Preparing simulation…"); Check(init); Addressables.Release(init);
            // The fixed native connection deliberately serves at most two bundle requests.
            WebRequestQueue.SetMaxConcurrentRequests(2);
            var catalog = Addressables.LoadContentCatalogAsync(path, false);
            yield return Wait(catalog, 60, "Reading circuit…"); Check(catalog);
            IList<IResourceLocation> locations;
            if (!catalog.Result.Locate(track + "-v1", typeof(SceneInstance), out locations) || locations.Count != 1)
                throw new InvalidOperationException("The verified catalog must select exactly one driving scene.");
            var selectedScene = locations[0];
            Addressables.Release(catalog);
            // Resolve from this exact verified catalog; the embedded base catalog can be older.
            var size = Addressables.GetDownloadSizeAsync(selectedScene);
            yield return Wait(size, 15, "Checking content…"); Check(size);
            if (size.Result < 0 || size.Result > 2L * 1024 * 1024 * 1024) throw new InvalidOperationException("Content exceeds its download budget.");
            Addressables.Release(size);
            // The approved local connection serves only complete, hash-verified installed files.
            var download = Addressables.DownloadDependenciesAsync(new[] { selectedScene }, false);
            yield return Wait(download, 180, "Preparing car and circuit…"); Check(download); Addressables.Release(download);
            SceneManager.sceneLoaded += ApplyCarSettings;
            var scene = Addressables.LoadSceneAsync(selectedScene, LoadSceneMode.Single);
            yield return Wait(scene, 120, "Loading circuit…"); Check(scene);
            loadingStage = "Getting ready to drive…";
            loadingProgress = -1;
            yield return null;
            yield return null;
            var active = scene.Result.Scene;
            SceneManager.SetActiveScene(active);
            // A downloaded scene replaces the empty bootstrap skybox; refresh its ambient probe.
            if (RenderSettings.skybox && RenderSettings.ambientMode == UnityEngine.Rendering.AmbientMode.Skybox)
                DynamicGI.UpdateEnvironment();
            int vehicles = FindObjectsOfType<MonoBehaviour>().Count(item => item && item.GetType().Name == "Perrinn424CarController");
            if (active.name != sceneName || vehicles < 1) throw new InvalidOperationException("The selected driving scene did not initialize.");
            var configuredCars = FindObjectsOfType<Perrinn424CarController>();
            if (driverAppearance != null) {
                if (configuredCars.Length != 1) throw new InvalidOperationException("Driver appearance requires one owned car.");
                var car = configuredCars[0].gameObject;
                if (Drive424CarPaint.Apply(car, driverAppearance.colourId) == 0) throw new InvalidOperationException("The car paint material is unavailable.");
                car.AddComponent<Drive424DriverLabel>().Initialize(car.transform, driverAppearance);
            }
            if (echoAdmission != null) {
                if (configuredCars.Length != 1) throw new InvalidOperationException("Ghost test requires one owned car.");
                configuredCars[0].gameObject.AddComponent<Drive424GhostTest>().Initialize(echoAdmission);
                configuredCars[0].gameObject.AddComponent<Drive424GhostDesktop>();
            }
            observedReverseLimiter = configuredCars.Length > 0 ? configuredCars[0].reverseGearLimiter : -1;
            if (configuredCars.Any(car => Math.Abs(car.reverseGearLimiter - carSettings.reverseGearLimiter) > 0.000001f))
                throw new InvalidOperationException("A vehicle replaced the required car settings.");
            if (appliedVehicles != vehicles || Math.Abs(observedReverseLimiter - carSettings.reverseGearLimiter) > 0.000001f)
                throw new InvalidOperationException("Car settings were not applied to the driving vehicle.");
            if (Drive424LapSession.Current?.competition != null)
            {
                Perrinn424.AutopilotSystem.RecordedLap reference = null;
                string referencePath = Argument("-drive424Reference");
                if (!string.IsNullOrEmpty(referencePath) && referencePath != "none")
                {
                    try { reference = Drive424ReferenceLap.Read(referencePath, Argument("-drive424ReferenceSha256"), Drive424LapSession.Current); }
                    catch (Exception) { Debug.LogWarning("Compatible reference unavailable; human driving remains available."); }
                }
                sessionReference = reference;
                ApplySessionReference();
                referenceLoaded = reference != null;
                referenceHash = referenceLoaded ? Argument("-drive424ReferenceSha256") : null;
            }
            Time.timeScale = 1;
            loaded = true;
            WriteResult(true, vehicles, active.name);
            Debug.Log("DRIVE424_" + track.ToUpperInvariant() + "_OPENED vehicles=" + vehicles);
            if (Argument("-drive424VerifyVisuals") == "yes") {
                yield return Drive424VisualVerification.Run(Path.Combine(Path.GetDirectoryName(resultPath), "VisualProof"));
                Application.Quit(0);
            }
            if (Argument("-drive424Verify") == "yes") Application.Quit(0);
        }

        void ApplyCarSettings(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != sceneName) return;
            foreach (var car in FindObjectsOfType<Perrinn424CarController>())
            {
                carSettings.Apply(car);
                observedReverseLimiter = car.reverseGearLimiter;
                appliedVehicles++;
            }
            // Circuit restarts retain the launch-selected setup and compatible reference.
            if (loaded && Drive424LapSession.Current?.competition != null) ApplySessionReference();
        }

        void ApplySessionReference()
        {
            // Bundled assets have no verified compatibility identity yet.
            foreach (var manager in FindObjectsOfType<Perrinn424.LeMans.LeMansAutopilotManager>()) manager.SetSessionReference(sessionReference);
            foreach (var autopilot in FindObjectsOfType<Perrinn424.AutopilotSystem.Autopilot>()) autopilot.SelectReference(sessionReference);
            foreach (var display in FindObjectsOfType<Perrinn424.UI.ReferenceInformation>()) display.RefreshReference();
        }

        IEnumerator Wait(AsyncOperationHandle operation, float seconds, string stage)
        {
            loadingStage = stage;
            loadingProgress = -1;
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!operation.IsDone && Time.realtimeSinceStartup < deadline)
            {
                // Prefer measured bytes; scene operations expose their own stage progress.
                // These are separate stages, never an estimated overall percentage.
                var download = operation.GetDownloadStatus();
                float progress = download.TotalBytes > 0 ? download.Percent : operation.PercentComplete;
                loadingProgress = progress > 0 ? Mathf.Clamp01(progress) : -1;
                yield return null;
            }
            if (!operation.IsDone) { Abort(); throw new TimeoutException("Opening the simulation timed out."); }
        }
        static void Check(AsyncOperationHandle operation)
        {
            if (operation.Status != AsyncOperationStatus.Succeeded) throw new InvalidOperationException("Simulation content could not be loaded.");
        }
        IEnumerator Guard(IEnumerator routine)
        {
            var stack = new Stack<IEnumerator>(); stack.Push(routine);
            while (stack.Count > 0)
            {
                var current = stack.Peek(); bool next = false; object value = null; Exception error = null;
                try { next = current.MoveNext(); if (next) value = current.Current; } catch (Exception exception) { error = exception; }
                if (error != null) { failed = true; message = error.Message; Debug.LogError(message); WriteResult(false, 0, ""); Abort(); if (Application.isBatchMode) Application.Quit(1); yield break; }
                if (!next) { stack.Pop(); continue; }
                var child = value as IEnumerator;
                if (child != null) stack.Push(child); else yield return value;
            }
        }
        void WriteResult(bool success, int vehicles, string scene)
        {
            if (string.IsNullOrEmpty(resultPath)) return;
            string temporary = resultPath + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(new Result { track = track, success = success, vehicles = vehicles, scene = scene, version = ReleaseVersion(), contentApi = 2, settingsVersion = carSettings == null ? 0 : carSettings.settingsVersion, reverseGearLimiter = observedReverseLimiter, referenceLoaded = referenceLoaded, referenceHash = referenceHash, driverAppearanceHash = driverAppearance == null ? null : Argument("-drive424AppearanceSha256"), echoAdmissionHash = echoAdmission == null ? null : Argument("-drive424EchoSha256") }));
            if (File.Exists(resultPath)) File.Delete(resultPath);
            File.Move(temporary, resultPath);
        }
        void Abort() { foreach (var request in requests) { try { request.Abort(); } catch (Exception) {} } }
        void OnDestroy() { SceneManager.sceneLoaded -= ApplyCarSettings; if (!loaded) Abort(); }
        void OnGUI()
        {
            if (loaded || Application.isBatchMode) return;
            if (loadingTitleStyle == null)
            {
                loadingTitleStyle = new GUIStyle(GUI.skin.label) {
                    fontSize = 22, alignment = TextAnchor.MiddleCenter, wordWrap = true
                };
                loadingTitleStyle.normal.textColor = new Color(0.92f, 0.92f, 0.92f);
                loadingStageStyle = new GUIStyle(loadingTitleStyle) { fontSize = 15 };
                loadingStageStyle.normal.textColor = new Color(0.65f, 0.65f, 0.65f);
            }
            var previousMatrix = GUI.matrix;
            var previousColor = GUI.color;
            float scale = Mathf.Clamp(Screen.height / 720f, 0.75f, 2f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float viewportWidth = Screen.width / scale, viewportHeight = Screen.height / scale;
            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(0, 0, viewportWidth, viewportHeight), Texture2D.whiteTexture);
            GUI.color = Color.white;
            float width = Mathf.Min(400, viewportWidth - 48);
            float left = (viewportWidth - width) / 2, top = viewportHeight / 2 - 55;
            GUI.Label(new Rect(left, top, width, 64), message, loadingTitleStyle);
            if (!failed)
            {
                var bar = new Rect(left, top + 78, width, 4);
                GUI.color = new Color(0.16f, 0.16f, 0.16f);
                GUI.DrawTexture(bar, Texture2D.whiteTexture);
                GUI.color = new Color(0.78f, 0.78f, 0.78f);
                if (loadingProgress >= 0)
                    GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * loadingProgress, bar.height), Texture2D.whiteTexture);
                else
                {
                    float segment = bar.width * 0.2f;
                    float offset = Mathf.PingPong(Time.realtimeSinceStartup * 0.45f, 1) * (bar.width - segment);
                    GUI.DrawTexture(new Rect(bar.x + offset, bar.y, segment, bar.height), Texture2D.whiteTexture);
                }
                GUI.color = Color.white;
                GUI.Label(new Rect(left, top + 94, width, 32), loadingStage, loadingStageStyle);
            }
            GUI.color = previousColor;
            GUI.matrix = previousMatrix;
        }
        static string Argument(string key)
        {
            var arguments = Environment.GetCommandLineArgs(); int index = Array.IndexOf(arguments, key);
            return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
        }
        static int ReleaseVersion()
        {
            int value;
            return int.TryParse(Argument("-drive424ReleaseVersion"), out value) && value > 0 ? value : 1;
        }
        [Serializable] sealed class Result { public bool success, referenceLoaded; public int vehicles, version, contentApi, settingsVersion; public float reverseGearLimiter; public string scene, track, referenceHash, driverAppearanceHash, echoAdmissionHash; }
    }
}
