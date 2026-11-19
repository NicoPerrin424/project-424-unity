#if UNITY_EDITOR
using System;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

namespace Perrinn.Drive424.Editor
{
    public sealed class Drive424InputClient : IDisposable
    {
        struct Pending { public Drive424InputProtocol.State state; public double simulationTime; public bool echoed, hasMotion; public Drive424PairProtocol.State motion; }
        readonly Pending[] pending = new Pending[128];
        readonly float[] roundTrips = new float[128], sorted = new float[128];
        readonly byte[] ticket, key;
        readonly Drive424EchoAdmission admission;
        UdpClient socket;
        readonly bool negotiateHorizontalVelocity;
        bool useHorizontalVelocity, formatConfirmed;
        int probePackets;
        uint sequence;
        Drive424InputProtocol.State lastSent;
        int confirmed, lost, tripCount, receiveWindow, uploadWindow, downloadWindow;
        double started, lastReceive, nextSend, windowAt, probeDeadline;
        float previousTrip;
        public bool Running => socket != null;
        public bool HasSnapshot { get; private set; }
        public Drive424InputProtocol.State Latest { get; private set; }
        // Local metadata for the authenticated echoed pose; never sent over UDP.
        public double LatestSimulationTime { get; private set; }
        public bool HasReturnedMotion { get; private set; }
        public Drive424PairProtocol.State LatestMotion { get; private set; }
        public string Status { get; private set; } = "Off";
        public float Rtt { get; private set; }
        public float P95 { get; private set; }
        public float Jitter { get; private set; }
        public float ReceiveHz { get; private set; }
        public float Upload { get; private set; }
        public float Download { get; private set; }
        public int Frequency => 20;
        public float Loss => confirmed + lost == 0 ? 0 : 100f * lost / (confirmed + lost);
        public static double Now => (double)System.Diagnostics.Stopwatch.GetTimestamp() / System.Diagnostics.Stopwatch.Frequency;
        public Drive424InputClient(Drive424EchoAdmission data, bool negotiateHorizontalVelocity = true) {
            this.negotiateHorizontalVelocity = negotiateHorizontalVelocity;
            admission = data; ticket = Convert.FromBase64String(data.ticket); key = Convert.FromBase64String(data.key); }
        public bool Start()
        {
            if (Running) return true;
            if (!admission.Valid) { Status = "Expired — reconnect from Input clone test"; return false; }
            try {
                socket = new UdpClient(AddressFamily.InterNetwork);
                socket.Client.ReceiveBufferSize = 16384; socket.Client.SendBufferSize = 8192;
                socket.Connect(IPAddress.Parse(admission.host), admission.port);
                Array.Clear(pending, 0, pending.Length); Array.Clear(roundTrips, 0, roundTrips.Length);
                confirmed = lost = tripCount = receiveWindow = uploadWindow = downloadWindow = 0;
                Rtt = P95 = Jitter = ReceiveHz = Upload = Download = previousTrip = 0;
                useHorizontalVelocity = negotiateHorizontalVelocity; formatConfirmed = !negotiateHorizontalVelocity; probePackets = 0; probeDeadline = 0;
                started = lastReceive = nextSend = windowAt = Now; HasSnapshot = HasReturnedMotion = false; LatestMotion = default; LatestSimulationTime = 0; Status = "Connecting…";
                return true;
            } catch (SocketException) { Stop("Connection unavailable"); return false; }
        }
        public void Step(Drive424InputProtocol.State controls, bool paused, Drive424PairProtocol.State? motion = null)
        {
            if (!Running) return;
            double now = Now;
            if (!formatConfirmed && probeDeadline > 0 && now >= probeDeadline) {
                useHorizontalVelocity = false; formatConfirmed = true;
            }
            if (!admission.Valid || now - started >= 600 || sequence >= 12000) { Stop("Expired — reconnect from Input clone test"); return; }
            try {
                for (int i = 0; i < 8 && socket.Available > 0; i++) {
                    IPEndPoint peer = null; var packet = socket.Receive(ref peer); downloadWindow += packet.Length;
                    Drive424InputProtocol.State state;
                    if (!Drive424InputProtocol.Decode(packet, ticket, key, out state) || state.sequence > sequence || now - state.sentAt > 2 || state.sentAt > now) continue;
                    int index = (int)(state.sequence % pending.Length); var original = pending[index];
                    if (original.state.sequence != state.sequence || original.echoed || original.state.sentAt != state.sentAt) continue;
                    if (original.state.steer != state.steer || original.state.throttle != state.throttle || original.state.brake != state.brake
                        || original.state.gear != state.gear || original.state.lift != state.lift
                        || !original.state.position.Equals(state.position) || original.state.heading != state.heading
                        || original.state.hasHorizontalVelocity != state.hasHorizontalVelocity
                        || (state.hasHorizontalVelocity && !original.state.horizontalVelocity.Equals(state.horizontalVelocity))) continue;
                    original.echoed = true; pending[index] = original; confirmed++; receiveWindow++;
                    float trip = (float)(now - state.sentAt) * 1000;
                    roundTrips[tripCount % roundTrips.Length] = trip; tripCount++;
                    Jitter = tripCount == 1 ? 0 : Mathf.Lerp(Jitter, Mathf.Abs(trip - previousTrip), .1f);
                    previousTrip = trip; Rtt = tripCount == 1 ? trip : Mathf.Lerp(Rtt, trip, .1f);
                    if (!HasSnapshot || state.sequence > Latest.sequence) {
                        if (!formatConfirmed && now - state.sentAt <= .25) { useHorizontalVelocity = state.hasHorizontalVelocity; formatConfirmed = true; }
                        Latest = state; LatestSimulationTime = original.simulationTime; HasSnapshot = true;
                        HasReturnedMotion = original.hasMotion; LatestMotion = original.hasMotion ? original.motion : default;
                        lastReceive = now; Status = "Live"; }
                }
                if (paused) lastReceive = now;
                if (now - lastReceive > 5) { Stop("No echo — try again"); return; }
                // At most four ordinary-cadence probes, with a 250 ms startup deadline.
                // Legacy fallback uses the existing sample budget, never extra requests.
                bool waitingForProbe = !formatConfirmed && probePackets >= 4 && now < probeDeadline;
                if (!paused && now >= nextSend && !waitingForProbe) {
                    if (!formatConfirmed && probePackets >= 4) { useHorizontalVelocity = false; formatConfirmed = true; }
                    nextSend = now + 1d / Frequency; // Never catch up or queue stale frames after a stall.
                    var state = controls; state.hasHorizontalVelocity = useHorizontalVelocity;
                    if (!formatConfirmed) {
                        if (probeDeadline == 0) probeDeadline = now + .25;
                        probePackets++;
                    }
                    state.sequence = ++sequence; state.sentAt = now;
                    int index = (int)(sequence % pending.Length);
                    if (pending[index].state.sequence > 0 && !pending[index].echoed) lost++;
                    var packet = Drive424InputProtocol.Encode(state, ticket, key);
                    lastSent = state;
                    var entry = new Pending { state = state, simulationTime = Time.fixedTimeAsDouble };
                    if (motion.HasValue) {
                        var sample = motion.Value;
                        if (!Drive424InputMotion.Matches(state, sample) || Time.timeScale <= 0 || Time.timeScale > 2)
                            throw new ArgumentException("Full motion must match the sent echo sample at 0–2× simulation speed.");
                        sample.sequence = state.sequence; sample.sentAt = state.sentAt; sample.slot = 1; sample.timed = true;
                        sample.sourceTime = entry.simulationTime; sample.simulationRate = Time.timeScale;
                        sample.poseAge = Math.Max(0, Math.Min(.25, (Time.timeAsDouble - Time.fixedTimeAsDouble) / sample.simulationRate));
                        entry.motion = sample; entry.hasMotion = true;
                    }
                    pending[index] = entry;
                    socket.Send(packet, packet.Length); uploadWindow += packet.Length;
                }
                if (now - windowAt >= 1) {
                    float seconds = (float)(now - windowAt); ReceiveHz = receiveWindow / seconds;
                    Upload = uploadWindow / seconds / 1000; Download = downloadWindow / seconds / 1000;
                    receiveWindow = uploadWindow = downloadWindow = 0; windowAt = now;
                    int count = Math.Min(tripCount, roundTrips.Length); Array.Copy(roundTrips, sorted, count); Array.Sort(sorted, 0, count);
                    P95 = count == 0 ? 0 : sorted[Math.Max(0, (int)Math.Ceiling(count * .95) - 1)];
                }
            } catch (SocketException) { Stop("Connection unavailable"); }
              catch (ObjectDisposedException) { Stop("Connection closed"); }
              catch (ArgumentException) { Stop("Invalid vehicle sample"); }
        }
        public void Stop(string status = "Off")
        {
            if (socket != null) {
                try {
                    if (lastSent.sequence > 0 && sequence < uint.MaxValue) { var state = lastSent; state.sequence = ++sequence;
                        var packet = Drive424InputProtocol.Encode(state, ticket, key, 2); socket.Send(packet, packet.Length); }
                } catch (SocketException) { }
                socket.Close(); socket = null;
            }
            HasSnapshot = HasReturnedMotion = false; LatestMotion = default; LatestSimulationTime = 0; Status = status;
            Array.Clear(pending, 0, pending.Length);
        }
        public void Dispose() { Stop(); Array.Clear(key, 0, key.Length); }
    }
}

#endif
