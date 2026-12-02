using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn.Drive424;
using Perrinn424.CameraSystem;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Object = UnityEngine.Object;

public sealed class Drive424ReplayOverlapTests
{
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static bool Before => Environment.GetEnvironmentVariable("DRIVE424_OVERLAP_PHASE") == "before";
    static Renderer Body(GameObject car) => car.transform.Find("424 Onshape Body").GetComponentsInChildren<Renderer>(true)
        .First(mesh => mesh.enabled && mesh.sharedMaterials.Any(material => material && material.name.StartsWith("CAD White")));
    static void Hidden(GameObject car, bool expected) => Assert.That(Body(car).forceRenderingOff, Is.EqualTo(expected), car.name + " prediction=" + car.GetComponent<Drive424PairInput>().PredictionFailure + " visible=" + car.GetComponent<Drive424PairInput>().PresentationVisible);
    static void Audio(GameObject car, float expected)
    {
        var filters = car.GetComponentsInChildren<MonoBehaviour>(true).Where(item => item && item.GetType().Name == "Drive424CarAudioFilter").ToArray();
        if (Before) { Assert.That(filters, Is.Empty); return; }
        Assert.That(filters, Is.Not.Empty, "The overlapping car's real emitters must receive the shared output gain");
        foreach (var filter in filters) {
            var data = new[] { 1f, -.5f, .2f, -.1f };
            filter.GetType().GetMethod("OnAudioFilterRead", Fields).Invoke(filter, new object[] { data, 2 });
            Assert.That(data, Is.EqualTo(new[] { expected, -.5f * expected, .2f * expected, -.1f * expected }));
        }
    }
    static void Capture(Camera camera, string name)
    {
        string output = Environment.GetEnvironmentVariable("DRIVE424_OVERLAP_PROOF");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        foreach (bool portrait in new[] { false, true }) {
            int width = portrait ? 390 : 1280, height = portrait ? 844 : 720;
            var target = new RenderTexture(width, height, 24); var previous = camera.targetTexture;
            var active = RenderTexture.active; float aspect = camera.aspect;
            try {
                camera.targetTexture = target; camera.aspect = (float)width / height; camera.Render(); RenderTexture.active = target;
                var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
                pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0); pixels.Apply();
                File.WriteAllBytes(Path.Combine(output, name + (portrait ? "-portrait.png" : "-desktop.png")), pixels.EncodeToPNG());
                Object.Destroy(pixels);
            } finally { camera.targetTexture = previous; camera.aspect = aspect; RenderTexture.active = active; Object.Destroy(target); }
        }
    }
    [UnityTest, Timeout(90000)] public IEnumerator HumanAndBotReplayFadeAgainstTheViewedCarIncludingPausedSwitchingAndSeek()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        foreach (var vr in Object.FindObjectsOfType<VRCamera>()) { vr.autoInitializeVR = false; vr.forceDeviceTrackingMode = false; }
        foreach (var platform in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true)) platform.enabled = false;
        foreach (var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true)) writer.enabled = false;
        yield return new EnterPlayMode();
        for (int frame = 0; frame < 3; frame++) yield return null;
        var source = Object.FindObjectOfType<Perrinn424CarController>();
        var controller = Object.FindObjectOfType<CameraController>();
        var origin = source.transform.position + source.transform.forward * 15; var rotation = source.transform.rotation;
        controller.SetMode(CameraController.Mode.SmoothFollow);
        foreach (bool bot in new[] { false, true }) {
            Time.timeScale = 1;
            using (var actors = new Drive424ReplayActors(source, "replay-overlap-0")) {
                GameObject first = null, second = null;
                void feed(int frame, float separation) {
                    for (int slot = 0; slot < 2; slot++) {
                        var state = new Drive424PairProtocol.State { timed = true, sequence = (uint)frame + 1, sourceTime = 100 + frame * .05,
                            simulationRate = 1, position = origin + rotation * Vector3.right * slot * separation, rotation = rotation,
                            brake = 10000, gear = 2, replayBot = bot };
                        actors.Feed(new Drive424RecordingData.Frame { at = 1000 + frame * 50, car = slot, state = state },
                            new Drive424RecordedDriver { id = "overlap-" + slot, accountUid = "replay-overlap-" + slot,
                                slot = slot, name = slot == 0 ? "Main car" : "Other car", bot = bot, colourId = slot == 0 ? "white" : "coral" }, 1000 + frame * 50);
                    }
                }
                for (int frame = 0; frame < 12; frame++) {
                    feed(frame, .3f); actors.Tick(1000 + frame * 50, false); yield return null;
                }
                first = actors.SelectedCar;
                actors.SelectNext(); actors.Tick(1550, true); second = actors.SelectedCar;
                actors.SelectNext(); actors.Tick(1550, true); yield return null;
                Time.timeScale = 0;
                // Independent suspension heave is not the overlap condition under test.
                // Pin these accepted recorded poses while paused so the real convex
                // hulls overlap identically on every graphics/physics frame phase.
                void align() {
                    foreach (var item in new[] { first, second }) {
                        var body = item.GetComponent<Rigidbody>(); body.interpolation = RigidbodyInterpolation.None;
                        body.position = origin + rotation * Vector3.right * (item == second ? .3f : 0);
                        body.rotation = rotation; item.transform.SetPositionAndRotation(body.position, body.rotation);
                    }
                    var type = typeof(Drive424CloneDetail).Assembly.GetType("Perrinn.Drive424.Drive424CarVisibility");
                    if (type != null) type.GetMethod("Refresh").Invoke(source.GetComponent(type), null);
                }
                align();
                Hidden(first, false); Hidden(second, !Before); Audio(second, Before ? 1 : 0);
                Capture(controller.mainCamera, (bot ? "bot" : "human") + "-replay-overlap");
                Time.timeScale = 0;
                controller.SetMode(CameraController.Mode.PhysicsRear);
                actors.SelectNext(); actors.Tick(1550, true); yield return null;
                align(); Hidden(second, false); Hidden(first, !Before);
                Assert.That(Body(second).sharedMaterials.Any(material => material && material.name.Contains("(overlap fade)")), Is.False,
                    "The viewed car must be restored before Physics/Photo captures its materials");
                if (!Before) { Audio(first, 0); Audio(second, 1); }
                controller.SetMode(CameraController.Mode.SmoothFollow);
                Capture(controller.mainCamera, (bot ? "bot" : "human") + "-paused-switched");
                actors.Reset(); Assert.That(actors.SelectedCar, Is.Null);
                feed(20, 5); feed(21, 5); actors.Tick(2050, true); yield return null;
                Hidden(actors.SelectedCar, false);
                actors.SelectNext(); actors.Tick(2050, true); yield return null;
                Hidden(actors.SelectedCar, false);
                Assert.That(source.GetComponentsInChildren<Renderer>(true).All(mesh => mesh.forceRenderingOff), Is.True,
                    "Seeking and view changes must keep the parked source suppressed");
            }
            Time.timeScale = 1; yield return null;
            Assert.That(source.GetComponentsInChildren<Renderer>(true).Any(mesh => !mesh.forceRenderingOff), Is.True,
                "Leaving replay restores the original driving car");
        }
        yield return new ExitPlayMode();
    }
    [UnityTearDown] public IEnumerator LeavePlayMode() { Time.timeScale = 1; if (Application.isPlaying) yield return new ExitPlayMode(); }
}
