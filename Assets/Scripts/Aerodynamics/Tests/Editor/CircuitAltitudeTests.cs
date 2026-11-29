using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Perrinn424.AerodynamicsSystem;
using Perrinn424.EditorTools;
using Perrinn424.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Object = UnityEngine.Object;

public class CircuitAltitudeTests
{
    [Test] public void EverySavedDrivingSceneUsesItsAuditedCalibration()
    {
        foreach (var entry in CircuitAltitudeTools.Read())
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/" + entry.scene + ".unity");
            var aero = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Perrinn424Aerodynamics>(true)).Single();
            Assert.That(aero.altitudeConverter.ToAltitude(entry.unityReference), Is.EqualTo(entry.altitudeReference).Within(.001f), entry.scene);
            Assert.That(aero.altitudeConverter.ToUnity(entry.altitudeReference), Is.EqualTo(entry.unityReference).Within(.001f), entry.scene);
            Assert.That(aero.deltaISA, Is.Zero, "Preserve standard-atmosphere weather setting");
        }
        var template = new SerializedObject(AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/424 Setups/Telemetry/Aerodynamics.asset"));
        var channels = template.FindProperty("settings.channels");
        var names = Enumerable.Range(0, channels.arraySize).Select(i => channels.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue).ToArray();
        Assert.That(names, Does.Contain("Altitude"));
        Assert.That(names, Does.Contain("AirDensity"));
    }

    [UnityTest, Timeout(60000)] public IEnumerator NordschleifeAltitude()
    {
        Prepare("nordschleife");
        yield return new EnterPlayMode();
        for (int i = 0; i < 20; i++) yield return null;
        CheckLive("nordschleife");
        Capture("nordschleife");
        for (int i = 0; i < 10; i++) yield return null;
        yield return new ExitPlayMode();
    }

    [UnityTest, Timeout(60000)] public IEnumerator SilverstoneAltitude()
    {
        Prepare("silverstone");
        yield return new EnterPlayMode();
        for (int i = 0; i < 20; i++) yield return null;
        CheckLive("silverstone");
        Capture("silverstone");
        for (int i = 0; i < 10; i++) yield return null;
        yield return new ExitPlayMode();
    }

    [UnityTest, Timeout(60000)] public IEnumerator LeMansAltitude()
    {
        Prepare("le-mans");
        yield return new EnterPlayMode();
        for (int i = 0; i < 20; i++) yield return null;
        CheckLive("le-mans");
        Capture("le-mans");
        for (int i = 0; i < 10; i++) yield return null;
        yield return new ExitPlayMode();
    }

    [UnityTest, Timeout(60000)] public IEnumerator GoodwoodAltitude()
    {
        Prepare("goodwood");
        yield return new EnterPlayMode();
        for (int i = 0; i < 20; i++) yield return null;
        CheckLive("goodwood");
        Capture("goodwood");
        for (int i = 0; i < 10; i++) yield return null;
        yield return new ExitPlayMode();
    }

    [UnityTest, Timeout(60000)] public IEnumerator SpaAltitude()
    {
        Prepare("spa-francorchamps");
        yield return new EnterPlayMode();
        for (int i = 0; i < 20; i++) yield return null;
        CheckLive("spa-francorchamps");
        Capture("spa-francorchamps");
        for (int i = 0; i < 10; i++) yield return null;
        Object.FindObjectOfType<Perrinn424CarController>().GetComponent<Rigidbody>().position += Vector3.up * 100;
        for (int i = 0; i < 20; i++) yield return null;
        CheckLive("spa-francorchamps");
        yield return new ExitPlayMode();
    }

    static void Prepare(string id)
    {
        var entry = CircuitAltitudeTools.Read().Single(t => t.id == id);
        EditorSceneManager.OpenScene("Assets/Scenes/" + entry.scene + ".unity");
        foreach (var b in Object.FindObjectsOfType<MonoBehaviour>(true))
        {
            if (!b) continue;
            string name = b.GetType().Name;
            if (name == "MotionSystemsPlatform" || name.Contains("Streaming") || name.Contains("TelemetryLapWriter") || name.Contains("Dynisma") || name.Contains("LiveLink")) b.enabled = false;
        }
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        car.GetComponent<Rigidbody>().constraints = RigidbodyConstraints.FreezeAll;
        car.GetComponentInChildren<Perrinn424Aerodynamics>(true).emitTelemetry = true;
        var integration = Object.FindObjectOfType<TelemetryUIIntegration>();
        Assert.That(integration, Is.Not.Null);
        integration.mode = TelemetryUIIntegration.Mode.Wide;
        var settings = new SerializedObject(integration.telemetryDisplay);
        var templates = settings.FindProperty("templates");
        int selected = -1;
        for (int i = 0; i < templates.arraySize; i++)
            if (templates.GetArrayElementAtIndex(i).objectReferenceValue.name == "Aerodynamics") selected = i;
        Assert.That(selected, Is.GreaterThanOrEqualTo(0));
        settings.FindProperty("currentTemplate").intValue = selected;
        settings.ApplyModifiedPropertiesWithoutUndo();
    }
    static void CheckLive(string id)
    {
        AudioListener.volume = 0;
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var aero = car.GetComponentInChildren<Perrinn424Aerodynamics>(true);
        var body = car.GetComponent<Rigidbody>();
        Assert.That(aero.Altitude, Is.EqualTo(aero.altitudeConverter.ToAltitude(body.worldCenterOfMass.y)).Within(.01f), id);
        Assert.That(aero.rho, Is.EqualTo((float)new Atmosphere().UpdateAtmosphere(aero.Altitude, aero.deltaISA)).Within(.000001f), id);
        foreach (string name in new[] { "Altitude", "AirDensity", "PositionY" })
            Assert.That(car.telemetry.GetChannelIndex(name), Is.GreaterThanOrEqualTo(0), id + " " + name);
        int altitude = car.telemetry.GetChannelIndex("Altitude"), density = car.telemetry.GetChannelIndex("AirDensity"), worldY = car.telemetry.GetChannelIndex("PositionY");
        Assert.That(car.telemetry.latest.values[altitude], Is.EqualTo(aero.Altitude).Within(.01f));
        Assert.That(car.telemetry.latest.values[density], Is.EqualTo(aero.rho).Within(.000001f));
        Assert.That(car.telemetry.latest.values[worldY], Is.EqualTo(body.position.y).Within(.01f), "PositionY retains replay/map coordinates");
        var display = Object.FindObjectOfType<TelemetryUIIntegration>().telemetryDisplay;
        Assert.That(display.vehicle, Is.SameAs(car));
        var field = typeof(VPTelemetryDisplay).GetFields(BindingFlags.NonPublic | BindingFlags.Instance).Single(f => f.FieldType == typeof(TelemetryDataset));
        var dataset = (TelemetryDataset)field.GetValue(display);
        Assert.That(dataset.count, Is.GreaterThan(0), "The in-game page must receive samples");
        Assert.That(display.GetChannelValue(altitude, dataset.count - 1), Is.EqualTo(aero.Altitude).Within(.01f));
        Assert.That(display.GetChannelValue(density, dataset.count - 1), Is.EqualTo(aero.rho).Within(.000001f));
    }
    static void Capture(string id)
    {
        string output = Environment.GetEnvironmentVariable("ALTITUDE_SCREENSHOT_ROOT");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        ScreenCapture.CaptureScreenshot(Path.Combine(output, id + "-game.png"));
    }
    [UnityTearDown] public IEnumerator LeavePlayModeAfterFailure()
    {
        if (EditorApplication.isPlaying) yield return new ExitPlayMode();
    }
}
