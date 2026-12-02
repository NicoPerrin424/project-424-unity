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
            public Action PhysicsChanged;
            public Collider[] Colliders;
            public uint Epoch;
            public double NextSpawn, WindowEnds;
            public int Creations;
        }
        readonly Remote[] remotes = new Remote[Drive424LiveConnection.Capacity];
        readonly bool[,] contact = new bool[Drive424LiveConnection.Capacity, Drive424LiveConnection.Capacity];
        Drive424LiveConnection connection;
        Drive424TrafficDisplay traffic;
        Drive424RaceStart race;
        Perrinn424CarController owner;
        int scene;
        readonly Drive424ClonePhysicsBudget physicsBudget = new Drive424ClonePhysicsBudget(Drive424LiveConnection.Capacity);
        readonly float[] physicsDistances = new float[Drive424LiveConnection.Capacity];
        double nextPhysicsSelection;
        double nextBounds;
        int leaseVersion;
        bool previousBackground, stopped;
        public bool Running => !stopped && connection?.Running == true;
        public Drive424LiveConnection Connection => connection;
        public Drive424CloneDetailSettings DetailSettings { get; } = new Drive424CloneDetailSettings();
        public Drive424CloneRecoverySettings RecoverySettings {get;}=new Drive424CloneRecoverySettings();
#if UNITY_EDITOR
        public Drive424PairInput EditorCloneInput(int slot)=>slot>=0 && slot<remotes.Length?remotes[slot]?.Clone?.Input:null;
        int editorViewedSlot=-1;
        public void SetEditorViewedClone(int slot)
        {
            editorViewedSlot=slot;
            for(int i=0;i<remotes.Length;i++)
                if(remotes[i]?.Clone?.Detail!=null)remotes[i].Clone.Detail.CameraObserved=i==slot;
        }
        public bool EditorSingleClone => connection?.IsEditorEcho==true;
        public bool EditorSmoothingEnabled => true;
        public float EditorSmoothingMilliseconds => Drive424CorrectionSmoothing.DefaultMilliseconds;
        public bool EditorUseTestGap;
        public int EditorTestSlot=1;
        public float EditorTestGap;
        public Drive424CloneDetail EditorDetail(int slot) => slot>=0 && slot<remotes.Length ? remotes[slot]?.Clone?.Detail : null;
        public GameObject EditorCloneCar(int slot) => slot>=0 && slot<remotes.Length ? remotes[slot]?.Clone?.Root : null;
        public bool EditorCloneRenderingEnabled { get; private set; } = true;
        public void SetEditorCloneRendering(bool enabled)
        {
            if (EditorCloneRenderingEnabled == enabled) return;
            EditorCloneRenderingEnabled = enabled;
            GetComponent<Drive424CloneCapture>()?.MarkSettings();
            foreach (var remote in remotes) {
                if(remote?.Clone?.Detail!=null)remote.Clone.Detail.SetRendering(enabled);
            }
        }
        public int EditorPhysicsCloneCount { get {
            int count = 0;
            foreach (var remote in remotes) if (remote?.Clone != null && (remote.Clone.Input?.PhysicsActive??true)) count++;
            return count;
        } }
        public static Drive424LiveRuntime AttachEditorEcho(Perrinn424CarController car, Drive424LiveConnection echo)
        {
            if (car == null || echo == null || !echo.IsEditorEcho || !echo.Running
                || car.GetComponent<Drive424LiveRuntime>()?.Running == true
                || car.GetComponent<Drive424PairRuntime>()?.Running == true)
                throw new InvalidOperationException("Stop the existing driving session before creating the clone.");
            var runtime = Attach(car, new Drive424PairAdmission { slot = 0 }, "", "white", echo);
            for (int slot = 2; slot < Drive424LiveConnection.Capacity; slot++) runtime.remotes[slot] = null;
            return runtime;
        }
        public GameObject EditorViewCar(int slot)
        {
            var root=EditorCloneCar(slot);return root && root.activeInHierarchy?root:null;
        }
        // Actual rendered vehicle-root origin, matching recorded PositionX/Y/Z.
        public GameObject EditorPhysicsCar(int slot)
        {
            if (slot < 0 || slot >= remotes.Length) return null;
            var clone=remotes[slot]?.Clone;
            var root=clone?.Root;
            return root && root.activeInHierarchy && (clone.Input?.PhysicsActive??true) ? root : null;
        }
        public bool TryGetLocalCollisionAvailability(int slot, out bool enabled)
        {
            var gate = remotes[slot]?.Clone?.Input?.Collisions;
            enabled = gate != null && gate.IsColliding;
            return gate != null;
        }
#endif
        static string Key(int slot) => "live-" + slot;

        public static Drive424LiveRuntime Attach(Perrinn424CarController car, Drive424PairAdmission admission,
            string name, string colour, Drive424LiveConnection existing, bool repositionOnJoin = true)
        {
            var runtime = car.gameObject.AddComponent<Drive424LiveRuntime>();
            runtime.owner = car;
            runtime.scene = car.gameObject.scene.handle;
            runtime.previousBackground = Application.runInBackground;
            Application.runInBackground = true;
            try {
                runtime.connection = existing ?? new Drive424LiveConnection(admission, name, colour);
                if (runtime.connection.Suspended) Application.runInBackground = runtime.previousBackground;
                car.GetComponentInChildren<Perrinn424.AutopilotSystem.BaseAutopilot>()?.RefreshAvailability();
                runtime.traffic = Drive424TrafficDisplay.Ensure(car.transform);
#if UNITY_EDITOR
                if (!runtime.connection.IsEditorEcho)
#endif
                    if (!runtime.connection.Suspended) runtime.race = new Drive424RaceStart(car, runtime.connection, runtime.traffic);
                if (repositionOnJoin && existing == null && admission.slot > 0) {
                    var body = car.GetComponent<Rigidbody>();
                    var start = body.position - body.rotation * Vector3.forward * (12 * admission.slot);
                    if (Drive424PairClone.ClearSpawn(car, start, body.rotation, true)) {
                        car.Reposition(start, body.rotation);
                        body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero;
                    }
                }
                for (int i = 0; i < runtime.remotes.Length; i++)
                    if (i != admission.slot) runtime.remotes[i] = new Remote();
            } catch {
                runtime.Stop();
            }
            return runtime;
        }

        public Drive424LiveConnection DetachForReset()
        {
            var current = connection;
            connection = null;
            // The race controller also holds the connection. Release its local grid
            // state before cleanup so Abort cannot close the transferred socket.
            race?.Release(); race = null;
            Stop();
            return current != null && current.Alive ? current : null;
        }

        void Update()
        {
            if (stopped) return;
            if (!owner || owner.gameObject.scene.handle != scene || SceneManager.GetActiveScene().handle != scene) {
                Stop(); return;
            }
            connection.Step(owner);
            if (!connection.Alive) { Stop(); return; }
            if (connection.Suspended) { traffic.ShowSession("solo"); return; }
            if (leaseVersion != connection.LeaseVersion) {
                leaseVersion = connection.LeaseVersion;
                race?.Release();
                for (int slot = 0; slot < remotes.Length; slot++) {
                    Remove(slot); if (traffic) traffic.Remove(Key(slot));
                    remotes[slot] = slot == connection.Slot ? null : new Remote();
                }
                race = new Drive424RaceStart(owner, connection, traffic);
                owner.GetComponentInChildren<Perrinn424.AutopilotSystem.BaseAutopilot>()?.RefreshAvailability();
            }
            race?.Step();
            traffic.ShowSession(
#if UNITY_EDITOR
                connection.IsEditorEcho ? "solo" :
#endif
                connection.Phase);
            double now = Drive424PairClient.Now;
            for (int slot = 0; slot < remotes.Length; slot++) {
                var remote = remotes[slot];
                if (remote == null) continue;
                var peer = connection.Peer(slot);
                if(peer.HasSnapshot)traffic.RegisterPeer(Key(slot),peer,connection.Driver(slot));
                else traffic.Remove(Key(slot));
                if (remote.Clone != null && remote.Epoch != peer.ReferenceEpoch) Remove(slot);
                if (remote.Clone == null && peer.HasFreshSnapshot && now >= remote.NextSpawn) TrySpawn(slot, peer, now);
            }
            UpdateDetails();
        }

        public bool LeaveSession()
        {
            if (stopped || connection == null || !connection.LeaveSession()) return false;
            race?.Release(); race = null;
            for (int slot = 0; slot < remotes.Length; slot++) { Remove(slot); if (traffic) traffic.Remove(Key(slot)); }
            if (traffic) { traffic.EndSession(false); traffic.ShowSession("solo"); }
            Application.runInBackground = previousBackground;
            owner.GetComponentInChildren<Perrinn424.AutopilotSystem.BaseAutopilot>()?.RefreshAvailability();
            return true;
        }

        public bool JoinSession()
        {
            if (stopped || connection == null || !connection.JoinSession()) return false;
            Application.runInBackground = true;
            owner.GetComponentInChildren<Perrinn424.AutopilotSystem.BaseAutopilot>()?.RefreshAvailability();
            return true;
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
            bool allowSourceOverlap = false;
#if UNITY_EDITOR
            allowSourceOverlap = connection.IsEditorEcho;
#endif
            if (!Drive424PairClone.ClearSpawn(owner, state.position, state.rotation, allowSourceOverlap)) return;
            remote.Creations++;
            try {
                remote.Clone = new Drive424PairClone(owner, peer, false);
                nextPhysicsSelection = 0;
                remote.Clone.Input.RecoverySettings=RecoverySettings;
                remote.Colliders = remote.Clone.Root.GetComponentsInChildren<Collider>(true);
                remote.PhysicsChanged=()=> {
                    for(int other=0;other<remotes.Length;other++)
                        if(other!=slot && remotes[other]?.Clone!=null)SetContact(slot,other,false,true);
                };
                remote.Clone.Input.PhysicsStateChanged+=remote.PhysicsChanged;
                if (remote.Colliders.Length > 128) throw new InvalidOperationException("Car collider budget exceeded.");
                remote.Epoch = peer.ReferenceEpoch;
                for (int other = 0; other < remotes.Length; other++)
                    if (other != slot && remotes[other]?.Clone != null) SetContact(slot, other, false, true);
                var driver = connection.Driver(slot);
                Drive424CarPaint.ApplyRemote(remote.Clone.Root, driver);
                remote.Clone.Detail.Settings=DetailSettings;
#if !UNITY_EDITOR
                remote.Clone.Detail.RefreshRendering();
#endif
#if UNITY_EDITOR
                remote.Clone.Detail.RefreshRendering();
                remote.Clone.Detail.SetRendering(EditorCloneRenderingEnabled);
#endif
                traffic.BindClone(Key(slot), remote.Clone.Root.transform);
                remote.NextSpawn = now + 5;
            } catch { Remove(slot); }
        }

        void UpdateDetails()
        {
            if(stopped || !owner)return;
            double now = Drive424PairClient.Now;
            bool selectPhysics = now >= nextPhysicsSelection;
            for(int slot=0;slot<remotes.Length;slot++) {
                var remote=remotes[slot];if(remote?.Clone?.Detail==null)continue;
                var detail=remote.Clone.Detail;
#if UNITY_EDITOR
                detail.CameraObserved=slot==editorViewedSlot;
                detail.TestGap=EditorUseTestGap && slot==EditorTestSlot?EditorTestGap:float.NaN;
#endif
                detail.GapSeconds=traffic && traffic.TryGetGap(Key(slot),now,out var gap)?gap:float.NaN;
            }
            if (selectPhysics) {
                nextPhysicsSelection = now + .2; // At most 5 Hz, no catch-up or extra packets.
                for (int slot = 0; slot < remotes.Length; slot++)
                    physicsDistances[slot] = remotes[slot]?.Clone?.Detail?.PhysicsCandidateDistance(owner.transform.position, now) ?? float.NaN;
                physicsBudget.Select(physicsDistances);
                // Complete all demotions before Step can resume a newly selected clone.
                for (int slot = 0; slot < remotes.Length; slot++)
                    remotes[slot]?.Clone?.Detail?.SetPhysicsAllowed(physicsBudget.Allows(slot));
            }
            for (int slot = 0; slot < remotes.Length; slot++)
                remotes[slot]?.Clone?.Detail?.Step(owner.transform.position, now);
        }
        void FixedUpdate()
        {
            if (stopped) return;
            double now = Drive424PairClient.Now;
            bool checkBounds = now >= nextBounds;
            if (checkBounds) nextBounds = now + .05;
            for (int i = 0; i < remotes.Length; i++) {
                var a = remotes[i];
                if (a?.Clone == null || !a.Clone.Input.PhysicsActive) continue;
                for (int j = i + 1; j < remotes.Length; j++) {
                    var b = remotes[j];
                    if (b?.Clone == null || !b.Clone.Input.PhysicsActive) continue;
                    if (!CanContact(a) || !CanContact(b)) SetContact(i, j, false);
                    else if (checkBounds && !contact[i, j] && Clear(a, b)) SetContact(i, j, true);
                }
            }
        }

        static bool CanContact(Remote car) => car.Clone.Input.Fresh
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
            bool replayBot = remotes[a].Clone.Input.Collisions.ReplayBot || remotes[b].Clone.Input.Collisions.ReplayBot;
            foreach (var first in remotes[a].Colliders) foreach (var second in remotes[b].Colliders)
                if (first && second && first.enabled && second.enabled && !first.isTrigger && !second.isTrigger) Physics.IgnoreCollision(first, second, !enabled || replayBot);
            contact[a, b] = contact[b, a] = enabled;
        }

        void Remove(int slot)
        {
            var remote = remotes[slot];
            if (remote?.Clone == null) return;
            if (traffic) traffic.BindClone(Key(slot), null);
            remote.Clone.Input.PhysicsStateChanged-=remote.PhysicsChanged;remote.PhysicsChanged=null;
            remote.Clone.Dispose(); remote.Clone = null; remote.Colliders = null;
            nextPhysicsSelection = 0;
            for (int i = 0; i < remotes.Length; i++) contact[slot, i] = contact[i, slot] = false;
        }

        void Stop()
        {
            if (stopped) return;
#if UNITY_EDITOR
            GetComponent<Drive424CloneCapture>()?.StopCapture();
#endif
            bool showCancellation = race?.GridActive == true || race?.CancellationVisible == true;
            race?.Abort(true);
            race?.Release();
            stopped = true;
            for (int i = 0; i < remotes.Length; i++) { Remove(i); if(traffic)traffic.Remove(Key(i)); }
#if UNITY_EDITOR
            bool editorEchoSession = connection?.IsEditorEcho == true;
#endif
            connection?.Dispose(); connection = null;
            if (traffic) {
                traffic.EndSession(showCancellation);
#if UNITY_EDITOR
                // The single-car echo is a local experiment, not a shared session.
                if (editorEchoSession) traffic.ShowSession("solo");
#endif
            }
            Application.runInBackground = previousBackground;
        }
        void OnDisable() { Stop(); }
    }
}
