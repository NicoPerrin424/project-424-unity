using System;
using Perrinn424.Utilities;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    // Fixed 20 Hz, bounded draining and one latest remote snapshot. No Firebase or logs.
    public sealed class Drive424PairClient : IDisposable
    {
        readonly Drive424PairAdmission admission;
        readonly bool autopilotAllowed;
        public bool AutopilotAllowed => autopilotAllowed && admission != null && admission.Valid;
        readonly byte[] key, ticket;
        public Drive424PairClock Clock { get; } = new Drive424PairClock();
        public Drive424TrackingFilter Tracking { get; } = new Drive424TrackingFilter();
        public Drive424PairProtocol.State TrackingState { get; private set; }
        public double TrackingReceivedAt { get; private set; }
        public Drive424PairTimeAnchor LatestTimeAnchor { get; private set; }
        public Drive424PairTimeAnchor TrackingTimeAnchor { get; private set; }
        UdpClient socket;
        readonly bool peerOnly;
        uint sequence, remoteSequence;
        int sentCount;
        public int SentCount => sentCount;
        public int AcceptedCount { get; private set; }
        public int RejectedCount { get; private set; }
        public int DrainLimitHits { get; private set; }
        public double LastReceiveGap { get; private set; }
        public Drive424ClonePresentation Presentation { get; } = new Drive424ClonePresentation();
        public Drive424ClonePrediction ClonePrediction { get; } = new Drive424ClonePrediction();
        public uint ReferenceEpoch { get; private set; }
        double nextSend, lastReceive, lastSourceTime, lastPoll;
        IDisposable realTimeLease;
        public event Action<Drive424PairProtocol.State, double, double, uint> SnapshotProcessed;
        public string Status { get; private set; } = "Waiting for the other driver…";
        public bool Running => peerOnly || socket != null;
        public bool HasSnapshot { get; private set; }
        public bool UsesRecordingClock { get; private set; }
        public bool HasFreshSnapshot => HasSnapshot && (UsesRecordingClock
            ? LatestTimeAnchor.wallAge + Math.Max(0, Time.timeAsDouble - LatestTimeAnchor.fixedTime) <= .25
            : Now - ReceivedAt <= .25);
        public Drive424PairProtocol.State Latest { get; private set; }
        public double ReceivedAt { get; private set; }
        public static double Now => (double)System.Diagnostics.Stopwatch.GetTimestamp() / System.Diagnostics.Stopwatch.Frequency;
        internal Drive424PairClient() { peerOnly = true; }
        public Drive424PairClient(Drive424PairAdmission value)
        {
            if (value == null || !value.Valid) throw new InvalidOperationException("Driving session expired.");
            autopilotAllowed = Drive424AutopilotPermission.Verify(value);
            admission = value; key = Convert.FromBase64String(value.key); ticket = Convert.FromBase64String(value.ticket);
            if (key.Length != 32 || ticket.Length < 40 || ticket.Length > 896) throw new InvalidOperationException("Invalid driving session.");
            socket = new UdpClient(AddressFamily.InterNetwork);
            socket.Client.ReceiveBufferSize = 16384; socket.Client.SendBufferSize = 8192;
            socket.Connect(IPAddress.Parse(value.host), value.port);
            value.key = null; value.ticket = null;
            lastPoll = lastReceive = Now;
            realTimeLease = TimeScaleController.RequireRealTime();
        }
        internal void AttachAfterReset(Perrinn424CarController car)
        {
            if (!Running || admission == null || !admission.Valid) { Dispose(); return; }
            Drive424PairRuntime.AttachAfterReset(car, admission, this);
        }
        public void Step(Perrinn424CarController car)
        {
            if (!Running) return;
            TimeScaleController.EnforceRealTime();
            double now = Now;
            double pollGap = now - lastPoll;
            lastPoll = now;
            if (!admission.Valid || sentCount >= admission.PacketBudget) { Status = "Driving session expired"; Dispose(); return; }
            if (HasSnapshot && now - lastReceive > 5) {
                ResetRemoteReference();
                Status = "Waiting for the other driver…";
            }
            try {
                for (int i = 0; i < 8 && socket.Available > 0; i++) {
                    IPEndPoint peer = null; byte[] bytes = socket.Receive(ref peer);
                    if (!Drive424PairProtocol.Decode(bytes, key, admission.slot, out var state)
                        || !Accept(state, now, pollGap)) RejectedCount++;
                }
                if (socket.Available > 0) DrainLimitHits++;
                if (Time.timeScale <= 0 || now < nextSend) return;
                nextSend = now + .05; // Never queue or catch up.
                sequence = NextSequence(sequence, admission.SequenceOrigin, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                sentCount++;
                var stateToSend = Capture(car); stateToSend.sequence = sequence;
                stateToSend.timed = true; stateToSend.ackSequence = HasSnapshot ? Latest.sequence : 0;
                stateToSend.ackReceivedAt = HasSnapshot ? ReceivedAt : 0;
                stateToSend.poseAge = Math.Max(0, Math.Min(.25, (Drive424LiveFrameClock.AtPoll(now,Time.timeAsDouble) - Time.fixedTimeAsDouble) / Time.timeScale));
                stateToSend.simulationRate = Mathf.Clamp(Time.timeScale, .001f, 2);
                stateToSend.sentAt = now; stateToSend.sourceTime = Time.fixedTimeAsDouble; stateToSend.slot = admission.slot;
                byte[] packet = Drive424PairProtocol.Encode(stateToSend, ticket, key);
                Clock.Record(sequence, now);
                socket.Send(packet, packet.Length);
            } catch (SocketException) { Status = "Driving connection unavailable"; Dispose(); }
              catch (ObjectDisposedException) { Dispose(); }
        }
        public static Drive424PairClient CreateRecordingPeer() => new Drive424PairClient();
        // Recorded receipts use the current physics timeline, without inventing network acknowledgements.
        public bool RebaseRecording(double now, double age)
        {
            if (!peerOnly || !HasSnapshot || double.IsNaN(age) || double.IsInfinity(age) || age < 0 || age > .25) return false;
            LatestTimeAnchor = Drive424PairPredictionTime.AtReceipt(Latest.sequence,age,Time.timeAsDouble,Time.fixedTimeAsDouble,1);
            if (TrackingState.sequence == Latest.sequence) { TrackingTimeAnchor = LatestTimeAnchor; TrackingReceivedAt = now; }
            ReceivedAt = lastReceive = now;
            return true;
        }
        public bool AcceptRecording(Drive424PairProtocol.State state, double now, double age)
        {
            if (!peerOnly || !state.timed || double.IsNaN(age) || double.IsInfinity(age)
                || age < 0 || age > .25) return false;
            state.replayBot = true;
            state.ackSequence = 0; state.ackReceivedAt = 0; state.sentAt = now;
            if (!Accept(state, now)) return false;
            UsesRecordingClock = true;
            var anchor = Drive424PairPredictionTime.AtReceipt(state.sequence,age,Time.timeAsDouble,Time.fixedTimeAsDouble,1);
            LatestTimeAnchor = anchor;
            if (TrackingState.sequence == state.sequence) TrackingTimeAnchor = anchor;
            return true;
        }
#if UNITY_EDITOR
        public static Drive424PairClient CreateEditorReplay() => CreateRecordingPeer();
        public bool AcceptEditorReplay(Drive424PairProtocol.State state, double now, double age) => AcceptRecording(state, now, age);
        internal bool AcceptEditorEcho(Drive424PairProtocol.State state, double now)
        {
            if (!peerOnly || double.IsNaN(now) || double.IsInfinity(now) || double.IsNaN(state.sentAt)
                || double.IsInfinity(state.sentAt) || double.IsNaN(state.sourceTime) || double.IsInfinity(state.sourceTime)
                || state.sourceTime < 0 || state.slot != 1 || !state.timed
                || float.IsNaN(state.simulationRate) || float.IsInfinity(state.simulationRate) || state.simulationRate <= 0 || state.simulationRate > 2
                || Time.timeScale <= 0 || now < state.sentAt || now - state.sentAt > .25
                || state.sourceTime > Time.fixedTimeAsDouble || !Accept(state, now)) return false;
            var anchor = new Drive424PairTimeAnchor { valid = true, sequence = state.sequence,
                fixedTime = Time.fixedTimeAsDouble, localRate = Time.timeScale,
                wallAge = (Time.fixedTimeAsDouble - state.sourceTime) / state.simulationRate };
            LatestTimeAnchor = anchor;
            if (TrackingState.sequence == state.sequence) TrackingTimeAnchor = anchor;
            return true;
        }
#endif
        internal bool Accept(Drive424PairProtocol.State state, double now, double pollGap = 0)
        {
            if (state.sequence <= remoteSequence) return false;
            AcceptedCount++;
            if (now > lastReceive) LastReceiveGap = remoteSequence == 0 ? 0 : now - lastReceive;
            if (HasSnapshot && state.sourceTime < lastSourceTime) ResetRemoteReference();
            Clock.Observe(state, now);
            LatestTimeAnchor = Drive424PairPredictionTime.Capture(Clock, state, now, Time.fixedTimeAsDouble, Time.timeScale,Drive424LiveFrameClock.AtPoll(now,Time.timeAsDouble));
            if (Tracking.Push(Drive424TrackingReference.FromPair(state), state.sourceTime, state.simulationRate)) {
                // A confirmed source relocation needs fresh physical height/suspension state.
                // Recreate through the existing epoch path; never revive the removed PID recovery.
                if(Tracking.Relocated){ReferenceEpoch++;ClonePrediction.Reset();}
                TrackingState = state; TrackingReceivedAt = now; TrackingTimeAnchor = LatestTimeAnchor;
                ClonePrediction.Push(state, ReferenceEpoch);
            }
            remoteSequence = state.sequence; lastSourceTime = state.sourceTime;
            Latest = state; ReceivedAt = lastReceive = now; HasSnapshot = true;
            Status = !state.timed ? "Other player needs a timing-compatible update" : "";
            SnapshotProcessed?.Invoke(state, now, pollGap, ReferenceEpoch);
            return true;
        }
        internal void ResetPeerLease()
        {
            ResetRemoteReference();
            remoteSequence = 0;
            lastSourceTime = lastReceive = 0;
        }
        internal void ForgetStalePeer(double now)
        {
            if (HasSnapshot && now - lastReceive > 5) ResetRemoteReference();
        }
        void ResetRemoteReference()
        {
            ReferenceEpoch++;
            HasSnapshot = false; UsesRecordingClock = false;
            Latest = TrackingState = default;
            LatestTimeAnchor = TrackingTimeAnchor = default;
            ReceivedAt = TrackingReceivedAt = 0;
            Clock.Reset();
            Tracking.Reset(); ClonePrediction.Reset();
        }
        public static uint NextSequence(uint previous, long issuedAt, long utcNow) =>
            (uint)Math.Max(previous + 1L, Math.Max(1L, utcNow - issuedAt + 1));
        public static Drive424PairProtocol.State Capture(Perrinn424CarController car)
        {
            var body = car.GetComponent<Rigidbody>();
            var input = car.data.Get(Channel.Input);
            return new Drive424PairProtocol.State {
                steer = (short)Mathf.RoundToInt(Mathf.Clamp(car.steerAngle / (car.steering.steeringWheelRange * .5f), -1, 1) * 10000),
                throttle = (ushort)Mathf.RoundToInt(Mathf.Clamp01(car.throttlePosition) * 10000),
                brake = (ushort)Mathf.RoundToInt(Mathf.Clamp01(car.brakePosition) * 10000),
                gear = (short)Mathf.Clamp(car.gear + 1, 0, 2), lift = input[InputData.Retarder] != 0,
                position = body.position, rotation = body.rotation, velocity = body.GetPointVelocity(body.position), angularVelocity = body.angularVelocity
            };
        }
        public void Dispose()
        {
            realTimeLease?.Dispose(); realTimeLease = null;
            var current = socket; socket = null;
            if (current == null) return;
            try {
                if (sentCount < admission.PacketBudget) {
                    var state = Latest; state.sequence = ++sequence; state.slot = admission.slot;
                    state.rotation = Quaternion.identity; state.sentAt = Now; state.sourceTime = Time.fixedTimeAsDouble;
                    var stop = Drive424PairProtocol.Encode(state, ticket, key, 2); current.Send(stop, stop.Length);
                }
            } catch (SocketException) { }
            finally { current.Close(); Array.Clear(key, 0, key.Length); Array.Clear(ticket, 0, ticket.Length); }
            HasSnapshot = false;
        }
    }
}
