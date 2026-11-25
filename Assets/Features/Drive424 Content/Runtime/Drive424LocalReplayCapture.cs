#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Perrinn.Drive424
{
    public sealed class Drive424LocalReplayCapture : IDisposable
    {
        readonly Drive424LiveConnection connection;
        readonly Drive424PairClient peer;
        readonly List<Drive424LocalReplayData.Sample> samples = new List<Drive424LocalReplayData.Sample>(2600);
        readonly string scenePath;
        readonly int leaseVersion;
        readonly double started = Drive424PairClient.Now;
        readonly int[] counts = new int[2];
        bool disposed;
        public int Count => samples.Count;
        public double Elapsed => Math.Min(60, Drive424PairClient.Now - started);
        public bool Complete => disposed || Elapsed >= 60 || Count >= Drive424LocalReplayData.MaximumSamples
            || !connection.Running || connection.Suspended || connection.LeaseVersion != leaseVersion;
        public Drive424LocalReplayCapture(Drive424LiveConnection connection, Drive424PairClient peer, string scenePath)
        {
            if (connection == null || !connection.Running || connection.IsEditorEcho || peer == null || !peer.HasFreshSnapshot)
                throw new InvalidOperationException("Connect to a live session with another car first.");
            this.connection = connection; this.peer = peer; this.scenePath = scenePath; leaseVersion = connection.LeaseVersion;
            connection.EditorSnapshotSent += Sent; peer.SnapshotProcessed += Received;
        }
        void Sent(Drive424PairProtocol.State state, double now) => Add(0, state, now, state.poseAge, 0);
        void Received(Drive424PairProtocol.State state, double now, double gap, uint epoch)
        {
            var anchor = peer.LatestTimeAnchor;
            // Wait for real clock synchronization; recording must not manufacture a valid prediction.
            if (anchor.valid) Add(1, state, now, anchor.wallAge, epoch);
        }
        void Add(int car, Drive424PairProtocol.State state, double now, double age, uint epoch)
        {
            if (Complete || Time.timeScale != 1 || age < 0 || age > .25 || counts[car] >= 1300) return;
            state.ackSequence = 0; state.ackReceivedAt = 0; state.sentAt = 0;
            state.slot = car; state.replayBot = true;
            samples.Add(new Drive424LocalReplayData.Sample { car = car, time = Math.Max(0, now - started),
                age = age, state = state, epoch = epoch });
            counts[car]++;
        }
        public Drive424LocalReplayData Finish()
        {
            double duration = Math.Max(.001, Elapsed); Dispose();
            if (counts[0] == 0 || counts[1] == 0) throw new InvalidOperationException("Capture needs movement samples from both cars.");
            var data = new Drive424LocalReplayData { scenePath = scenePath, duration = duration, samples = samples.ToArray() };
            data.Validate(); return data;
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; connection.EditorSnapshotSent -= Sent; peer.SnapshotProcessed -= Received;
        }
    }
}
#endif
