using System.Collections;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VersionCompatibility;

public class Perrinn424CadHatchTests
{
    [UnityTest]
    public IEnumerator RemovalAllowsSpeedNoiseAndLocksAtFiveKph()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        var car = new GameObject("Hatch test car");
        float originalTimeScale = Time.timeScale;
        try
        {
            var body = car.AddComponent<Rigidbody>();
            body.useGravity = false;
            var hatch0 = Part(car, "Roof Hatch Carbon LOD0");
            var hatch1 = Part(car, "Roof Hatch Carbon LOD1");
            var head0 = Part(car, "Headrest_LOD0");
            var head1 = Part(car, "Headrest_LOD1");
            var control = Perrinn424CadHatch.Ensure(car);
            Assert.That(Perrinn424CadHatch.ToggleKey, Is.EqualTo(UnityKey.K));
            control.Toggle();
            Assert.That(control.Fitted, Is.False);
            Assert.That(control.HeadrestFitted, Is.True);
            control.Toggle();
            Assert.That(head0.activeSelf, Is.False);
            control.Toggle();
            AssertFitted(control, hatch0, hatch1, head0, head1);

            float limit = Perrinn424CadHatch.RemovalSpeedLimitKph / 3.6f;
            foreach (var velocity in new[] { new Vector3(0, 0, .000001f), Vector3.back * .1f,
                Vector3.right * (4.99f / 3.6f), Vector3.forward * (4.99f / 3.6f) })
            {
                SetVelocity(body, velocity);
                control.SetFitted(false);
                control.SetHeadrestFitted(false);
                yield return null;
                Assert.That(control.Fitted, Is.False, "Residual motion below 5 km/h must allow removal.");
                Assert.That(hatch0.activeSelf, Is.False);
                Assert.That(head0.activeSelf, Is.False);
                control.Toggle();
                AssertFitted(control, hatch0, hatch1, head0, head1);
            }
            foreach (var velocity in new[] { Vector3.forward * limit, Vector3.back * limit,
                Vector3.right * limit, Vector3.up * limit, Vector3.forward * (5.01f / 3.6f) })
            {
                SetVelocity(body, Vector3.zero);
                control.Toggle();
                control.Toggle();
                SetVelocity(body, velocity);
                yield return null; // Runtime Update must restore without another key press.
                AssertFitted(control, hatch0, hatch1, head0, head1);
                control.Toggle();
                control.SetFitted(false);
                control.SetHeadrestFitted(false);
                AssertFitted(control, hatch0, hatch1, head0, head1);
            }
            SetVelocity(body, Vector3.zero);
            control.Toggle();
            control.Toggle();
            Time.timeScale = 0;
            SetVelocity(body, Vector3.forward * limit);
            yield return null; // Restoration also runs while physics is paused.
            AssertFitted(control, hatch0, hatch1, head0, head1);
            Time.timeScale = originalTimeScale;
            SetVelocity(body, Vector3.zero);
            control.Toggle();
            control.Toggle();
            control.enabled = false;
            AssertFitted(control, hatch0, hatch1, head0, head1);
            control.enabled = true;
            control.Toggle();
            Assert.That(control.Fitted, Is.False, "K becomes available again below 5 km/h.");
            Object.DestroyImmediate(body);
            control.Toggle();
            AssertFitted(control, hatch0, hatch1, head0, head1);
        }
        finally
        {
            Time.timeScale = originalTimeScale;
            Object.DestroyImmediate(car);
        }
        yield return new ExitPlayMode();
    }

    static void SetVelocity(Rigidbody body, Vector3 velocity)
    {
#if UNITY_6000_0_OR_NEWER
        body.linearVelocity = velocity;
#else
        body.velocity = velocity;
#endif
    }

    static GameObject Part(GameObject car, string name)
    {
        var part = new GameObject(name);
        part.transform.SetParent(car.transform);
        return part;
    }

    static void AssertFitted(Perrinn424CadHatch control, params GameObject[] parts)
    {
        Assert.That(control.Fitted, Is.True);
        Assert.That(control.HeadrestFitted, Is.True);
        foreach (var part in parts) Assert.That(part.activeSelf, Is.True, part.name);
    }
}
