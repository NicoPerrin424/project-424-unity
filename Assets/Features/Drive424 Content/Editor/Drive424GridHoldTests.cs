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
                    Assert.That(Vector3.Distance(car.GetComponent<Rigidbody>().position, position), Is.LessThan(.005f));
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

        [UnityTearDown] public IEnumerator Cleanup()
        {
            if (Application.isPlaying) yield return new ExitPlayMode();
        }
    }
}
