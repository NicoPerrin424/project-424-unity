using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn424;
using Perrinn424.AutopilotSystem;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VehiclePhysics;
using VehiclePhysics.InputManagement;
using VehiclePhysics.UI;
using Object = UnityEngine.Object;
using Path = System.IO.Path;

public class Perrinn424VrDrivingMenuTests
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly string[] Scenes = new[] {
        "Assets/Scenes/424 Nordschleife Scene.unity",
        "Assets/Scenes/424 Silverstone Scene.unity",
        "Assets/Scenes/424 Le Mans Scene.unity"
    }.Where(File.Exists).ToArray();

    [UnityTest]
    public IEnumerator MenuControlsTheDrivingCarAndRestartsSimulation([ValueSource(nameof(Scenes))] string scene)
    {
        EditorSceneManager.OpenScene(scene);
        string path = Path.Combine(Path.GetTempPath(), "drive424-menu-inputs.json");
        Object.FindObjectOfType<InputSetupHandler>().fileName = path;
        foreach (var camera in Object.FindObjectsOfType<VRCamera>())
        {
            camera.autoInitializeVR = false;
            camera.forceDeviceTrackingMode = false;
        }
        foreach (var provider in Object.FindObjectsOfType<DynismaInputProvider>()) provider.enabled = false;
        yield return new EnterPlayMode();
        yield return null;
        var handler = Object.FindObjectOfType<InputSetupHandler>();
        var vr = handler.GetComponent<VRInputSettings>();
        float oldTime = Time.timeScale;
        bool oldFFB = InputManager.instance.runtime.disableForceFeedback;
        try
        {
            vr.enabled = false;
            var camera = Object.FindObjectsOfType<VRCamera>().Select(c => c.GetComponent<Camera>()).First(c => c.isActiveAndEnabled);
            Invoke(vr, "Activate", camera);
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            var autopilot = car.GetComponentInChildren<BaseAutopilot>();
            var hatch = car.GetComponentInChildren<Perrinn424CadHatch>();
            var body = car.GetComponent<Rigidbody>();
            var anchor = GameObject.Find("VR Menu Anchor").transform;
            Quaternion cameraRotation = camera.transform.rotation;
            camera.transform.rotation = Quaternion.Euler(18, 42, -27);
            Click(vr, camera, Find(anchor, "Menu"));
            Assert.That(Vector3.Angle(anchor.up, Vector3.up), Is.LessThan(.01f), "Opening with a tilted headset must keep the menu level.");
            anchor.parent.rotation *= Quaternion.Euler(8, 0, 12);
            Invoke(vr, "LateUpdate");
            Assert.That(Vector3.Angle(anchor.up, Vector3.up), Is.LessThan(.01f), "Rig motion must not tilt the menu.");
            anchor.parent.rotation *= Quaternion.Inverse(Quaternion.Euler(8, 0, 12));
            camera.transform.rotation = cameraRotation;
            // Reopen facing forward for the full menu interaction and fit checks.
            Click(vr, camera, Find(anchor, "Back to driving"));
            Click(vr, camera, Find(anchor, "Menu"));
            Assert.That(Time.timeScale, Is.Zero);
            var home = Find(anchor, "Back to driving").transform.parent;
            Assert.That(Find(home, "Back to driving").GetComponentInChildren<Text>().fontStyle, Is.EqualTo(FontStyle.Bold));
            Assert.That(Find(home, "Back to driving").colors.normalColor, Is.Not.EqualTo(Find(home, "Settings").colors.normalColor));
            foreach (var button in home.GetComponentsInChildren<Button>())
            {
                var corners = new Vector3[4];
                ((RectTransform)button.transform).GetWorldCorners(corners);
                foreach (var corner in corners)
                {
                    var point = camera.WorldToViewportPoint(corner);
                    Assert.That(point.x, Is.InRange(.04f, .96f), button.name);
                    Assert.That(point.y, Is.InRange(.04f, .96f), button.name);
                }
            }
            Capture(camera, "menu-" + Path.GetFileNameWithoutExtension(scene));
            Assert.That(autopilot.IsOn, Is.False);
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Assert.That(autopilot.IsOn, Is.True, "The menu must control the real scene autopilot.");
            Assert.That(Find(home, "Autopilot: Off").GetComponentInChildren<Text>().text, Is.EqualTo("Autopilot: On"));
            Click(vr, camera, Find(home, "Back to driving"));
            Assert.That(Time.timeScale, Is.EqualTo(oldTime));
            Assert.That(InputManager.instance.runtime.disableForceFeedback, Is.True, "Watching autopilot must leave wheel FFB disabled.");
            for (int i = 0; i < 12; ++i) yield return null;
            Assert.That(autopilot.IsOn, Is.True);
            Assert.That(body.velocity.magnitude, Is.GreaterThan(.01f), "The car must actually drive after resuming.");
            Click(vr, camera, Find(anchor, "Menu"));
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Assert.That(autopilot.IsOn, Is.False);
            Click(vr, camera, Find(home, "Back to driving"));
            Assert.That(InputManager.instance.runtime.disableForceFeedback, Is.False, "Taking control must restore FFB.");
            Click(vr, camera, Find(anchor, "Menu"));
            body.velocity = Vector3.zero;
            Invoke(vr, "UpdatePresentation");
            Click(vr, camera, Find(home, "Hatch & headrest off"));
            Assert.That(hatch.Fitted, Is.False);
            Assert.That(hatch.HeadrestFitted, Is.False);
            Click(vr, camera, Find(home, "Hatch & headrest off"));
            Assert.That(hatch.Fitted, Is.True);
            Assert.That(hatch.HeadrestFitted, Is.True);
            // Recover both keyboard-created partial states with one VR click.
            hatch.SetFitted(false);
            Invoke(vr, "UpdatePresentation");
            Click(vr, camera, Find(home, "Hatch & headrest off"));
            Assert.That(hatch.Fitted, Is.True);
            Assert.That(hatch.HeadrestFitted, Is.True);
            hatch.SetHeadrestFitted(false);
            Invoke(vr, "UpdatePresentation");
            Click(vr, camera, Find(home, "Hatch & headrest off"));
            Assert.That(hatch.Fitted, Is.True);
            Assert.That(hatch.HeadrestFitted, Is.True);
            Click(vr, camera, Find(home, "Hatch & headrest off"));
            Assert.That(hatch.Fitted, Is.False);
            Assert.That(hatch.HeadrestFitted, Is.False);
            Assert.That(Find(home, "Hatch & headrest off").GetComponentInChildren<Text>().text, Is.EqualTo("Hatch & headrest on"));
            Click(vr, camera, Find(home, "Back to driving"));
            Assert.That(Time.timeScale, Is.EqualTo(oldTime), "An open hatch must not block returning to driving.");
            Assert.That(hatch.Fitted, Is.False);
            Assert.That(hatch.HeadrestFitted, Is.False);
            body.velocity = car.transform.forward * (5.1f / 3.6f);
            yield return null;
            Assert.That(hatch.Fitted, Is.True, "The existing hatch controller must close automatically at 5 km/h.");
            Assert.That(hatch.HeadrestFitted, Is.True, "The headrest must also restore automatically at 5 km/h.");
            Click(vr, camera, Find(anchor, "Menu"));
            body.velocity = car.transform.forward * (5.1f / 3.6f);
            Invoke(vr, "UpdatePresentation");
            Assert.That(Find(home, "Hatch & headrest off").IsInteractable(), Is.False);
            body.velocity = Vector3.zero;
            Invoke(vr, "UpdatePresentation");
            Assert.That(Find(home, "Hatch & headrest off").IsInteractable(), Is.True);

            // A misaligned car must report a refused engagement rather than showing On.
            Quaternion rotation = car.transform.rotation;
            car.transform.rotation = rotation * Quaternion.Euler(0, 180, 0);
            Physics.SyncTransforms();
            LogAssert.Expect(LogType.Warning, "Autopilot can't operate from these conditions");
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Assert.That(autopilot.IsOn, Is.False);
            Assert.That(home.GetComponentsInChildren<Text>().Any(t => t.text.Contains("cannot engage")), Is.True);
            car.transform.rotation = rotation;
            Physics.SyncTransforms();
            Click(vr, camera, Find(home, "Autopilot: Off"));
            Assert.That(autopilot.IsOn, Is.True);
            Click(vr, camera, Find(home, "Exit driving"));
            Invoke(vr, "UpdatePresentation");
            Assert.That(home.gameObject.activeSelf, Is.False);
            var back = Find(anchor, "Back to menu");
            Assert.That(back.IsActive(), Is.True);
            Capture(camera, "exit-" + Path.GetFileNameWithoutExtension(scene));
            Click(vr, camera, back);
            Assert.That(home.gameObject.activeSelf, Is.True);
            Assert.That(Time.timeScale, Is.Zero);
            Click(vr, camera, Find(home, "Settings"));
            Assert.That(handler.isSetupOpen, Is.True);
            Click(vr, camera, handler.activeDialog.closeButton);
            yield return null;
            Invoke(vr, "UpdatePresentation");
            Assert.That(home.gameObject.activeSelf, Is.True);
            Assert.That(Time.timeScale, Is.Zero);
            Click(vr, camera, Find(home, "Back to driving"));
            Assert.That(Time.timeScale, Is.EqualTo(oldTime));

            Vector3 startPosition = car.transform.position;
            car.transform.position += Vector3.right * 50f;
            Click(vr, camera, Find(anchor, "Menu"));
            Click(vr, camera, Find(home, "Reset simulation"));
            Assert.That(Time.timeScale, Is.EqualTo(oldTime), "Restart must resume simulation time.");
            Assert.That(home.gameObject.activeSelf, Is.False, "Restart must immediately close the menu.");
            yield return null;
            yield return null;
            var restartedCar = Object.FindObjectOfType<Perrinn424CarController>();
            Assert.That(car == null, Is.True, "Restart must replace the old scene, not recover the existing car.");
            Assert.That(restartedCar, Is.Not.Null);
            Assert.That(Vector3.Distance(restartedCar.transform.position, startPosition), Is.LessThan(5f));
            Assert.That(restartedCar.GetComponentInChildren<BaseAutopilot>().IsOn, Is.False);
            Assert.That(GameObject.Find("VR Menu Anchor"), Is.Null, "The restarted session must not retain the old menu.");
        }
        finally
        {
            if (vr != null) Invoke(vr, "Deactivate");
            Time.timeScale = oldTime;
            InputManager.instance.runtime.disableForceFeedback = oldFFB;
            if (File.Exists(path)) File.Delete(path);
        }
        yield return new ExitPlayMode();
    }

    static Button Find(Transform root, string name) => root.GetComponentsInChildren<Button>().Single(b => b.name == name);

    static object Invoke(object target, string method, params object[] args) => target.GetType().GetMethod(method, Private).Invoke(target, args);

    static void Click(VRInputSettings menu, Camera camera, Button button)
    {
        Canvas.ForceUpdateCanvases();
        var rect = (RectTransform)button.transform;
        var ray = new Ray(camera.transform.position, rect.TransformPoint(rect.rect.center) - camera.transform.position);
        Invoke(menu, "ProcessPointer", ray, true, false);
        Invoke(menu, "ProcessPointer", ray, false, true);
    }

    static void Capture(Camera camera, string name)
    {
        Canvas.ForceUpdateCanvases();
        var texture = new RenderTexture(1600, 1000, 24);
        var pixels = new Texture2D(1600, 1000, TextureFormat.RGB24, false);
        var previous = camera.targetTexture;
        var active = RenderTexture.active;
        try
        {
            camera.targetTexture = texture;
            camera.Render();
            RenderTexture.active = texture;
            pixels.ReadPixels(new Rect(0, 0, 1600, 1000), 0, 0);
            pixels.Apply();
            Directory.CreateDirectory("/private/tmp/drive424-menu-review");
            File.WriteAllBytes("/private/tmp/drive424-menu-review/" + name + ".png", pixels.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = previous;
            RenderTexture.active = active;
            Object.DestroyImmediate(texture);
            Object.DestroyImmediate(pixels);
        }
    }
}
