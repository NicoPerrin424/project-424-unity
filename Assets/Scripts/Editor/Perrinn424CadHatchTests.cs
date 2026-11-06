using System.Collections;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VersionCompatibility;

public class Perrinn424CadHatchTests
{
    [UnityTest]
    public IEnumerator RemovalIsStationaryOnlyAndMotionRestoresBothParts()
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

            // Even tiny movement must lock removal; no rounded speed deadband.
            foreach (var velocity in new[] { Vector3.forward, Vector3.back, Vector3.right,
                Vector3.up, new Vector3(0, 0, .000001f) })
            {
                body.velocity = Vector3.zero;
                control.Toggle();
                control.Toggle();
                body.velocity = velocity;
                yield return null; // Runtime Update must restore without another key press.
                AssertFitted(control, hatch0, hatch1, head0, head1);
                control.Toggle();
                control.SetFitted(false);
                control.SetHeadrestFitted(false);
                AssertFitted(control, hatch0, hatch1, head0, head1);
            }
            body.velocity = Vector3.zero;
            control.Toggle();
            control.Toggle();
            Time.timeScale = 0;
            body.velocity = Vector3.forward;
            yield return null; // Restoration also runs while physics is paused.
            AssertFitted(control, hatch0, hatch1, head0, head1);
            Time.timeScale = originalTimeScale;
            body.velocity = Vector3.zero;
            control.Toggle();
            control.Toggle();
            control.enabled = false;
            AssertFitted(control, hatch0, hatch1, head0, head1);
            control.enabled = true;
            control.Toggle();
            Assert.That(control.Fitted, Is.False, "K becomes available again at zero velocity.");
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
