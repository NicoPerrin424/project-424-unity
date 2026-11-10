using System;
using System.IO;
using UnityEngine;
using UnityEngine.Profiling;

namespace Perrinn.Drive424
{
    [DefaultExecutionOrder(10000)]
    public sealed class Drive424PairRecorder : MonoBehaviour
    {
        Drive424PairRuntime runtime;
        Rigidbody ownerBody, cloneBody;
        Drive424PairClone observedClone;
        Drive424PairCollisions collisions;
        Drive424PairCapture capture;
        Drive424PairCapture.Metadata metadata;
        static readonly string[] GateNames = Enum.GetNames(typeof(Drive424PairCollisions.GateReason));
        string directory, previousGate;
        bool previousFresh, previousPrediction, previousCorrection;
        double nextSample;
        int frames, fixedSteps, frameFixedSteps, maxFixedSteps;
        int gc0, gc1, gc2;
        float maxFrameMs;
        public bool Recording => capture != null && capture.Recording;
        public string SavedPath { get; private set; }
        public string Error { get; private set; }
        public Drive424PairCapture.Sample Latest { get; private set; }
        public int SampleCount => capture?.SampleCount ?? 0;
        public string StopReason => capture?.StopReason;
        public void Begin(Drive424PairRuntime session, string outputDirectory, string revision = "unknown", string pidHash = "unknown")
        {
            if (Recording || session == null || !session.Running) throw new InvalidOperationException("A running paired session is required.");
            SaveStopped();
            runtime = session; ownerBody = session.Owner.GetComponent<Rigidbody>(); directory = outputDirectory;
            observedClone = null; cloneBody = null; collisions = null; previousGate = null;
            previousFresh = previousPrediction = previousCorrection = false;
            frames = fixedSteps = frameFixedSteps = maxFixedSteps = 0; maxFrameMs = 0; SavedPath = Error = null;
            double now = Drive424PairClient.Now; nextSample = now;
            gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2);
            metadata = new Drive424PairCapture.Metadata { unity = Application.unityVersion, appVersion = Application.version,
                platform = Application.platform.ToString(), track = session.TrackId, slot = session.Slot,
                scene = session.Owner.gameObject.scene.path, sourceRevision = revision, pidSha256 = pidHash,
                editor = Application.isEditor, development = Debug.isDebugBuild, quality = QualitySettings.GetQualityLevel(), fixedDelta = Time.fixedDeltaTime };
            capture = new Drive424PairCapture(now); runtime.DiagnosticEvent += Mark;
            Mark("capture-started");
        }
        public void Mark(string name) { capture?.Mark(name, Drive424PairClient.Now); }
        void FixedUpdate()
        {
            if (!Recording || runtime == null) return;
            fixedSteps++; frameFixedSteps++;
            ObserveClone();
            string gate = collisions == null ? "NoClone" : GateNames[(int)collisions.Reason];
            if (gate != previousGate) { Mark("collision-gate:" + gate); previousGate = gate; }
            var input = observedClone?.Input;
            bool fresh = input != null && input.Fresh, correcting = input != null && input.CorrectionActive;
            if (fresh != previousFresh) { Mark(fresh ? "controls-fresh" : "controls-stale"); previousFresh = fresh; }
            if (correcting != previousCorrection) { Mark(correcting ? "correction-started" : "correction-suspended"); previousCorrection = correcting; }
        }
        void ObserveClone()
        {
            if (ReferenceEquals(observedClone, runtime.Clone)) return;
            observedClone = runtime.Clone;
            cloneBody = observedClone?.Root == null ? null : observedClone.Root.GetComponent<Rigidbody>();
            collisions = observedClone?.Root == null ? null : observedClone.Root.GetComponent<Drive424PairCollisions>();
        }
        void LateUpdate()
        {
            if (!Recording) { SaveStopped(); return; }
            double now = Drive424PairClient.Now;
            if (!capture.CheckTime(now) || runtime == null || !runtime.Running) { Stop("session-ended"); return; }
            frames++; maxFrameMs = Mathf.Max(maxFrameMs, Time.unscaledDeltaTime * 1000);
            maxFixedSteps = Math.Max(maxFixedSteps, frameFixedSteps); frameFixedSteps = 0;
            if (now < nextSample) return;
            nextSample = now + .05; // No catch-up burst or per-frame serialization.
            ObserveClone();
            var client = runtime.Client; var input = observedClone?.Input;
            float age = 0;
            bool valid = client.HasSnapshot && client.Clock.TryAge(client.Latest, now, out age);
            if (valid != previousPrediction) { Mark(valid ? "prediction-valid" : "prediction-invalid"); previousPrediction = valid; }
            var sample = new Drive424PairCapture.Sample {
                utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), maxFrameMs = maxFrameMs,
                frames = frames, fixedSteps = fixedSteps, maxFixedSteps = maxFixedSteps,
                timeScale = Time.timeScale, fixedDelta = Time.fixedDeltaTime,
                gc0 = GC.CollectionCount(0) - gc0, gc1 = GC.CollectionCount(1) - gc1, gc2 = GC.CollectionCount(2) - gc2,
                managedBytes = Profiler.GetMonoUsedSizeLong(), sent = client.SentCount, received = client.AcceptedCount,
                rejected = client.RejectedCount, drainLimitHits = client.DrainLimitHits, snapshot = client.HasSnapshot,
                peerSequence = client.Latest.sequence, peerTimed = client.Latest.timed, sourceTime = client.Latest.sourceTime,
                peerSentAt = client.Latest.sentAt, poseAgeMs = client.Latest.poseAge * 1000, sourceRate = client.Latest.simulationRate,
                receiveAgeMs = client.HasSnapshot ? (now - client.ReceivedAt) * 1000 : -1, receiveGapMs = client.LastReceiveGap * 1000,
                rttMs = client.Clock.RoundTrip * 1000, clockOffsetMs = client.Clock.Offset * 1000, clockReady = client.Clock.Ready,
                predictionValid = valid, predictionMs = valid ? age * 1000 : -1, clone = cloneBody != null,
                fresh = input != null && input.Fresh, correcting = input != null && input.CorrectionActive,
                contactPaused = input != null && input.ContactPaused, contacts = input?.ContactCount ?? 0, collisionCallbacks = input?.CollisionCount ?? 0,
                lastCollisionImpulse = input == null ? Vector3.zero : input.LastCollisionImpulse,
                trackingError = input == null ? -1 : Finite(input.PredictionError),
                frontError = input?.Front == null ? -1 : Finite(input.Front.Error), rearError = input?.Rear == null ? -1 : Finite(input.Rear.Error),
                frontForce = input?.Front == null ? Vector3.zero : input.Front.Force, rearForce = input?.Rear == null ? Vector3.zero : input.Rear.Force,
                collisionGate = previousGate ?? "NoClone", collisions = collisions != null && collisions.IsColliding,
                ownerPosition = ownerBody.position, ownerRotation = ownerBody.rotation, ownerVelocity = ownerBody.velocity, ownerAngularVelocity = ownerBody.angularVelocity,
                clonePosition = cloneBody == null ? Vector3.zero : cloneBody.position, cloneRotation = cloneBody == null ? Quaternion.identity : cloneBody.rotation,
                cloneVelocity = cloneBody == null ? Vector3.zero : cloneBody.velocity,
                cloneAngularVelocity = cloneBody == null ? Vector3.zero : cloneBody.angularVelocity,
                referencePosition = client.Latest.position, referenceRotation = client.Latest.rotation, referenceVelocity = client.Latest.velocity
            };
            Latest = sample; capture.Add(sample, now);
            frames = fixedSteps = maxFixedSteps = 0; maxFrameMs = 0;
            if (!Recording) SaveStopped();
        }
        static float Finite(float value) => float.IsNaN(value) || float.IsInfinity(value) ? -1 : value;
        public void Stop(string reason = "user-stopped") { capture?.Stop(reason); SaveStopped(); }
        void SaveStopped()
        {
            if (capture == null || capture.Recording || SavedPath != null || Error != null) return;
            if (runtime != null) runtime.DiagnosticEvent -= Mark;
            try {
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "pair-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".jsonl");
                capture.Write(path, metadata); SavedPath = path;
            } catch (Exception) { Error = "Capture could not be saved. Check the local diagnostics directory."; }
        }
        void OnDisable() { Stop("recorder-disabled"); }
    }
}
