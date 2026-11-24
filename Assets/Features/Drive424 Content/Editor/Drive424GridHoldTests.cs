using System;
using System.Collections;
using NUnit.Framework;
using Perrinn424.AutopilotSystem;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Object = UnityEngine.Object;

namespace Perrinn.Drive424.EditorTools
{
    public sealed class Drive424GridHoldTests
    {
        static readonly float[] HoldDurations = { .5f, 30f };

        [UnityTest] [Timeout(120000)]
        public IEnumerator GridHoldPreservesInertiaAndRestoresDriving([ValueSource(nameof(HoldDurations))] float seconds)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
            foreach (var platform in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true)) platform.enabled = false;
            foreach (var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true)) writer.enabled = false;
            yield return new EnterPlayMode();
            yield return CheckStarts(seconds);
            yield return new ExitPlayMode();
        }

        IEnumerator CheckStarts(float seconds)
        {
            AudioListener.volume = 0;
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            var pilot = car.GetComponentInChildren<Autopilot>(true);
            if (pilot && pilot.IsOn) pilot.ToggleStatus();
            yield return null;
            Assert.That(Drive424RaceGrid.TryPose(car, 1, out var position, out var rotation), Is.True);
            var hold = new Drive424GridHold();
            bool held = true;
            Action drive = () => {
                var input = car.data.Get(Channel.Input);
                input[InputData.Throttle] = 3000;
                input[InputData.Brake] = 0;
                input[InputData.Steer] = 500;
                input[InputData.AutomaticGear] = (int)Gearbox.AutomaticGear.D;
            };
            car.onBeforeUpdateBlocks += drive;
            car.RaceGridHold = () => held;
            try {
                for (int start = 0; start < (seconds < 1 ? 3 : 1); start++) {
                    var actors = car.GetComponentsInChildren<Rigidbody>(true);
                    var tensors = new Vector3[actors.Length];
                    var constraints = new RigidbodyConstraints[actors.Length];
                    var kinematic = new bool[actors.Length];
                    for (int i = 0; i < actors.Length; i++) {
                        tensors[i] = actors[i].inertiaTensor;
                        constraints[i] = actors[i].constraints;
                        kinematic[i] = actors[i].isKinematic;
                    }
                    held = true;
                    hold.Place(car, position, rotation);
                    float end = Time.time + seconds;
                    while (Time.time < end) yield return null;
                    Assert.That(Vector2.Distance(new Vector2(car.GetComponent<Rigidbody>().position.x, car.GetComponent<Rigidbody>().position.z), new Vector2(position.x, position.z)), Is.LessThan(.005f));
                    Assert.That(car.throttlePosition, Is.Zero, "Grid hold ignores the held accelerator.");
                    Assert.That(Mathf.Abs(car.steerAngle), Is.GreaterThan(1), "Steering inputs remain live during the hold.");
                    held = false;
                    hold.Release();
                    hold.Release(); // Cleanup and green can safely release the same hold.
                    for (int i = 0; i < actors.Length; i++) {
                        Assert.That(actors[i], Is.Not.Null, "Grid placement must retain the physics actors.");
                        Assert.That(actors[i].constraints, Is.EqualTo(constraints[i]));
                        Assert.That(actors[i].isKinematic, Is.EqualTo(kinematic[i]));
                        Assert.That(Vector3.Distance(actors[i].inertiaTensor, tensors[i]), Is.LessThan(.01f),
                            "Released physics must retain its rotational inertia.");
                    }
                    end = Time.time + 1.5f;
                    while (Time.time < end) yield return null;
                    var body = car.GetComponent<Rigidbody>();
                    Assert.That(Mathf.Abs(body.position.y - position.y), Is.LessThan(1), "The launch stays on the road.");
                    Assert.That(new Vector2(body.velocity.x, body.velocity.z).magnitude, Is.GreaterThan(3), "The car accelerates after green.");
                    Assert.That(Mathf.Abs(Mathf.DeltaAngle(rotation.eulerAngles.y, body.rotation.eulerAngles.y)), Is.GreaterThan(.5f),
                        "The car turns after green.");
                }
            } finally {
                hold.Release();
                car.RaceGridHold = null;
                car.onBeforeUpdateBlocks -= drive;
            }
        }

        static readonly string[] SettlingCircuits = { "Silverstone", "Le Mans", "Nordschleife" };
        [UnityTest, Timeout(120000)]
        public IEnumerator PlacementSettlesAllTyresAndKeepsFeedbackQuietUntilRelease([ValueSource(nameof(SettlingCircuits))] string circuit)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 " + circuit + " Scene.unity");
            foreach (var platform in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true)) platform.enabled = false;
            foreach (var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true)) writer.enabled = false;
            yield return new EnterPlayMode();
            yield return CheckSettling();
            yield return new ExitPlayMode();
        }
        static IEnumerator CheckSettling()
        {
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            var pilot = car.GetComponentInChildren<Autopilot>(true);
            if (pilot && pilot.IsOn) pilot.ToggleStatus();
            var input = car.GetComponentInChildren<Perrinn424.Perrinn424Input>(true);
            input.forceFeedbackEnabled = true;
            input.forceFeedbackModel = Perrinn424.Perrinn424Input.ForceFeedbackModel.V2;
            Action controls = () => {
                var values = car.data.Get(Channel.Input);
                values[InputData.Steer] = 0; values[InputData.Throttle] = 0; values[InputData.Brake] = 5000;
            };
            car.onBeforeUpdateBlocks += controls;
            var transition = new Drive424GridTransition(car.transform);
            car.RaceGridHold = () => transition.Held;
            try {
                yield return null;
                Assert.That(Drive424RaceGrid.TryPose(car, 1, out var position, out var rotation), Is.True);
                var body = car.GetComponent<Rigidbody>();
                // A moving/turned source must not carry its old road loads onto the grid.
                foreach (float yaw in new[] { 0f, 90f, 180f }) {
                    car.Reposition(position + Vector3.up * .5f, rotation * Quaternion.Euler(0, yaw, 0));
                    body.velocity = new Vector3(15, 0, 5);
                    double fixedTime = Time.fixedTimeAsDouble;
                    while (Time.fixedTimeAsDouble <= fixedTime) yield return null;
                    transition.Cover();
                    transition.Place(car, position, rotation, Drive424PairClient.Now);
                    double deadline = Drive424PairClient.Now + 4;
                    while (transition.Active && Drive424PairClient.Now < deadline) {
                        transition.Step(Drive424PairClient.Now, Time.frameCount);
                        yield return null;
                    }
                    Assert.That(transition.Active, Is.False, "Settling and reveal have a bounded duration.");
                    Assert.That(transition.Held, Is.True);
                    float load = 0;
                    foreach (var wheel in car.wheelState) {
                        Assert.That(wheel.grounded, Is.True, "Every tyre must reach the track before launch.");
                        Assert.That(wheel.suspensionState.verticalTireLoad, Is.GreaterThan(0));
                        load += wheel.suspensionState.verticalTireLoad;
                    }
                    float weight = body.mass * Physics.gravity.magnitude;
                    Assert.That(load, Is.InRange(weight * .75f, weight * 1.25f), "Reject frozen suspension preload.");
                    foreach (var actor in car.GetComponentsInChildren<Rigidbody>(true))
                        Assert.That(actor.isKinematic, Is.False, "Suspension actors remain physical.");
                    Assert.That(new Vector2(body.position.x - position.x, body.position.z - position.z).magnitude, Is.LessThan(.005f));
                    Assert.That(Mathf.Abs(body.velocity.y), Is.LessThan(.1f));
                    Assert.That(input.TransitionFeedbackGain, Is.Zero, "Finishing the picture fade must not restore grid torque.");
                    Assert.That(input.GetForceFeedback().forceMagnitude, Is.Zero);
                    transition.ReleaseAtGreen();
                    Assert.That(input.TransitionFeedbackGain, Is.EqualTo(1));
                    fixedTime = Time.fixedTimeAsDouble;
                    while (Time.fixedTimeAsDouble <= fixedTime) yield return null;
                }
            } finally {
                transition.Dispose(); car.RaceGridHold = null; car.onBeforeUpdateBlocks -= controls;
            }
        }

        [UnityTearDown] public IEnumerator Cleanup()
        {
            if (Application.isPlaying) yield return new ExitPlayMode();
        }
    }
}
