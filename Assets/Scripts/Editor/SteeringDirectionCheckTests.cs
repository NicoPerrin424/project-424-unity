using System.Collections;
using System;
using System.Linq;
using System.Reflection;
using UnityEngine.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics.InputManagement;
using VehiclePhysics.UI;
using Object = UnityEngine.Object;

public class SteeringDirectionCheckTests
{
    [Test]
    public void OptionalCheckTracksBothDirectionsWithCentreBetweenAndAtTheEnd()
    {
        var check = new SteeringDirectionCheck();
        check.Begin();
        foreach (float value in new[] { -1f, 1f, 0f, .03f, .4f, 1f }) check.Sample(value);
        Assert.That(check.IsComplete(0), Is.False, "Wrong direction and small movements cannot pass left.");
        check.Sample(-1);
        check.Sample(1);
        Assert.That(check.IsComplete(0), Is.False, "Crossing straight to right cannot skip returning to centre.");
        check.Sample(0);
        check.Sample(1);
        Assert.That(check.IsComplete(0), Is.False, "The final centre must actually be observed.");
        check.Sample(0);
        Assert.That(check.IsComplete(0), Is.True);
        Assert.That(check.IsComplete(.2f), Is.False, "Completion indicates a centred wheel.");
        check.Begin();
        Assert.That(check.IsComplete(0), Is.False, "Reversing direction starts verification again.");
        check.Reset();
        Assert.That(check.Active, Is.False);
    }

    [UnityTest]
    public IEnumerator DesktopSteeringShowsDirectionControlsWithSeparateHitAreas()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Vehicle Physics Pro/Examples/Input Settings UI Example/Prefabs/Input Settings Dialog UI.prefab"));
        var parent = new GameObject("Desktop settings parent", typeof(RectTransform));
        IDisposable view = null;
        try
        {
            var type = typeof(InputSetupDialog).Assembly.GetType("VehiclePhysics.UI.InputSetupView");
            view = (IDisposable)Activator.CreateInstance(type, new object[] {
                source.GetComponentInChildren<InputSetupDialog>(true), parent.transform, null, null, 1f, 1.25f });
            var dialog = (InputSetupDialog)type.GetField("dialog").GetValue(view);
            var wheel = dialog.wheelDetectDialog;
            wheel.gameObject.SetActive(true);
            Assert.That(wheel.GetComponent<Canvas>().renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(wheel.wheelLeftImage.fillOrigin, Is.EqualTo((int)Image.OriginHorizontal.Right));
            Assert.That(wheel.wheelRightImage.fillOrigin, Is.EqualTo((int)Image.OriginHorizontal.Left));
            Assert.That(wheel.responseText.text, Does.Contain("Move a steering control"));
            Assert.That(wheel.okButton.interactable, Is.False);
            Assert.That(wheel.checkButton.interactable, Is.False);
            Assert.That(wheel.okButton.GetComponentInChildren<Text>().text, Is.EqualTo("Save steering"));
            // Exercise the longest prompts and conditional action at desktop font density.
            var check = (SteeringDirectionCheck)typeof(WheelDetectDialog).GetField("m_check",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(wheel);
            check.Begin(); check.Sample(0);
            typeof(WheelDetectDialog).GetMethod("RefreshFeedback", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(wheel, new object[] { 0f });
            Canvas.ForceUpdateCanvases();
            Assert.That(wheel.reverseButton.gameObject.activeInHierarchy, Is.True);
            foreach (var label in new[] { wheel.instructionText, wheel.responseText,
                wheel.reverseButton.GetComponentInChildren<Text>(), wheel.checkButton.GetComponentInChildren<Text>(), wheel.okButton.GetComponentInChildren<Text>() })
                Assert.That(label.preferredHeight, Is.LessThanOrEqualTo(label.rectTransform.rect.height + 1), label.text);
            var buttons = new[] { wheel.checkButton, wheel.reverseButton, wheel.cancelButton, wheel.restartButton, wheel.okButton };
            foreach (var button in buttons)
            {
                Assert.That(button.navigation.mode, Is.Not.EqualTo(Navigation.Mode.None));
                var a = RectTransformUtility.CalculateRelativeRectTransformBounds(wheel.transform, button.transform);
                foreach (var other in buttons.Where(other => other != button))
                {
                    var b = RectTransformUtility.CalculateRelativeRectTransformBounds(wheel.transform, other.transform);
                    Assert.That(a.Intersects(b), Is.False, button.name + " overlaps " + other.name);
                }
            }
        }
        finally
        {
            view?.Dispose();
            Object.DestroyImmediate(parent);
            Object.DestroyImmediate(source);
        }
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator RealAxisCanSaveImmediatelyOrDuringOptionalCheckAndRetainsReversalRestartAndCancel()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var manager = InputManager.instance;
        var previousMapping = manager.customizableMapping;
        GameObject source = null, host = null;
        IDisposable view = null;
        try
        {
            manager.RegisterDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>();
            var hardware = manager.GetDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>().device;
            source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/Vehicle Physics Pro/Examples/Input Settings UI Example/Prefabs/Input Settings Dialog UI.prefab"));
            host = new GameObject("Steering menu host", typeof(RectTransform));
            var type = typeof(InputSetupDialog).Assembly.GetType("VehiclePhysics.UI.InputSetupView");
            view = (IDisposable)Activator.CreateInstance(type, new object[] {
                source.GetComponentInChildren<InputSetupDialog>(true), host.transform, null, null, 1f, 1.25f });
            var wheel = ((InputSetupDialog)type.GetField("dialog").GetValue(view)).wheelDetectDialog;
            foreach (int polarity in new[] { 1, -1 })
            {
                hardware.state.analog[0] = 0;
                wheel.gameObject.SetActive(true);
                void Sample(int value)
                {
                    hardware.state.analog[0] = value * polarity;
                    wheel.SendMessage("Update");
                }
                Sample(20000); Sample(32767); Sample(-32767);
                Assert.That(wheel.okButton.interactable, Is.True);
                Assert.That(wheel.checkButton.interactable, Is.True);
                wheel.okButton.onClick.Invoke();
                Assert.That(wheel.assigned, Is.True, "A detected binding can save without checking directions.");
                Assert.That(wheel.gameObject.activeSelf, Is.False);
                hardware.state.analog[0] = 0;
                wheel.gameObject.SetActive(true);
                Sample(20000); Sample(32767); Sample(-32767);
                wheel.checkButton.onClick.Invoke();
                Assert.That(wheel.assigned, Is.False);
                Assert.That(wheel.gameObject.activeSelf, Is.True);
                Assert.That(wheel.reverseButton.gameObject.activeSelf, Is.True);
                Sample(0); Sample(32767);
                Assert.That(wheel.responseText.text, Does.Contain("Right"));
                Assert.That(wheel.okButton.interactable, Is.True, "An incomplete optional check never blocks saving.");
                // Deliberate wrong-direction mapping, then correct it and verify afresh.
                wheel.reverseButton.onClick.Invoke();
                Sample(-32767);
                Assert.That(wheel.responseText.text, Does.Contain("Right"));
                wheel.reverseButton.onClick.Invoke();
                Sample(0); Sample(-32767);
                Assert.That(wheel.responseText.text, Does.Contain("Left"));
                Assert.That(wheel.wheelLeftImage.fillAmount, Is.GreaterThan(.9f));
                Assert.That(wheel.wheelRightImage.fillAmount, Is.Zero);
                Sample(0); Sample(32767); Sample(0);
                Assert.That(wheel.okButton.interactable, Is.True);
                Sample(10000);
                Assert.That(wheel.okButton.interactable, Is.True, "Saving does not require centring.");
                Sample(0);
                wheel.reverseButton.onClick.Invoke();
                Assert.That(wheel.okButton.interactable, Is.True, "Reversing never blocks saving.");
                wheel.reverseButton.onClick.Invoke();
                Sample(12000);
                wheel.okButton.onClick.Invoke();
                Assert.That(wheel.assigned, Is.True);
                Assert.That(wheel.gameObject.activeSelf, Is.False);
                Assert.That(wheel.settings.Exists(setting => setting.key == "invert"), Is.True);

                wheel.gameObject.SetActive(true);
                Assert.That(wheel.assigned, Is.False);
                Assert.That(wheel.okButton.interactable, Is.False);
                Sample(20000); Sample(32767); Sample(-32767);
                wheel.checkButton.onClick.Invoke();
                wheel.restartButton.onClick.Invoke();
                Assert.That(wheel.okButton.interactable, Is.False);
                Assert.That(wheel.reverseButton.gameObject.activeSelf, Is.False);
                wheel.cancelButton.onClick.Invoke();
                Assert.That(wheel.assigned, Is.False);
            }
        }
        finally
        {
            view?.Dispose();
            if (host) Object.DestroyImmediate(host);
            if (source) Object.DestroyImmediate(source);
            manager.customizableMapping = previousMapping;
            manager.UnregisterDeviceProvider<Perrinn424VrSettingsTests.VrTestProvider>();
        }
        yield return new ExitPlayMode();
    }
}
