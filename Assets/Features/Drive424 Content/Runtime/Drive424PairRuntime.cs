using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Perrinn.Drive424
{
    public sealed class Drive424PairRuntime : MonoBehaviour
    {
        Perrinn424CarController owner;
        Drive424PairClient client;
        Drive424PairClone clone;
        Drive424TrafficDisplay traffic;
        Drive424TrafficDriver remoteDriver;
        int scene, creations;
        uint referenceEpoch;
        double nextSpawnCheck, creationWindowEnds;
        bool previousBackground, stopped, sessionConfirmed;
        string status = "";
        public Perrinn424CarController Owner => owner;
        public Drive424PairClient Client => client;
        public Drive424PairClone Clone => clone;
        public bool Running => !stopped && client != null && client.Running;
        public string TrackId { get; private set; }
        public int Slot { get; private set; }
        public Drive424PairClockMode ClockMode => Drive424PairClockMode.PhysicsStepTime;
        public event Action<string> DiagnosticEvent;
        public static IEnumerator Receive(Action<Drive424PairAdmission> complete)
        {
            string portText = Environment.GetEnvironmentVariable("DRIVE424_PAIR_PORT");
            string nonce = Environment.GetEnvironmentVariable("DRIVE424_PAIR_NONCE");
            Environment.SetEnvironmentVariable("DRIVE424_PAIR_PORT", null); Environment.SetEnvironmentVariable("DRIVE424_PAIR_NONCE", null);
            if (portText == null && nonce == null) { complete(null); yield break; }
            if (!int.TryParse(portText, out int port) || port < 1 || port > 65535 || nonce == null
                || !System.Text.RegularExpressions.Regex.IsMatch(nonce, "^[a-f0-9]{64}$")) throw new InvalidOperationException("Invalid driving session handoff.");
            double started = Drive424PairClient.Now;
            var request = Task.Run(() => {
                double deadline = Drive424PairClient.Now + 10;
                using (var socket = new TcpClient(AddressFamily.InterNetwork)) {
                    var pending = socket.BeginConnect(IPAddress.Loopback, port, null, null);
                    using (pending.AsyncWaitHandle) if (!pending.AsyncWaitHandle.WaitOne(5000)) throw new IOException("Session connection timed out.");
                    socket.EndConnect(pending);
                    using (var stream = socket.GetStream()) {
                        stream.ReadTimeout = 5000; stream.WriteTimeout = 1000;
                        byte[] proof = Encoding.ASCII.GetBytes(nonce + "\n"); stream.Write(proof, 0, proof.Length);
                        byte[] size = Read(stream, 4, deadline); int length = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(size, 0));
                        if (length < 1 || length > 4096) throw new IOException("Invalid session size.");
                        return Encoding.UTF8.GetString(Read(stream, length, deadline));
                    }
                }
            });
            while (!request.IsCompleted) yield return null;
            if (request.IsFaulted || request.IsCanceled) throw new InvalidOperationException("Driving session handoff failed.");
            var admission = JsonUtility.FromJson<Drive424PairAdmission>(request.Result);
            if (admission != null) admission.AnchorTime(admission.serverTime, started);
            if (admission == null || !admission.Valid) throw new InvalidOperationException("Driving session expired.");
            complete(admission);
        }
        static byte[] Read(NetworkStream stream, int length, double deadline)
        {
            byte[] bytes = new byte[length]; int offset = 0;
            while (offset < length) {
                double remaining = deadline - Drive424PairClient.Now;
                if (remaining <= 0) throw new TimeoutException();
                stream.ReadTimeout = Math.Max(1, (int)(remaining * 1000));
                int count = stream.Read(bytes, offset, length - offset); if (count <= 0) throw new EndOfStreamException(); offset += count;
            }
            return bytes;
        }
        public static void Attach(Perrinn424CarController car, Drive424PairAdmission admission, bool repositionOnJoin = true)
        {
            if (car == null || !admission.Valid) throw new InvalidOperationException("Driving session unavailable.");
            Attach(car, admission, null, repositionOnJoin);
        }

        internal static void AttachAfterReset(Perrinn424CarController car, Drive424PairAdmission admission, Drive424PairClient connection)
        {
            Attach(car, admission, connection);
        }

        static void Attach(Perrinn424CarController car, Drive424PairAdmission admission, Drive424PairClient connection, bool repositionOnJoin = true)
        {
            if (car.GetComponent<Drive424PairRuntime>() != null) throw new InvalidOperationException("A paired session already exists on this car.");
            var component = car.gameObject.AddComponent<Drive424PairRuntime>();
            component.TrackId = admission.trackId; component.Slot = admission.slot;
            component.owner = car; component.scene = car.gameObject.scene.handle;
            component.previousBackground = Application.runInBackground; Application.runInBackground = true;
            // Separate the two starting cars on the centreline. The host keeps the authored start.
            if (repositionOnJoin && admission.slot == 1) {
                var body = car.GetComponent<Rigidbody>(); Vector3 start = body.position - body.rotation * Vector3.forward * 12;
                if (!Drive424PairClone.ClearSpawn(car, start, body.rotation, true)) throw new InvalidOperationException("The second starting position is blocked.");
                car.Reposition(start, body.rotation); body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero;
            }
            component.remoteDriver = admission.remoteDriver;
            component.traffic = Drive424TrafficDisplay.Ensure(car.transform);
            component.client = connection ?? new Drive424PairClient(admission);
            component.traffic.ShowSession("joining");
            car.GetComponentInChildren<Perrinn424.AutopilotSystem.BaseAutopilot>()?.RefreshAvailability();
        }

        internal Drive424PairClient DetachForReset()
        {
            if (!Running) return null;
            var connection = client;
            client = null;
            StopPair();
            return connection;
        }
        void Update()
        {
            if (stopped) return;
            if (owner == null || owner.gameObject.scene.handle != scene || SceneManager.GetActiveScene().handle != scene) { StopPair(); return; }
            client?.Step(owner);
            if (client == null || !client.Running) { StopPair(); return; }
            if (clone != null && client.ReferenceEpoch != referenceEpoch) {
                RemoveClone();
                DiagnosticEvent?.Invoke(client.HasSnapshot ? "clone-reference-reset" : "clone-remote-disconnected");
            }
            sessionConfirmed |= client.HasSnapshot;
            traffic.ShowSession(client.HasSnapshot ? "active" : sessionConfirmed ? "reconnecting" : "joining");
            if(client.HasSnapshot)traffic.RegisterPeer("remote-slot",client,remoteDriver);
            else traffic.Remove("remote-slot");
            double now = Drive424PairClient.Now;
            if (clone == null && client.HasFreshSnapshot && now >= nextSpawnCheck) {
                if (now >= creationWindowEnds) {
                    creations = 0;
                    creationWindowEnds = now + 60;
                }
                if (creations >= 3) {
                    nextSpawnCheck = creationWindowEnds;
                    return;
                }
                nextSpawnCheck = now + .25;
                var latest = client.Latest;
                if (Drive424PairClone.ClearSpawn(owner, latest.position, latest.rotation, false)) {
                    try {
                        creations++; clone = new Drive424PairClone(owner, client); referenceEpoch = client.ReferenceEpoch;
                        Drive424CarPaint.ApplyRemote(clone.Root, remoteDriver);
                        clone.Detail.RefreshRendering();
                        traffic.BindClone("remote-slot",clone.Root.transform);
                        DiagnosticEvent?.Invoke("clone-created");
                        nextSpawnCheck = Drive424PairClient.Now + 5;
                    }
                    catch { DiagnosticEvent?.Invoke("clone-create-failed"); StopPair(); Debug.LogWarning("Remote car could not be created; local driving remains available."); }
                }
            }
            UpdateDetail();
        }
        void UpdateDetail() {
            if(stopped || !owner || clone==null)return;
            double now=Drive424PairClient.Now;
            clone.Detail.GapSeconds=traffic && traffic.TryGetGap("remote-slot",now,out var gap)?gap:float.NaN;
            clone.Detail.Step(owner.transform.position,now);
        }
        void RemoveClone() {
            if (traffic) traffic.BindClone("remote-slot",null);
            clone?.Dispose(); clone = null;
        }
        void StopPair(string reason = null) {
            if (stopped) return;
            DiagnosticEvent?.Invoke("pair-stopped:" + (reason ?? client?.Status ?? "context-ended"));
            status = reason ?? client?.Status ?? "Driving session ended"; stopped = true;
            RemoveClone();
            if (traffic) {
                traffic.Remove("remote-slot");
                traffic.EndSession(false);
            }
            client?.Dispose(); client = null; Application.runInBackground = previousBackground;
        }
        void OnGUI() {
            string message = stopped ? status : client?.Status;
            if (!stopped && client != null && client.HasFreshSnapshot && clone == null) message = "Waiting for space for the other car…";
            if (!string.IsNullOrEmpty(message)) GUI.Label(new Rect(16, 16, 320, 28), message);
        }
        void OnDisable() { StopPair(); }
        void OnDestroy() { StopPair(); if (traffic) traffic.EndSession(false); }
    }
}
