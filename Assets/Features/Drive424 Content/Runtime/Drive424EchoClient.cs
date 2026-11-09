using System;
using System.Net;
using System.Net.Sockets;
using UnityEngine;

namespace Perrinn.Drive424
{
    public sealed class Drive424EchoClient : IDisposable
    {
        struct Pending { public Drive424EchoProtocol.Snapshot state; public bool echoed; }
        readonly Pending[] pending = new Pending[128];
        readonly float[] roundTrips = new float[128], sorted = new float[128];
        readonly byte[] ticket, key;
        readonly Drive424EchoAdmission admission;
        UdpClient socket;
        uint sequence;
        Drive424EchoProtocol.Snapshot lastSent;
        int confirmed, lost, tripCount, receiveWindow, uploadWindow, downloadWindow;
        double started, lastReceive, nextSend, windowAt;
        float previousTrip;
        public bool Running => socket != null;
        public bool HasSnapshot { get; private set; }
        public Drive424EchoProtocol.Snapshot Latest { get; private set; }
        public string Status { get; private set; } = "Off";
        public float Rtt { get; private set; }
        public float P95 { get; private set; }
        public float Jitter { get; private set; }
        public float ReceiveHz { get; private set; }
        public float Upload { get; private set; }
        public float Download { get; private set; }
        public float WireError { get; private set; }
        public float Loss => confirmed + lost == 0 ? 0 : 100f * lost / (confirmed + lost);
        public static double Now => (double)System.Diagnostics.Stopwatch.GetTimestamp() / System.Diagnostics.Stopwatch.Frequency;
        public Drive424EchoClient(Drive424EchoAdmission data) { admission = data; ticket = Convert.FromBase64String(data.ticket); key = Convert.FromBase64String(data.key); }
        public bool Start()
        {
            if (Running) return true;
            if (!admission.Valid) { Status = "Expired — reopen Drive 424"; return false; }
            try {
                socket = new UdpClient(AddressFamily.InterNetwork);
                socket.Client.ReceiveBufferSize = 16384; socket.Client.SendBufferSize = 8192;
                socket.Connect(IPAddress.Parse(admission.host), admission.port);
                Array.Clear(pending, 0, pending.Length); Array.Clear(roundTrips, 0, roundTrips.Length);
                confirmed = lost = tripCount = receiveWindow = uploadWindow = downloadWindow = 0;
                Rtt = P95 = Jitter = ReceiveHz = Upload = Download = previousTrip = 0;
                started = lastReceive = nextSend = windowAt = Now; HasSnapshot = false; Status = "Connecting…";
                return true;
            } catch (SocketException) { Stop("Connection unavailable"); return false; }
        }
        public void Step(Transform car, Rigidbody body, bool paused)
        {
            if (!Running) return;
            double now = Now;
            if (!admission.Valid || now - started >= 600 || sequence >= 36000) { Stop("Expired — reopen Drive 424"); return; }
            try {
                for (int i = 0; i < 8 && socket.Available > 0; i++) {
                    IPEndPoint peer = null; var packet = socket.Receive(ref peer); downloadWindow += packet.Length;
                    Drive424EchoProtocol.Snapshot state;
                    if (!Drive424EchoProtocol.Decode(packet, ticket, key, out state) || state.sequence > sequence || now - state.sentAt > 2 || state.sentAt > now) continue;
                    int index = (int)(state.sequence % pending.Length); var original = pending[index];
                    if (original.state.sequence != state.sequence || original.echoed || original.state.sentAt != state.sentAt) continue;
                    original.echoed = true; pending[index] = original; confirmed++; receiveWindow++;
                    WireError = Mathf.Max(WireError, Vector3.Distance(original.state.position, state.position));
                    float trip = (float)(now - state.sentAt) * 1000;
                    roundTrips[tripCount % roundTrips.Length] = trip; tripCount++;
                    Jitter = tripCount == 1 ? 0 : Mathf.Lerp(Jitter, Mathf.Abs(trip - previousTrip), .1f);
                    previousTrip = trip; Rtt = tripCount == 1 ? trip : Mathf.Lerp(Rtt, trip, .1f);
                    if (!HasSnapshot || state.sequence > Latest.sequence) { Latest = state; HasSnapshot = true; lastReceive = now; Status = "Live"; }
                }
                if (paused) lastReceive = now;
                if (now - lastReceive > 5) { Stop("No echo — try again"); return; }
                if (!paused && now >= nextSend) {
                    nextSend = now + 1d / 60; // Never catch up or queue stale frames after a stall.
                    var state = new Drive424EchoProtocol.Snapshot { sequence = ++sequence, sentAt = now,
                        position = car.position, rotation = car.rotation, velocity = body.velocity, angularVelocity = body.angularVelocity };
                    int index = (int)(sequence % pending.Length);
                    if (pending[index].state.sequence > 0 && !pending[index].echoed) lost++;
                    lastSent = state;
                    pending[index] = new Pending { state = state };
                    var packet = Drive424EchoProtocol.Encode(state, ticket, key);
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
        }
        public void Stop(string status = "Off")
        {
            if (socket != null) {
                try {
                    if (lastSent.sequence > 0 && sequence < uint.MaxValue) { var state = lastSent; state.sequence = ++sequence;
                        var packet = Drive424EchoProtocol.Encode(state, ticket, key, 2); socket.Send(packet, packet.Length); }
                } catch (SocketException) { }
                socket.Close(); socket = null;
            }
            HasSnapshot = false; Status = status;
        }
        public void Dispose() { Stop(); Array.Clear(key, 0, key.Length); }
    }
}
