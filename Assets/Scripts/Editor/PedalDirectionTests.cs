using System;
using System.Collections;
using System.Linq;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VehiclePhysics.InputManagement;
using VehiclePhysics.UI;
using Object = UnityEngine.Object;

public class PedalDirectionTests
{
    const string Prefab = "Assets/Vehicle Physics Pro/Examples/Input Settings UI Example/Prefabs/Input Settings Dialog UI.prefab";

    [UnityTest]
    public IEnumerator ReversalCorrectsEitherAxisPolarityAndSavesExistingRangeSettings()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var manager = InputManager.instance;
        var previousMapping = manager.customizableMapping;
        GameObject source = null;
        GameObject parent = null;
        IDisposable view = null;
        try
        {
            manager.RegisterDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>();
            var hardware = manager.GetDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>().device;
            source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Prefab));
            parent = new GameObject("Pedal parent", typeof(RectTransform));
            var type = typeof(InputSetupDialog).Assembly.GetType("VehiclePhysics.UI.InputSetupView");
            view = (IDisposable)Activator.CreateInstance(type, new object[] {
                source.GetComponentInChildren<InputSetupDialog>(true), parent.transform, null, null, 1f, 1.25f });
            var pedal = ((InputSetupDialog)type.GetField("dialog").GetValue(view)).pedalDetectDialog;
            foreach (int polarity in new[] { 1, -1 })
            {
                hardware.state.analog[0] = 0;
                pedal.gameObject.SetActive(true);
                Assert.That(pedal.reverseButton.interactable, Is.False);
                void Sample(int value)
                {
                    hardware.state.analog[0] = value * polarity;
                    pedal.SendMessage("Update");
                }
                // Detect at full press, then release: this produces the reported wrong direction.
                Sample(32767); Sample(0); Sample(0);
                Assert.That(pedal.okButton.interactable, Is.True);
                Assert.That(pedal.reverseButton.interactable, Is.True);
                Assert.That(pedal.pedalImage.fillAmount, Is.GreaterThan(.99f));
                pedal.reverseButton.onClick.Invoke();
                Assert.That(pedal.pedalImage.fillAmount, Is.LessThan(.01f), "Reversal updates the preview immediately.");
                Sample(32767);
                Assert.That(pedal.pedalImage.fillAmount, Is.GreaterThan(.99f));
                Sample(16000);
                Assert.That(pedal.pedalImage.fillAmount, Is.InRange(.45f, .55f));
                Sample(0);
                Assert.That(pedal.pedalImage.fillAmount, Is.LessThan(.01f), "Further movement must preserve reversal.");
                pedal.reverseButton.onClick.Invoke();
                Assert.That(pedal.pedalImage.fillAmount, Is.GreaterThan(.99f));
                pedal.reverseButton.onClick.Invoke();
                for (int i = 0; i < 5; ++i) pedal.moreDeadZoneButton.onClick.Invoke();
                Sample(1000);
                Assert.That(pedal.pedalImage.fillAmount, Is.Zero, "5% dead zone suppresses resting noise.");
                Sample(18000);
                Assert.That(pedal.pedalImage.fillAmount, Is.InRange(.50f, .55f));
                Sample(32767);
                Assert.That(pedal.pedalImage.fillAmount, Is.GreaterThan(.99f), "Full braking is retained.");
                for (int i = 0; i < 30; ++i) pedal.moreDeadZoneButton.onClick.Invoke();
                Assert.That(pedal.deadZoneText.text, Does.Contain("20%"));
                for (int i = 0; i < 30; ++i) pedal.lessDeadZoneButton.onClick.Invoke();
                Assert.That(pedal.deadZoneText.text, Does.Contain("0%"));
                for (int i = 0; i < 5; ++i) pedal.moreDeadZoneButton.onClick.Invoke();
                pedal.okButton.onClick.Invoke();
                Assert.That(pedal.assigned, Is.True);
                // Recreate the saved binding on a separate slider, using the real production reader.
                var saved = new InputSlider("Saved pedal");
                manager.CreateBinding(saved, pedal.device, pedal.control, pedal.settings);
                manager.RefreshActionBindings(saved);
                hardware.state.analog[0] = 1000 * polarity;
                saved.activeBindings[0].Update();
                Assert.That(saved.Value(), Is.LessThan(.01f));
                hardware.state.analog[0] = 32767 * polarity;
                saved.activeBindings[0].Update();
                Assert.That(saved.Value(), Is.GreaterThan(.99f));
                saved.bindings.Clear(); saved.BindingsUpdate();

                hardware.state.analog[0] = 0;
                pedal.gameObject.SetActive(true);
                Assert.That(pedal.reverseButton.interactable, Is.False);
                Sample(32767); Sample(0); Sample(0);
                Assert.That(pedal.pedalImage.fillAmount, Is.GreaterThan(.99f), "Reopening clears the prior reversal.");
                pedal.reverseButton.onClick.Invoke();
                pedal.restartButton.onClick.Invoke();
                Assert.That(pedal.reverseButton.interactable, Is.False);
                Assert.That(pedal.okButton.interactable, Is.False);
                pedal.cancelButton.onClick.Invoke();
                Assert.That(pedal.assigned, Is.False);
            }
        }
        finally
        {
            view?.Dispose();
            if (parent) Object.DestroyImmediate(parent);
            if (source) Object.DestroyImmediate(source);
            manager.customizableMapping = previousMapping;
            manager.UnregisterDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>();
        }
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator LearningBlocksVehicleInputUntilPedalsAreReleasedAfterCancelOrConfirm()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Prefab));
        var host = new GameObject("Pedal menu host", typeof(RectTransform));
        var type = typeof(InputSetupDialog).Assembly.GetType("VehiclePhysics.UI.InputSetupView");
        var view = (IDisposable)Activator.CreateInstance(type, new object[] {
            source.GetComponentInChildren<InputSetupDialog>(true), host.transform, null, null, 1f, 1.25f });
        var staging = new GameObject("Inactive vehicle fixture");
        staging.SetActive(false);
        var carObject = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/424 Setups/PERRINN 424 base.prefab"), staging.transform);
        foreach (var output in carObject.GetComponentsInChildren<MonoBehaviour>(true))
            if (output.GetType().Name == "DynismaMotionPlatform" || output.GetType().Name == "MotionSystemsPlatform") output.enabled = false;
        staging.SetActive(true);
        var manager = InputManager.instance;
        var previousMapping = manager.customizableMapping;
        try
        {
            var car = carObject.GetComponent<Perrinn424CarController>();
            var input = carObject.GetComponent<Perrinn424.Perrinn424Input>() ?? carObject.AddComponent<Perrinn424.Perrinn424Input>();
            car.GetComponent<Rigidbody>().isKinematic = true;
            yield return null;
            var dialog = (InputSetupDialog)type.GetField("dialog").GetValue(view);
            dialog.carInputUser = input.inputUserName;
            dialog.gameObject.SetActive(true);
            var bus = car.data.Get(VehiclePhysics.Channel.Input);
            input.externalThrottle = .8f;
            input.ApplyVehicleInput();
            Assert.That(bus[VehiclePhysics.InputData.Throttle], Is.GreaterThan(7000));
            foreach (bool confirm in new[] { false, true })
            {
                dialog.throttleSetup.button.onClick.Invoke();
                Assert.That(InputSetupDialog.IsLearningControls(input.inputUserName), Is.True);
                input.ApplyVehicleInput();
                Assert.That(bus[VehiclePhysics.InputData.Throttle], Is.Zero);
                Assert.That(bus[VehiclePhysics.InputData.Brake], Is.EqualTo(5000));
                Assert.That(car.InputLearningHeld, Is.True);
                Assert.That(InputSetupDialog.IsLearningControls("unrelated-car"), Is.False);
                // A processed/autopilot throttle command must not bypass the hold.
                var custom = car.data.Get(VehiclePhysics.Channel.Custom);
                custom[Perrinn424Data.EnableProcessedInput] = 1;
                custom[Perrinn424Data.InputThrottlePosition] = 10000;
                for (int i = 0; i < 6; ++i) yield return null;
                Assert.That(car.throttlePosition, Is.Zero);
                Assert.That(car.brakePosition, Is.GreaterThan(.4f));
                custom[Perrinn424Data.EnableProcessedInput] = 0;
                if (confirm)
                {
                    // Complete a valid keyboard candidate; an uncalibrated analog
                    // candidate must keep Confirm disabled and cannot close learning.
                    var candidate = dialog.pedalDetectDialog;
                    candidate.device = StandardDeviceProvider.defaultDeviceDefinition;
                    candidate.control = new ControlDefinition { type = ControlType.Binary,
                        id0 = StandardInputDevice.GetButtonFromUnityKey(VersionCompatibility.UnityKey.Space), name = "Space" };
                    typeof(PedalDetectDialog).GetField("m_detected", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        .SetValue(candidate, true);
                    dialog.pedalDetectDialog.okButton.onClick.Invoke();
                }
                else dialog.pedalDetectDialog.cancelButton.onClick.Invoke();
                yield return null;
                Assert.That(InputSetupDialog.IsLearningControls(input.inputUserName), Is.False);
                input.ApplyVehicleInput();
                Assert.That(bus[VehiclePhysics.InputData.Throttle], Is.Zero, "Held throttle must not launch the car on closing.");
                input.externalThrottle = 0;
                input.ApplyVehicleInput();
                Assert.That(car.InputLearningHeld, Is.False);
                input.externalThrottle = .8f;
                input.ApplyVehicleInput();
                Assert.That(bus[VehiclePhysics.InputData.Throttle], Is.GreaterThan(7000));
            }
            dialog.brakeSetup.button.onClick.Invoke();
            dialog.gameObject.SetActive(false);
            Assert.That(InputSetupDialog.IsLearningControls(input.inputUserName), Is.False, "Closing settings clears learning even if a modal is still open.");
        }
        finally
        {
            view.Dispose();
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(staging);
            manager.customizableMapping = previousMapping;
        }
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator DesktopAndVrPedalsExposeSeparateKeyboardReachableControls()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Prefab));
        var parent = new GameObject("Pedal settings parent", typeof(RectTransform));
        var cameraObject = new GameObject("Preview camera", typeof(Camera));
        var camera = cameraObject.GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.055f, .07f, .08f);
        try
        {
            var type = typeof(InputSetupDialog).Assembly.GetType("VehiclePhysics.UI.InputSetupView");
            foreach (bool vr in new[] { false, true })
            {
                using (var view = (IDisposable)Activator.CreateInstance(type, new object[] {
                    source.GetComponentInChildren<InputSetupDialog>(true), parent.transform, vr ? camera : null, null, vr ? .001f : 1f, vr ? 1f : 1.25f }))
                {
                    var dialog = (InputSetupDialog)type.GetField("dialog").GetValue(view);
                    var pedal = dialog.pedalDetectDialog;
                    pedal.gameObject.SetActive(true);
                    Canvas.ForceUpdateCanvases();
                    foreach (var label in pedal.GetComponentsInChildren<Text>())
                        Assert.That(label.preferredHeight, Is.LessThanOrEqualTo(label.rectTransform.rect.height + 1), label.text);
                    var buttons = new[] { pedal.reverseButton, pedal.cancelButton, pedal.restartButton, pedal.okButton, pedal.lessDeadZoneButton, pedal.moreDeadZoneButton };
                    foreach (var button in buttons)
                    {
                        Assert.That(button.navigation.mode, Is.Not.EqualTo(Navigation.Mode.None));
                        var a = RectTransformUtility.CalculateRelativeRectTransformBounds(pedal.transform, button.transform);
                        foreach (var other in buttons.Where(other => other != button))
                        {
                            var b = RectTransformUtility.CalculateRelativeRectTransformBounds(pedal.transform, other.transform);
                            Assert.That(a.Intersects(b), Is.False, button.name + " overlaps " + other.name);
                        }
                    }
                    if (!vr)
                    {
                        // Render the real desktop hierarchy to an image for review.
                        var texture = new RenderTexture(1200, 900, 24);
                        var pixels = new Texture2D(1200, 900, TextureFormat.RGB24, false);
                        var root = (RectTransform)type.GetField("root").GetValue(view);
                        foreach (var canvas in root.GetComponentsInChildren<Canvas>(true))
                        {
                            canvas.renderMode = RenderMode.ScreenSpaceCamera;
                            canvas.worldCamera = camera;
                            canvas.planeDistance = 1;
                        }
                        camera.targetTexture = texture;
                        Canvas.ForceUpdateCanvases();
                        camera.Render();
                        RenderTexture.active = texture;
                        pixels.ReadPixels(new Rect(0, 0, 1200, 900), 0, 0);
                        pixels.Apply();
                        File.WriteAllBytes("/private/tmp/drive424-pedal-dialog.png", pixels.EncodeToPNG());
                        RenderTexture.active = null;
                        camera.targetTexture = null;
                        Object.DestroyImmediate(texture); Object.DestroyImmediate(pixels);
                    }
                    Assert.That(dialog.throttleSetup.button, Is.Not.Null);
                    Assert.That(dialog.brakeSetup.button, Is.Not.Null);
                }
            }
        }
        finally
        {
            Object.DestroyImmediate(cameraObject);
            Object.DestroyImmediate(parent);
            Object.DestroyImmediate(source);
        }
        yield return new ExitPlayMode();
    }
}
