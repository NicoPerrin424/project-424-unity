using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Fixed arrays during driving; JSON serialization and disk IO happen only after recording stops.
    public sealed class Drive424PairCapture
    {
        public const int MaximumSamples = 12000, MaximumEvents = 4096;
        public const double MaximumSeconds = 600;
        public const long MaximumBytes = 32 * 1024 * 1024;
        [Serializable] public struct SnapshotTiming
        {
            public uint sequence, epoch;
            public double peerSentAt, processedAtMs, pollGapMs, poseAgeMs;
        }
        public sealed class SnapshotTimingBatch
        {
            public const int Capacity = 32;
            readonly SnapshotTiming[] pending = new SnapshotTiming[Capacity];
            readonly double start;
            int count, omitted;
            public SnapshotTimingBatch(double start) { this.start = start; }
            public void Observe(Drive424PairProtocol.State state, double processed, double pollGap, uint epoch)
            {
                if (count == pending.Length) { omitted++; return; }
                pending[count++] = new SnapshotTiming {
                    sequence = state.sequence, epoch = epoch,
                    peerSentAt = state.timed ? Math.Round(state.sentAt, 6) : -1,
                    processedAtMs = Milliseconds(processed - start), pollGapMs = Milliseconds(pollGap),
                    poseAgeMs = state.timed ? Milliseconds(state.poseAge) : -1
                };
            }
            public void AddTo(ref Sample sample)
            {
                sample.snapshotTimingsOmitted = omitted;
                if (count == 0) {
                    sample.snapshotTimings = Array.Empty<SnapshotTiming>();
                    return;
                }
                var timings = new SnapshotTiming[count];
                Array.Copy(pending, timings, count);
                sample.snapshotTimings = timings;
                count = 0;
            }
            static double Milliseconds(double seconds) => Math.Round(seconds * 1000, 3);
        }
        [Serializable] public struct Sample
        {
            public string kind, trackingMode, clockMode, controlRate, predictionFailure;
            public double t, utcMs, receiveAgeMs, receiveGapMs, rttMs, clockOffsetMs, sourceTime, peerSentAt, poseAgeMs;
            public uint peerSequence, targetSequence, acceptedSequence;
            public SnapshotTiming[] snapshotTimings;
            public int snapshotTimingsOmitted;
            public double rawClockOffsetMs, acceptedReceiptAgeMs;
            public int expiryRefreshes, expiryFailures, freshReferenceRetries, freshReferenceRecoveries;
            public int referenceSteer, referenceThrottle, referenceBrake, referenceGear, gateTransitions;
            public bool referenceLift;
            public double gateEnabledSeconds, gateErrorSeconds, gateSettlingSeconds, gateInvalidSeconds, gateStaleSeconds, gateOverlapSeconds;
            public double[] collisionBlockerSeconds, collisionPredictionFailureSeconds;
            public int[] collisionDisableCounts, collisionPredictionDisableCounts;
            public double collisionAgeLimitWithNewerSnapshotSeconds;
            public float collisionConfidence;
            public bool collisionErrorGrace, collisionAgeGrace, collisionVisualSolid;
            public float peakTrackingError, peakFrontForce, peakRearForce;
            public Vector3 predictedPosition, predictedVelocity, predictedAngularVelocity, referenceAngularVelocity;
            public Quaternion predictedRotation;
            public float sourceRate;
            public bool peerTimed;
            public float maxFrameMs, predictionMs, trackingError, frontError, rearError, timeScale, fixedDelta;
            public int positionResets, controlUpdates;
            public float controlStep;
            public int frames, fixedSteps, maxFixedSteps, sent, received, rejected, drainLimitHits, gc0, gc1, gc2, contacts, collisionCallbacks;
            public long managedBytes;
            public bool snapshot, clockReady, predictionValid, clone, fresh, correcting, collisions;
            public bool contactPaused; // Retained as false for existing capture readers.
            public string collisionGate;
            public Vector3 ownerPosition, ownerVelocity, clonePosition, cloneVelocity, referencePosition, referenceVelocity;
            public Quaternion ownerRotation, cloneRotation, referenceRotation;
            public Vector3 frontForce, rearForce, lastCollisionImpulse, ownerAngularVelocity, cloneAngularVelocity;
        }
        [Serializable] struct Event { public string kind, name; public double t; }
        [Serializable] public sealed class Metadata
        {
            public string kind = "metadata";
            public int schemaVersion = 4;
            public string[] collisionBlockers = Drive424PairGateDiagnostics.BlockerNames();
            public string[] collisionPredictionFailures = Drive424PairGateDiagnostics.FailureNames();
            public string unity, appVersion, platform, track, scene, sourceRevision, pidSha256, trackingMode, clockMode, controlRate;
            public float collisionThreshold, collisionErrorGraceMs, collisionAgeGraceMs;
            public bool editor, development;
            public int slot, quality;
            public float fixedDelta;
        }
        [Serializable] sealed class Footer
        {
            public string kind = "end", reason;
            public int samples, events, writtenSamples, writtenEvents;
            public bool complete;
        }
        readonly Sample[] samples;
        readonly Event[] events;
        readonly double start;
        public int SampleCount { get; private set; }
        public int EventCount { get; private set; }
        public bool Recording { get; private set; } = true;
        public string StopReason { get; private set; }
        public Drive424PairCapture(double now, int sampleLimit = MaximumSamples, int eventLimit = MaximumEvents)
        {
            if (sampleLimit < 1 || sampleLimit > MaximumSamples || eventLimit < 1 || eventLimit > MaximumEvents) throw new ArgumentOutOfRangeException();
            start = now; samples = new Sample[sampleLimit]; events = new Event[eventLimit];
        }
        public bool CheckTime(double now)
        {
            if (Recording && now - start >= MaximumSeconds) Stop("time-limit");
            return Recording;
        }
        public void Add(Sample sample, double now)
        {
            if (!CheckTime(now)) return;
            sample.kind = "sample"; sample.t = now - start; samples[SampleCount++] = sample;
            if (SampleCount == samples.Length) Stop("sample-limit");
        }
        public void Mark(string name, double now)
        {
            if (!CheckTime(now)) return;
            events[EventCount++] = new Event { kind = "event", name = name, t = now - start };
            if (EventCount == events.Length) Stop("event-limit");
        }
        public void Stop(string reason) { if (!Recording) return; Recording = false; StopReason = reason; }
        public void Write(string path, Metadata metadata)
        {
            if (Recording) throw new InvalidOperationException("Stop capture before exporting.");
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) {
                long bytes = 0;
                Action<string> line = value => { bytes += Encoding.UTF8.GetByteCount(value) + 1; writer.Write(value); writer.Write('\n'); };
                line(JsonUtility.ToJson(metadata));
                int s = 0, e = 0;
                while (s < SampleCount || e < EventCount) {
                    bool sample = s < SampleCount && (e == EventCount || samples[s].t <= events[e].t);
                    string value = sample ? JsonUtility.ToJson(samples[s]) : JsonUtility.ToJson(events[e]);
                    if (bytes + Encoding.UTF8.GetByteCount(value) + 1024 > MaximumBytes) break;
                    line(value); if (sample) s++; else e++;
                }
                line(JsonUtility.ToJson(new Footer { reason = StopReason, samples = SampleCount, events = EventCount,
                    writtenSamples = s, writtenEvents = e, complete = s == SampleCount && e == EventCount }));
            }
        }
    }
}
