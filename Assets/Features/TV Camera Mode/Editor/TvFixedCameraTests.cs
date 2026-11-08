using System.Collections;
using System.IO;
using System.Linq;
using Cinemachine;
using NUnit.Framework;
using Perrinn424.AutopilotSystem;
using Perrinn424.CameraSystem;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

public class TvFixedCameraTests
{
    [UnityTest] public IEnumerator Nordschleife() { return Verify("Nordschleife"); }
    [UnityTest] public IEnumerator Silverstone() { return Verify("Silverstone"); }
    [UnityTest] public IEnumerator LeMans() { return Verify("Le Mans"); }

    IEnumerator Verify(string track)
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 " + track + " Scene.unity");
        // Keep camera tests independent of connected motion hardware and lap folders.
        foreach (var platform in Object.FindObjectsOfType<Perrinn424.MotionSystemsPlatform>(true))
            platform.enabled = false;
        foreach (var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true))
            writer.enabled = false;
        yield return new EnterPlayMode();
        var controller = Object.FindObjectOfType<CameraController>();
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var body = car.GetComponent<Rigidbody>();
        body.isKinematic = true;
        var pilot = car.GetComponentInChildren<Autopilot>();
        pilot.enabled = false;
        var cameras = Object.FindObjectsOfType<CinemachineVirtualCamera>();
        var positions = cameras.Select(camera => camera.transform.position).ToArray();
        var lap = pilot.recordedLap;
        var report = new System.Text.StringBuilder();
        string output = "/private/tmp/drive424-tv-proof/" + track.Replace(" ", "");
        Directory.CreateDirectory(output);
        foreach (int part in track == "Le Mans" ? new[] { -1, 0, 1, 2, 3, 4 } : new[] { -1, 0, 1, 2, 3 })
        {
            if (part == 4)
                body.position = lap.samples.OrderBy(sample => (sample.position - new Vector3(-157.55f, 11.61f, 1414.13f)).sqrMagnitude).First().position;
            else if (part >= 0) body.position = lap.samples[part * lap.samples.Count / 4].position;
            Physics.SyncTransforms();
            controller.SetMode(CameraController.Mode.Orbit);
            yield return new WaitForSecondsRealtime(.1f);
            controller.SetMode(CameraController.Mode.Tv);
            yield return new WaitForSecondsRealtime(2f);
            for (int i = 0; i < cameras.Length; i++)
                Assert.That(Vector3.Distance(cameras[i].transform.position, positions[i]), Is.LessThan(.001f),
                    track + ": fixed TV cameras moved after switching the output camera: " + cameras[i].name);
            var brain = controller.tvCameraSystem.GetComponent<CinemachineBrain>();
            var active = brain.ActiveVirtualCamera;
            if (active is CinemachineClearShot) active = ((CinemachineClearShot)active).LiveChild;
            Assert.That(active, Is.Not.Null);
            var target = active.LookAt.position;
            var projection = controller.mainCamera.WorldToViewportPoint(target);
            File.AppendAllText(output + "/diagnostics.txt", part + " active=" + active.Name + " camera=" + controller.mainCamera.transform.position
                + " lookAt=" + target + " root=" + car.transform.position + " fov=" + controller.mainCamera.fieldOfView + " projection=" + projection + "\n");
            Capture(controller.mainCamera, output + "/" + part + ".png");
            Assert.That(projection.z, Is.GreaterThan(0), track + " car behind TV camera");
            Assert.That(projection.x, Is.InRange(.05f, .95f), track + " car horizontally outside TV image");
            Assert.That(projection.y, Is.InRange(.05f, .95f), track + " car vertically outside TV image");
            float distance = Vector3.Distance(controller.mainCamera.transform.position, target);
            if (track == "Le Mans") Assert.That(distance, Is.LessThan(800), "The sector must select the authored camera near this stretch of track.");
            report.AppendLine(part + " active=" + active.Name + " position=" + controller.mainCamera.transform.position
                + " car=" + target + " distance=" + distance + " fov=" + controller.mainCamera.fieldOfView + " projection=" + projection);
        }
        File.WriteAllText(output + "/report.txt", report.ToString());
        yield return new ExitPlayMode();
    }

    [UnityTearDown]
    public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying)
        {
            Time.timeScale = 1;
            yield return new ExitPlayMode();
        }
    }

    static void Capture(Camera camera, string path)
    {
        var target = new RenderTexture(1440, 900, 24);
        var image = new Texture2D(1440, 900, TextureFormat.RGB24, false);
        var previous = RenderTexture.active;
        camera.targetTexture = target;
        camera.Render();
        RenderTexture.active = target;
        image.ReadPixels(new Rect(0, 0, 1440, 900), 0, 0);
        image.Apply();
        File.WriteAllBytes(path, image.EncodeToPNG());
        camera.targetTexture = null;
        RenderTexture.active = previous;
        Object.Destroy(image);
        Object.Destroy(target);
    }
}
