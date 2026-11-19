#if UNITY_EDITOR
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using Perrinn.Drive424.Editor;

public class Drive424GhostCarDetectionTests
{
    [SetUp] public void EmptyScene() { EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single); }
    static Perrinn424CarController Car(string name) { return new GameObject(name, typeof(Rigidbody)).AddComponent<Perrinn424CarController>(); }
    [Test] public void AUniqueActive424IsFoundWithoutASelectionOrCamera()
    {
        var car = Car("Driving 424");
        Assert.That(Drive424GhostCarDetection.Find(), Is.SameAs(car.GetComponent<Rigidbody>()));
    }
    [Test] public void MultipleCarsWithoutACameraTargetAreAmbiguous()
    {
        Car("First"); Car("Second");
        Assert.That(Drive424GhostCarDetection.Find(), Is.Null);
    }
    [Test] public void MainDrivingCameraChoosesItsCarWhenOtherCarsExist()
    {
        Car("Other"); var driving = Car("Driving");
        var view = new GameObject("Driver camera", typeof(Camera));
        view.tag = "MainCamera"; view.transform.SetParent(driving.transform);
        Assert.That(Drive424GhostCarDetection.Find(), Is.SameAs(driving.GetComponent<Rigidbody>()));
    }
    [Test] public void ExternalFollowingCameraResolvesItsVehicleTarget()
    {
        Car("Other"); var driving = Car("Driving");
        var rig = new GameObject("Camera rig", typeof(VehiclePhysics.VPCameraController));
        rig.GetComponent<VehiclePhysics.VPCameraController>().target = driving.transform;
        var view = new GameObject("Following camera", typeof(Camera));
        view.tag = "MainCamera"; view.transform.SetParent(rig.transform);
        Assert.That(Drive424GhostCarDetection.Find(), Is.SameAs(driving.GetComponent<Rigidbody>()));
    }
    [Test] public void ConflictingActiveCamerasWithoutAMainViewRemainAmbiguous()
    {
        var first = Car("First"); var second = Car("Second");
        new GameObject("First view", typeof(Camera)).transform.SetParent(first.transform);
        new GameObject("Second view", typeof(Camera)).transform.SetParent(second.transform);
        Assert.That(Drive424GhostCarDetection.Find(), Is.Null);
    }
    [Test] public void CloneCameraKeepsTheLogicalDrivingCarWhenMultipleCarsExist()
    {
        Car("Other"); var driving = Car("Driving");
        var view = new GameObject("Remote view", typeof(Camera)); view.tag = "MainCamera";
        var owner = view.AddComponent<Perrinn.Drive424.Drive424EditorCameraOwner>(); owner.Owner = driving;
        Assert.That(Drive424GhostCarDetection.Find(), Is.SameAs(driving.GetComponent<Rigidbody>()));
        Object.DestroyImmediate(owner);
        Assert.That(Drive424GhostCarDetection.Find(), Is.Null);
    }
    [Test] public void DisabledAndInactiveCarsAreNotSelected()
    {
        var disabled = Car("Disabled"); disabled.enabled = false;
        var inactive = Car("Inactive"); inactive.gameObject.SetActive(false);
        Assert.That(Drive424GhostCarDetection.Find(), Is.Null);
    }
    [Test] public void RenderTexturePreviewsDoNotDecideBetweenMultipleDrivingCars()
    {
        var first = Car("First"); Car("Second");
        var view = new GameObject("Preview", typeof(Camera)).GetComponent<Camera>();
        view.transform.SetParent(first.transform); view.tag = "MainCamera";
        var texture = new RenderTexture(16,16,0);
        try { view.targetTexture = texture; Assert.That(Drive424GhostCarDetection.Find(), Is.Null); }
        finally { view.targetTexture = null; Object.DestroyImmediate(texture); }
    }
}
#endif
