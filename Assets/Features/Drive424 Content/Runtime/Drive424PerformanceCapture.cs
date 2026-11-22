using System;
using System.IO;
using System.Threading.Tasks;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.XR;

namespace Perrinn.Drive424
{
    // Created only by the explicit admin test. Recorders exist only during a capture.
    [DefaultExecutionOrder(20000)]
    public sealed class Drive424PerformanceCapture : MonoBehaviour
    {
        [Serializable] sealed class Header
        {
            public string type = "metadata", format = "drive424-performance-v1";
            public string utc, unity, application, platform, cpu, gpu, graphicsApi, scene;
            public string notes = "All times are milliseconds. -1 means unavailable, never zero-filled. CPU marker times include waits and are not additive. XR GPU timing is provider-reported. Samples use previous-frame counters; no exact cross-counter alignment is guaranteed. confirmedOwnedBots is the last authenticated status, not a live census. No Meta ASW state is collected. Capture excludes disk serialization, but sampling has overhead.";
            public int processors, ramMb, vramMb;
            public bool editor, development;
            public float fixedDelta, refreshHz;
            public int targetFps, vSync;
        }

        Drive424LiveRuntime runtime;
        Drive424ReplayControl access;
        Drive424PerformanceReport report;
        ProfilerRecorder main, render, gc, draws, triangles;
        double started, previous;
        int fixedSteps, previousGc;
        string header, output;
        Task saving;
        public bool Recording => report != null;
        public bool Saving => saving != null && !saving.IsCompleted;
        public string SavedPath { get; private set; }
        public string Error { get; private set; }
        public int ElapsedSeconds => Recording ? (int)(Drive424PairClient.Now - started) : 0;
        public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PERRINN", "Drive424", "Diagnostics");

        internal static Drive424PerformanceCapture Find(Drive424GraphicsTests tests)
        {
            if (!tests) return null;
            return tests.GetComponent<Drive424PerformanceCapture>() ?? tests.gameObject.AddComponent<Drive424PerformanceCapture>();
        }

        internal bool Begin(Drive424GraphicsTests tests)
        {
            if (Recording || Saving || !tests || !tests.Allowed) return false;
            runtime = tests.GetComponent<Drive424LiveRuntime>();
            if (!runtime || !runtime.Running) return false;
            access = tests.Access;
            Error = null; SavedPath = null; saving = null;
            try {
                output = Path.Combine(DirectoryPath, "performance-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".jsonl");
                header = JsonUtility.ToJson(new Header { utc = DateTime.UtcNow.ToString("O"), unity = Application.unityVersion,
                    application = Application.version, platform = Application.platform.ToString(), cpu = SystemInfo.processorType,
                    gpu = SystemInfo.graphicsDeviceName, graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                    scene = runtime.gameObject.scene.name, processors = SystemInfo.processorCount, ramMb = SystemInfo.systemMemorySize,
                    vramMb = SystemInfo.graphicsMemorySize, editor = Application.isEditor, development = Debug.isDebugBuild,
                    fixedDelta = Time.fixedDeltaTime, refreshHz = XRDevice.refreshRate, targetFps = Application.targetFrameRate,
                    vSync = QualitySettings.vSyncCount });
                main = Counter(ProfilerCategory.Internal, "Main Thread");
                render = Counter(ProfilerCategory.Internal, "Render Thread");
                gc = Counter(ProfilerCategory.Memory, "GC Allocated In Frame");
                draws = Counter(ProfilerCategory.Render, "Draw Calls Count");
                triangles = Counter(ProfilerCategory.Render, "Triangles Count");
                report = new Drive424PerformanceReport();
                started = previous = Drive424PairClient.Now;
                fixedSteps = 0; previousGc = Collections();
                return true;
            } catch (Exception) { DisposeCounters(); report = null; Error = "Could not start performance recording"; return false; }
        }

        static ProfilerRecorder Counter(ProfilerCategory category, string name)
        {
            // Marker availability differs between Editor, Development and Release players.
            try { return ProfilerRecorder.StartNew(category, name, 1); }
            catch (Exception) { return default; }
        }
        static long Value(ProfilerRecorder recorder) => recorder.Valid && recorder.Count > 0 ? recorder.LastValue : -1;
        static float Milliseconds(ProfilerRecorder recorder) { long value = Value(recorder); return value < 0 ? -1 : value / 1000000f; }
        static int Collections() => GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2);

        void FixedUpdate() { if (Recording) fixedSteps++; }
        void LateUpdate()
        {
            if (!Recording) return;
            if (!runtime || !runtime.Running || access != runtime.Connection.Replay || !access.Admin) { Stop("session or admin access ended"); return; }
            double now = Drive424PairClient.Now;
            int peers = 0;
            for (int slot = 0; slot < Drive424LiveConnection.Capacity; slot++)
                if (runtime.Connection.Peer(slot)?.HasFreshSnapshot == true) peers++;
            float gpuSeconds;
            bool gpuAvailable = XRStats.TryGetGPUTimeLastFrame(out gpuSeconds);
            int collections = Collections();
            var frame = new Drive424PerformanceReport.Frame { seconds = now - started, frameMs = (now - previous) * 1000,
                mainThreadMs = Milliseconds(main), renderThreadMs = Milliseconds(render),
                xrGpuMs = gpuAvailable && gpuSeconds > 0 && !float.IsInfinity(gpuSeconds) && !float.IsNaN(gpuSeconds) ? gpuSeconds * 1000 : -1,
                gcBytes = Value(gc), drawCalls = Value(draws), triangles = Value(triangles),
                gcCollections = collections - previousGc, fixedSteps = fixedSteps, freshPeers = peers,
                confirmedOwnedBots = access.Count, adminStatusFresh = access.Fresh,
                timeScale = Time.timeScale, focused = Application.isFocused,
                msaa = QualitySettings.antiAliasing, shadows = (int)QualitySettings.shadows,
                shadowResolution = (int)QualitySettings.shadowResolution, shadowDistance = QualitySettings.shadowDistance,
                shadowCascades = QualitySettings.shadowCascades, eyeScale = XRSettings.eyeTextureResolutionScale,
                eyeWidth = XRSettings.eyeTextureWidth, eyeHeight = XRSettings.eyeTextureHeight };
            previous = now; fixedSteps = 0; previousGc = collections;
            if (!report.Add(frame)) Stop(report.StopReason);
        }

        public void Stop(string reason = "stopped by driver")
        {
            if (!Recording) return;
            var completed = report;
            report = null;
            DisposeCounters();
            string path = output, metadata = header;
            double seconds = Math.Min(Drive424PerformanceReport.MaximumSeconds, Drive424PairClient.Now - started);
            saving = Task.Run(() => completed.Write(path, metadata, reason, seconds));
        }

        void Update()
        {
            if (saving == null || !saving.IsCompleted) return;
            if (saving.IsFaulted) { var observed = saving.Exception; Error = "Could not save performance report · Check Documents folder and free space"; }
            else SavedPath = output;
            saving = null;
        }
        void DisposeCounters() { main.Dispose(); render.Dispose(); gc.Dispose(); draws.Dispose(); triangles.Dispose(); }
        void OnDisable() => Stop("capture owner disabled");
        void OnApplicationQuit()
        {
            Stop("application exit");
            // A bounded wait gives the single background write a chance to finish at normal exit.
            try { saving?.Wait(2000); } catch (AggregateException) { }
        }
    }
}
