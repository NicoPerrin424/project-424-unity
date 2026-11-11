using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Perrinn.Drive424
{
    public sealed class Drive424LiveRuntime : MonoBehaviour
    {
        sealed class Remote
        {
            public Drive424PairClone Clone;
            public Collider[] Colliders;
            public uint Epoch;
            public double NextSpawn, WindowEnds;
            public int Creations;
        }
        readonly Remote[] remotes = new Remote[Drive424LiveConnection.Capacity];
        readonly bool[,] contact = new bool[Drive424LiveConnection.Capacity, Drive424LiveConnection.Capacity];
        Drive424LiveConnection connection;
        Drive424TrafficDisplay traffic;
        Perrinn424CarController owner;
        int scene;
        double nextBounds;
        bool previousBackground, stopped;
        public bool Running => !stopped && connection?.Running == true;
        public Drive424LiveConnection Connection => connection;
        static string Key(int slot) => "live-" + slot;

        public static Drive424LiveRuntime Attach(Perrinn424CarController car, Drive424PairAdmission admission,
            string name, string colour, Drive424LiveConnection existing)
        {
            var runtime = car.gameObject.AddComponent<Drive424LiveRuntime>();
            runtime.owner = car;
            runtime.scene = car.gameObject.scene.handle;
            runtime.previousBackground = Application.runInBackground;
            Application.runInBackground = true;
            try {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                long captureDeadline = existing == null ? Drive424TimingCapture.WindowsDeadline(admission) : 0;
#endif
                runtime.connection = existing ?? new Drive424LiveConnection(admission, name, colour);
                runtime.traffic = car.gameObject.AddComponent<Drive424TrafficDisplay>();
                runtime.traffic.Initialize(car.transform);
                if (existing == null && admission.slot > 0) {
                    var body = car.GetComponent<Rigidbody>();
                    var start = body.position - body.rotation * Vector3.forward * (12 * admission.slot);
                    if (Drive424PairClone.ClearSpawn(car, start, body.rotation, true)) {
                        car.Reposition(start, body.rotation);
                        body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero;
                    }
                }
                for (int i = 0; i < runtime.remotes.Length; i++)
                    if (i != admission.slot) runtime.remotes[i] = new Remote();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                if (captureDeadline > 0)
                    car.gameObject.AddComponent<Drive424TimingCapture>().Configure(runtime, admission.slot, captureDeadline);
#endif
            } catch {
                runtime.Stop();
            }
            return runtime;
        }

        public Drive424LiveConnection DetachForReset()
        {
            var current = connection;
            connection = null;
            Stop();
            return current != null && current.Running ? current : null;
        }

        void Update()
        {
            if (stopped) return;
            if (!owner || owner.gameObject.scene.handle != scene || SceneManager.GetActiveScene().handle != scene) {
                Stop(); return;
            }
            connection.Step(owner);
            if (!connection.Running) { Stop(); return; }
            double now = Drive424PairClient.Now;
            for (int slot = 0; slot < remotes.Length; slot++) {
                var remote = remotes[slot];
                if (remote == null) continue;
                var peer = connection.Peer(slot);
                if (remote.Clone != null && remote.Epoch != peer.ReferenceEpoch) Remove(slot);
                if (remote.Clone == null && peer.HasFreshSnapshot && now >= remote.NextSpawn) TrySpawn(slot, peer, now);
            }
        }

        void TrySpawn(int slot, Drive424PairClient peer, double now)
        {
            var remote = remotes[slot];
            if (now >= remote.WindowEnds) {
                remote.Creations = 0;
                remote.WindowEnds = now + 60;
            }
            if (remote.Creations >= 3) { remote.NextSpawn = remote.WindowEnds; return; }
            remote.NextSpawn = now + .25;
            var state = peer.Latest;
            if (!Drive424PairClone.ClearSpawn(owner, state.position, state.rotation, false)) return;
            remote.Creations++;
            try {
                remote.Clone = new Drive424PairClone(owner, peer);
                remote.Colliders = remote.Clone.Root.GetComponentsInChildren<Collider>(true);
                if (remote.Colliders.Length > 128) throw new InvalidOperationException("Car collider budget exceeded.");
                remote.Epoch = peer.ReferenceEpoch;
                for (int other = 0; other < remotes.Length; other++)
                    if (other != slot && remotes[other]?.Clone != null) SetContact(slot, other, false, true);
                var driver = connection.Driver(slot);
                Drive424CarPaint.ApplyRemote(remote.Clone.Root, driver);
                traffic.Register(Key(slot), remote.Clone.Root.transform, driver, () => !stopped && remote.Clone?.Input.Fresh == true);
                remote.NextSpawn = now + 5;
            } catch { Remove(slot); }
        }

        void FixedUpdate()
        {
            if (stopped) return;
            double now = Drive424PairClient.Now;
            bool checkBounds = now >= nextBounds;
            if (checkBounds) nextBounds = now + .05;
            for (int i = 0; i < remotes.Length; i++) {
                var a = remotes[i];
                if (a?.Clone == null) continue;
                for (int j = i + 1; j < remotes.Length; j++) {
                    var b = remotes[j];
                    if (b?.Clone == null) continue;
                    if (!CanContact(a) || !CanContact(b)) SetContact(i, j, false);
                    else if (checkBounds && !contact[i, j] && Clear(a, b)) SetContact(i, j, true);
                }
            }
        }

        static bool CanContact(Remote car) => car.Clone.Input.Fresh && !car.Clone.Input.RecoveryPending
            && car.Clone.Input.PredictionFailure == Drive424PairPredictionFailure.None
            && car.Clone.Input.Collisions.IsColliding;

        static bool Clear(Remote a, Remote b)
        {
            if (!Drive424PairCollisions.Bounds(a.Colliders, out var left)
                || !Drive424PairCollisions.Bounds(b.Colliders, out var right)) return false;
            left.Expand(.2f); right.Expand(.2f);
            return !left.Intersects(right);
        }

        void SetContact(int a, int b, bool enabled, bool force = false)
        {
            if (!force && contact[a, b] == enabled) return;
            foreach (var first in remotes[a].Colliders) foreach (var second in remotes[b].Colliders)
                if (first && second && !first.isTrigger && !second.isTrigger) Physics.IgnoreCollision(first, second, !enabled);
            contact[a, b] = contact[b, a] = enabled;
        }

        void Remove(int slot)
        {
            var remote = remotes[slot];
            if (remote?.Clone == null) return;
            if (traffic) traffic.Remove(Key(slot));
            remote.Clone.Dispose(); remote.Clone = null; remote.Colliders = null;
            for (int i = 0; i < remotes.Length; i++) contact[slot, i] = contact[i, slot] = false;
        }

        void Stop()
        {
            if (stopped) return;
            stopped = true;
            for (int i = 0; i < remotes.Length; i++) Remove(i);
            connection?.Dispose(); connection = null;
            if (traffic) { traffic.enabled = false; Destroy(traffic); }
            Application.runInBackground = previousBackground;
        }
        void OnDisable() { Stop(); }
    }
}
