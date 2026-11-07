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
        bool loaded;
        Drive424CarSettingsData carSettings;
        int appliedVehicles;
        float observedReverseLimiter;

        IEnumerator Start()
        {
            DontDestroyOnLoad(gameObject);
            Application.runInBackground = true;
            // Override a windowed preference saved by an earlier base build.
            var display = Screen.currentResolution;
            Screen.SetResolution(display.width, display.height, FullScreenMode.FullScreenWindow);
            resultPath = Argument("-drive424Result");
            yield return Guard(Open());
        }

        IEnumerator Open()
        {
            track = Argument("-drive424Track") ?? "nordschleife";
            if (track != "nordschleife" && track != "silverstone") throw new InvalidOperationException("Unsupported circuit.");
            sceneName = track == "silverstone" ? "424 Silverstone Scene" : "424 Nordschleife Scene";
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
            yield return Wait(init, 60); Check(init); Addressables.Release(init);
            // The fixed native connection deliberately serves at most two bundle requests.
            WebRequestQueue.SetMaxConcurrentRequests(2);
            var catalog = Addressables.LoadContentCatalogAsync(path, false);
            yield return Wait(catalog, 60); Check(catalog);
            IList<IResourceLocation> locations;
            if (!catalog.Result.Locate(track + "-v1", typeof(SceneInstance), out locations) || locations.Count != 1)
                throw new InvalidOperationException("The verified catalog must select exactly one driving scene.");
            var selectedScene = locations[0];
            Addressables.Release(catalog);
            // Resolve from this exact verified catalog; the embedded base catalog can be older.
            var size = Addressables.GetDownloadSizeAsync(selectedScene);
            yield return Wait(size, 15); Check(size);
            if (size.Result < 0 || size.Result > 2L * 1024 * 1024 * 1024) throw new InvalidOperationException("Content exceeds its download budget.");
            Addressables.Release(size);
            // The approved local connection serves only complete, hash-verified installed files.
            var download = Addressables.DownloadDependenciesAsync(new[] { selectedScene }, false);
            yield return Wait(download, 180); Check(download); Addressables.Release(download);
            SceneManager.sceneLoaded += ApplyCarSettings;
            var scene = Addressables.LoadSceneAsync(selectedScene, LoadSceneMode.Single);
            yield return Wait(scene, 120); Check(scene);
            yield return null;
            yield return null;
            var active = scene.Result.Scene;
            SceneManager.SetActiveScene(active);
            // A downloaded scene replaces the empty bootstrap skybox; refresh its ambient probe.
            if (RenderSettings.skybox && RenderSettings.ambientMode == UnityEngine.Rendering.AmbientMode.Skybox)
                DynamicGI.UpdateEnvironment();
            int vehicles = FindObjectsOfType<MonoBehaviour>().Count(item => item && item.GetType().Name == "Perrinn424CarController");
            if (active.name != sceneName || vehicles < 1) throw new InvalidOperationException("The selected driving scene did not initialize.");
            SceneManager.sceneLoaded -= ApplyCarSettings;
            var configuredCars = FindObjectsOfType<Perrinn424CarController>();
            observedReverseLimiter = configuredCars.Length > 0 ? configuredCars[0].reverseGearLimiter : -1;
            if (configuredCars.Any(car => Math.Abs(car.reverseGearLimiter - carSettings.reverseGearLimiter) > 0.000001f))
                throw new InvalidOperationException("A vehicle replaced the required car settings.");
            if (appliedVehicles != vehicles || Math.Abs(observedReverseLimiter - carSettings.reverseGearLimiter) > 0.000001f)
                throw new InvalidOperationException("Car settings were not applied to the driving vehicle.");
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
        }

        IEnumerator Wait(AsyncOperationHandle operation, float seconds)
        {
            float deadline = Time.realtimeSinceStartup + seconds;
            while (!operation.IsDone && Time.realtimeSinceStartup < deadline) yield return null;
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
                if (error != null) { message = error.Message; Debug.LogError(message); WriteResult(false, 0, ""); Abort(); if (Application.isBatchMode) Application.Quit(1); yield break; }
                if (!next) { stack.Pop(); continue; }
                var child = value as IEnumerator;
                if (child != null) stack.Push(child); else yield return value;
            }
        }
        void WriteResult(bool success, int vehicles, string scene)
        {
            if (string.IsNullOrEmpty(resultPath)) return;
            string temporary = resultPath + ".tmp";
            File.WriteAllText(temporary, JsonUtility.ToJson(new Result { track = track, success = success, vehicles = vehicles, scene = scene, version = ReleaseVersion(), contentApi = 2, settingsVersion = carSettings == null ? 0 : carSettings.settingsVersion, reverseGearLimiter = observedReverseLimiter }));
            if (File.Exists(resultPath)) File.Delete(resultPath);
            File.Move(temporary, resultPath);
        }
        void Abort() { foreach (var request in requests) { try { request.Abort(); } catch (Exception) {} } }
        void OnDestroy() { SceneManager.sceneLoaded -= ApplyCarSettings; if (!loaded) Abort(); }
        void OnGUI()
        {
            if (loaded || Application.isBatchMode) return;
            GUI.skin.label.fontSize = 20;
            GUI.Label(new Rect(24, 24, 900, 60), message);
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
        [Serializable] sealed class Result { public bool success; public int vehicles, version, contentApi, settingsVersion; public float reverseGearLimiter; public string scene, track; }
    }
}
