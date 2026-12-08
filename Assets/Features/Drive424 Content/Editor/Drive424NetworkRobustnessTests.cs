using System;
using System.IO;
using System.Globalization;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class Drive424NetworkRobustnessTests
{
    const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    static void Set(object value, string name, object data) => value.GetType()
        .GetField("<" + name + ">k__BackingField", Hidden).SetValue(value, data);
    [Test] public void BriefPredictionExpiryRetainsAnExistingPhysicsSlotWithoutPromotingOrEnablingContact()
    {
        var staging = new GameObject("Inactive network policy fixture"); staging.SetActive(false);
        using var peer = (Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient), true);
        try {
            var source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/424 Setups/PERRINN 424 Nordschleife.prefab"), staging.transform)
                .GetComponent<Perrinn424CarController>();
            double now = Drive424PairClient.Now;
            var state = new Drive424PairProtocol.State {sequence = 1, sentAt = now - .05,
                sourceTime = 1, simulationRate = 1, timed = true, rotation = Quaternion.identity,
                position = new Vector3(4, 1, 5)};
            var accept = typeof(Drive424PairClient).GetMethod("Accept", Hidden);
            accept.Invoke(peer, new object[] {state, now, 0d});
            state.sequence++; state.sourceTime += .05; state.sentAt = now;
            accept.Invoke(peer, new object[] {state, now, 0d});
            var anchor = new Drive424PairTimeAnchor {valid = true, sequence = state.sequence,
                fixedTime = Time.timeAsDouble, wallAge = .1, localRate = 1};
            Set(peer, "TrackingTimeAnchor", anchor);
            using var clone = new Drive424PairClone(source, peer);
            var observer = state.position + Vector3.right * 4;
            Assert.That(float.IsNaN(clone.Detail.PhysicsCandidateDistance(observer, now)), Is.False);
            anchor.wallAge = Drive424PairPredictionTime.MaximumAgeSeconds + .01; Set(peer, "TrackingTimeAnchor", anchor);
            Assert.That(float.IsNaN(clone.Detail.PhysicsCandidateDistance(observer, now + .01)), Is.False,
                "A brief prediction age gap must not evict the existing physical clone");
            Assert.That(clone.Input.Collisions.IsColliding, Is.False, "Display continuation cannot enable contact");
            Set(peer, "ReceivedAt", now - .251);
            Assert.That(float.IsNaN(clone.Detail.PhysicsCandidateDistance(observer, now + .02)), Is.True,
                "Stale receipts release even the incumbent slot");
            Set(peer, "ReceivedAt", now);
            anchor.valid = false; anchor.failure = Drive424PairPredictionFailure.AgeNegative;
            Set(peer, "TrackingTimeAnchor", anchor);
            Assert.That(float.IsNaN(clone.Detail.PhysicsCandidateDistance(observer, now + .03)), Is.True,
                "An invalid clock cannot retain a physics slot through continuation");
            anchor.valid = true; Set(peer, "TrackingTimeAnchor", anchor);
            clone.Detail.SetPhysicsAllowed(false);
            Assert.That(float.IsNaN(clone.Detail.PhysicsCandidateDistance(observer, now + .04)), Is.True,
                "A suspended clone still needs a strict prediction before promotion");
        } finally { Object.DestroyImmediate(staging); }
    }
    [TestCase(.03)] [TestCase(.075)] [TestCase(.11)]
    public void ContactAvailabilitySeparatesNetworkAgeFromTrackingAndPhysics(double delay)
    {
        var confidence = new Drive424CollisionConfidence();
        var clock = new Drive424PairClock();
        var random = new System.Random(424);
        var queue = new List<(double At, double Sent, uint Sequence)>();
        uint latest = 0, sent = 0;
        double received = -1, source = -1;
        int predicted = 0, contact = 0, samples = 0;
        // Exact 100 Hz evaluation and 20 Hz delivery model, with the production
        // age/confidence classes. This is an upper bound: perfect tracking, no overlap.
        for (int tick = 0; tick < 3000; tick++) {
            double now = tick * .01;
            if (tick % 5 == 0) {
                sent++;
                if (random.NextDouble() >= .02 && sent % 100 != 70 && sent % 100 != 71)
                    queue.Add((now + delay * (.68 + random.NextDouble() * .64), now, sent));
            }
            queue.Sort((a, b) => a.At.CompareTo(b.At));
            while (queue.Count > 0 && queue[0].At <= now) {
                var packet = queue[0]; queue.RemoveAt(0);
                if (packet.Sequence <= latest) continue;
                latest = packet.Sequence; source = packet.Sent; received = now;
            }
            bool fresh = latest > 0 && now - received <= .25;
            var state = new Drive424PairProtocol.State {sequence = latest, simulationRate = 1};
            var anchor = new Drive424PairTimeAnchor {valid = latest > 0, sequence = latest,
                fixedTime = received, wallAge = received - source, localRate = 1};
            bool valid = Drive424PairPredictionTime.TryAge(Drive424PairClockMode.PhysicsStepTime,
                clock, state, now, now, anchor, out _, out var failure);
            bool enabled = confidence.Observe(fresh, valid ? 0 : float.PositiveInfinity, now,
                failure == Drive424PairPredictionFailure.AgeTooOld);
            if (!valid || !fresh) Assert.That(enabled, Is.False, "Never enable contact on stale/invalid motion");
            if (tick < 400) continue;
            samples++; if (valid && fresh) predicted++; if (enabled) contact++;
            Assert.That(queue.Count, Is.LessThanOrEqualTo(8));
        }
        Debug.Log("NETWORK_CONTACT_CEILING delayMs=" + delay * 1000 + " predictionFraction="
            + ((double)predicted / samples).ToString("F3") + " contactFraction=" + ((double)contact / samples).ToString("F3"));
        Assert.That(contact, Is.GreaterThan(0));
        Assert.That(contact, Is.LessThanOrEqualTo(predicted));
    }
    [UnityTest] public IEnumerator TwoDriversWithJitterAndLoss()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity");
        yield return new EnterPlayMode();
        for (int i = 0; i < 4; i++) yield return null;
        yield return Drive(1);
        yield return new ExitPlayMode();
    }
    [UnityTest] public IEnumerator TenDriversWithJitterAndLoss()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Le Mans Scene.unity");
        yield return new EnterPlayMode();
        for (int i = 0; i < 4; i++) yield return null;
        yield return Drive(9);
        yield return new ExitPlayMode();
    }
    static Drive424PairProtocol.State Sample(List<Drive424PairProtocol.State> history, double time)
    {
        for (int i = 0; i + 1 < history.Count; i++) {
            var a = history[i]; var b = history[i + 1];
            if (time > b.sourceTime) continue;
            float blend = (float)((time - a.sourceTime) / (b.sourceTime - a.sourceTime));
            a.position = Vector3.Lerp(a.position, b.position, blend);
            a.rotation = Quaternion.Slerp(a.rotation, b.rotation, blend);
            a.velocity = Vector3.Lerp(a.velocity, b.velocity, blend);
            a.angularVelocity = Vector3.Lerp(a.angularVelocity, b.angularVelocity, blend);
            return a;
        }
        return history[history.Count - 1];
    }
    struct Delivery { public double At; public int Slot; public Drive424PairProtocol.State State; }
    static IEnumerator Drive(int opponents)
    {
        var source = GameObject.Find("PERRINN 424 Le Mans").GetComponent<Perrinn424CarController>();
        using var echo = Drive424LiveConnection.CreateEditorEcho();
        var peers = (Drive424PairClient[])typeof(Drive424LiveConnection).GetField("peers", Hidden).GetValue(echo);
        for (int slot = 2; slot < peers.Length; slot++)
            peers[slot] = (Drive424PairClient)Activator.CreateInstance(typeof(Drive424PairClient), true);
        var runtime = Drive424LiveRuntime.Attach(source, new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),slot = 0}, "", "white", echo);
        var accept = typeof(Drive424PairClient).GetMethod("AcceptEditorEcho", Hidden);
        var pending = new List<Delivery>(128);
        var history = new List<Drive424PairProtocol.State>(64);
        var random = new System.Random(424);
        var physical = new bool[opponents + 1];
        var roots = new int[opponents + 1];
        int switches = 0, nearestSwitches = 0, hidden = 0, frames = 0, rejected = 0, delivered = 0, dropped = 0;
        int maxPending = 0, recoveries = 0;
        var blockers = new int[Enum.GetValues(typeof(Drive424PairCollisions.Blocker)).Length];
        double start = Drive424PairClient.Now, nextSend = start, lastSample = start;
        double physicalSeconds = 0, contactSeconds = 0, absentSeconds = 0;
        uint sequence = 0;
        string output=Environment.GetEnvironmentVariable("SHARED_MOTION_OUTPUT");
        var measurements=new List<string>{"seconds,slot,frameMs,physical,contact,visible,predictionError,positionError,rotationError,positionResidual,rotationResidual,recoveries,epoch,rootId,blocker"};
        var previousPose=new Dictionary<int,(Vector3 position,Quaternion rotation,Vector3 velocity,Vector3 omega,double time)>();
        string N(double number)=>number.ToString("R",CultureInfo.InvariantCulture);
        int oldRate = Application.targetFrameRate, oldVsync = QualitySettings.vSyncCount;
        Application.targetFrameRate = output==null?120:90; QualitySettings.vSyncCount = 0;
        source.GetComponentInChildren<Perrinn424.AutopilotSystem.Autopilot>().ToggleStatus();
        try {
            // 30 s, 20 Hz, <=9 sources, <=128 queued packets, no catch-up or retries.
            // 75-145 ms one-way delay, 2% independent loss, plus two lost packets
            // every 5 s. Delivery sorting permits packet reordering.
            while (Drive424PairClient.Now - start < 30 && frames++ < 100000) {
                double now = Drive424PairClient.Now;
                if (now >= nextSend) {
                    sequence++;
                    var current = Drive424PairClient.Capture(source);
                    current.sourceTime = Time.fixedTimeAsDouble;
                    history.Add(current);
                    if (history.Count > 64) history.RemoveAt(0);
                    for (int slot = 1; slot <= opponents; slot++) {
                        if (random.NextDouble() < .02 || sequence % 100 == 70 || sequence % 100 == 71) { dropped++; continue; }
                        // Actual recorded driving states, shifted in time: no artificial
                        // lateral offsets or mismatched point velocities on corners.
                        double sampleTime = current.sourceTime - .35 - .3 * (slot - 1);
                        if (sampleTime < history[0].sourceTime) continue;
                        var state = Sample(history, sampleTime);
                        state.sequence = sequence; state.slot = 1; state.sentAt = now;
                        state.sourceTime = Time.fixedTimeAsDouble; state.simulationRate = 1; state.timed = true;
                        pending.Add(new Delivery {At = now + .075 + random.NextDouble() * .07, Slot = slot, State = state});
                    }
                    nextSend = now + .05;
                }
                pending.Sort((a, b) => a.At.CompareTo(b.At));
                int drain = 0;
                while (pending.Count > 0 && pending[0].At <= now && drain++ < 72) {
                    var item = pending[0]; pending.RemoveAt(0); delivered++;
                    if (!(bool)accept.Invoke(peers[item.Slot], new object[] {item.State, now})) rejected++;
                }
                maxPending = Math.Max(maxPending, pending.Count);
                Assert.That(pending.Count, Is.LessThanOrEqualTo(128));
                yield return null;
                Assert.That(runtime.EditorPhysicsCloneCount, Is.LessThanOrEqualTo(2));
                double delta = Drive424PairClient.Now - lastSample; lastSample = Drive424PairClient.Now;
                for (int slot = 1; slot <= opponents; slot++) {
                    var root = runtime.EditorCloneCar(slot);
                    if (!root) { if (slot == 1 && now - start > 4) absentSeconds += delta; continue; }
                    if (roots[slot] == 0) roots[slot] = root.GetInstanceID();
                    Assert.That(root.GetInstanceID(), Is.EqualTo(roots[slot]), "Network gaps retain the same root: slot=" + slot);
                    var input = runtime.EditorCloneInput(slot);
                    if (now - start > 4) {
                        if (physical[slot] != input.PhysicsActive) { switches++; if (slot == 1) nearestSwitches++; }
                        if (slot == 1 && !input.PresentationVisible) hidden++;
                        if (slot == 1) {
                            if (input.PhysicsActive) physicalSeconds += delta;
                            if (input.Collisions.PhysicalContactEnabled) contactSeconds += delta;
                            blockers[(int)input.Collisions.CurrentBlocker]++;
                        }
                    }
                    if(output!=null && slot==1 && now-start>4 && measurements.Count<=10000) {
                        var body=root.GetComponent<Rigidbody>();
                        var reference=Sample(history,Math.Min(history[history.Count-1].sourceTime,Time.fixedTimeAsDouble-.35-.3*(slot-1)));
                        float posResidual=0,rotResidual=0;
                        if(previousPose.TryGetValue(slot,out var oldPose)) {
                            float dt=(float)(Time.fixedTimeAsDouble-oldPose.time);
                            posResidual=Vector3.Distance(body.position,oldPose.position+oldPose.velocity*dt);
                            var turn=oldPose.omega*dt;
                            var rotation=turn.sqrMagnitude<1e-10f?oldPose.rotation:Quaternion.AngleAxis(turn.magnitude*Mathf.Rad2Deg,turn.normalized)*oldPose.rotation;
                            rotResidual=Quaternion.Angle(rotation,body.rotation);
                        }
                        previousPose[slot]=(body.position,body.rotation,body.GetPointVelocity(body.position),body.angularVelocity,Time.fixedTimeAsDouble);
                        measurements.Add(string.Join(",",N(now-start),slot,N(Time.unscaledDeltaTime*1000),input.PhysicsActive?1:0,
                            input.Collisions.PhysicalContactEnabled?1:0,input.PresentationVisible?1:0,N(input.PredictionError),
                            N(Vector3.Distance(body.position,reference.position)),N(Quaternion.Angle(body.rotation,reference.rotation)),
                            N(posResidual),N(rotResidual),input.PhysicsRecoveryCount,peers[slot].ReferenceEpoch,root.GetInstanceID(),input.Collisions.CurrentBlocker));
                        if(!input.Fresh)Assert.That(input.Collisions.PhysicalContactEnabled,Is.False,"Stale state cannot retain physical contact");
                    }
                    physical[slot] = input.PhysicsActive;
                }
            }
            for (int slot = 1; slot <= opponents; slot++) recoveries += runtime.EditorCloneInput(slot)?.PhysicsRecoveryCount ?? 0;
            Debug.Log("NETWORK_ROBUSTNESS opponents=" + opponents + " physicalSeconds=" + physicalSeconds.ToString("F3")
                + " contactSeconds=" + contactSeconds.ToString("F3") + " absentSeconds=" + absentSeconds.ToString("F3")
                + " switches=" + switches + " nearestSwitches=" + nearestSwitches + " nearestHiddenFrames=" + hidden + " recoveries=" + recoveries
                + " delivered=" + delivered + " rejected=" + rejected + " dropped=" + dropped
                + " maxPending=" + maxPending + " blockers=" + string.Join(",", blockers));
            Assert.That(delivered, Is.GreaterThan(200 * opponents));
            Assert.That(absentSeconds, Is.Zero);
            Assert.That(physicalSeconds, Is.GreaterThan(23), "Nearest clone retains physics through brief prediction gaps");
            Assert.That(nearestSwitches, Is.LessThan(12), "Brief loss must not churn the nearest physics slot");
            Assert.That(hidden, Is.Zero, "Brief gaps retain nearby presentation");
        } finally {
            if(output!=null){Directory.CreateDirectory(output);File.WriteAllLines(Path.Combine(output,"pack-"+(opponents+1)+".csv"),measurements);}
            Object.DestroyImmediate(runtime);
            for (int slot = 2; slot < peers.Length; slot++) peers[slot].Dispose();
            Application.targetFrameRate = oldRate; QualitySettings.vSyncCount = oldVsync;
        }
    }
}
