#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Normal-speed proof: replay receipts are rebased onto current physics time, not sent over UDP.
    public sealed class Drive424LocalReplayPlayer : IDisposable
    {
        readonly Drive424LocalReplayData data;
        readonly Perrinn424CarController source;
        readonly Drive424PairClient[] peers = { new Drive424PairClient(), new Drive424PairClient() };
        readonly Drive424PairClone[] clones = new Drive424PairClone[2];
        readonly uint[] epochs = new uint[2];
        readonly double started = Drive424PairClient.Now;
        Drive424CloneCameraView camera;
        int cursor, followed;
        double lastStep;
        bool disposed;
        public double Elapsed => Math.Min(data.duration, Drive424PairClient.Now - started);
        public bool Complete => disposed || Elapsed >= data.duration;
        public GameObject Car(int index) => clones[index]?.Root;
        public int Followed { get => followed; set => followed = Mathf.Clamp(value, 0, 1); }
        public Drive424LocalReplayPlayer(Perrinn424CarController source, Drive424LocalReplayData data)
        {
            data.Validate();
            if (!Application.isPlaying || !source || source.gameObject.scene.path != data.scenePath || Time.timeScale != 1
                || source.GetComponent<Drive424LiveRuntime>()?.Connection?.Running == true
                || source.GetComponent<Drive424PairRuntime>()?.Running == true)
                throw new InvalidOperationException("Disconnect multiplayer and use the recorded circuit at normal speed in Play Mode.");
            if (source.GetComponent<Rigidbody>().velocity.magnitude > .1f)
                throw new InvalidOperationException("Stop the source car before replaying.");
            this.source = source; this.data = data; lastStep = started;
            try {
                camera = Drive424CloneCameraView.Create(source.transform);
                // Pay prefab/physics initialization cost before starting the recorded timeline.
                foreach (var sample in data.samples) {
                    int car = sample.car;
                    if (clones[car] != null) continue;
                    peers[car].AcceptEditorReplay(sample.state, Drive424PairClient.Now, sample.age);
                    clones[car] = new Drive424PairClone(source, peers[car]);
                    clones[car].Root.SetActive(false);
                    peers[car].ResetPeerLease(); epochs[car] = sample.epoch;
                }
                started = lastStep = Drive424PairClient.Now;
            }
            catch { Dispose(); throw; }
        }
        public void Step()
        {
            if (Complete) { Dispose(); return; }
            if (!source || !source.isActiveAndEnabled || source.gameObject.scene.path != data.scenePath || Time.timeScale != 1
                || source.GetComponent<Drive424LiveRuntime>()?.Connection?.Running == true
                || source.GetComponent<Drive424PairRuntime>()?.Running == true)
                throw new InvalidOperationException("Replay stopped because the car, circuit, speed or session changed.");
            double now = Drive424PairClient.Now, elapsed = now - started;
            if (now - lastStep > .25) throw new InvalidOperationException("Replay fell behind; press Play to restart.");
            lastStep = now;
            int drained = 0;
            while (cursor < data.samples.Length && data.samples[cursor].time <= elapsed) {
                if (++drained > 12) throw new InvalidOperationException("Replay sample budget exceeded; restart playback.");
                var sample = data.samples[cursor++]; int car = sample.car;
                var peer = peers[car];
                peer.ForgetStalePeer(now);
                if (epochs[car] != sample.epoch) { Remove(car); peer.ResetPeerLease(); epochs[car] = sample.epoch; }
                uint reference = peer.ReferenceEpoch;
                if (!peer.AcceptEditorReplay(sample.state, now, sample.age + elapsed - sample.time)) continue;
                if (peer.ReferenceEpoch != reference) Remove(car);
                if (clones[car] == null) {
                    clones[car] = new Drive424PairClone(source, peer);
                    IgnoreReplayContact();
                }
                if (!clones[car].Root.activeSelf) {
                    clones[car].Root.SetActive(true);
                    // Unity can reset ignored collider pairs when a prewarmed car is re-enabled.
                    clones[car].Input.Collisions.SuspendForRecovery(forceCollisionUpdate: true);
                    IgnoreReplayContact();
                }
            }
            for (int i = 0; i < 2; i++) {
                peers[i].ForgetStalePeer(now);
                if (!peers[i].HasSnapshot && clones[i]?.Root && clones[i].Root.activeSelf) Remove(i);
                var clone = clones[i];
                if (clone == null || !clone.Root.activeSelf) continue;
                clone.Detail.CameraObserved = i == followed;
                clone.Detail.Step(clones[followed]?.Root ? clones[followed].Root.transform.position : source.transform.position, now);
            }
            if (clones[followed]?.Root) camera.Follow(clones[followed].Root.transform);
        }
        void IgnoreReplayContact()
        {
            if (clones[0]?.Root == null || clones[1]?.Root == null
                || !clones[0].Root.activeInHierarchy || !clones[1].Root.activeInHierarchy) return;
            var first = clones[0].Root.GetComponentsInChildren<Collider>(true);
            var second = clones[1].Root.GetComponentsInChildren<Collider>(true);
            // Clone construction already caps each car at 128 colliders. Once per creation, never per frame.
            foreach (var a in first) foreach (var b in second) Physics.IgnoreCollision(a, b, true);
        }
        void Remove(int car) { clones[car]?.Dispose(); clones[car] = null; }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; camera?.Dispose(); camera = null;
            for (int i = 0; i < 2; i++) { Remove(i); peers[i].ResetPeerLease(); peers[i].Dispose(); }
        }
    }
}
#endif
