using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Perrinn424.AutopilotSystem;
using Object = UnityEngine.Object;

namespace Perrinn.Drive424.EditorTools
{
    public sealed class Drive424RaceTests
    {
        static readonly byte[] Key = new byte[32];
        static byte[] Control(uint sequence, uint revision, double sent, double server, double start, int rank = 1, double finalRed = 0)
        {
            var bytes = new byte[finalRed > 0 ? 86 : 78]; bytes[0]=68; bytes[1]=52; bytes[2]=83; bytes[3]=49; bytes[4]=(byte)(finalRed > 0 ? start - finalRed >= 4200 ? 18 : 14 : 6);
            BitConverter.GetBytes(sequence).CopyTo(bytes,5); BitConverter.GetBytes(revision).CopyTo(bytes,9);
            BitConverter.GetBytes(server).CopyTo(bytes,13); BitConverter.GetBytes(sent).CopyTo(bytes,21);
            BitConverter.GetBytes(start).CopyTo(bytes,29); bytes[37]=(byte)rank;
            BitConverter.GetBytes(server+10000).CopyTo(bytes,38);
            if (finalRed > 0) BitConverter.GetBytes(finalRed).CopyTo(bytes,46);
            Drive424PairProtocol.Sign(bytes,Key);
            return bytes;
        }
        [Test] public void ServerClockNeedsFreshAuthenticatedSamplesAndRejectsReplayAndStaleAuthority()
        {
            const double start = 1800000300000, epoch = 1800000000000;
            var clock = new Drive424RaceClock();
            for (uint i=1;i<=3;i++) Assert.That(clock.Observe(Control(i,1,i,epoch+i*1000+25,start),Key,i,i+.05),Is.True);
            Assert.That(clock.Ready,Is.True); Assert.That(clock.Utc(3.05),Is.EqualTo(epoch+3050).Within(.001));
            Assert.That(clock.Fresh(3.1),Is.True); Assert.That(clock.Fresh(6),Is.False);
            Assert.That(clock.Observe(Control(3,1,3,epoch+3025,start),Key,3,3.05),Is.False);
            Assert.That(clock.Observe(Control(4,0,4,epoch+4025,start),Key,4,4.05),Is.False);
            var tampered=Control(4,2,4,epoch+4025,0,0);tampered[29]^=1;
            Assert.That(clock.Observe(tampered,Key,4,4.05),Is.False);
            Assert.That(clock.Observe(Control(4,2,4,epoch+4025,0,0),Key,4,4.05),Is.True);
            Assert.That(clock.StartAt,Is.Zero); Assert.That(clock.Rank,Is.Zero);
        }
        [TestCase(200)] [TestCase(3000)]
        public void RandomStartClockAuthenticatesTheFifthRedAndBoundsItsSharedGreen(int delay)
        {
            const double scheduled = 1800000300000, epoch = 1800000000000;
            var clock = new Drive424RaceClock();
            for (uint i = 1; i <= 3; i++)
                Assert.That(clock.Observe(Control(i, 1, i, epoch + i * 1000 + 25, scheduled + delay, finalRed: scheduled), Key, i, i + .05), Is.True);
            Assert.That(clock.ScheduledAt, Is.EqualTo(scheduled));
            Assert.That(clock.FinalRedAt, Is.EqualTo(scheduled));
            Assert.That(clock.StartAt, Is.EqualTo(scheduled + delay));
            foreach (double invalid in new[] { 0, 199, 3001, 200.5 })
                Assert.That(clock.Observe(Control(4, 1, 4, epoch + 4025, scheduled + invalid, finalRed: scheduled), Key, 4, 4.05), Is.False);
            var tampered = Control(4, 1, 4, epoch + 4025, scheduled + delay, finalRed: scheduled);
            tampered[46] ^= 1;
            Assert.That(clock.Observe(tampered, Key, 4, 4.05), Is.False);
            var finalRed = Drive424RacePhase.At(scheduled + delay, scheduled, scheduled);
            Assert.That(finalRed.Reds, Is.EqualTo(5)); Assert.That(finalRed.Green, Is.False);
            Assert.That(Drive424RacePhase.At(scheduled + delay, scheduled + delay - .001, scheduled).Cue, Is.EqualTo(finalRed.Cue));
            Assert.That(Drive424RacePhase.At(scheduled + delay, scheduled + delay, scheduled).Green, Is.True);
            Assert.That(Drive424RacePhase.At(scheduled + delay, scheduled + delay + 999, scheduled).Green, Is.True);
            Assert.That(Drive424RacePhase.At(scheduled + delay, scheduled + delay + 1000, scheduled).Label, Is.Null);
            Assert.That(Drive424RacePhase.At(scheduled + delay, scheduled - 10000, scheduled).Label, Is.EqualTo("Lights in 10 s"));
            for (int light = 1; light <= 5; light++) {
                var phase = Drive424RacePhase.At(scheduled + delay, scheduled - 5000 + light * 1000, scheduled);
                Assert.That(phase.Reds, Is.EqualTo(light)); Assert.That(phase.Label, Is.EqualTo("Start"));
            }
        }
        [TestCase(200)] [TestCase(3000)]
        public void NewSchedulesMeanFirstRedWhileGreenAndFifthRedRemainDistinct(int hold)
        {
            const double scheduled = 1800000300000, epoch = 1800000000000;
            double green = scheduled + 4000 + hold;
            var clock = new Drive424RaceClock();
            for (uint i = 1; i <= 3; i++)
                Assert.That(clock.Observe(Control(i, 1, i, epoch + i * 1000 + 25, green, finalRed: scheduled), Key, i, i + .05), Is.True);
            Assert.That(clock.ScheduledAt, Is.EqualTo(scheduled));
            Assert.That(clock.FirstRedAt, Is.EqualTo(scheduled));
            Assert.That(clock.FinalRedAt, Is.EqualTo(scheduled + 4000));
            Assert.That(clock.StartAt, Is.EqualTo(green));
            Drive424RacePhase At(double utc) => Drive424RacePhase.At(green, utc, clock.FinalRedAt, clock.FirstRedAt);
            Assert.That(At(scheduled - 35001).LightsVisible, Is.False);
            Assert.That(At(scheduled - 35000).Label, Is.EqualTo("Grid in 5 s"));
            Assert.That(At(scheduled - 30000).Label, Is.EqualTo("Lights in 30 s"));
            foreach (int seconds in new[] { 10, 5, 4, 3, 2, 1 }) {
                Assert.That(At(scheduled - seconds * 1000).Label, Is.EqualTo("Lights in " + seconds + " s"));
                Assert.That(At(scheduled - seconds * 1000).Reds, Is.Zero);
            }
            for (int i = 0; i < 5; i++) {
                Assert.That(At(scheduled + i * 1000).Reds, Is.EqualTo(i + 1));
                Assert.That(At(scheduled + i * 1000).Label, Is.EqualTo("Start"));
            }
            Assert.That(At(green - .001).Reds, Is.EqualTo(5));
            Assert.That(At(green).Green, Is.True);
            Assert.That(At(green + 1000).Label, Is.Null);
            var invalid = Control(4, 1, 4, epoch + 4025, scheduled + 4199, finalRed: scheduled);
            invalid[4] = 18; Drive424PairProtocol.Sign(invalid, Key);
            Assert.That(clock.Observe(invalid, Key, 4, 4.05), Is.False);
        }
        [Test] public void TenthRacePlaceIsAcceptedButAnEleventhIsRejected()
        {
            const double start = 1800000300000, epoch = 1800000000000;
            var clock = new Drive424RaceClock();
            Assert.That(clock.Observe(Control(1,1,1,epoch+1025,start,10),Key,1,1.05),Is.True);
            Assert.That(clock.Rank,Is.EqualTo(10));
            Assert.That(clock.Observe(Control(2,1,2,epoch+2025,start,11),Key,2,2.05),Is.False);
        }
        [Test] public void FirstTenGridPlacesAreSeparatedAndBehindTheTimingLine()
        {
            for(int rank=1;rank<=10;rank++) {
                Assert.That(Drive424RaceGrid.Offset(rank).z,Is.LessThan(-5));
                for(int other=1;other<rank;other++) Assert.That(Vector3.Distance(Drive424RaceGrid.Offset(rank),Drive424RaceGrid.Offset(other)),Is.GreaterThan(6));
            }
        }
        [TestCase("Silverstone")]
        [TestCase("Nordschleife")]
        [TestCase("Le Mans")]
        public void CircuitStartMarkerProvidesTenClearSupportedPlaces(string circuit)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 "+circuit+" Scene.unity");
            var car=Object.FindObjectOfType<Perrinn424CarController>();
            Assert.That(car,Is.Not.Null);
            Physics.SyncTransforms();
            for(int rank=1;rank<=10;rank++) Assert.That(Drive424RaceGrid.TryPose(car,rank,out _,out _),Is.True,"Grid place "+rank+" on "+circuit);
        }
        [UnityTest] [Timeout(120000)]
        public IEnumerator StartupBrakeHoldIgnoresThrottleAndGearButPreservesSteeringUntilRelease()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
            foreach(var platform in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true))platform.enabled=false;
            foreach(var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true))writer.enabled=false;
            yield return new EnterPlayMode();
            yield return CheckHeldInputs();
            yield return new ExitPlayMode();
        }
        IEnumerator CheckHeldInputs()
        {
            AudioListener.volume=0;
            var car=Object.FindObjectOfType<Perrinn424CarController>();
            var autopilot=car.GetComponentInChildren<Autopilot>(true);
            if(autopilot && autopilot.IsOn)autopilot.ToggleStatus();
            Assert.That(Drive424RaceGrid.TryPose(car,1,out var position,out var rotation),Is.True);
            car.Reposition(position,rotation);car.GetComponent<Rigidbody>().velocity=Vector3.zero;
            bool held=true;
            car.RaceGridHold=()=>held;
            car.onBeforeUpdateBlocks+=()=> {
                var input=car.data.Get(Channel.Input);
                input[InputData.Throttle]=10000;input[InputData.Brake]=0;input[InputData.Steer]=2500;
                input[InputData.AutomaticGear]=held?(int)Gearbox.AutomaticGear.R:(int)Gearbox.AutomaticGear.D;
            };
            float until=Time.realtimeSinceStartup+.5f;
            while(Time.realtimeSinceStartup<until)yield return null;
            Assert.That(car.throttlePosition,Is.Zero);Assert.That(car.brakePosition,Is.EqualTo(.5f));
            Assert.That(car.gear,Is.EqualTo(1));Assert.That(Mathf.Abs(car.steerAngle),Is.GreaterThan(1));
            Assert.That(Vector2.Distance(new Vector2(car.GetComponent<Rigidbody>().position.x,car.GetComponent<Rigidbody>().position.z),new Vector2(position.x,position.z)),Is.LessThan(.3f));
            held=false;
            until=Time.realtimeSinceStartup+.2f;while(Time.realtimeSinceStartup<until)yield return null;
            Assert.That(car.throttlePosition,Is.GreaterThan(.9f));Assert.That(car.brakePosition,Is.Zero);
            car.RaceGridHold=null;
        }
        [UnityTest] [Timeout(120000)]
        public IEnumerator NativeProcedureGridsThenReleasesAtGreenAndAbortsOnlyTheDisconnectedDriver()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
            foreach(var platform in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true))platform.enabled=false;
            foreach(var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true))writer.enabled=false;
            yield return new EnterPlayMode();
            yield return CheckProcedure();
            yield return new ExitPlayMode();
        }
        IEnumerator CheckProcedure()
        {
            var car=Object.FindObjectOfType<Perrinn424CarController>();
            var hud=car.gameObject.AddComponent<Drive424TrafficDisplay>();hud.Initialize(car.transform);
            var live=Drive424LiveConnection.CreateEditorEcho();
            var race=new Drive424RaceStart(car,live,hud);
            const double start=1800000300000;
            double now=Drive424PairClient.Now;
            // Three authenticated low-latency samples establish the server clock at grid time.
            for(uint i=1;i<=3;i++) {
                double sent=now-.1*(4-i);
                Assert.That(live.Race.Observe(Control(i,1,sent,start-30100+(sent-now)*1000,start),Key,sent,sent+.05),Is.True);
            }
            // The next sample has the minimum delay and moves the test server timeline just onto the grid.
            Assert.That(live.Race.Observe(Control(4,1,now-.01,start-29995,start),Key,now-.01,now),Is.True);
            var input = car.GetComponentInChildren<Perrinn424.Perrinn424Input>(true);
            input.externalThrottle = 1;
            var before = car.GetComponent<Rigidbody>().position;
            Assert.That(race.Step(),Is.False);Assert.That(race.Held,Is.False,"Placement waits until the fade covers the view.");
            Assert.That(car.GetComponent<Rigidbody>().position,Is.EqualTo(before));
            float deadline = Time.realtimeSinceStartup + 2;
            while (!race.Held && Time.realtimeSinceStartup < deadline) { yield return null; race.Step(); }
            Assert.That(race.Held,Is.True);
            Assert.That(input.TransitionFeedbackGain, Is.Zero, "No steering kick while the car is placed.");
            Assert.That(car.RaceGridHold(),Is.True);
            Assert.That(live.Race.Observe(Control(5,1,now-.001,start+1,start),Key,now-.001,now),Is.True);
            Assert.That(race.Step(),Is.False);Assert.That(race.Held,Is.False,"The shared green deadline releases the hold.");
            var body = car.GetComponent<Rigidbody>();
            var gridPosition = body.position;
            deadline = Time.realtimeSinceStartup + 1;
            while (Time.realtimeSinceStartup < deadline) {
                yield return null;
                Assert.That(car.throttlePosition, Is.GreaterThan(.9f), "Green must accept the accelerator held throughout the countdown.");
            }
            Assert.That(Vector3.Distance(body.position, gridPosition), Is.GreaterThan(.5f), "Held throttle must launch the car without a pedal release.");
            input.externalThrottle = 0;
            race.Release(); live.Dispose();Object.DestroyImmediate(hud);
            hud=car.gameObject.AddComponent<Drive424TrafficDisplay>();hud.Initialize(car.transform);
            live=Drive424LiveConnection.CreateEditorEcho();race=new Drive424RaceStart(car,live,hud);
            now=Drive424PairClient.Now;
            for(uint i=1;i<=3;i++) {
                double sent=now-.1*(4-i);
                Assert.That(live.Race.Observe(Control(i,1,sent,start-29900+(sent-now)*1000,start),Key,sent,sent+.05),Is.True);
            }
            Assert.That(race.Step(),Is.False);
            live.Dispose();Assert.That(race.Step(),Is.False);Assert.That(race.CancellationVisible,Is.True);
            race.Release();Assert.That(car.RaceGridHold,Is.Null);Object.DestroyImmediate(hud);
        }
        [UnityTest, Timeout(120000)]
        public IEnumerator GridStaysPinnedUntilFifthRedThenAllowsFalseStart([Values(0, 200, 3000, 4200, 7000)] int delay)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
            foreach (var output in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true)) output.enabled = false;
            foreach (var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true)) writer.enabled = false;
            yield return new EnterPlayMode();
            yield return CheckEarlyLaunch(delay);
            yield return new ExitPlayMode();
        }
        static IEnumerator CheckEarlyLaunch(int delay)
        {
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            var autopilot = car.GetComponentInChildren<Autopilot>(true);
            if (autopilot && autopilot.IsOn) autopilot.ToggleStatus();
            var hud = car.gameObject.AddComponent<Drive424TrafficDisplay>(); hud.Initialize(car.transform);
            var live = Drive424LiveConnection.CreateEditorEcho();
            var race = new Drive424RaceStart(car, live, hud);
            const double scheduled = 1800000300000;
            double green = scheduled + delay, finalRed = delay >= 4200 ? scheduled + 4000 : delay > 0 ? scheduled : scheduled - 1000;
            double anchor = Drive424PairClient.Now, utcAnchor = scheduled - 20000;
            uint sequence = 0;
            float throttle = 0;
            System.Action inputs = () => {
                var data = car.data.Get(Channel.Input);
                data[InputData.Throttle] = Mathf.RoundToInt(throttle * 10000);
                data[InputData.Brake] = 0;
                data[InputData.AutomaticGear] = (int)Gearbox.AutomaticGear.D;
            };
            void Refresh() {
                double now = Drive424PairClient.Now;
                double server = utcAnchor + (now - anchor) * 1000 - 5;
                Assert.That(live.Race.Observe(Control(++sequence, 1, now - .01, server, green,
                    finalRed: delay > 0 ? scheduled : 0), Key, now - .01, now), Is.True);
            }
            void SetUtc(double utc) {
                anchor = Drive424PairClient.Now; utcAnchor = utc;
                // Replace the eight-sample clock window when jumping the synthetic timeline.
                for (int i = 0; i < 8; i++)
                    Assert.That(live.Race.Observe(Control(++sequence, 1, anchor, utc, green,
                        finalRed: delay > 0 ? scheduled : 0), Key, anchor, anchor), Is.True);
            }
            car.onBeforeUpdateBlocks += inputs;
            try {
                for (int i = 0; i < 3; i++) Refresh();
                race.Step();
                float deadline = Time.realtimeSinceStartup + 2;
                while (!race.Held && Time.realtimeSinceStartup < deadline) {
                    yield return null; Refresh(); race.Step();
                }
                Assert.That(race.Held, Is.True);
                var body = car.GetComponent<Rigidbody>();
                var position = body.position;
                throttle = 1;
                // Let settling and the entire reveal finish while the fifth red is still distant.
                deadline = Time.realtimeSinceStartup + 3.5f;
                while (Time.realtimeSinceStartup < deadline) { yield return null; Refresh(); race.Step(); }
                var penalty = car.GetComponent<Perrinn424CollisionPenalty>();
                Assert.That(car.RaceGridHold(), Is.True, "Finishing the reveal must not permit an early launch.");
                Assert.That(car.throttlePosition, Is.Zero);
                Assert.That(car.brakePosition, Is.EqualTo(.5f));
                Assert.That(Vector3.ProjectOnPlane(body.position - position, Vector3.up).magnitude, Is.LessThan(.05f));
                Assert.That(penalty.RemainingSeconds, Is.Zero);
                SetUtc(finalRed - 500); race.Step();
                Assert.That(car.RaceGridHold(), Is.True, "The physical pin remains before the fifth red.");
                SetUtc(finalRed + 1); race.Step();
                Assert.That(car.RaceGridHold(), Is.False, "The fifth red permits pedal input during the hold to green.");
                position = body.position;
                deadline = Time.realtimeSinceStartup + 2;
                while ((Vector3.Distance(body.position, position) < .2f || penalty.RemainingSeconds <= 0)
                    && Time.realtimeSinceStartup < deadline) {
                    yield return null; Refresh(); race.Step();
                }
                Assert.That(car.throttlePosition, Is.GreaterThan(.9f));
                Assert.That(car.brakePosition, Is.Zero);
                Assert.That(Vector3.Distance(body.position, position), Is.GreaterThan(.2f));
                Assert.That(penalty.PenaltyLabel, Is.EqualTo("FALSE START"));
                Assert.That(penalty.TorqueFraction, Is.EqualTo(.25f));
                SetUtc(green + 1); race.Step();
                Assert.That(race.Held, Is.False);
                float serving = penalty.RemainingSeconds;
                Assert.That(serving, Is.InRange(1.95f, 8f)); // Allow the first few milliseconds served after green.
                race.Release();
                Assert.That(penalty.RemainingSeconds, Is.EqualTo(serving).Within(.01f), "Leaving after green cannot erase the penalty.");
            } finally {
                car.onBeforeUpdateBlocks -= inputs;
                race.Release(); live.Dispose(); Object.DestroyImmediate(hud);
            }
        }
        [Test] public void GridTransitionCoversBeforePlacementThenRevealsAndClearsOnCancellation()
        {
            var owner = new GameObject("Grid fade fixture");
            var transition = new Drive424GridTransition(owner.transform);
            try {
                transition.Begin(10);
                Assert.That(transition.Step(10, 1), Is.False);
                Assert.That(transition.Opacity, Is.Zero);
                Assert.That(transition.Step(10.375, 2), Is.False);
                Assert.That(transition.Opacity, Is.EqualTo(.5f).Within(.001f));
                Assert.That(transition.Step(10.75, 3), Is.False, "Present a black frame before moving the car.");
                Assert.That(transition.Opacity, Is.EqualTo(1));
                Assert.That(transition.Step(10.8, 4), Is.True);
                transition.Placed(10.8);
                transition.Step(10.9, 5);
                Assert.That(transition.Opacity, Is.EqualTo(1));
                transition.Step(11.5, 6);
                Assert.That(transition.Opacity, Is.EqualTo(.5f).Within(.001f));
                transition.Step(12.1, 7);
                Assert.That(transition.Active, Is.False); Assert.That(transition.Opacity, Is.Zero);
                transition.Begin(20); transition.Step(20.5, 8); transition.Clear();
                Assert.That(transition.Active, Is.False); Assert.That(transition.Opacity, Is.Zero);
                Assert.That(transition.Step(30, 9), Is.False, "Cancelled fades never place a car later.");
            } finally { transition.Dispose(); Object.DestroyImmediate(owner); }
        }
        [Test] public void GridFadeAttenuatesEveryWheelEffectAndRecoversGraduallyAfterCleanup()
        {
            var root = new GameObject("Inactive wheel fade fixture"); root.SetActive(false);
            var input = root.AddComponent<Perrinn424.Perrinn424Input>();
            var apply = typeof(Perrinn424.Perrinn424Input).GetMethod("ApplyRaceTransitionFeedback",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var feedback = new VehiclePhysics.InputManagement.InputDevice.ForceFeedback();
            try {
                input.TransitionFeedbackGain = .5f;
                FillFeedback(feedback); apply.Invoke(input, new object[] { feedback, .01f });
                Assert.That(feedback.forceMagnitude, Is.EqualTo(-.4f).Within(.001f));
                Assert.That(feedback.damperCoefficient, Is.EqualTo(.3f).Within(.001f));
                Assert.That(feedback.frictionCoefficient, Is.EqualTo(.2f).Within(.001f));
                Assert.That(feedback.rumbleMagnitude, Is.EqualTo(.1f).Within(.001f));
                Assert.That(feedback.rumbleOffset, Is.EqualTo(.05f).Within(.001f));
                input.TransitionFeedbackGain = 0;
                FillFeedback(feedback); apply.Invoke(input, new object[] { feedback, .01f });
                Assert.That(feedback.forceMagnitude, Is.Zero); Assert.That(feedback.damperCoefficient, Is.Zero);
                Assert.That(feedback.frictionCoefficient, Is.Zero); Assert.That(feedback.rumbleMagnitude, Is.Zero);
                input.TransitionFeedbackGain = 1;
                FillFeedback(feedback); apply.Invoke(input, new object[] { feedback, .25f });
                Assert.That(feedback.forceMagnitude, Is.EqualTo(-.3f).Within(.001f), "Cleanup cannot jump to full torque.");
                FillFeedback(feedback); apply.Invoke(input, new object[] { feedback, 1f });
                Assert.That(feedback.forceMagnitude, Is.EqualTo(-.8f).Within(.001f));
                Assert.That(feedback.rumbleFrequency, Is.EqualTo(40), "Only strength is attenuated.");
            } finally { Object.DestroyImmediate(root); }
        }
        static void FillFeedback(VehiclePhysics.InputManagement.InputDevice.ForceFeedback feedback)
        {
            feedback.forceMagnitude = -.8f; feedback.damperCoefficient = .6f; feedback.frictionCoefficient = .4f;
            feedback.rumbleMagnitude = .2f; feedback.rumbleOffset = .1f; feedback.rumbleFrequency = 40;
        }
        [UnityTest, Timeout(120000)]
        public IEnumerator ResetRetainsEligibilityForTheSameAuthenticatedStart()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
            foreach (var output in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true)) output.enabled = false;
            foreach (var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true)) writer.enabled = false;
            yield return new EnterPlayMode();
            VerifyRetainedStart();
            yield return new ExitPlayMode();
        }
        static void VerifyRetainedStart()
        {
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            var hud = car.gameObject.AddComponent<Drive424TrafficDisplay>(); hud.Initialize(car.transform);
            var live = Drive424LiveConnection.CreateEditorEcho();
            const double start = 1800000300000;
            double now = Drive424PairClient.Now;
            for (uint i = 1; i <= 3; i++) {
                double sent = now - .1 * (4 - i);
                Assert.That(live.Race.Observe(Control(i, 1, sent, start - 29900 + (sent - now) * 1000, start), Key, sent, sent + .05), Is.True);
            }
            var race = new Drive424RaceStart(car, live, hud);
            Assert.That(race.Step(), Is.False);
            Assert.That(race.GridActive, Is.True, "A retained connection can re-enter its assigned place before the late-join cutoff.");
            Assert.That(live.Running, Is.True);
            race.Release(); live.Dispose(); Object.DestroyImmediate(hud);
        }
        [Test] public void OverlappingTransitionsKeepFeedbackMutedUntilEveryCoverIsReleased()
        {
            var owner = new GameObject("Inactive transition ownership fixture"); owner.SetActive(false);
            var input = owner.AddComponent<Perrinn424.Perrinn424Input>();
            var grid = new Drive424GridTransition(owner.transform);
            var reset = new Drive424GridTransition(owner.transform);
            try {
                grid.Cover();
                reset.Begin(10); reset.Step(10.375, 1);
                Assert.That(input.TransitionFeedbackGain, Is.Zero);
                grid.Dispose();
                Assert.That(input.TransitionFeedbackGain, Is.EqualTo(.5f).Within(.001f),
                    "Removing the grid fade leaves the independent reset attenuation in place.");
                reset.Cover();
                Assert.That(input.TransitionFeedbackGain, Is.Zero);
                reset.Dispose();
                Assert.That(input.TransitionFeedbackGain, Is.EqualTo(1));
            } finally { grid.Dispose(); reset.Dispose(); Object.DestroyImmediate(owner); }
        }
        static readonly double[] LateWindows = { 5.2, 4.8 };
        [UnityTest, Timeout(120000)]
        public IEnumerator LateGridArrivalUsesFiveSecondCutoff([ValueSource(nameof(LateWindows))] double seconds, [Values(0, 3000)] int delay)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
            foreach (var output in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true)) output.enabled = false;
            foreach (var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true)) writer.enabled = false;
            yield return new EnterPlayMode();
            yield return VerifyLateGrid(seconds, delay);
            yield return new ExitPlayMode();
        }
        static IEnumerator VerifyLateGrid(double seconds, int delay)
        {
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            var hud = car.gameObject.AddComponent<Drive424TrafficDisplay>(); hud.Initialize(car.transform);
            var live = Drive424LiveConnection.CreateEditorEcho();
            const double start = 1800000300000;
            double now = Drive424PairClient.Now;
            for (uint i = 1; i <= 3; i++) {
                double sent = now - .1 * (4 - i);
                Assert.That(live.Race.Observe(Control(i, 1, sent, start - seconds * 1000 + (sent - now) * 1000, start + delay, finalRed: delay > 0 ? start : 0), Key, sent, sent + .05), Is.True);
            }
            var race = new Drive424RaceStart(car, live, hud);
            try {
                race.Step();
                Assert.That(race.GridActive, Is.EqualTo(seconds > 5));
                if (seconds > 5) {
                    float until = Time.realtimeSinceStartup + 2;
                    while (!race.Held && Time.realtimeSinceStartup < until) { yield return null; race.Step(); }
                    Assert.That(race.Held, Is.True, "Late placement still completes safely under the fade before green.");
                }
            } finally { race.Release(); live.Dispose(); Object.DestroyImmediate(hud); }
        }
        static readonly int[] ResetGridStates = { 0, 1, 2 };
        [UnityTest]
        public IEnumerator ResetTransfersLiveSocketIncludingHeldGridWhileOrdinaryDisconnectStillClosesIt([ValueSource(nameof(ResetGridStates))] int gridState)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
            yield return new EnterPlayMode();
            var parent = new GameObject("Inactive live reset fixture"); parent.SetActive(false);
            bool background = Application.runInBackground;
            Drive424LiveConnection connection = null;
            const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            try {
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 Nordschleife.prefab");
                var source = Object.Instantiate(prefab, parent.transform);
                var car = source.GetComponent<Perrinn424CarController>();
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var admission = new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), version = 1, protocol = "D4S1", accountUid = "synthetic",
                    sessionId = new string('a', 32), leaseId = new string('b', 32), trackId = "nordschleife", host = "34.153.161.55", port = 42486,
                    slot = 0, issuedAt = now, expiresAt = now + 60000,
                    key = Convert.ToBase64String(new byte[32]), ticket = Convert.ToBase64String(new byte[40]) };
                using (var sink = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0))) {
                    var runtime = Drive424LiveRuntime.Attach(car, admission, "Reset driver", "white", null);
                    connection = runtime.Connection;
                    var socket = (System.Net.Sockets.UdpClient)typeof(Drive424LiveConnection).GetField("socket", fields).GetValue(connection);
                    socket.Connect((System.Net.IPEndPoint)sink.Client.LocalEndPoint);
                    if (gridState != 0) {
                        var race = (Drive424RaceStart)typeof(Drive424LiveRuntime).GetField("race", fields).GetValue(runtime);
                        if (gridState == 1)
                            typeof(Drive424RaceStart).GetProperty("Held").GetSetMethod(true).Invoke(race, new object[] { true });
                        else typeof(Drive424RaceStart).GetField("pending", fields).SetValue(race, 1d);
                        const double start = 1800000300000;
                        double clockNow = Drive424PairClient.Now;
                        for (uint i = 1; i <= 3; i++) {
                            double sent = clockNow - .1 * (4 - i);
                            Assert.That(connection.Race.Observe(Control(i, 1, sent, start - 29900 + (sent - clockNow) * 1000, start), Key, sent, sent + .05), Is.True);
                        }
                        var retained = runtime.DetachForReset();
                        Assert.That(retained, Is.SameAs(connection), "Reset retains both the driving connection and grid eligibility.");
                        Assert.That(connection.Running, Is.True);
                        Object.DestroyImmediate(source);
                        source = Object.Instantiate(prefab, parent.transform);
                        car = source.GetComponent<Perrinn424CarController>();
                        typeof(Drive424LiveConnection).GetMethod("AttachAfterReset", fields).Invoke(connection, new object[] { car });
                        runtime = source.GetComponent<Drive424LiveRuntime>();
                        Assert.That(runtime.Connection, Is.SameAs(connection));
                        var restoredRace = (Drive424RaceStart)typeof(Drive424LiveRuntime).GetField("race", fields).GetValue(runtime);
                        restoredRace.Step();
                        Assert.That(restoredRace.GridActive, Is.True, "Resetting on the grid retains eligibility for its existing place.");
                        Assert.That(connection.Race.Rank, Is.EqualTo(1));


                    } else {
                        for (int reset = 0; reset < 2; reset++) {
                            var retained = runtime.DetachForReset();
                            Assert.That(retained, Is.SameAs(connection));
                            Assert.That(connection.Running, Is.True, "Race cleanup must not close the transferred socket.");
                            Assert.That(car.RaceGridHold, Is.Null);
                            Object.DestroyImmediate(source);
                            Assert.That(connection.Running, Is.True);
                            source = Object.Instantiate(prefab, parent.transform);
                            car = source.GetComponent<Perrinn424CarController>();
                            runtime = Drive424LiveRuntime.Attach(car, admission, "Reset driver", "white", retained);
                            Assert.That(runtime.Connection, Is.SameAs(connection));
                            Assert.That(typeof(Drive424LiveConnection).GetField("socket", fields).GetValue(connection), Is.SameAs(socket));
                            Assert.That(car.RaceGridHold, Is.Not.Null);
                        }
                        // Inactive fixtures need the callback Unity sends to an active car on scene exit.
                        typeof(Drive424LiveRuntime).GetMethod("OnDisable", fields).Invoke(runtime, null);
                        Assert.That(connection.Running, Is.False, "Ordinary scene exit must still disconnect.");
                        Assert.That(runtime.DetachForReset(), Is.Null);
                    }
                }
            } finally {
                connection?.Dispose(); Object.DestroyImmediate(parent); Application.runInBackground = background;
            }
            yield return new ExitPlayMode();
        }
        [Test] public void MinuteWarningAndBothFiveLightSequencesShareTheGreenDeadline()
        {
            const double start = 1800000300000;
            Assert.That(Drive424RacePhase.At(start,start-240000).Label,Is.EqualTo("Next race in 4 min"));
            Assert.That(Drive424RacePhase.At(start,start-90000).Label,Is.EqualTo("Grid in 60 s"));
            Assert.That(Drive424RacePhase.At(start,start-35001).LightsVisible,Is.False);
            for(int seconds=5;seconds>0;seconds--) {
                var grid=Drive424RacePhase.At(start,start-30000-seconds*1000);
                Assert.That(grid.Reds,Is.EqualTo(seconds));Assert.That(grid.Green,Is.False);
                Assert.That(grid.LightsVisible,Is.True);
                var race=Drive424RacePhase.At(start,start-seconds*1000);
                Assert.That(race.Reds,Is.EqualTo(6-seconds));Assert.That(race.Cue,Is.Not.EqualTo(grid.Cue));
            }
            Assert.That(Drive424RacePhase.At(start,start-30000).Reds,Is.Zero);
            Assert.That(Drive424RacePhase.At(start,start-30000).LightsVisible,Is.True);
            Assert.That(Drive424RacePhase.At(start,start-15000).LightsVisible,Is.True,"Goodwood begins with unlit lamps at its 15-second solo countdown.");
            Assert.That(Drive424RacePhase.At(start,start).Green,Is.True);
            Assert.That(Drive424RacePhase.At(start,start+999).Green,Is.True);
            Assert.That(Drive424RacePhase.At(start,start+1000).LightsVisible,Is.False);
        }
        [Test] public void EachCountdownCueSoundsOnceAndGreenUsesItsOwnCue()
        {
            var owner=new GameObject("Race audio test");var audio=new Drive424RaceAudio(owner);
            try {
                audio.Step("1:grid:5",false);audio.Step("1:grid:5",false);
                audio.Step("1:grid:4",false);audio.Step(null,false);
                audio.Step("1:start:5",false);audio.Step("1:green:0",true);audio.Step("1:green:0",true);
                Assert.That(audio.CueCount,Is.EqualTo(4));
            } finally {audio.Dispose();Object.DestroyImmediate(owner);}
        }
        [UnityTest] [Timeout(120000)] public IEnumerator MovingCarArrivesOnGridWithEveryPhysicsActorStopped()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
            foreach(var platform in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true))platform.enabled=false;
            foreach(var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true))writer.enabled=false;
            yield return new EnterPlayMode();yield return CheckMovingGrid();yield return new ExitPlayMode();
        }
        IEnumerator CheckMovingGrid()
        {
            AudioListener.volume=0;
            var car=Object.FindObjectOfType<Perrinn424CarController>();
            var pilot=car.GetComponentInChildren<Autopilot>(true);if(pilot && pilot.IsOn)pilot.ToggleStatus();
            yield return null;
            Assert.That(Drive424RaceGrid.TryPose(car,1,out var position,out var rotation),Is.True);
            var hold=new Drive424GridHold();
            foreach(var body in car.GetComponentsInChildren<Rigidbody>(true))if(!body.isKinematic){body.velocity=new Vector3(70,2,30);body.angularVelocity=new Vector3(.3f,2,.4f);}
            hold.Place(car,position,rotation);car.RaceGridHold=()=>true;
            var actors=car.GetComponentsInChildren<Rigidbody>(true);
            Assert.That(actors.Length,Is.GreaterThan(1));
            foreach(var body in actors)if(!body.isKinematic){Assert.That(body.velocity.magnitude,Is.LessThan(.001f));Assert.That(body.angularVelocity.magnitude,Is.LessThan(.001f));}
            float end=Time.realtimeSinceStartup+.5f;
            while(Time.realtimeSinceStartup<end) {yield return null;Assert.That(Vector2.Distance(new Vector2(car.GetComponent<Rigidbody>().position.x,car.GetComponent<Rigidbody>().position.z),new Vector2(position.x,position.z)),Is.LessThan(.005f));}
            hold.Release();car.RaceGridHold=null;
            Assert.That(car.GetComponent<Rigidbody>().constraints,Is.Not.EqualTo(RigidbodyConstraints.FreezeAll));
            end=Time.realtimeSinceStartup+.3f;
            while(Time.realtimeSinceStartup<end) {
                yield return null;
                var body=car.GetComponent<Rigidbody>();
                Assert.That(body.velocity.magnitude,Is.LessThan(3),"Releasing the held car must not restore an old-speed impulse");
                Assert.That(Vector2.Distance(new Vector2(body.position.x,body.position.z),new Vector2(position.x,position.z)),Is.LessThan(.3f),"After green, allow ordinary suspension settling while rejecting retained road speed");
            }
        }
        [UnityTearDown] public IEnumerator Cleanup()
        {
            if(Application.isPlaying)yield return new ExitPlayMode();
        }
    }
}
