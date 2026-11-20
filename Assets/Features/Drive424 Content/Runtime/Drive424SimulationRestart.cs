using System;
using System.Collections;
using System.Collections.Generic;
using EdyCommonTools;
using UnityEngine;
using UnityEngine.SceneManagement;
using VersionCompatibility;

namespace Perrinn.Drive424
{
    // One owner survives replacement of the driving scene. Loaders supply only loading.
    public sealed class Drive424SimulationRestart : MonoBehaviour
    {
        static Drive424SimulationRestart instance;
        public static Func<IEnumerator> ReloadCircuit;
        public static Func<bool> CanRestart;
        public static bool InProgress => instance && instance.busy;
        bool busy, ownsPause;
        UnityKey hotkey;
        SceneReload ownedShortcut;
        float resumeScale;
        Perrinn424CarController driver;
        Drive424GridTransition transition;
        RestartSession session;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { instance = null; ReloadCircuit = null; CanRestart = null; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Initialize() => Ensure();

        static Drive424SimulationRestart Ensure()
        {
            if (!instance) {
                var root = new GameObject("Simulation restart");
                instance = root.AddComponent<Drive424SimulationRestart>();
                DontDestroyOnLoad(root);
            }
            return instance;
        }
        void OnEnable()
        {
            if (instance && instance != this) { Destroy(gameObject); return; }
            instance = this;
            SceneManager.sceneLoaded += SceneLoaded;
            SceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
        }
        void SceneLoaded(Scene scene, LoadSceneMode mode)
        {
            var car = ResolveDriver();
            if (!car) { hotkey = UnityKey.None; return; }
            if (car.gameObject.scene != scene) return;
            if (busy && transition != null) {
                transition.BindFeedback(car);
                transition.Step(Drive424PairClient.Now, Time.frameCount);
            }
            hotkey = UnityKey.None;
            foreach (var shortcut in FindObjectsOfType<SceneReload>()) {
                if (shortcut.gameObject.scene != scene || (!shortcut.isActiveAndEnabled && shortcut != ownedShortcut)) continue;
                ownedShortcut = shortcut;
                hotkey = shortcut.hotkey;
                shortcut.enabled = false;
            }
        }
        void Update()
        {
            if (!busy && hotkey != UnityKey.None && UnityInput.GetKeyDown(hotkey)) Request();
        }
        static Perrinn424CarController ResolveDriver()
        {
            var camera = Camera.main;
#if UNITY_EDITOR
            var viewedOwner = Drive424EditorCameraOwner.Resolve(camera) as Perrinn424CarController;
            if (viewedOwner) return viewedOwner;
#endif
            var owner = camera ? camera.GetComponentInParent<Perrinn424CarController>() : null;
            if (owner) return owner;
            var cars = FindObjectsOfType<Perrinn424CarController>();
            return cars.Length == 1 ? cars[0] : null;
        }
        public static bool Request()
        {
            var controller = Ensure();
            if (controller.busy || (CanRestart != null && !CanRestart())) return false;
            var car = ResolveDriver();
            if (!car) return false;
            controller.driver = car;
            controller.resumeScale = Time.timeScale > 0 ? Time.timeScale : 1;
            controller.busy = true;
            controller.StartCoroutine(controller.Guard(controller.Restart()));
            return true;
        }
        IEnumerator Restart()
        {
            var scene = driver.gameObject.scene;
            transition = new Drive424GridTransition(transform);
            transition.BindFeedback(driver);
            transition.Begin(Drive424PairClient.Now);
            while (!transition.Step(Drive424PairClient.Now, Time.frameCount)) yield return null;
            Time.timeScale = 0; ownsPause = true;
            session = new RestartSession(driver);
            if (ReloadCircuit != null) yield return ReloadCircuit();
            else {
#if UNITY_EDITOR
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path,
                    new LoadSceneParameters(LoadSceneMode.Single));
#else
                var loading = SceneManager.LoadSceneAsync(scene.buildIndex, LoadSceneMode.Single);
                while (!loading.isDone) yield return null;
#endif
            }
            // The Editor scene API returns before its replacement objects are ready.
            var replacement = ResolveDriver();
            while (!replacement || ReferenceEquals(replacement, driver)) {
                yield return null;
                replacement = ResolveDriver();
            }
            driver = replacement;
            // sceneLoaded/OnEnable complete before the first resumed physics step.
            transition.BindFeedback(driver);
            driver.SetStandingStartTransition(true);
            session.Restore(driver);
            Time.timeScale = resumeScale; ownsPause = false;
            yield return null;
            transition.Placed(Drive424PairClient.Now);
            while (transition.Active) {
                transition.Step(Drive424PairClient.Now, Time.frameCount);
                yield return null;
            }
        }
        IEnumerator Guard(IEnumerator operation)
        {
            var stack = new Stack<IEnumerator>(); stack.Push(operation);
            double deadline = Drive424PairClient.Now + 130;
            try {
                while (stack.Count > 0) {
                    bool next = false; object value = null; Exception error = null;
                    try {
                        if (Drive424PairClient.Now > deadline) throw new TimeoutException("Restarting the simulation timed out.");
                        next = stack.Peek().MoveNext();
                        if (next) value = stack.Peek().Current;
                    } catch (Exception exception) { error = exception; }
                    if (error != null) { Debug.LogError("Simulation restart failed: " + error.Message); yield break; }
                    if (!next) { (stack.Pop() as IDisposable)?.Dispose(); continue; }
                    if (value is IEnumerator child) {
                        if (stack.Count >= 16) { Debug.LogError("Simulation restart exceeded its operation limit."); yield break; }
                        stack.Push(child);
                    } else yield return value;
                }
            } finally {
                while (stack.Count > 0) (stack.Pop() as IDisposable)?.Dispose();
                Cleanup();
            }
        }
        void Cleanup()
        {
            session?.Dispose(); session = null;
            transition?.Dispose(); transition = null;
            if (driver) driver.SetStandingStartTransition(false);
            if (ownsPause) Time.timeScale = resumeScale;
            ownsPause = false;
            driver = null; busy = false;
        }
        void OnDisable()
        {
            SceneManager.sceneLoaded -= SceneLoaded;
            StopAllCoroutines();
            if (busy) Cleanup();
        }
        void OnDestroy() { if (instance == this) instance = null; }

        sealed class RestartSession : IDisposable
        {
            Drive424LiveConnection live;
            Drive424PairClient pair;
            public RestartSession(Perrinn424CarController car)
            {
                live = car.GetComponent<Drive424LiveRuntime>()?.DetachForReset();
                pair = car.GetComponent<Drive424PairRuntime>()?.DetachForReset();
            }
            public void Restore(Perrinn424CarController car)
            {
                live?.AttachAfterReset(car); live = null;
                pair?.AttachAfterReset(car); pair = null;
            }
            public void Dispose() { live?.Dispose(); pair?.Dispose(); live = null; pair = null; }
        }
    }
}
