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
        Drive424PairCaptureJournal journal;
        Drive424PairGateDiagnostics gates;
        Drive424PairCapture.SnapshotTimingBatch snapshotTimings;
        Drive424PairClient snapshotClient;
        string previousSummary;
        bool saveFinalized;
        double nextSummary;
        float peakError, peakFrontForceSquared, peakRearForceSquared;
        static readonly string[] GateNames = Enum.GetNames(typeof(Drive424PairCollisions.GateReason));
        string directory, previousGate;

        double nextSample;
        int frames, fixedSteps, frameFixedSteps, maxFixedSteps;
        int gc0, gc1, gc2;
        float maxFrameMs;
        public bool Recording => capture != null && capture.Recording;
        public string SavedPath { get; private set; }
        public string Error => journal?.Error;
        public string CapturePath => journal?.Path;
        public Drive424PairCapture.Sample Latest { get; private set; }
        public int SampleCount => capture?.SampleCount ?? 0;
        public string StopReason => capture?.StopReason;
        public void Begin(Drive424PairRuntime session, string outputDirectory, string revision = "unknown", string pidHash = "unknown")
        {
            if (Recording || session == null || !session.Running) throw new InvalidOperationException("A running paired session is required.");
            SaveStopped();
            if (journal != null && !journal.Completion.IsCompleted) throw new InvalidOperationException("Previous capture is still saving.");
            journal?.Dispose();
            runtime = session; ownerBody = session.Owner.GetComponent<Rigidbody>(); directory = outputDirectory;
            DetachGate();
            observedClone = null; cloneBody = null; previousGate = null;
            gates = new Drive424PairGateDiagnostics(); previousSummary = null; saveFinalized = false;
            peakError = peakFrontForceSquared = peakRearForceSquared = 0;
            frames = fixedSteps = frameFixedSteps = maxFixedSteps = 0; maxFrameMs = 0; SavedPath = null;
            double now = Drive424PairClient.Now; nextSample = nextSummary = now;
            gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2);
            metadata = new Drive424PairCapture.Metadata { unity = Application.unityVersion, appVersion = Application.version,
                platform = Application.platform.ToString(), track = session.TrackId, slot = session.Slot,
                scene = session.Owner.gameObject.scene.path, sourceRevision = revision, pidSha256 = pidHash,
                editor = Application.isEditor, development = Debug.isDebugBuild, quality = QualitySettings.GetQualityLevel(), fixedDelta = Time.fixedDeltaTime, trackingMode = session.TrackingMode.ToString(), clockMode = session.ClockMode.ToString(), controlRate = session.ControlRate.ToString(), collisionThreshold = Drive424PairCollisions.MaximumPredictionError,
                collisionErrorGraceMs = (float)(Drive424CollisionConfidence.ErrorGraceSeconds * 1000),
                collisionAgeGraceMs = (float)(Drive424CollisionConfidence.AgeGraceSeconds * 1000) };
            capture = new Drive424PairCapture(now);
            snapshotTimings = new Drive424PairCapture.SnapshotTimingBatch(now);
            string path = Path.Combine(directory, "pair-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".jsonl");
            journal = new Drive424PairCaptureJournal(path, metadata, now); runtime.DiagnosticEvent += Mark;
            snapshotClient = session.Client;
            snapshotClient.SnapshotProcessed += RecordSnapshotTiming;
            Mark("capture-started");
        }
        void RecordSnapshotTiming(Drive424PairProtocol.State state, double processed, double pollGap, uint epoch)
        {
            if (Recording) snapshotTimings.Observe(state, processed, pollGap, epoch);
        }
        public void Mark(string name)
        {
            if (capture == null || !capture.Recording) return;
            double now = Drive424PairClient.Now; int before = capture.EventCount;
            capture.Mark(name, now); if (capture.EventCount > before) journal?.Mark(name, now);
        }
        void FixedUpdate()
        {
            if (!Recording || runtime == null) return;
            fixedSteps++; frameFixedSteps++;
            ObserveClone();
            var reason = collisions == null ? Drive424PairCollisions.GateReason.Unconfigured : collisions.Reason;
            previousGate = collisions == null ? "NoClone" : GateNames[(int)reason];
            gates.Observe(reason, Time.fixedDeltaTime);
            var client = runtime.Client;
            gates.ObserveBlocker(collisions == null ? Drive424PairCollisions.Blocker.NoClone : collisions.CurrentBlocker,
                collisions == null ? Drive424PairPredictionFailure.None : collisions.GatePredictionFailure,
                client.Latest.sequence > client.TrackingState.sequence, Time.fixedDeltaTime);
            if (collisions != null && !float.IsInfinity(collisions.LastPredictionError) && !float.IsNaN(collisions.LastPredictionError))
                peakError = Mathf.Max(peakError, collisions.LastPredictionError);
            var input = observedClone?.Input;
            if (input != null && input.CorrectionActive) {
                peakFrontForceSquared = Mathf.Max(peakFrontForceSquared, input.Front.Force.sqrMagnitude);
                peakRearForceSquared = Mathf.Max(peakRearForceSquared, input.Rear.Force.sqrMagnitude);
            }
        }
        void ObserveClone()
        {
            if (ReferenceEquals(observedClone, runtime.Clone)) return;
            DetachGate();
            observedClone = runtime.Clone;
            cloneBody = observedClone?.Root == null ? null : observedClone.Root.GetComponent<Rigidbody>();
            collisions = observedClone?.Root == null ? null : observedClone.Root.GetComponent<Drive424PairCollisions>();
            if (collisions != null) collisions.ContactDisabled += gates.CountDisable;
        }
        void DetachGate()
        {
            if (!ReferenceEquals(collisions, null)) collisions.ContactDisabled -= gates.CountDisable;
            collisions = null;
        }
        void LateUpdate()
        {
            if (!Recording) { SaveStopped(); return; }
            double now = Drive424PairClient.Now;
            if (!string.IsNullOrEmpty(journal?.Error)) { Stop(journal.Error); return; }
            if (!capture.CheckTime(now) || runtime == null || !runtime.Running) { Stop("session-ended"); return; }
            frames++; maxFrameMs = Mathf.Max(maxFrameMs, Time.unscaledDeltaTime * 1000);
            maxFixedSteps = Math.Max(maxFixedSteps, frameFixedSteps); frameFixedSteps = 0;
            if (now < nextSample) return;
            nextSample = now + .05; // No catch-up burst or per-frame serialization.
            ObserveClone();
            var client = runtime.Client; var input = observedClone?.Input;
            float age = 0; Drive424TrackingTarget target = default;
            bool valid = input != null && input.TryTrackingTarget(now, out target, out age);
            if (now >= nextSummary) {
                nextSummary = now + 1;
                string summary = "state:" + previousGate + ";fresh=" + (input != null && input.Fresh)
                    + ";correcting=" + (input != null && input.CorrectionActive) + ";prediction=" + valid;
                if (summary != previousSummary) { Mark(summary); previousSummary = summary; }
            }
            var sample = new Drive424PairCapture.Sample {
                utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), maxFrameMs = maxFrameMs,
                predictedPosition = target.position, predictedRotation = target.rotation, predictedVelocity = target.velocity,
                predictedAngularVelocity = target.angularVelocity, referenceAngularVelocity = client.Latest.angularVelocity,
                referenceSteer = client.Latest.steer, referenceThrottle = client.Latest.throttle, referenceBrake = client.Latest.brake,
                referenceGear = client.Latest.gear, referenceLift = client.Latest.lift,
                peakTrackingError = peakError, peakFrontForce = Mathf.Sqrt(peakFrontForceSquared), peakRearForce = Mathf.Sqrt(peakRearForceSquared),
                gateTransitions = gates.Transitions, gateEnabledSeconds = gates.Seconds(Drive424PairCollisions.GateReason.Enabled),
                gateErrorSeconds = gates.Seconds(Drive424PairCollisions.GateReason.TrackingError),
                gateSettlingSeconds = gates.Seconds(Drive424PairCollisions.GateReason.Settling),
                gateInvalidSeconds = gates.Seconds(Drive424PairCollisions.GateReason.PredictionInvalid),
                gateStaleSeconds = gates.Seconds(Drive424PairCollisions.GateReason.Stale),
                gateOverlapSeconds = gates.Seconds(Drive424PairCollisions.GateReason.Overlap),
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
                trackingMode = runtime.TrackingMode.ToString(), clockMode = runtime.ClockMode.ToString(), controlRate = runtime.ControlRate.ToString(),
                controlUpdates = input?.ControlUpdates ?? 0, controlStep = input?.ControlStep ?? 0,
                collisionConfidence = collisions == null ? 0 : collisions.Confidence,
                // Preserve the capture field for older readers. Remote car materials now stay as authored.
                collisionVisualSolid = cloneBody != null,
                collisionErrorGrace = collisions != null && collisions.InErrorGrace, collisionAgeGrace = collisions != null && collisions.InAgeGrace,
                rawClockOffsetMs = client.Clock.RawOffset * 1000,
                acceptedSequence = client.TrackingState.sequence, targetSequence = input?.TargetSequence ?? 0,
                acceptedReceiptAgeMs = (now - client.TrackingReceivedAt) * 1000,
                predictionFailure = input == null ? "NoClone" : input.PredictionFailure.ToString(),
                expiryRefreshes = input?.ExpiryRefreshes ?? 0, expiryFailures = input?.ExpiryFailures ?? 0,
                freshReferenceRetries = input?.FreshReferenceRetries ?? 0, freshReferenceRecoveries = input?.FreshReferenceRecoveries ?? 0,
                positionResets = input?.PositionResetCount ?? 0,
                contacts = input?.ContactCount ?? 0, collisionCallbacks = input?.CollisionCount ?? 0,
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
            gates.AddDetails(ref sample);
            snapshotTimings.AddTo(ref sample);
            Latest = sample; int before = capture.SampleCount; capture.Add(sample, now);
            if (capture.SampleCount > before) journal.Add(sample, now);
            frames = fixedSteps = maxFixedSteps = 0; maxFrameMs = 0;
            peakError = peakFrontForceSquared = peakRearForceSquared = 0;
            if (!Recording) SaveStopped();
        }
        static float Finite(float value) => float.IsNaN(value) || float.IsInfinity(value) ? -1 : value;
        public void Stop(string reason = "user-stopped")
        {
            capture?.Stop(reason);
            if (capture != null && journal != null) {
                journal.Finish(capture.StopReason, capture.SampleCount, capture.EventCount);
                journal.Completion.Wait(2000); // Recording is stopped; one bounded drain wait, never per-frame IO.
            }
            SaveStopped();
        }
        void SaveStopped()
        {
            if (capture == null || capture.Recording || saveFinalized) return;
            if (runtime != null) runtime.DiagnosticEvent -= Mark;
            DetachGate();
            if (snapshotClient != null) {
                snapshotClient.SnapshotProcessed -= RecordSnapshotTiming;
                snapshotClient = null;
            }
            if (journal == null) return;
            journal.Finish(capture.StopReason, capture.SampleCount, capture.EventCount);
            if (journal.Completion.IsCompleted) { saveFinalized = true; if (File.Exists(journal.Path)) SavedPath = journal.Path; }
        }
        void OnDisable() { Stop("recorder-disabled"); }
    }
}
